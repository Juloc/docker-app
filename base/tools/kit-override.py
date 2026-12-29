#!/usr/bin/env python3
"""No app changes a part of the kit from outside (KIT-07, decision 1120). Red, not a warning: such a rule breaks the part in one app, stays when the part gets better, and nobody finds it again.

A hit is a rule in a *.css under the app's src/ (not base, bin, obj) whose styled element, the last one of the selector, carries only classes of the kit, or is a bare element (h1, button) outside of anything of the app's own, and every !important. A rule for an
element with a class of the app's own is not a hit (the ui guard names it, as a warning), nor are tokens on :root.
scripts/kit-overrides.txt holds the hits that were there when the guard came, "file<TAB>selector", sorted. A hit that is not on the list fails: use the part as it is, or make the part better in base (CODE-07). The
list only shrinks: a line that is no longer found is named, `--write` takes it out and never adds one, unless the list does not exist yet.

The app's own CSS only shrinks too (decision 1133): scripts/own-css.txt holds how many declarations ("color: red") all its *.css have together; one more is red. What a page needs that the kit has not is made in base first
(CODE-07), then used here. Declarations are counted, not lines, so neither a comment nor a shorter layout of the file changes the number. `--write` lowers the number and never raises it, unless the file does not exist yet.

  base/tools/kit-override.py [--write] [--root <app folder>]        exit 0 green, 1 new hits or more own CSS, 2 usage
"""
import re, subprocess, sys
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


def written(folder):
    """what git ignores (the output of a build) is nobody's rule; None outside of a repository"""
    try: names = subprocess.run(["git", "ls-files", "-z", "--cached", "--others", "--exclude-standard", "--", "*.css"], cwd=folder, capture_output=True, check=True, text=True).stdout
    except (OSError, subprocess.CalledProcessError): return None
    return {folder / n for n in names.split("\0") if n}


def styles(folder, inside=False):
    skip, ours = {"bin", "obj", "node_modules"} | (set() if inside else {"base"}), None if inside else written(folder)
    return sorted(p for p in folder.rglob("*.css") if not skip & set(p.relative_to(folder).parts) and (ours is None or p in ours))


def hits(root, kit):
    found = set()
    for file in styles(root / "src"):
        name = file.relative_to(root).as_posix()
        for selector, body in rules(clean(file.read_text(encoding="utf-8", errors="replace"))):
            if changes_kit(selector, kit): found.add(f"{name}\t{selector}")
            if "!important" in body: found.add(f"{name}\t{selector} !important")
    return found


def own_css(root):
    """how many declarations the app's own style sheets have, those in @keyframes and @font-face too"""
    count = 0
    for file in styles(root / "src"):
        css = clean(file.read_text(encoding="utf-8", errors="replace"))
        for block in re.findall(r"[{}]([^{}]*)", css):      # the text after each brace, up to the next one
            count += sum(1 for d in split(block, ";") if re.match(r"-{0,2}[A-Za-z][\w-]*\s*:", d))
        # in "a:hover {" and "&:hover {" the text before a brace is a selector, not a declaration
        count -= sum(1 for head in re.findall(r"[{};]([^{};]*)\{", css) if re.match(r"-{0,2}[A-Za-z][\w-]*\s*:", head.strip()))
    return count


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
    own, own_file = own_css(root), root / "scripts" / "own-css.txt"
    most = int(own_file.read_text(encoding="utf-8").strip() or 0) if own_file.exists() else None
    if write:
        keep = sorted(now if known is None else now & known)
        list_file.parent.mkdir(exist_ok=True); list_file.write_text("".join(x + "\n" for x in keep), encoding="utf-8")
        print(f"kit overrides: {len(keep)} on the list")
        least = own if most is None else min(own, most)
        own_file.write_text(f"{least}\n", encoding="utf-8"); print(f"own CSS: {least} declarations"); return 0
    new, gone = sorted(now - (known or set())), sorted((known or set()) - now)
    for x in new: print("  NEW  " + x.replace("\t", "  "))
    if new: print(f"kit overrides: {len(new)} new. An app never changes a part of the kit: use the part as it is, or make it better in base.")
    else: print(f"kit overrides: none new, {len(now)} old ones left" + (f", {len(gone)} gone: run base/tools/kit-override.py --write" if gone else ""))
    more = own - (most or 0)
    if more > 0: print(f"own CSS: {own} declarations, {more} more than allowed ({most or 0}). An app's own CSS only shrinks: make the part in base, then use it here.")
    else: print(f"own CSS: {own} declarations" + (f", {-more} fewer: run base/tools/kit-override.py --write" if more else ""))
    return 1 if new or more > 0 else 0


if __name__ == "__main__": sys.exit(main(sys.argv[1:]))
