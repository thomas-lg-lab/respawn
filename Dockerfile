# --- Stage 1: build the front ---
# On the BUILD platform too: its output is files a browser reads, the same for every architecture.
FROM --platform=$BUILDPLATFORM node:26.14.0-slim@sha256:0266f6c9d930c7e62881a56f737231ea23fc02b0e96703da0784a09032f71389 AS front
WORKDIR /web

# The dependencies first, in a layer of their own: npm ci installs exactly what the committed lock
# file describes, and runs again only when it changes.
COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY frontend/ ./
RUN npm run build

# --- Stage 2: what the restore reads ---
# The project files, the lock files and the shared build settings, nothing else: copied from here, the restore
# below runs again only when one of them changes, not at every change to the sources.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:11.0@sha256:df45bb838cf806ad4436aac1bf2246187824dd6b87c7c6d08b35238a33a57112 AS restore-inputs
COPY backend/ /src/backend/
RUN find /src/backend -type f ! -name '*.csproj' ! -name 'packages.lock.json' ! -name 'Directory.Build.*' -delete

# --- Stage 3: publish the host ---
# Pinned to the BUILD platform, not the target: the publish is portable (no runtime identifier), so
# its output is architecture-neutral IL plus a runtimes/ folder carrying every native asset. The
# runtime stage below is what makes the image amd64 or arm64.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:11.0@sha256:df45bb838cf806ad4436aac1bf2246187824dd6b87c7c6d08b35238a33a57112 AS build
WORKDIR /src

# Everything under backend/ but the tests (.dockerignore). --locked-mode: the image is built from the
# exact package graph the committed lock files describe. The packages land in the restore's layer, not in a
# cache mount: a builder whose cache keeps layers only (the CI's) then has them without downloading them again.
# No apphost: the image starts the app with `dotnet`, and the one built here is the build platform's.
COPY global.json ./
COPY --from=restore-inputs /src/backend/ ./backend/
RUN dotnet restore backend/Respawn.Host/Respawn.Host.csproj --locked-mode
COPY backend/ ./backend/
RUN dotnet publish backend/Respawn.Host/Respawn.Host.csproj --configuration Release --output /publish --no-restore -p:UseAppHost=false

# --- Stage 4: runtime ---
FROM mcr.microsoft.com/dotnet/aspnet:11.0@sha256:529e320c926237e4e65460db697c580d8f83c0c573bb340e6846a7e8d46cb8bf

LABEL org.opencontainers.image.title="respawn"
LABEL org.opencontainers.image.description="Self-hosted game library: stats, backlog and next-game suggestions"
LABEL org.opencontainers.image.url="https://github.com/thomas-lg-lab/respawn"
LABEL org.opencontainers.image.source="https://github.com/thomas-lg-lab/respawn"
LABEL org.opencontainers.image.licenses="AGPL-3.0-or-later"

# Version injected at build time (--build-arg VERSION=1.2.3)
ARG VERSION=dev

# The root filesystem is read-only at run time: logs go straight to stdout, and the runtime's
# diagnostics, which would create a socket under /tmp, are off.
ENV APP_VERSION=$VERSION \
    ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_EnableDiagnostics=0

WORKDIR /app
COPY --from=build /publish ./
# The front, where the host serves its files from.
COPY --from=front /web/dist/app/browser ./wwwroot/

# Where the covers are kept when RESPAWN_DATA_DIR=/data: owned by the image's user, so that a volume
# created on it (docker compose, docker run -v name:/data) can be written. Nothing else is written outside /tmp.
RUN mkdir /data && chown 10001:10001 /data

# Any non-root user works: given a data directory, the app writes there and in /tmp only.
USER 10001:10001
EXPOSE 8080

# /healthz, asked over a TCP connection of bash's own: the base image has no curl or wget, and adding one
# for a probe would grow the image for no other use. It answers with no database, so it says the process
# serves, not that the database is there. An orchestrator with probes of its own (a cluster) ignores this.
# The Host it sends is the first of AllowedHosts, a wildcard made a name: with AllowedHosts set, the host
# filtering refuses any other with a 400 before /healthz runs.
# The port is ASPNETCORE_HTTP_PORTS' first, the only way the README gives to move it: ASPNETCORE_URLS, --urls or
# Kestrel's endpoints are not read.
HEALTHCHECK --interval=30s --timeout=5s --start-period=30s --retries=3 \
    CMD ["bash", "-c", "port=${ASPNETCORE_HTTP_PORTS%%[;,]*}; host=${AllowedHosts%%;*}; host=${host:-localhost}; host=${host/#\\*/health}; exec 3<>/dev/tcp/127.0.0.1/${port:-8080} && printf 'GET /healthz HTTP/1.0\\r\\nHost: %s\\r\\n\\r\\n' \"$host\" >&3 && read -r -t 4 status <&3 && [[ $status == HTTP/1.?' 200 '* ]]"]

# Exec form, so the app is PID 1 and stops cleanly on SIGTERM.
ENTRYPOINT ["dotnet", "Respawn.Host.dll"]
