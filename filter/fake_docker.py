"""A fake Docker API on a unix socket, for the filter's tests and for a look at the app without a real Docker (dev/demo.sh). Made-up data only.

It records every request it gets. It answers only GET; any other method is answered 405 and counted in `violations`.
"""
import hashlib
import http.server
import json
import os
import socketserver
import threading
import urllib.parse


def cid(n):
    return ("%064x" % n)


def _sha(text):
    return "sha256:" + hashlib.sha256(text.encode()).hexdigest()


def iid(n):
    return _sha("image-id-%d" % n)


def digest(n):
    return _sha("image-digest-%d" % n)


# (n, name, labels, image reference, image id n, status, health, started)
CONTAINERS = [
    (1, "/demo-web-1", {"com.docker.compose.project": "demo", "com.docker.compose.service": "web"}, "registry.example.com/demo/web@" + digest(1), 1, "running", "healthy"),
    (2, "/demo-db-1", {"com.docker.compose.project": "demo", "com.docker.compose.service": "db"}, "postgres:18", 2, "running", "healthy"),
    (3, "/app-todo-g1", {"io.julos.kind": "app", "io.julos.app": "todo", "io.julos.gen": "1"}, "registry.example.com/todo@" + digest(3), 3, "running", "unhealthy"),
    (4, "/shop-worker-1", {"com.docker.compose.project": "shop", "com.docker.compose.service": "worker"}, "registry.example.com/shop/worker@" + digest(4), 4, "exited", None),
    (7, "/shop-web-1", {"com.docker.compose.project": "shop", "com.docker.compose.service": "web"}, "registry.example.com/shop/web@" + digest(7), 7, "running", "healthy"),
    (8, "/shop-db-1", {"com.docker.compose.project": "shop", "com.docker.compose.service": "db"}, "postgres:18", 2, "running", "healthy"),
    (9, "/app-notes-g2", {"io.julos.kind": "app", "io.julos.app": "notes", "io.julos.gen": "2"}, "registry.example.com/notes@" + digest(9), 9, "running", "healthy"),
    # not ours to show: no label of the family and no Compose project; it holds a secret in its environment
    (5, "/hand-made", {}, "alpine:3", 5, "running", None),
    # a name that is not a plain name
    (6, "/bad name;x", {"com.docker.compose.project": "demo"}, "alpine:3", 5, "running", None),
]
SECRET = "hunter2-not-a-real-secret"


class Handler(http.server.BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.0"

    def log_message(self, *_):
        pass

    def _send(self, status, body, ctype="application/json"):
        data = body if isinstance(body, bytes) else json.dumps(body).encode()
        self.send_response(status)
        self.send_header("Content-Type", ctype)
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def _not_a_read(self):
        self.server.fake.violations.append((self.command, self.path))
        self._send(405, {"message": "not a read"})

    do_POST = do_PUT = do_DELETE = do_PATCH = do_HEAD = do_OPTIONS = _not_a_read

    def do_GET(self):
        fake = self.server.fake
        fake.requests.append(self.path)
        url = urllib.parse.urlsplit(self.path)
        query = urllib.parse.parse_qs(url.query)
        path = url.path
        if fake.mode == "down500":
            return self._send(500, {"message": "boom"})
        if not path.startswith("/v1.57/"):
            return self._send(400, {"message": "wrong version"})
        path = path[len("/v1.57"):]
        if path == "/_ping":
            return self._send(200, b"OK", "text/plain")
        if path == "/version":
            return self._send(200, {"Version": "29.10.1", "ApiVersion": "1.57", "MinAPIVersion": "1.40", "Os": "linux", "Arch": "amd64", "Components": [{"Name": "x", "Details": {"Secret": SECRET}}]})
        if path == "/containers/json":
            wanted = None
            if "filters" in query and not fake.ignore_filters:
                wanted = json.loads(query["filters"][0]).get("label", [])
            rows = []
            for n, name, labels, image, image_n, status, health in CONTAINERS:
                if wanted is not None and not any(w in labels for w in wanted):
                    continue
                rows.append({"Id": cid(n), "Names": [name], "Image": image, "ImageID": iid(image_n), "Labels": labels, "State": status})
            return self._send(200, rows)
        if path.startswith("/containers/") and path.endswith("/json"):
            for n, name, labels, image, image_n, status, health in CONTAINERS:
                if path == "/containers/" + cid(n) + "/json":
                    if cid(n) in fake.broken:
                        return self._send(500, {"message": "odd"})
                    state = {"Status": status, "Running": status == "running", "ExitCode": 0 if status == "running" else 3, "OOMKilled": False,
                             "StartedAt": "2026-12-01T08:00:00.123456789Z", "FinishedAt": "0001-01-01T00:00:00Z"}
                    if health:
                        state["Health"] = {"Status": health, "Log": [{"Output": SECRET}]}
                    if fake.mode == "lies":
                        state["Status"] = "<script>"
                        image = "bad image ref"
                    return self._send(200, {"Id": cid(n), "Name": name, "Created": "2026-11-30T10:00:00.5Z", "Image": iid(image_n), "RestartCount": 2 if n == 3 else 0,
                                            "State": state, "Config": {"Image": image, "Labels": labels, "Env": ["PASSWORD=" + SECRET, "A=b"], "Cmd": ["run", SECRET]},
                                            "HostConfig": {"RestartPolicy": {"Name": "unless-stopped"}, "Binds": ["/etc:/host-etc"], "Privileged": True},
                                            "Mounts": [{"Source": "/etc"}]})
            return self._send(404, {"message": "no such container"})
        if path.startswith("/images/") and path.endswith("/json"):
            for n in range(1, 12):
                if path == "/images/" + iid(n) + "/json":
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


class FakeDocker:
    def __init__(self, path, ignore_filters=False, mode="normal"):
        self.path = path
        self.ignore_filters = ignore_filters
        self.mode = mode
        self.requests = []
        self.violations = []
        self.broken = set()                  # container ids whose inspect answers 500
        self.server = Server(path, Handler)
        self.server.fake = self
        self.thread = threading.Thread(target=self.server.serve_forever, args=(0.02,), daemon=True)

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
