"""The invented household of the demonstration (demo/README.md): the fake Docker of dev/fake_docker.py with stacks and data of its own, and the files that belong to them (the catalog, what the Compose stand-in renders, the rows of the
database). The walkthrough's fake keeps its own data. Made-up names and data only (SEC-06).

    python3 machine.py <folder>        writes catalog.json, seed.sql, cli/config-<stack>.json and self, then answers Docker on <folder>/docker.sock
"""
import hashlib
import json
import os
import re
import sys
import threading
import time
import urllib.parse

import fake_docker as f

HOST = "registry.example.com"

# stack: (services, ...). A service: (name, running tag, port on this machine or None, volume or None, status, health)
STACKS = {
    "finance":          [("web", "2.1.0", 18001, "data", "running", "healthy")],
    "mail":        [("web", "1.4.0", 18002, "data", "running", "healthy")],
    "hausarchiv":     [("web", "3.0.2", 18003, "ablage", "running", "healthy")],
    "stromzaehler":   [("sammler", "0.9.0", None, "werte", "running", "healthy")],
    "buchhaltung":    [("web", "4.3.0", 18005, "belege", "running", "healthy")],
    "medienregal":    [("web", "1.8.1", 18006, "katalog", "running", "healthy"), ("bilder", "1.8.1", None, None, "running", None)],
    "haushaltsbuch":  [("web", "2.0.0", 18007, "buch", "running", "healthy"), ("db", "17.2", None, "db", "running", "healthy")],
    "familienchat":   [("web", "5.2.3", 18008, "nachrichten", "running", "healthy"), ("db", "17.2", None, "db", "running", "healthy")],
    "gartenplan":     [("web", "0.6.0", 18009, "beete", "running", None)],
    "todo": [("web", "1.1.4", 18010, None, "running", "healthy")],
    "calendar":    [("web", "3.3.0", 18011, "regal", "running", "healthy")],
    "wetterstation":  [("sammler", "0.4.2", None, "messwerte", "running", None)],
    "druckserver":    [("cups", "2.4.0", 18013, None, "crashed", None)],
    "vorratsschrank": [("web", "1.0.0", 18014, "bestand", "stopped", None)],
    "verwaltung":     [("app", "1.0.0", None, "daten", "running", "healthy")],
}
# the newer version the invented catalog has for an app; the stacks the app keeps, with the version stored where it is not the running one
NEWER = {"finance": "2.2.0", "mail": "1.5.0", "hausarchiv": "3.1.0", "stromzaehler": "0.10.0", "gartenplan": "0.7.0", "wetterstation": "0.5.0",
         "medienregal": "1.9.0", "todo": "2.0.0", "calendar": "3.4.0"}
# one update that waits for its day; one that already failed and was put back
WAITS = {"calendar": "2030-01-01T00:00:00Z"}
FAILED = {"stromzaehler": "rolled_back"}
# one stack for each reason that keeps an update back: buchhaltung runs another version than stored, gartenplan runs with a right its file does not say, the file wetterstation needs beside its compose file is not there
STORED = {"finance": None, "mail": None, "hausarchiv": None, "stromzaehler": None, "buchhaltung": "4.1.0", "gartenplan": None, "wetterstation": None,
          "medienregal": None, "todo": None, "calendar": None}
RIGHT = {"gartenplan": ["NET_ADMIN"]}
SIGNS = {"finance": "coins", "mail": "mail", "hausarchiv": "archive", "stromzaehler": "bolt", "buchhaltung": "receipt", "gartenplan": "sun", "wetterstation": "thermometer", "medienregal": "film",
         "todo": "check", "calendar": "calendar"}
BESIDE = {"wetterstation": "zugang.env"}
SELF = 11          # the number of the app's own container


def build():
    """The containers as the fake takes them, and what is known of each beside: (stack, service, tag, port, volume, status)."""
    containers, known = [], {}
    number = 100
    for stack, services in STACKS.items():
        for service, tag, port, volume, status, health in services:
            number += 1
            n = SELF if stack == "verwaltung" else number
            labels = {"com.docker.compose.project": stack, "com.docker.compose.service": service}
            image = "postgres:" + tag if service == "db" else "%s/%s/%s:%s" % (HOST, stack, service, tag)
            containers.append((n, "/%s-%s-1" % (stack, service), labels, image, n, "running" if status == "running" else "exited", health))
            known[n] = (stack, service, tag, port, volume, status)
    return containers, known


def fingerprint(stack, version):
    return "sha256:" + hashlib.sha256(("%s %s" % (stack, version)).encode()).hexdigest()


def volume_name(stack, volume):
    return "%s_%s" % (stack, volume)


class Household(f.Handler):
    known = {}

    def inspect(self, row):
        n, name, labels, image, image_n, _, health = row
        stack, service, tag, port, volume, status = self.known[n]
        status = self.server.fake.status_of(n)
        state = {"Status": status, "Running": status == "running", "Paused": status == "paused", "OOMKilled": False, "ExitCode": 1 if self.known[n][5] == "crashed" else 0,
                 "StartedAt": "2026-12-01T08:00:00.123456789Z", "FinishedAt": "0001-01-01T00:00:00Z"}
        if health:
            state["Health"] = {"Status": health}
        mounts = [{"Type": "volume", "Name": volume_name(stack, volume), "Source": "/var/lib/docker/volumes/%s/_data" % volume_name(stack, volume), "Destination": "/data", "RW": True}] if volume else []
        answer = {"Id": f.cid(n), "Name": name, "Created": "2026-11-30T10:00:00.5Z", "Image": f.iid(n), "RestartCount": 3 if self.known[n][5] == "crashed" else 0, "State": state,
                "Config": {"Image": image, "Labels": labels, "Env": []},
                "HostConfig": {"Memory": 0, "RestartPolicy": {"Name": "unless-stopped"}, "NetworkMode": stack + "_default",
                               "PortBindings": {"8080/tcp": [{"HostIp": "127.0.0.1", "HostPort": str(port)}]} if port else {}},
                "Mounts": mounts, "NetworkSettings": {"Networks": {stack + "_default": {"IPAddress": "172.18.%d.2" % (n % 250)}}}}
        if stack in RIGHT:
            answer["HostConfig"]["CapAdd"] = RIGHT[stack]
        return answer

    def image(self, n):
        stack, service, tag = self.known[n][:3]
        repo = "postgres" if service == "db" else "%s/%s/%s" % (HOST, stack, service)
        return {"Id": f.iid(n), "RepoTags": [repo + ":" + tag], "RepoDigests": [repo + "@" + (fingerprint("postgres", tag) if service == "db" else image_fingerprint(stack, [x[0] for x in STACKS[stack]].index(service), tag))],
                "Created": "2026-11-29T09:00:00Z", "Size": (150 + 7 * (n % 40)) * 2 ** 20, "Os": "linux", "Architecture": "amd64", "Config": {"Labels": {"org.opencontainers.image.version": tag}}}

    def _stats(self, n):
        stats = super()._stats(n)
        stats["memory_stats"]["usage"] = (100 + 60 + 17 * (n % 9)) * 2 ** 20          # a household's services are small
        return stats

    def do_GET(self):
        path = urllib.parse.unquote(urllib.parse.urlsplit(self.path).path)
        path = path[len("/v1.47"):] if path.startswith("/v1.47/") else path
        m = re.fullmatch(r"/containers/([0-9a-f]{64})/json", path)
        row = next((c for c in f.CONTAINERS if m and f.cid(c[0]) == m.group(1)), None)
        if row:
            return self._send(200, self.inspect(row))
        if path == "/images/json":
            return self._send(200, [self.image(n) for n in sorted(self.known)])
        found = next((n for n in self.known if path == "/images/" + f.iid(n) + "/json"), None)
        if found is not None:
            return self._send(200, self.image(found))
        m = re.fullmatch(r"/volumes/([A-Za-z0-9_.-]+)", path)
        if m:
            stack = next((s for s, _, _, _, v, _ in self.known.values() if v and volume_name(s, v) == m.group(1)), None)
            if stack is None:
                return self._send(404, {"message": "no such volume"})
            return self._send(200, {"Name": m.group(1), "Driver": "local", "Mountpoint": "/var/lib/docker/volumes/%s/_data" % m.group(1), "Labels": {"com.docker.compose.project": stack}})
        if path == "/system/df":
            volumes = [{"Name": volume_name(s, v), "Driver": "local", "Mountpoint": "/var/lib/docker/volumes/%s/_data" % volume_name(s, v), "Labels": {"com.docker.compose.project": s},
                        "UsageData": {"Size": (40 + 13 * n) * 2 ** 20, "RefCount": 1}} for n, (s, _, _, _, v, _) in self.known.items() if v]
            return self._send(200, {"Volumes": volumes, "Containers": [], "BuildCache": []})
        if path == "/info":
            return self._send(200, {"NCPU": 4, "MemTotal": 8 * 2 ** 30, "Name": "zuhause"})
        return super().do_GET()

    def do_POST(self):
        if self.path.endswith("/wait"):
            time.sleep(3)          # a copy of a volume takes a moment, so the share of a run can be seen
        return super().do_POST()


def bodies(stack):
    """The services of a stored stack with what the stored file says of each."""
    for service, tag, port, volume, _, _ in STACKS[stack]:
        body = {"image": "%s/%s/%s:%s" % (HOST, stack, service, STORED[stack] or tag), "restart": "unless-stopped"}
        yield service, body, port, volume


def compose_text(stack):
    text, volumes = "services:\n", []
    for service, body, port, volume in bodies(stack):
        text += "  %s:\n    image: %s\n    restart: unless-stopped\n" % (service, body["image"])
        if port:
            text += "    ports:\n      - \"127.0.0.1:%d:8080\"\n" % port
        if stack in BESIDE:
            text += "    env_file:\n      - %s\n" % BESIDE[stack]
        if volume:
            text += "    volumes:\n      - %s:/data\n" % volume
            volumes.append(volume)
    return text + ("volumes:\n" + "".join("  %s:\n" % v for v in volumes) if volumes else "")


def rendered(stack):
    services, volumes = {}, {}
    for service, body, port, volume in bodies(stack):
        if port:
            body["ports"] = [{"mode": "ingress", "host_ip": "127.0.0.1", "target": 8080, "published": str(port), "protocol": "tcp"}]
        if volume:
            body["volumes"] = [{"type": "volume", "source": volume, "target": "/data"}]
            volumes[volume] = {"name": volume_name(stack, volume)}
        if stack in BESIDE:
            body["env_file"] = [{"path": BESIDE[stack], "required": True}]
        services[service] = body
    return {"name": stack, "services": services, "volumes": volumes}


def seed():
    rows = ["-- The invented rows of the demonstration: the stacks the app keeps (demo/machine.py)."]
    # what "Recently" shows from the start
    for stack, words, hours in (("mail", "1.3.2 -> 1.4.0", 68), ("todo", "1.1.3 -> 1.1.4", 44), ("calendar", "3.2.0 -> 3.3.0", 20)):          # oldest first, as they happened
        rows.append("insert into history (at, who_kind, who_id, action, stack, target, result) values (now() - interval '%d hours', 'window', '', 'update.run', '%s', '%s', 'ok');" % (hours, stack, words))
    for k, stack in enumerate(STORED, 1):
        ident, version = "00000000-0000-7000-8000-%012x" % (0x100 + k), "00000000-0000-7000-8000-%012x" % (0x200 + k)
        rows.append("insert into stacks (id, name, kind, current_version) values ('%s', '%s', 'family', null);" % (ident, stack))
        rows.append("insert into stack_versions (id, stack_id, version, compose, note, author_kind, author_id, created_at) values ('%s', '%s', 1, E'%s', 'taken over', 'adopt', '', now() - interval '%d days');"
                    % (version, ident, compose_text(stack).replace("\\", "\\\\").replace("'", "''").replace("\n", "\\n"), 9 + k))
        rows.append("update stacks set current_version = 1 where id = '%s';" % ident)
        if stack in FAILED:
            service = STACKS[stack][0][0]
            rows.append("insert into update_failures (stack, target, result, failed_at) values ('%s', '%s/%s/%s@%s', '%s', now() - interval '1 hour');"
                        % (stack, HOST, stack, service, fingerprint(stack, NEWER[stack]), FAILED[stack]))
    return "\n".join(rows) + "\n"


def app(stack, index):
    """The catalog's app of a service: the stack's name, and for a further service its own."""
    return stack if index == 0 else "%s-%s" % (stack, STACKS[stack][index][0])


def image_fingerprint(stack, index, tag):
    return fingerprint(stack if index == 0 else app(stack, index), tag)


def catalog():
    apps = []
    for stack in STORED:
        for index, (_, tag, *_) in enumerate(STACKS[stack]):
            versions = [{"version": tag, "fingerprint": image_fingerprint(stack, index, tag)}]
            if stack in NEWER:
                newer = {"version": NEWER[stack], "fingerprint": image_fingerprint(stack, index, NEWER[stack])}
                newer.update({"may_run_from": WAITS[stack]} if stack in WAITS else {"allowed_now": True})
                if stack == "mail":
                    newer["notes"] = "Die Suche findet Zutaten. Zwei Fehler behoben."
                versions.append(newer)
            entry = {"id": app(stack, index), "versions": versions}
            if index == 0 and stack in SIGNS:
                service = STACKS[stack][0][0]
                entry["install"] = {"label": stack, "image": "%s/%s/%s" % (HOST, stack, service), "compose": "services:\n  %s:\n    image: {{image}}\n" % service, "service": service, "port": 8080,
                                    "reach": "home", "symbol": SIGNS[stack]}
            apps.append(entry)
    return {"apps": apps}


def main(folder):
    containers, known = build()
    f.CONTAINERS = containers
    f.NETWORKS = f.NETWORKS[:3] + [(4 + i, stack + "_default", "bridge", "172.18.%d.0/24" % (4 + i), False, {"com.docker.compose.project": stack}, [c[0] for c in containers if c[2]["com.docker.compose.project"] == stack])
                                   for i, stack in enumerate(STACKS)]
    f.MEM_LIMIT = {n: 512 * 2 ** 20 for n in known}
    Household.known = known

    os.makedirs(os.path.join(folder, "cli"), exist_ok=True)
    with open(os.path.join(folder, "catalog.json"), "w") as out:
        json.dump(catalog(), out)
    with open(os.path.join(folder, "seed.sql"), "w") as out:
        out.write(seed())
    for stack in STORED:
        with open(os.path.join(folder, "cli", "config-%s.json" % stack), "w") as out:
            json.dump(rendered(stack), out)
    with open(os.path.join(folder, "cli", "cannot-start"), "w") as out:          # the new version of one app does not start (demo/compose.sh)
        out.write(fingerprint("hausarchiv", NEWER["hausarchiv"]))
    with open(os.path.join(folder, "self"), "w") as out:
        out.write(f.cid(SELF)[:12])

    fake = f.FakeDocker(os.path.join(folder, "docker.sock"))
    fake.server.RequestHandlerClass = Household
    fake.start()
    print("the invented household answers", flush=True)
    threading.Event().wait()


if __name__ == "__main__":
    main(sys.argv[1])
