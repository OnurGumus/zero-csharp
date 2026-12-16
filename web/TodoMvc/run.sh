#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
assets=$PWD
if [[ ${1:-} == --fsharp && -d FSharp ]]; then cd FSharp; shift; fi
ext=cs
if [[ -f Server.fsproj ]]; then ext=fs; fi

if [[ ${1:-} == --reference || ${1:-} == --test ]]; then
    dotnet build Reference -c Release
    if [[ $1 == --reference ]]; then
        dotnet build Client -c Release
        exec dotnet Reference/bin/Release/net11.0/Reference.dll "${2:-5080}"
    fi
fi

dotnet build "Server.${ext}proj" -c Release
if [[ ${1:-} == --test ]]; then
    # VS Code requests compiler arguments before any Debug DLL exists.
    for project in "Client/TodoMvc.${ext}proj" "Server.${ext}proj" "Reference/Reference.${ext}proj"; do
        dotnet msbuild "$project" -t:Compile -p:DesignTimeBuild=true \
            -p:SkipCompilerExecution=true -p:ProvideCommandLineArgs=true -v:q
    done
    if [[ -z ${CHROMIUM:-} ]]; then
        "$assets/node_modules/.bin/playwright" install chromium --only-shell
    fi
    exec node "$assets/test.mjs"
fi
exec bin/Release/zero03/Server "${1:-5080}"
