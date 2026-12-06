#!/usr/bin/env bash
# Runs a built sample: natively on Linux, in the build container on macOS.
# With --wasm, runs bin/wasm/<Sample>.wasm with wasmtime (./setup.sh --wasm).
# With --dos, runs bin/dos/<Sample>.exe under FreeDOS in an emulator
# (./setup.sh --dos); --dos --window shows the DOS screen. See dos/run.sh.
# With --c64, runs bin/c64/<Sample>.prg on an emulated Commodore 64 (VICE);
# --c64 --window shows its screen, at its real speed. See c64/run.sh.
# With --cx16, runs bin/cx16/<Sample>.prg on an emulated Commander X16 (x16emu); see cx16/run.sh.
# With --pico2 or --r4, runs bin/<board>/<Sample>.elf in QEMU, on an emulated
# Cortex-M microcontroller. See arm/run.sh. --pico2 --board runs it on a real
# Raspberry Pi Pico 2 instead (arm/board.sh), and --pico2 --wokwi on Wokwi's
# simulated one (arm/wokwi.sh).
# With --win, runs bin/win/<Sample>.exe under Wine, in a container (see
# docker/wine). On Windows itself, run the .exe directly.
# With --win-arm64, runs bin/win-arm64/<Sample>.exe, on Windows on arm64 only
# (as CI's windows-arm64-native job does): arm64 Wine in Docker on Apple Silicon
# crashes in its own startup, before any program runs.
# With --mac, runs bin/mac/<Sample>, directly (it's a macOS program).
# With --ios, runs bin/ios/<Sample> in the iOS simulator (ios/run.sh).
# With --android, runs bin/android/<Sample> on an Android phone or emulator,
# through adb (android/run.sh).
# With --gpu, runs bin/gpu/<Sample>, a macOS program whose kernels run on the GPU.
# With --uefi, runs bin/uefi/<Sample>.efi in QEMU on UEFI firmware, x64 or
# arm64; --uefi --window shows the screen. See efi/run.sh.
# Usage: ./run.sh [--wasm | --dos [--window] | --c64 [--window] | --cx16 [--window [--capture]] | --pico2 | --r4 | --win | --win-arm64 | --mac | --ios | --android | --gpu | --uefi [--window]] Arena
# Standard input reaches the program on every target (on DOS, from a file or a pipe).
# Env:   BFLAT_ARCH (see env.sh): on macOS, runs a cross-compiled binary under emulation
set -euo pipefail
cd "$(dirname "$0")"
source ./env.sh

# When standard output and standard error are one file (test.sh's 2>&1), a
# program run in a container joins them there too: docker carries the two as
# separate streams, and the order of their lines between each other is lost.
joined=()
if [ /dev/stdout -ef /dev/stderr ]; then
    joined=(sh -c 'exec "$@" 2>&1' sh)
fi

# $1: the symbols the build kept for the program (bin/sym/<Sample>.map,
# bin/mac/sym/<Sample>.map, bin/win/<Sample>.map); the rest: the command. Runs it
# with the trace a failing program prints ("at +0x13cc ...", see
# Environment.FailFast) turned into method names by zero-bitcode name-trace,
# which passes every other byte on at once, as it is. Joined output (test.sh's
# 2>&1) goes through the filter as one stream, so its lines keep their order;
# on a terminal only standard error does, so the program's output stays a
# terminal and a prompt shows before its newline.
#
# The program and the filter meet at a FIFO, and run.sh waits for both: it
# exits with the program's status only once the filter has written
# everything. A signal for run.sh (test.sh's time limit, Ctrl-C) is passed
# on to the program, which then ends as if it had got it itself.
with_names() {
    local symbols=$1 fifo program filter status interrupted
    shift
    if [ ! -f "$symbols" ] || [ ! -f bin/tools/zero-bitcode/zero-bitcode.dll ] ||
        ! command -v dotnet > /dev/null || ! command -v perl > /dev/null; then
        exec "$@"
    fi
    fifo=$(mktemp -u "${TMPDIR:-/tmp}/zero-run.XXXXXX")
    mkfifo "$fifo"
    trap 'rm -f "$fifo"' EXIT
    # A script's background job reads /dev/null and ignores Ctrl-C (SIGINT),
    # which bash can't undo there: the explicit redirection keeps run.sh's
    # standard input, and perl gives the program SIGINT's default back.
    local default_int=(perl -e '$SIG{INT} = "DEFAULT"; exec @ARGV or die "$ARGV[0]: $!\n"')
    # Keep copying after Ctrl-C; if the tool cannot start, pass the bytes on.
    local ignore_int=(perl -e '$SIG{INT} = "IGNORE"; exec @ARGV or die "$ARGV[0]: $!\n"')
    if [ ${#joined[@]} -gt 0 ] && [ ! -t 1 ]; then
        { "${ignore_int[@]}" dotnet bin/tools/zero-bitcode/zero-bitcode.dll name-trace "$symbols" || "${ignore_int[@]}" cat; } < "$fifo" &
        filter=$!
        "${default_int[@]}" "$@" < /dev/stdin > "$fifo" 2>&1 &
    else
        { "${ignore_int[@]}" dotnet bin/tools/zero-bitcode/zero-bitcode.dll name-trace "$symbols" || "${ignore_int[@]}" cat; } < "$fifo" >&2 &
        filter=$!
        "${default_int[@]}" "$@" < /dev/stdin 2> "$fifo" &
    fi
    program=$!
    trap 'interrupted=1; kill -ALRM "$program" 2> /dev/null || true' ALRM
    trap 'interrupted=1; kill -TERM "$program" 2> /dev/null || true' TERM
    trap 'interrupted=1; kill -INT "$program" 2> /dev/null || true' INT
    # wait's own standard error: where bash would note a program that ended
    # by a signal ("Abort trap: 6"), which the program's caller didn't see
    # when run.sh ran it with exec.
    while :; do
        status=0
        interrupted=0
        wait "$program" 2> /dev/null || status=$?
        [ "$interrupted" = 1 ] || break
    done
    wait "$filter" || true
    exit "$status"
}

if [ "${1:-}" = --dos ]; then
    shift
    exec dos/run.sh "$@"
fi

if [ "${1:-}" = --c64 ]; then
    shift
    exec c64/run.sh "$@"
fi

if [ "${1:-}" = --cx16 ]; then
    shift
    exec cx16/run.sh "$@"
fi

if [ "${1:-}" = --pico2 ] && [ "${2:-}" = --board ]; then
    shift 2
    exec arm/board.sh "$@"
fi

if [ "${1:-}" = --pico2 ] && [ "${2:-}" = --wokwi ]; then
    shift 2
    exec arm/wokwi.sh "$@"
fi

if [ "${1:-}" = --pico2 ] || [ "${1:-}" = --r4 ]; then
    board=${1#--}
    shift
    exec arm/run.sh "$board" "$@"
fi

if [ "${1:-}" = --riscv ]; then
    shift
    exec arm/run.sh riscv "$@"
fi

if [ "${1:-}" = --uefi ]; then
    shift
    exec efi/run.sh "$@"
fi

if [ "${1:-}" = --mac ]; then
    shift
    if [ $# -lt 1 ]; then
        echo "Usage: ./run.sh --mac <Sample> [args...]" >&2
        exit 1
    fi
    name=$1
    shift
    with_names "bin/mac/sym/$name.map" "./bin/mac/$name" "$@"
fi

if [ "${1:-}" = --ios ]; then
    shift
    with_names "bin/ios/sym/${1:-}.map" ios/run.sh "$@"
fi

if [ "${1:-}" = --android ]; then
    shift
    with_names "bin/android/sym/${1:-}.map" android/run.sh "$@"
fi

if [ "${1:-}" = --gpu ]; then
    shift
    if [ $# -lt 1 ]; then
        echo "Usage: ./run.sh --gpu <Sample> [args...]" >&2
        exit 1
    fi
    name=$1
    shift
    exec "./bin/gpu/$name" "$@"
fi

if [ "${1:-}" = --win-arm64 ]; then
    shift
    if [ $# -lt 1 ]; then
        echo "Usage: ./run.sh --win-arm64 <Sample> [args...]" >&2
        exit 1
    fi
    if ! is_windows_arm64; then
        echo "Error: Windows arm64 programs run only on Windows on arm64 here (CI's windows-arm64-native job); this is $(windows_arch_seen)." >&2
        exit 1
    fi
    name=$1
    shift
    # Git Bash turns arguments that start with "/" into Windows paths when it
    # starts a Windows program; the program gets them as given.
    MSYS_NO_PATHCONV=1 MSYS2_ARG_CONV_EXCL='*' exec "./bin/win-arm64/$name.exe" "$@"
fi

if [ "${1:-}" = --win ]; then
    shift
    if [ $# -lt 1 ]; then
        echo "Usage: ./run.sh --win <Sample> [args...]" >&2
        exit 1
    fi
    ensure_win_image
    name=$1
    shift
    # LANG: Wine converts arguments and file names between UTF-16 and the
    # container's bytes in its locale; without a UTF-8 one, "é" becomes "?".
    # --init: as PID 1, wine64 would ignore the signal test.sh's time limit
    # sends (docker passes it on), and a hung program would run on.
    with_names "bin/win/$name.map" docker run --rm -i --init --platform linux/amd64 -e LANG=C.UTF-8 -v "$PWD:/w" -w /w "$WIN_IMAGE" ${joined[@]+"${joined[@]}"} wine64 "bin/win/$name.exe" "$@"
fi

wasm=0
if [ "${1:-}" = --wasm ]; then
    wasm=1
    shift
fi
if [ $# -lt 1 ]; then
    echo "Usage: ./run.sh [--wasm | --dos [--window] | --c64 [--window] | --cx16 [--window [--capture]] | --pico2 | --r4 | --win | --win-arm64 | --mac | --ios | --android | --gpu | --uefi [--window]] <Sample> [args...]" >&2
    exit 1
fi
name=$1
shift

if [ "$wasm" = 1 ]; then
    # --dir=.: the module may use files in the current directory, and only there.
    command=("$WASMTIME" run --dir=. "bin/wasm/$name.wasm" "$@")
    symbols=none
else
    command=("./bin/$name" "$@")
    symbols=bin/sym/$name.map
fi

if [ "$(uname -s)" = Darwin ]; then
    # --init: without it the program is the container's process 1, which
    # ignores the SIGABRT it sends itself, so abort() falls back to a trap
    # instruction; under x64 emulation that hangs instead of ending the run.
    # A binary cross-compiled with BFLAT_ARCH runs in a plain container of that
    # architecture, emulated by Docker. (WASM modules run on the host's tools.)
    if [ "$wasm" = 0 ] && [ "$BFLAT_ARCH" != "$HOST_ARCH" ]; then
        case "$BFLAT_ARCH" in
            x64)   platform=linux/amd64 ;;
            arm64) platform=linux/arm64 ;;
        esac
        with_names "$symbols" docker run --rm -i --init --platform "$platform" -v "$PWD:/w" -w /w ubuntu:22.04 ${joined[@]+"${joined[@]}"} "${command[@]}"
    fi
    ensure_image
    with_names "$symbols" docker run --rm -i --init --platform "$DOCKER_PLATFORM" -v "$PWD:/w" -w /w "$IMAGE" ${joined[@]+"${joined[@]}"} "${command[@]}"
fi
with_names "$symbols" "${command[@]}"
