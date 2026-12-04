# The deployer (docs/DEPLOY-TOOLS.md): one file of Python, the standard library only, plus git, ssh, the Docker CLI and the Compose plugin for the work it does.
# The CLI and Compose come from the official images, copied as static binaries (looked up live on 2026-12-04, C-17: Docker CLI 29.10.1, Compose 5.8.1). The Debian packages are NOT used: trixie's
# Compose is 2.26.1, which has no `config --no-env-resolution` (the lint needs it, spike item 9). The build stops if the plugin is not Compose 2.30 or newer or lacks that flag.
# Built with this folder as the context (the Compose file or CI does that). The tests are not part of the image.
FROM docker:29.10.1-cli AS dockercli
FROM docker/compose-bin:v5.8.1 AS compose
FROM python:3.15-slim
# 10030: its own user. DEPLOYER_ALLOWED_UID is the docker app's own user (its image makes it); the kernel tells the deployer who calls.
RUN apt-get update && apt-get install -y --no-install-recommends git openssh-client ca-certificates \
 && rm -rf /var/lib/apt/lists/* \
 && useradd --uid 10030 --no-create-home --shell /usr/sbin/nologin deployer \
 && mkdir -p /run/deployer /data /usr/libexec/docker/cli-plugins && chown 10030 /run/deployer /data
COPY --from=dockercli /usr/local/bin/docker /usr/local/bin/docker
COPY --from=compose /docker-compose /usr/libexec/docker/cli-plugins/docker-compose
RUN docker compose version | grep -qE 'version v?(2\.(3[0-9]|[4-9][0-9])|[3-9])\.' && docker compose config --help | grep -q -- '--no-env-resolution'
COPY deployer.py /opt/deployer/deployer.py
ENV DEPLOYER_LISTEN=/run/deployer/deployer.sock DEPLOYER_ALLOWED_UID=10020 DEPLOYER_DATA=/data PYTHONUNBUFFERED=1 PYTHONDONTWRITEBYTECODE=1
USER 10030
# healthy means it answers on its socket. It is not the allowed caller, so its answer is "denied": that is an answer, and all this asks for.
HEALTHCHECK --interval=30s --timeout=5s --start-period=10s --retries=3 CMD ["python3", "-I", "-c", "import socket,sys;s=socket.socket(socket.AF_UNIX);s.settimeout(4);s.connect('/run/deployer/deployer.sock');s.sendall(b'{}\\n');sys.exit(0 if s.recv(4096).startswith(b'{') else 1)"]
ENTRYPOINT ["python3", "-I", "/opt/deployer/deployer.py"]
