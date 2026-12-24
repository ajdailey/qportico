# Build image for QPortico: the .NET SDK, git, Xvfb and the X11 libraries
# Avalonia loads. compose.yaml mounts the working tree at run time; nothing
# from it is baked in.

# Pinned by multi-platform index digest. The version matches global.json.
FROM mcr.microsoft.com/dotnet/sdk:10.0.405-noble@sha256:20ea3ff66cb468380b277c332b64cf816a385e44179a11f43fbd9385de4b0f60

# xvfb, xauth: xvfb-run. x11-utils: xwininfo in check-bundle.sh. The lib
# packages: Avalonia's X11 backend and Skia's font lookup.
RUN apt-get update \
 && apt-get install -y --no-install-recommends \
      git xvfb xauth x11-utils libx11-6 libice6 libsm6 libxi6 libxcursor1 libxext6 \
      libxrandr2 libfontconfig1 fonts-dejavu-core \
 && rm -rf /var/lib/apt/lists/*

# World-writable so the container can run as the caller's uid.
ENV HOME=/opt/qportico \
    NUGET_PACKAGES=/opt/qportico/.nuget/packages \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1

RUN mkdir -p /opt/qportico/.nuget/packages && chmod -R a+rwX /opt/qportico

WORKDIR /work
