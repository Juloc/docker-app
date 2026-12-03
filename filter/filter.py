#!/usr/bin/env python3
"""The filter of the docker app: the one program that holds the Docker socket (docs/DESIGN.md section 4).

Step D1 read; V1 adds the load (stats), the logs (the last lines, and a follow stream) and three writes (start, stop, restart of a container or of a Compose
project). The caller speaks to it in COMMANDS over a unix socket (one line of JSON in, one or more lines of JSON out: progress lines, then one result with a
fixed code); it never passes a byte of that line on to Docker. For every command it builds its own Docker request: a fixed method, a path from constants and
checked values, the pinned API version in front, and its own label filter. Every answer is made new from named fields that were checked against a pattern;
nothing of Docker's answer is passed on as it came (no environment, no mounts, no command line, no ports).

Standard library only, no shell, one file. A command that is not in COMMANDS is refused, so every other writing call (create, exec, kill, ...) simply
does not exist here. The only POSTs ever sent are start and stop of a visible container that is not protected (ALLOWED_POST).
"""
import concurrent.futures
import http.client
import json
import os
import re
import select
import signal
import socket
import socketserver
import struct
import sys
import threading
import time
import urllib.parse

VERSION = "0.2.0"
API = "v1.57"                            # the Docker API description this program was written against; always sent in front of the path

MAX_LINE = 16 * 1024                     # one request line
MAX_ANSWER = 2 * 1024 * 1024             # one answer of Docker; with four commands at once the filter stays far below its 128 MB
MAX_CONTAINERS = 200
TIMEOUT = 10                             # seconds, for a caller's line and for one Docker request
MAX_CONNECTIONS = 4                       # commands at once
COMMAND_DEADLINE = 20                    # seconds for the whole of one command, all its Docker requests together
ID_CACHE_SECONDS = 3                     # how long the list of visible container ids is kept
LINE_DEADLINE = 2                        # seconds for the whole request line of one connection
LOG_DEADLINE = 10                        # seconds for "the last lines"
MAX_LOG_LINES = 200                      # lines of one "logs" answer
MAX_LOG_BYTES = 256 * 1024               # bytes read from Docker for one "logs" answer
MAX_LOG_FRAME = 1024 * 1024              # a single frame of Docker's log stream larger than this is refused
LOG_LINE_CHARS = 500                     # a longer line is cut
FOLLOW_SECONDS = 120                     # a follow ends after this; the caller asks again
MAX_FOLLOWS = 2                          # follow streams at once, on top of the four commands
WRITE_DEADLINE = 150                     # seconds for one writing command (stop waits at most STOP_GRACE for each container, then Docker kills it)
STOP_GRACE = 10                          # seconds Docker waits before it kills a container that was asked to stop
WRITE_TIMEOUT = 40                       # seconds for one start or stop request to Docker
START_DEADLINE = 60                      # seconds for each start of a restart's second half; it has its own call, so a caller that leaves cannot leave a stack stopped
LOG_CACHE_SECONDS = 3                    # the last lines of one container are kept this long
LOG_RATE = (20, 10)                      # at most this many uncached "logs" reads in this many seconds, all containers together
STATS_THREADS = 8                        # containers asked for their load at once
MAX_STATS = 100

# The only labels that make a container visible (DESIGN 4.4): the family's own kind label, and the Compose project label, so the page can show each stack.
# A root-owned file may widen or narrow this later (D6); D1 has it fixed in the code.
VISIBLE_LABELS = ("io.julos.kind", "com.docker.compose.project")

NAME = re.compile(r"[A-Za-z0-9][A-Za-z0-9_.-]{0,127}\Z", re.ASCII)
REFERENCE = re.compile(r"[A-Za-z0-9][A-Za-z0-9._:/@-]{0,299}\Z", re.ASCII)
IMAGE_ID = re.compile(r"sha256:[0-9a-f]{64}\Z", re.ASCII)
CONTAINER_ID = re.compile(r"[0-9a-f]{64}\Z", re.ASCII)
DIGEST_IN_REFERENCE = re.compile(r"@(sha256:[0-9a-f]{64})\Z", re.ASCII)
STAMP = re.compile(r"[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9:.]{8,20}(Z|[+-][0-9]{2}:[0-9]{2})\Z", re.ASCII)
VERSION_TEXT = re.compile(r"[0-9A-Za-z][0-9A-Za-z._+-]{0,63}\Z", re.ASCII)
WORD = re.compile(r"[A-Za-z0-9._-]{1,64}\Z", re.ASCII)
STATES = {"created", "running", "paused", "restarting", "removing", "exited", "dead"}
HEALTH = {"healthy", "unhealthy", "starting"}

# The Docker calls this program ever makes (DESIGN appendix B). GET reads; the only POSTs are start and stop of one container by its full id. A path that
# does not match is a bug and is refused before it leaves.
ALLOWED_DOCKER = (
    re.compile(r"/_ping\Z"),
    re.compile(r"/version\Z"),
    re.compile(r"/info\Z"),
    re.compile(r"/containers/json\Z"),
    re.compile(r"/containers/[0-9a-f]{64}/json\Z"),
    re.compile(r"/containers/[0-9a-f]{64}/stats\Z"),
    re.compile(r"/containers/[0-9a-f]{64}/logs\Z"),
    re.compile(r"/images/sha256:[0-9a-f]{64}/json\Z"),
)
ALLOWED_POST = (
    re.compile(r"/containers/[0-9a-f]{64}/(start|stop)\Z"),
)
TIMESTAMP_PREFIX = re.compile(r"([0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9:.]{8,20}Z) (.*)\Z", re.ASCII | re.DOTALL)
ANSI = re.compile(r"\x1b\[[0-9;?]*[ -/]*[@-~]")
CONTROL = re.compile(r"[\x00-\x08\x0b-\x1f\x7f-\x9f]")


class Refused(Exception):
    """A fixed code for the caller; never text of the request."""

    def __init__(self, code):
        super().__init__(code)
        self.code = code


# ---------------------------------------------------------------- the front: one strict line of JSON

def _no_double_keys(pairs):
    out = {}
    for key, value in pairs:
        if key in out:
            raise Refused("bad_request")
        out[key] = value
    return out


def _refuse_constant(_name):
    raise Refused("bad_request")


def _refuse_float(_text):
    raise Refused("bad_request")


def _check_values(value, depth=0):
    """No null, no number with a fraction, nothing deeper than two levels."""
    if depth > 2 or value is None or isinstance(value, float):
        raise Refused("bad_request")
    if isinstance(value, dict):
        for v in value.values():
            _check_values(v, depth + 1)
    elif isinstance(value, list):
        for v in value:
            _check_values(v, depth + 1)


def parse_line(raw):
    """One request line (bytes, without the newline) to a dict, or Refused."""
    if len(raw) > MAX_LINE:
        raise Refused("too_large")
    try:
        text = raw.decode("utf-8")
    except UnicodeDecodeError:
        raise Refused("bad_request") from None
    try:
        value = json.loads(text, object_pairs_hook=_no_double_keys, parse_float=_refuse_float, parse_constant=_refuse_constant)
    except (ValueError, RecursionError):
        raise Refused("bad_request") from None
    if not isinstance(value, dict):
        raise Refused("bad_request")
    _check_values(value)
    return value


class Bool:
    """A JSON true or false."""

    def match(self, value):
        return isinstance(value, bool)


class Int:
    """A whole number between two bounds (a JSON number, never a string, never a boolean)."""

    def __init__(self, low, high):
        self.low, self.high = low, high

    def match(self, value):
        return isinstance(value, int) and not isinstance(value, bool) and self.low <= value <= self.high


# fixed commands: name -> {field: pattern}; a field not named here is refused, a command not named here does not exist
COMMANDS = {
    "ping": {},
    "versions": {},
    "list": {},
    "inspect": {"name": NAME},
    "images": {},
    "stats": {},
    "logs": {"name": NAME, "lines": Int(1, MAX_LOG_LINES), "protected_ok": Bool()},
    "logs.follow": {"name": NAME, "lines": Int(0, MAX_LOG_LINES), "protected_ok": Bool()},
    "container.start": {"name": NAME},
    "container.stop": {"name": NAME},
    "container.restart": {"name": NAME},
    "project.start": {"project": NAME},
    "project.stop": {"project": NAME},
    "project.restart": {"project": NAME},
}
OPTIONAL = {"protected_ok"}              # a field that may be left out (it is then false)
WRITES = tuple(c for c in COMMANDS if c.startswith(("container.", "project.")))
# what one command may spend in total; every other command has COMMAND_DEADLINE
SECONDS = {"logs": LOG_DEADLINE, "logs.follow": FOLLOW_SECONDS, **{c: WRITE_DEADLINE for c in WRITES}}


def validate(request):
    cmd = request.get("cmd")
    if not isinstance(cmd, str) or cmd not in COMMANDS:
        raise Refused("unknown_command")
    fields = COMMANDS[cmd]
    for key in request:
        if key != "cmd" and key not in fields:
            raise Refused("unknown_field")
    args = {}
    for key, pattern in fields.items():
        if key in OPTIONAL and key not in request:
            args[key] = False
            continue
        value = request.get(key)
        if isinstance(pattern, (Int, Bool)):
            ok = pattern.match(value)
        else:
            ok = isinstance(value, str) and pattern.match(value)
        if not ok:
            raise Refused("bad_value")
        args[key] = value
    return cmd, args


# ---------------------------------------------------------------- Docker: our own requests, our own reading

class UnixConnection(http.client.HTTPConnection):
    def __init__(self, path):
        super().__init__("localhost", timeout=TIMEOUT)
        self._path = path

    def connect(self):
        sock = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
        try:
            sock.settimeout(self.timeout)
            sock.connect(self._path)
        except OSError:
            sock.close()
            raise
        self.sock = sock


class Call:
    """What one command may spend: an overall deadline, and a way to tell that the caller has gone (nobody is left to answer)."""

    def __init__(self, deadline=None, alive=None):
        self.deadline = time.monotonic() + COMMAND_DEADLINE if deadline is None else deadline
        self.alive = alive

    def left(self):
        left = self.deadline - time.monotonic()
        if left <= 0:
            raise Refused("timeout")
        if self.alive is not None and not self.alive():
            raise Refused("gone")
        return left


def caller_alive(sock):
    """False when the caller has closed its end (a peek that finds the end of the stream)."""
    try:
        readable, _, _ = select.select([sock], [], [], 0)
        return not (readable and sock.recv(1, socket.MSG_PEEK) == b"")
    except OSError:
        return False


class Docker:
    def __init__(self, socket_path, protected=(), own_id=""):
        self.socket_path = socket_path
        self._ids = (0.0, [])                                   # when, and the visible ids found then
        self._ids_lock = threading.Lock()
        self.protected = frozenset(protected)                   # names and Compose projects no writing command may touch (the root-owned stack file sets them)
        self.own_id = own_id                                    # the short id of this filter's own container (HOSTNAME): its whole project is protected too
        self.write_lock = threading.Lock()                      # one writing command at a time
        self.own_names = None                                   # names of this filter's own container and project, once found
        self.log_cache = {}                                     # (name, lines) -> (when, answer)
        self.log_reads = []                                     # when the uncached log reads were made
        self.log_lock = threading.Lock()

    def _send(self, method, path, query, call, timeout, limit):
        """One request with the pinned version in front: (status, body, cut). The method and the path must be on the lists, or it is a bug and nothing leaves."""
        allowed = ALLOWED_DOCKER if method == "GET" else ALLOWED_POST if method == "POST" else ()
        if not any(p.match(path) for p in allowed):
            raise Refused("internal")
        call = call or Call()
        target = "/" + API + path
        if query:
            target += "?" + urllib.parse.urlencode(query)
        conn = UnixConnection(self.socket_path)
        try:
            conn.timeout = min(timeout, call.left())
            conn.request(method, target, headers={"Host": "docker", "Connection": "close"})
            resp = conn.getresponse()
            status = resp.status
            body = b""
            while len(body) <= limit:
                call.left()                                     # the whole command has a deadline, and the caller may have gone
                chunk = resp.read(65536)
                if not chunk:
                    break
                body += chunk
        except (OSError, http.client.HTTPException):
            raise Refused("docker_unavailable") from None
        finally:
            conn.close()
        return status, body[:limit], len(body) > limit

    def get(self, path, query=None, call=None):
        """One GET; the body of the answer as parsed JSON (limited), or Refused."""
        status, body, cut = self._send("GET", path, query, call, TIMEOUT, MAX_ANSWER)
        if cut:
            raise Refused("docker_refused")
        if status == 404:
            raise Refused("not_found")
        if status != 200:
            raise Refused("docker_refused")
        if path == "/_ping":
            return {"ok": body.strip() == b"OK"}
        try:
            return json.loads(body.decode("utf-8"))
        except (ValueError, UnicodeDecodeError, RecursionError):
            raise Refused("docker_refused") from None

    def raw(self, path, query, call, limit):
        """One GET whose body is not JSON (a log): the bytes up to the limit and whether more was left."""
        status, body, cut = self._send("GET", path, query, call, TIMEOUT, limit)
        if status == 404:
            raise Refused("not_found")
        if status != 200:
            raise Refused("docker_refused")
        return body, cut

    def post(self, path, query, call):
        """One POST (start or stop): True when it was done, False when Docker says it was already so (304)."""
        status, _body, _cut = self._send("POST", path, query, call, WRITE_TIMEOUT, 65536)
        if status == 404:
            raise Refused("not_found")
        if status in (204, 200):
            return True
        if status == 304:
            return False
        raise Refused("docker_refused")

    def follow(self, cid, tail, call, on_bytes):
        """The log of one container as it grows: a raw HTTP/1.0 request (so Docker sends no chunks), the body handed on in pieces until the deadline or the caller has gone."""
        path = "/containers/" + cid + "/logs"
        if not any(p.match(path) for p in ALLOWED_DOCKER):
            raise Refused("internal")
        query = urllib.parse.urlencode({"stdout": "1", "stderr": "1", "follow": "1", "tail": str(tail), "timestamps": "1"})
        sock = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
        try:
            sock.settimeout(min(TIMEOUT, call.left()))
            sock.connect(self.socket_path)
            sock.sendall(("GET /" + API + path + "?" + query + " HTTP/1.0\r\nHost: docker\r\n\r\n").encode("ascii"))
            head = b""
            while b"\r\n\r\n" not in head:
                if len(head) > 16384:
                    raise Refused("docker_refused")
                sock.settimeout(min(TIMEOUT, call.left()))
                chunk = sock.recv(4096)
                if not chunk:
                    raise Refused("docker_refused")
                head += chunk
            head, _, rest = head.partition(b"\r\n\r\n")
            parts = head.split(b" ", 2)
            status = int(parts[1]) if len(parts) > 1 and parts[1].isdigit() else 0
            if status == 404:
                raise Refused("not_found")
            if status != 200:
                raise Refused("docker_refused")
            if b"chunked" in head.lower():
                raise Refused("docker_refused")                 # asked for HTTP/1.0 on purpose; a chunked body would need a reader this program does not have
            if rest:
                on_bytes(rest)
            while True:
                left = call.left()
                readable, _, _ = select.select([sock], [], [], min(left, 1.0))
                if not readable:
                    continue
                chunk = sock.recv(65536)
                if not chunk:
                    return
                on_bytes(chunk)
        except (OSError, ValueError):
            raise Refused("docker_unavailable") from None
        finally:
            sock.close()


def text(value, pattern, default=None):
    """A string of Docker's that matches the pattern as a whole; anything else becomes the default."""
    if isinstance(value, str) and pattern.match(value):
        return value
    return default


def number(value, low, high, default=0):
    if isinstance(value, bool) or not isinstance(value, int):
        return default
    return value if low <= value <= high else default


def flag(value):
    return value is True


def visible(labels):
    return isinstance(labels, dict) and any(isinstance(k, str) and k in labels for k in VISIBLE_LABELS)


def label_text(labels, key, pattern):
    return text(labels.get(key), pattern) if isinstance(labels, dict) else None


def digests_of(image):
    """The sha256 fingerprints of an image's registry references, as 'sha256:...' texts."""
    found = []
    for ref in image.get("RepoDigests") or []:
        m = DIGEST_IN_REFERENCE.search(ref) if isinstance(ref, str) else None
        if m and m.group(1) not in found:
            found.append(m.group(1))
    return found[:8]


def order(rows):
    """The start order of the containers of one project: a container after what it depends on (the Compose label), otherwise by name. A cycle or an unknown name changes nothing but the order."""
    by_service = {r["service"]: r for r in rows if r["service"]}
    wanted = {}
    for r in rows:
        label = r.get("depends_on") or ""
        wanted[r["name"]] = [d.split(":")[0] for d in label.split(",") if d]
    done, out = set(), []

    def visit(row, trail):
        if row["name"] in done or row["name"] in trail:
            return
        for dep in wanted.get(row["name"], []):
            if dep in by_service:
                visit(by_service[dep], trail | {row["name"]})
        done.add(row["name"])
        out.append(row)

    for r in sorted(rows, key=lambda r: r["name"]):
        visit(r, frozenset())
    return out


class LogDecoder:
    """Docker's log stream into lines. A container without a terminal sends frames (a header of eight bytes: the stream, three zeros, the length); one with a terminal sends plain text.
    Every line is cut to a length, loses its colour codes and control characters, and comes out as {t, s, m}: the time Docker wrote, out or err, the message."""

    def __init__(self, emit):
        self.emit = emit
        self.buf = b""
        self.mode = None
        self.partial = {1: b"", 2: b""}

    def feed(self, data):
        self.buf += data
        while True:
            if self.mode is None:
                if len(self.buf) < 8:
                    return
                self.mode = "frames" if self.buf[0] in (0, 1, 2) and self.buf[1:4] == b"\0\0\0" else "raw"
            if self.mode == "raw":
                data, self.buf = self.buf, b""
                self.lines(1, data)
                return
            if len(self.buf) < 8:
                return
            size = struct.unpack(">I", self.buf[4:8])[0]
            if size > MAX_LOG_FRAME:
                raise Refused("docker_refused")
            if len(self.buf) < 8 + size:
                return
            stream, payload, self.buf = self.buf[0], self.buf[8:8 + size], self.buf[8 + size:]
            self.lines(2 if stream == 2 else 1, payload)

    def lines(self, stream, payload):
        parts = (self.partial[stream] + payload).split(b"\n")
        self.partial[stream] = parts.pop()
        if len(self.partial[stream]) > 8 * LOG_LINE_CHARS:      # a line that never ends is cut here
            parts.append(self.partial[stream])
            self.partial[stream] = b""
        for part in parts:
            self.emit(log_line(stream, part))

    def finish(self):
        if self.mode is None and self.buf:
            self.lines(1, self.buf)
        for stream in (1, 2):
            if self.partial[stream]:
                self.emit(log_line(stream, self.partial[stream]))
                self.partial[stream] = b""


def log_line(stream, raw):
    line = raw.decode("utf-8", "replace").rstrip("\r")
    when = ""
    m = TIMESTAMP_PREFIX.match(line)
    if m:
        when, line = m.group(1), m.group(2)
    line = CONTROL.sub(" ", ANSI.sub("", line))
    return {"t": when, "s": "err" if stream == 2 else "out", "m": line[:LOG_LINE_CHARS]}


class Reader:
    """The reading commands. Everything is made new from named, checked fields."""

    def __init__(self, docker, call=None, emit=None, info=None):
        self.docker = docker
        self.call = call or Call()
        self.emit = emit or (lambda _line: None)               # a progress line to the caller, at once
        self.info = info if info is not None else {}           # what the log line of the command may say besides its name (a checked name)

    def get(self, path, query=None):
        return self.docker.get(path, query, self.call)

    def visible_ids(self):
        """Full ids of the containers the filter may show: its own label filter, one request per label, merged. Docker's answer is checked again.
        The list is kept for a few seconds, so a caller that asks again and again costs Docker nothing."""
        with self.docker._ids_lock:
            when, kept = self.docker._ids
            if time.monotonic() - when < ID_CACHE_SECONDS:
                return list(kept)
        ids = []
        for label in VISIBLE_LABELS:
            query = {"all": "1", "filters": json.dumps({"label": [label]}, separators=(",", ":"))}
            for entry in self.get("/containers/json", query) or []:
                if not isinstance(entry, dict) or not visible(entry.get("Labels")):
                    continue                                    # Docker was asked for the label; what does not carry it is dropped anyway
                cid = text(entry.get("Id"), CONTAINER_ID)
                if cid and cid not in ids:
                    ids.append(cid)
        ids = ids[:MAX_CONTAINERS]
        with self.docker._ids_lock:
            self.docker._ids = (time.monotonic(), ids)
        return list(ids)

    def container(self, cid):
        raw = self.get("/containers/" + cid + "/json")
        if not isinstance(raw, dict):
            raise Refused("docker_refused")
        config = raw.get("Config") if isinstance(raw.get("Config"), dict) else {}
        labels = config.get("Labels") if isinstance(config.get("Labels"), dict) else {}
        if not visible(labels):
            raise Refused("not_found")
        state = raw.get("State") if isinstance(raw.get("State"), dict) else {}
        health = state.get("Health") if isinstance(state.get("Health"), dict) else {}
        host = raw.get("HostConfig") if isinstance(raw.get("HostConfig"), dict) else {}
        policy = host.get("RestartPolicy") if isinstance(host.get("RestartPolicy"), dict) else {}
        name = text((raw.get("Name") or "").lstrip("/"), NAME)
        if name is None:
            raise Refused("not_found")
        return {
            "id": cid[:12],
            "name": name,
            "stack": label_text(labels, "com.docker.compose.project", NAME),
            "service": label_text(labels, "com.docker.compose.service", NAME),
            "depends_on": text(labels.get("com.docker.compose.depends_on"), re.compile(r"[A-Za-z0-9_.:,-]{0,600}\Z", re.ASCII), ""),
            "app": label_text(labels, "io.julos.app", NAME),
            "kind": label_text(labels, "io.julos.kind", WORD),
            "gen": label_text(labels, "io.julos.gen", WORD),
            "image": text(config.get("Image"), REFERENCE),
            "image_id": text(raw.get("Image"), IMAGE_ID),
            "created": text(raw.get("Created"), STAMP),
            "state": text(state.get("Status"), WORD) if text(state.get("Status"), WORD) in STATES else "unknown",
            "running": flag(state.get("Running")),
            "health": health.get("Status") if health.get("Status") in HEALTH else "none",
            "exit_code": number(state.get("ExitCode"), 0, 65535),
            "oom_killed": flag(state.get("OOMKilled")),
            "restarts": number(raw.get("RestartCount"), 0, 10 ** 9),
            "restart_policy": text(policy.get("Name"), WORD) or "no",
            "started_at": text(state.get("StartedAt"), STAMP),
            "finished_at": text(state.get("FinishedAt"), STAMP),
        }

    def image(self, image_id):
        raw = self.get("/images/" + image_id + "/json")
        if not isinstance(raw, dict):
            raise Refused("docker_refused")
        config = raw.get("Config") if isinstance(raw.get("Config"), dict) else {}
        labels = config.get("Labels") if isinstance(config.get("Labels"), dict) else {}
        tags = [t for t in (raw.get("RepoTags") or []) if isinstance(t, str) and REFERENCE.match(t)]
        return {
            "id": image_id,
            "tags": tags[:8],
            "fingerprints": digests_of(raw),
            "version": text(labels.get("org.opencontainers.image.version"), VERSION_TEXT),
            "created": text(raw.get("Created"), STAMP),
            "size": number(raw.get("Size"), 0, 2 ** 50),
            "os": text(raw.get("Os"), WORD),
            "arch": text(raw.get("Architecture"), WORD),
        }

    # -- the commands

    def ping(self, _args):
        try:
            ok = self.get("/_ping")["ok"]
        except Refused:
            ok = False
        return {"filter": VERSION, "api": API, "docker": ok}

    def versions(self, _args):
        raw = self.get("/version")
        if not isinstance(raw, dict):
            raise Refused("docker_refused")
        return {
            "filter": VERSION,
            "api": API,
            "docker": {
                "version": text(raw.get("Version"), VERSION_TEXT),
                "api": text(raw.get("ApiVersion"), VERSION_TEXT),
                "min_api": text(raw.get("MinAPIVersion"), VERSION_TEXT),
                "os": text(raw.get("Os"), WORD),
                "arch": text(raw.get("Arch"), WORD),
            },
        }

    def rows(self):
        """The visible containers as fixed rows. One that went away, lost its label or has a name that is no plain name between the two requests is left out."""
        for cid in self.visible_ids():
            try:
                yield self.container(cid)
            except Refused as odd:
                if odd.code not in ("not_found", "docker_refused"):
                    raise                                       # Docker away, a deadline, a caller gone: the whole command stops

    def image_or_none(self, image_id):
        """The image of a container, or None when it was removed or Docker's answer for it is odd: the container is still shown, without a fingerprint."""
        if not image_id:
            return None
        try:
            return self.image(image_id)
        except Refused as odd:
            if odd.code not in ("not_found", "docker_refused"):
                raise
            return None

    def list(self, _args):
        containers, images = [], {}
        for row in self.rows():
            if row["image_id"] not in images:
                images[row["image_id"]] = self.image_or_none(row["image_id"])
            image = images[row["image_id"]]
            row["fingerprints"] = image["fingerprints"] if image else []
            row["version"] = image["version"] if image else None
            containers.append(row)
        return {"containers": containers}

    def inspect(self, args):
        wanted = args["name"]
        for row in self.rows():
            if row["name"] == wanted:
                image = self.image_or_none(row["image_id"])
                row["fingerprints"] = image["fingerprints"] if image else []
                row["version"] = image["version"] if image else None
                return {"container": row}
        raise Refused("not_found")

    def images(self, _args):
        out, seen = [], set()
        for row in self.rows():
            image_id = row["image_id"]
            if image_id and image_id not in seen:
                seen.add(image_id)
                if (image := self.image_or_none(image_id)) is not None:
                    out.append(image)
        return {"images": out}

    # -- the load

    def entries(self, running_only=True):
        """(full id, name) of the visible containers (the running ones, or all): its own label filter, one request per label, merged and checked again."""
        out = {}
        for label in VISIBLE_LABELS:
            query = {"filters": json.dumps({"label": [label]}, separators=(",", ":"))}
            if not running_only:
                query["all"] = "1"
            for entry in self.get("/containers/json", query) or []:
                if not isinstance(entry, dict) or not visible(entry.get("Labels")):
                    continue
                cid = text(entry.get("Id"), CONTAINER_ID)
                names = entry.get("Names") if isinstance(entry.get("Names"), list) else []
                name = text((names[0] if names and isinstance(names[0], str) else "").lstrip("/"), NAME)
                if cid and name and cid not in out:
                    out[cid] = name
        return list(out.items())[:MAX_STATS]

    def one_stats(self, cid, name):
        raw = self.get("/containers/" + cid + "/stats", {"stream": "false", "one-shot": "false"})
        if not isinstance(raw, dict):
            raise Refused("docker_refused")
        cpu = raw.get("cpu_stats") if isinstance(raw.get("cpu_stats"), dict) else {}
        pre = raw.get("precpu_stats") if isinstance(raw.get("precpu_stats"), dict) else {}
        usage = cpu.get("cpu_usage") if isinstance(cpu.get("cpu_usage"), dict) else {}
        pre_usage = pre.get("cpu_usage") if isinstance(pre.get("cpu_usage"), dict) else {}
        big = 2 ** 62
        used, pre_used = number(usage.get("total_usage"), 0, big), number(pre_usage.get("total_usage"), 0, big)
        system, pre_system = number(cpu.get("system_cpu_usage"), 0, big), number(pre.get("system_cpu_usage"), 0, big)
        cpus = number(cpu.get("online_cpus"), 1, 4096, 0) or len(usage.get("percpu_usage") or []) or 1
        tenths = 0
        if used > pre_used and system > pre_system:
            tenths = min(int(round((used - pre_used) / (system - pre_system) * cpus * 1000)), cpus * 1000)
        memory = raw.get("memory_stats") if isinstance(raw.get("memory_stats"), dict) else {}
        detail = memory.get("stats") if isinstance(memory.get("stats"), dict) else {}
        cache = number(detail.get("inactive_file"), 0, big) or number(detail.get("total_inactive_file"), 0, big)
        mem_used = max(0, number(memory.get("usage"), 0, big) - cache)
        rx = tx = 0
        for card in (raw.get("networks") if isinstance(raw.get("networks"), dict) else {}).values():
            if isinstance(card, dict):
                rx += number(card.get("rx_bytes"), 0, big)
                tx += number(card.get("tx_bytes"), 0, big)
        read = write = 0
        blkio = raw.get("blkio_stats") if isinstance(raw.get("blkio_stats"), dict) else {}
        for entry in blkio.get("io_service_bytes_recursive") or []:
            if isinstance(entry, dict) and isinstance(entry.get("op"), str):
                op = entry["op"].lower()
                if op == "read":
                    read += number(entry.get("value"), 0, big)
                elif op == "write":
                    write += number(entry.get("value"), 0, big)
        return {"name": name, "id": cid[:12], "cpu_tenths": tenths, "mem_used": mem_used, "mem_limit": number(memory.get("limit"), 0, big),
                "net_rx": rx, "net_tx": tx, "io_read": read, "io_write": write}

    def stats(self, _args):
        """The load of every running visible container (CPU in tenths of a per cent of one machine's core count times 100, memory, network and disk counters) and
        the machine's own numbers: its cores, its memory and the disk Docker lives on. The counters only grow; the caller makes rates from two looks."""
        entries = self.entries()
        rows, failed = [], []

        def work(entry):
            try:
                rows.append(self.one_stats(*entry))
            except Refused as odd:
                if odd.code not in ("not_found", "docker_refused"):
                    failed.append(odd)                          # Docker away, a deadline, a caller gone: the whole command stops

        with concurrent.futures.ThreadPoolExecutor(max_workers=STATS_THREADS) as pool:
            list(pool.map(work, entries))
        if failed:
            raise failed[0]
        info = self.get("/info")
        info = info if isinstance(info, dict) else {}
        try:
            disk = os.statvfs(os.environ.get("FILTER_DISK_PATH", "/"))
            disk_total, disk_free = disk.f_blocks * disk.f_frsize, disk.f_bavail * disk.f_frsize
        except OSError:
            disk_total = disk_free = 0
        rows.sort(key=lambda r: r["name"])
        return {"containers": rows, "host": {"cpus": number(info.get("NCPU"), 0, 4096), "mem_total": number(info.get("MemTotal"), 0, 2 ** 50), "disk_total": disk_total, "disk_free": disk_free}}

    # -- the logs

    def find_id(self, name):
        """The full id of the visible container of that name; the name is only ever looked up, never sent on."""
        for cid, found in self.entries(running_only=False):
            if found == name:
                return cid
        raise Refused("not_found")

    def full_id(self, short):
        for cid in self.visible_ids():
            if cid.startswith(short):
                return cid
        raise Refused("not_found")

    def logs(self, args):
        """The last lines of one visible container: at most 200 lines, 256 KiB read and 10 seconds. Never a live stream (that is logs.follow)."""
        cid = self.find_id(args["name"])
        self.check_log_allowed(cid, args)
        key = (args["name"], args["lines"])
        with self.docker.log_lock:
            when, kept = self.docker.log_cache.get(key, (0.0, None))
            if kept is not None and time.monotonic() - when < LOG_CACHE_SECONDS:
                return kept
            now = time.monotonic()
            self.docker.log_reads[:] = [t for t in self.docker.log_reads if now - t < LOG_RATE[1]]
            if len(self.docker.log_reads) >= LOG_RATE[0]:
                raise Refused("busy")
            self.docker.log_reads.append(now)
        query = {"stdout": "1", "stderr": "1", "tail": str(args["lines"]), "timestamps": "1"}
        body, cut = self.docker.raw("/containers/" + cid + "/logs", query, self.call, MAX_LOG_BYTES)
        lines = []
        decoder = LogDecoder(lines.append)
        decoder.feed(body)
        if not cut:
            decoder.finish()                                    # a cut stream ends in the middle of a line: that line is left out
        answer = {"lines": lines[-args["lines"]:], "truncated": cut}
        with self.docker.log_lock:
            self.docker.log_cache[key] = (time.monotonic(), answer)
            if len(self.docker.log_cache) > 64:
                self.docker.log_cache.clear()
        return answer

    def check_log_allowed(self, cid, args):
        """The log of a protected container (the core's, this filter's own project) may hold setup codes: only a caller that says it may write (protected_ok) gets it."""
        if args["protected_ok"]:
            return
        row = self.container(cid[:64])
        protected = self.protected_names()                      # fails closed when the filter does not know its own project
        if row["name"] in protected or (row["stack"] or "") in protected:
            raise Refused("protected")

    def logs_follow(self, args):
        """The last lines, then the new ones as they come, each as one progress line, until the deadline (the caller asks again) or until the caller has gone."""
        cid = self.find_id(args["name"])
        self.check_log_allowed(cid, args)
        decoder = LogDecoder(lambda line: self.emit({"line": line}))
        try:
            self.docker.follow(cid, args["lines"], self.call, decoder.feed)
        except Refused as odd:
            if odd.code != "timeout":
                raise
            return {"ended": "deadline"}
        decoder.finish()
        return {"ended": "closed"}

    # -- the writes: start and stop, of one container or of one Compose project

    def protected_names(self):
        """Names and projects that no writing command may touch: the root-owned list, and the filter's own project (found by its own container id)."""
        names = set(self.docker.protected)
        if self.docker.own_names is None:
            found = set()
            if self.docker.own_id:
                for row in self.rows():
                    if row["id"] == self.docker.own_id[:12]:
                        found.update(x for x in (row["name"], row["stack"]) if x)
            if not found:
                # fail closed: a filter that cannot tell which project is its own could stop itself and the app, so it writes nothing
                log("self", "own container not found (HOSTNAME is not the short id of a visible container): no start or stop is allowed")
                raise Refused("self_unknown")
            self.docker.own_names = frozenset(found)
        return names | self.docker.own_names

    def targets(self, args):
        """The containers a writing command is about, in the order they start (dependencies first); Refused when there are none, or one is protected."""
        rows = list(self.rows())
        if "name" in args:
            chosen = [r for r in rows if r["name"] == args["name"]]
            self.info["target"] = args["name"]
        else:
            chosen = [r for r in rows if r["stack"] == args["project"]]
            self.info["target"] = args["project"]
        if not chosen:
            raise Refused("not_found")
        protected = self.protected_names()
        if any(r["name"] in protected or (r["stack"] or "") in protected for r in chosen):
            raise Refused("protected")
        return order(chosen)

    def act(self, phase, row, cid, call=None, everything_fails_softly=False):
        """One start or one stop, with its progress lines; 'done', 'unchanged' or 'failed'. Only the exact ids of a checked, visible row are ever sent. The second half of a restart passes its own call and
        everything_fails_softly, so that nothing stops it from starting what it has stopped."""
        want_running = phase == "start"
        if row["running"] == want_running:
            self.emit({"progress": {"phase": phase, "name": row["name"], "state": "unchanged"}})
            return "unchanged"
        self.emit({"progress": {"phase": phase, "name": row["name"], "state": "begin"}})
        query = {"t": str(STOP_GRACE)} if phase == "stop" else None
        try:
            changed = self.docker.post("/containers/" + cid + "/" + phase, query, call or self.call)
        except Refused as odd:
            if odd.code in ("not_found", "docker_refused") or everything_fails_softly:
                self.emit({"progress": {"phase": phase, "name": row["name"], "state": "failed"}})
                return "failed"
            raise
        state = "done" if changed else "unchanged"
        self.emit({"progress": {"phase": phase, "name": row["name"], "state": state}})
        return state

    def write(self, phases, args):
        if not self.docker.write_lock.acquire(blocking=False):
            raise Refused("busy")                               # one writing command at a time
        try:
            rows = self.targets(args)
            ids = {row["name"]: self.full_id(row["id"]) for row in rows}        # found before anything is stopped
            result = {"stopped": [], "started": [], "unchanged": [], "failed": []}
            pending = None
            if "stop" in phases:
                try:
                    for row in reversed(rows):
                        state = self.act("stop", row, ids[row["name"]])
                        result["stopped" if state == "done" else state].append(row["name"])
                except Refused as odd:
                    if "start" not in phases:
                        raise
                    pending = odd                               # a deadline, a caller that left, Docker away: what was stopped is still started
            if "start" in phases:
                for row in rows:
                    # the second half of a restart has a call of its own: no deadline of the command, no look at the caller
                    call = Call(deadline=time.monotonic() + START_DEADLINE, alive=None) if "stop" in phases else None
                    state = self.act("start", dict(row, running=row["running"] and "stop" not in phases), ids[row["name"]], call, "stop" in phases)
                    result["started" if state == "done" else state].append(row["name"])
            if pending is not None:
                raise pending
            return result
        finally:
            self.docker.write_lock.release()

    def container_start(self, args):
        return self.write(("start",), args)

    def container_stop(self, args):
        return self.write(("stop",), args)

    def container_restart(self, args):
        return self.write(("stop", "start"), args)

    project_start, project_stop, project_restart = container_start, container_stop, container_restart


def handle(line, docker, call=None, emit=None, info=None):
    """A request line to the answer dict. Never raises. A command that goes on for a while may say so through emit (progress lines)."""
    try:
        cmd, args = validate(parse_line(line))
        data = getattr(Reader(docker, call, emit, info), cmd.replace(".", "_"))(args)
        return {"ok": True, "code": "ok", "data": data}
    except Refused as refused:
        return {"ok": False, "code": refused.code}
    except Exception:                                           # a bug must not become a hole: a fixed code, no text
        return {"ok": False, "code": "internal"}


# ---------------------------------------------------------------- the door: a unix socket, the kernel names the caller

class Handler(socketserver.StreamRequestHandler):
    timeout = TIMEOUT

    def _answer(self, answer):
        try:
            self.wfile.write(json.dumps(answer, separators=(",", ":"), ensure_ascii=True).encode("ascii") + b"\n")
            self.wfile.flush()
        except OSError:
            pass                                                # the caller went away: nothing to tell

    def _read_line(self):
        """The request line, with ONE deadline for the whole line (a caller that sends a byte at a time does not hold anything for longer)."""
        end = time.monotonic() + LINE_DEADLINE
        data = b""
        while b"\n" not in data and len(data) <= MAX_LINE:
            left = end - time.monotonic()
            if left <= 0:
                raise socket.timeout()
            self.request.settimeout(left)
            chunk = self.request.recv(4096)
            if not chunk:
                break
            data += chunk
        return data

    def handle(self):
        server = self.server
        # who calls comes first, before anything else is spent on the caller
        creds = self.request.getsockopt(socket.SOL_SOCKET, socket.SO_PEERCRED, struct.calcsize("3i"))
        if struct.unpack("3i", creds)[1] != server.allowed_uid:
            return self._answer({"ok": False, "code": "denied"})
        try:
            data = self._read_line()
        except (socket.timeout, OSError):
            return self._answer({"ok": False, "code": "bad_request"})
        line, newline, rest = data.partition(b"\n")
        if not newline or rest.strip(b"\r\n") or len(line) > MAX_LINE:
            return self._answer({"ok": False, "code": "too_large" if len(data) > MAX_LINE else "bad_request"})
        # a slot is taken only for the work itself, so slow readers never use one up; a follow has slots of its own, for it can last two minutes
        command = line_command(line)
        slots = server.follow_slots if command == "logs.follow" else server.write_slots if command in WRITES else server.slots
        if not slots.acquire(blocking=False):
            return self._answer({"ok": False, "code": "busy"})
        try:
            call = Call(deadline=time.monotonic() + SECONDS.get(command, COMMAND_DEADLINE), alive=lambda: caller_alive(self.request))
            info = {}
            answer = handle(line, server.docker, call, self._answer, info)
            log(command + (" " + info["target"] if "target" in info else ""), answer["code"])   # a writing command names what it touched: a checked name, never text of the caller
            self._answer(answer)
        finally:
            slots.release()


def line_command(line):
    """The command word for the log, only when it is one of ours; never text of a caller."""
    try:
        cmd = json.loads(line.decode("utf-8")).get("cmd")
    except Exception:
        return "?"
    return cmd if isinstance(cmd, str) and cmd in COMMANDS else "?"


def log(command, code):
    print("filter: " + command + " " + code, file=sys.stderr, flush=True)


class Server(socketserver.ThreadingMixIn, socketserver.UnixStreamServer):
    daemon_threads = True
    request_queue_size = 64                                     # a burst of callers waits in the queue instead of being refused by the kernel

    def __init__(self, path, allowed_uid, docker):
        self.allowed_uid = allowed_uid
        self.docker = docker
        self.slots = threading.BoundedSemaphore(MAX_CONNECTIONS - 1)      # the readers: one of the slots is kept for a write, so reads cannot starve it
        self.write_slots = threading.BoundedSemaphore(1)
        self.follow_slots = threading.BoundedSemaphore(MAX_FOLLOWS)
        if os.path.lexists(path):
            os.unlink(path)                                     # a stale socket of a run that died
        super().__init__(path, Handler)
        os.chmod(path, 0o666)                                   # the volume is mounted by the docker app only; the kernel's peer user id is the check


def parse_protected(text):
    """The names of FILTER_PROTECTED (comma separated). A name that is no plain name is left out, and said so: a typo must not silently unprotect a stack."""
    names = []
    for name in text.split(","):
        name = name.strip()
        if not name:
            continue
        if NAME.match(name):
            names.append(name)
        else:
            print("filter: FILTER_PROTECTED: the name " + repr(name[:40]) + " is not a plain name and is ignored", file=sys.stderr, flush=True)
    return names


def main():
    listen = os.environ.get("FILTER_LISTEN", "/run/filter/filter.sock")
    docker = os.environ.get("FILTER_DOCKER_SOCKET", "/var/run/docker.sock")
    uid = os.environ.get("FILTER_ALLOWED_UID", "")
    if not uid.isdigit():
        print("filter: FILTER_ALLOWED_UID is not set", file=sys.stderr)
        return 2
    folder = os.path.dirname(listen)
    os.makedirs(folder, mode=0o755, exist_ok=True)               # the folder of the socket is made here too, so the start order of the two containers does not matter
    try:
        os.chmod(folder, 0o755)
    except OSError:
        pass                                                    # a volume of another owner: the image's own setting stands
    # FILTER_PROTECTED: names and Compose projects (comma separated) that no start or stop may touch; the stack file of the machine lists the core's. The filter's own project is protected by itself.
    protected = parse_protected(os.environ.get("FILTER_PROTECTED", ""))
    server = Server(listen, int(uid), Docker(docker, protected, os.environ.get("HOSTNAME", "")))
    signal.signal(signal.SIGTERM, lambda *_: threading.Thread(target=server.shutdown, daemon=True).start())
    print("filter " + VERSION + " listening, API " + API, file=sys.stderr, flush=True)
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        server.server_close()
    return 0


if __name__ == "__main__":
    sys.exit(main())
