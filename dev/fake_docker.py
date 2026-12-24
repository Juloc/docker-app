"""A fake Docker API on a unix socket, for a look at the app without a real Docker (dev/demo.sh). Made-up data only.

It records every request it gets. It answers GET, and POST only for the start, stop, pause and unpause of a container (recorded in `posts`, and the container's state changes),
the making of a network and, with DELETE, the removal of a network (recorded in `posts` as `network-create` and `network-remove`); any other method, or a POST to another path, is answered 405 and counted in `violations`.
It also plays the throw-away helper container of a volume copy (busybox, the calls of DockerAccess.RunHelperAsync): the helper image is "on the machine", a pull is answered, a container is made, started, waited for (exit 0) and
removed (recorded in `posts` as `helper-create`, `helper-start`, `helper-wait`, `helper-remove`). Its command is not run; for the backup script it does what the real one writes: an empty valid tar.gz at <bind source>/<file argument>
and `<sha256>  <file>` in <file>.sha256. Any other helper command (a restore) just ends with 0 and writes nothing.
"""
import hashlib
import gzip
import http.server
import io
import json
import os
import re
import socketserver
import struct
import tarfile
import threading
import time
import urllib.parse


def cid(n):
    return hashlib.sha256(("container-%d" % n).encode()).hexdigest()       # full ids differ from the first characters on, as Docker's do (a short id names one container)


def _sha(text):
    return "sha256:" + hashlib.sha256(text.encode()).hexdigest()


def iid(n):
    return _sha("image-id-%d" % n)


def digest(n):
    return _sha("image-digest-%d" % n)


# where the shop project was started from (dev/demo.sh mounts a folder with its file as the import root, so the take-over finds it; demo has none recorded: it is rebuilt)
SHOP_FILE = {"com.docker.compose.project.working_dir": "/opt/stacks/shop", "com.docker.compose.project.config_files": "/opt/stacks/shop/compose.yml"}

# (n, name, labels, image reference, image id n, status, health, started)
CONTAINERS = [
    (1, "/demo-web-1", {"com.docker.compose.project": "demo", "com.docker.compose.service": "web", "com.docker.compose.depends_on": "db:service_started:false"}, "registry.example.com/demo/web@" + digest(1), 1, "running", "healthy"),
    (2, "/demo-db-1", {"com.docker.compose.project": "demo", "com.docker.compose.service": "db"}, "postgres:18", 2, "running", "healthy"),
    (3, "/app-todo-g1", {"io.julos.kind": "app", "io.julos.app": "todo", "io.julos.gen": "1"}, "registry.example.com/todo@" + digest(3), 3, "running", "unhealthy"),
    (4, "/shop-worker-1", {"com.docker.compose.project": "shop", "com.docker.compose.service": "worker", **SHOP_FILE}, "registry.example.com/shop/worker@" + digest(4), 4, "exited", None),
    (7, "/shop-web-1", {"com.docker.compose.project": "shop", "com.docker.compose.service": "web", **SHOP_FILE}, "registry.example.com/shop/web@" + digest(7), 7, "running", "healthy"),
    (8, "/shop-db-1", {"com.docker.compose.project": "shop", "com.docker.compose.service": "db", **SHOP_FILE}, "postgres:18", 2, "running", "healthy"),
    # the app's own container (its hostname is the short id; dev/demo.sh gives that id as DOCKER_SELF_ID): its whole project is protected
    (11, "/filter-1", {"com.docker.compose.project": "filterstack", "com.docker.compose.service": "filter"}, "registry.example.com/filter@" + digest(11), 11, "running", "healthy"),
    (9, "/app-notes-g2", {"io.julos.kind": "app", "io.julos.app": "notes", "io.julos.gen": "2"}, "registry.example.com/notes@" + digest(9), 9, "running", "healthy"),
    # more stacks for the stacks list (a floating tag, a stopped stack, a dev build, one that runs without a health check)
    (12, "/blog-web-1", {"com.docker.compose.project": "blog", "com.docker.compose.service": "web"}, "registry.example.com/blog/web:latest", 5, "running", None),
    (13, "/blog-db-1", {"com.docker.compose.project": "blog", "com.docker.compose.service": "db"}, "postgres:18", 2, "running", "healthy"),
    (14, "/media-app-1", {"com.docker.compose.project": "media", "com.docker.compose.service": "app"}, "registry.example.com/media/app:3.2.1", 5, "exited", None),
    (15, "/lab-api-1", {"com.docker.compose.project": "lab", "com.docker.compose.service": "api"}, "registry.example.com/lab/api:0.2.0-dev.7", 10, "running", "healthy"),
    (16, "/wiki-app-1", {"com.docker.compose.project": "wiki", "com.docker.compose.service": "app"}, "registry.example.com/wiki/app:2.4.0", 5, "running", "healthy"),
    # not ours to show: no label of the family and no Compose project; it holds a secret in its environment
    (5, "/hand-made", {}, "alpine:3", 5, "running", None),
    # a name that is not a plain name
    (6, "/bad name;x", {"com.docker.compose.project": "demo"}, "alpine:3", 5, "running", None),
]
SECRET = "hunter2-not-a-real-secret"


def nid(n):
    return hashlib.sha256(("network-%d" % n).encode()).hexdigest()


# (n, name, driver, subnet, internal, labels, container numbers on it): Docker's own three, the proxy network, one per stack, an internal one for databases and two that nothing is on
NETWORKS = [
    (1, "bridge", "bridge", "172.17.0.0/16", False, {}, []),
    (2, "host", "host", None, False, {}, []),
    (3, "none", "null", None, False, {}, []),
    (4, "proxy", "bridge", "172.19.0.0/16", False, {}, [1, 3, 7, 9, 12, 16]),
    (5, "demo_default", "bridge", "172.18.1.0/24", False, {"com.docker.compose.project": "demo"}, [1, 2]),
    (6, "shop_default", "bridge", "172.18.2.0/24", False, {"com.docker.compose.project": "shop"}, [4, 7, 8]),
    (7, "db-intern", "bridge", "172.18.9.0/24", True, {}, [2, 8, 13]),
    (8, "backup_default", "bridge", "172.18.10.0/24", False, {"com.docker.compose.project": "backup"}, []),
    (9, "old-test_default", "bridge", "172.18.11.0/24", False, {"com.docker.compose.project": "old-test"}, []),
]
# the helper image of the volume copies (VolumeCopies.ImageRef)
HELPER_IMAGE = "busybox@sha256:a46257e06c82ad85242d0d38077d0a52d9896389ca60a1a59d3463db586e5fa4"


def helper_backup(cmd, mounts):
    """What the backup script of VolumeCopies writes: an empty tar.gz and its .sha256 beside it, in the folder bound to /backup."""
    bind = next((m["Source"] for m in mounts if m.get("Target") == "/backup"), None)
    if not bind or len(cmd) < 4 or "tar czf" not in cmd[2]:
        return
    file = cmd[3]
    path = os.path.join(bind, file)
    os.makedirs(os.path.dirname(path), mode=0o700, exist_ok=True)
    raw = io.BytesIO()
    with tarfile.open(fileobj=raw, mode="w") as t:
        pass
    data = gzip.compress(raw.getvalue(), mtime=0)
    with open(path, "wb") as f:
        f.write(data)
    with open(path + ".sha256", "w") as f:
        f.write("%s  %s\n" % (hashlib.sha256(data).hexdigest(), file))


# containers that have a memory limit of their own (the others may take the whole machine)
MEM_LIMIT = {1: 512 * 2 ** 20, 2: 2 ** 30, 7: 512 * 2 ** 20, 8: 2 ** 30, 9: 256 * 2 ** 20, 13: 2 ** 30, 16: 512 * 2 ** 20}


class Handler(http.server.BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.0"

    def log_message(self, *_):
        pass

    def handle(self):
        try:
            super().handle()
        except (BrokenPipeError, ConnectionResetError):
            pass                                 # the app went away while Docker was still writing: that is what a follow that ends does

    def end_headers(self):
        # every answer ends its connection (HTTP/1.0): said in words, or the app's client keeps the connection and now and then sends its next request into the closed one ("Docker did not answer")
        self.send_header("Connection", "close")
        super().end_headers()

    def _send(self, status, body, ctype="application/json"):
        data = body if isinstance(body, bytes) else json.dumps(body).encode()
        self.send_response(status)
        self.send_header("Content-Type", ctype)
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def _not_allowed(self):
        self.server.fake.violations.append((self.command, self.path))
        self._send(405, {"message": "not allowed"})

    do_PUT = do_PATCH = do_HEAD = do_OPTIONS = _not_allowed

    def do_DELETE(self):
        fake = self.server.fake
        url = urllib.parse.urlsplit(self.path)
        m = re.fullmatch(r"/v1\.47/containers/([0-9a-f]{64})", url.path)
        if m and m.group(1) in fake.helpers:
            fake.posts.append(("helper-remove", list(fake.helpers).index(m.group(1)) + 1, ""))
            del fake.helpers[m.group(1)]
            return self._send(204, b"", "text/plain")
        m = re.fullmatch(r"/v1\.47/networks/([0-9a-f]{64})", url.path)
        if not m:
            return self._not_allowed()
        net = next((n for n in fake.networks if nid(n[0]) == m.group(1)), None)
        if net is None:
            return self._send(404, {"message": "no such network"})
        if net[1] in ("bridge", "host", "none"):
            return self._send(403, {"message": "operation not supported for pre-defined networks"})
        if net[6]:
            return self._send(409, {"message": "network has active endpoints"})
        fake.networks.remove(net)
        fake.posts.append(("network-remove", net[0], ""))
        self._send(204, b"", "text/plain")

    def do_POST(self):
        fake = self.server.fake
        url = urllib.parse.urlsplit(self.path)
        if url.path == "/v1.47/networks/create":
            body = json.loads(self.rfile.read(int(self.headers.get("Content-Length", "0"))) or b"{}")
            if any(n[1] == body.get("Name") for n in fake.networks):
                return self._send(409, {"message": "network with name already exists"})
            number = max(n[0] for n in fake.networks) + 1
            fake.networks.append((number, body["Name"], body.get("Driver", "bridge"), "172.20.%d.0/24" % number, bool(body.get("Internal")), {}, []))
            fake.posts.append(("network-create", number, body["Name"] + (" internal" if body.get("Internal") else "")))
            return self._send(201, {"Id": nid(number), "Warning": ""})
        if url.path == "/v1.47/images/create":
            query = urllib.parse.parse_qs(url.query)
            fake.posts.append(("helper-pull", 0, query.get("fromImage", [""])[0]))
            return self._send(200, b'{"status":"Pulling from library/busybox"}\n', "application/json")
        if url.path == "/v1.47/containers/create":
            body = json.loads(self.rfile.read(int(self.headers.get("Content-Length", "0"))) or b"{}")
            hid = hashlib.sha256(("helper-%d" % (len(fake.helpers) + 1)).encode()).hexdigest()
            fake.helpers[hid] = (body.get("Cmd") or [], [m for m in body.get("HostConfig", {}).get("Mounts", [])])
            fake.posts.append(("helper-create", len(fake.helpers), urllib.parse.parse_qs(url.query).get("name", [""])[0]))
            return self._send(201, {"Id": hid, "Warnings": []})
        m = re.fullmatch(r"/v1\.47/containers/([0-9a-f]{64})/(start|wait)", url.path)
        if m and m.group(1) in fake.helpers:
            cmd, mounts = fake.helpers[m.group(1)]
            fake.posts.append(("helper-" + m.group(2), list(fake.helpers).index(m.group(1)) + 1, ""))
            if m.group(2) == "start":
                helper_backup(cmd, mounts)
                return self._send(204, b"", "text/plain")
            return self._send(200, {"StatusCode": 0})
        m = re.fullmatch(r"/v1\.47/containers/([0-9a-f]{64})/(start|stop|pause|unpause)", url.path)
        if not m:
            return self._not_allowed()
        n = next((c[0] for c in CONTAINERS if cid(c[0]) == m.group(1)), None)
        if n is None:
            return self._send(404, {"message": "no such container"})
        fake.posts.append((m.group(2), n, url.query))
        if fake.post_delay:
            time.sleep(fake.post_delay)          # a real stop takes seconds; the pictures of an action that runs need it
        if fake.fail_posts:
            return self._send(500, {"message": "boom"})
        status = fake.status_of(n)
        if m.group(2) == "pause":
            if status != "running":
                return self._send(409, {"message": "container is not running"})
            fake.set_status(n, "paused")
            return self._send(204, b"", "text/plain")
        if m.group(2) == "unpause":
            if status != "paused":
                return self._send(409, {"message": "container is not paused"})
            fake.set_status(n, "running")
            return self._send(204, b"", "text/plain")
        running = status == "running"
        if (m.group(2) == "start") == running:
            return self._send(304, b"", "text/plain")
        fake.set_status(n, "running" if m.group(2) == "start" else "exited")
        self._send(204, b"", "text/plain")

    def _frame(self, stream, text):
        data = text.encode()
        return struct.pack(">BxxxI", stream, len(data)) + data

    def _logs(self, n, query):
        fake = self.server.fake
        tail = int(query.get("tail", ["100"])[0])
        lines = [(1, "2026-12-03T10:00:%02d.000000000Z line %d of container %d\n" % (i, i, n)) for i in range(1, fake.log_lines + 1)]
        lines.append((2, "2026-12-03T10:01:00.000000000Z \x1b[31mred\x1b[0m error\x07 with a bell\n"))
        lines = lines[-tail:] if tail else []
        body = b"".join(self._frame(s, t) for s, t in lines)
        if query.get("follow", ["0"])[0] != "1":
            return self._send(200, body, "application/vnd.docker.raw-stream")
        self.send_response(200)
        self.send_header("Content-Type", "application/vnd.docker.raw-stream")
        self.end_headers()
        self.wfile.write(body)
        self.wfile.flush()
        for i in range(fake.follow_lines):
            time.sleep(0.05)
            self.wfile.write(self._frame(1, "2026-12-03T10:02:%02d.000000000Z new line %d\n" % (i, i)))
            self.wfile.flush()
        if fake.follow_hold:
            time.sleep(fake.follow_hold)
        # FAKE_DOCKER_TICK=1: a live container writes a line every second (with the real clock, so each line is newer than the last), a few of them warnings and errors
        while os.environ.get("FAKE_DOCKER_TICK"):
            time.sleep(1)
            k = int(time.time())
            now = time.strftime("%Y-%m-%dT%H:%M:%S", time.gmtime()) + ".%09dZ" % (time.time() % 1 * 1e9)
            text, stream = ("WARN slow request %d ms" % (k % 900), 1) if k % 7 == 0 else ("ERROR upstream refused tick %d" % k, 2) if k % 11 == 0 else ("tick %d: request handled in %d ms" % (k, k % 90), 1)
            self.wfile.write(self._frame(stream, now + " " + text + "\n"))
            self.wfile.flush()

    def _stats(self, n):
        return {"read": "2026-12-03T10:00:00Z", "secret": SECRET,
                "cpu_stats": {"cpu_usage": {"total_usage": 1000000 + 50000 * (1 + int(time.time() / 4) % 6)}, "system_cpu_usage": 11000000, "online_cpus": 2},
                "precpu_stats": {"cpu_usage": {"total_usage": 1000000}, "system_cpu_usage": 10000000, "online_cpus": 2},
                "memory_stats": {"usage": (150 + 40 * n + 7 * (int(time.time() / 4) % 9)) * 2 ** 20, "limit": MEM_LIMIT.get(n, 8 * 2 ** 30), "stats": {"inactive_file": 100 * 2 ** 20}},
                # the counters grow with the clock, so two looks have a rate (a container n moves about n * 3 kB a second)
                "networks": {"eth0": {"rx_bytes": 1000 * n + int(time.time() * 3000 * n), "tx_bytes": 500 * n + int(time.time() * 1200 * n)}, "eth1": {"rx_bytes": 1, "tx_bytes": 2}},
                "blkio_stats": {"io_service_bytes_recursive": [{"major": 8, "minor": 0, "op": "read", "value": 4096 * n + int(time.time() * 700 * n)}, {"major": 8, "minor": 0, "op": "Write", "value": 1024 * n + int(time.time() * 90 * n * n)}, {"op": "Total", "value": 5}]}}

    def do_GET(self):
        fake = self.server.fake
        fake.requests.append(self.path)
        url = urllib.parse.urlsplit(self.path)
        query = urllib.parse.parse_qs(url.query)
        path = url.path
        if fake.mode == "down500":
            return self._send(500, {"message": "boom"})
        # the app pins the API version (DockerEngine.Api); only the version and the ping are asked without it
        if path not in ("/version", "/_ping"):
            if not path.startswith("/v1.47/"):
                return self._send(400, {"message": "wrong version"})
            path = path[len("/v1.47"):]
        if path == "/_ping":
            return self._send(200, b"OK", "text/plain")
        if path == "/version":
            return self._send(200, {"Version": "29.10.1", "ApiVersion": "1.52", "MinAPIVersion": "1.40", "Os": "linux", "Arch": "amd64", "Components": [{"Name": "x", "Details": {"Secret": SECRET}}]})
        if path == "/info":
            return self._send(200, {"NCPU": 4, "MemTotal": 8 * 2 ** 30, "Name": "fake-host", "Secret": SECRET})
        if path == "/containers/json":
            wanted = None
            if "filters" in query and not fake.ignore_filters:
                wanted = json.loads(query["filters"][0]).get("label", [])
            rows = []
            for n, name, labels, image, image_n, status, health in CONTAINERS:
                if wanted is not None and not any(w in labels for w in wanted):
                    continue
                status = fake.status_of(n)
                if "all" not in query and status != "running":
                    continue                     # Docker lists only the running ones unless asked for all
                rows.append({"Id": cid(n), "Names": [name], "Image": image, "ImageID": iid(image_n), "Labels": labels, "State": status})
            return self._send(200, rows)
        m = re.fullmatch(r"/containers/([^/]+)/(stats|logs)", path)
        if m:
            n = next((c[0] for c in CONTAINERS if m.group(1) in (cid(c[0]), c[1].lstrip("/"))), None)         # by id or by name, as the app asks
            if n is None:
                return self._send(404, {"message": "no such container"})
            return self._send(200, self._stats(n)) if m.group(2) == "stats" else self._logs(n, query)
        if path.startswith("/containers/") and path.endswith("/json"):
            for n, name, labels, image, image_n, status, health in CONTAINERS:
                status = fake.status_of(n)
                if path == "/containers/" + cid(n) + "/json":
                    if cid(n) in fake.broken:
                        return self._send(500, {"message": "odd"})
                    state = {"Status": status, "Running": status in ("running", "paused"), "Paused": status == "paused", "ExitCode": 0 if status in ("running", "paused") else 3, "OOMKilled": False,
                             "StartedAt": "2026-12-01T08:00:00.123456789Z", "FinishedAt": "0001-01-01T00:00:00Z"}
                    if health:
                        state["Health"] = {"Status": health, "Log": [{"Output": SECRET}]}
                    if fake.mode == "lies":
                        state["Status"] = "<script>"
                        image = "bad image ref"
                    return self._send(200, {"Id": cid(n), "Name": name, "Created": "2026-11-30T10:00:00.5Z", "Image": iid(image_n), "RestartCount": 2 if n == 3 else 0,
                                            "State": state, "Config": {"Image": image, "Labels": labels, "Env": ["PASSWORD=" + SECRET, "DB_HOST=postgres", "MAIL_KEY=" + SECRET], "Cmd": ["run", SECRET], "User": "1000",
                                                       "Healthcheck": {"Test": ["CMD-SHELL", "curl -f http://localhost/health"], "Interval": 30000000000, "Timeout": 5000000000, "Retries": 3}},
                                            "HostConfig": {"Memory": MEM_LIMIT.get(n, 0), "RestartPolicy": {"Name": "unless-stopped"}, "Binds": ["/etc:/host-etc"], "Privileged": True, "NetworkMode": "demo_default", "CapAdd": ["NET_ADMIN"],
                                                           "PortBindings": {"8080/tcp": [{"HostIp": "", "HostPort": str(18000 + n)}]} if n in (1, 7, 12, 16) else {}},
                                            "Mounts": [{"Type": "volume", "Name": {1: "demo_data", 7: "shop_db", 8: "shop_db"}[n], "Source": "/var/lib/docker/volumes/x/_data", "Destination": "/data", "RW": True},
                                                       {"Type": "bind", "Source": "/etc", "Destination": "/host-etc", "RW": False}] if n in (1, 7, 8) else [{"Type": "bind", "Source": "/etc", "Destination": "/host-etc", "RW": False}],
                                            "NetworkSettings": {"Networks": {"demo_default": {"IPAddress": "172.18.0.%d" % (n + 1)}, "proxy": {"IPAddress": "172.19.0.%d" % (n + 1)}}}})
            return self._send(404, {"message": "no such container"})
        if path == "/networks":
            return self._send(200, [{"Id": nid(n[0]), "Name": n[1], "Driver": n[2], "Containers": {}} for n in fake.networks])
        m = re.fullmatch(r"/networks/([0-9a-f]{64})", path)
        if m:
            net = next((n for n in fake.networks if nid(n[0]) == m.group(1)), None)
            if net is None:
                return self._send(404, {"message": "no such network"})
            members = {cid(c[0]): {"Name": c[1].lstrip("/"), "IPv4Address": "172.18.%d.%d/24" % (net[0], c[0] + 1), "Secret": SECRET} for c in CONTAINERS if c[0] in net[6]}
            return self._send(200, {"Id": nid(net[0]), "Name": net[1], "Driver": net[2], "Internal": net[4], "Labels": net[5], "Options": {"secret": SECRET},
                                    "IPAM": {"Config": [{"Subnet": net[3], "Gateway": "172.18.0.1"}] if net[3] else []}, "Containers": members})
        if path == "/images/json":
            return self._send(200, [{"Id": iid(n), "RepoTags": ["demo:%d" % n], "Size": 1000 * 2 ** 20 * n, "Created": 1_700_000_000} for n in range(1, 12)] + [{"Id": iid(99), "RepoTags": None, "Size": 300 * 2 ** 20, "Created": 1_700_500_000}])
        if path == "/system/df":
            return self._send(200, {"Volumes": [{"Name": "demo_data", "Driver": "local", "Mountpoint": "/var/lib/docker/volumes/demo_data/_data", "Labels": {"com.docker.compose.project": "demo"}, "UsageData": {"Size": 5 * 2 ** 20, "RefCount": 1}},
                                                {"Name": "shop_db", "Driver": "local", "Mountpoint": "/var/lib/docker/volumes/shop_db/_data", "Labels": {"com.docker.compose.project": "shop"}, "UsageData": {"Size": 2 * 2 ** 30, "RefCount": 2}},
                                                {"Name": "orphan", "Driver": "local", "UsageData": {"Size": -1, "RefCount": 0}}],
                                   "Containers": [{"Names": [c[1]], "State": "running", "SizeRw": 20 * 2 ** 20 * c[0]} for c in CONTAINERS[:6]],
                                   "BuildCache": [{"Size": 3 * 2 ** 30, "InUse": False}, {"Size": 2 ** 29, "InUse": True}]})
        if path.startswith("/images/") and path.endswith("/json") and urllib.parse.unquote(path)[len("/images/"):-len("/json")] == HELPER_IMAGE:
            return self._send(200, {"Id": _sha("helper-image"), "RepoTags": [], "RepoDigests": [HELPER_IMAGE], "Size": 4000})
        if path.startswith("/images/") and path.endswith("/json"):
            for n in range(1, 12):
                if urllib.parse.unquote(path) == "/images/" + iid(n) + "/json":          # the app sends the colon of an id encoded
                    if n == 4:
                        return self._send(404, {"message": "no such image"})
                    image = {"Id": iid(n), "RepoTags": ["demo:%d" % n], "RepoDigests": ["registry.example.com/x@" + digest(n)], "Created": "2026-11-29T09:00:00Z", "Size": 1000 * n,
                             "Os": "linux", "Architecture": "amd64", "Config": {"Labels": {"org.opencontainers.image.version": "1.%d.0" % n, "secret": SECRET}}}
                    if n == 2:
                        image["RepoDigests"] = []          # an image of a hub that has no digest (postgres:18 pulled by tag, built here)
                    return self._send(200, image)
            return self._send(404, {"message": "no such image"})
        return self._send(404, {"message": "not found"})


class Server(socketserver.ThreadingMixIn, socketserver.UnixStreamServer):
    daemon_threads = True
    request_queue_size = 64                  # the app asks for the load of eight containers at once


class FakeDocker:
    def __init__(self, path, ignore_filters=False, mode="normal"):
        self.path = path
        self.ignore_filters = ignore_filters
        self.mode = mode
        self.requests = []
        self.violations = []
        self.broken = set()                  # container ids whose inspect answers 500
        self.states = {}                     # container number -> status after a start or stop
        self.networks = list(NETWORKS)       # the networks now (a made one is added, a removed one goes)
        self.posts = []                      # (start or stop, container number, query) of every POST that was allowed
        self.helpers = {}                    # id -> (command, mounts) of the helper containers that are made and not yet removed
        self.fail_posts = False              # start and stop answer 500
        self.post_delay = float(os.environ.get("FAKE_DOCKER_POST_DELAY", "0"))      # seconds every start and stop takes
        self.log_lines = 5                   # lines of stdout in a log (one line of stderr comes on top)
        self.follow_lines = 3                # new lines a follow sends after the old ones
        self.follow_hold = 0                 # seconds a follow stays open after its last line
        self.server = Server(path, Handler)
        self.server.fake = self
        self.thread = threading.Thread(target=self.server.serve_forever, args=(0.02,), daemon=True)

    def status_of(self, n):
        return self.states.get(n) or next(c[5] for c in CONTAINERS if c[0] == n)

    def set_status(self, n, status):
        self.states[n] = status

    def start(self):
        self.thread.start()
        return self

    def stop(self):
        self.server.shutdown()
        self.server.server_close()
        if os.path.exists(self.path):
            os.unlink(self.path)


if __name__ == "__main__":
    import sys
    fake = FakeDocker(sys.argv[1]).start()
    print("fake docker on " + sys.argv[1], flush=True)
    threading.Event().wait()
