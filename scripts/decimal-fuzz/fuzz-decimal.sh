#!/usr/bin/env bash
# Checks zerocore's decimal against .NET's: builds zerocore/System/Decimal.cs,
# renamed ZeroTest.ZDecimal, with the number parsing and formatting it uses
# and Math.cs's rounding overloads (as ZeroTest.ZMath), into an ordinary .NET
# program with Program.cs, which runs every operation on random and edge
# values with both and compares the bits (or the exception and its message).
#
# Usage:  scripts/decimal-fuzz/fuzz-decimal.sh [iterations] [seed]
#         (default 200000 iterations, about 10 million checks; seed 12345)
# Needs:  the .NET 11 SDK (decimal.TryParsePartial is new in 11; the rest
#         matches .NET 10 too).
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

cp "$here/Program.cs" "$root/scripts/zerocore-shims.cs" "$work/"
# In a namespace of their own, so they can't reach .NET's internals by name.
for f in Number.Formatting Number.Utf8 Number.Parsing Number.Culture Globalization/NumberFormatInfo Globalization/TextCasing Globalization/CharUnicodeInfo Globalization/UnicodeData; do
    perl -pe 'print "using System;\nusing System.Globalization;\n" if $. == 1;
              s/^namespace System(\.Globalization)?$/namespace ZeroTest/' \
        "$root/zerocore/System/$f.cs" > "$work/$(basename "$f").cs"
done
# The type under another name, so it doesn't clash with .NET's decimal; its
# Math calls go to ZMath.
perl -pe 'print "using System;\n" if $. == 1; s/^namespace System$/namespace ZeroTest/;
          s/\bDecimal\b/ZDecimal/g; s/\bMath\./ZMath./g;
          s/("[^"]*")/(my $t = $1) =~ s#ZDecimal#Decimal#g; $t/ge' \
    "$root/zerocore/System/Decimal.cs" > "$work/ZDecimal.cs"
# Math.Round's overloads for double and float, from Math.cs as they are.
{
    echo 'namespace ZeroTest { using System; static partial class ZMath {'
    perl -ne 'print if /public static double Round\(double value, int digits\) =>/ .. /new ArgumentException\("The value/' "$root/zerocore/System/Math.cs"
    echo '} static partial class ZMathF {'
    perl -ne 'print if /public static float Round\(float x, int digits\) =>/ .. /^            return x;/' "$root/zerocore/System/Math.cs"
    echo '} } }'
} | sed 's/throw Math\.InvalidRounding/throw ZMath.InvalidRounding/' > "$work/ZMath.cs"
cat > "$work/check.csproj" <<'EOT'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net11.0</TargetFramework>
    <Nullable>disable</Nullable>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
    <ImplicitUsings>disable</ImplicitUsings>
    <InvariantGlobalization>true</InvariantGlobalization>
  </PropertyGroup>
</Project>
EOT
dotnet run --project "$work/check.csproj" -c Release -- "${1:-200000}" "${2:-12345}"
