#!/usr/bin/env bash
# Runs bin/pico2/board/<Sample> (./build.sh --pico2) on a real Raspberry Pi
# Pico 2, then prints what it writes to its console until it ends, and exits
# with its exit code.
#
# The arguments after <Sample> go into a copy of the program before it is
# installed (arm/board-args.sh), as a board has no command line.
#
# Installing the program, the first way that works:
#   1. A Pico 2 in BOOTSEL mode (held BOOTSEL while plugging it in), which
#      shows up as a drive named RP2350: the .uf2 file is copied to it.
#   2. A Raspberry Pi Debug Probe (or another CMSIS-DAP probe) wired to the
#      Pico 2's debug pins, and OpenOCD with RP2350 support: the .elf file
#      is written to flash over it.
#
# The console is UART0 on GP0 (TX) and GP1 (RX) at 115200 baud: the Debug
# Probe's UART port, or any 3.3 V USB-serial adapter. Its device is
# PICO_SERIAL, or the first /dev/cu.usbmodem* (macOS) or /dev/ttyACM*
# (Linux). For typing to a program (Quiz), use a terminal program instead:
# screen /dev/cu.usbmodem... 115200, or picocom -b 115200 /dev/ttyACM0.
#
# Usage: arm/board.sh <Sample> [arguments...]
set -euo pipefail
cd "$(dirname "$0")/.."
source arm/board-args.sh
# What the board sends is bytes, not always text in the locale's encoding
# (a restart starts with noise): tr and sed take them as they come.
export LC_ALL=C

if [ $# -lt 1 ]; then
    echo "Usage: ./run.sh --pico2 --board <Sample> [arguments...]" >&2
    exit 1
fi
name=$1
shift
if [ ! -f "bin/pico2/board/$name.uf2" ]; then
    echo "No bin/pico2/board/$name.uf2: run ./build.sh --pico2 $name" >&2
    exit 1
fi
copies=$(mktemp -d)
cleanup() { rm -rf "$copies"; }
trap cleanup EXIT
elf=$copies/$name.elf
uf2=$copies/$name.uf2
with_arguments "bin/pico2/board/$name.elf" "$elf" "$@"
with_arguments "bin/pico2/board/$name.uf2" "$uf2" "$@"

find_serial() {
    local device
    if [ -n "${PICO_SERIAL:-}" ]; then
        echo "$PICO_SERIAL"
        return 0
    fi
    for device in /dev/cu.usbmodem* /dev/ttyACM*; do
        if [ -e "$device" ]; then
            echo "$device"
            return 0
        fi
    done
    return 1
}

# Start listening before the program starts, so nothing it prints is lost.
# stty sets the port up through the same open that reads it, so nothing can
# put it back to its old speed in between (exec: $listener is cat itself).
# Checked before installing: a port this user can't open stops the script
# here, not after the program has run unseen.
serial=
if serial=$(find_serial); then
    if [ ! -r "$serial" ] || [ ! -w "$serial" ]; then
        echo "Can't open $serial for its console (on Linux: are you in the dialout group?)" >&2
        exit 1
    fi
    output=$copies/console
    ready=$copies/ready
    : > "$output"
    # $ready appears once the port is open and set up: a live listener alone
    # could still be waiting in open() (a FIFO, a port that never answers).
    (stty 115200 raw -echo && : > "$ready" && exec cat) < "$serial" >> "$output" &
    listener=$!
    disown "$listener" # no "Terminated" line when it is stopped at the end
    cleanup() { kill "$listener" 2>/dev/null || true; rm -rf "$copies"; }
    tick=0
    while [ ! -e "$ready" ] && [ $tick -lt 20 ] && kill -0 "$listener" 2>/dev/null; do
        sleep 0.1
        tick=$((tick + 1))
    done
    if [ ! -e "$ready" ]; then
        if kill -0 "$listener" 2>/dev/null; then
            echo "Can't open $serial for its console (no answer in 2 seconds)" >&2
        else
            echo "Can't read $serial for its console (stty failed on it)" >&2
        fi
        exit 1
    fi
fi

drive=
for candidate in /Volumes/RP2350 "/media/${USER:-}/RP2350" "/run/media/${USER:-}/RP2350"; do
    if [ -d "$candidate" ]; then
        drive=$candidate
        break
    fi
done
if [ -n "$drive" ]; then
    echo "Copying $name.uf2 to $drive..." >&2
    cp "$uf2" "$drive/"
elif command -v openocd >/dev/null 2>&1; then
    echo "Writing $name.elf to flash with OpenOCD..." >&2
    # Not program's own "reset": OpenOCD resets each core in turn, and core
    # 1's reset (SYSRESETREQ from core 1 resets only core 1 on the RP2350)
    # came after the new program had started it, sending it back to the boot
    # ROM. So both cores are let go of (DHCSR without C_DEBUGEN), then core 0
    # restarts the whole chip once (AIRCR SYSRESETREQ).
    openocd -f interface/cmsis-dap.cfg -f target/rp2350.cfg -c "adapter speed 5000" \
        -c "program $elf verify" \
        -c "targets rp2350.cm1" -c "mww 0xE000EDF0 0xA05F0000" \
        -c "targets rp2350.cm0" -c "mww 0xE000EDF0 0xA05F0000" -c "mww 0xE000ED0C 0x05FA0004" \
        -c "shutdown" >&2
else
    echo "No Pico 2 to install on: hold BOOTSEL while plugging it in (it shows up as a drive" >&2
    echo "named RP2350), or connect a Debug Probe and install a current OpenOCD (brew install --HEAD open-ocd)." >&2
    exit 1
fi

if [ -z "$serial" ]; then
    echo "Installed. No serial port found for its console (set PICO_SERIAL to one)." >&2
    exit 0
fi

# Print what arrives until the "--- exit code N ---" line rp2350.c ends with.
timeout=${ARM_TIMEOUT:-60}
shown=0
for ((tick = 0; tick < timeout * 10; tick++)); do
    sleep 0.1
    size=$(wc -c < "$output")
    if [ "$size" -gt "$shown" ]; then
        tail -c +$((shown + 1)) "$output" | head -c $((size - shown)) | tr -d '\r\000'
        shown=$size
    fi
    if code=$(tr -d '\r\000' < "$output" | sed -n 's/^--- exit code \(-\{0,1\}[0-9]*\) ---$/\1/p' | head -1) && [ -n "$code" ]; then
        exit "$code"
    fi
done
echo "arm/board.sh: no exit after $timeout seconds" >&2
exit 124
