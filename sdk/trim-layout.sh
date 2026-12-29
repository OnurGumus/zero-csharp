#!/usr/bin/env bash
# Copies the part of a bflat layout that zero-mode builds use: about 80 of its
# files, about 130 MB of it. The ZeroCSharp.Bflat packages carry the result.
#
# Which files: the ones bflat opens while it builds, found by tracing real
# builds (strace) in a container, for every target the SDK supports. Then
# bflat and its linker are stripped of debug information.
#
# Usage:  sdk/trim-layout.sh <layout> <out>
#         <layout>  a full layout, e.g. ../bflat/layouts/linux-glibc-x64
#         <out>     where to put the trimmed copy (replaced)
# Needs Docker, and the SDK payload (./build.sh --sdk-payload
# sdk/ZeroCSharp.Sdk/payload), whose libraries and objects the builds use.
set -euo pipefail
cd "$(dirname "$0")/.."

layout=$(cd "${1:?layout}" && pwd)
out=${2:?out}
payload=sdk/ZeroCSharp.Sdk/payload
if [ ! -f "$payload/ref/BflatLib.dll" ]; then
    echo "Error: no SDK payload in $payload. Run ./build.sh --sdk-payload $payload" >&2
    exit 1
fi
case "$(file -b "$layout/bflat")" in
    *x86-64*)  arch=x64;   platform=linux/amd64 ;;
    *aarch64*) arch=arm64; platform=linux/arm64 ;;
    *) echo "Error: $layout/bflat isn't a Linux x64 or arm64 program." >&2; exit 1 ;;
esac

rm -rf "$out"
mkdir -p "$out"
out=$(cd "$out" && pwd)

# The build image (env.sh) of the layout's architecture, since its own bflat
# runs; strace is added for the trace.
source ./env.sh
if [ "$arch" != "$HOST_ARCH" ]; then
    hosts="linux-$HOST_ARCH"
    [ "$(uname -s)" = Darwin ] && hosts="$hosts osx-arm64"
    echo "Note: trimming an $arch layout on an $HOST_ARCH machine runs bflat emulated, which can" >&2
    echo "      take an hour. To pack and test only this machine's hosts, set" >&2
    echo "      ZERO_HOSTS=\"$hosts\" (sdk/pack.sh, sdk/test/run.sh)." >&2
fi
ensure_image "$arch"
docker run --rm --platform "$platform" -v "$PWD:/w" -v "$layout:/bflat:ro" -v "$out:/out" -w /w "$BUILD_IMAGE-$arch" bash -c '
set -euo pipefail
(apt-get update -qq && apt-get install -y -qq strace) > /dev/null 2>&1
P='"$payload"'
F="--stdlib:none --langversion preview --compiler-feature updated-memory-safety-rules --no-reflection -i libc -i libm.so.6"
R="-r $P/ref/BflatLib.dll"
win() { local d=$P/native/win-$1; echo "--os windows --arch $1 --ldflags /entry:zero_start --ldflags $d/start.obj --ldflags $d/runtime.obj --ldflags $d/zerocore.obj"; }
uefi() { local d=$P/native/uefi-$1; echo "--os uefi --arch $1 --ldflags $d/start.obj --ldflags $d/runtime.obj --ldflags $d/machine.obj --ldflags $d/stack.obj --ldflags $d/zerocore.obj --ldflags $d/libm.lib"; }
n=0
trace() {
    n=$((n + 1))
    # As in Sdk.targets: the core library of Windows and UEFI is another one.
    local core=$P/ref
    case "$*" in "--os "* | *" --os "*) core=$P/native/llp64 ;; esac
    strace -f -qq -e trace=openat,execve -o /tmp/trace.$n /bflat/bflat build "$@" $R -r $core/System.Private.CoreLib.dll $F -o /tmp/out.$n > /tmp/log.$n 2>&1 \
        || { echo "A traced build failed: bflat build $*" >&2; cat /tmp/log.$n >&2; exit 1; }
}
for s in Minimal Strings Threads; do
    trace samples/$s.cs --arch arm64 --ldflags $P/native/linux-arm64/zerocore.o --ldflags "-z max-page-size=4096" --ldflags "-z nostart-stop-gc"
    trace samples/$s.cs --arch x64 --ldflags $P/native/linux-x64/zerocore.o --ldflags "-z nostart-stop-gc"
    trace samples/$s.cs $(win x64)
    trace samples/$s.cs $(win arm64)
done
# Android: Bionic from the layout (lib/linux/arm64/bionic) instead of glibc.
for s in Minimal Strings Threads; do
    trace samples/$s.cs --arch arm64 --libc bionic --ldflags $P/native/android-arm64/zerocore.o --ldflags $P/native/android-arm64/runtime.o --ldflags "-z max-page-size=16384" --ldflags "-z nostart-stop-gc"
done
trace samples/Minimal.cs --arch arm64 -m dotprod --ldflags $P/native/linux-arm64/zerocore.o --ldflags "-z nostart-stop-gc"
trace samples/Minimal.cs --arch x64 -m x86-64-v3 --ldflags $P/native/linux-x64/zerocore.o --ldflags "-z nostart-stop-gc"
trace samples/Minimal.cs --arch x64 -Os --ldflags $P/native/linux-x64/zerocore.o --ldflags "-z nostart-stop-gc"
for a in x64 arm64; do
    trace samples/Strings.cs $(uefi $a)
done
trace samples/Minimal.cs $(uefi x64) -m x86-64-v3
# Every layout file opened, plus the license notices.
cat /tmp/trace.* | grep -v ENOENT | grep -o "\"/bflat/[^\"]*\"" | tr -d "\"" | sed "s|^/bflat/||" | sort -u > /tmp/opened
cd /bflat
# bflat --os uefi refuses to run without lib/uefi/<arch>, though zero-mode
# builds open nothing in it; one file keeps each folder in the package.
{ cat /tmp/opened; ls | grep -iE "license|notice"; ls lib/uefi/*/zerolib.dll; } | sort -u | while read -r f; do
    [ -f "$f" ] && echo "$f"
done > /tmp/files
tar cf - -T /tmp/files | tar xf - -C /out
# No debug information: bflat and lld are most of the size.
for f in bflat bin/lld; do
    [ -f "/out/$f" ] && /bflat/bin/llvm-objcopy --strip-all "/out/$f"
done
echo "$(wc -l < /tmp/files) files, $(du -sh /out | cut -f1)"
'
