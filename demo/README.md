# The app on an invented machine

To click through the pages without a real Docker: an invented household of fifteen stacks. Every answer of "Docker" comes from `demo/machine.py` (on `dev/fake_docker.py`), Compose is a stand-in.
Four apps have an update (the one of `hausarchiv` fails with a reason), `buchhaltung`, `gartenplan` and `wetterstation` are kept back, one for each reason; `druckserver` has crashed.
The walkthrough and the tests keep their own fake and data.

    docker compose -f demo/compose.yml up -d --build     # http://127.0.0.1:8099
    docker compose -f demo/compose.yml logs demo         # the setup code of the first start
    docker compose -f demo/compose.yml down              # everything is gone

The image is the `demo` target of the Dockerfile (the app plus Python for the fake); a normal build never makes it. The app takes the demonstration only with `DOCKER_DEMO_MACHINE=1` and refuses to start when `DOCKER_SOCKET`,
`DOCKER_HOST`, `DOCKER_CLI` or a Docker socket is there. Never mount a socket into it, and never give it a real key or token. Behind a reverse proxy, name the proxy in `BASE_PROXY_TRUSTED`.

The image on GitHub: the workflow `demo-image` (started by hand) pushes `ghcr.io/juloc/docker-app:demo-<short commit>`, never a version and never `latest`. Such a tag is no version: the update check and the catalog pass over it.
