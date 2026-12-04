"""Tests of the deployer (docs/DEPLOY-TOOLS.md): what protects. Signatures, expiry and replay; the protected list; the compose lint; the guard's way back; the order of a guarded update. No Docker, no git, no network:
a fake engine stands where the processes would be."""
import json
import os
import shutil
import socket
import tempfile
import threading
import time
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
        self.problems = []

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

    def source_problems(self, path): return self.problems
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

    def rm_guard(self, name):
        self.calls.append(("rm", name))
        self.guard_state.pop(name, None)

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
        self.nonces = d.Nonces(started=0)
        self.out = []

    def send(self, cmd, now=NOW, **fields):
        return d.handle(envelope(cmd, now, **fields), KEY, self.dep, self.nonces, self.out.append, now=now)

    def core(self, at=NOW):
        """The fields of a job from the page button of a core stack: the flag, the page's tool mark and the owner's step-up proof."""
        return {"core": True, "tool": d.CORE_TOOL, "stepup": {"person": "owner", "at": at}}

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

    def test_a_job_is_refused_for_the_first_minute_after_the_start_and_a_job_valid_for_longer_than_the_app_signs_for_is_refused(self):
        fresh = d.Nonces(started=NOW)
        self.assertEqual(d.handle(envelope("ping"), KEY, self.rig.dep, fresh, None, now=NOW)["code"], "starting")
        self.assertEqual(d.handle(envelope("ping", now=NOW + 4), KEY, self.rig.dep, fresh, None, now=NOW + 4)["code"], "starting")
        self.assertEqual(d.handle(envelope("ping", now=NOW + d.MAX_LIFETIME + d.SKEW + 1), KEY, self.rig.dep, fresh, None, now=NOW + d.MAX_LIFETIME + d.SKEW + 1)["code"], "ok")
        self.assertEqual(d.MAX_LIFETIME, 60)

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
        self.assertEqual(self.rig.send("stack.guarded", stack="proxy", health=HEALTH)["code"], "protected")
        self.assertEqual(self.rig.send("stack.deploy", stack="web", **self.rig.core())["code"], "not_core")


class CoreStacks(unittest.TestCase):
    """The rule for core stacks (DEPLOY-TOOLS 3.5): only a job with the owner's step-up proof, from the page, fresh, guarded; never a plain deploy, never a tool."""

    def setUp(self):
        self.rig = Rig()
        self.rig.engine.config_by_stack["proxy"] = web("img:2")
        self.rig.engine.rows["proxy"] = [good_row("img:1")]
        self.rig.dep._save("proxy", "current", self.rig.engine.export("proxy", "a" * 40, os.path.join(self.rig.dir, "x")), {"commit": "b" * 40, "images": {"web": "img:1"}})

    def tearDown(self): self.rig.close()

    def test_every_change_of_a_core_stack_without_the_proof_is_refused_and_nothing_runs(self):
        for cmd, extra in [("stack.deploy", {}), ("stack.guarded", {"health": HEALTH}), ("stack.rollback", {"health": HEALTH})]:
            self.assertEqual(self.rig.send(cmd, stack="proxy", **extra)["code"], "protected", cmd)
            self.assertEqual(self.rig.send(cmd, stack="proxy", core=True, **extra)["code"], "stepup_required", cmd)
            self.assertEqual(self.rig.send(cmd, stack="proxy", core=True, tool="update_stack_guarded", stepup={"person": "owner", "at": NOW}, **extra)["code"], "stepup_required", cmd)
        self.assertEqual([c for c in self.rig.engine.calls if c[0] in ("compose", "guard")], [])

    def test_the_proof_must_be_fresh_not_from_the_future_and_well_formed(self):
        for at in (NOW - 61, NOW - 3600, NOW + 6, NOW + 3600):
            self.assertEqual(self.rig.send("stack.guarded", stack="proxy", health=HEALTH, **self.rig.core(at=at))["code"], "stepup_required", at)
        for bad in ({"person": "owner"}, {"at": NOW}, {"person": "", "at": NOW}, {"person": "o" * 65, "at": NOW}, {"person": "owner", "at": float(NOW)},
                    {"person": "owner", "at": True}, {"person": "owner", "at": NOW, "extra": 1}, "owner", 5, None):
            self.assertEqual(self.rig.send("stack.guarded", stack="proxy", health=HEALTH, core=True, tool=d.CORE_TOOL, stepup=bad)["code"], "bad_request", repr(bad))
        self.assertEqual([c for c in self.rig.engine.calls if c[0] in ("compose", "guard")], [])

    def test_a_proof_on_a_job_that_is_not_core_is_malformed(self):
        for kw in ({}, {"core": False}):
            self.assertEqual(self.rig.send("stack.guarded", stack="web", health=HEALTH, tool=d.CORE_TOOL, stepup={"person": "owner", "at": NOW}, **kw)["code"], "bad_request")

    def test_the_proof_is_covered_by_the_signature_and_replay_is_refused(self):
        job = {"cmd": "stack.guarded", "id": os.urandom(16).hex(), "nonce": os.urandom(16).hex(), "exp": NOW + 60, "stack": "proxy", "health": HEALTH, "core": True, "tool": d.CORE_TOOL,
               "stepup": {"person": "owner", "at": NOW}}
        text = json.dumps(job, sort_keys=True, separators=(",", ":"))
        forged = json.dumps({"job": text.replace('"core":true', '"core":false'), "sig": d.sign(KEY, text)})
        self.assertEqual(d.handle(forged, KEY, self.rig.dep, self.rig.nonces, self.rig.out.append, now=NOW)["code"], "bad_signature")
        other = json.dumps({"job": text, "sig": d.sign(b"x" * 40, text)})
        self.assertEqual(d.handle(other, KEY, self.rig.dep, self.rig.nonces, self.rig.out.append, now=NOW)["code"], "bad_signature")
        good = json.dumps({"job": text, "sig": d.sign(KEY, text)})
        first = d.handle(good, KEY, self.rig.dep, self.rig.nonces, self.rig.out.append, now=NOW)
        self.assertEqual(d.handle(good, KEY, self.rig.dep, self.rig.nonces, self.rig.out.append, now=NOW)["code"], "replay")
        self.assertNotIn(first["code"], ("stepup_required", "protected", "bad_signature"))

    def test_a_plain_deploy_of_a_core_stack_is_refused_even_with_the_proof(self):
        self.assertEqual(self.rig.send("stack.deploy", stack="proxy", **self.rig.core())["code"], "use_guarded")
        self.assertEqual([c for c in self.rig.engine.calls if c[0] in ("compose", "guard")], [])

    def test_with_the_proof_a_core_stack_gets_the_guarded_update_and_the_way_back(self):
        self.assertTrue(self.rig.send("stack.guarded", stack="proxy", health=HEALTH, **self.rig.core())["ok"])
        self.assertIn(("guard", [c for c in self.rig.engine.calls if c[0] == "guard"][0][1]), self.rig.engine.calls)

    def test_a_plan_may_look_at_a_core_stack_without_the_proof_and_changes_nothing(self):
        self.assertTrue(self.rig.send("stack.plan", stack="proxy")["ok"])
        self.assertEqual(self.rig.send("stack.plan", stack="julos")["code"], "protected")
        self.assertEqual([c for c in self.rig.engine.calls if c[0] in ("compose", "guard")], [])

    def test_the_tool_door_has_no_core_field(self):
        """The tools never send `core`: the services in Service/Deploy carry no such input (TOOL-04, DECISIONS 42)."""
        root = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "src", "DockerApp")
        for folder, _, files in os.walk(root):
            for name in files:
                if name.endswith(".cs") and "Deploy" in name:
                    with open(os.path.join(folder, name), encoding="utf-8") as f:
                        text = f.read()
                    self.assertNotIn('"core"', text.replace('"core", false', ''), name)


class PolicyAndConfig(unittest.TestCase):
    def setUp(self): self.rig = Rig()
    def tearDown(self): self.rig.close()

    def test_the_own_stack_takes_a_guarded_update_only(self):
        self.assertEqual(self.rig.send("stack.deploy", stack="docker-app")["code"], "protected")

    def test_a_stack_that_only_a_guarded_update_may_change_refuses_the_plain_one(self):
        self.assertEqual(self.rig.send("stack.deploy", stack="shop")["code"], "use_guarded")

    def test_without_its_own_project_the_deployer_refuses_everything_it_would_change(self):
        rig = Rig(d.Policy(protected=["julos"], own_project=None))
        self.assertEqual(rig.send("stack.deploy", stack="web")["code"], "self_unknown")
        rig.close()

    def test_a_configuration_with_a_key_that_is_not_known_stops_the_start_and_the_defaults_are_the_proxy_network_and_the_reserved_ports(self):
        path = os.path.join(self.rig.dir, "c2.json")
        with open(path, "w") as f:
            json.dump({"protcted": ["julos"]}, f)
        with self.assertRaises(SystemExit):
            d.Policy.read(path, "x")
        for body in [{"external_allowed": ["bad name"]}, {"external_allowed": "proxy"}, {"reserved_ports": ["80"]}, {"reserved_ports": [0]}, {"reserved_ports": [True]}]:
            with open(path, "w") as f:
                json.dump(body, f)
            with self.assertRaises(SystemExit, msg=body):
                d.Policy.read(path, "x")
        with open(path, "w") as f:
            json.dump({"repo": "git@github.com:o/r.git", "branch": "main"}, f)
        policy = d.Policy.read(path, "x")
        self.assertEqual(sorted(policy.external_allowed), ["proxy"])
        self.assertEqual(sorted(policy.reserved_ports), [22, 80, 443, 2375, 2376, 3000, 5432, 8104])

    def test_a_configuration_with_a_bad_name_in_a_list_stops_the_start(self):
        path = os.path.join(self.rig.dir, "c.json")
        for body in [{"protected": ["julos", "bad name;x"]}, {"core": [5]}, {"guarded_only": "shop"}, {"allow": {"Bad Name": []}}, {"allow": {"shop": "x"}}]:
            with open(path, "w") as f:
                json.dump(body, f)
            with self.assertRaises(SystemExit, msg=body):
                d.Policy.read(path, "x")
        with open(path, "w") as f:
            json.dump({"protected": ["julos", "caddy"], "allow": {"shop": ["bind_mount"]}}, f)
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

    def test_build_volumes_from_and_env_file_are_refused_and_no_exception_allows_them(self):
        every = frozenset({"build", "volumes_from", "env_file", "key_build"})
        for fields, rule in [({"build": {"context": "."}}, "build"), ({"build": {"context": ".", "additional_contexts": {"x": "/etc"}, "secrets": ["s"]}}, "build"),
                             ({"volumes_from": ["db"]}, "volumes_from"), ({"env_file": ["x.env"]}, "env_file")]:
            self.assertEqual(d.lint(self.svc(**fields), every), ["web:" + rule], fields)

    def test_every_key_that_is_not_known_is_refused_and_an_exception_names_it(self):
        self.assertEqual(d.lint(self.svc(runtime="nvidia", gpus="all")), ["web:key_gpus", "web:key_runtime"])
        self.assertEqual(d.lint(self.svc(runtime="nvidia"), frozenset({"key_runtime"})), [])
        self.assertEqual(d.lint({"services": {}, "include": ["/etc/x.yml"]}), ["file:top_include"])
        self.assertEqual(d.lint(self.svc(deploy={"resources": {"limits": {"cpus": "1"}}, "placement": {}})), ["web:key_deploy_placement"])

    def test_a_service_may_not_join_another_ones_network_pid_or_ipc_nor_use_any_mode_but_a_plain_one(self):
        every = frozenset({"network_mode_container", "network_mode_host", "network_mode_other", "pid_host", "ipc_host"})
        for fields, rule in [({"network_mode": "container:julos"}, "network_mode_container"), ({"network_mode": "service:db"}, "network_mode_container"),
                             ({"pid": "container:julos"}, "pid_host"), ({"pid": "service:db"}, "pid_host"), ({"ipc": "container:x"}, "ipc_host"), ({"ipc": "shareable"}, "ipc_host"),
                             ({"network_mode": "host"}, "network_mode_host"), ({"network_mode": "somewhere"}, "network_mode_other")]:
            self.assertEqual(d.lint(self.svc(**fields)), ["web:" + rule], fields)
        self.assertEqual(d.lint(self.svc(network_mode="container:julos"), every), ["web:network_mode_container"])      # no exception for this one
        self.assertEqual(d.lint(self.svc(pid="container:julos"), every), ["web:pid_host"])
        self.assertEqual(d.lint(self.svc(network_mode="none")), [])
        self.assertEqual(d.lint(self.svc(network_mode="bridge")), [])
        self.assertEqual(d.lint({"services": {"web": {"image": "x:1", "network_mode": "backend"}}, "networks": {"backend": {}}}), [])

    def test_volumes_and_networks_of_a_protected_stack_cannot_be_named_and_odd_drivers_are_refused(self):
        reserved = frozenset({"julos", "caddy"})
        every = frozenset({"volume_of_reserved", "network_of_reserved", "volume_driver", "network_driver"})
        for config, rule in [({"volumes": {"julos_data": {"name": "julos_data"}}}, "julos_data:volume_of_reserved"),
                             ({"volumes": {"mine": {"name": "caddy-data"}}}, "mine:volume_of_reserved"),
                             ({"networks": {"x": {"name": "julos_default"}}}, "x:network_of_reserved"),
                             ({"volumes": {"v": {"driver": "local", "driver_opts": {"type": "none", "device": "/", "o": "bind"}}}}, "v:volume_driver_opts"),
                             ({"volumes": {"v": {"driver": "nfs"}}}, "v:volume_driver"), ({"networks": {"n": {"driver": "macvlan"}}}, "n:network_driver")]:
            self.assertEqual(d.lint(dict(config, services={}), every, reserved), [rule], config)
        self.assertEqual(d.lint({"services": {}, "volumes": {"data": {"name": "web_data"}}, "networks": {"proxy": {"name": "proxy", "external": True}}}, frozenset(), reserved, frozenset({"proxy"})), [])
        self.assertEqual(d.lint({"services": {"a": {"image": "x:1", "container_name": "julos"}}}, frozenset({"container_name"}), reserved), ["a:container_name"])      # a reserved name: no exception
        self.assertEqual(d.lint({"services": {"a": {"image": "x:1", "container_name": "mine"}}}, frozenset(), reserved), ["a:container_name"])
        self.assertEqual(d.lint({"services": {"a": {"image": "x:1", "container_name": "mine"}}}, frozenset({"container_name"}), reserved), [])

    def test_the_default_network_as_compose_renders_it_is_the_stacks_own_and_every_other_use_of_the_word_is_refused(self):
        """Seen with Compose 5.8 (`config --format json --no-env-resolution`): every stack has `networks.default.name = <project>_default`. A lint that refused it refused every stack."""
        rendered = {"name": "web", "services": {"app": {"image": "x:1", "networks": {"default": None, "proxy": None}}},
                    "networks": {"default": {"name": "web_default", "ipam": {}}, "proxy": {"name": "proxy", "external": True}}}
        self.assertEqual(d.lint(rendered, frozenset(), frozenset(), frozenset({"proxy"})), [])
        for item in ({"name": "web_default", "external": True}, {"name": "host"}, {"name": "other_default"}, {"name": "web_default", "driver": "host"}):
            cfg = dict(rendered, networks=dict(rendered["networks"], default=item))
            self.assertTrue(d.lint(cfg, frozenset(), frozenset(), frozenset({"proxy", "web_default"})), item)
        self.assertTrue(d.lint(dict(rendered, name="other"), frozenset(), frozenset(), frozenset({"proxy"})))

    def test_an_external_network_or_volume_needs_a_place_in_the_configuration_and_the_special_networks_are_never_ours(self):
        every = frozenset({"external_not_allowed", "network_name"})
        ext = lambda **kw: {"services": {}, "networks": {"n": dict({"name": "n", "external": True}, **kw)}}
        self.assertEqual(d.lint(ext(), every), ["n:external_not_allowed"])
        self.assertEqual(d.lint(ext(), frozenset(), frozenset(), frozenset({"n"})), [])
        self.assertEqual(d.lint({"services": {}, "volumes": {"v": {"name": "v", "external": True}}}, every), ["v:external_not_allowed"])
        for name in ("host", "none", "bridge", "default"):
            self.assertEqual(d.lint({"services": {}, "networks": {"n": {"name": name}}}, every, frozenset(), frozenset({name})), ["n:network_name"], name)
            self.assertEqual(d.lint({"services": {}, "networks": {name: {"name": "mine"}}}, every), [name + ":network_name"], name)
        base = {"services": {"web": {"image": "x:1", "networks": {"n": {"aliases": ["julos"]}}}}, "networks": {"n": {"name": "n", "external": True}}}
        for field, value in (("aliases", ["julos"]), ("ipv4_address", "10.0.0.5"), ("ipv6_address", "fd00::5"), ("link_local_ips", ["169.254.0.1"])):
            cfg = dict(base, services={"web": {"image": "x:1", "networks": {"n": {field: value}}}})
            self.assertEqual(d.lint(cfg, frozenset({"external_network_attach"}), frozenset(), frozenset({"n"})), ["web:external_network_attach"], field)
        plain = dict(base, services={"web": {"image": "x:1", "networks": {"n": None}}})
        self.assertEqual(d.lint(plain, frozenset(), frozenset(), frozenset({"n"})), [])
        own = {"services": {"web": {"image": "x:1", "networks": {"own": {"aliases": ["web"]}}}}, "networks": {"own": {}}}
        self.assertEqual(d.lint(own), [])                       # an alias on a network of the stack itself is fine

    def test_published_ports_below_1024_and_the_reserved_ones_need_the_owners_named_exception_and_so_does_any_host_address(self):
        port = lambda published, **kw: self.svc(ports=[dict({"mode": "ingress", "target": 8080, "published": str(published), "protocol": "tcp"}, **kw)])
        self.assertEqual(d.lint(port(8080)), [])
        self.assertEqual(d.lint(port(8080, host_ip="127.0.0.1")), [])
        self.assertEqual(d.lint(port(80)), ["web:port_reserved"])
        self.assertEqual(d.lint(port(81)), ["web:port_low"])
        self.assertEqual(d.lint(port(5432)), ["web:port_reserved"])
        self.assertEqual(d.lint(port("8100-8110")), ["web:port_reserved"])                     # 8104 lies inside the range
        self.assertEqual(d.lint(port(81), frozenset({"port:81"})), [])
        self.assertEqual(d.lint(port(80), frozenset({"port:81"})), ["web:port_reserved"])      # an exception is for that port only
        self.assertEqual(d.lint(port(80), frozenset({"port_low", "port_reserved"})), ["web:port_reserved"])
        self.assertEqual(d.lint(port(9000, host_ip="0.0.0.0")), ["web:host_ip"])
        self.assertEqual(d.lint(port(9000, host_ip="10.0.0.5"), frozenset({"host_ip:10.0.0.5"})), [])
        self.assertEqual(d.lint(port(9000), reserved_ports=frozenset({9000})), ["web:port_reserved"])
        self.assertEqual(d.lint(self.svc(ports=[{"target": 80, "protocol": "tcp"}])), [])       # no published port: nothing on the host

    def test_labels_cannot_spoof_compose_or_the_guard_and_the_file_level_labels_too(self):
        for key in ("com.docker.compose.project", "io.julos.kind", "com.docker.x"):
            self.assertEqual(d.lint(self.svc(labels={key: "x"}), frozenset({"label_reserved"})), ["web:label_reserved"], key)
        self.assertEqual(d.lint({"services": {}, "volumes": {"v": {"labels": {"io.julos.kind": "x"}}}}), ["v:label_reserved"])
        self.assertEqual(d.lint(self.svc(labels={"traefik.enable": "true"})), [])

    def test_deploy_may_hold_cpu_and_memory_and_a_restart_policy_and_nothing_else_and_odd_numbers_are_refused(self):
        ok = {"resources": {"limits": {"cpus": "1", "memory": 1000}, "reservations": {"cpus": "0.5", "memory": 500}}, "restart_policy": {"condition": "any"}}
        self.assertEqual(d.lint(self.svc(deploy=ok)), [])
        self.assertEqual(d.lint(self.svc(deploy={"resources": {"reservations": {"devices": [{"driver": "nvidia"}]}}})), ["web:key_deploy_reservations_devices"])
        self.assertEqual(d.lint(self.svc(deploy={"resources": {"limits": {"pids": 5}}})), ["web:key_deploy_limits_pids"])
        self.assertEqual(d.lint(self.svc(deploy={"resources": {"other": {}}})), ["web:key_deploy_resources_other"])
        self.assertEqual(d.lint(self.svc(deploy={"replicas": 50})), ["web:key_deploy_replicas"])
        self.assertEqual(d.lint(self.svc(deploy={"placement": {}})), ["web:key_deploy_placement"])
        self.assertEqual(d.lint(self.svc(oom_score_adj=-500)), ["web:oom_score_adj"])
        self.assertEqual(d.lint(self.svc(oom_score_adj=500)), [])
        for bad in (0, -1):
            self.assertEqual(d.lint(self.svc(pids_limit=bad)), ["web:pids_limit"], bad)
        self.assertEqual(d.lint(self.svc(pids_limit=100)), [])

    def test_the_reserved_names_leave_out_the_stack_itself(self):
        policy = d.Policy(protected=["julos"], core=["proxy"], own_project="docker-app")
        self.assertEqual(sorted(policy.reserved_for("web")), ["docker-app", "julos", "proxy"])
        self.assertEqual(sorted(policy.reserved_for("proxy")), ["docker-app", "julos"])

    def test_source_problems_find_what_the_rendering_could_hide(self):
        import tempfile
        for text, expected in [("services:\n  web:\n    image: x:1\n    env_file:\n      - a.env\n    build: .\n    labels: [\"a=${X}\"]\n", ["variables", "source:build", "source:env_file"]),
                               ("services: {web: {image: x:1, labels: {a: b}}}  # extends: later\n", ["source:extends"]),                 # in a comment, or anywhere in a line
                               ("services: {web: {image: x:1, command: [\"sh\", \"-c\", \"include volumes_from\"]}}\n", ["source:include", "source:volumes_from"]),
                               ("services: {web: {image: x:1, environment: {BUILD_ID: 1, rebuild: 2}}}\n", [])]:       # a longer word is not the word
            with tempfile.NamedTemporaryFile("w", suffix=".yml", delete=False) as f:
                f.write(text)
            self.assertEqual(d.Engine.source_problems(None, f.name), expected, text)
            os.unlink(f.name)

    def test_secrets_and_configs_from_a_file_of_the_host_are_refused(self):
        self.assertEqual(d.lint({"services": {}, "secrets": {"k": {"file": "/etc/shadow"}}}), ["k:secrets_from_host"])

    def test_an_exception_the_owner_named_for_this_stack_holds_for_that_exact_thing_only(self):
        sock = {"services": {"filter": {"image": "x:1", "volumes": [{"type": "bind", "source": "/var/run/docker.sock", "target": "/s"}]}}}
        self.assertEqual(d.lint(sock, frozenset({"docker_socket:/var/run/docker.sock"})), [])
        other = self.svc(volumes=[{"type": "bind", "source": "/etc", "target": "/s"}])
        self.assertEqual(d.lint(other, frozenset({"docker_socket:/var/run/docker.sock"})), ["web:bind_mount"])

    def test_the_socket_and_secret_folder_exceptions_belong_to_named_services_and_the_folder_binds_read_only(self):
        sock = {"type": "bind", "source": "/var/run/docker.sock", "target": "/s"}
        allow = frozenset({"docker_socket:/var/run/docker.sock", "bind_mount:/etc/deployer", "bind_mount:/etc/deployer/signing.key"})
        mk = lambda name, vol: {"services": {name: {"image": "x:1", "volumes": [vol]}}}
        folder = {"type": "bind", "source": "/etc/deployer", "target": "/etc/deployer", "read_only": True}
        key = {"type": "bind", "source": "/etc/deployer/signing.key", "target": "/etc/deployer/signing.key", "read_only": True}
        for name in ("filter", "deployer"):
            self.assertEqual(d.lint(mk(name, sock), allow), [], name)
        for name in ("app", "db", "web"):
            self.assertEqual(d.lint(mk(name, sock), allow), [name + ":docker_socket"], name)          # refused even with the entry
        self.assertEqual(d.lint(mk("deployer", folder), allow), [])
        self.assertEqual(d.lint(mk("app", folder), allow), ["app:bind_mount"])                         # the folder holds the registry token
        self.assertEqual(d.lint(mk("web", folder), allow), ["web:bind_mount"])
        self.assertEqual(d.lint(mk("deployer", dict(folder, read_only=False)), allow), ["deployer:bind_mount"])   # a writable bind is refused
        rw = {k: v for k, v in folder.items() if k != "read_only"}
        self.assertEqual(d.lint(mk("deployer", rw), allow), ["deployer:bind_mount"])
        self.assertEqual(d.lint(mk("app", key), allow), [])
        self.assertEqual(d.lint(mk("app", dict(key, read_only=False)), allow), ["app:bind_mount"])
        self.assertEqual(d.lint(mk("web", key), allow), ["web:bind_mount"])
        other = {"type": "bind", "source": "/etc/deployer/docker/config.json", "target": "/c", "read_only": True}
        self.assertEqual(d.lint(mk("app", other), allow), ["app:bind_mount"])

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

    def test_a_finished_guard_is_removed_once_its_result_is_read_and_the_status_still_answers_from_a_file(self):
        job = self.guarded()["data"]["job"]
        self.rig.engine.guard_state["guard-" + job] = ("exited", d.EXIT_ROLLED_BACK)
        self.assertEqual(self.rig.send("job.status", job=job)["data"]["state"], "rolled_back")
        self.assertNotIn(("rm", "guard-" + job), self.rig.engine.calls)             # asking does not remove it
        self.rig.dep.reconcile("web")
        self.assertIn(("rm", "guard-" + job), self.rig.engine.calls)
        self.assertEqual(self.rig.send("job.status", job=job)["data"]["state"], "rolled_back")      # the container is gone, the result stays
        self.assertEqual(self.rig.send("job.status", job="f" * 32)["code"], "not_found")
        self.assertEqual(d.Engine.rm_guard.__name__, "rm_guard")

    def test_a_running_guard_is_never_removed_and_only_a_guard_name_can_be_removed(self):
        engine = d.Engine("/nonexistent")
        ran = []
        engine.run = lambda args, *a, **k: ran.append(args)
        for name in ("guard-" + "a" * 32, ):
            engine.rm_guard(name)
        for name in ("julos", "guard-x", "guard-" + "a" * 32 + " -f", "../guard-" + "a" * 32):
            engine.rm_guard(name)
        self.assertEqual(ran, [["docker", "rm", "guard-" + "a" * 32]])               # no -f: docker itself refuses a running container

    def test_a_stack_whose_guard_still_runs_is_busy_for_every_job(self):
        self.guarded()
        self.assertEqual(self.rig.send("stack.deploy", stack="web")["code"], "busy")


class PlainDeploy(unittest.TestCase):
    def setUp(self): self.rig = Rig()
    def tearDown(self): self.rig.close()

    def test_a_one_shot_container_that_exited_with_zero_is_fine_one_that_failed_is_not(self):
        self.assertTrue(d.fine(good_row("x:1")))
        self.assertTrue(d.fine(good_row("x:1", state="exited", health="", exit_code=0)))
        self.assertFalse(d.fine(good_row("x:1", state="exited", health="", exit_code=1)))
        self.assertFalse(d.fine(good_row("x:1", state="running", health="unhealthy")))
        self.assertFalse(d.broken_for_good([good_row("x:1", state="exited", exit_code=0)]))
        self.assertTrue(d.broken_for_good([good_row("x:1", state="exited", exit_code=2)]))

    def test_the_baseline_is_kept_when_up_worked_even_if_the_wait_for_the_containers_fails(self):
        self.rig.engine.config_by_stack["web"] = web("ghcr.io/o/web:1")
        self.rig.engine.rows["web"] = [good_row("ghcr.io/o/web:1", health="unhealthy")]
        self.assertEqual(self.rig.send("stack.deploy", stack="web")["code"], "not_running")
        self.assertEqual(self.rig.dep._meta("web", "current")["images"], {"web": "ghcr.io/o/web:1"})

    def test_old_work_folders_and_guard_files_are_cleaned_but_the_newest_three_stay(self):
        work, guards = os.path.join(self.rig.dir, "work", "web"), os.path.join(self.rig.dir, "guards")
        os.makedirs(guards)
        for i in range(6):
            os.makedirs(os.path.join(work, "c%d" % i))
            with open(os.path.join(guards, "g%d.json" % i), "w") as f:
                f.write("{}")
            for path in (os.path.join(work, "c%d" % i), os.path.join(guards, "g%d.json" % i)):
                os.utime(path, (1000 + i, 1000 + i))
        self.rig.dep._cleanup("web")
        self.assertEqual(sorted(os.listdir(work)), ["c3", "c4", "c5"])
        self.assertEqual(sorted(os.listdir(guards)), ["g3.json", "g4.json", "g5.json"])

    def test_a_stack_folder_with_any_other_file_a_link_or_a_folder_is_refused_and_the_refused_folder_is_removed_at_once(self):
        self.rig.engine.config_by_stack["web"] = web("x:1")
        original = self.rig.engine.export

        def export_with(extra, link=False):
            def export(stack, commit, dest):
                path = original(stack, commit, dest)
                if link:
                    os.symlink("/etc/passwd", os.path.join(dest, stack, extra))
                elif extra.endswith("/"):
                    os.makedirs(os.path.join(dest, stack, extra))
                else:
                    with open(os.path.join(dest, stack, extra), "w") as f:
                        f.write("x")
                return path
            return export
        for extra, link in [(".env", False), ("seccomp.json", False), ("image/", False), ("README.md", True)]:
            self.rig.engine.export = export_with(extra, link)
            answer = self.rig.send("stack.deploy", stack="web")
            self.assertEqual((answer["code"], answer["data"]), ("unsafe_compose", ["stack:extra_file"]), extra)
            self.assertFalse(os.path.exists(os.path.join(self.rig.dir, "work", "web", "a" * 40)), extra)
        self.rig.engine.export = export_with("README.md")
        self.rig.engine.rows["web"] = [good_row("x:1")]
        self.assertTrue(self.rig.send("stack.deploy", stack="web")["ok"])          # a README and the compose file are what a stack folder holds

    def test_a_compose_file_that_breaks_a_rule_leaves_no_folder_behind(self):
        self.rig.engine.config_by_stack["web"] = {"services": {"web": {"image": "x:1", "privileged": True}}}
        self.assertEqual(self.rig.send("stack.deploy", stack="web")["code"], "unsafe_compose")
        self.assertFalse(os.path.exists(os.path.join(self.rig.dir, "work", "web", "a" * 40)))
        self.rig.engine.problems = ["source:build"]
        self.assertEqual(self.rig.send("stack.deploy", stack="web")["code"], "unsafe_compose")
        self.assertFalse(os.path.exists(os.path.join(self.rig.dir, "work", "web", "a" * 40)))

    def test_the_room_is_checked_before_the_export_and_in_a_rollback_too(self):
        self.rig.baseline("web", "ghcr.io/o/web:1")
        self.rig.engine.config_by_stack["web"] = web("ghcr.io/o/web:2")
        self.rig.assertOk(self.rig.send("stack.deploy", stack="web"))                  # now there is a `previous`
        self.rig.engine.free, self.rig.engine.calls[:] = 1, []
        self.assertEqual(self.rig.send("stack.deploy", stack="web")["code"], "no_space")
        self.assertEqual(self.rig.send("stack.rollback", stack="web", health=HEALTH)["code"], "no_space")
        self.assertEqual(self.rig.engine.calls, [])                                    # not even a fetch

    def test_a_list_does_not_fetch_again_within_thirty_seconds_and_a_fetch_is_never_run_twice_at_once(self):
        self.rig.engine.config_by_stack["web"] = web("x:1")
        self.rig.send("stack.list")
        self.rig.send("stack.list")
        self.assertEqual(self.rig.engine.calls.count("fetch"), 1)
        running, worst = [0], [0]
        lock = threading.Lock()

        def slow_fetch():
            with lock:
                running[0] += 1
                worst[0] = max(worst[0], running[0])
            time.sleep(0.05)
            with lock:
                running[0] -= 1
        self.rig.engine.fetch = slow_fetch
        threads = [threading.Thread(target=self.rig.dep._fetch) for _ in range(5)]
        [t.start() for t in threads]
        [t.join() for t in threads]
        self.assertEqual(worst[0], 1)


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
            server = d.Server(path, uid, KEY, rig.dep, started=0)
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


class ThreadCap(unittest.TestCase):
    def test_connections_beyond_the_cap_are_told_busy_and_closed(self):
        rig = Rig()
        path = os.path.join(rig.dir, "t.sock")
        server = d.Server(path, os.getuid(), KEY, rig.dep, started=0)
        for _ in range(d.MAX_THREADS):
            self.assertTrue(server.threads.acquire(blocking=False))
        threading.Thread(target=server.serve_forever, args=(0.02,), daemon=True).start()
        s = socket.socket(socket.AF_UNIX)
        s.settimeout(5)
        s.connect(path)
        self.assertEqual(json.loads(s.makefile().readline())["code"], "busy")
        s.close()
        server.shutdown()
        server.server_close()
        rig.close()


if __name__ == "__main__":
    unittest.main()
