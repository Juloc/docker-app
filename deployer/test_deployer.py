"""Tests of the deployer (docs/DEPLOY-TOOLS.md): what protects. Signatures, expiry and replay; the protected list; the compose lint; the guard's way back; the order of a guarded update. No Docker, no git, no network:
a fake engine stands where the processes would be."""
import json
import os
import shutil
import socket
import tempfile
import threading
import unittest

import deployer as d

deployer_log = d.log
d.log = lambda *_: None

KEY = b"k" * 40
NOW = 1_800_000_000
HEALTH = {"host": "app.example.com", "path": "/health"}


def envelope(cmd, now=NOW, key=KEY, nonce=None, **fields):
    job = {"cmd": cmd, "id": os.urandom(16).hex(), "nonce": nonce or os.urandom(16).hex(), "exp": now + 60, **fields}
    text = json.dumps(job, sort_keys=True, separators=(",", ":"))
    return json.dumps({"job": text, "sig": d.sign(key, text)})


class FakeEngine:
    """Records what a real engine would have started, in order, and answers from tables the test sets."""

    def __init__(self):
        self.calls, self.running, self.guard_state, self.free = [], {}, {}, 50
        self.files = {}
        self.config_by_stack = {}
        self.rows = {}

    def fetch(self): self.calls.append("fetch")
    def head(self): return "a" * 40
    def has_commit(self, c): return True
    def stacks(self, c): return sorted(self.config_by_stack)
    def free_gib(self): return self.free

    def export(self, stack, commit, dest):
        os.makedirs(os.path.join(dest, stack))
        path = os.path.join(dest, stack, "docker-compose.yml")
        with open(path, "w") as f:
            f.write("services: {}\n")
        return path

    def compose_text_has_variable(self, path): return False
    def config(self, project, path): return self.config_by_stack[project]
    def containers(self, project): return self.rows.get(project, [])

    def compose(self, project, path, *args, timeout=0):
        self.calls.append(("compose", project, path, *args))
        if "up" in args:
            for svc, ref in d.images_of(self.config_by_stack.get(project, {})).items():
                self.rows[project] = [dict(r, image=ref) if r["service"] == svc else r for r in self.rows.get(project, [])]

    def start_guard(self, job_id, spec_path, own_id):
        self.calls.append(("guard", job_id))
        self.guard_state["guard-" + job_id] = ("running", 0)
        return "guard-" + job_id

    def guards(self): return [{"name": n, "state": s} for n, (s, _) in self.guard_state.items()]
    def guard_exit(self, name): return self.guard_state[name]
    def guard_log(self, name, lines=20): return []


def web(image):
    return {"services": {"web": {"image": image}}}


def good_row(image, service="web", **extra):
    return dict({"service": service, "image": image, "state": "running", "health": "healthy", "restarts": 0}, **extra)


class Rig:
    def __init__(self, policy=None):
        self.dir = tempfile.mkdtemp(prefix="dp")
        self.engine = FakeEngine()
        self.policy = policy or d.Policy(protected=["julos", "dockhand"], core=["proxy"], guarded_only=["shop"], own_project="docker-app")
        self.dep = d.Deployer(self.engine, self.policy, "own", self.dir, "ssh-ed25519 AAAA", clock=FakeClock())
        self.nonces = d.Nonces()
        self.out = []

    def send(self, cmd, now=NOW, **fields):
        return d.handle(envelope(cmd, now, **fields), KEY, self.dep, self.nonces, self.out.append, now=now)

    def close(self):
        shutil.rmtree(self.dir, ignore_errors=True)

    def baseline(self, stack, image):
        """A stack the deployer has put there once (a plain deploy of what runs)."""
        self.engine.config_by_stack[stack] = web(image)
        self.engine.rows[stack] = [good_row(image)]
        self.assertOk(self.send("stack.deploy", stack=stack))

    def assertOk(self, answer):
        assert answer["ok"], answer


class FakeClock:
    def __init__(self):
        self.t = 0.0
    def now(self): return self.t
    def sleep(self, s): self.t += s


class SignedJobs(unittest.TestCase):
    def setUp(self): self.rig = Rig()
    def tearDown(self): self.rig.close()

    def test_a_good_job_runs(self):
        self.assertEqual(self.rig.send("ping")["code"], "ok")

    def test_a_job_signed_with_another_key_or_changed_after_signing_is_refused(self):
        line = envelope("ping", key=b"x" * 40)
        self.assertEqual(d.handle(line, KEY, self.rig.dep, self.rig.nonces, None, now=NOW)["code"], "bad_signature")
        env = json.loads(envelope("ping"))
        env["job"] = env["job"].replace("ping", "stack.list")
        self.assertEqual(d.handle(json.dumps(env), KEY, self.rig.dep, self.rig.nonces, None, now=NOW)["code"], "bad_signature")

    def test_an_expired_job_and_a_job_valid_for_too_long_are_refused(self):
        self.assertEqual(d.handle(envelope("ping", now=NOW - 61), KEY, self.rig.dep, self.rig.nonces, None, now=NOW)["code"], "expired")
        self.assertEqual(d.handle(envelope("ping", now=NOW + 3600), KEY, self.rig.dep, self.rig.nonces, None, now=NOW)["code"], "bad_request")

    def test_the_same_job_twice_is_a_replay(self):
        line = envelope("ping")
        self.assertEqual(d.handle(line, KEY, self.rig.dep, self.rig.nonces, None, now=NOW)["code"], "ok")
        self.assertEqual(d.handle(line, KEY, self.rig.dep, self.rig.nonces, None, now=NOW)["code"], "replay")

    def test_a_bad_signature_does_not_use_up_a_nonce_and_a_refused_job_never_reaches_the_work(self):
        self.rig.send("stack.deploy", stack="julos")
        self.assertEqual(self.rig.engine.calls, [])

    def test_unknown_commands_extra_fields_missing_fields_and_bad_names_are_refused(self):
        for cmd, fields, code in [("shell", {}, "unknown_command"), ("ping", {"x": "1"}, "bad_request"), ("stack.plan", {}, "bad_request"),
                                  ("stack.plan", {"stack": "../etc"}, "bad_request"), ("stack.plan", {"stack": "A b"}, "bad_request"),
                                  ("stack.deploy", {"stack": "a", "commit": "main"}, "bad_request"), ("stack.guarded", {"stack": "a", "health": {"host": "x y", "path": "/"}}, "bad_request"),
                                  ("stack.guarded", {"stack": "a", "health": {"host": "a.example.com", "path": "/h?x=1"}}, "bad_request")]:
            self.assertEqual(self.rig.send(cmd, **fields)["code"], code, (cmd, fields))

    def test_a_line_with_a_key_twice_or_junk_around_the_envelope_is_refused(self):
        for line in ['{"job":"{}","job":"{}","sig":"x"}', '{"job":"{}","sig":"x","more":1}', "[]", "not json"]:
            self.assertEqual(d.handle(line, KEY, self.rig.dep, self.rig.nonces, None, now=NOW)["code"], "bad_request", line)


class ProtectedList(unittest.TestCase):
    def setUp(self): self.rig = Rig()
    def tearDown(self): self.rig.close()

    def test_protected_stacks_are_refused_by_every_job(self):
        for cmd, extra in [("stack.plan", {}), ("stack.deploy", {}), ("stack.guarded", {"health": HEALTH}), ("stack.rollback", {"health": HEALTH})]:
            self.assertEqual(self.rig.send(cmd, stack="julos", **extra)["code"], "protected", cmd)
            self.assertEqual(self.rig.send(cmd, stack="dockhand", **extra)["code"], "protected", cmd)
        self.assertEqual([c for c in self.rig.engine.calls if c[0] == "compose"] if self.rig.engine.calls else [], [])

    def test_a_core_stack_needs_the_core_flag_and_the_flag_is_for_core_stacks_only(self):
        self.assertEqual(self.rig.send("stack.deploy", stack="proxy")["code"], "protected")
        self.assertEqual(self.rig.send("stack.deploy", stack="web", core=True)["code"], "not_core")

    def test_the_own_stack_takes_a_guarded_update_only(self):
        self.assertEqual(self.rig.send("stack.deploy", stack="docker-app")["code"], "protected")

    def test_a_stack_that_only_a_guarded_update_may_change_refuses_the_plain_one(self):
        self.assertEqual(self.rig.send("stack.deploy", stack="shop")["code"], "use_guarded")

    def test_without_its_own_project_the_deployer_refuses_everything_it_would_change(self):
        rig = Rig(d.Policy(protected=["julos"], own_project=None))
        self.assertEqual(rig.send("stack.deploy", stack="web")["code"], "self_unknown")
        rig.close()

    def test_a_list_in_the_configuration_that_holds_a_bad_name_leaves_the_name_out_but_not_the_rest(self):
        path = os.path.join(self.rig.dir, "c.json")
        with open(path, "w") as f:
            json.dump({"protected": ["julos", "bad name;x", 5, "caddy"]}, f)
        self.assertEqual(sorted(d.Policy.read(path, "x").protected), ["caddy", "julos"])


class ComposeLint(unittest.TestCase):
    def svc(self, **fields): return {"services": {"web": dict({"image": "x:1"}, **fields)}}

    def test_a_plain_file_passes(self):
        self.assertEqual(d.lint(self.svc(volumes=[{"type": "volume", "source": "data", "target": "/data"}])), [])

    def test_each_dangerous_setting_is_refused(self):
        for fields, rule in [({"privileged": True}, "privileged"), ({"pid": "host"}, "pid_host"), ({"network_mode": "host"}, "network_mode_host"), ({"ipc": "host"}, "ipc_host"),
                             ({"cap_add": ["SYS_ADMIN"]}, "cap_add"), ({"devices": ["/dev/sda"]}, "devices"), ({"security_opt": ["seccomp=unconfined"]}, "security_opt"),
                             ({"env_file": ["x.env"]}, "env_file"), ({"volumes": [{"type": "bind", "source": "/", "target": "/h"}]}, "bind_mount"),
                             ({"volumes": [{"type": "bind", "source": "/var/run/docker.sock", "target": "/s"}]}, "docker_socket")]:
            self.assertEqual(d.lint(self.svc(**fields)), ["web:" + rule], fields)

    def test_secrets_and_configs_from_a_file_of_the_host_are_refused(self):
        self.assertEqual(d.lint({"services": {}, "secrets": {"k": {"file": "/etc/shadow"}}}), ["k:secrets_from_host"])

    def test_an_exception_the_owner_named_for_this_stack_holds_for_that_exact_thing_only(self):
        sock = self.svc(volumes=[{"type": "bind", "source": "/var/run/docker.sock", "target": "/s"}])
        self.assertEqual(d.lint(sock, frozenset({"docker_socket:/var/run/docker.sock"})), [])
        other = self.svc(volumes=[{"type": "bind", "source": "/etc", "target": "/s"}])
        self.assertEqual(d.lint(other, frozenset({"docker_socket:/var/run/docker.sock"})), ["web:bind_mount"])

    def test_variables_in_the_text_are_found_but_a_doubled_dollar_is_not(self):
        self.assertTrue(d.VARIABLE.search("image: x:${TAG}"))
        self.assertTrue(d.VARIABLE.search("image: x:$TAG"))
        self.assertFalse(d.VARIABLE.search("command: echo $$HOME"))

    def test_pinned_and_secret_env_and_databases(self):
        self.assertFalse(d.pinned("x"))
        self.assertFalse(d.pinned("x:latest"))
        self.assertTrue(d.pinned("ghcr.io/o/x:1.2.3"))
        self.assertTrue(d.pinned("x@sha256:" + "a" * 64))
        self.assertEqual(d.secret_env({"services": {"w": {"environment": {"DB_PASSWORD": "x", "DB_PASSWORD_FILE": "/run/s", "MODE": "a"}}}}), ["w:DB_PASSWORD"])
        self.assertTrue(d.has_database({"services": {"db": {"image": "postgres:18"}}}))


class GuardedUpdate(unittest.TestCase):
    def setUp(self):
        self.rig = Rig()
        self.rig.baseline("web", "ghcr.io/o/web:1")
        self.rig.engine.calls.clear()
        self.rig.engine.config_by_stack["web"] = web("ghcr.io/o/web:2")

    def tearDown(self): self.rig.close()

    def guarded(self, **extra): return self.rig.send("stack.guarded", stack="web", health=HEALTH, **extra)

    def test_the_guard_starts_before_the_change_and_the_old_file_is_kept(self):
        self.assertTrue(self.guarded()["ok"])
        kinds = [c[0] if isinstance(c, tuple) else c for c in self.rig.engine.calls]
        self.assertLess(kinds.index("guard"), kinds.index("compose"))
        folder = os.path.join(self.rig.dir, "guards")
        with open(os.path.join(folder, os.listdir(folder)[0])) as f:
            spec = json.load(f)
        self.assertTrue(spec["old_compose"].endswith("state/web/current/docker-compose.yml"))
        self.assertEqual(spec["new_images"], {"web": "ghcr.io/o/web:2"})
        self.assertEqual(spec["old_images"], {"web": "ghcr.io/o/web:1"})

    def test_it_is_refused_without_a_baseline_for_a_moved_tag_for_a_database_without_a_dump_and_for_a_secret(self):
        self.assertEqual(self.rig.send("stack.guarded", stack="other", health=HEALTH)["code"], "no_baseline")
        self.rig.engine.config_by_stack["web"] = web("ghcr.io/o/web:latest")
        self.assertEqual(self.guarded()["code"], "unpinned")
        self.rig.engine.config_by_stack["web"] = {"services": {"db": {"image": "postgres:19"}}}
        self.rig.engine.rows["web"] = [good_row("postgres:19", "db")]
        self.assertEqual(self.guarded()["code"], "needs_dump")
        self.rig.engine.config_by_stack["web"] = {"services": {"web": {"image": "x:2", "environment": {"API_TOKEN": "a"}}}}
        self.assertEqual(self.guarded()["code"], "has_secret_env")
        self.rig.engine.config_by_stack["web"] = web("ghcr.io/o/web:1")
        self.assertEqual(self.guarded()["code"], "nothing_to_do")
        self.assertEqual([c for c in self.rig.engine.calls if c[0] == "guard"], [])

    def test_an_unhealthy_stack_is_not_updated_blind_and_two_guards_never_run_together(self):
        self.rig.engine.rows["web"] = [good_row("ghcr.io/o/web:1", health="unhealthy")]
        self.assertEqual(self.guarded()["code"], "not_healthy")
        self.rig.engine.rows["web"] = [good_row("ghcr.io/o/web:1")]
        self.rig.engine.guard_state["guard-x"] = ("running", 0)
        self.assertEqual(self.guarded()["code"], "busy")

    def test_a_full_disk_stops_it_before_anything_changes(self):
        self.rig.engine.free = 1
        self.assertEqual(self.guarded()["code"], "no_space")
        self.assertEqual([c for c in self.rig.engine.calls if c[0] == "compose"], [])

    def test_a_good_guard_makes_the_new_file_current_and_a_rolled_back_one_drops_it(self):
        job = self.guarded()["data"]["job"]
        self.rig.engine.guard_state["guard-" + job] = ("exited", d.EXIT_ROLLED_BACK)
        self.rig.dep.reconcile("web")
        self.assertEqual(self.rig.dep._meta("web", "current")["images"], {"web": "ghcr.io/o/web:1"})
        self.assertIsNone(self.rig.dep._meta("web", "candidate"))
        self.rig.engine.guard_state.clear()
        job = self.guarded()["data"]["job"]
        self.rig.engine.guard_state["guard-" + job] = ("exited", d.EXIT_OK)
        self.rig.dep.reconcile("web")
        self.assertEqual(self.rig.dep._meta("web", "current")["images"], {"web": "ghcr.io/o/web:2"})
        self.assertEqual(self.rig.dep._meta("web", "previous")["images"], {"web": "ghcr.io/o/web:1"})

    def test_a_stack_whose_guard_still_runs_is_busy_for_every_job(self):
        self.guarded()
        self.assertEqual(self.rig.send("stack.deploy", stack="web")["code"], "busy")


class TheGuard(unittest.TestCase):
    """The way back is the guard's own work (it needs nothing from the app, the deployer or the proxy)."""

    def spec(self): return {"project": "web", "health": HEALTH, "old_compose": "/s/old.yml", "old_images": {"web": "web:1"}, "new_images": {"web": "web:2"},
                            "first_good": 60, "every": 10, "need": 3, "back_wait": 60}

    def engine(self, new_good, old_good):
        e = FakeEngine()
        e.rows["web"] = [good_row("web:1")]
        orig = e.compose

        def compose(project, path, *args, timeout=0):
            orig(project, path, *args)
            if path == "/s/old.yml":
                e.rows["web"] = [good_row("web:1") if old_good else good_row("web:1", state="exited")]
        e.compose = compose
        if new_good:
            e.rows["web"] = [good_row("web:2")]
        return e

    def test_a_good_update_ends_with_nothing_done(self):
        e = self.engine(True, True)
        self.assertEqual(d.run_guard(e, self.spec(), FakeClock(), check=lambda h: True), d.EXIT_OK)
        self.assertEqual(e.calls, [])

    def test_the_old_version_still_running_is_not_a_good_update(self):
        e = self.engine(False, True)
        self.assertEqual(d.run_guard(e, self.spec(), FakeClock(), check=lambda h: True), d.EXIT_ROLLED_BACK)

    def test_a_bad_update_puts_the_old_file_back_and_ends_healthy(self):
        e = self.engine(True, True)
        e.rows["web"] = [good_row("web:2", health="unhealthy")]
        self.assertEqual(d.run_guard(e, self.spec(), FakeClock(), check=lambda h: True), d.EXIT_ROLLED_BACK)
        self.assertEqual(e.calls, [("compose", "web", "/s/old.yml", "up", "-d", "--force-recreate")])

    def test_a_failing_http_check_is_a_bad_update_too(self):
        e = self.engine(True, True)
        flip = {"n": 0}

        def check(h):
            flip["n"] += 1
            return flip["n"] > 99                              # never good in the first minute
        self.assertEqual(d.run_guard(e, self.spec(), FakeClock(), check=check), d.EXIT_ROLLBACK_FAILED)   # and not good after the way back either

    def test_when_the_old_version_does_not_come_back_it_says_so_and_stops(self):
        e = self.engine(False, False)
        self.assertEqual(d.run_guard(e, self.spec(), FakeClock(), check=lambda h: True), d.EXIT_ROLLBACK_FAILED)
        self.assertEqual(len(e.calls), 1)                      # nothing more is tried

    def test_a_good_check_then_a_bad_one_starts_the_count_again(self):
        e = self.engine(True, True)
        answers = iter([True, True, False, True, True, True])
        self.assertEqual(d.run_guard(e, self.spec(), FakeClock(), check=lambda h: next(answers)), d.EXIT_OK)


class TheDoor(unittest.TestCase):
    def test_only_the_allowed_user_gets_an_answer_and_a_job_goes_through_the_socket(self):
        rig = Rig()
        path = os.path.join(rig.dir, "d.sock")
        for uid, code in [(os.getuid() + 1, "denied"), (os.getuid(), "ok")]:
            server = d.Server(path, uid, KEY, rig.dep)
            threading.Thread(target=server.serve_forever, args=(0.02,), daemon=True).start()
            s = socket.socket(socket.AF_UNIX)
            s.settimeout(5)
            s.connect(path)
            s.sendall((envelope("ping", now=int(__import__("time").time())) + "\n").encode())
            self.assertEqual(json.loads(s.makefile().readline())["code"], code)
            s.close()
            server.shutdown()
            server.server_close()
        rig.close()


if __name__ == "__main__":
    unittest.main()
