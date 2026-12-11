# Lessons

What went wrong in this app, so it happens once (DOC-06). Three lines each: what happened, why, what prevents it now. Read this and `base/LESSONS.md` before work. Nothing private (SEC-06).

1. **A tool of the image was assumed from a package note, not run (2026-12-04):** the Dockerfile said Debian's Compose has `--no-env-resolution` (it came with 2.24 in the notes; the package is 2.26.1 and does not). Why: the version was read, the flag was not asked for. Now the Dockerfile asks for the flag and stops the build without it.
2. **A lint written against hand-made JSON refused every real file (2026-12-04):** Compose renders the default network as `default` with a name, and the lint refused the word. Why: the tests used dictionaries nobody had rendered. Now a test holds the rendered shape (and the stack file was rendered and linted once for real); render a sample with the real tool before trusting a parser of its output.

3. **A test run reached for the machine's Docker socket (2026-12-07):** a CI runner's `docker.sock` was in reach of the test host, so a test that did not set `DOCKER_SOCKET` could have talked to a real engine. Why: the default path is the real socket. Prevention: `AppKit` sets `DOCKER_SOCKET` to a path that does not exist unless a test starts the stand-in engine; no test sets it to the real one.

4. **A live one-click install failed twice on a private image (2026-12-11):** the deploy pulled an image that was already on the machine ("denied"), and the data volume made for `install.json` stayed root-owned so the app could not write. Why: the pull ran for a digest that never changes, and a volume that is not empty gets no copy-up of the image's folder owner. Now installs set `pull_policy: missing` and the helper gives a volume it made to `data_user`; try an install with a private image and a fresh volume on a real engine, not only the stand-in.

5. **A client was tested against a stand-in that answered 204 (2026-12-11):** the real Caddy answers 202 to a route delete, so a live uninstall reported a failure after success. Why: the stand-in's answer was invented, not read from the other program's code. Now the stand-in answers 202 and the contract table names the status; read the other side's code (or run it) before writing its stand-in.
