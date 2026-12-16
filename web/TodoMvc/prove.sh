#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../.."

# Build the production sources as IL in an isolated configuration.
# Neither the native executable nor the page ships CONTRACTS_FULL.
prove_project() (
    project="$PWD/web/TodoMvc/$1"
    widths=$2
    shift 2
    ref=$(dotnet build "$project.csproj" -c Proof -t:Build -v:q \
        -p:OutputType=Library -p:Optimize=true -p:DefineConstants=CONTRACTS_FULL \
        -getProperty:ZeroRefDir) || { echo "$ref" >&2; exit 1; }
    bin="$(dirname "$project")/bin/Proof/zero03"
    refs=(--corelib "$ref/System.Private.CoreLib.dll" --ref "$ref/BflatLib.dll")
    for library in Pipelines "$@"; do
        refs+=(--ref "$bin/ZeroCSharp.$library.dll")
    done
    cd scripts/prove
    PROVE_WIDTHS="$widths" dotnet tool run dotnet-prove -- --no-neighbours \
        "${refs[@]}" "$bin/${project##*/}.dll"
)

case ${1:-} in
    ''|--client|--server) ;;
    *) echo "Usage: $0 [--client|--server]" >&2; exit 2 ;;
esac
dotnet tool restore --tool-manifest scripts/prove/.config/dotnet-tools.json
if [[ ${1:-} != --server ]]; then prove_project Client/TodoMvc 32 Http; fi
if [[ ${1:-} != --client ]]; then prove_project Server 32,64 HttpServer Data Data.Sqlite; fi
if [[ $# -gt 0 ]]; then exit 0; fi

export PROVE_VARIANTS=${PROVE_VARIANTS:-"host wasm"}
for spec in TodoTitle TodoAdd TodoRename TodoDelete TodoToggle TodoToggleAll \
            TodoClearCompleted TodoRejected TodoProjection TodoFilterPartition; do
    scripts/prove/check.sh "$spec"
done
