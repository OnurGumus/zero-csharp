#!/usr/bin/env bash
# Checks lib/'s XmlWriter, XmlReader, LINQ to XML, XmlDocument and
# XmlSerializer against .NET's: builds lib/XmlWriter.cs, XmlReader.cs,
# XmlReaderImpl.cs, XDocument.cs, XmlDocument.cs and XmlSerializer.cs into an
# ordinary .NET program (in a
# namespace of its own) with Program.cs, which makes random sequences of
# writer calls and random documents to read, right and wrong, with random
# settings, on both, and compares the text written, everything the reader
# says, and the type and message of each exception. SerializerCheck.cs does
# the same for XmlSerializer over the types of SerializerTypes.template.cs,
# built twice: with .NET's serializer, and with lib/'s and the code
# sdk/ZeroCSharp.Xml generates for them. DomCheck.template.cs, built twice
# too, loads or builds random DOM trees and changes them.
#
# Usage:  [XML_PARTS=writer,reader,linq,dom,serializer] scripts/xml-check/check-xml.sh [iterations] [seed]
#         (default 20000 iterations; seed 12345)
# Needs:  the .NET 11 SDK (or newer): the messages are .NET 11's.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

cp "$here/Program.cs" "$here/SerializerCheck.cs" "$work/"
for f in XmlWriter XmlReader XmlReaderImpl XmlSerializer XmlDocument; do
    perl -pe 's/^namespace System\.Xml(\.Serialization|\.Schema)?$/namespace ZeroXml$1/' "$root/lib/$f.cs" > "$work/$f.cs"
done
perl -pe 's/^namespace System\.Xml\.Linq$/namespace ZeroXml.Linq/' "$root/lib/XDocument.cs" > "$work/XDocument.cs"
# Zero mode's ObjectAllocator.Lasting(), which XNamespace's tables use, as a no-op.
cat > "$work/Shims.cs" <<'EOT'
namespace System.Runtime
{
    internal static class ObjectAllocator
    {
        internal struct LastingScope : IDisposable { public void Dispose() { } }
        internal static LastingScope Lasting() => default;
    }
}
// lib/'s Catch.Run, which XmlSerializer and XmlDocument use, as try/catch.
delegate void CatchAction<TState>(ref TState state);
static class Catch
{
    public static System.Exception Run(System.Action body)
    {
        try { body(); return null; }
        catch (System.Exception e) { return e; }
    }
    public static System.Exception Run<TState>(ref TState state, CatchAction<TState> body)
    {
        try { body(ref state); return null; }
        catch (System.Exception e) { return e; }
    }
}
EOT
# The serializer check's types, for .NET's serializer and for lib/'s, and
# the code sdk/ZeroCSharp.Xml generates for lib/'s: zero-generate runs it
# over them as build.sh does (with lib/'s own namespaces, renamed after).
perl -pe 's/SER_NS/System.Xml.Serialization/; s/TYPES_NS/NetTypes/' "$here/SerializerTypes.template.cs" > "$work/NetTypes.cs"
perl -pe 's/SER_NS/ZeroXml.Serialization/; s/TYPES_NS/ZeroTypes/' "$here/SerializerTypes.template.cs" > "$work/ZeroTypes.cs"
mkdir -p "$work/gen" "$root/bin/tools"
perl -pe 's/SER_NS/System.Xml.Serialization/; s/TYPES_NS/ZeroTypes/' "$here/SerializerTypes.template.cs" > "$work/gen/ZeroTypes.cs"
if ! dotnet build "$root/sdk/ZeroCSharp.Generate" -c Release -o "$root/bin/tools/zero-generate" -v q -nologo > "$work/gen/build.log" 2>&1; then
    cat "$work/gen/build.log" >&2
    exit 1
fi
(cd "$root" && dotnet bin/tools/zero-generate/zero-generate.dll "$work/gen/out" "$work/gen/ZeroTypes.cs" -- $(find zerocore -name '*.cs' | sort) lib/*.cs)
perl -pe 's/global::System\.Xml\./global::ZeroXml./g' "$work/gen/out/ZeroTypes.g.cs" > "$work/ZeroTypes.g.cs"
rm -rf "$work/gen"
# The DOM check, twice: over .NET's and over lib/'s.
perl -pe 's/XML_NS/System.Xml/; s/DomCheckTWIN/DomCheckNet/' "$here/DomCheck.template.cs" > "$work/DomCheckNet.cs"
perl -pe 's/XML_NS/ZeroXml/; s/DomCheckTWIN/DomCheckZero/' "$here/DomCheck.template.cs" > "$work/DomCheckZero.cs"
# The LINQ to XML check, twice: over .NET's and over lib/'s.
perl -pe 's/LINQ_NS/System.Xml.Linq/; s/XML_NS/System.Xml/; s/LinqCheckTWIN/LinqCheckNet/' "$here/LinqCheck.template.cs" > "$work/LinqCheckNet.cs"
perl -pe 's/LINQ_NS/ZeroXml.Linq/; s/XML_NS/ZeroXml/; s/LinqCheckTWIN/LinqCheckZero/' "$here/LinqCheck.template.cs" > "$work/LinqCheckZero.cs"
cat > "$work/check.csproj" <<'EOT'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net11.0</TargetFramework>
    <Nullable>disable</Nullable>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
    <ImplicitUsings>disable</ImplicitUsings>
    <InvariantGlobalization>true</InvariantGlobalization>
    <NoWarn>CS8981;CS0162;CS0414;CS0169</NoWarn>
  </PropertyGroup>
</Project>
EOT
dotnet run --project "$work/check.csproj" -c Release -- "${1:-20000}" "${2:-12345}"
