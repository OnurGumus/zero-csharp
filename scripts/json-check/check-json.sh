#!/usr/bin/env bash
# Checks lib/'s JSON reader and writer against .NET's System.Text.Json:
# builds lib/Json.cs, JsonWriter.cs, JsonReader.cs, JsonDocument.cs, JsonSerializer.cs
# and JsonNode.cs into an
# ordinary .NET program (in a namespace of their own) with Program.cs, which
# makes random writer calls and reads random documents, right and broken,
# with both, and compares everything: bytes written, tokens, positions,
# values, and the type and message of each exception.
#
# Usage:  scripts/json-check/check-json.sh [iterations] [seed]
#         (default 20000 iterations; seed 12345)
# Needs:  the .NET 11 SDK (or newer): the messages are .NET 11's.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

cp "$here/Program.cs" "$here/DocumentTests.cs" "$work/"
for f in Json JsonWriter JsonReader JsonDocument JsonSerializer JsonNode; do
    perl -pe 'print "using System.Text;\n" if $. == 1;
              s/^namespace System\.Text\.Json$/namespace ZeroJson/;
              s/^namespace System\.Text\.Json\.(Serialization|Nodes)/namespace ZeroJson.$1/;
              s/^using System\.Text\.Json\.(Serialization|Nodes)/using ZeroJson.$1/;
              s/^namespace System\.Text\.Encodings\.Web$/namespace ZeroJson.Web/;
              s/System\.Text\.Encodings\.Web\./ZeroJson.Web./g;
              s/^using System\.Text\.Encodings\.Web;/using ZeroJson.Web;/' \
        "$root/lib/$f.cs" > "$work/$f.cs"
done
cat > "$work/check.csproj" <<'EOT'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net11.0</TargetFramework>
    <Nullable>disable</Nullable>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
    <ImplicitUsings>disable</ImplicitUsings>
    <InvariantGlobalization>true</InvariantGlobalization>
    <NoWarn>CS8981;CS0162;CS0414</NoWarn>
  </PropertyGroup>
</Project>
EOT
dotnet run --project "$work/check.csproj" -c Release -- "${1:-20000}" "${2:-12345}"
