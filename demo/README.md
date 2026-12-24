# The app on an invented machine

To click through the pages without a real Docker: made-up stacks, containers, images and history. Every answer of "Docker" comes from `dev/fake_docker.py`, Compose is a stand-in.

    docker compose -f demo/compose.yml up -d --build     # http://127.0.0.1:8099
    docker compose -f demo/compose.yml logs demo         # the setup code of the first start
    docker compose -f demo/compose.yml down              # everything is gone

The image is the `demo` target of the Dockerfile (the app plus Python for the fake); a normal build never makes it. The app takes the demonstration only with `DOCKER_DEMO_MACHINE=1` and refuses to start when `DOCKER_SOCKET`,
`DOCKER_HOST`, `DOCKER_CLI` or a Docker socket is there. Never mount a socket into it, and never give it a real key or token. Behind a reverse proxy, name the proxy in `BASE_PROXY_TRUSTED`.
