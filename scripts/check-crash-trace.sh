#!/usr/bin/env bash
# Checks a crash trace on Windows itself (CI's windows-native and
# windows-arm64-native jobs), where test.sh's check can't run: the programs
# were built elsewhere, with their link maps beside them.
#
# Usage: scripts/check-crash-trace.sh <dir>   (bin/win or bin/win-arm64)
#
# Runs <dir>/Guards.exe throw, names its trace with <dir>/Guards.map through
# zero-bitcode name-trace, and fails unless the trace names Throw and Main, as
# test.sh checks under Wine and on the other targets.
set -u
dir=$1
tool=bin/tools/zero-bitcode/zero-bitcode.dll
[ -f "$tool" ] || { echo "FAIL crash trace: no $tool" >&2; exit 1; }
[ -f "$dir/Guards.map" ] || { echo "FAIL crash trace: no $dir/Guards.map" >&2; exit 1; }

status=0
out=$(timeout 120 "./$dir/Guards.exe" throw < /dev/null 2>&1) || status=$?
named=$(printf '%s\n' "${out//$'\r'/}" | dotnet "$tool" name-trace "$dir/Guards.map") || exit 1
echo "$named" | sed 's/^/       /'
if [ "$status" = 0 ] || [ "$status" = 124 ]; then
    echo "FAIL crash trace: Guards throw ended with $status"
    exit 1
fi
if [[ "$named" != *"at Guards_GuardsSample_Program__Throw +0x"* ]] ||
   [[ "$named" != *"at Guards_GuardsSample_Program__Main +0x"* ]]; then
    echo "FAIL crash trace: Guards throw's trace doesn't name Throw and Main"
    exit 1
fi
echo "ok   Guards throw names Throw and Main in its trace"
