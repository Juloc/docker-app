# The filter in front of the Docker socket (docs/DESIGN.md section 4): one file, the standard library only, its own user, no network needed.
# Built with this folder as the context (the Compose file does that). The tests are not part of the image.
FROM python:3.15-slim
# 10010: its own user. FILTER_ALLOWED_UID is the user of the docker app's image (the .NET image's "app" user); the kernel tells the filter who calls.
RUN useradd --uid 10010 --no-create-home --shell /usr/sbin/nologin filter \
 && mkdir /run/filter && chown 10010 /run/filter
COPY filter.py /opt/filter/filter.py
ENV FILTER_LISTEN=/run/filter/filter.sock FILTER_DOCKER_SOCKET=/var/run/docker.sock FILTER_ALLOWED_UID=1654 PYTHONUNBUFFERED=1 PYTHONDONTWRITEBYTECODE=1
USER 10010
# healthy means it answers on its socket. It is not the allowed caller, so its answer is "denied": that is an answer, and all this asks for.
HEALTHCHECK --interval=30s --timeout=5s --start-period=5s --retries=3 CMD ["python3", "-I", "-c", "import socket,sys;s=socket.socket(socket.AF_UNIX);s.settimeout(4);s.connect('/run/filter/filter.sock');sys.exit(0 if s.recv(4096).startswith(b'{') else 1)"]
ENTRYPOINT ["python3", "-I", "/opt/filter/filter.py"]
