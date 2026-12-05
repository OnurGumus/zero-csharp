#!/usr/bin/env bash
# Runs bin/<board>/<Sample>.elf (./build.sh --pico2, --r4 or --riscv) in QEMU, on the
# Cortex-M board that stands in for the real one (see env.sh). The program's
# output, standard input, arguments, files and exit code all go through
# semihosting: QEMU does them on this machine, so it runs like a command.
#
# Usage: arm/run.sh <board> <Sample> [args...]
# Env:   ARM_TIMEOUT  seconds before the run is stopped (default 60), so that
#                     a program stuck in a loop ends a test run with a failure
set -euo pipefail
cd "$(dirname "$0")/.."
source ./env.sh

if [ $# -lt 2 ]; then
    echo "Usage: ./run.sh --pico2|--r4|--riscv <Sample> [args...]" >&2
    exit 1
fi
board=$1
name=$2
shift 2
program=bin/$board/$name.elf
# RISC-V (./build.sh --riscv) runs the same way, on QEMU's empty machine
# (see env.sh), which has no -kernel: the generic loader loads the program
# and starts the processor at its entry point.
if [ "$board" = riscv ]; then
    emulator=qemu-system-riscv32
    machine=("${RISCV_MACHINE[@]}")
    load=(-device "loader,file=$program,cpu-num=0")
    package=qemu-system-misc
else
    arm_board "$board"
    emulator=qemu-system-arm
    machine=(-M "$ARM_MACHINE")
    load=(-kernel "$program")
    package=qemu-system-arm
fi

if [ ! -f "$program" ]; then
    echo "No $program: run ./build.sh --$board $name" >&2
    exit 1
fi
if ! command -v "$emulator" >/dev/null 2>&1; then
    echo "Error: no $emulator. macOS: brew install qemu. Ubuntu: apt install $package" >&2
    exit 1
fi

# QEMU hands the program its command line as one string, which the program's
# startup splits at spaces. So each argument goes with %XX for '%', a space, a
# tab and a line break (arm/runtime.c decodes them), and with a comma written
# twice, as QEMU's option syntax wants. An empty argument is %00: written as
# nothing, the split would lose it.
encode() {
    if [ -z "$1" ]; then
        printf '%%00'
        return
    fi
    local text=${1//%/%25}
    text=${text// /%20}
    text=${text//$'\t'/%09}
    text=${text//$'\n'/%0A}
    printf '%s' "${text//,/,,}"
}

config=enable=on,target=native,arg=$(encode "$name")
qemu=("$emulator" "${machine[@]}" -nographic -serial none -monitor none)
# ARM_QEMU_OPTIONS: more options for QEMU, split at spaces. test.sh passes
# "-accel tcg,one-insn-per-tb=on", which lets an interrupt in between any two
# instructions, as on a real chip (QEMU otherwise takes them only between
# blocks of instructions).
# shellcheck disable=SC2206
qemu+=(${ARM_QEMU_OPTIONS:-})

# Standard input. A terminal is the host's console, a character at a time.
# Anything else (a file, a pipe, /dev/null) is saved to a file that the
# program reads instead, because the console can't say the input ended.
input=
if [ -t 0 ]; then
    qemu+=(-chardev stdio,id=console)
    config+=,chardev=console
else
    input=$(mktemp)
    trap 'rm -f "$input"' EXIT
    cat > "$input"
    config+=,arg=$(encode "--zero-stdin=$input")
fi
for argument in "$@"; do
    config+=,arg=$(encode "$argument")
done

# -nographic -serial none -monitor none: no window, and QEMU's standard
# output is the program's alone. A program that crashes ends in picolibc's
# fault handler, which prints the registers and exits with 1.
timeout=${ARM_TIMEOUT:-60}
status=0
if command -v timeout >/dev/null 2>&1; then
    timeout "$timeout" "${qemu[@]}" -semihosting-config "$config" "${load[@]}" || status=$?
else
    "${qemu[@]}" -semihosting-config "$config" "${load[@]}" || status=$?
fi
if [ "$status" = 124 ]; then
    echo "arm/run.sh: stopped after $timeout seconds" >&2
fi
exit "$status"
