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
# The Android app, which PipFlick gives to phones: https://github.com/Greencz/pipflick-android/releases
# The folder first: ADD would make it with the rights of a file, and only root could look into it
RUN mkdir /jellyfin/phone-app
ARG PHONE_APP=https://github.com/Greencz/pipflick-android/releases/download/v1.13.0
ADD --chmod=644 --checksum=sha256:200dd1d26a47bdf932cde51b4979771182bdaaec71181288646003243fed771a $PHONE_APP/PipFlick.apk /jellyfin/phone-app/PipFlick.apk
ADD --chmod=644 --checksum=sha256:33c075df485275e961c32dc20d88d2815d69ee0e231dadbea2ab45bf080333c5 $PHONE_APP/app.json /jellyfin/phone-app/app.json
