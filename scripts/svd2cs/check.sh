#!/usr/bin/env bash
# Checks lib/Rp2350Registers.cs against the pico-sdk's hardware/regs headers
# (Check.cs): generates the code and its check list again from the same SVD,
# compiles them with lib/Registers.cs on the host, and compares every base
# address, register offset and field. Also fails if the committed
# lib/Rp2350Registers.cs isn't what the generator writes now.
#
# Usage:  scripts/svd2cs/check.sh
# Needs:  the .NET 10 SDK (or newer), curl, tar.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../.." && pwd)
lib=${SVD2CS_LIB:-$root/lib}    # where Registers.cs and Rp2350Registers.cs are

SDK_VERSION=2.3.1
SDK_URL=https://codeload.github.com/raspberrypi/pico-sdk/tar.gz/refs/tags/$SDK_VERSION
cache=$root/tools/svd
headers=$cache/pico-sdk-$SDK_VERSION/hardware_regs
if [ ! -d "$headers" ]; then
    mkdir -p "$headers.part"
    curl -sfL "$SDK_URL" | tar -xz -C "$headers.part" --strip-components=7 \
        "pico-sdk-$SDK_VERSION/src/rp2350/hardware_regs/include/hardware/regs"
    mv "$headers.part" "$headers"
fi

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
"$here/generate.sh" "$work/Rp2350Registers.cs" --checks "$work/GeneratedRegisters.cs" > /dev/null
if ! cmp -s "$work/Rp2350Registers.cs" "$lib/Rp2350Registers.cs"; then
    echo "FAIL lib/Rp2350Registers.cs isn't what scripts/svd2cs/generate.sh writes: run it"
    exit 1
fi

cp "$lib/Registers.cs" "$here/Check.cs" "$work/"
cat > "$work/Board.cs" <<'CS'
// Board.Read and Write (lib/Board.cs) are the chip's; the checks never call them.
public static class Board
{
    public static uint Read(nuint address) => throw new NotSupportedException();
    public static void Write(nuint address, uint value) => throw new NotSupportedException();
}
CS
cat > "$work/Check.csproj" <<'PROJ'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>disable</Nullable>
    <RollForward>Major</RollForward>
    <NoWarn>CS1591</NoWarn>
    <!-- lib/ code built for .NET, as the SDK's .NET target builds it -->
    <DefineConstants>$(DefineConstants);ZERO_DOTNET</DefineConstants>
  </PropertyGroup>
</Project>
PROJ
dotnet run --project "$work/Check.csproj" -v q -- "$headers"
