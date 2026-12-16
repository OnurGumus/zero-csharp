#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"

if [[ ${1:-} == --reference || ${1:-} == --test ]]; then
    dotnet build Reference -c Release
    if [[ $1 == --reference ]]; then
        dotnet build Client -c Release
        exec dotnet Reference/bin/Release/net11.0/Reference.dll "${2:-5080}"
    fi
fi

dotnet build Server.csproj -c Release
if [[ ${1:-} == --test ]]; then
    # VS Code requests compiler arguments before any Debug DLL exists.
    for project in Client/TodoMvc.csproj Server.csproj Reference/Reference.csproj; do
        dotnet msbuild "$project" -t:Compile -p:DesignTimeBuild=true \
            -p:SkipCompilerExecution=true -p:ProvideCommandLineArgs=true -v:q
    done
    if [[ -z ${CHROMIUM:-} ]]; then
        node_modules/.bin/playwright install chromium --only-shell
    fi
    exec npm test
fi
exec bin/Release/zero03/Server "${1:-5080}"
