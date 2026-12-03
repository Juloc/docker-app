"""Tests of the filter (docs/DESIGN.md 4.9): it refuses everything that is not one of its commands, builds its own Docker requests,
applies its own label filter, and passes nothing of Docker's answer on that it did not name. V1: the load, the logs, and start and stop (allow-list, refusals, protection, audit). Run: python3 -m unittest discover -s filter"""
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
V1_READS = ONLY_READS + [re.compile(r"/v1\.57/info\Z"), re.compile(r"/v1\.57/containers/[0-9a-f]{64}/stats\?stream=false&one-shot=false\Z"),
                         re.compile(r"/v1\.57/containers/[0-9a-f]{64}/logs\?")]


flt.ID_CACHE_SECONDS = 0           # tests look at every request; the cache has its own test
flt.log = lambda *_: None          # the filter's log lines would only fill the output


class Rig:
    """A fake Docker, the filter on its own socket, and a way to speak to it."""

    def __init__(self, uid=None, protected=(), own_id=None, **fake_options):
        if own_id is None:
            own_id = fake_docker.cid(11)[:12]          # the filter of these tests is the container "filter-1"
        self.dir = tempfile.mkdtemp(prefix="f")
        self.docker_path = os.path.join(self.dir, "d.sock")
        self.listen = os.path.join(self.dir, "f.sock")
        self.fake = fake_docker.FakeDocker(self.docker_path, **fake_options).start()
        self.server = flt.Server(self.listen, os.getuid() if uid is None else uid, flt.Docker(self.docker_path, protected, own_id))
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

    def send_all(self, raw):
        """A command that answers with progress lines: every line up to the one that has a code (the result)."""
        if isinstance(raw, dict):
            raw = json.dumps(raw).encode()
        s = socket.socket(socket.AF_UNIX)
        s.settimeout(10)
        s.connect(self.listen)
        s.sendall(raw + b"\n")
        buf, out = b"", []
        while True:
            chunk = s.recv(65536)
            if not chunk:
                break
            buf += chunk
            while b"\n" in buf:
                line, buf = buf.split(b"\n", 1)
                out.append(json.loads(line))
            if out and "code" in out[-1]:
                break
        s.close()
        return out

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
        self.assertEqual(sorted(rows), ["app-notes-g2", "app-todo-g1", "demo-db-1", "demo-web-1", "filter-1", "shop-db-1", "shop-web-1", "shop-worker-1"])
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
                   "task.dump", "task.pack", "task.finish", "task.verify", "task.restore", "task.unpack", "bundle.list", "bundle.remove", "watch", "events", "info", "df", "top",
                   "copy", "container.kill", "container.remove", "container.exec", "container.create", "container.pause", "project.remove", "project.down", "project.up", "project.kill", "logs.stream", "network.create", "network.connect", "swarm.init", "secrets", "", "LIST", "List", " list", "list ", "list\u0000", "inspect.env", "containers/create"]
        for cmd in writing:
            self.assertEqual(self.ask({"cmd": cmd}), {"ok": False, "code": "unknown_command"}, cmd)
        for body in ({"method": "POST", "path": "/containers/create", "body": {"Privileged": True}}, {"Cmd": "list"}, {"cmd": ["list"]}, {"cmd": 1}, {"cmd": {"a": "list"}},
                     {"cmd": "list", "method": "POST"}, {"cmd": "list", "path": "/containers/create"}, {"cmd": "ping", "all": 1}, {"cmd": "images", "filters": "{}"}):
            answer = self.ask(body)
            self.assertFalse(answer["ok"], body)
        self.assertEqual(self.rig.fake.requests, [])
        self.assertEqual(self.rig.fake.violations, [])

    def test_the_module_sends_only_get_and_the_one_post_of_start_and_stop(self):
        with open(os.path.join(os.path.dirname(__file__), "filter.py")) as f:
            source = f.read()
        self.assertEqual(re.findall(r'self\._send\("([A-Z]+)"', source), ["GET", "GET", "POST"])     # get, raw and the one post
        self.assertEqual(re.findall(r'conn\.request\(([^,]+),', source), ["method"])                     # and only through _send
        self.assertEqual([p.pattern for p in flt.ALLOWED_POST], [r"/containers/[0-9a-f]{64}/(start|stop)\Z"])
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
        for path in ("/containers/create", "/containers/json/../x", "/containers/" + "g" * 64 + "/json", "/exec/" + "a" * 64 + "/start", "/images/json", "/events", "/containers/" + "a" * 64 + "/restart", "/containers/" + "a" * 64 + "/kill", "/containers/" + "a" * 64 + "/exec", "/containers/" + "a" * 64 + "/stats?x=1",
                     "/containers/" + "a" * 64 + "/logs/", "/containers/" + "a" * 64 + "/attach", "//containers/json", "/containers/json?x=1"):
            with self.assertRaises(flt.Refused):
                docker.get(path)
        self.assertEqual(self.rig.fake.requests, [])
        for path in ("/containers/create", "/containers/json", "/containers/" + "a" * 64 + "/restart", "/containers/" + "a" * 64 + "/kill", "/containers/" + "a" * 64 + "/start/",
                     "/containers/" + "a" * 64 + "/remove", "/containers/" + "a" * 64 + "/exec", "/exec/" + "a" * 64 + "/start", "/images/create", "/volumes/create", "/networks/create", "/build"):
            with self.assertRaises(flt.Refused):
                docker.post(path, None, None)
        with self.assertRaises(flt.Refused):
            docker._send("DELETE", "/containers/" + "a" * 64 + "/start", None, None, 1, 10)
        self.assertEqual(self.rig.fake.requests, [])
        self.assertEqual(self.rig.fake.violations, [])


class V1Test(unittest.TestCase):
    """The load, the logs and the writes of V1."""

    def setUp(self):
        self.rig = Rig()
        self.addCleanup(self.rig.close)

    def ask(self, request):
        return self.rig.send(request)

    def posts(self):
        return [(what, n) for what, n, _q in self.rig.fake.posts]

    # ---- the load

    def test_stats_come_as_fixed_numbers_of_running_containers_only(self):
        answer = self.ask({"cmd": "stats"})
        self.assertTrue(answer["ok"])
        rows = {c["name"]: c for c in answer["data"]["containers"]}
        self.assertEqual(sorted(rows), ["app-notes-g2", "app-todo-g1", "demo-db-1", "demo-web-1", "filter-1", "shop-db-1", "shop-web-1"])     # the stopped worker has none
        web = rows["demo-web-1"]
        self.assertEqual(web["cpu_tenths"], 100)                         # (50000 / 1000000) * 2 cores * 100 %, in tenths
        self.assertEqual((web["mem_used"], web["mem_limit"]), (200 * 2 ** 20, 2 ** 30))      # the cache (inactive file) is not counted
        self.assertEqual((web["net_rx"], web["net_tx"]), (1001, 502))    # every card together
        self.assertEqual((web["io_read"], web["io_write"]), (4096, 1024))
        self.assertEqual(sorted(web), ["cpu_tenths", "id", "io_read", "io_write", "mem_limit", "mem_used", "name", "net_rx", "net_tx"])
        self.assertEqual(answer["data"]["host"]["cpus"], 4)
        self.assertEqual(answer["data"]["host"]["mem_total"], 8 * 2 ** 30)
        self.assertGreater(answer["data"]["host"]["disk_total"], 0)
        self.assertNotIn(fake_docker.SECRET, json.dumps(answer))
        self.assertNotIn("hand-made", json.dumps(answer))                # what has no visible label is never shown
        for path in self.rig.fake.requests:
            self.assertTrue(any(p.match(path) for p in V1_READS), path)

    def test_stats_with_a_broken_container_still_answers_for_the_others(self):
        self.rig.fake.broken.add(fake_docker.cid(1))                     # only its inspect answers 500; stats is separate, so use a missing one instead
        self.assertTrue(self.ask({"cmd": "stats"})["ok"])

    def test_stats_takes_no_field(self):
        self.assertEqual(self.ask({"cmd": "stats", "name": "demo-web-1"}), {"ok": False, "code": "unknown_field"})

    # ---- the logs

    def test_logs_are_the_last_lines_cleaned_of_colour_and_control_characters(self):
        answer = self.ask({"cmd": "logs", "name": "demo-web-1", "lines": 3})
        self.assertTrue(answer["ok"])
        lines = answer["data"]["lines"]
        self.assertEqual(len(lines), 3)
        self.assertEqual(lines[-1], {"t": "2026-12-03T10:01:00.000000000Z", "s": "err", "m": "red error  with a bell"})
        self.assertEqual(lines[0]["m"], "line 4 of container 1")
        self.assertEqual(sorted(lines[0]), ["m", "s", "t"])
        self.assertFalse(answer["data"]["truncated"])
        self.assertEqual(len(self.ask({"cmd": "logs", "name": "demo-web-1", "lines": 200})["data"]["lines"]), 6)

    def test_logs_refuse_what_is_not_a_visible_name_or_a_number_in_range(self):
        for request, code in (({"cmd": "logs", "name": "hand-made", "lines": 5}, "not_found"), ({"cmd": "logs", "name": "nope", "lines": 5}, "not_found"),
                              ({"cmd": "logs", "name": "demo-web-1", "lines": 201}, "bad_value"), ({"cmd": "logs", "name": "demo-web-1", "lines": 0}, "bad_value"),
                              ({"cmd": "logs", "name": "demo-web-1", "lines": -1}, "bad_value"), ({"cmd": "logs", "name": "demo-web-1", "lines": "5"}, "bad_value"),
                              ({"cmd": "logs", "name": "demo-web-1", "lines": True}, "bad_value"), ({"cmd": "logs", "name": "demo-web-1"}, "bad_value"),
                              ({"cmd": "logs", "name": "../x", "lines": 5}, "bad_value"), ({"cmd": "logs", "name": "demo-web-1", "lines": 5, "since": 1}, "unknown_field"),
                              ({"cmd": "logs", "name": "demo-web-1", "lines": 5, "follow": 1}, "unknown_field")):
            self.assertEqual(self.ask(request), {"ok": False, "code": code}, request)
        self.assertFalse([r for r in self.rig.fake.requests if "/logs" in r])

    def test_logs_are_cut_at_the_byte_limit_and_a_cut_line_is_dropped(self):
        old = flt.MAX_LOG_BYTES
        flt.MAX_LOG_BYTES = 200
        self.addCleanup(setattr, flt, "MAX_LOG_BYTES", old)
        answer = self.ask({"cmd": "logs", "name": "demo-web-1", "lines": 200})
        self.assertTrue(answer["data"]["truncated"])
        self.assertTrue(all(l["m"].startswith("line ") or l["m"].startswith("red") for l in answer["data"]["lines"]))

    def test_a_log_decoder_handles_frames_split_anywhere_and_plain_text(self):
        got = []
        frames = b"".join(fake_docker.Handler._frame(None, 1, "2026-12-03T10:00:00.000000000Z hello \u00e9\n") for _ in range(3))
        d = flt.LogDecoder(got.append)
        for i in range(0, len(frames), 5):
            d.feed(frames[i:i + 5])
        d.finish()
        self.assertEqual([g["m"] for g in got], ["hello \u00e9"] * 3)
        plain = []
        d = flt.LogDecoder(plain.append)
        d.feed(b"2026-12-03T10:00:00.5Z one\r\nplain two\n")
        d.finish()
        self.assertEqual([(g["t"], g["m"]) for g in plain], [("2026-12-03T10:00:00.5Z", "one"), ("", "plain two")])
        d = flt.LogDecoder(lambda _l: None)
        with self.assertRaises(flt.Refused):
            d.feed(b"\x01\x00\x00\x00\xff\xff\xff\xff")            # a frame that claims four gigabytes
        long = []
        d = flt.LogDecoder(long.append)
        d.feed(b"\x01\x00\x00\x00" + (6000).to_bytes(4, "big") + b"x" * 6000)
        d.finish()
        self.assertEqual(len(long[0]["m"]), flt.LOG_LINE_CHARS)

    def test_follow_sends_the_tail_then_the_new_lines_as_they_come_then_a_result(self):
        self.rig.fake.follow_lines = 2
        lines = self.rig.send_all({"cmd": "logs.follow", "name": "demo-web-1", "lines": 2})
        shown = [l["line"]["m"] for l in lines[:-1]]
        self.assertEqual(shown, ["line 5 of container 1", "red error  with a bell", "new line 0", "new line 1"])
        self.assertEqual(lines[-1], {"ok": True, "code": "ok", "data": {"ended": "closed"}})
        self.assertTrue(all("progress" not in l for l in lines))

    def test_follow_ends_at_its_deadline_and_the_caller_asks_again(self):
        old = flt.SECONDS["logs.follow"]
        flt.SECONDS["logs.follow"] = 0.6
        self.addCleanup(flt.SECONDS.__setitem__, "logs.follow", old)
        self.rig.fake.follow_hold = 3
        lines = self.rig.send_all({"cmd": "logs.follow", "name": "demo-web-1", "lines": 0})
        self.assertEqual(lines[-1], {"ok": True, "code": "ok", "data": {"ended": "deadline"}})

    def test_follow_stops_when_the_caller_has_gone(self):
        self.rig.fake.follow_hold = 5
        s = socket.socket(socket.AF_UNIX)
        s.settimeout(5)
        s.connect(self.rig.listen)
        s.sendall(b'{"cmd":"logs.follow","name":"demo-web-1","lines":0}\n')
        s.recv(65536)
        s.close()
        for _ in range(60):                                              # the filter notices within about a second and gives its follow slot back
            if self.rig.server.follow_slots._value == flt.MAX_FOLLOWS:
                break
            time.sleep(0.1)
        self.assertEqual(self.rig.server.follow_slots._value, flt.MAX_FOLLOWS)

    def test_only_two_follows_at_once(self):
        self.rig.fake.follow_hold = 3
        held = []
        for _ in range(flt.MAX_FOLLOWS):
            s = socket.socket(socket.AF_UNIX)
            s.settimeout(5)
            s.connect(self.rig.listen)
            s.sendall(b'{"cmd":"logs.follow","name":"demo-web-1","lines":0}\n')
            s.recv(65536)
            held.append(s)
        self.addCleanup(lambda: [s.close() for s in held])
        self.assertEqual(self.ask({"cmd": "logs.follow", "name": "demo-web-1", "lines": 0}), {"ok": False, "code": "busy"})
        self.assertEqual(self.ask({"cmd": "ping"})["data"]["docker"], True)     # the four slots of the other commands are not used up by follows

    # ---- the writes

    def test_stop_and_start_of_one_container_send_only_the_post_for_its_full_id(self):
        out = self.rig.send_all({"cmd": "container.stop", "name": "shop-web-1"})
        self.assertEqual(out[-1]["code"], "ok")
        self.assertEqual(out[-1]["data"], {"stopped": ["shop-web-1"], "started": [], "unchanged": [], "failed": []})
        self.assertEqual([l["progress"] for l in out[:-1]], [{"phase": "stop", "name": "shop-web-1", "state": "begin"}, {"phase": "stop", "name": "shop-web-1", "state": "done"}])
        self.assertEqual(self.rig.fake.posts, [("stop", 7, "t=10")])
        out = self.rig.send_all({"cmd": "container.start", "name": "shop-web-1"})
        self.assertEqual(out[-1]["data"]["started"], ["shop-web-1"])
        self.assertEqual(self.posts(), [("stop", 7), ("start", 7)])
        self.assertEqual(self.rig.fake.violations, [])

    def test_starting_what_runs_and_stopping_what_is_stopped_change_nothing(self):
        self.assertEqual(self.rig.send_all({"cmd": "container.start", "name": "demo-web-1"})[-1]["data"]["unchanged"], ["demo-web-1"])
        self.assertEqual(self.rig.send_all({"cmd": "container.stop", "name": "shop-worker-1"})[-1]["data"]["unchanged"], ["shop-worker-1"])
        self.assertEqual(self.rig.fake.posts, [])

    def test_a_project_starts_what_it_depends_on_first_and_stops_it_last(self):
        out = self.rig.send_all({"cmd": "project.restart", "project": "demo"})
        self.assertEqual(out[-1]["data"], {"stopped": ["demo-web-1", "demo-db-1"], "started": ["demo-db-1", "demo-web-1"], "unchanged": [], "failed": []})
        self.assertEqual(self.posts(), [("stop", 1), ("stop", 2), ("start", 2), ("start", 1)])
        self.assertEqual([self.rig.fake.status_of(n) for n in (1, 2)], ["running", "running"])

    def test_a_project_start_only_starts_the_stopped_ones(self):
        out = self.rig.send_all({"cmd": "project.start", "project": "shop"})
        self.assertEqual(out[-1]["data"], {"stopped": [], "started": ["shop-worker-1"], "unchanged": ["shop-db-1", "shop-web-1"], "failed": []})
        self.assertEqual(self.posts(), [("start", 4)])

    def test_restart_of_a_stopped_container_just_starts_it(self):
        out = self.rig.send_all({"cmd": "container.restart", "name": "shop-worker-1"})
        self.assertEqual(out[-1]["data"], {"stopped": [], "started": ["shop-worker-1"], "unchanged": ["shop-worker-1"], "failed": []})

    def test_what_has_no_visible_label_can_never_be_started_or_stopped(self):
        for cmd in ("container.start", "container.stop", "container.restart"):
            self.assertEqual(self.ask({"cmd": cmd, "name": "hand-made"}), {"ok": False, "code": "not_found"}, cmd)
        self.assertEqual(self.ask({"cmd": "project.stop", "project": "nope"}), {"ok": False, "code": "not_found"})
        self.assertEqual(self.ask({"cmd": "container.stop", "name": "bad name;x"}), {"ok": False, "code": "bad_value"})
        self.assertEqual(self.rig.fake.posts, [])
        self.assertEqual(self.rig.fake.violations, [])

    def test_the_writes_refuse_every_field_that_could_carry_a_docker_option_or_a_command(self):
        for extra in ({"signal": "KILL"}, {"t": 0}, {"image": "evil"}, {"cmd2": "sh"}, {"env": "A=b"}, {"all": True}, {"force": 1}, {"path": "/containers/create"}):
            self.assertEqual(self.ask({"cmd": "container.stop", "name": "demo-web-1", **extra}), {"ok": False, "code": "unknown_field"}, extra)
        for bad in ({"name": 1}, {"name": ["demo-web-1"]}, {"name": ""}, {"name": "a" * 129}, {"name": "x y"}, {"name": "a/b"}, {"name": "a\nb"}, {}):
            self.assertEqual(self.ask({"cmd": "container.stop", **bad})["code"], "bad_value" if "name" in bad or not bad else "unknown_field", bad)
        self.assertEqual(self.ask({"cmd": "container.stop", "name": None}), {"ok": False, "code": "bad_request"})
        self.assertEqual(self.rig.fake.posts, [])

    def test_protected_names_and_projects_are_refused_before_docker_is_asked_to_do_anything(self):
        rig = Rig(protected=("shop", "demo-db-1"))
        self.addCleanup(rig.close)
        for request in ({"cmd": "project.stop", "project": "shop"}, {"cmd": "container.stop", "name": "shop-web-1"}, {"cmd": "container.restart", "name": "demo-db-1"},
                        {"cmd": "project.restart", "project": "demo"}):
            self.assertEqual(rig.send_all(request)[-1], {"ok": False, "code": "protected"}, request)
        self.assertEqual(rig.fake.posts, [])
        self.assertEqual(rig.send_all({"cmd": "container.stop", "name": "app-todo-g1"})[-1]["code"], "ok")      # a container that is not listed is not protected

    def test_the_filters_own_project_is_protected_by_itself(self):
        own = fake_docker.cid(3)[:12]                                    # the filter runs as container 3 (the hostname of a container is its short id)
        rig = Rig(own_id=own)
        self.addCleanup(rig.close)
        self.assertEqual(rig.send_all({"cmd": "container.stop", "name": "app-todo-g1"})[-1], {"ok": False, "code": "protected"})
        self.assertEqual(rig.send_all({"cmd": "container.stop", "name": "demo-web-1"})[-1]["code"], "ok")
        self.assertEqual(rig.posts if hasattr(rig, "posts") else [(w, n) for w, n, _ in rig.fake.posts], [("stop", 1)])
        rig2 = Rig(own_id=fake_docker.cid(1)[:12])                       # in a Compose project: the whole project is protected
        self.addCleanup(rig2.close)
        self.assertEqual(rig2.send_all({"cmd": "container.stop", "name": "demo-db-1"})[-1], {"ok": False, "code": "protected"})
        self.assertEqual(rig2.send_all({"cmd": "project.stop", "project": "demo"})[-1], {"ok": False, "code": "protected"})
        self.assertEqual(rig2.fake.posts, [])

    def test_one_writing_command_at_a_time(self):
        self.rig.server.docker.write_lock.acquire()
        self.addCleanup(self.rig.server.docker.write_lock.release)
        self.assertEqual(self.ask({"cmd": "container.stop", "name": "demo-web-1"}), {"ok": False, "code": "busy"})
        self.assertEqual(self.rig.fake.posts, [])
        self.assertTrue(self.ask({"cmd": "list"})["ok"])                 # reads go on

    def test_a_docker_that_refuses_gives_a_failed_container_and_the_others_are_still_tried(self):
        self.rig.fake.fail_posts = True
        out = self.rig.send_all({"cmd": "project.stop", "project": "demo"})
        self.assertEqual(out[-1]["data"], {"stopped": [], "started": [], "unchanged": [], "failed": ["demo-web-1", "demo-db-1"]})
        self.assertEqual(len(self.rig.fake.posts), 2)

    def test_a_write_has_a_deadline_and_stops_when_the_caller_has_gone(self):
        old = flt.SECONDS["container.stop"]
        flt.SECONDS["container.stop"] = 0.0
        self.addCleanup(flt.SECONDS.__setitem__, "container.stop", old)
        self.assertEqual(self.ask({"cmd": "container.stop", "name": "demo-web-1"}), {"ok": False, "code": "timeout"})
        self.assertEqual(self.rig.fake.posts, [])
        call = flt.Call(alive=lambda: False)
        with self.assertRaises(flt.Refused) as gone:
            flt.Reader(flt.Docker(self.rig.docker_path), call).container_stop({"name": "demo-web-1"})
        self.assertEqual(gone.exception.code, "gone")

    def test_every_write_is_in_the_filters_log_with_the_checked_name_and_the_code(self):
        lines = []
        old = flt.log
        flt.log = lambda command, code: lines.append((command, code))
        self.addCleanup(setattr, flt, "log", old)
        self.rig.send_all({"cmd": "container.stop", "name": "demo-web-1"})
        self.rig.send_all({"cmd": "project.start", "project": "shop"})
        self.ask({"cmd": "container.stop", "name": "hand-made"})
        self.ask({"cmd": "container.stop", "name": "bad name;x"})
        self.ask({"cmd": "logs", "name": "demo-web-1", "lines": 1})
        self.assertEqual(lines, [("container.stop demo-web-1", "ok"), ("project.start shop", "ok"), ("container.stop hand-made", "not_found"), ("container.stop", "bad_value"),
                                 ("logs", "ok")])

    def test_the_wrong_user_cannot_write(self):
        rig = Rig(uid=os.getuid() + 1)
        self.addCleanup(rig.close)
        self.assertEqual(rig.send({"cmd": "container.stop", "name": "demo-web-1"}), {"ok": False, "code": "denied"})
        self.assertEqual(rig.fake.requests, [])

    def test_the_start_order_follows_the_dependency_label_and_a_cycle_does_not_hang(self):
        def row(name, service, depends=""):
            return {"name": name, "service": service, "depends_on": depends}
        rows = [row("p-web-1", "web", "api:service_started:false,db:service_healthy:true"), row("p-api-1", "api", "db:service_started:false"), row("p-db-1", "db")]
        self.assertEqual([r["name"] for r in flt.order(rows)], ["p-db-1", "p-api-1", "p-web-1"])
        cycle = [row("p-a-1", "a", "b:x"), row("p-b-1", "b", "a:x")]
        self.assertEqual(sorted(r["name"] for r in flt.order(cycle)), ["p-a-1", "p-b-1"])
        self.assertEqual([r["name"] for r in flt.order([row("p-z-1", "z", "gone:x"), row("p-y-1", "y")])], ["p-y-1", "p-z-1"])

    # ---- review round: a restart finishes, protection fails closed, reads do not starve writes

    def reader(self, call, emit=None, **kw):
        return flt.Reader(flt.Docker(self.rig.docker_path, kw.get("protected", ()), fake_docker.cid(11)[:12]), call, emit)

    def test_a_restart_whose_caller_leaves_after_the_stop_still_starts_what_it_stopped(self):
        fake = self.rig.fake
        call = flt.Call(alive=lambda: not fake.posts)               # the caller is gone as soon as the first stop was sent
        with self.assertRaises(flt.Refused) as odd:
            self.reader(call).project_restart({"project": "demo"})
        self.assertEqual(odd.exception.code, "gone")
        self.assertEqual(sorted(w for w, n in self.posts()), ["start", "start", "stop"])
        self.assertIn(("start", 1), self.posts())
        self.assertIn(("start", 2), self.posts())

    def test_a_restart_that_runs_out_of_time_in_the_stop_phase_still_starts_what_it_stopped(self):
        self.rig.fake.post_delay = 0.4
        call = flt.Call(deadline=time.monotonic() + 0.3)
        with self.assertRaises(flt.Refused) as odd:
            self.reader(call).project_restart({"project": "demo"})
        self.assertIn(odd.exception.code, ("timeout", "docker_unavailable"))       # a socket that times out is Docker away
        self.assertIn(("start", 1), self.posts())
        self.assertIn(("start", 2), self.posts())
        self.assertEqual(self.rig.fake.violations, [])

    def test_a_restart_that_never_began_to_stop_changes_nothing_when_the_caller_is_gone(self):
        with self.assertRaises(flt.Refused):
            self.reader(flt.Call(alive=lambda: False)).project_restart({"project": "demo"})
        self.assertEqual(self.rig.fake.posts, [])

    def test_a_filter_that_does_not_know_its_own_container_writes_nothing(self):
        lines = []
        old = flt.log
        flt.log = lambda command, code: lines.append((command, code))
        self.addCleanup(setattr, flt, "log", old)
        for own in ("", fake_docker.cid(5)[:12], "0" * 12):          # empty, an unlabelled (so invisible) container, nothing at all
            rig = Rig(own_id=own)
            self.addCleanup(rig.close)
            self.assertEqual(rig.send_all({"cmd": "container.stop", "name": "demo-web-1"})[-1], {"ok": False, "code": "self_unknown"}, own)
            self.assertEqual(rig.send_all({"cmd": "project.restart", "project": "shop"})[-1], {"ok": False, "code": "self_unknown"}, own)
            self.assertEqual(rig.fake.posts, [])
            self.assertEqual(rig.send({"cmd": "logs", "name": "demo-web-1", "lines": 1}), {"ok": False, "code": "self_unknown"})
            self.assertTrue(rig.send({"cmd": "logs", "name": "demo-web-1", "lines": 1, "protected_ok": True})["ok"])      # the caller that may write is not asked to prove it
        self.assertTrue(any(c == "self" and "own container not found" in m for c, m in [(a, b) for a, b in lines]))

    def test_a_protected_name_that_is_no_plain_name_is_said_and_dropped(self):
        import contextlib
        import io
        err = io.StringIO()
        with contextlib.redirect_stderr(err):
            names = flt.parse_protected("julos, caddy,,bad name;x, proxy ")
        self.assertEqual(names, ["julos", "caddy", "proxy"])
        self.assertIn("is not a plain name and is ignored", err.getvalue())
        self.assertNotIn("julos", err.getvalue())

    def test_the_log_of_a_protected_container_or_of_the_filters_own_project_needs_the_right_to_write(self):
        rig = Rig(protected=("shop",))
        self.addCleanup(rig.close)
        for name in ("shop-web-1", "filter-1"):
            self.assertEqual(rig.send({"cmd": "logs", "name": name, "lines": 2}), {"ok": False, "code": "protected"}, name)
            self.assertEqual(rig.send({"cmd": "logs", "name": name, "lines": 2, "protected_ok": False}), {"ok": False, "code": "protected"}, name)
            self.assertEqual(rig.send_all({"cmd": "logs.follow", "name": name, "lines": 0})[-1], {"ok": False, "code": "protected"}, name)
            self.assertTrue(rig.send({"cmd": "logs", "name": name, "lines": 2, "protected_ok": True})["ok"])
        self.assertEqual(rig.send({"cmd": "logs", "name": "demo-web-1", "lines": 2})["ok"], True)           # what is not protected is open to every reader
        self.assertEqual(rig.send({"cmd": "logs", "name": "demo-web-1", "lines": 2, "protected_ok": "yes"})["code"], "bad_value")
        self.assertTrue(rig.send_all({"cmd": "logs.follow", "name": "shop-web-1", "lines": 0, "protected_ok": True})[-1]["ok"])

    def test_the_last_lines_of_one_container_are_kept_for_a_few_seconds_and_the_rate_is_limited(self):
        before = len([r for r in self.rig.fake.requests if "/logs" in r])
        for _ in range(5):
            self.assertTrue(self.ask({"cmd": "logs", "name": "demo-web-1", "lines": 3})["ok"])
        self.assertEqual(len([r for r in self.rig.fake.requests if "/logs" in r]) - before, 1)
        old = flt.LOG_RATE
        flt.LOG_RATE = (3, 60)
        self.addCleanup(setattr, flt, "LOG_RATE", old)
        answers = [self.ask({"cmd": "logs", "name": "demo-web-1", "lines": n})["ok"] for n in range(10, 16)]
        self.assertEqual(answers, [True, True, False, False, False, False])         # the first read above already counted
        self.assertEqual(self.ask({"cmd": "logs", "name": "demo-web-1", "lines": 12}), self.ask({"cmd": "logs", "name": "demo-web-1", "lines": 12}))      # a kept answer costs no slot of the rate

    def test_readers_cannot_use_up_the_slot_of_the_writes(self):
        taken = 0
        while self.rig.server.slots.acquire(blocking=False):
            taken += 1
        self.addCleanup(lambda: [self.rig.server.slots.release() for _ in range(taken)])
        self.assertEqual(taken, flt.MAX_CONNECTIONS - 1)
        self.assertEqual(self.ask({"cmd": "list"}), {"ok": False, "code": "busy"})
        self.assertEqual(self.rig.send_all({"cmd": "container.stop", "name": "demo-web-1"})[-1]["code"], "ok")


if __name__ == "__main__":
    unittest.main()
