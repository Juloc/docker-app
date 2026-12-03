"""The deployer of the docker app (docs/DEPLOY-TOOLS.md): runs `docker compose` for the stacks of the stack repository, and nothing else.

One file, the standard library only (the image also holds git, ssh, the Docker CLI and the Compose plugin). It listens on one unix socket that only the docker app mounts; the kernel
names the caller, and every job is signed (HMAC-SHA-256, an expiry, a nonce). It enforces the protected list itself, refuses a compose file that asks for more than a stack may, keeps what
it needs for the way back, and starts a guard (this same file in `guard` mode, in a container of its own) that takes a bad update back without anybody.

Never in an answer, a log line or a file of the audit: an environment value, a compose file, a key. Codes are fixed words; text of a caller is never joined into a command (every argument
is a list item, no shell) and never into a path (names are matched by a pattern first).
"""
import hashlib
import hmac
import http.client
import json
import os
import re
import secrets
import shutil
import signal
import socket
import socketserver
import ssl
import struct
import subprocess
import sys
import tarfile
import threading
import time

VERSION = "0.1.0"
MAX_LINE = 16 * 1024
LINE_DEADLINE = 2.0
MAX_LIFETIME = 120                    # a job may be valid for two minutes at most, whatever its expiry says
JOB_DEADLINE = 15 * 60
NAME = re.compile(r"\A[a-z0-9][a-z0-9_-]{0,62}\Z")
HEX32 = re.compile(r"\A[0-9a-f]{32}\Z")
COMMIT = re.compile(r"\A[0-9a-f]{40}\Z")
HOST = re.compile(r"\A[A-Za-z0-9][A-Za-z0-9.-]{0,252}\Z")
PATH = re.compile(r"\A/[A-Za-z0-9._~/%-]{0,200}\Z")
SECRETISH = re.compile(r"(PASSWORD|SECRET|TOKEN|KEY)", re.I)
VARIABLE = re.compile(r"(?<!\$)\$(\{|[A-Za-z_])")
DB_IMAGE = re.compile(r"(^|/)(postgres|mariadb|mysql|mongo|redis)\b", re.I)
GUARD_LABEL = "io.julos.kind=deploy-guard"
EXIT_OK, EXIT_ROLLED_BACK, EXIT_ROLLBACK_FAILED, EXIT_ERROR = 0, 2, 3, 4


class Refused(Exception):
    """A fixed code for the caller; never text of the request."""

    def __init__(self, code, data=None):
        super().__init__(code)
        self.code = code
        self.data = data


def log(*words):
    print("deployer: " + " ".join(words), file=sys.stderr, flush=True)


# ---------------------------------------------------------------- the front: signed jobs

def _no_double_keys(pairs):
    out = {}
    for key, value in pairs:
        if key in out:
            raise Refused("bad_request")
        out[key] = value
    return out


def _bad(_x):
    raise Refused("bad_request")


def strict_json(text):
    try:
        value = json.loads(text, object_pairs_hook=_no_double_keys, parse_float=_bad, parse_constant=_bad)
    except (ValueError, RecursionError):
        raise Refused("bad_request") from None
    if not isinstance(value, dict):
        raise Refused("bad_request")
    return value


def sign(key, job_text):
    return hmac.new(key, job_text.encode("utf-8"), hashlib.sha256).hexdigest()


class Nonces:
    """The nonces seen while a job could still be valid. A job whose nonce was seen is a replay."""

    def __init__(self):
        self._seen = {}
        self._lock = threading.Lock()

    def take(self, nonce, exp, now):
        with self._lock:
            for n in [n for n, e in self._seen.items() if e < now]:
                del self._seen[n]
            if nonce in self._seen:
                raise Refused("replay")
            self._seen[nonce] = exp


HEALTH = {"host": HOST, "path": PATH}


def check_health(value):
    """The health row of a job: host, path, the status that counts, tls, port. Nothing else, no header, no query."""
    if not isinstance(value, dict) or set(value) - {"host", "path", "status", "tls", "port"} or not {"host", "path"} <= set(value):
        raise Refused("bad_request")
    if not (isinstance(value["host"], str) and HOST.match(value["host"]) and isinstance(value["path"], str) and PATH.match(value["path"])):
        raise Refused("bad_request")
    status, tls, port = value.get("status", 200), value.get("tls", True), value.get("port", 443)
    if not (type(status) is int and 100 <= status <= 599 and type(tls) is bool and type(port) is int and 1 <= port <= 65535):
        raise Refused("bad_request")
    return {"host": value["host"], "path": value["path"], "status": status, "tls": tls, "port": port}


def _name(v):
    if not (isinstance(v, str) and NAME.match(v)):
        raise Refused("bad_request")
    return v


def _commit(v):
    if not (isinstance(v, str) and COMMIT.match(v)):
        raise Refused("bad_request")
    return v


def _flag(v):
    if type(v) is not bool:
        raise Refused("bad_request")
    return v


def _hex32(v):
    if not (isinstance(v, str) and HEX32.match(v)):
        raise Refused("bad_request")
    return v


# command -> field -> (checker, required). Every other field is refused.
COMMANDS = {
    "ping": {},
    "key.public": {},
    "stack.list": {},
    "stack.plan": {"stack": (_name, True), "commit": (_commit, False)},
    "stack.deploy": {"stack": (_name, True), "commit": (_commit, False), "core": (_flag, False)},
    "stack.guarded": {"stack": (_name, True), "commit": (_commit, False), "health": (check_health, True), "dump_taken": (_flag, False), "core": (_flag, False)},
    "stack.rollback": {"stack": (_name, True), "health": (check_health, True), "core": (_flag, False)},
    "job.status": {"job": (_hex32, True)},
}
COMMON = {"cmd", "id", "nonce", "exp", "person", "tool"}


def open_job(key, envelope_line, now, nonces):
    """The envelope line to (cmd, fields, job id): the signature first, then the expiry, then the nonce, then the fields. Refused with a fixed code."""
    env = strict_json(envelope_line)
    if set(env) != {"job", "sig"} or not isinstance(env["job"], str) or not isinstance(env["sig"], str):
        raise Refused("bad_request")
    if not hmac.compare_digest(sign(key, env["job"]), env["sig"]):
        raise Refused("bad_signature")
    job = strict_json(env["job"])
    exp = job.get("exp")
    if type(exp) is not int:
        raise Refused("bad_request")
    if exp < now:
        raise Refused("expired")
    if exp > now + MAX_LIFETIME:
        raise Refused("bad_request")
    _hex32(job.get("id"))
    _hex32(job.get("nonce"))
    nonces.take(job["nonce"], exp, now)
    cmd = job.get("cmd")
    if cmd not in COMMANDS:
        raise Refused("unknown_command")
    spec = COMMANDS[cmd]
    extra = set(job) - COMMON - set(spec)
    if extra or any(required and field not in job for field, (_, required) in spec.items()):
        raise Refused("bad_request")
    for field in ("person", "tool"):
        if field in job and not (isinstance(job[field], str) and len(job[field]) <= 64):
            raise Refused("bad_request")
    return cmd, {field: check(job[field]) for field, (check, _) in spec.items() if field in job}, job["id"]


# ---------------------------------------------------------------- the rules: protected names, the compose file

class Policy:
    """What the root-owned configuration says: the protected names and projects, the core stacks (page button only), the stacks that only a guarded update may touch, the exceptions of the lint."""

    def __init__(self, protected=(), core=(), guarded_only=(), allow=None, own_project=None):
        self.protected = frozenset(protected)
        self.core = frozenset(core)
        self.guarded_only = frozenset(guarded_only)
        self.allow = {k: frozenset(v) for k, v in (allow or {}).items()}
        self.own_project = own_project

    @classmethod
    def read(cls, path, own_project):
        try:
            with open(path, encoding="utf-8") as f:
                raw = strict_json(f.read())
        except (OSError, Refused):
            raise SystemExit("deployer: the configuration cannot be read")
        names = lambda key: [n for n in raw.get(key, []) if isinstance(n, str) and NAME.match(n)]
        allow = {k: [t for t in v if isinstance(t, str)] for k, v in raw.get("allow", {}).items() if isinstance(k, str) and isinstance(v, list)}
        return cls(names("protected"), names("core"), names("guarded_only"), allow, own_project)

    def check(self, stack, core, guarded):
        """Which jobs may touch this stack. Fails closed: with no own project known the deployer works for nothing (self_unknown)."""
        if self.own_project is None:
            raise Refused("self_unknown")
        if stack in self.core:
            if not core:
                raise Refused("protected")
        elif core:
            raise Refused("not_core")
        elif stack in self.protected or stack == self.own_project and not guarded:
            raise Refused("protected")
        if stack in self.guarded_only and not guarded and not core:
            raise Refused("use_guarded")


def lint(config, allow=frozenset()):
    """The rules a compose file keeps (DEPLOY-TOOLS 3.4), on the file as Compose renders it. Returns the list of `service:rule` that broke one, minus the exceptions the owner named for this stack."""
    broken = []
    for name, svc in (config.get("services") or {}).items():
        def bad(rule, detail=""):
            if (rule + detail) not in allow and rule not in allow:
                broken.append(name + ":" + rule)
        if svc.get("privileged"):
            bad("privileged")
        for field in ("pid", "ipc", "uts", "network_mode", "userns_mode", "cgroup"):
            if svc.get(field) == "host" or (field == "userns_mode" and svc.get(field)):
                bad(field + "_host")
        for field in ("cap_add", "devices", "security_opt", "device_cgroup_rules", "env_file", "sysctls", "cgroup_parent"):
            if svc.get(field):
                bad(field)
        for vol in svc.get("volumes") or []:
            if not isinstance(vol, dict) or vol.get("type") != "bind":
                continue
            src = str(vol.get("source", ""))
            if src.rstrip("/").endswith("docker.sock"):
                bad("docker_socket", ":" + src)
            else:
                bad("bind_mount", ":" + src)
        if str(svc.get("user", "")).split(":")[0] in ("0", "root") and any(isinstance(v, dict) and v.get("type") == "bind" for v in svc.get("volumes") or []):
            bad("root_with_bind")
    for section in ("secrets", "configs"):
        for key, item in (config.get(section) or {}).items():
            if isinstance(item, dict) and (item.get("file") or item.get("environment")):
                if section + ":" + key not in allow and section not in allow:
                    broken.append(key + ":" + section + "_from_host")
    return sorted(set(broken))


def images_of(config):
    return {name: svc.get("image", "") for name, svc in (config.get("services") or {}).items() if svc.get("image")}


def pinned(ref):
    """An image reference is pinned when it has a digest, or a tag that is not `latest`."""
    if "@sha256:" in ref:
        return True
    last = ref.rsplit("/", 1)[-1]
    return ":" in last and not last.endswith(":latest")


def has_database(config):
    return any(DB_IMAGE.search(ref) for ref in images_of(config).values())


def secret_env(config):
    out = []
    for name, svc in (config.get("services") or {}).items():
        env = svc.get("environment") or {}
        keys = env.keys() if isinstance(env, dict) else [e.split("=", 1)[0] for e in env]
        out += [name + ":" + k for k in keys if SECRETISH.search(k) and not k.endswith("_FILE")]
    return out


# ---------------------------------------------------------------- the engine: git, compose, docker (the only places a process is started)

class Engine:
    """Every process this program starts. A list of arguments each, no shell, a small environment, a time limit. Tests put a fake in its place."""

    def __init__(self, data="/data", repo="", branch="main", docker_config="/etc/deployer/docker"):
        self.data, self.repo, self.branch = data, repo, branch
        self.git_dir = os.path.join(data, "repo")
        self.env = {"PATH": "/usr/local/bin:/usr/bin:/bin", "HOME": os.path.join(data, "home"), "DOCKER_CONFIG": docker_config,
                    "GIT_SSH_COMMAND": "ssh -i %s -o IdentitiesOnly=yes -o StrictHostKeyChecking=yes -o UserKnownHostsFile=/etc/deployer/known_hosts" % os.path.join(data, "key", "id_ed25519"),
                    "GIT_TERMINAL_PROMPT": "0"}

    def run(self, args, timeout=120, check=True, stdin=None):
        try:
            done = subprocess.run(args, capture_output=True, timeout=timeout, env=self.env, input=stdin, check=False)
        except (OSError, subprocess.TimeoutExpired):
            raise Refused("tool_failed") from None
        if check and done.returncode != 0:
            raise Refused("tool_failed")
        return done.returncode, done.stdout

    def fetch(self):
        if not os.path.isdir(self.git_dir):
            self.run(["git", "clone", "--bare", "--quiet", self.repo, self.git_dir], 300)
        self.run(["git", "--git-dir", self.git_dir, "fetch", "--quiet", "origin", "+%s:%s" % (self.branch, self.branch)], 120)

    def head(self):
        return self.run(["git", "--git-dir", self.git_dir, "rev-parse", self.branch])[1].decode().strip()

    def has_commit(self, commit):
        return self.run(["git", "--git-dir", self.git_dir, "merge-base", "--is-ancestor", commit, self.branch], 30, check=False)[0] == 0

    def stacks(self, commit):
        files = self.run(["git", "--git-dir", self.git_dir, "ls-tree", "-r", "--name-only", commit])[1].decode().splitlines()
        return sorted(f.split("/")[0] for f in files if f.endswith("/docker-compose.yml") and f.count("/") == 1 and NAME.match(f.split("/")[0]))

    def export(self, stack, commit, dest):
        """The stack's folder at that commit, as plain files (no .git), into a new folder."""
        tar = subprocess.Popen(["git", "--git-dir", self.git_dir, "archive", "--format=tar", commit, stack + "/"], stdout=subprocess.PIPE, env=self.env)
        try:
            os.makedirs(dest, exist_ok=False)
            with tarfile.open(fileobj=tar.stdout, mode="r|") as t:
                t.extractall(dest, filter="data")
        except (OSError, tarfile.TarError):
            raise Refused("tool_failed") from None
        finally:
            tar.stdout.close()
            tar.wait()
        return os.path.join(dest, stack, "docker-compose.yml")

    def compose_text_has_variable(self, path):
        with open(path, encoding="utf-8") as f:
            return bool(VARIABLE.search(f.read()))

    def config(self, project, path):
        return json.loads(self.run(["docker", "compose", "-p", project, "-f", path, "config", "--format", "json"], 60)[1])

    def compose(self, project, path, *args, timeout=600):
        return self.run(["docker", "compose", "-p", project, "-f", path, *args], timeout)

    def containers(self, project):
        """The containers of a Compose project: service, image as written, state, health, restarts. No environment, no mounts."""
        ids = self.run(["docker", "ps", "-a", "-q", "--no-trunc", "--filter", "label=com.docker.compose.project=" + project])[1].decode().split()
        if not ids:
            return []
        rows = json.loads(self.run(["docker", "inspect", *ids])[1])
        return [{"service": r["Config"]["Labels"].get("com.docker.compose.service", ""), "image": r["Config"]["Image"], "state": r["State"]["Status"],
                 "health": (r["State"].get("Health") or {}).get("Status", ""), "restarts": r.get("RestartCount", 0)} for r in rows]

    def free_gib(self):
        st = os.statvfs(self.data)
        return st.f_bavail * st.f_frsize / 2 ** 30

    def start_guard(self, job_id, spec_path, own_id):
        """The guard: this image in guard mode, in a container of its own, the socket and the host's network, the volumes of this container read only."""
        gid = str(os.stat("/var/run/docker.sock").st_gid)
        name = "guard-" + job_id
        self.run(["docker", "run", "-d", "--name", name, "--label", GUARD_LABEL, "--network", "host", "--user", "%d:%s" % (os.getuid(), gid),
                  "--volumes-from", own_id + ":ro", "-v", "/var/run/docker.sock:/var/run/docker.sock", "--read-only", "--cap-drop", "ALL",
                  "--security-opt", "no-new-privileges:true", "--stop-timeout", "5", "--entrypoint", "python3", "--memory", "128m", "--tmpfs", "/tmp", "-e", "HOME=/tmp",
                  self.own_image(own_id), "-I", "/opt/deployer/deployer.py", "guard", spec_path], 60)
        return name

    def own_image(self, own_id):
        return json.loads(self.run(["docker", "inspect", own_id])[1])[0]["Config"]["Image"]

    def guards(self):
        out = self.run(["docker", "ps", "-a", "--filter", "label=" + GUARD_LABEL, "--format", "{{.Names}}|{{.State}}"])[1].decode().splitlines()
        return [dict(zip(("name", "state"), line.split("|", 1))) for line in out]

    def guard_exit(self, name):
        row = json.loads(self.run(["docker", "inspect", name])[1])[0]
        return row["State"]["Status"], row["State"]["ExitCode"]

    def guard_log(self, name, lines=20):
        text = self.run(["docker", "logs", "--tail", str(lines), name], 30, check=False)[1].decode("utf-8", "replace")
        return [re.sub(r"[\x00-\x08\x0b-\x1f\x7f-\x9f]", "", ln)[:200] for ln in text.splitlines()[-lines:]]


# ---------------------------------------------------------------- the health rule, shared by the deploy and the guard

def http_ok(health):
    """The check through the proxy, the way a person comes in: connect to this machine, ask for the host name. No redirect, no body kept."""
    try:
        raw = socket.create_connection(("127.0.0.1", health["port"]), timeout=5)
        conn = (ssl.create_default_context().wrap_socket(raw, server_hostname=health["host"]) if health["tls"] else raw)
        conn.settimeout(5)
        request = "GET %s HTTP/1.1\r\nHost: %s\r\nConnection: close\r\nUser-Agent: docker-app-deployer\r\n\r\n" % (health["path"], health["host"])
        conn.sendall(request.encode("ascii"))
        head = conn.recv(64).decode("ascii", "replace")
        conn.close()
        return head.startswith("HTTP/") and int(head.split(" ", 2)[1]) == health["status"]
    except (OSError, ValueError, ssl.SSLError, IndexError):
        return False


def is_good(rows, expected, health, check=http_ok):
    """Good: every container of the project runs and, where it has a health check, is healthy; the changed services run exactly the reference they should; and the HTTP check answers."""
    if not rows or any(r["state"] != "running" or r["health"] not in ("", "healthy") for r in rows):
        return False
    by_service = {r["service"]: r["image"] for r in rows}
    if any(by_service.get(service) != ref for service, ref in expected.items()):
        return False
    return check(health)


def broken_for_good(rows):
    """A container that has exited or restarts again and again will not become good."""
    return any(r["state"] in ("exited", "dead") or r["restarts"] > 3 for r in rows)


# ---------------------------------------------------------------- the guard (its own container; this file, `guard <spec>`)

class Clock:
    def __init__(self):
        self.now, self.sleep = time.monotonic, time.sleep


def watch(engine, project, expected, health, first_good, need, every, clock, check=http_ok):
    """True when the project becomes good within `first_good` seconds and then stays good for `need` checks in a row; a bad check starts the count again.
    False when the time is up, or a container has exited or restarts again and again (a one-shot service is not supported by the guard in V1: it never runs)."""
    end, streak = clock.now() + first_good, 0
    while True:
        rows = engine.containers(project)
        if is_good(rows, expected, health, check):
            streak += 1
            if streak >= need:
                return True
        else:
            streak = 0
            if broken_for_good(rows):
                return False
        if clock.now() >= end and streak == 0:
            return False
        clock.sleep(every)


def run_guard(engine, spec, clock=None, check=http_ok):
    """The guard's whole work: watch the new version; if it is not good in time, put the old file back and watch that. Exit code: 0 good, 2 rolled back and healthy, 3 rolled back and not healthy."""
    clock = clock or Clock()
    project, health = spec["project"], spec["health"]
    first_good, every, need = spec.get("first_good", 420), spec.get("every", 10), spec.get("need", 6)
    if watch(engine, project, spec["new_images"], health, first_good, need, every, clock, check):
        print(json.dumps({"guard": "ok"}), flush=True)
        return EXIT_OK
    print(json.dumps({"guard": "bad_update", "action": "way_back"}), flush=True)
    try:
        engine.compose(project, spec["old_compose"], "up", "-d", "--force-recreate")
    except Refused:
        print(json.dumps({"guard": "rollback_failed", "step": "compose"}), flush=True)
        return EXIT_ROLLBACK_FAILED
    if watch(engine, project, spec["old_images"], health, spec.get("back_wait", 300), need, every, clock, check):
        print(json.dumps({"guard": "rolled_back"}), flush=True)
        return EXIT_ROLLED_BACK
    print(json.dumps({"guard": "rollback_failed", "step": "health"}), flush=True)
    return EXIT_ROLLBACK_FAILED


# ---------------------------------------------------------------- the work

class Deployer:
    def __init__(self, engine, policy, own_id="", data="/data", key_public="", clock=None):
        self.engine, self.policy, self.own_id, self.data, self.key_public = engine, policy, own_id, data, key_public
        self.busy = threading.Lock()
        self.clock = clock or Clock()

    def _state_dir(self, stack, which):
        return os.path.join(self.data, "state", stack, which)

    def _meta(self, stack, which):
        try:
            with open(os.path.join(self._state_dir(stack, which), "meta.json"), encoding="utf-8") as f:
                return json.load(f)
        except (OSError, ValueError):
            return None

    def _save(self, stack, which, compose_path, meta):
        dest = self._state_dir(stack, which)
        shutil.rmtree(dest, ignore_errors=True)
        os.makedirs(dest, mode=0o700)
        shutil.copyfile(compose_path, os.path.join(dest, "docker-compose.yml"))
        with open(os.path.join(dest, "meta.json"), "w", encoding="utf-8") as f:
            json.dump(meta, f)

    def _prepare(self, stack, commit, emit):
        """Fetch, find the commit, export the folder, read and check the file. Returns (commit, path, config)."""
        self.engine.fetch()
        commit = commit or self.engine.head()
        if stack not in self.engine.stacks(commit) or not self.engine.has_commit(commit):
            raise Refused("not_found")
        dest = os.path.join(self.data, "work", stack, commit)
        shutil.rmtree(dest, ignore_errors=True)
        path = self.engine.export(stack, commit, dest)
        if self.engine.compose_text_has_variable(path):
            raise Refused("unsafe_compose", ["variables"])
        config = self.engine.config(stack, path)
        reasons = lint(config, self.policy.allow.get(stack, frozenset()))
        if reasons:
            raise Refused("unsafe_compose", reasons)
        return commit, path, config

    def _images_now(self, project):
        return {r["service"]: r["image"] for r in self.engine.containers(project)}

    def plan(self, args):
        stack = args["stack"]
        self.policy.check(stack, False, True)         # a plan changes nothing: it may look at the stack that only a guarded update may change
        commit, path, config = self._prepare(stack, args.get("commit"), None)
        old = self._images_now(stack)
        changes = [{"service": s, "old": old.get(s, ""), "new": ref} for s, ref in sorted(images_of(config).items()) if old.get(s) != ref]
        return {"commit": commit, "changes": changes, "baseline": self._meta(stack, "current") is not None}

    def deploy(self, args, emit):
        stack = args["stack"]
        self.policy.check(stack, args.get("core", False), False)
        self.reconcile(stack)
        commit, path, config = self._prepare(stack, args.get("commit"), emit)
        if self.engine.free_gib() < 2:
            raise Refused("no_space")
        old = self._images_now(stack)
        emit({"progress": {"step": "pull"}})
        self.engine.compose(stack, path, "pull", timeout=900)
        emit({"progress": {"step": "up"}})
        self.engine.compose(stack, path, "up", "-d")
        expected = images_of(config)
        end = self.clock.now() + 180
        while not all(self._images_now(stack).get(s) == r for s, r in expected.items()) or any(r["state"] != "running" for r in self.engine.containers(stack)):
            if self.clock.now() > end:
                raise Refused("not_running")
            self.clock.sleep(3)
        meta = {"commit": commit, "images": images_of(config)}
        self._keep(stack, path, meta)
        return {"commit": commit, "changes": [{"service": sv, "old": old.get(sv, ""), "new": ref} for sv, ref in sorted(expected.items()) if old.get(sv) != ref]}

    def _keep(self, stack, path, meta):
        """A plain deploy: what ran before goes to `previous` (only when the deployer put it there: `current` exists); the new file becomes `current`."""
        if os.path.isdir(self._state_dir(stack, "current")):
            shutil.rmtree(self._state_dir(stack, "previous"), ignore_errors=True)
            shutil.copytree(self._state_dir(stack, "current"), self._state_dir(stack, "previous"))
        self._save(stack, "current", path, meta)

    def reconcile(self, stack):
        """A guarded update leaves a `candidate`. Its guard decides: good, it becomes `current` (the old one `previous`); rolled back, it is dropped; still running, the stack is busy."""
        meta = self._meta(stack, "candidate")
        if meta is None:
            return
        name = "guard-" + meta["job"]
        if name in [g["name"] for g in self.engine.guards()]:
            state, code = self.engine.guard_exit(name)
            if state == "running":
                raise Refused("busy")
            if code == EXIT_OK:
                if os.path.isdir(self._state_dir(stack, "current")):
                    shutil.rmtree(self._state_dir(stack, "previous"), ignore_errors=True)
                    os.replace(self._state_dir(stack, "current"), self._state_dir(stack, "previous"))
                os.replace(self._state_dir(stack, "candidate"), self._state_dir(stack, "current"))
                return
        shutil.rmtree(self._state_dir(stack, "candidate"), ignore_errors=True)       # rolled back, failed, or the guard is gone: what ran before stands

    def _write_spec(self, job_id, spec):
        spec_path = os.path.join(self.data, "guards", job_id + ".json")
        os.makedirs(os.path.dirname(spec_path), exist_ok=True)
        with open(spec_path, "w", encoding="utf-8") as f:
            json.dump(spec, f)
        return spec_path

    def _healthy_now(self, stack):
        rows = self.engine.containers(stack)
        if not rows or any(r["state"] != "running" or r["health"] not in ("", "healthy") for r in rows):
            raise Refused("not_healthy")

    def guarded(self, job_id, args, emit):
        stack = args["stack"]
        self.policy.check(stack, args.get("core", False), True)
        self.reconcile(stack)
        base = self._meta(stack, "current")
        if base is None:
            raise Refused("no_baseline")
        if [g for g in self.engine.guards() if g["state"] == "running"]:
            raise Refused("busy")
        self._healthy_now(stack)
        commit, path, config = self._prepare(stack, args.get("commit"), emit)
        changes = {s: r for s, r in images_of(config).items() if base["images"].get(s) != r}
        if not changes:
            raise Refused("nothing_to_do")
        if any(not pinned(r) for r in images_of(config).values()):
            raise Refused("unpinned")
        if secret_env(config):
            raise Refused("has_secret_env")
        if has_database(config) and not args.get("dump_taken", False):
            raise Refused("needs_dump")
        if self.engine.free_gib() < 2:
            raise Refused("no_space")
        spec = {"project": stack, "health": args["health"], "old_compose": os.path.join(self._state_dir(stack, "current"), "docker-compose.yml"),
                "old_images": base["images"], "new_images": changes, "first_good": 420, "every": 10, "need": 6, "back_wait": 300}
        self._save(stack, "candidate", path, {"commit": commit, "images": images_of(config), "job": job_id})
        self.engine.start_guard(job_id, self._write_spec(job_id, spec), self.own_id)     # the guard first, then the change
        emit({"progress": {"step": "guard"}})
        emit({"progress": {"step": "pull"}})
        self.engine.compose(stack, path, "pull", timeout=900)
        emit({"progress": {"step": "up"}})
        self.engine.compose(stack, path, "up", "-d")
        return {"job": job_id, "commit": commit, "changes": [{"service": sv, "old": base["images"].get(sv, ""), "new": ref} for sv, ref in sorted(changes.items())]}

    def rollback(self, job_id, args, emit):
        stack = args["stack"]
        self.policy.check(stack, args.get("core", False), True)
        self.reconcile(stack)
        prev, cur = self._meta(stack, "previous"), self._meta(stack, "current")
        if prev is None or cur is None:
            raise Refused("no_baseline")
        if [g for g in self.engine.guards() if g["state"] == "running"]:
            raise Refused("busy")
        old = os.path.join(self._state_dir(stack, "current"), "docker-compose.yml")
        target = os.path.join(self._state_dir(stack, "previous"), "docker-compose.yml")
        spec = {"project": stack, "health": args["health"], "old_compose": old, "old_images": cur["images"], "new_images": prev["images"],
                "first_good": 300, "every": 10, "need": 6, "back_wait": 300}
        shutil.rmtree(self._state_dir(stack, "candidate"), ignore_errors=True)
        shutil.copytree(self._state_dir(stack, "previous"), self._state_dir(stack, "candidate"))
        with open(os.path.join(self._state_dir(stack, "candidate"), "meta.json"), "w", encoding="utf-8") as f:
            json.dump({"commit": prev["commit"], "images": prev["images"], "job": job_id}, f)
        self.engine.start_guard(job_id, self._write_spec(job_id, spec), self.own_id)
        emit({"progress": {"step": "up"}})
        self.engine.compose(stack, target, "up", "-d", "--force-recreate")
        return {"job": job_id, "commit": prev["commit"], "changes": [{"service": sv, "old": cur["images"].get(sv, ""), "new": ref} for sv, ref in sorted(prev["images"].items()) if cur["images"].get(sv) != ref]}

    def status(self, args):
        name = "guard-" + args["job"]
        if name not in [g["name"] for g in self.engine.guards()]:
            raise Refused("not_found")
        state, code = self.engine.guard_exit(name)
        words = {EXIT_OK: "ok", EXIT_ROLLED_BACK: "rolled_back", EXIT_ROLLBACK_FAILED: "rollback_failed"}
        return {"state": "running" if state == "running" else words.get(code, "guard_error"), "log": self.engine.guard_log(name)}

    def dispatch(self, cmd, args, job_id, emit):
        if cmd == "ping":
            return {"version": VERSION}
        if cmd == "key.public":
            return {"key": self.key_public}
        if cmd == "stack.list":
            self.engine.fetch()
            return {"commit": self.engine.head(), "stacks": [s for s in self.engine.stacks(self.engine.head())]}
        if cmd == "job.status":
            return self.status(args)
        if not self.busy.acquire(blocking=False):
            raise Refused("busy")
        try:
            if cmd == "stack.plan":
                return self.plan(args)
            if cmd == "stack.deploy":
                return self.deploy(args, emit)
            if cmd == "stack.guarded":
                return self.guarded(job_id, args, emit)
            if cmd == "stack.rollback":
                return self.rollback(job_id, args, emit)
        finally:
            self.busy.release()
        raise Refused("unknown_command")


def handle(line, key, deployer, nonces, emit, now=None):
    """One envelope line to the answer dict. Never raises; a bug is `internal`, never text."""
    try:
        cmd, args, job_id = open_job(key, line, int(now if now is not None else time.time()), nonces)
        data = deployer.dispatch(cmd, args, job_id, emit)
        log(cmd, args.get("stack", "-"), "ok")
        return {"ok": True, "code": "ok", "data": data}
    except Refused as refused:
        log("refused", refused.code)
        answer = {"ok": False, "code": refused.code}
        if refused.data is not None:
            answer["data"] = refused.data
        return answer
    except Exception:
        log("internal error")
        return {"ok": False, "code": "internal"}


# ---------------------------------------------------------------- the door: a unix socket, the kernel names the caller

class Handler(socketserver.StreamRequestHandler):
    timeout = 20 * 60

    def _answer(self, answer):
        try:
            self.wfile.write(json.dumps(answer, separators=(",", ":"), ensure_ascii=True).encode("ascii") + b"\n")
            self.wfile.flush()
        except OSError:
            pass

    def handle(self):
        server = self.server
        creds = self.request.getsockopt(socket.SOL_SOCKET, socket.SO_PEERCRED, struct.calcsize("3i"))
        if struct.unpack("3i", creds)[1] != server.allowed_uid:
            return self._answer({"ok": False, "code": "denied"})
        end, data = time.monotonic() + LINE_DEADLINE, b""
        try:
            while b"\n" not in data and len(data) <= MAX_LINE:
                left = end - time.monotonic()
                if left <= 0:
                    raise socket.timeout()
                self.request.settimeout(left)
                chunk = self.request.recv(4096)
                if not chunk:
                    break
                data += chunk
        except (socket.timeout, OSError):
            return self._answer({"ok": False, "code": "bad_request"})
        line, newline, rest = data.partition(b"\n")
        if not newline or rest.strip(b"\r\n") or len(line) > MAX_LINE:
            return self._answer({"ok": False, "code": "too_large" if len(data) > MAX_LINE else "bad_request"})
        try:
            text = line.decode("utf-8")
        except UnicodeDecodeError:
            return self._answer({"ok": False, "code": "bad_request"})
        self.request.settimeout(self.timeout)
        self._answer(handle(text, server.key, server.deployer, server.nonces, self._answer))


class Server(socketserver.ThreadingMixIn, socketserver.UnixStreamServer):
    daemon_threads = True
    request_queue_size = 16

    def __init__(self, path, allowed_uid, key, deployer):
        self.allowed_uid, self.key, self.deployer, self.nonces = allowed_uid, key, deployer, Nonces()
        if os.path.lexists(path):
            os.unlink(path)
        super().__init__(path, Handler)
        os.chmod(path, 0o666)                    # the volume is mounted by the docker app only; the kernel's peer user id is the check


def read_key(path):
    try:
        with open(path, "rb") as f:
            key = f.read().strip()
    except OSError:
        raise SystemExit("deployer: the signing key cannot be read")
    if len(key) < 32:
        raise SystemExit("deployer: the signing key is too short")
    return key


def ensure_deploy_key(engine, data):
    """The repo key is made here, once. The private half stays in this volume; only the public half is ever shown."""
    folder = os.path.join(data, "key")
    os.makedirs(folder, mode=0o700, exist_ok=True)
    private = os.path.join(folder, "id_ed25519")
    if not os.path.exists(private):
        engine.run(["ssh-keygen", "-q", "-t", "ed25519", "-N", "", "-C", "docker-app-deployer", "-f", private], 30)
    with open(private + ".pub", encoding="utf-8") as f:
        return f.read().strip()


def main():
    args = sys.argv[1:]
    data = os.environ.get("DEPLOYER_DATA", "/data")
    config_path = os.environ.get("DEPLOYER_CONFIG", "/etc/deployer/config.json")
    if args[:1] == ["guard"] and len(args) == 2:
        with open(args[1], encoding="utf-8") as f:
            spec = json.load(f)
        return run_guard(Engine(data), spec)
    uid = os.environ.get("DEPLOYER_ALLOWED_UID", "")
    if not uid.isdigit():
        print("deployer: DEPLOYER_ALLOWED_UID is not set", file=sys.stderr)
        return 2
    raw = strict_json(open(config_path, encoding="utf-8").read())
    repo, branch = raw.get("repo", ""), raw.get("branch", "main")
    if not (isinstance(repo, str) and re.match(r"\A(git@github\.com:|ssh://git@github\.com/)[A-Za-z0-9._/-]+\Z", repo) and re.match(r"\A[A-Za-z0-9._-]{1,64}\Z", str(branch))):
        print("deployer: the repository in the configuration is not a GitHub SSH address", file=sys.stderr)
        return 2
    engine = Engine(data, repo, branch)
    own_id = os.environ.get("HOSTNAME", "")
    # the own project is found through the own container (as the filter does); without it every job is refused (self_unknown)
    own_project = None
    try:
        rows = json.loads(engine.run(["docker", "inspect", own_id])[1])
        own_project = rows[0]["Config"]["Labels"].get("com.docker.compose.project") or None
    except (Refused, IndexError, KeyError, ValueError):
        log("own project unknown: every job is refused")
    policy = Policy.read(config_path, own_project)
    public = ensure_deploy_key(engine, data)
    listen = os.environ.get("DEPLOYER_LISTEN", "/run/deployer/deployer.sock")
    os.makedirs(os.path.dirname(listen), mode=0o755, exist_ok=True)
    server = Server(listen, int(uid), read_key(os.environ.get("DEPLOYER_KEY", "/etc/deployer/signing.key")), Deployer(engine, policy, own_id, data, public))
    signal.signal(signal.SIGTERM, lambda *_: threading.Thread(target=server.shutdown, daemon=True).start())
    log("listening, version " + VERSION)
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        server.server_close()
    return 0


if __name__ == "__main__":
    sys.exit(main())
