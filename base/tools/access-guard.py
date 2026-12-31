#!/usr/bin/env python3
"""AUTH-14: finds SQL that asks a person for state = 'active' and not for hub_ended_at is null.

    tools/access-guard.py <root>          the app (or the base) whose src/ is read

A person the hub took the access from stays 'active' in the app, so the state alone lets them through. The mend is the base's PersonAccess.Holds /
HoldsFor (or both halves written out in a .sql file). A statement that rightly asks the state only stands in <root>/scripts/access-allow.txt, one
per line: the file, a tab, a piece of its source line; a '#' line above it says why. A line there that is found no more is a finding too.
Reads the string literals of .cs files (joined across +) and the statements of .sql files. Exit 0: clean, 1: findings (one per line), 2: broken.
"""
import os
import re
import sys

CONDITION = re.compile(r"(?<![\w.])(?:([A-Za-z_]\w*)\.)?state\s*=\s*'(?:active|\{[\w.]*PersonState\.Active\})'", re.I)
NOT_AN_ALIAS = r"(?:where|set|join|on|left|right|full|inner|cross|order|group|for|limit|offset|and|or|returning|using|union|having|window)\b"
TABLE = re.compile(r"(?:\b(?:from|join|update)\s+|,\s*)users\b(?!\s*[.=(),])(?:\s+(?:as\s+)?(?!" + NOT_AN_ALIAS + r")([A-Za-z_]\w*))?", re.I)
ASSIGNMENT = re.compile(r"\bset\s+(?:[\w.]+\s*=\s*(?:'[^']*'|[^,'()]+|\([^()]*\))\s*,\s*)*$", re.I)
JOINED = re.compile(r"^\s*\+\s*(?:[\w.]+(?:\([^;{}]*?\))?\s*\+\s*)*$")


def skip_literal(text, i):
    """A string or char literal at i: (end, content, content start), or None when none begins there."""
    m = re.compile(r'(\$*@?\$*)("{3,}|")').match(text, i)
    if not m:
        if text[i] != "'":
            return None
        c = re.compile(r"'(?:\\.[^'\n]*|[^'\\\n])'").match(text, i)
        return (c.end(), None, i) if c else None
    prefix, quote = m.group(1), m.group(2)
    start = j = m.end()
    dollars = prefix.count("$")
    verbatim = "@" in prefix
    while j < len(text):
        if text.startswith(quote, j):
            if verbatim and text.startswith('""', j):
                j += 2
                continue
            return j + len(quote), text[start:j], start
        c = text[j]
        if c == "\\" and not verbatim and len(quote) == 1:
            j += 2
            continue
        if c == "{" and dollars:
            run = len(re.compile(r"\{+").match(text, j).group())
            if len(quote) == 1 and run % 2 == 0 or len(quote) > 1 and run < dollars:
                j += run
                continue
            j = skip_hole(text, j + run)
            continue
        j += 1
    return len(text), text[start:], start


def skip_hole(text, i):
    """The code inside an interpolation hole, up to its closing brace."""
    depth = 1
    while i < len(text) and depth:
        literal = skip_literal(text, i) if text[i] in "\"'$@" else None
        if literal:
            i = literal[0]
            continue
        depth += {"{": 1, "}": -1}.get(text[i], 0)
        i += 1
    return i


def cs_statements(text):
    """Each string of a .cs file as a list of (offset in the file, piece); literals joined by + are one."""
    i, last_end, between, parts = 0, None, [], []
    while i < len(text):
        if text.startswith("//", i):
            end = text.find("\n", i)
            i = len(text) if end < 0 else end
            continue
        if text.startswith("/*", i):
            end = text.find("*/", i + 2)
            i = len(text) if end < 0 else end + 2
            continue
        literal = skip_literal(text, i) if text[i] in "\"'$@" else None
        if literal:
            end, content, start = literal
            if content is not None:
                if parts and not JOINED.match("".join(between)):
                    yield parts
                    parts = []
                parts.append((start, content))
                between = []
            i = end
            continue
        between.append(text[i])
        i += 1
    if parts:
        yield parts


def sql_statements(text):
    clean = re.sub(r"--[^\n]*", lambda m: " " * len(m.group()), text)
    for m in re.finditer(r"[^;]+", clean):
        yield [(m.start(), m.group())]


def missing(statement):
    """The offsets inside the statement of the conditions that lack their second half."""
    aliases = {(m.group(1) or "users").lower() for m in TABLE.finditer(statement)}
    found = {}
    for m in CONDITION.finditer(statement):
        alias = (m.group(1) or "").lower()
        about_people = alias in aliases | {"users"} or (not alias and aliases) or (not aliases and alias == "u")
        if about_people and not ASSIGNMENT.search(statement[: m.start()]):
            found.setdefault(alias, []).append(m.start())
    for alias, offsets in found.items():
        name = r"(?:%s\.)?" % re.escape(alias) if alias in ("", "users") else re.escape(alias) + r"\."
        halves = len(re.findall(r"(?<![\w.])" + name + r"hub_ended_at\s+is\s+null", statement, re.I))
        yield from offsets[halves:]


def findings(root):
    for folder, folders, files in os.walk(os.path.join(root, "src")):
        folders[:] = sorted(f for f in folders if f not in ("bin", "obj", "node_modules"))
        for file in sorted(files):
            if not file.endswith((".cs", ".sql")):
                continue
            path = os.path.join(folder, file)
            with open(path, encoding="utf-8-sig", errors="replace") as handle:
                text = handle.read()
            if "state" not in text:
                continue
            lines = text.split("\n")
            for parts in (cs_statements if file.endswith(".cs") else sql_statements)(text):
                statement = "".join(piece for _, piece in parts)
                for offset in missing(statement):
                    for start, piece in parts:
                        if offset < len(piece):
                            number = text.count("\n", 0, start + offset) + 1
                            yield os.path.relpath(path, root).replace(os.sep, "/"), number, lines[number - 1].strip()
                            break
                        offset -= len(piece)


def main():
    if len(sys.argv) != 2 or not os.path.isdir(os.path.join(sys.argv[1], "src")):
        print("usage: access-guard.py <folder with src/>", file=sys.stderr)
        return 2
    root = sys.argv[1]
    allowed = []
    allow = os.path.join(root, "scripts", "access-allow.txt")
    if os.path.isfile(allow):
        with open(allow, encoding="utf-8-sig") as handle:
            for line in handle.read().split("\n"):
                if line.strip() and not line.startswith("#"):
                    path, _, piece = line.partition("\t")
                    allowed.append([path, piece.strip(), False])
    bad = 0
    for path, number, line in findings(root):
        entry = next((a for a in allowed if not a[2] and a[0] == path and a[1] and a[1] in line), None)
        if entry:
            entry[2] = True
            continue
        print(f"{path}:{number} asks state = 'active' without hub_ended_at is null (use PersonAccess.Holds): {line[:160]}")
        bad = 1
    for path, piece, used in allowed:
        if not used:
            print(f"scripts/access-allow.txt: no longer found, remove the line: {path}\t{piece[:120]}")
            bad = 1
    return bad


if __name__ == "__main__":
    sys.exit(main())
