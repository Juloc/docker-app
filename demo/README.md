# The app on an invented machine

To click through the pages without a real Docker: an invented household of fifteen stacks. Every answer of "Docker" comes from `demo/machine.py` (on `dev/fake_docker.py`), Compose is a stand-in.
Every state of the updates can be seen: ready updates (`fotos`, `rezepte` with notes, `medienregal` with two services, `einkaufszettel` a new major), one that waits (`hoerbuecher`), one put back (`stromzaehler`), one that fails when started (`hausarchiv`), and `buchhaltung`, `gartenplan`, `wetterstation` kept back, one for each reason; `druckserver` has crashed. The person of the pictures is Mia.
The walkthrough and the tests keep their own fake and data.

    docker compose -f demo/compose.yml up -d --build     # http://127.0.0.1:8099
    docker compose -f demo/compose.yml logs demo         # the setup code of the first start
    docker compose -f demo/compose.yml down              # everything is gone

The image is the `demo` target of the Dockerfile (the app plus Python for the fake); a normal build never makes it. The app takes the demonstration only with `DOCKER_DEMO_MACHINE=1` and refuses to start when `DOCKER_SOCKET`,
`DOCKER_HOST`, `DOCKER_CLI` or a Docker socket is there. Never mount a socket into it, and never give it a real key or token. Behind a reverse proxy, name the proxy in `BASE_PROXY_TRUSTED`.
