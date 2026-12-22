#!/usr/bin/env bash
# libzerocompat: the native half of dotnet/ZeroCompat on macOS (see compat-mac.c).
# Windows' (compat-win.c) needs bflat's linker and import libraries:
# ./build.sh --dotnet-compat makes it, on Linux or a Mac, and here it's only looked for.
set -euo pipefail
cd "$(dirname "$0")"
mkdir -p ../out
case "$(uname)" in
    Darwin) clang -O2 -dynamiclib -arch arm64 -arch x86_64 compat-mac.c ../../mac/runtime.c -o ../out/libzerocompat.dylib ;;
    Linux) ;; # nothing to build: Linux has glibc itself (see NativeResolver in ../ZeroCompat/Shims.cs)
    MINGW* | MSYS* | CYGWIN*)
        for arch in x64 arm64; do
            [ -f "../out/win-$arch/libzerocompat.dll" ] && continue
            echo "dotnet/native: no dotnet/out/win-$arch/libzerocompat.dll: run ./build.sh --dotnet-compat on Linux or a Mac and copy dotnet/out/win-* here" >&2
            exit 1
        done ;;
    *) echo "dotnet/native: Linux, macOS and Windows only" >&2; exit 1 ;;
esac
