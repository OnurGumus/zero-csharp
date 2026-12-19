#!/usr/bin/env bash
# Package the static Linux runtimes on Linux or macOS. No compiler or
# download needed when building a program with the resulting SDK.
set -euo pipefail
cd "$(dirname "$0")/.."
native=$1
clang=$2
cache=tools/musl
mkdir -p "$cache"
fetch() {
    local path=$1 hash=$2 file=$cache/${1##*/}
    if [ ! -f "$file" ]; then
        curl -fLsS --retry 3 "https://deb.debian.org/debian/pool/main/$path" -o "$file.tmp"
        mv "$file.tmp" "$file"
    fi
    echo "$hash  $file" | shasum -a 256 -c -
    # ar and tar work on both hosts, without dpkg.
    ar -p "$file" data.tar.xz > "$cache/data.tar.xz"
}

build() {
    local dest=$native/linux-musl-$1 arch=$2 cpu=$3
    local libc=./usr/lib/$cpu-linux-musl rt=./usr/lib/llvm-19/lib/clang/19/lib/linux
    mkdir -p "$dest"
    cp "$native/linux-$1/zerocore.o" "$dest/"
    "$clang" -target "$cpu-linux-musl" -ffreestanding -fno-stack-protector -Os \
        -ffunction-sections -c musl/runtime.c -o "$dest/runtime.o"

    fetch "m/musl/musl-dev_1.2.5-3.1~deb13u1_$arch.deb" "$4"
    tar -xJf "$cache/data.tar.xz" -C "$dest" --strip-components=4 \
        "$libc/crt1.o" "$libc/crti.o" "$libc/crtn.o" "$libc/libc.a"
    fetch "l/llvm-toolchain-19/libclang-rt-19-dev_19.1.7-3+b1_$arch.deb" "$5"
    tar -xJf "$cache/data.tar.xz" -C "$dest" --strip-components=9 \
        "$rt/clang_rt.crtbegin-$cpu.o" "$rt/clang_rt.crtend-$cpu.o" "$rt/libclang_rt.builtins-$cpu.a"
    mv "$dest/clang_rt.crtbegin-$cpu.o" "$dest/crtbegin.o"
    mv "$dest/clang_rt.crtend-$cpu.o" "$dest/crtend.o"
    mv "$dest/libclang_rt.builtins-$cpu.a" "$dest/builtins.a"
}
build x64 amd64 x86_64 \
    a3f7d47e452129bb65aae201d6c115abf4d5d3efb136b38b7c6b4fa03ec065e9 \
    0c03a0a8fa37228e2de6c36d02ff0806643885c515a8137d1bcd22e248497cd6
build arm64 arm64 aarch64 \
    384ea029e3694baac696d3993d93246f9a4b3741c493697e1ceb7256d8820748 \
    fbf03af1959c43c92d990fe48a6bee9ac9f946b96641e84e693ede5ef9698f77
