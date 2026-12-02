# Decisions

One line each, with the reason. Newest at the bottom. The design decisions of the whole app are in [DESIGN.md](DESIGN.md); these are the choices made while building.

1. **Repository `docker-app`, app id `docker` (2026-12-02).** The owner's answer 1; `new-app.sh` made the folder under the repository's name, the id inside is the one DESIGN 4.3 reserves.
2. **Base 1.2.0, the newest tag on 2026-12-02** (looked up with `git tag`, C-17).
3. **Accent hue 215 (blue).** The container world is blue; the other apps use other hues.
4. **Roles `admin` and `owner`.** `admin` holds every permission by the base's rule; `owner` has `docker.read` and is what the centre sends for the owner of the family (AUTH-13).
5. **Sign-in through JulOS is the base's own connect (`/settings/connect`),** the same as every app of the family: no code of this app is involved, and the first person is made with the setup code like everywhere.
6. **The example feature, the question page, the about page and the AI card of the start app are removed; the AI pages of the base are out (`BaseApp`).** This app has nothing to ask an AI. It has no migration of its own in D1: what runs is read from the filter and never stored.
7. **The filter is `filter/filter.py`, Python 3.15 with the standard library only, one file** (the chief's decision on design point 2). Its image is `python:3.15-slim` (newest stable tag looked up on 2026-12-02), user 10010, no shell, read-only file system.
8. **D1 commands of the filter: `ping`, `versions`, `list`, `inspect`, `images`.** Every other command (also every writing one of DESIGN 4.3, and `logs` and `watch`, which come with their steps) is `unknown_command`; the test names 58 of them. `list` and `inspect` read one container by its full id and take only named fields (DESIGN 4.8).
9. **`images` shows the images of the visible containers, by `GET /images/{id}/json`,** because DESIGN appendix B keeps `GET /images/json` out of the filter's calls.
10. **What the filter may show in D1 is a container with the family's kind label (`io.julos.kind`) or a Compose project label.** DESIGN 4.3 says `list` shows sealed things only; the page "what runs on this machine" must also show the stacks of the core, which carry no seal. Reads only widen for D1; the writing steps keep to sealed things (DESIGN 4.4). Confirmed by the chief on 2026-12-02: right for D1; writes in D3 only ever touch sealed things.
11. **No seal check in D1,** since nothing is created yet: the key and the HMAC come with `app.create` (D3).
12. **The kernel says who calls:** the filter asks for the peer's user id and takes only `FILTER_ALLOWED_UID`, set in its image to 1654, the user of the .NET runtime image that this app runs as.
13. **The socket's group in the Compose file is the placeholder `999`.** It is the number of the machine's docker group; the root-owned stack file of the first line (DESIGN 7.2) sets the real one. The Compose file of this repository is the development stack.
14. **The catalog in D1 is a local file** (`DOCKER_CATALOG`, else `catalog.json` in the data folder; example in `docs/catalog.example.json`): strict reading, 256 KiB at most, a rule broken means the whole file is refused. A container is matched by the fingerprint of its image; "newer" is the highest version of the same app that is not vetoed. No network in D1.
15. **A worker looks at the machine every 20 seconds and the page reads the last look from memory** (PERF-01: a look is a handful of requests through the filter; a page has 30 ms). A failed look keeps the last good stacks and says why.
16. **Every service carries a tool mark and a danger (TOOL-01, SVC-02).** `ReadMachine` is `[Tool(Main = true)]`, danger None: it shows no secret because the filter has none to give.
17. **The group id placeholder 999 and the catalog in `/data/catalog.json` stand until the installer's root-owned stack file and the core step K1 (chief, 2026-12-02).**
