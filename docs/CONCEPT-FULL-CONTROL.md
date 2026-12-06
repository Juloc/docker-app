# Concept: the docker app does everything Dockhand and Portainer do, and apps are made inside JulOS

Status: **proposal, 2026-12-06.** Written in a planning chat at the owner's request, for the JulOS chief (who leads this app) and the owner.
Nothing here is decided until the owner says yes to each feature and its priority (section A.4). It builds on [SCOPE.md](SCOPE.md),
[DESIGN.md](DESIGN.md), [DEPLOY-TOOLS.md](DEPLOY-TOOLS.md) and JulOS `docs/SYSTEM-PLAN.md` 5.14 to 5.20.

## The owner's words (2026-12-06)

1. The docker app replaces Dockhand completely and can do **everything**: containers, stacks and volumes, and everything else Portainer or
   Dockhand can do. **Every feature is agreed with him first**: whether he really wants it, and how fast (priority).
2. A concept is needed, or a check of what exists, for his own base apps and for simple base apps that anyone makes **inside JulOS with AI**.

Asked in a form, he also chose (first with his passkey and never by an AI; changed the same day, see A.2): volumes (look, delete), clean-up (prune), a terminal inside a
container, and building images. Today's design forbids all four on purpose (DEPLOY-TOOLS 6, DESIGN 4).

## A. Full control of Docker

### A.1 One container (owner, 2026-12-06)

The owner: **"one container, nothing unnecessary"**, the way Portainer and Dockhand work. So the docker app becomes **one container**
that talks to Docker itself (the socket mounted, as Portainer and Dockhand do). The filter and the deployer as separate containers go;
what of their code is worth keeping moves into the app. Its database is the machine's shared PostgreSQL (decision 2), not a container
of its own. This replaces decision 40 and the filter's place in DESIGN 4; the JulOS chief re-plans the parts (what of V1 is kept).

**What stays from the safety of the old design, inside the one container:**

- **Approvals (owner, 2026-12-06): a click, no passkey; AI may act too.** See A.2.
- **Fixed actions, no free text.** Each action is a service with checked fields (a container name, a volume name), never a Docker call
  or a shell line typed into the page. The terminal is the one live session: marked on screen and recorded like JulOS's shared terminal.
- **Before anything is lost, a copy.** Deleting a volume first writes it as a compressed file into the backup folder, kept 7 days,
  unless the owner ticks "without copy" (shown with the size).
- **Shown before done.** Every L2 dialog says what will change, with the size and what is lost.
- **Core stays guarded, by a click too (owner, 2026-12-06).** JulOS, the proxy, the shared database and the docker app itself are
  changed with a click (no passkey any more, decision 53) and always by the guarded update with its way back (decision 47); the docker
  app cannot replace its own container in the middle of its own call, so that one step stays with the core program on the machine (DESIGN 7).
- **A history line** for every action (TOOL-05).

**What is given up, plainly:** a hole in the docker app (in its code or a library) is root on the machine, as it is for Portainer and
Dockhand. The old design (filter and deployer apart) was there to stop exactly that. Without a passkey, a stolen sign-in can also run
admin actions; the copy before every destructive action is what limits the damage. Keeping the app small, behind the proxy and the JulOS sign-in, without
outbound internet except the registries and GitHub, is what is left.

### A.2 Approvals: a click, the copy first, and AI in three modes (owner, 2026-12-06)

The owner: "auto mode yes, but the AI's default: always a backup, or confirm once for the chat or for this action; no passkey, a simple
click is enough."

- **A person:** every admin action is one click in a confirm dialog that says what happens. No passkey (no `StepUp`).
- **The copy first, always:** before every action that loses something (delete a volume, remove a container or image, clean up,
  change a stack), the app makes the way back first: a volume becomes a compressed file in the backup folder (7 days); a stack's
  compose file and image fingerprint are kept; images come back by a pull. Only a person on the page may tick "without copy", never an AI.
- **Because every action has its copy, it counts as routine with an undo** (TOOL-03: "do it, tell the person, let them undo"). So the
  base's rules allow an AI to run it, approved or freed. Only actions without a way back stay "dangerous" (per action only).
- **AI, three modes, a setting per AI client** (default: ask):
  1. **Ask per action:** JulOS shows the action with its values; the owner clicks **"Nur diesmal"** or **"Für diesen Chat"**.
  2. **For this chat:** after "Für diesen Chat", the same kind of action in the same chat runs without asking until the chat ends
     (at most 8 hours, like the shared terminal); each run still makes its copy and is told in the history and a message.
  3. **Auto:** the AI runs every routine action at once, with its copy, and tells the owner ("do it, tell, undo").
- **Base wish:** "Für diesen Chat" does not exist in the base yet (TOOL-03 knows one approved call or a freed tool). It goes to the
  base chief as a wish (C-14); until the base has it, the docker app offers "Nur diesmal" and "Auto" only.
- **Terminal for an AI:** the AI gets a container terminal only the way JulOS shares a terminal today: the owner shares that one tile
  (JulOS `docs/MCP-TERMINAL.md`).

### A.5 The app manages stacks and versions itself (owner, 2026-12-06)

The owner: the docker app does everything itself and manages versions itself; the stack files live **only in the app**, no GitHub
stack repo.

- **What a stack is:** a group of containers that belong together (an app and its database), described by one Compose file.
- **Where it lives:** every stack's Compose file and its other files are kept by the docker app in its own data, with **every
  version** (who, when, what changed, a short note). "Save" in the page makes a new version, then deploys it; "back" deploys an older one.
- **Versions of images:** the app checks the registries for new versions, shows them with their notes, and updates in the update
  window or on a click (decision 3, A.2); every version it ran is listed with its fingerprint, so going back is one click.
- **Safety copy:** the app's nightly backup holds all stack versions (no GitHub copy, the owner's choice).
- **Taken over from today:** a first step reads every stack that runs (from Dockhand and the stack repo) once into the app; then the
  stack repo and Dockhand are not needed any more.
- **What changes in V1:** the deployer deploys from a git repo today; in the one container (A.1) it deploys from the app's own stack
  versions instead.

### A.3 The features, one by one

D = Dockhand, P = Portainer CE (looked up 2026-12-06 on dockhand.pro and docs.portainer.io). "Today" is this app's plan. "Prio" is the
recommendation: **1** next, **2** after the move from Dockhand, **3** later, **4** last, **no** not recommended. **1 (owner)**: the owner chose it as next (2026-12-06). Every L2 row uses the approvals of A.2.

| Area | Feature | D/P | Today | Proposal | Prio |
|---|---|---|---|---|---|
| Containers | list, start, stop, restart, logs, stats | DP | built (L0/L1) | keep | done |
| Stacks | load per stack, restart, stop | DP | built (filter V1) | show on the page of each stack | **1 (owner)** |
| Containers | inspect (all settings of one container) | DP | partly | L0, secrets masked | **1 (owner)** |
| Containers | remove a container | DP | forbidden | L2 | **1 (owner)** |
| Containers | create or edit a single container (recreate) | DP | forbidden | L2, only from a form that writes a stack file; no hand-made containers outside stacks | **3 (owner)** |
| Containers | **terminal inside a container** (exec) | DP | forbidden | L2, a terminal tile in JulOS, live, marked, recorded, ends with the tile | **1 (owner)** |
| Containers | file browser in a container (look, download, upload) | D | forbidden | L2, read first; upload later | **2 (owner)** |
| Stacks | deploy, guarded update, way back | DP | built V1 (from git) | from the app's own stack files (A.5); the move off Dockhand | **1 (owner)** |
| Stacks | fetch the newest image of the tag and deploy again ("pull latest") | DP | the deploy pulls what the file names | L1 button, guarded update with the way back | **1 (owner)** |
| Stacks | edit the compose file in the page | DP | forbidden (only the repo) | L2: the page saves a new version of the stack in the app (A.5), then deploys it | **1 (owner)** |
| Stacks | adopt a stack that runs already | D | planned (spike) | L1 | **1 (owner)** |
| Stacks | exceptions per stack (folder of the machine, capabilities, devices, security options) | — | allow file by hand | L2 page that writes the root-owned allow file, owner only; needed by the dev container | **2 (owner)** |
| Images | list, pull, remove | DP | pull inside deploy | L2 remove, L1 pull | **1 (owner)** |
| Images | **build an image** | P | forbidden | L2 build job from a recipe kept in the app, low priority, one at a time; for the dev container and for apps made here (B.2) | **2 (owner)** |
| Images | "update available" with release notes | D | planned (catalog, 5.19 advisor) | keep the plan | **1 (owner)** |
| Images | scan for known holes (Trivy or Grype) | D | not planned | a new tool, so the owner's yes (C-13); read only | **4 (owner)** |
| Registries | private registry logins | DP | the deployer's token | the app's token | done |
| **Volumes** | list with size and which stack uses it | DP | forbidden | L0 | **1 (owner)** |
| **Volumes** | delete (with the copy of A.2) | DP | forbidden | L2 | **1 (owner)** |
| Volumes | look inside (read only) | DP | forbidden | L2, through a throw-away container that mounts it read only | **2 (owner)** |
| Volumes | backup and restore | D | planned per app (bundles) | keep the bundles; a single volume by hand as L2 | **2 (owner)** |
| **Clean-up** | prune images, stopped containers, build cache | DP | forbidden | L2, shows the size first; never volumes in bulk | **1 (owner)** |
| Clean-up | on a schedule | D | not planned | a worker in the update window, only images and build cache | **2 (owner)** |
| Networks | list, create, remove | DP | forbidden | L0 list; create and remove only through stack files | **2 (owner)** for the list |
| Monitoring | events and an activity history | DP | the history of jobs | add Docker events (crash, out of memory, health) to the history and the push messages | **1 (owner)** |
| Monitoring | Prometheus endpoint, reports | D | not planned | no (nobody reads them here) | no |
| Updates | automatic updates in a window, cooldown | D | decided (decision 3, 5.19) | keep the plan | **1 (owner)** |
| Users | users, roles | DP | JulOS sign-in, `docker.read`/`write` | keep; L2 is owner only | done |
| Other | templates (one-click apps) | DP | the catalog | keep the catalog | done |
| Other | several machines | DP | one app per machine | keep (each machine its own docker app) | done |
| Other | notifications | D | JulOS push | keep | done |

### A.4 How the owner decides

Each row with prio 1 to 3 is asked as a form (four at a time): yes or no, and the priority. A row is built only after his yes; his
answer is written into this table and into [DECISIONS.md](DECISIONS.md) with the date.

## B. Apps

### B.1 The owner's own base apps (made by chief chats)

| Step | Exists | Missing |
|---|---|---|
| Make the app | base `scripts/new-app.sh`, the chief chats in the dev container | — |
| Check | base `scripts/check-app.sh` | — |
| Build the image | each repository's GitHub workflow, public images | — |
| Tell the machine | — | **the release writes the catalog entry** (version, fingerprint), SCOPE says so, not built |
| Install and update | deployer V1 (from a git repo, to be replaced, A.5) | **installs from the catalog** with a shared database (V2), the move off Dockhand |
| Backup, way back | planned (bundles, guarded update) | the bundles (V2) |

Nothing new is needed beyond A.5: the docker app holds the catalog of apps and every other stack itself (owner, 2026-12-06), so the
stack repo on GitHub goes once everything has moved.

### B.2 Simple apps made inside JulOS with AI (SYSTEM-PLAN 5.20, made concrete)

| Step | How | Exists |
|---|---|---|
| 1. "New app" | **an app of its own** (owner, 2026-12-06), on the base: name, one sentence, who may use it; it uses the `ai` app's gateway for the AI | no |
| 2. The build place | **the dev container**: hard limits, its own Docker, no access to live data or the machine's socket, exactly what 5.20 asks for | yes |
| 3. Start the project | `ai` asks JulOS to open a program session (JulOS `docs/CLI-SESSIONS.md`) on the dev container, in a new folder, that runs `new-app.sh` and starts Claude Code with the brief of SYSTEM-PLAN appendix D | sessions yes, the call from `ai` no |
| 4. The chat that stays | that session is the project's window in JulOS; the project page lists its chats and state | partly |
| 5. Try it | the app's development stack runs in the dev container's own Docker; JulOS reaches it over the internal network and shows a **trial tile**, only for its maker | no |
| 6. The gate | `check-app.sh` green, the walkthrough pictures shown in JulOS for the owner's look | the check yes, the page no |
| 7. Publish | a private GitHub repository and its workflow build the image (as B.1); the image stays private, the app's registry token pulls it; a catalog entry of kind "made here" | the kind "made here" no |
| 8. Install, update | the normal catalog install through this app, with its rights question | V2 |
| 9. Limits | no internet, no other apps' data, a small AI budget, unless the owner allows more | planned |

Owner's answers (2026-12-06): **Q-B2** the way an image is built is **a setting**: through GitHub (default) or built in the dev container
and pushed to a private registry on the machine (that registry is a new container and waits for his yes when he first picks it).
**Q-B3** only the owner makes apps at first. **Q-B4** "New app" and the project pages are **an app of their own** (not a page of `ai` or JulOS).

## C. The dev container

It needs L2 "build" and the exceptions page of A.3. Until then the stopgap in the dev-container repository builds and tests the image at
night and switches only on the owner's tap (owner 2026-12-06: Claude chats work at night). With L2 it becomes an ordinary stack of the
docker app with approved exceptions, and the stopgap goes.

## D. Order (from the owner's priorities, 2026-12-06)

1. **One container** (A.1) and **stacks kept by the app** (A.5); inspect and adopt every running stack, then the move off Dockhand.
2. **Priority 1:** per stack load, restart, stop, deploy, "fetch the newest image", edit as a new version; volumes (list, delete with
   copy); clean-up; terminal in a container; remove containers and images; "update available" and automatic updates in the window;
   Docker events in the history and as messages; the approvals of A.2 for people and AI.
3. **Priority 2:** build images and exceptions per stack (then the dev container moves in, C); look inside volumes, back up or restore
   one; files in a container; clean-up on a schedule; the list of networks.
4. **Priority 3:** a single container by form. **Priority 4:** scan for known holes (a new tool, the owner chooses it then).
5. **Apps made inside JulOS** (B.2), as an app of their own, once priority 2 can build images.
