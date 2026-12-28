#!/usr/bin/env python3
"""No app changes a part of the kit from outside (KIT-07, decision 1120). Red, not a warning: such a rule breaks the part in one app, stays when the part gets better, and nobody finds it again.

A hit is a rule in a *.css under the app's src/ (not base, bin, obj) whose styled element, the last one of the selector, carries only classes of the kit, or is a bare element (h1, button) outside of anything of the app's own, and every !important. A rule for an
element with a class of the app's own is not a hit (the ui guard names it, as a warning), nor are tokens on :root.
scripts/kit-overrides.txt holds the hits that were there when the guard came, "file<TAB>selector", sorted. A hit that is not on the list fails: use the part as it is, or make the part better in base (CODE-07). The
list only shrinks: a line that is no longer found is named, `--write` takes it out and never adds one, unless the list does not exist yet.

  base/tools/kit-override.py [--write] [--root <app folder>]        exit 0 green, 1 new hits, 2 usage
"""
import re, sys
from pathlib import Path

HERE = Path(__file__).resolve().parent


def clean(css):
    css = re.sub(r"/\*.*?\*/", " ", css, flags=re.S)
    return re.sub(r"\"(?:[^\"\\\n]|\\.)*\"|'(?:[^'\\\n]|\\.)*'", '""', css)      # a word in quotes is no selector and no !important


def rules(css):
    """(selector, declarations) of every rule, in any @media, @supports, @layer or @container; not the steps of @keyframes, nor what stands in @font-face."""
    out, stack, start = [], [], 0
    for m in re.finditer(r"[{};]", css):
        if m.group() == ";":
            if not stack or stack[-1][1] == "at": start = m.end()
        elif m.group() == "{":
            head = " ".join(css[start:m.start()].split())
            kind = ("skip" if re.match(r"@(-\w+-)?(keyframes|font-face|property|page)", head) or (stack and stack[-1][1] == "skip") else "at" if head.startswith("@") else "rule")
            stack.append((head, kind, m.end())); start = m.end()
        elif stack:
            head, kind, at = stack.pop()
            if kind == "rule": out.append((head, css[at:m.start()]))
            start = m.end()
    return out


def split(text, on):
    """text at the characters of `on` that stand outside of brackets"""
    parts, depth, cur = [], 0, ""
    for c in text:
        depth += (c in "([") - (c in ")]")
        if c in on and depth == 0: parts.append(cur); cur = ""
        else: cur += c
    return [p.strip() for p in parts + [cur] if p.strip()]


def classes(text):
    return set(re.findall(r"\.(-?[A-Za-z_][\w-]*)", text))


def changes_kit(selector, kit):
    for part in split(selector, ","):
        if part.startswith((":root", "@", "&")): continue
        last = split(part, " >+~")[-1]
        own = re.sub(r":(has|not)\((?:[^()]|\([^()]*\))*\)", "", last)      # what it asks about others is not what it styles
        named = classes(own)
        if named and named <= kit: return True
        # a bare element (h1, button) belongs to the kit unless it stands inside something of the app's own; b-name is a custom element
        if not named and "#" not in own and "[" not in own and re.match(r"[a-z][a-z0-9]*", own) and "-" not in own.split(":")[0] and classes(part) <= kit: return True
    return False


def styles(folder, inside=False):
    skip = {"bin", "obj", "node_modules"} | (set() if inside else {"base"})
    return sorted(p for p in folder.rglob("*.css") if not skip & set(p.relative_to(folder).parts))


def hits(root, kit):
    found = set()
    for file in styles(root / "src"):
        name = file.relative_to(root).as_posix()
        for selector, body in rules(clean(file.read_text(encoding="utf-8", errors="replace"))):
            if changes_kit(selector, kit): found.add(f"{name}\t{selector}")
            if "!important" in body: found.add(f"{name}\t{selector} !important")
    return found


def main(args):
    root, write = HERE.parent.parent, False
    while args:
        a = args.pop(0)
        if a == "--write": write = True
        elif a == "--root" and args: root = Path(args.pop(0)).resolve()
        else: print(__doc__.strip().splitlines()[-1].strip(), file=sys.stderr); return 2
    if not (root / "src").is_dir(): print(f"{root} has no src/", file=sys.stderr); return 2
    kit = set()
    for file in styles(HERE.parent / "src" / "Base.Ui", inside=True):
        for selector, _ in rules(clean(file.read_text(encoding="utf-8", errors="replace"))): kit |= classes(selector)
    now, list_file = hits(root, kit), root / "scripts" / "kit-overrides.txt"
    known = {x for x in list_file.read_text(encoding="utf-8").splitlines() if x} if list_file.exists() else None
    if write:
        keep = sorted(now if known is None else now & known)
        list_file.parent.mkdir(exist_ok=True); list_file.write_text("".join(x + "\n" for x in keep), encoding="utf-8")
        print(f"kit overrides: {len(keep)} on the list"); return 0
    new, gone = sorted(now - (known or set())), sorted((known or set()) - now)
    for x in new: print("  NEW  " + x.replace("\t", "  "))
    if new: print(f"kit overrides: {len(new)} new. An app never changes a part of the kit: use the part as it is, or make it better in base.")
    else: print(f"kit overrides: none new, {len(now)} old ones left" + (f", {len(gone)} gone: run base/tools/kit-override.py --write" if gone else ""))
    return 1 if new else 0


if __name__ == "__main__": sys.exit(main(sys.argv[1:]))
