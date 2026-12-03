# Build/run environment for macOS hosts (bflat is a Linux program).
# build.sh mounts the repo at /w and the bflat layout at /bflat. The image is
# built for the Mac's own architecture, so it runs natively on Apple Silicon.
#
# Ubuntu 22.04 because the linker bundled with bflat 10.0.0-rc.1 needs
# libtinfo.so.5, which Ubuntu 24.04 no longer ships. binutils provides strip;
# the two cross binutils provide an assembler for each target architecture
# (zerocore/native/*.S), whichever one the container itself runs on. The .NET
# SDK is for fsc: lib/ references F# code (fsharp/trust/), which
# fsharp/build-core.sh compiles before lib/ (invariant globalization, so no
# libicu).
#
# After changing this file, bump the image tag in env.sh so existing images
# get rebuilt.
FROM ubuntu:22.04
RUN apt-get update \
 && apt-get install -y --no-install-recommends libtinfo5 binutils \
    binutils-aarch64-linux-gnu binutils-x86-64-linux-gnu \
    ca-certificates curl libc6 libgcc-s1 libstdc++6 zlib1g \
 && curl -sSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh \
 && bash /tmp/dotnet-install.sh --channel 10.0 --install-dir /usr/share/dotnet \
 && ln -s /usr/share/dotnet/dotnet /usr/bin/dotnet \
 && rm -rf /tmp/dotnet-install.sh /var/lib/apt/lists/*
ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
