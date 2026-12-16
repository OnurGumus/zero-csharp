#!/usr/bin/env bash
# Checks that every target has every C function zerocore and lib/ call
# ([DllImport("libc")] and [DllImport("*")]), and that the ones a target's
# runtime file defines take and return what the C# side passes and expects.
# See Program.cs for why; allowed.txt holds what a target may lack, and why.
#
# A target whose C library isn't on this machine is skipped, with a note:
# WebAssembly needs ./setup.sh --wasm, the microcontrollers ./setup.sh --arm,
# Windows a bflat layout (BFLAT_DIR, or BFLAT_FORK's layouts/windows-x64),
# Linux glibc's libc.so.6, musl its libc.a (musl-dev).
#
# Usage:  scripts/shim-coverage/check.sh [target ...]   (default: all)
#         after ./build.sh --il
# Needs:  the .NET 10 SDK (or newer), and llvm-nm as nm (Xcode's is) or NM.
# Env:    GLIBC: a glibc libc.so.6 to check Linux against, where this
#         machine has none (copy it out of the build image on a Mac);
#         MUSL: a musl libc.a to check instead of the installed one;
#         SHIMS_DUMP=1 lists the functions read from the runtime files.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../.." && pwd)
cd "$root"
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

for dll in bin/System.Private.CoreLib.dll bin/llp64/System.Private.CoreLib.dll bin/wasm/System.Private.CoreLib.dll bin/dos/System.Private.CoreLib.dll bin/c64/System.Private.CoreLib.dll bin/BflatLib.dll; do
    [ -f "$dll" ] || { echo "Error: no $dll: run ./build.sh --il first." >&2; exit 2; }
done

# Built outside the repository: its Directory.Build.props makes every
# project a zero-mode one.
cp "$here/Program.cs" "$work/"
cat > "$work/ShimCoverage.csproj" <<'PROJ'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <RollForward>Major</RollForward>
  </PropertyGroup>
</Project>
PROJ
dotnet build "$work" -c Release -o "$work/out" -v quiet -nologo > "$work/build.log" 2>&1 || { cat "$work/build.log"; exit 2; }

layout=${BFLAT_DIR:-${BFLAT_FORK:+$BFLAT_FORK/layouts/windows-x64}}
wasi=$(ls -d tools/wasm/wasi-sdk-*/share/wasi-sysroot/lib/wasm32-wasip1 2>/dev/null | head -1 || true)
picolibc=$(ls -d tools/arm/ATfE-*/lib/clang-runtimes/arm-none-eabi/armv8m.main_hard_fp_unaligned_size/lib 2>/dev/null | head -1 || true)
glibc=${GLIBC:-$(ls /lib/*-linux-gnu/libc.so.6 /lib64/libc.so.6 2>/dev/null | head -1 || true)}
musl=${MUSL:-$(ls /usr/lib/*-linux-musl/libc.a 2>/dev/null | head -1 || true)}
if [ -z "$musl" ] && [ -f /etc/alpine-release ] && [ -f /usr/lib/libc.a ]; then musl=/usr/lib/libc.a; fi

core=bin/System.Private.CoreLib.dll
status=0
# $1 target, $2 pointer bytes, $3 long bytes, $4 int bytes, $5 symbol prefix
# (- for none), $6 zerocore's IL; then --sources ... --libs ...
check() {
    "$(command -v dotnet)" "$work/out/ShimCoverage.dll" "$here/allowed.txt" "$1" "$2" "$3" "$4" "$5" \
        --assemblies "$6" bin/BflatLib.dll "${@:7}" || status=1
}
skip() { echo "[shims] $1: skipped ($2)" >&2; }

targets=("$@")
[ ${#targets[@]} -gt 0 ] || targets=(linux musl mac win android wasm dos uefi arm c64)
for target in "${targets[@]}"; do
    case "$target" in
        linux)
            if [ -z "$glibc" ]; then skip linux "no glibc here"; continue; fi
            check linux 8 8 4 - "$core" --sources zerocore/native/x64.S zerocore/native/arm64.S \
                --libs "$glibc" "$(dirname "$glibc")/libm.so.6" ;;
        musl)
            if [ -z "$musl" ]; then skip musl "no musl libc.a: install musl-dev or set MUSL"; continue; fi
            check musl 8 8 4 - "$core" --sources musl/runtime.c zerocore/native/x64.S zerocore/native/arm64.S \
                --libs "$musl" ;;
        mac)
            check mac 8 8 4 - "$core" --sources mac/*.c zerocore/native/mac-arm64.S --libs mac/libSystem.tbd ;;
        win)
            if [ -z "$layout" ] || [ ! -d "$layout/lib/windows/x64" ]; then skip win "no bflat layout for Windows"; continue; fi
            libs=("$layout"/lib/windows/x64/api-ms-win-crt-*.lib)
            for l in kernel32 ws2_32 advapi32 bcrypt crypt32 ncrypt mswsock iphlpapi shell32 user32 ntdll ole32; do
                libs+=("$layout/lib/windows/x64/$l.lib")
            done
            check win 8 4 4 - bin/llp64/System.Private.CoreLib.dll --sources win/*.c zerocore/native/win-x64.S --libs "${libs[@]}" ;;
        android)
            check android 8 8 4 - "$core" --sources android/runtime.c zerocore/native/arm64.S \
                --libs android/sysroot/system/lib64/libc.so android/sysroot/system/lib64/libm.so android/sysroot/system/lib64/libdl.so ;;
        wasm)
            if [ -z "$wasi" ]; then skip wasm "no WASI SDK: ./setup.sh --wasm"; continue; fi
            check wasm 4 4 4 - bin/wasm/System.Private.CoreLib.dll --sources wasm/*.c wasm/*.s --libs "$wasi/libc.a" ;;
        dos)
            check dos 4 4 4 - bin/dos/System.Private.CoreLib.dll --sources dos/runtime.c ;;
        uefi)
            check uefi 8 4 4 - bin/llp64/System.Private.CoreLib.dll --sources efi/*.c efi/*.S efi/libm/*.c zerocore/native/win-x64.S ;;
        arm)
            if [ -z "$picolibc" ]; then skip arm "no Arm toolchain: ./setup.sh --arm"; continue; fi
            check arm 4 4 4 - bin/dos/System.Private.CoreLib.dll --sources arm/*.c arm/*.S \
                --libs "$picolibc/libc.a" "$picolibc/libm.a" ;;
        c64)
            # musl's math functions the C64 link compiles beside runtime.c:
            # the list in sdk/ZeroCSharp.Bitcode/C64.cs (MathFiles).
            libm=$(sed -n '/static readonly string\[\] MathFiles/,/\];/p' sdk/ZeroCSharp.Bitcode/C64.cs | grep -o '"[^"]*"' | tr -d '"' | sed 's|^|efi/libm/|; s|$|.c|')
            # shellcheck disable=SC2086
            check c64 2 4 2 cs_ bin/c64/System.Private.CoreLib.dll --sources c64/runtime.c $libm ;;
        *) echo "Error: unknown target $target" >&2; exit 2 ;;
    esac
done
exit $status
