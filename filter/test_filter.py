"""Tests of the filter (docs/DESIGN.md 4.9, the part of step D1): it refuses everything that is not one of its reads, builds its own Docker requests,
applies its own label filter, and passes nothing of Docker's answer on that it did not name. Run: python3 -m unittest discover -s filter"""
import json
import os
import re
import shutil
import socket
import tempfile
import threading
import time
import unittest

import fake_docker
import filter as flt

ONLY_READS = [re.compile(r"/v1\.57/_ping\Z"), re.compile(r"/v1\.57/version\Z"), re.compile(r"/v1\.57/containers/json\?"),
              re.compile(r"/v1\.57/containers/[0-9a-f]{64}/json\Z"), re.compile(r"/v1\.57/images/sha256:[0-9a-f]{64}/json\Z")]


flt.ID_CACHE_SECONDS = 0           # tests look at every request; the cache has its own test
flt.log = lambda *_: None          # the filter's log lines would only fill the output


class Rig:
    """A fake Docker, the filter on its own socket, and a way to speak to it."""

    def __init__(self, uid=None, **fake_options):
        self.dir = tempfile.mkdtemp(prefix="f")
        self.docker_path = os.path.join(self.dir, "d.sock")
        self.listen = os.path.join(self.dir, "f.sock")
        self.fake = fake_docker.FakeDocker(self.docker_path, **fake_options).start()
        self.server = flt.Server(self.listen, os.getuid() if uid is None else uid, flt.Docker(self.docker_path))
        threading.Thread(target=self.server.serve_forever, args=(0.02,), daemon=True).start()

    def send(self, raw):
        if isinstance(raw, (dict, list)):
            raw = json.dumps(raw).encode()
        if not raw.endswith(b"\n") and not getattr(raw, "noline", False):
            raw += b"\n"
        s = socket.socket(socket.AF_UNIX)
        s.settimeout(5)
        s.connect(self.listen)
        s.sendall(raw)
        out = b""
        while not out.endswith(b"\n"):
            chunk = s.recv(65536)
            if not chunk:
                break
            out += chunk
        s.close()
        return json.loads(out)

    def close(self):
        self.server.shutdown()
        self.server.server_close()
        self.fake.stop()
        shutil.rmtree(self.dir, ignore_errors=True)


class FilterTest(unittest.TestCase):
    def setUp(self):
        self.rig = Rig()
        self.addCleanup(self.rig.close)

    def ask(self, request):
        return self.rig.send(request)

    # ---- the reads

    def test_ping_and_versions(self):
        self.assertEqual(self.ask({"cmd": "ping"})["data"], {"filter": flt.VERSION, "api": "v1.57", "docker": True})
        v = self.ask({"cmd": "versions"})["data"]
        self.assertEqual(v["docker"], {"version": "29.10.1", "api": "1.57", "min_api": "1.40", "os": "linux", "arch": "amd64"})

    def test_list_shows_stacks_and_family_things_with_fingerprints_and_health(self):
        answer = self.ask({"cmd": "list"})
        self.assertTrue(answer["ok"])
        rows = {c["name"]: c for c in answer["data"]["containers"]}
        self.assertEqual(sorted(rows), ["app-notes-g2", "app-todo-g1", "demo-db-1", "demo-web-1", "shop-db-1", "shop-web-1", "shop-worker-1"])
        web = rows["demo-web-1"]
        self.assertEqual((web["stack"], web["service"], web["state"], web["health"], web["running"]), ("demo", "web", "running", "healthy", True))
        self.assertEqual(web["fingerprints"], [fake_docker.digest(1)])
        self.assertEqual(web["version"], "1.1.0")
        self.assertEqual(rows["app-todo-g1"]["health"], "unhealthy")
        self.assertEqual((rows["app-todo-g1"]["app"], rows["app-todo-g1"]["gen"], rows["app-todo-g1"]["restarts"]), ("todo", "1", 2))
        self.assertEqual(rows["demo-db-1"]["fingerprints"], [])
        self.assertEqual((rows["shop-worker-1"]["state"], rows["shop-worker-1"]["health"], rows["shop-worker-1"]["exit_code"]), ("exited", "none", 3))
        self.assertEqual(rows["shop-worker-1"]["fingerprints"], [])          # its image was removed: no error, just no fingerprint

    def test_inspect_one_and_images(self):
        one = self.ask({"cmd": "inspect", "name": "demo-web-1"})["data"]["container"]
        self.assertEqual(one["image"], "registry.example.com/demo/web@" + fake_docker.digest(1))
        self.assertEqual(self.ask({"cmd": "inspect", "name": "nothing-here"}), {"ok": False, "code": "not_found"})
        images = self.ask({"cmd": "images"})["data"]["images"]
        self.assertTrue(images)
        self.assertIn(fake_docker.digest(1), [f for i in images for f in i["fingerprints"]])

    # ---- what is never shown

    def test_nothing_of_docker_is_passed_on_that_was_not_named(self):
        everything = " ".join(json.dumps(self.ask(r)) for r in ({"cmd": "list"}, {"cmd": "inspect", "name": "demo-web-1"}, {"cmd": "images"}, {"cmd": "versions"}))
        for leak in (fake_docker.SECRET, "Env", "PASSWORD", "Binds", "Privileged", "Mounts", "/etc", "Cmd"):
            self.assertNotIn(leak, everything)

    def test_what_has_no_visible_label_is_never_shown_or_touched(self):
        self.assertEqual(self.ask({"cmd": "inspect", "name": "hand-made"}), {"ok": False, "code": "not_found"})
        self.assertNotIn("hand-made", json.dumps(self.ask({"cmd": "list"})))
        self.assertNotIn("bad name", json.dumps(self.ask({"cmd": "list"})))      # a name that is no plain name is left out

    def test_even_a_docker_that_ignores_the_label_filter_shows_nothing_unlabelled(self):
        rig = Rig(ignore_filters=True)
        self.addCleanup(rig.close)
        names = [c["name"] for c in rig.send({"cmd": "list"})["data"]["containers"]]
        self.assertNotIn("hand-made", names)
        self.assertEqual(rig.send({"cmd": "inspect", "name": "hand-made"})["code"], "not_found")
        self.assertFalse([r for r in rig.fake.requests if fake_docker.cid(5) in r], "the unlabelled container was asked for")

    def test_the_label_filter_is_always_sent_and_comes_from_the_filter(self):
        self.ask({"cmd": "list"})
        self.ask({"cmd": "inspect", "name": "demo-web-1"})
        self.ask({"cmd": "images"})
        lists = [r for r in self.rig.fake.requests if "/containers/json" in r]
        self.assertGreaterEqual(len(lists), 6)
        for r in lists:
            query = r.split("?", 1)[1]
            self.assertRegex(query, r"^all=1&filters=%7B%22label%22%3A%5B%22(io\.julos\.kind|com\.docker\.compose\.project)%22%5D%7D$")

    def test_a_lying_docker_cannot_put_text_into_the_answer(self):
        rig = Rig(mode="lies")
        self.addCleanup(rig.close)
        rows = rig.send({"cmd": "list"})["data"]["containers"]
        self.assertTrue(rows)
        for row in rows:
            self.assertEqual(row["state"], "unknown")
            self.assertIsNone(row["image"])
        self.assertNotIn("<script>", json.dumps(rows))

    # ---- everything that is not a read

    def test_every_docker_request_is_a_get_of_the_allowed_list_with_the_pinned_version(self):
        for r in ({"cmd": "ping"}, {"cmd": "versions"}, {"cmd": "list"}, {"cmd": "inspect", "name": "demo-db-1"}, {"cmd": "images"}):
            self.ask(r)
        self.assertTrue(self.rig.fake.requests)
        self.assertEqual(self.rig.fake.violations, [])
        for path in self.rig.fake.requests:
            self.assertTrue(any(p.match(path) for p in ONLY_READS), path)

    def test_every_command_that_is_not_a_read_is_refused_and_docker_is_never_asked(self):
        writing = ["create", "start", "stop", "kill", "restart", "remove", "rm", "exec", "attach", "pause", "unpause", "rename", "update", "prune", "pull", "push", "build", "commit", "run",
                   "image.fetch", "image.remove", "volume.create", "volume.remove", "app.create", "app.start", "app.stop", "app.remove", "task.prepare", "task.secret", "task.link",
                   "task.dump", "task.pack", "task.finish", "task.verify", "task.restore", "task.unpack", "bundle.list", "bundle.remove", "logs", "watch", "events", "info", "df", "top",
                   "stats", "copy", "network.create", "network.connect", "swarm.init", "secrets", "", "LIST", "List", " list", "list ", "list\u0000", "inspect.env", "containers/create"]
        for cmd in writing:
            self.assertEqual(self.ask({"cmd": cmd}), {"ok": False, "code": "unknown_command"}, cmd)
        for body in ({"method": "POST", "path": "/containers/create", "body": {"Privileged": True}}, {"Cmd": "list"}, {"cmd": ["list"]}, {"cmd": 1}, {"cmd": {"a": "list"}},
                     {"cmd": "list", "method": "POST"}, {"cmd": "list", "path": "/containers/create"}, {"cmd": "ping", "all": 1}, {"cmd": "images", "filters": "{}"}):
            answer = self.ask(body)
            self.assertFalse(answer["ok"], body)
        self.assertEqual(self.rig.fake.requests, [])
        self.assertEqual(self.rig.fake.violations, [])

    def test_the_module_has_no_way_to_send_anything_but_get(self):
        with open(os.path.join(os.path.dirname(__file__), "filter.py")) as f:
            source = f.read()
        self.assertEqual(re.findall(r'\.request\(\s*"([A-Z]+)"', source), ["GET"])
        self.assertNotRegex(source, r"\b(subprocess|os\.system|os\.popen|eval|exec)\(")

    def test_inspect_of_a_container_whose_image_was_removed_works_like_list(self):
        one = self.ask({"cmd": "inspect", "name": "shop-worker-1"})["data"]["container"]
        self.assertEqual((one["fingerprints"], one["version"]), ([], None))

    def test_one_odd_container_does_not_fail_the_whole_list(self):
        self.rig.fake.broken.add(fake_docker.cid(1))
        names = [c["name"] for c in self.ask({"cmd": "list"})["data"]["containers"]]
        self.assertNotIn("demo-web-1", names)
        self.assertIn("demo-db-1", names)
        self.assertEqual(self.ask({"cmd": "inspect", "name": "demo-web-1"}), {"ok": False, "code": "not_found"})

    def test_no_http_method_but_get_is_ever_started_by_any_command(self):
        import http.client
        started = []
        real = http.client.HTTPConnection.putrequest
        http.client.HTTPConnection.putrequest = lambda self, method, url, *a, **k: (started.append(method), real(self, method, url, *a, **k))[1]
        self.addCleanup(setattr, http.client.HTTPConnection, "putrequest", real)
        for r in ({"cmd": "ping"}, {"cmd": "versions"}, {"cmd": "list"}, {"cmd": "inspect", "name": "demo-web-1"}, {"cmd": "images"}):
            self.ask(r)
        self.assertTrue(started)
        self.assertEqual(set(started), {"GET"})

    def test_the_allowed_paths_are_anchored_and_nothing_else_gets_through(self):
        import random
        for pattern in flt.ALLOWED_DOCKER:
            self.assertTrue(pattern.pattern.startswith("/") and pattern.pattern.endswith("\\Z"), pattern.pattern)
        docker = flt.Docker(self.rig.docker_path)
        ok_ids = fake_docker.cid(1)
        good = {"/_ping", "/version", "/containers/json", "/containers/" + ok_ids + "/json", "/images/" + fake_docker.iid(1) + "/json"}
        rnd = random.Random(7)
        pieces = ["/", "..", "%2e", "%2f", "?", "#", "\n", "\x00", " ", "containers", "images", "json", "create", "exec", "start", "_ping", "version", ok_ids, fake_docker.iid(1), "\\"]
        for path in good:
            for suffix in ("/", "\n", " ", "?x=1", "#", "/../", "%2e", "\x00", "x"):
                with self.assertRaises(flt.Refused):
                    docker.get(path + suffix)
        for _ in range(3000):
            path = "".join(rnd.choice(pieces) for _ in range(rnd.randint(1, 6)))
            if path in good:
                continue
            with self.assertRaises(flt.Refused):
                docker.get(path)
        self.assertEqual(self.rig.fake.requests, [])

    # ---- the front door

    def test_the_front_door_refuses_broken_lines(self):
        cases = {
            b'{"cmd":"list","cmd":"ping"}': "bad_request",             # a key twice
            b'{"cmd":"list"} {"cmd":"ping"}': "bad_request",           # a second object
            b'{"cmd":"list"}\n{"cmd":"ping"}': "bad_request",          # something after the line
            b'{"cmd":null}': "bad_request",
            b'{"cmd":"list","x":null}': "bad_request",
            b'{"cmd":"list","x":1.5}': "bad_request",
            b'{"cmd":"list","x":1e3}': "bad_request",
            b'{"cmd":"list","x":NaN}': "bad_request",
            b'{"cmd":"list","x":Infinity}': "bad_request",
            b'[{"cmd":"list"}]': "bad_request",
            b'"list"': "bad_request",
            b'null': "bad_request",
            b'': "bad_request",
            b'{': "bad_request",
            b'{"cmd":"list"': "bad_request",
            b'{"cmd":"li\xffst"}': "bad_request",                      # not UTF-8
            b'{"cmd":"l\\u0069st"}': None,                             # an escape in a value is ordinary JSON: it is "list" and works
            b'{"\\u0063md":"list"}': None,                             # the same in a key: the parsed key is exactly "cmd"
            b'{"Cmd":"list"}': "unknown_command",
            b'{"CMD":"list"}': "unknown_command",
            b'{"cmd":"list","extra":1}': "unknown_field",
            b'{"cmd":"list","Extra":1}': "unknown_field",
            b'{"cmd":"inspect"}': "bad_value",
            b'{"cmd":"inspect","name":1}': "bad_value",
            b'{"cmd":"inspect","name":["demo-web-1"]}': "bad_value",
            b'{"cmd":"inspect","name":"../etc/passwd"}': "bad_value",
            b'{"cmd":"inspect","name":"a/b"}': "bad_value",
            b'{"cmd":"inspect","name":"demo-web-1\\n"}': "bad_value",
            b'{"cmd":"inspect","name":"demo\\u00e9"}': "bad_value",
            b'{"cmd":"inspect","name":"' + b"a" * 129 + b'"}': "bad_value",
            b'{"cmd":"inspect","name":"-x"}': "bad_value",
            b'{"cmd":"inspect","name":"a","name":"b"}': "bad_request",
            b'{"cmd":"ping","a":{"b":{"c":{"d":1}}}}': "bad_request",
            b'{"cmd":"' + b"a" * (flt.MAX_LINE + 10) + b'"}': "too_large",
        }
        for raw, code in cases.items():
            answer = self.ask(raw)
            if code is None:
                self.assertTrue(answer["ok"], raw)
            else:
                self.assertEqual(answer, {"ok": False, "code": code}, raw[:80])

    def test_a_line_with_no_end_gets_a_fixed_refusal_and_not_a_hang(self):
        s = socket.socket(socket.AF_UNIX)
        s.settimeout(0.3)
        s.connect(self.rig.listen)
        s.sendall(b'{"cmd":"list"}')
        s.shutdown(socket.SHUT_WR)
        out = b""
        while not out.endswith(b"\n"):
            chunk = s.recv(4096)
            if not chunk:
                break
            out += chunk
        self.assertEqual(json.loads(out), {"ok": False, "code": "bad_request"})
        self.assertEqual(self.rig.fake.requests, [])

    def test_slow_callers_cannot_block_a_real_request(self):
        slow = []
        for _ in range(flt.MAX_CONNECTIONS + 4):
            s = socket.socket(socket.AF_UNIX)
            s.connect(self.rig.listen)
            s.sendall(b'{"cmd"')                      # never finished
            slow.append(s)
        self.addCleanup(lambda: [s.close() for s in slow])
        self.assertEqual(self.ask({"cmd": "ping"})["data"]["docker"], True)

    def test_a_caller_that_drips_bytes_is_cut_off_at_the_deadline(self):
        old = flt.LINE_DEADLINE
        flt.LINE_DEADLINE = 0.3
        self.addCleanup(setattr, flt, "LINE_DEADLINE", old)
        s = socket.socket(socket.AF_UNIX)
        s.settimeout(3)
        s.connect(self.rig.listen)
        try:
            for byte in b'{"cmd":"ping"':
                s.sendall(bytes([byte]))
                time.sleep(0.05)
        except OSError:
            pass                                        # the filter has already given up on us: that is the point
        self.assertEqual(json.loads(s.recv(4096)), {"ok": False, "code": "bad_request"})
        s.close()

    def test_the_wrong_user_is_refused_before_a_slot_is_used(self):
        rig = Rig(uid=os.getuid() + 1)
        self.addCleanup(rig.close)
        for _ in range(flt.MAX_CONNECTIONS + 2):
            self.assertEqual(rig.send({"cmd": "ping"})["code"], "denied")

    def test_the_list_of_ids_is_kept_for_a_few_seconds(self):
        flt.ID_CACHE_SECONDS = 30
        self.addCleanup(setattr, flt, "ID_CACHE_SECONDS", 0)
        self.ask({"cmd": "list"})
        before = len([r for r in self.rig.fake.requests if "/containers/json" in r])
        self.ask({"cmd": "list"})
        self.ask({"cmd": "images"})
        self.assertEqual(len([r for r in self.rig.fake.requests if "/containers/json" in r]), before)

    def test_a_command_has_an_overall_deadline(self):
        old = flt.COMMAND_DEADLINE
        flt.COMMAND_DEADLINE = 0.0
        self.addCleanup(setattr, flt, "COMMAND_DEADLINE", old)
        self.assertEqual(self.ask({"cmd": "list"}), {"ok": False, "code": "timeout"})

    def test_a_command_stops_when_the_caller_has_gone(self):
        call = flt.Call(alive=lambda: False)
        with self.assertRaises(flt.Refused) as gone:
            flt.Reader(flt.Docker(self.rig.docker_path), call).list({})
        self.assertEqual(gone.exception.code, "gone")
        self.assertEqual(self.rig.fake.requests, [])

    def test_the_caller_alive_check_sees_a_closed_end(self):
        a, b = socket.socketpair()
        self.assertTrue(flt.caller_alive(a))
        b.close()
        self.assertFalse(flt.caller_alive(a))
        a.close()

    def test_the_kernel_says_who_calls(self):
        rig = Rig(uid=os.getuid() + 1)
        self.addCleanup(rig.close)
        self.assertEqual(rig.send({"cmd": "list"}), {"ok": False, "code": "denied"})
        self.assertEqual(rig.fake.requests, [])

    def test_answers_are_plain_ascii_lines(self):
        s = socket.socket(socket.AF_UNIX)
        s.settimeout(5)
        s.connect(self.rig.listen)
        s.sendall(b'{"cmd":"list"}\n')
        out = b""
        while not out.endswith(b"\n"):
            out += s.recv(65536)
        out.decode("ascii")
        self.assertEqual(out.count(b"\n"), 1)

    # ---- when Docker is not as expected

    def test_docker_away_or_failing_gives_fixed_codes(self):
        rig = Rig()
        self.addCleanup(rig.close)
        rig.fake.stop()
        self.assertEqual(rig.send({"cmd": "list"}), {"ok": False, "code": "docker_unavailable"})
        self.assertEqual(rig.send({"cmd": "ping"})["data"]["docker"], False)
        failing = Rig(mode="down500")
        self.addCleanup(failing.close)
        self.assertEqual(failing.send({"cmd": "versions"}), {"ok": False, "code": "docker_refused"})

    def test_a_too_large_answer_of_docker_is_refused(self):
        old = flt.MAX_ANSWER
        flt.MAX_ANSWER = 50
        self.addCleanup(setattr, flt, "MAX_ANSWER", old)
        self.assertEqual(self.ask({"cmd": "versions"}), {"ok": False, "code": "docker_refused"})

    def test_the_filter_cannot_be_made_to_ask_docker_for_another_path(self):
        docker = flt.Docker(self.rig.docker_path)
        for path in ("/containers/create", "/containers/json/../x", "/containers/" + "g" * 64 + "/json", "/exec/" + "a" * 64 + "/start", "/images/json", "/info", "/events", "//containers/json", "/containers/json?x=1"):
            with self.assertRaises(flt.Refused):
                docker.get(path)
        self.assertEqual(self.rig.fake.requests, [])


if __name__ == "__main__":
    unittest.main()
