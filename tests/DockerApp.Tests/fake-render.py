#!/usr/bin/env python3
# What `docker compose config --format json` would say of a small Compose file (the stand-in of the tests, see fake-compose.sh): the subset the app writes and the tests write. Arguments: compose file, env file (may be missing), project.
import json, os, re, sys


def lines_of(text):
    out = []
    for raw in text.split("\n"):
        if not raw.strip() or raw.strip().startswith("#"):
            continue
        out.append((len(raw) - len(raw.lstrip(" ")), raw.strip()))
    return out


def scalar(text):
    if text.startswith(("\"", "[", "{")):
        return json.loads(text)
    if len(text) > 1 and text[0] == "'" and text[-1] == "'":
        return text[1:-1]
    return {"true": True, "false": False, "null": None}.get(text, text)


KEY = re.compile(r'^("(?:[^"\\]|\\.)*"|[A-Za-z0-9_.\-]+):(?:\s+(.*))?$')


def block(lines, at, indent):
    if at < len(lines) and lines[at][1].startswith("- "):
        items = []
        while at < len(lines) and lines[at][0] == indent and lines[at][1].startswith("- "):
            rest = lines[at][1][2:]
            if KEY.match(rest) and not rest.startswith("\"") :
                sub = [(indent + 2, rest)]
                at += 1
                while at < len(lines) and lines[at][0] > indent:
                    sub.append(lines[at])
                    at += 1
                items.append(block(sub, 0, indent + 2)[0])
            else:
                items.append(scalar(rest))
                at += 1
        return items, at
    node = {}
    while at < len(lines) and lines[at][0] == indent:
        match = KEY.match(lines[at][1])
        key = match.group(1)
        key = json.loads(key) if key.startswith("\"") else key
        at += 1
        if match.group(2) is not None:
            node[key] = scalar(match.group(2))
        elif at < len(lines) and (lines[at][0] > indent or lines[at][0] == indent and lines[at][1].startswith("- ")):
            node[key], at = block(lines, at, lines[at][0])
        else:
            node[key] = None
    return node, at


def settings(path):
    found = {}
    try:
        for line in open(path):
            if "=" in line and not line.startswith("#"):
                name, value = line.rstrip("\n").split("=", 1)
                if len(value) > 1 and value[0] == value[-1] and value[0] in "'\"":
                    value = value[1:-1]
                found[name] = value
    except (OSError, TypeError):
        pass
    return found


def fill(node, env):
    if isinstance(node, dict):
        return {k: fill(v, env) for k, v in node.items()}
    if isinstance(node, list):
        return [fill(v, env) for v in node]
    if isinstance(node, str):
        return re.sub(r"\$\$|\$\{([A-Za-z_][A-Za-z0-9_]*)\}", lambda m: "$" if m.group(0) == "$$" else env.get(m.group(1), ""), node)
    return node


def named(value, split=None):
    if isinstance(value, list):
        out = {}
        for item in value:
            if split and split in item:
                name, rest = item.split(split, 1)
                out[name] = rest
            else:
                out[item] = None
        return out
    return value or {}


def port(item):
    if not isinstance(item, str):
        return dict(item, target=int(item["target"]))
    proto = "tcp"
    if "/" in item:
        item, proto = item.split("/")
    parts = item.split(":")
    out = {"mode": "ingress", "target": int(parts[-1]), "protocol": proto}
    if len(parts) > 1:
        out["published"] = parts[-2]
    if len(parts) > 2:
        out["host_ip"] = parts[0]
    return out


def mount(item):
    if not isinstance(item, str):
        return item
    parts = item.split(":")
    out = {"type": "bind" if parts[0].startswith("/") else "volume", "source": parts[0], "target": parts[1]}
    if len(parts) > 2 and parts[2] == "ro":
        out["read_only"] = True
    return out


def main(path, env_path, project):
    env = settings(env_path or os.path.join(os.path.dirname(os.path.abspath(path)), ".env"))   # without --env-file Compose reads the .env beside the file
    top = fill(block(lines_of(open(path).read()), 0, 0)[0], env)
    top["name"] = project
    networks = top.get("networks") or {}
    volumes = top.get("volumes") or {}
    for name, service in top["services"].items():
        for key in ("environment", "labels"):
            if key in service:
                service[key] = named(service[key], "=")
        if "pids_limit" in service:
            service["pids_limit"] = int(service["pids_limit"])          # Compose renders it as a number
        if "ports" in service:
            service["ports"] = [port(p) for p in service["ports"]]
        if "volumes" in service:
            service["volumes"] = [mount(v) for v in service["volumes"]]
        if "network_mode" not in service:
            used = named(service.get("networks")) or {"default": None}
            service["networks"] = used
            for net in used:
                networks.setdefault(net, None)
    for kind, group in (("networks", networks), ("volumes", volumes)):
        for key, entry in list(group.items()):
            entry = dict(entry or {})
            entry.setdefault("name", key if entry.get("external") else project + "_" + key)
            group[key] = entry
    top["networks"] = networks
    if volumes:
        top["volumes"] = volumes
    json.dump(top, sys.stdout)


main(sys.argv[1], sys.argv[2] or None, sys.argv[3])
