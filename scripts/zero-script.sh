#!/usr/bin/env bash
# Run one program from stdin. Only the explicit --native choice skips Wasmtime.
set -euo pipefail

if [ "$#" -gt 1 ]; then
    echo 'Choose one execution mode.' >&2
    exit 2
fi
case "${1:---sandbox}" in
    --native)
        cd "$(dirname "$0")/.."
        if [ "$(uname -s)" = Darwin ]; then
            exec ./run.sh --mac ScriptDemo --eval
        fi
        exec ./run.sh ScriptDemo --eval ;;
    --sandbox) ;;
    *) echo 'usage: scripts/zero-script.sh [--sandbox | --native] < program' >&2; exit 2 ;;
esac

# The installed CLI owns the module and the Wasmtime limits.
exec zeroscript run - --sandbox
