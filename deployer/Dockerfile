# The deployer (docs/DEPLOY-TOOLS.md): one file of Python, the standard library only, plus git, ssh, the Docker CLI and the Compose plugin for the work it does.
# Built with this folder as the context (the Compose file does that). The tests are not part of the image. The versions of the tools are looked up live when the image is built (C-17).
FROM python:3.15-slim
# 10030: its own user. DEPLOYER_ALLOWED_UID is the docker app's own user (its image makes it); the kernel tells the deployer who calls.
RUN apt-get update && apt-get install -y --no-install-recommends git openssh-client ca-certificates docker-cli docker-compose \
 && rm -rf /var/lib/apt/lists/* \
 && useradd --uid 10030 --no-create-home --shell /usr/sbin/nologin deployer \
 && mkdir -p /run/deployer /data && chown 10030 /run/deployer /data
COPY deployer.py /opt/deployer/deployer.py
ENV DEPLOYER_LISTEN=/run/deployer/deployer.sock DEPLOYER_ALLOWED_UID=10020 DEPLOYER_DATA=/data PYTHONUNBUFFERED=1 PYTHONDONTWRITEBYTECODE=1
USER 10030
# healthy means it answers on its socket. It is not the allowed caller, so its answer is "denied": that is an answer, and all this asks for.
HEALTHCHECK --interval=30s --timeout=5s --start-period=10s --retries=3 CMD ["python3", "-I", "-c", "import socket,sys;s=socket.socket(socket.AF_UNIX);s.settimeout(4);s.connect('/run/deployer/deployer.sock');s.sendall(b'{}\\n');sys.exit(0 if s.recv(4096).startswith(b'{') else 1)"]
ENTRYPOINT ["python3", "-I", "/opt/deployer/deployer.py"]
