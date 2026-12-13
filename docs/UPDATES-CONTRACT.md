# Updates: the contract with the machine's core program (slice 6, decision 74)

The docker app never updates `caddy`, `julos`, `docker-app` or `arr` itself: a core stack carries the proxy and the app that does the update, so something that is not part of it does the work. The docker app only **asks**, with files in one folder, and reads what comes back. No new container and no socket: a folder that the app writes and the core program reads.

The folder is `DOCKER_CORE_REQUESTS` (default `<BASE_DATA>/core-requests`); the core program mounts it. All files are JSON, `"v": 1`, UTF-8; a reader ignores unknown fields.

## The request: `update-<stack>.request.json`

Written by the docker app once, atomically (a temporary file, then a rename), never overwritten while it stands:

```json
{"v":1,"command":"core.update","stack":"caddy","from":"1.2.0","to":"1.3.0","asked_at":"2026-12-08T03:04:05Z","by":"window"}
```

It names the stack and the two versions as words for people and nothing to run: the core program decides itself what an update of that stack is (its own files, its own guard). `by` is `window`. Names are `[a-z0-9_-]`, versions `[A-Za-z0-9.+:_ -]`, at most 60 characters. The docker app asks for at most one core stack a night.

## The answer: `update-<stack>.result.json`

Written by the core program, replaced as it goes on:

```json
{"v":1,"state":"watching","at":"2026-12-08T03:05:10Z"}
```

`state` is `queued`, `watching`, `good`, `put_back` (the update failed and the old version runs again), `needs_person` or `refused`. An answer whose `at` is not later than the request's `asked_at` is ignored (it belongs to an older request). When the answer is final (`good`, `put_back`, `needs_person`, `refused`) the docker app removes the request file; the next version can be asked for the next night. A request that is never answered stays and blocks that stack (a person sees it on the Updates page as "asked").

## JulOS's word: `julos-activity.json` (decision 63)

Written by JulOS at least every minute while it runs:

```json
{"v":1,"active_sessions":0,"at":"2026-12-08T03:04:30Z"}
```

`active_sessions` is how many people are signed in and active. The rule (`UpdateRules.JulosInUse`, tested): a core update is asked only when the word is **younger than 10 minutes and says 0**. No file, a broken file, an old word, a word from the future or a number above 0 means "in use": the update waits for the next night of the window. The docker app writes a history line `update.core_request` with the result `asked`, `julos_in_use`, `already_asked`, `bad_value` or `no_request_folder`.

## What each side owes

- Docker app: asks once, never twice for the same file, never writes outside the folder, never reads more than the three names above, keeps everything it shows (state, time) from the files.
- Core program: updates only the stack named, only to a version it knows, with its own copy and check and way back, answers `put_back` or `needs_person` rather than leave a stack down.
- JulOS: writes its word; a JulOS that never writes it is never updated by the window (by design: unknown counts as in use).
