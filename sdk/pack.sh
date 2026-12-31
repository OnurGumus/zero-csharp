#!/usr/bin/env bash
# Packs the Zero C# packages into sdk/feed/:
#   ZeroCSharp.Check             dotnet zero check and the bundled zero-csharp skill
#   ZeroCSharp.Sdk               the MSBuild SDK and its payload (./build.sh --sdk-payload)
#   ZeroCSharp.Dotnet(.Net)      lib/ built for .NET, for F# on ZeroTarget=dotnet (needs the .NET SDK 11)
#   ZeroCSharp.Bflat.<rid>       bflat for each host, trimmed (sdk/trim-layout.sh, and for
#                                Windows sdk/trim-windows-layout.sh from the linux-x64 one)
#   ZeroCSharp.Stories260K       the Llama sample's model, as a zero library
#   ZeroCSharp.SDL3              SDL 3 bindings, a zero library, with SDL for Windows
#   ZeroCSharp.Configuration   layered settings from memory, JSON, the environment and arguments
#   ZeroCSharp.Compression, ZeroCSharp.MemoryCache, ZeroCSharp.Http, ZeroCSharp.Pipelines
#   ZeroCSharp.HttpServer and ZeroCSharp.Authentication
#   ZeroCSharp.Data, ZeroCSharp.Data.Sqlite and ZeroCSharp.Data.PostgreSql
#   ZeroCSharp.Logging           JSON Lines for zero03 and, with SDK 11, .NET 11
#   ZeroCSharp.Extensions.Logging  Microsoft.Extensions.Logging's API: ILogger<T>, levels, the console
#   ZeroCSharp.Extensions.Options  Microsoft.Extensions.Options' API: IOptions<T>, Configure, Validate
#   ZeroCSharp.Script            ZeroScript for zero03 and, with SDK 11, .NET 11
#   ZeroCSharp.Templates         dotnet new zero, zerolib, zerollama, zerosdl, zeropico, zerotodo and zerogpu
#
# Usage:  sdk/pack.sh
# Env:    ZERO_HOSTS     the hosts to pack bflat for (default "linux-x64 linux-arm64 win-x64
#                        osx-arm64"; win-x64 needs sdk/trimmed/linux-x64, osx-arm64 linux-arm64)
#         ZERO_LAYOUTS   where the full layouts are (default ../bflat/layouts):
#                        linux-glibc-x64, linux-glibc-arm64, windows-x64, osx-arm64
#         BFLAT_FORK, BFLAT_COMMIT   where the fork is checked out, or its commit
#                        (the bflat packages name it; see build.sh --sdk-payload)
#         ZERO_PAYLOAD_PREBUILT=1   use sdk/ZeroCSharp.Sdk/payload as it is (CI builds it
#                        in another job, like sdk/trimmed/)
#         ZERO_SDK_VERSION  pack as this version, not sdk/version.props's: sdk/test/run.sh
#                        packs a test-only one, so its packages never take the place of a
#                        release's in the machine's NuGet cache
# Trimmed layouts are kept in sdk/trimmed/<rid> and redone only when a file
# they copied, or the trimming script, changed (sdk/trim-host.sh).
set -euo pipefail
cd "$(dirname "$0")/.."
hosts=${ZERO_HOSTS:-linux-x64 linux-arm64 win-x64 osx-arm64}
layouts=${ZERO_LAYOUTS:-../bflat/layouts}
payload=sdk/ZeroCSharp.Sdk/payload
version=${ZERO_SDK_VERSION:-$(sed -n 's|.*<ZeroSdkVersion>\(.*\)</ZeroSdkVersion>.*|\1|p' sdk/version.props)}
# Every package is packed as $version (the SDK's own version.props then says
# so: ZeroCSharp.Sdk.csproj writes it).
if ! [[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?$ ]]; then
    echo "Error: '$version' isn't a version (as 1.2.3 or 1.2.3-test.w4)." >&2
    exit 1
fi

mkdir -p sdk/feed
rm -f sdk/feed/ZeroCSharp.*.nupkg
[ -n "${ZERO_PAYLOAD_PREBUILT:-}" ] || ./build.sh --sdk-payload "$payload"
bflat_commit=$(sed -n 's/^bflat //p' "$payload/VERSIONS.txt")
# The bflat packages are AGPL: they must name the exact source they were built from.
if ! [[ "$bflat_commit" =~ ^[0-9a-f]{40}$ ]]; then
    echo "Error: the bflat fork's commit is '$bflat_commit'. Set BFLAT_FORK to its checkout, or BFLAT_COMMIT." >&2
    exit 1
fi

for rid in $hosts; do
    trimmed=sdk/trimmed/$rid
    sdk/trim-host.sh "$rid" "$layouts" sdk/trimmed
    dotnet pack sdk/ZeroCSharp.Bflat/ZeroCSharp.Bflat.csproj -o sdk/feed -v:q -nologo \
        -p:HostRid="$rid" -p:LayoutDir="$PWD/$trimmed" -p:BflatCommit="$bflat_commit" -p:ZeroSdkVersion="$version"
done

dotnet pack sdk/ZeroCSharp.Sdk/ZeroCSharp.Sdk.csproj -o sdk/feed -v:q -nologo -p:ZeroSdkVersion="$version"

dotnet pack sdk/ZeroCSharp.Check/ZeroCSharp.Check.fsproj -o sdk/feed -v:q -nologo -p:ZeroSdkVersion="$version"

# ZeroCSharp.Dotnet and ZeroCSharp.Dotnet.Net: lib/ built for .NET, which F#
# projects on ZeroTarget=dotnet reference (dotnet/ZeroLib.FSharp and
# dotnet/ZeroLib.Net.FSharp, each with its C# lib/ inside). They target
# net11.0, so they need the .NET SDK 11: without it they're left out (CI's
# pack job checks they're there).
if dotnet --list-sdks | grep -q '^11\.'; then
    dotnet pack -c Release -v:q -nologo dotnet/ZeroLib.FSharp/ZeroLib.FSharp.fsproj -o sdk/feed -p:ZeroSdkVersion="$version"
    dotnet pack -c Release -v:q -nologo dotnet/ZeroLib.Net.FSharp/ZeroLib.Net.FSharp.fsproj -o sdk/feed -p:ZeroSdkVersion="$version"
else
    echo "Warning: no .NET SDK 11, so no ZeroCSharp.Dotnet(.Net): F# projects on ZeroTarget=dotnet won't restore from this feed." >&2
fi

# ZeroCSharp.Stories260K is a zero library, so it's built with the SDK just
# packed: staged with the version filled in, the model generated next to it,
# restored from sdk/feed (and nuget.org, for the SDK's compiler package) into
# its own packages folder: a cached SDK of the same version could be an older build.
# That folder is beside the project, not in it, or the project's **/*.cs would
# take in the C# sources the SDK carries (payload/dotnet).
stage=sdk/ZeroCSharp.Stories260K/obj/stage
rm -rf "$stage" && mkdir -p "$stage"
sed "s/@ZERO_SDK_VERSION@/$version/g" sdk/ZeroCSharp.Stories260K/ZeroCSharp.Stories260K.csproj > "$stage/ZeroCSharp.Stories260K.csproj"
scripts/llama-model-cs.sh "$stage/Stories260K.cs"
cat > "$stage/nuget.config" <<EOF
<configuration>
  <packageSources>
    <clear />
    <add key="feed" value="$PWD/sdk/feed" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
</configuration>
EOF
rm -rf "$stage-packages"
NUGET_PACKAGES=$PWD/$stage-packages dotnet pack "$stage/ZeroCSharp.Stories260K.csproj" -o sdk/feed -v:q -nologo
# On .NET these packages bring Microsoft's own (dotnet-side.py), so a project
# needs one reference for both. It takes the .NET SDK 11, as above.
dotnet_side() {
    dotnet --list-sdks | grep '^11\.' > /dev/null || return 0
    local package=sdk/feed/ZeroCSharp.$1.$version.nupkg net=sdk/ZeroCSharp.$1/dotnet
    case "$1" in
        Configuration)
            sdk/dotnet-side.py "$package" Microsoft.Extensions.Configuration.{Binder,CommandLine,EnvironmentVariables,Json}=11.0.0 ;;
        DependencyInjection)
            sdk/dotnet-side.py "$package" Microsoft.Extensions.DependencyInjection=11.0.0 ;;
        MemoryCache)
            sdk/dotnet-side.py "$package" Microsoft.Extensions.Caching.Memory=11.0.0 ;;
        Extensions.Options)
            sdk/dotnet-side.py "$package" Microsoft.Extensions.Options.ConfigurationExtensions=11.0.0 \
                ZeroCSharp.{Configuration,DependencyInjection}="$version" ;;
        Extensions.Logging)
            dotnet build -c Release -v:q -nologo "$net/ZeroCSharp.$1.csproj" -p:ZeroSdkVersion="$version"
            sdk/dotnet-side.py "$package" --dll "$net/bin/Release/net11.0/ZeroCSharp.$1.dll" \
                Microsoft.Extensions.Logging.Console=11.0.0 ZeroCSharp.{Configuration,DependencyInjection}="$version" ;;
    esac
}
# Pack Pipelines, Http, HttpServer and Authentication in dependency order.
for library in Configuration Compression DependencyInjection Logging Extensions.Logging Extensions.Options MemoryCache Pipelines Http HttpServer Authentication Data Data.Sqlite Data.PostgreSql; do
    id=ZeroCSharp.$library
    dest=sdk/$id/obj/stage
    rm -rf "$dest" && mkdir -p "$dest"
    sed "s/@ZERO_SDK_VERSION@/$version/g" "sdk/$id/$id.csproj" > "$dest/$id.csproj"
    cp sdk/"$id"/*.cs "sdk/$id/README.md" "$stage/nuget.config" "$dest/"
    if [ "$library" = Extensions.Logging ]; then
        dotnet "$payload/tools/zero-bitcode/zero-bitcode.dll" exception-names "$payload/ref" "$dest/ExceptionNames.cs"
    fi
    if [ "$library" = Http ]; then
        cp "sdk/$id/zero-http.js" "sdk/$id/$id.targets" "$dest/"
    fi
    NUGET_PACKAGES=$PWD/$stage-packages dotnet pack "$dest/$id.csproj" -o sdk/feed -v:q -nologo
    dotnet_side "$library"
done
# The optional packages need the SDK to compile. Repack it with the
# fingerprints of the assemblies that will actually ship alongside it.
optional_refs=()
for id in ZeroCSharp.Data ZeroCSharp.Data.Sqlite ZeroCSharp.Data.PostgreSql ZeroCSharp.Compression ZeroCSharp.Http ZeroCSharp.MemoryCache ZeroCSharp.Extensions.Logging; do
    optional_refs+=("sdk/$id/obj/stage/bin/Release/zero03/$id.dll")
done
dotnet "$payload/tools/zero-bitcode/zero-bitcode.dll" temporary-contracts "$payload/ref/BflatLib.dll" \
    "$payload/tools/zero-bitcode/temporary-contracts.txt" "${optional_refs[@]}"
dotnet pack sdk/ZeroCSharp.Sdk/ZeroCSharp.Sdk.csproj -o sdk/feed -v:q -nologo -p:ZeroSdkVersion="$version"
# The standalone project also builds against the published SDK. Stage it
# against this feed so the SDK and library match even for test versions.
script=dotnet/ZeroCSharp.Script
dest=$script/obj/stage
rm -rf "$dest" && mkdir -p "$dest"
sed "s|ZeroCSharp.Sdk/[0-9.]*|ZeroCSharp.Sdk/$version|" "$script/ZeroCSharp.Script.csproj" > "$dest/ZeroCSharp.Script.csproj"
cp "$stage/nuget.config" "$dest/"
NUGET_PACKAGES=$PWD/$stage-packages dotnet pack "$dest/ZeroCSharp.Script.csproj" -c Release -o sdk/feed -v:q -nologo \
    -p:ZeroScriptSource="$PWD/libs/Script"

# ZeroCSharp.SDL3, the SDL 3 bindings, the same way, with SDL's own Windows
# files (fetch-windows-sdl.sh: a pinned release, checked by its SHA-256).
sdk/ZeroCSharp.SDL3/fetch-windows-sdl.sh
sdl_stage=sdk/ZeroCSharp.SDL3/obj/stage
rm -rf "$sdl_stage" && mkdir -p "$sdl_stage"
sed "s/@ZERO_SDK_VERSION@/$version/g" sdk/ZeroCSharp.SDL3/ZeroCSharp.SDL3.csproj > "$sdl_stage/ZeroCSharp.SDL3.csproj"
cp sdk/ZeroCSharp.SDL3/SDL.cs "$sdl_stage/"
cp -R sdk/ZeroCSharp.SDL3/native "$sdl_stage/"
cp "$stage/nuget.config" "$sdl_stage/"
rm -rf "$sdl_stage-packages"
NUGET_PACKAGES=$PWD/$sdl_stage-packages dotnet pack "$sdl_stage/ZeroCSharp.SDL3.csproj" -o sdk/feed -v:q -nologo
# dotnet new zerollama's Program.cs is the Llama sample, with a header for a
# project instead of the repo's build.sh.
mkdir -p sdk/ZeroCSharp.Templates/obj/zerollama
{ cat sdk/ZeroCSharp.Templates/zerollama-header.txt; sed -n '/^using System;/,$p' samples/Llama.cs; } \
    > sdk/ZeroCSharp.Templates/obj/zerollama/Program.cs
if [ -f sdk/ZeroCSharp.Templates/ZeroCSharp.Templates.csproj ]; then
    bash sdk/ZeroCSharp.Templates/stage-todo.sh "$version"
    dotnet pack sdk/ZeroCSharp.Templates/ZeroCSharp.Templates.csproj -o sdk/feed -v:q -nologo -p:ZeroSdkVersion="$version"
fi
ls -la sdk/feed
