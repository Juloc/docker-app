# Lessons

Mishaps that no test or rule prevents today (DOC-06). After one, write three lines in the app's `docs/LESSONS.md`: what happened, why, what prevents it now. Nothing private.

## Releases and chats

- **Two chats released the same repository** unaware of each other. Tell the chief chat of a shared repository; look versions and state up live.
- **An approval passed on by another chat is not the owner's yes.** Ask in your own chat.

## Server

- **A `SameSite=Strict` cookie does not work in a frame of another site.** The hub frames an app only when both are the same site.
- **An app ran out of database connections** (pool larger than the role's limit). A pool is never larger than the limit.
- **A country rule in front of every route blocked an outside webhook** (403 on a deploy). Exempt exactly that one path.

## The look

- **A control ran off a phone, a hidden column moved a padding, a catalogue demo showed `[object Object]`.** Look at every changed part at 375 px, with optional parts on and off, and open its catalogue entry.
- **A fade mask clipped a strip that does not scroll.** Set no mask there.
- **A look built "after" a mockup drifted.** An approved mockup is the spec in its computed values: copy its rules and compare computed styles.
- **A new font moved the layout now and then.** Preload it under the address the CSS uses; judge it by a cold run.

## Tests and tools

- **A filtered test run looked green because database tests were skipped.** Set `BASE_TEST_DB`; "skipped" counts as not run; a red test is a fault until shown otherwise.
- **A new measurement showed nothing** (phone mode reported no layout shift). Try it against a page broken on purpose first.
- **Processes stopped by name killed other chats' runs.** Stop only what you started, by id.
- **`docker builder prune` emptied the shared build cache.** Remove only your own containers, images and volumes (`docker rm -v`).
- **The disk filled with browser profiles and volumes.** Delete profiles and temporary folders right after use.
- **A checkout in a shared folder switched it under a running check.** Read another version with `git show <tag>:<path>` or a worktree.
- **Scratch of other sessions was removed.** Delete only your own; keep logs that must survive outside /tmp.
- **Two apps on 127.0.0.1 share their cookie.** Use `localhost:<port>` for the second.
- **A probe database was swept under a running app.** One that outlives its shell is started without the `base.probe` labels and removed by name.
- **A live region that replaced whole nodes lost typed text and focus.** Write only the difference between the server's answers; wire scripts by delegation.
