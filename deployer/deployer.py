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
MAX_LIFETIME = 60                     # the app signs every job for 60 seconds; a job valid for longer is refused
SKEW = 5                              # the clocks of the two containers are one clock, but a second or two may lie between them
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
MAX_THREADS = 8                       # jobs at once on the socket; the next gets `busy` (a caller cannot make the deployer start more threads)
SOURCE_WORDS = re.compile(r"\b(env_file|build|include|extends|volumes_from)\b")      # anywhere in the text, a comment or a value too: better a refusal than a hiding place
STACK_FILES = frozenset({"docker-compose.yml", "health.json", "README.md", "Readme.md", "README"})
NET_NAME = re.compile(r"\A[A-Za-z0-9][A-Za-z0-9_.-]{0,127}\Z")
DEFAULT_RESERVED_PORTS = (22, 80, 443, 2375, 2376, 3000, 5432, 8104)
DEFAULT_EXTERNAL = ("proxy",)          # the network the proxy shares with the app stacks; nothing else is external by default
CONFIG_KEYS = frozenset({"repo", "branch", "protected", "core", "guarded_only", "allow", "external_allowed", "reserved_ports"})
GUARD_NAME = re.compile(r"\Aguard-[0-9a-f]{32}\Z")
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
    """The nonces seen while a job could still be valid. A job whose nonce was seen is a replay. The nonces are in memory, so for the first MAX_LIFETIME (+ skew) after the start every job is
    refused (`starting`): a job that was signed before the start has run out by then, and one that was seen before a restart cannot be replayed."""

    def __init__(self, started=None):
        self._seen = {}
        self._lock = threading.Lock()
        self.quiet_until = (time.time() if started is None else started) + MAX_LIFETIME + SKEW

    def take(self, nonce, exp, now):
        if exp <= self.quiet_until:
            raise Refused("starting")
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
def check_stepup(value):
    """The owner's step-up proof of a core job: who, and when the passkey was used (seconds). Nothing else."""
    if not isinstance(value, dict) or set(value) != {"person", "at"}:
        raise Refused("bad_request")
    if not (isinstance(value["person"], str) and 0 < len(value["person"]) <= 64 and type(value["at"]) is int):
        raise Refused("bad_request")
    return {"person": value["person"], "at": value["at"]}


CORE_TOOL = "page.core_update"          # the one `tool` mark of a core job: the page button, never a tool of the tool door
STEPUP_MAX_AGE = 60                      # the passkey must have been used in the last minute (the owner's fresh passkey, DECISIONS 42)

COMMANDS = {
    "ping": {},
    "key.public": {},
    "stack.list": {},
    "stack.plan": {"stack": (_name, True), "commit": (_commit, False)},
    "stack.deploy": {"stack": (_name, True), "commit": (_commit, False), "core": (_flag, False), "stepup": (check_stepup, False)},
    "stack.guarded": {"stack": (_name, True), "commit": (_commit, False), "health": (check_health, True), "dump_taken": (_flag, False), "core": (_flag, False), "stepup": (check_stepup, False)},
    "stack.rollback": {"stack": (_name, True), "health": (check_health, True), "core": (_flag, False), "stepup": (check_stepup, False)},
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
    if exp > now + MAX_LIFETIME + SKEW:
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
    fields = {field: check(job[field]) for field, (check, _) in spec.items() if field in job}
    check_core_proof(fields, job.get("tool"), now)
    return cmd, fields, job["id"]


def check_core_proof(fields, tool, now):
    """The rule for core stacks (DEPLOY-TOOLS 3.5): a job with `core` carries the owner's step-up proof, made by the page button (tool `page.core_update`), a passkey use of the last minute, and
    a proof without `core` is a malformed job. Whether the stack is core at all is the policy's rule; this is the proof's. The proof is attested by the app (the deployer cannot check a passkey and never
    writes its own cryptography), covered by the signature and the expiry, so it cannot be replayed or made by anybody but the app."""
    core, proof = fields.get("core", False), fields.get("stepup")
    if not core:
        if proof is not None:
            raise Refused("bad_request")
        return
    if proof is None or tool != CORE_TOOL:
        raise Refused("stepup_required")
    if proof["at"] > now + SKEW or proof["at"] < now - STEPUP_MAX_AGE:
        raise Refused("stepup_required")


# ---------------------------------------------------------------- the rules: protected names, the compose file

class Policy:
    """What the root-owned configuration says: the protected names and projects, the core stacks (page button only), the stacks that only a guarded update may touch, the exceptions of the lint."""

    def __init__(self, protected=(), core=(), guarded_only=(), allow=None, own_project=None, external_allowed=DEFAULT_EXTERNAL, reserved_ports=DEFAULT_RESERVED_PORTS):
        self.external_allowed = frozenset(external_allowed)
        self.reserved_ports = frozenset(reserved_ports)
        self.protected = frozenset(protected)
        self.core = frozenset(core)
        self.guarded_only = frozenset(guarded_only)
        self.allow = {k: frozenset(v) for k, v in (allow or {}).items()}
        self.own_project = own_project

    @classmethod
    def read(cls, path, own_project):
        """The root-owned configuration. Fails closed: a protected, core or guarded-only entry that is no plain name stops the start, because a typo must not silently unprotect a stack."""
        try:
            with open(path, encoding="utf-8") as f:
                raw = strict_json(f.read())
        except (OSError, Refused):
            raise SystemExit("deployer: the configuration cannot be read")
        if set(raw) - CONFIG_KEYS:
            raise SystemExit("deployer: the configuration has a key that is not known (a typo would unprotect something)")
        external = raw.get("external_allowed", list(DEFAULT_EXTERNAL))
        ports = raw.get("reserved_ports", list(DEFAULT_RESERVED_PORTS))
        if not isinstance(external, list) or not all(isinstance(n, str) and NET_NAME.match(n) for n in external):
            raise SystemExit("deployer: external_allowed is not a list of network and volume names")
        if not isinstance(ports, list) or not all(type(n) is int and 1 <= n <= 65535 for n in ports):
            raise SystemExit("deployer: reserved_ports is not a list of ports")
        lists = {}
        for key in ("protected", "core", "guarded_only"):
            value = raw.get(key, [])
            if not isinstance(value, list) or not all(isinstance(n, str) and NAME.match(n) for n in value):
                raise SystemExit("deployer: the entry %s of the configuration holds something that is no plain name" % key)
            lists[key] = value
        allow = raw.get("allow", {})
        if not isinstance(allow, dict) or not all(NAME.match(k) and isinstance(v, list) and all(isinstance(t, str) for t in v) for k, v in allow.items()):
            raise SystemExit("deployer: the entry allow of the configuration is not a list of exceptions per stack")
        return cls(lists["protected"], lists["core"], lists["guarded_only"], allow, own_project, external, ports)

    def reserved_for(self, stack):
        """The names a stack's volumes, networks and containers may not take: everything protected, core or the own project, except the stack itself."""
        return (self.protected | self.core | ({self.own_project} if self.own_project else set())) - {stack}

    def check(self, stack, core, guarded, plan=False):
        """Which jobs may touch this stack. Fails closed: with no own project known the deployer works for nothing (self_unknown). A plan changes nothing, so it may look at a core stack."""
        if self.own_project is None:
            raise Refused("self_unknown")
        if stack in self.core:
            if plan:
                return
            if not core:
                raise Refused("protected")
            if not guarded:
                raise Refused("use_guarded")           # a core stack is changed only with the guard that takes a bad update back
        elif core:
            raise Refused("not_core")
        elif stack in self.protected or stack == self.own_project and not guarded:
            raise Refused("protected")
        if stack in self.guarded_only and not guarded and not core:
            raise Refused("use_guarded")


SERVICE_KEYS = frozenset({
    "image", "command", "entrypoint", "environment", "ports", "expose", "networks", "volumes", "restart", "healthcheck", "depends_on", "labels", "user", "working_dir", "logging", "mem_limit",
    "mem_reservation", "memswap_limit", "cpus", "deploy", "read_only", "tmpfs", "stop_grace_period", "stop_signal", "init", "extra_hosts", "group_add", "pull_policy", "pids_limit", "shm_size",
    "oom_score_adj", "hostname", "tty", "stdin_open", "profiles", "cap_drop"})
# keys that are allowed with a value check below (so they are not in the list above)
CHECKED_KEYS = frozenset({"network_mode", "container_name", "security_opt", "privileged", "pid", "ipc", "uts", "userns_mode", "cgroup", "cap_add", "devices", "device_cgroup_rules", "sysctls", "cgroup_parent"})
HARD_KEYS = frozenset({"build", "volumes_from", "env_file"})     # no exception of the owner can allow these
DEPLOY_KEYS = frozenset({"resources", "restart_policy"})
RESOURCE_KEYS = frozenset({"limits", "reservations"})
RESOURCE_VALUES = frozenset({"cpus", "memory"})
NO_NEW_PRIVS = frozenset({"no-new-privileges", "no-new-privileges:true", "no-new-privileges=true"})
NETWORK_KEYS = frozenset({"name", "driver", "internal", "ipam", "labels", "external", "attachable", "enable_ipv6"})
VOLUME_KEYS = frozenset({"name", "driver", "labels", "external"})
NEVER_NAMES = frozenset({"host", "none", "bridge", "default"})            # networks that are not ours to name, external or not
EXTERNAL_ATTACH = frozenset({"aliases", "ipv4_address", "ipv6_address", "link_local_ips"})
SIDECARS = frozenset({"filter", "deployer"})                    # the services of the docker-app stack that may hold the Docker socket
SECRET_DIR = "/etc/deployer"
LABEL_PREFIXES = ("com.docker.", "io.julos.")                              # the marks of Compose and of the guard: no label may spoof them


def reserved_name(name, reserved):
    """A volume, network or container name that is, or starts like, a protected, core or own stack."""
    return any(name == r or name.startswith(r + "_") or name.startswith(r + "-") for r in reserved)


def port_range(value):
    """A published port or a range as (low, high); None when there is none or it is no number."""
    text = str(value or "")
    try:
        low, _, high = text.partition("-")
        return (int(low), int(high or low)) if low else None
    except ValueError:
        return (0, 0)


def lint(config, allow=frozenset(), reserved=frozenset(), external_allowed=frozenset(), reserved_ports=frozenset(DEFAULT_RESERVED_PORTS)):
    """The rules a compose file keeps (DEPLOY-TOOLS 3.4), as an ALLOW list on the file as Compose renders it (`config --no-env-resolution`, so `env_file` is still there to be seen): a service may use the
    keys named above, with the values checked here, and nothing else. Returns the sorted list of `service:rule` that broke a rule, minus the exceptions the owner named for this stack (`rule` or `rule:value`;
    a port by `port:<number>`). **No exception can allow:** `build`, `volumes_from`, `env_file`, joining another container's network, pid or ipc, a name of a reserved stack, an external network or volume that the
    configuration does not list (`external_allowed`), the networks host, none, bridge and default by name, an alias or address on an external network, and a label of Compose or of the guard."""
    broken = []

    def bad(where, rule, detail="", hard=False):
        if hard or (rule + detail) not in allow and rule not in allow:
            broken.append(where + ":" + rule)

    def labels(where, item):
        if any(str(k).startswith(LABEL_PREFIXES) for k in (item.get("labels") or {})):
            bad(where, "label_reserved", hard=True)

    for key in config:
        if key not in ("name", "services", "networks", "volumes", "secrets", "configs") and not key.startswith("x-"):
            bad("file", "top_" + key, hard=True)
    networks = config.get("networks") or {}
    external_nets = {k for k, v in networks.items() if (v or {}).get("external")}
    for name, svc in (config.get("services") or {}).items():
        for key in svc:
            if key in HARD_KEYS:
                bad(name, key, hard=True)
            elif key not in SERVICE_KEYS and key not in CHECKED_KEYS and not key.startswith("x-"):
                bad(name, "key_" + key)
        labels(name, svc)
        if svc.get("privileged"):
            bad(name, "privileged")
        for field in ("pid", "ipc", "uts", "userns_mode", "cgroup"):
            if svc.get(field):                                  # every value but "absent": host, a container, a service, even "private"
                bad(name, field + "_host", hard=str(svc[field]).startswith(("container:", "service:")))
        mode = svc.get("network_mode")
        if mode:
            if str(mode).startswith(("container:", "service:")):
                bad(name, "network_mode_container", hard=True)
            elif mode == "host":
                bad(name, "network_mode_host")
            elif mode not in ("bridge", "none") and mode not in networks:
                bad(name, "network_mode_other")
        if svc.get("container_name"):
            bad(name, "container_name", hard=reserved_name(str(svc["container_name"]), reserved))
        for field in ("cap_add", "devices", "device_cgroup_rules", "sysctls", "cgroup_parent"):
            if svc.get(field):
                bad(name, field)
        if any(o not in NO_NEW_PRIVS for o in svc.get("security_opt") or []):
            bad(name, "security_opt")
        if type(svc.get("oom_score_adj")) is int and svc["oom_score_adj"] < 0:
            bad(name, "oom_score_adj")
        if "pids_limit" in svc and not (type(svc["pids_limit"]) is int and svc["pids_limit"] > 0):
            bad(name, "pids_limit")
        deploy = svc.get("deploy") or {}
        for key, value in deploy.items():
            if key not in DEPLOY_KEYS:
                bad(name, "key_deploy_" + key)
        for kind, block in (deploy.get("resources") or {}).items():
            if kind not in RESOURCE_KEYS:
                bad(name, "key_deploy_resources_" + kind)
                continue
            for key in block or {}:
                if key not in RESOURCE_VALUES:
                    bad(name, "key_deploy_" + kind + "_" + key)
        for net, entry in (svc.get("networks") or {}).items() if isinstance(svc.get("networks"), dict) else []:
            if net in external_nets and any(k in EXTERNAL_ATTACH for k in (entry or {})):
                bad(name, "external_network_attach", hard=True)
        for port in svc.get("ports") or []:
            if not isinstance(port, dict):
                bad(name, "port_form")
                continue
            if port.get("host_ip") not in (None, "", "127.0.0.1"):
                bad(name, "host_ip", ":" + str(port["host_ip"]))
            span = port_range(port.get("published"))
            if span is not None:
                for n in sorted({span[0], span[1]} | {r for r in reserved_ports if span[0] <= r <= span[1]}):
                    if (n < 1024 or n in reserved_ports) and ("port:%d" % n) not in allow:
                        broken.append(name + ":port_" + ("reserved" if n in reserved_ports else "low"))
        has_bind = False
        for vol in svc.get("volumes") or []:
            if not isinstance(vol, dict) or vol.get("type") not in ("bind", "volume", "tmpfs"):
                bad(name, "volume_type")
            elif vol["type"] == "bind":
                has_bind = True
                src = str(vol.get("source", ""))
                reads_only = vol.get("read_only") is True
                if src.rstrip("/").endswith("docker.sock"):
                    # the socket: the exception counts for the two sidecars only, never for an app service
                    bad(name, "docker_socket", ":" + src, hard=name not in SIDECARS)
                elif src.rstrip("/") == SECRET_DIR:
                    # the deployer's folder (key, config, registry token): the exception counts for the deployer alone, and only read-only
                    bad(name, "bind_mount", ":" + src, hard=name != "deployer" or not reads_only)
                elif src.startswith(SECRET_DIR + "/"):
                    # a single file of it (the app's signing key): read-only, and only for the service that needs it
                    bad(name, "bind_mount", ":" + src, hard=name not in ("app", "deployer") or not reads_only or src != SECRET_DIR + "/signing.key" and name == "app")
                else:
                    bad(name, "bind_mount", ":" + src)
        if has_bind and str(svc.get("user", "")).split(":")[0] in ("0", "root"):
            bad(name, "root_with_bind")
    for key, item in (config.get("volumes") or {}).items():
        item = item or {}
        for field in item:
            if field not in VOLUME_KEYS:
                bad(key, "volume_" + field, hard=True)
        if item.get("driver") not in (None, "", "local"):
            bad(key, "volume_driver", hard=True)
        vname = str(item.get("name") or key)
        if reserved_name(vname, reserved):
            bad(key, "volume_of_reserved", hard=True)
        if item.get("external") and vname not in external_allowed:
            bad(key, "external_not_allowed", hard=True)
        labels(key, item)
    for key, item in networks.items():
        item = item or {}
        for field in item:
            if field not in NETWORK_KEYS:
                bad(key, "network_" + field, hard=True)
        if item.get("driver") not in (None, "", "bridge"):
            bad(key, "network_driver", hard=True)
        nname = str(item.get("name") or key)
        # Compose renders the stack's own default network as `default` with the name `<project>_default` (seen with Compose 5.8): that one is the stack's, any other use of the words is refused
        own_default = key == "default" and not item.get("external") and nname in ("default", str(config.get("name", "")) + "_default")
        if (nname in NEVER_NAMES or key in NEVER_NAMES) and not own_default:
            bad(key, "network_name", hard=True)
        if reserved_name(nname, reserved):
            bad(key, "network_of_reserved", hard=True)
        if item.get("external") and nname not in external_allowed:
            bad(key, "external_not_allowed", hard=True)
        labels(key, item)
    for section in ("secrets", "configs"):
        for key, item in (config.get(section) or {}).items():
            if isinstance(item, dict) and (item.get("file") or item.get("environment")):
                bad(key, section + "_from_host")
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

    def source_problems(self, path):
        """The file as written: variables, and the keys that must not hide in it (env_file, build, include, extends, volumes_from). The rendered file is linted too; this is the second look."""
        with open(path, encoding="utf-8") as f:
            text = f.read()
        found = ["variables"] if VARIABLE.search(text) else []
        return found + sorted({"source:" + m.group(1) for m in SOURCE_WORDS.finditer(text)})

    def config(self, project, path):
        return json.loads(self.run(["docker", "compose", "-p", project, "-f", path, "config", "--format", "json", "--no-env-resolution"], 60)[1])

    def compose(self, project, path, *args, timeout=600):
        return self.run(["docker", "compose", "-p", project, "-f", path, *args], timeout)

    def containers(self, project):
        """The containers of a Compose project: service, image as written, state, health, restarts. No environment, no mounts."""
        ids = self.run(["docker", "ps", "-a", "-q", "--no-trunc", "--filter", "label=com.docker.compose.project=" + project])[1].decode().split()
        if not ids:
            return []
        rows = json.loads(self.run(["docker", "inspect", *ids])[1])
        return [{"service": r["Config"]["Labels"].get("com.docker.compose.service", ""), "image": r["Config"]["Image"], "state": r["State"]["Status"],
                 "health": (r["State"].get("Health") or {}).get("Status", ""), "restarts": r.get("RestartCount", 0), "exit_code": r["State"].get("ExitCode")} for r in rows]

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

    def rm_guard(self, name):
        """Removes a stopped guard (by its fixed name); a running one is never touched."""
        if GUARD_NAME.match(name):
            self.run(["docker", "rm", name], 30, check=False)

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


def fine(r):
    """A container is fine when it runs and, where it has a health check, is healthy; or when it is a one-shot (an init or a migration) that ended with exit code 0."""
    return (r["state"] == "running" and r["health"] in ("", "healthy")) or (r["state"] == "exited" and r.get("exit_code") == 0)


def is_good(rows, expected, health, check=http_ok):
    """Good: every container of the project is fine; the changed services run exactly the reference they should; and the HTTP check answers."""
    if not rows or not all(fine(r) for r in rows):
        return False
    by_service = {r["service"]: r["image"] for r in rows}
    if any(by_service.get(service) != ref for service, ref in expected.items()):
        return False
    return check(health)


def broken_for_good(rows):
    """A container that has failed (dead, or exited with a code but 0) or restarts again and again will not become good."""
    return any(r["state"] == "dead" or (r["state"] == "exited" and r.get("exit_code") != 0) or r["restarts"] > 3 for r in rows)


# ---------------------------------------------------------------- the guard (its own container; this file, `guard <spec>`)

class Clock:
    def __init__(self):
        self.now, self.sleep = time.monotonic, time.sleep


def watch(engine, project, expected, health, first_good, need, every, clock, check=http_ok):
    """True when the project becomes good within `first_good` seconds and then stays good for `need` checks in a row; a bad check starts the count again.
    False when the time is up, or a container has failed or restarts again and again."""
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
        self.fetch_lock = threading.Lock()              # one git fetch at a time: a list must not break the fetch of a deploy
        self._fetched = None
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

    def _fetch(self, max_age=0):
        """Fetch the repository, under the lock; with `max_age`, a fetch that is newer than that many seconds is enough (a list asks every few seconds at most)."""
        with self.fetch_lock:
            now = time.monotonic()
            if self._fetched is None or now - self._fetched >= max_age:
                self.engine.fetch()
                self._fetched = time.monotonic()

    def _prepare(self, stack, commit, emit):
        """Check the room, fetch, find the commit, export the folder, read and check the file (as written and as rendered). Returns (commit, path, config)."""
        if self.engine.free_gib() < 2:
            raise Refused("no_space")
        self._fetch()
        commit = commit or self.engine.head()
        if stack not in self.engine.stacks(commit) or not self.engine.has_commit(commit):
            raise Refused("not_found")
        dest = os.path.join(self.data, "work", stack, commit)
        shutil.rmtree(dest, ignore_errors=True)
        try:
            path = self.engine.export(stack, commit, dest)
            reasons = self._extra_files(dest, stack) or self.engine.source_problems(path)
            if reasons:
                raise Refused("unsafe_compose", reasons)
            config = self.engine.config(stack, path)
            reasons = lint(config, self.policy.allow.get(stack, frozenset()), self.policy.reserved_for(stack), self.policy.external_allowed, self.policy.reserved_ports)
            if reasons:
                raise Refused("unsafe_compose", reasons)
        except Refused:
            shutil.rmtree(dest, ignore_errors=True)               # a refused file is not kept
            raise
        return commit, path, config

    @staticmethod
    def _extra_files(dest, stack):
        """Nothing but docker-compose.yml, health.json and a README in the stack's folder, and no link: a `.env` or any other file is a way to bring something in. Empty when it is as it should be."""
        for folder, dirs, files in os.walk(os.path.join(dest, stack)):
            if dirs or folder != os.path.join(dest, stack) or any(f not in STACK_FILES or os.path.islink(os.path.join(folder, f)) for f in files):
                return ["stack:extra_file"]
        return []

    def _images_now(self, project):
        return {r["service"]: r["image"] for r in self.engine.containers(project)}

    def plan(self, args):
        stack = args["stack"]
        self.policy.check(stack, False, True, plan=True)    # a plan changes nothing: it may look at the stack that only a guarded update may change, and at a core stack
        commit, path, config = self._prepare(stack, args.get("commit"), None)
        old = self._images_now(stack)
        changes = [{"service": s, "old": old.get(s, ""), "new": ref} for s, ref in sorted(images_of(config).items()) if old.get(s) != ref]
        return {"commit": commit, "changes": changes, "baseline": self._meta(stack, "current") is not None}

    def deploy(self, args, emit):
        stack = args["stack"]
        self.policy.check(stack, args.get("core", False), False)
        self.reconcile(stack)
        commit, path, config = self._prepare(stack, args.get("commit"), emit)
        old = self._images_now(stack)
        emit({"progress": {"step": "pull"}})
        self.engine.compose(stack, path, "pull", timeout=900)
        emit({"progress": {"step": "up"}})
        self.engine.compose(stack, path, "up", "-d")
        expected = images_of(config)
        # `up` worked, so this is what runs now, whatever the wait says: the baseline is kept first
        self._keep(stack, path, {"commit": commit, "images": expected})
        self._cleanup(stack)
        end = self.clock.now() + 180
        while not all(self._images_now(stack).get(sv) == ref for sv, ref in expected.items()) or not all(fine(r) for r in self.engine.containers(stack)):
            if self.clock.now() > end:
                raise Refused("not_running")
            self.clock.sleep(3)
        return {"commit": commit, "changes": [{"service": sv, "old": old.get(sv, ""), "new": ref} for sv, ref in sorted(expected.items()) if old.get(sv) != ref]}

    def _cleanup(self, stack, keep=3):
        """The folders of old commits of this stack and the spec files of old guards: the newest `keep` stay."""
        for folder in (os.path.join(self.data, "work", stack), os.path.join(self.data, "guards")):
            try:
                entries = sorted((os.path.join(folder, n) for n in os.listdir(folder)), key=os.path.getmtime, reverse=True)
            except OSError:
                continue
            for old in entries[keep:]:
                shutil.rmtree(old, ignore_errors=True) if os.path.isdir(old) else os.path.exists(old) and os.unlink(old)

    def _keep(self, stack, path, meta):
        """A plain deploy: what ran before goes to `previous` (only when the deployer put it there: `current` exists); the new file becomes `current`."""
        if os.path.isdir(self._state_dir(stack, "current")):
            shutil.rmtree(self._state_dir(stack, "previous"), ignore_errors=True)
            shutil.copytree(self._state_dir(stack, "current"), self._state_dir(stack, "previous"))
        self._save(stack, "current", path, meta)

    def reconcile(self, stack):
        """A guarded update leaves a `candidate`. Its guard decides: good, it becomes `current` (the old one `previous`); rolled back, it is dropped; still running, the stack is busy.
        Once the result is read it is written to a small file of its own and the stopped guard container is removed (`deploy_status` reads the file from then on)."""
        meta = self._meta(stack, "candidate")
        if meta is None:
            return
        name = "guard-" + meta["job"]
        if name in [g["name"] for g in self.engine.guards()]:
            state, code = self.engine.guard_exit(name)
            if state == "running":
                raise Refused("busy")
            self._write_result(meta["job"], code, self.engine.guard_log(name))
            self.engine.rm_guard(name)
            if code == EXIT_OK:
                if os.path.isdir(self._state_dir(stack, "current")):
                    shutil.rmtree(self._state_dir(stack, "previous"), ignore_errors=True)
                    os.replace(self._state_dir(stack, "current"), self._state_dir(stack, "previous"))
                os.replace(self._state_dir(stack, "candidate"), self._state_dir(stack, "current"))
                return
        shutil.rmtree(self._state_dir(stack, "candidate"), ignore_errors=True)       # rolled back, failed, or the guard is gone: what ran before stands

    WORDS = {EXIT_OK: "ok", EXIT_ROLLED_BACK: "rolled_back", EXIT_ROLLBACK_FAILED: "rollback_failed"}

    def _result_path(self, job):
        return os.path.join(self.data, "guards", job + ".result.json")

    def _write_result(self, job, code, lines):
        os.makedirs(os.path.join(self.data, "guards"), exist_ok=True)
        with open(self._result_path(job), "w", encoding="utf-8") as f:
            json.dump({"state": self.WORDS.get(code, "guard_error"), "log": lines[-20:]}, f)

    def _write_spec(self, job_id, spec):
        spec_path = os.path.join(self.data, "guards", job_id + ".json")
        os.makedirs(os.path.dirname(spec_path), exist_ok=True)
        with open(spec_path, "w", encoding="utf-8") as f:
            json.dump(spec, f)
        return spec_path

    def _healthy_now(self, stack):
        rows = self.engine.containers(stack)
        if not rows or not all(fine(r) for r in rows):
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
        spec = {"project": stack, "health": args["health"], "old_compose": os.path.join(self._state_dir(stack, "current"), "docker-compose.yml"),
                "old_images": base["images"], "new_images": changes, "first_good": 420, "every": 10, "need": 6, "back_wait": 300}
        self._save(stack, "candidate", path, {"commit": commit, "images": images_of(config), "job": job_id})
        self.engine.start_guard(job_id, self._write_spec(job_id, spec), self.own_id)     # the guard first, then the change
        emit({"progress": {"step": "guard"}})
        emit({"progress": {"step": "pull"}})
        self.engine.compose(stack, path, "pull", timeout=900)
        emit({"progress": {"step": "up"}})
        self.engine.compose(stack, path, "up", "-d")
        self._cleanup(stack)
        return {"job": job_id, "commit": commit, "changes": [{"service": sv, "old": base["images"].get(sv, ""), "new": ref} for sv, ref in sorted(changes.items())]}

    def rollback(self, job_id, args, emit):
        stack = args["stack"]
        self.policy.check(stack, args.get("core", False), True)
        self.reconcile(stack)
        prev, cur = self._meta(stack, "previous"), self._meta(stack, "current")
        if prev is None or cur is None:
            raise Refused("no_baseline")
        if self.engine.free_gib() < 2:
            raise Refused("no_space")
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
        self._cleanup(stack)
        return {"job": job_id, "commit": prev["commit"], "changes": [{"service": sv, "old": cur["images"].get(sv, ""), "new": ref} for sv, ref in sorted(prev["images"].items()) if cur["images"].get(sv) != ref]}

    def status(self, args):
        name = "guard-" + args["job"]
        if name not in [g["name"] for g in self.engine.guards()]:
            try:                                            # a guard whose result was read: the file keeps it
                with open(self._result_path(args["job"]), encoding="utf-8") as f:
                    saved = json.load(f)
                return {"state": saved["state"], "log": saved["log"]}
            except (OSError, ValueError, KeyError):
                raise Refused("not_found") from None
        state, code = self.engine.guard_exit(name)
        return {"state": "running" if state == "running" else self.WORDS.get(code, "guard_error"), "log": self.engine.guard_log(name)}

    def dispatch(self, cmd, args, job_id, emit):
        if cmd == "ping":
            return {"version": VERSION}
        if cmd == "key.public":
            return {"key": self.key_public}
        if cmd == "stack.list":
            self._fetch(30)
            head = self.engine.head()
            return {"commit": head, "stacks": self.engine.stacks(head)}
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

    def __init__(self, path, allowed_uid, key, deployer, started=None):
        self.allowed_uid, self.key, self.deployer, self.nonces = allowed_uid, key, deployer, Nonces(started)
        self.threads = threading.BoundedSemaphore(MAX_THREADS)
        self.handled = 0
        if os.path.lexists(path):
            os.unlink(path)
        super().__init__(path, Handler)
        os.chmod(path, 0o666)                    # the volume is mounted by the docker app only; the kernel's peer user id is the check

    def process_request(self, request, client_address):
        """At most MAX_THREADS connections are served at once; the next one is told `busy` and closed, so no caller can make this program start threads without end."""
        if not self.threads.acquire(blocking=False):
            try:
                request.sendall(b'{"ok":false,"code":"busy"}\n')
            except OSError:
                pass
            self.shutdown_request(request)
            return
        super().process_request(request, client_address)

    def process_request_thread(self, request, client_address):
        try:
            super().process_request_thread(request, client_address)
        finally:
            self.threads.release()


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
