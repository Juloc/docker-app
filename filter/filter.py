#!/usr/bin/env python3
"""The filter of the docker app: the one program that holds the Docker socket (docs/DESIGN.md section 4).

Step D1: reads only. The caller speaks to it in COMMANDS over a unix socket (one line of JSON in, one line of JSON out); it never passes a byte of
that line on to Docker. For every command it builds its own Docker request: a fixed method (GET), a path from constants and checked values, the
pinned API version in front, and its own label filter. Every answer is made new from named fields that were checked against a pattern; nothing of
Docker's answer is passed on as it came (no environment, no mounts, no command line, no ports).

Standard library only, no shell, one file. A command that is not in COMMANDS is refused, so every writing call (create, start, exec, ...) simply
does not exist here.
"""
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

VERSION = "0.1.0"
API = "v1.57"                            # the Docker API description this program was written against; always sent in front of the path

MAX_LINE = 16 * 1024                     # one request line
MAX_ANSWER = 2 * 1024 * 1024             # one answer of Docker; with four commands at once the filter stays far below its 128 MB
MAX_CONTAINERS = 200
TIMEOUT = 10                             # seconds, for a caller's line and for one Docker request
MAX_CONNECTIONS = 4                       # commands at once
COMMAND_DEADLINE = 20                    # seconds for the whole of one command, all its Docker requests together
ID_CACHE_SECONDS = 3                     # how long the list of visible container ids is kept
LINE_DEADLINE = 2                        # seconds for the whole request line of one connection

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

# The Docker calls this program ever makes in D1 (DESIGN appendix B): all GET. A path that does not match is a bug and is refused before it leaves.
ALLOWED_DOCKER = (
    re.compile(r"/_ping\Z"),
    re.compile(r"/version\Z"),
    re.compile(r"/containers/json\Z"),
    re.compile(r"/containers/[0-9a-f]{64}/json\Z"),
    re.compile(r"/images/sha256:[0-9a-f]{64}/json\Z"),
)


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


# fixed commands: name -> {field: pattern}; a field not named here is refused, a command not named here does not exist
COMMANDS = {
    "ping": {},
    "versions": {},
    "list": {},
    "inspect": {"name": NAME},
    "images": {},
}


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
        value = request.get(key)
        if not isinstance(value, str) or not pattern.match(value):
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
    def __init__(self, socket_path):
        self.socket_path = socket_path
        self._ids = (0.0, [])                                   # when, and the visible ids found then
        self._ids_lock = threading.Lock()

    def get(self, path, query=None, call=None):
        """One GET with the pinned version in front; the body of the answer as parsed JSON (limited), or Refused."""
        if not any(p.match(path) for p in ALLOWED_DOCKER):
            raise Refused("internal")
        call = call or Call()
        target = "/" + API + path
        if query:
            target += "?" + urllib.parse.urlencode(query)
        conn = UnixConnection(self.socket_path)
        try:
            conn.timeout = min(TIMEOUT, call.left())
            conn.request("GET", target, headers={"Host": "docker", "Connection": "close"})
            resp = conn.getresponse()
            status = resp.status
            body = b""
            while len(body) <= MAX_ANSWER:
                call.left()                                     # the whole command has a deadline, and the caller may have gone
                chunk = resp.read(65536)
                if not chunk:
                    break
                body += chunk
        except (OSError, http.client.HTTPException):
            raise Refused("docker_unavailable") from None
        finally:
            conn.close()
        if len(body) > MAX_ANSWER:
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


class Reader:
    """The reading commands. Everything is made new from named, checked fields."""

    def __init__(self, docker, call=None):
        self.docker = docker
        self.call = call or Call()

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


def handle(line, docker, call=None):
    """A request line to the answer dict. Never raises."""
    try:
        cmd, args = validate(parse_line(line))
        return {"ok": True, "code": "ok", "data": getattr(Reader(docker, call), cmd)(args)}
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
        # a slot is taken only for the work itself, so slow readers never use one up
        if not server.slots.acquire(blocking=False):
            return self._answer({"ok": False, "code": "busy"})
        try:
            answer = handle(line, server.docker, Call(alive=lambda: caller_alive(self.request)))
            log(line_command(line), answer["code"])
            self._answer(answer)
        finally:
            server.slots.release()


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
        self.slots = threading.BoundedSemaphore(MAX_CONNECTIONS)
        if os.path.lexists(path):
            os.unlink(path)                                     # a stale socket of a run that died
        super().__init__(path, Handler)
        os.chmod(path, 0o666)                                   # the volume is mounted by the docker app only; the kernel's peer user id is the check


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
    server = Server(listen, int(uid), Docker(docker))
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
