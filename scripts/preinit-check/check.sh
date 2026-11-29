#!/usr/bin/env bash
# Static constructors in lib/ and zerocore that ILC couldn't run while
# compiling, so they run when a program first uses the type: each must be
# listed in allowed.txt, with the reason. A new one fails the check, and so
# does a line in allowed.txt that no sample shows any more.
#
# ILC runs a static constructor while compiling when it can, and stores the
# statics it filled in as data: no code at startup and no heap. When it
# can't, it says why only with bflat --verbose; build.sh logs those lines
# for lib/ and zerocore with ZERO_PREINIT_LOG (see preinit_log there).
#
# Usage:  scripts/preinit-check/check.sh [log]
#         without a log, builds every native sample to make one (bin/preinit.log)
# The stale-line check needs every sample: CI's log comes from ./test.sh, which
# builds them all.
set -euo pipefail
cd "$(dirname "$0")/../.."

log=${1:-}
if [ -z "$log" ]; then
    log=bin/preinit.log
    mkdir -p bin
    rm -f "$log"
    ZERO_PREINIT_LOG=$log ./build.sh > /dev/null
fi
[ -f "$log" ] || { echo "no log at $log: build with ZERO_PREINIT_LOG=$log"; exit 1; }
allowed=scripts/preinit-check/allowed.txt

# "Sample: Could not preinitialize '[Asm]Type<inst>': why" -> "Type" (a generic
# type once, whatever its instantiations).
types() {
    sed -n "s/^[^:]*: Could not preinitialize '\[[^]]*\]\([^'<]*\).*/\1/p" "$log" | sort -u
}

status=0
listed=$(sed -e 's/#.*//' -e 's/[[:space:]]*$//' -e '/^$/d' "$allowed" | sort -u)
while IFS= read -r type; do
    [ -n "$type" ] || continue
    if ! grep -qxF "$type" <<< "$listed"; then
        echo "NEW  $type: its static constructor runs at startup. ILC said:"
        grep -F "'[" "$log" | grep -F "]$type" | sed 's/^\([^:]*\): Could not preinitialize [^:]*: /     \1: /' | sort -u | head -3
        status=1
    fi
done <<< "$(types)"
found=$(types)
while IFS= read -r type; do
    [ -n "$type" ] || continue
    if ! grep -qxF "$type" <<< "$found"; then
        echo "STALE $type: listed in $allowed, but no sample shows it; remove the line"
        status=1
    fi
done <<< "$listed"
if [ "$status" = 0 ]; then
    echo "ok   $(wc -l <<< "$found" | tr -d ' ') static constructors in lib/ and zerocore run at startup, all listed in $allowed"
else
    echo
    echo "Make the type's statics something ILC can work out (lib/Comptime.cs says"
    echo "what stops it), or list it in $allowed with the reason."
fi
exit "$status"
