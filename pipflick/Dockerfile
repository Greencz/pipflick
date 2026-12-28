# PipFlick: this server and its web app on top of the official Jellyfin image, which brings ffmpeg and the graphics drivers.
# Build from the root of the server repository, with the web repository as a second context:
#   docker build -f pipflick/Dockerfile --build-context web-source=../web -t pipflick .
FROM node:24-bookworm AS web
WORKDIR /web
COPY --from=web-source package.json package-lock.json ./
RUN npm ci --ignore-scripts --no-audit --no-fund
COPY --from=web-source . .
RUN npm run build:production

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS server
ARG TARGETARCH
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1
WORKDIR /src
COPY . .
RUN dotnet publish Jellyfin.Server -c Release -o /out --self-contained -r "linux-$([ "$TARGETARCH" = arm64 ] && echo arm64 || echo x64)" -p:DebugSymbols=false -p:DebugType=none

FROM jellyfin/jellyfin:12.4
LABEL org.opencontainers.image.title="PipFlick" org.opencontainers.image.source="https://github.com/Greencz/pipflick" org.opencontainers.image.licenses="GPL-2.0-only"
RUN rm -rf /jellyfin
COPY --from=server /out /jellyfin
COPY --from=web /web/dist /jellyfin/jellyfin-web
