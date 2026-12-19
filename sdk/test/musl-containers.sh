#!/usr/bin/env bash
# After sdk/test/run.sh musl. Run both languages in a distribution with
# musl, then in an image containing only the programs.
set -euo pipefail
cd "$(dirname "$0")/../.."
arch=${1:?x64 or arm64}
case "$arch" in
    x64) platform=linux/amd64 ;;
    arm64) platform=linux/arm64 ;;
    *) exit 2 ;;
esac
tfm=$(sed -n 's|.*<ZeroFramework>\(.*\)</ZeroFramework>.*|\1|p' sdk/version.props)
dir=$PWD/sdk/test/work/musl-containers-$arch
mkdir -p "$dir"
for config in Debug Release; do
    out=bin/$config/$tfm/linux-musl-$arch
    cp "sdk/test/work/musl/$out/native" "$dir/csharp-$config"
    cp "sdk/test/work/musl-fs/$out/fstoplevel" "$dir/fsharp-$config"
done
# A scratch image with no shell, loader or C library.
image=$(docker build -q --platform "$platform" -f - "$dir" <<'DOCKER'
FROM scratch
COPY csharp-* fsharp-* /
DOCKER
)
for config in Debug Release; do
    for language in csharp fsharp; do
        app=$language-$config
        expected=hi
        if [ "$language" = fsharp ]; then expected='Hello, top-level F#!'; fi
        echo "Testing $app on linux-musl-$arch in Alpine and scratch"
        output=$(docker run --rm --platform "$platform" -v "$dir:/apps:ro" alpine:3.21 "/apps/$app")
        test "$output" = "$expected"
        output=$(docker run --rm --platform "$platform" "$image" "/$app")
        test "$output" = "$expected"
    done
done
