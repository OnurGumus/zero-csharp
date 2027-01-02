#!/usr/bin/env bash
# The tests of the Zero C# SDK packages (sdk/). Each test copies a project
# from sdk/test/fixtures into sdk/test/work, builds it with the dotnet CLI
# against the packages in sdk/feed, and checks the result.
#
# Usage:  sdk/test/run.sh                 pack (sdk/pack.sh), then run every test
#         sdk/test/run.sh name...         only these tests (names as in the list below)
# Env:    ZERO_NO_PACK=1                  use sdk/feed as it is (CI downloads it), at the
#                                         version its packages have
#         ZERO_HOSTS                      the host packages to expect (default: all,
#                                         "linux-x64 linux-arm64 win-x64"); also passed to pack.sh
#
#         ZERO_TIMER_STRESS=1             run two batches of 10,000 timer waits in temporary_async
#         ZERO_TEST_POSTGRES               optional disposable database connection string
# Exit code: the number of failed tests.
set -uo pipefail
cd "$(dirname "$0")/../.."
ROOT=$PWD
WORK=$ROOT/sdk/test/work
FEED=$ROOT/sdk/feed
# The release's version (sdk/version.props), and the one the tests pack and
# build with. That one is test-only, <release>-test.w<a checksum of this
# checkout's path>: NuGet keeps every package it restores in the machine's
# cache, by version, and uses a cached one instead of the feed's. Packed as
# the release's version, a branch's build would take the release's place
# there for every project on the machine, and two checkouts testing at once
# would replace each other's packages halfway through. (One checkout runs
# one test suite at a time. Other state stays machine-wide: the template
# tests uninstall and install ZeroCSharp.Templates in the user's template
# store, the release's included, and the run shuts down the build servers;
# two checkouts running those tests at once can still fail.)
RELEASE_VERSION=$(sed -n 's|.*<ZeroSdkVersion>\(.*\)</ZeroSdkVersion>.*|\1|p' sdk/version.props)
if [ -n "${ZERO_NO_PACK:-}" ]; then
    VERSION=$(ls "$FEED"/ZeroCSharp.Sdk.*.nupkg 2>/dev/null | head -1 | sed 's|.*/ZeroCSharp\.Sdk\.\(.*\)\.nupkg$|\1|')
    [ -n "$VERSION" ] || { echo "ZERO_NO_PACK=1, but $FEED has no ZeroCSharp.Sdk package"; exit 1; }
    # A feed of any other version than a test-only one (a plain sdk/pack.sh,
    # this release's or an older branch's) would put a branch's build in the
    # cache in a release's place: CI's own feed only.
    case "$VERSION" in
        *-test.*) ;;
        *)
            if [ -z "${GITHUB_ACTIONS:-}" ] && [ -z "${ZERO_RELEASE_VERSION_OK:-}" ]; then
                echo "ZERO_NO_PACK=1 with a feed packed as $VERSION, not a test-only version: restoring it would replace"
                echo "release $VERSION in this machine's NuGet cache. Pack with sdk/test/run.sh (or ZERO_SDK_VERSION=$VERSION-test.1"
                echo "sdk/pack.sh); ZERO_RELEASE_VERSION_OK=1 if this machine's cache doesn't matter (a container)."
                exit 1
            fi ;;
    esac
else
    VERSION=$RELEASE_VERSION-test.w$(printf '%s' "$ROOT" | cksum | cut -d' ' -f1)
    export ZERO_SDK_VERSION=$VERSION
fi
# NuGet's cache folders are named in lower case.
VERSION_FOLDER=$(echo "$VERSION" | tr 'A-Z' 'a-z')
# The target framework: ZeroFramework (sdk/version.props), not made from the version.
TFM=$(sed -n 's|.*<ZeroFramework>\(.*\)</ZeroFramework>.*|\1|p' sdk/version.props)
case "$(uname -s)" in
    Linux)                    HOST_OS=Linux ;;
    Darwin)                   HOST_OS=Darwin ;;
    MINGW* | MSYS* | CYGWIN*) HOST_OS=Windows ;;   # Git Bash
    *)                        HOST_OS=$(uname -s) ;;
esac
export ZERO_HOSTS=${ZERO_HOSTS:-linux-x64 linux-arm64 win-x64 osx-arm64}
case "$(uname -m)" in
    x86_64 | amd64)  HOST_ARCH_NAME=x64;   DOCKER_ARCH=amd64; HOST_ELF_ARCH=x86-64 ;;
    *)               HOST_ARCH_NAME=arm64; DOCKER_ARCH=arm64; HOST_ELF_ARCH=aarch64 ;;
esac
case "$HOST_OS" in
    Windows) HOST_RID=win-x64 ;;
    Darwin)  HOST_RID=osx-$HOST_ARCH_NAME ;;     # osx-arm64; osx-x64 can't build
    *)       HOST_RID=linux-$HOST_ARCH_NAME ;;
esac

passed=0
failed=0
skipped=0
LOG=
pass() { echo "ok   $1"; passed=$((passed + 1)); }
fail() {
    echo "FAIL $1: $2"
    [ -n "$LOG" ] && [ -f "$LOG" ] && tail -20 "$LOG" | sed 's/^/     | /'
    failed=$((failed + 1))
}

skip() { echo "skip $1: $2"; skipped=$((skipped + 1)); }
# can_build <test name>: true on a host that builds native programs (Linux,
# Windows, an Apple Silicon Mac); on others, records a skip.
can_build() {
    [ "$HOST_OS" = Linux ] || [ "$HOST_OS" = Windows ] || [ "$HOST_RID" = osx-arm64 ] && return 0
    skip "$1" "builds native programs, which needs a Linux, Windows or Apple Silicon host"
    return 1
}
# linux_only <test name>: true on Linux; on other hosts, records a skip.
linux_only() {
    [ "$HOST_OS" = Linux ] && return 0
    skip "$1" "needs a Linux host"
    return 1
}
# exe <path>: the program for the host's own target (.exe on Windows).
exe() { if [ "$HOST_OS" = Windows ]; then echo "$1.exe"; else echo "$1"; fi; }
# is_elf <file> <x86-64|aarch64>, is_pe <file>, is_coff_x64 <file>: what a
# file is, from its header (Git Bash has no file command).
byte_at() { od -An -tu1 -j"$2" -N1 "$1" 2>/dev/null | tr -d ' '; }
is_elf() {
    [ "$(head -c 4 "$1" 2>/dev/null | tail -c 3)" = ELF ] || return 1
    case "$2" in x86-64) [ "$(byte_at "$1" 18)" = 62 ] ;; aarch64) [ "$(byte_at "$1" 18)" = 183 ] ;; *) return 1 ;; esac
}
is_pe() { [ "$(head -c 2 "$1" 2>/dev/null)" = MZ ]; }
is_coff_x64() { [ "$(byte_at "$1" 0)" = 100 ] && [ "$(byte_at "$1" 1)" = 134 ]; }
is_coff_arm64() { [ "$(byte_at "$1" 0)" = 100 ] && [ "$(byte_at "$1" 1)" = 170 ]; }
# A UEFI application for $2 (x64 or arm64): a PE file whose machine is that
# architecture and whose subsystem is 10 (EFI application).
is_efi_app() {
    local pe machine
    is_pe "$1" || return 1
    pe=$(od -An -tu4 -j60 -N4 "$1" | tr -d ' ')
    machine=$(od -An -tu2 -j$((pe + 4)) -N2 "$1" | tr -d ' ')
    case "$2" in
        x64)   [ "$machine" = 34404 ] || return 1 ;;
        arm64) [ "$machine" = 43620 ] || return 1 ;;
    esac
    [ "$(od -An -tu2 -j$((pe + 92)) -N2 "$1" | tr -d ' ')" = 10 ]
}
# is_pe_for <file> <x64|arm64>: a Windows PE file for that processor.
is_pe_for() {
    local pe machine
    is_pe "$1" || return 1
    pe=$(od -An -tu4 -j60 -N4 "$1" | tr -d ' ')
    machine=$(od -An -tu2 -j$((pe + 4)) -N2 "$1" | tr -d ' ')
    case "$2" in
        x64)   [ "$machine" = 34404 ] ;;
        arm64) [ "$machine" = 43620 ] ;;
        *) return 1 ;;
    esac
}
# is_macho_arm64 <file>: 64-bit Mach-O (cf fa ed fe) for arm64 (CPU type 0x0100000c).
is_macho_arm64() {
    [ "$(byte_at "$1" 0)" = 207 ] && [ "$(byte_at "$1" 1)" = 250 ] && [ "$(byte_at "$1" 2)" = 237 ] && [ "$(byte_at "$1" 3)" = 254 ] &&
        [ "$(byte_at "$1" 4)" = 12 ] && [ "$(byte_at "$1" 5)" = 0 ] && [ "$(byte_at "$1" 6)" = 0 ] && [ "$(byte_at "$1" 7)" = 1 ]
}
# macho_platform <file>: the platform its LC_BUILD_VERSION names (1 macOS,
# 2 iOS, 7 the iOS simulator), or nothing.
macho_platform() {
    local f=$1 count offset=32 i command size
    count=$(od -An -tu4 -j16 -N4 "$f" | tr -d ' ')
    for ((i = 0; i < count; i++)); do
        command=$(od -An -tu4 -j"$offset" -N4 "$f" | tr -d ' ')
        size=$(od -An -tu4 -j$((offset + 4)) -N4 "$f" | tr -d ' ')
        if [ "$command" = 50 ]; then od -An -tu4 -j$((offset + 8)) -N4 "$f" | tr -d ' '; return; fi
        [ "${size:-0}" -gt 0 ] || return
        offset=$((offset + size))
    done
}
# The host's own target's native library suffix (NativeLib=Shared).
case "$HOST_OS" in Windows) HOST_LIB_EXT=.dll ;; Darwin) HOST_LIB_EXT=.dylib ;; *) HOST_LIB_EXT=.so ;; esac
# is_elf_shared <file>, is_macho_dylib <file>, is_pe_dll <file>: a native
# library for Linux (ELF type 3, ET_DYN, which a PIE program is too, but with
# no program interpreter: a program names /lib.../ld-linux...), macOS
# (Mach-O type 6, MH_DYLIB) or Windows (PE with IMAGE_FILE_DLL, 0x2000, in its
# characteristics).
is_elf_shared() {
    [ "$(head -c 4 "$1" 2>/dev/null | tail -c 3)" = ELF ] && [ "$(byte_at "$1" 16)" = 3 ] && ! LC_ALL=C grep -aq '/ld-linux' "$1"
}
is_macho_dylib() { is_macho_arm64 "$1" && [ "$(byte_at "$1" 12)" = 6 ]; }
is_pe_dll() {
    local pe
    is_pe "$1" || return 1
    pe=$(( $(byte_at "$1" 60) + 256 * $(byte_at "$1" 61) ))
    [ $(( $(byte_at "$1" $((pe + 23))) & 32 )) -ne 0 ]
}
# is_host_program <file>: a program for the host's own target.
is_host_program() {
    case "$HOST_OS" in Windows) is_pe "$1" ;; Darwin) is_macho_arm64 "$1" ;; *) is_elf "$1" "$HOST_ELF_ARCH" ;; esac
}
# native_path <path>: the path as the dotnet CLI on this host writes it.
native_path() { if [ "$HOST_OS" = Windows ]; then cygpath -w "$1"; else echo "$1"; fi; }
# zip_list <zip>: the entries' names; zip_dir <dir> <zip>: zips a folder's contents.
zip_list() {
    if command -v unzip > /dev/null; then unzip -Z1 "$1"
    else powershell.exe -NoProfile -Command "Add-Type -A System.IO.Compression.FileSystem; [IO.Compression.ZipFile]::OpenRead('$(native_path "$1")').Entries.FullName" | tr -d '\r'; fi
}
# zip_cat <zip> <entry>: prints an entry (a pattern such as '*.nuspec' takes
# the first that matches); zip_extract <zip> <dir>: unpacks it, overwriting.
# Without unzip (Windows runner images from 2026-12 on), PowerShell 7's
# ZipFile: Windows PowerShell's Expand-Archive refuses a .nupkg's extension.
zip_cat() {
    if command -v unzip > /dev/null; then unzip -p "$1" "$2"
    else pwsh -NoProfile -Command "Add-Type -A System.IO.Compression.FileSystem; \$z = [IO.Compression.ZipFile]::OpenRead('$(native_path "$1")'); \$e = \$z.Entries | Where-Object { \$_.FullName -like '$2' } | Select-Object -First 1; if (\$e) { (New-Object IO.StreamReader(\$e.Open())).ReadToEnd() }; \$z.Dispose()" | tr -d '\r'; fi
}
zip_extract() {
    if command -v unzip > /dev/null; then unzip -qo "$1" -d "$2"
    else pwsh -NoProfile -Command "[IO.Compression.ZipFile]::ExtractToDirectory('$(native_path "$1")', '$(native_path "$2")', \$true)"; fi
}
zip_dir() {
    if command -v zip > /dev/null; then (cd "$1" && zip -qr "$2" .)
    else powershell.exe -NoProfile -Command "Add-Type -A System.IO.Compression.FileSystem; [IO.Compression.ZipFile]::CreateFromDirectory('$(native_path "$1")', '$(native_path "$2")')"; fi
}

# fixture <fixture> [<dir under work>]: a fresh copy of a fixture, with the
# SDK version filled in and a nuget.config that finds the local feed.
fixture() {
    local from=$ROOT/sdk/test/fixtures/$1 to=$WORK/${2:-$1}
    rm -rf "$to"
    mkdir -p "$(dirname "$to")"
    cp -R "$from" "$to"
    find "$to" \( -name '*.csproj' -o -name '*.fsproj' \) -exec sed -i.bak "s|@ZERO_SDK_VERSION@|$VERSION|g" {} \; -exec rm -f {}.bak \;
    cat > "$to/nuget.config" <<EOF
<configuration>
  <packageSources>
    <clear />
    <add key="zero" value="$(native_path "$FEED")" />
    <add key="nuget" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
</configuration>
EOF
    echo "$to"
}

# run_in <dir> <log name> dotnet args...: runs dotnet in <dir>, output to a log.
# same_output <output> <expected> <report>: whether the files hold the same
# lines (ignoring \r); if not, the report names the first line that differs.
# Plain bash (3.2 too): minimal containers (Fedora's) have no diff.
same_output() {
    local got want n=0 got_more want_more
    exec 5< <(tr -d '\r' < "$1") 6< <(tr -d '\r' < "$2")
    while :; do
        n=$((n + 1))
        got= want= got_more=1 want_more=1
        IFS= read -r got <&5 || [ -n "$got" ] || got_more=0
        IFS= read -r want <&6 || [ -n "$want" ] || want_more=0
        if [ $got_more = 0 ] && [ $want_more = 0 ]; then
            exec 5<&- 6<&-
            : > "$3"
            return 0
        fi
        [ $got_more = 1 ] || got="<missing>"
        [ $want_more = 1 ] || want="<missing>"
        if [ "$got" != "$want" ]; then
            exec 5<&- 6<&-
            printf 'line %d: got "%s", want "%s"\n' "$n" "$got" "$want" > "$3"
            return 1
        fi
    done
}

run_in() {
    local dir=$1
    LOG=$WORK/$2.log
    shift 2
    (cd "$dir" && dotnet "$@") > "$LOG" 2>&1
}

# without_cr <log>: drops the \r .NET's own Console ends lines with on Windows,
# for a test that compares lines itself (same_output ignores them).
without_cr() {
    [ "$HOST_OS" = Windows ] || return 0
    tr -d '\r' < "$1" > "$1.lf" && mv "$1.lf" "$1"
}

# run_limited <seconds> <output file> <program> [args]: runs it, output to the
# file, killed after <seconds> (exit 124): a deadlock fails a test instead of
# hanging it. macOS has no timeout command.
run_limited() {
    local secs=$1 out=$2 pid i=0
    shift 2
    "$@" > "$out" 2>&1 &
    pid=$!
    while kill -0 "$pid" 2> /dev/null; do
        if [ "$i" -ge $((secs * 10)) ]; then
            kill -9 "$pid" 2> /dev/null
            wait "$pid" 2> /dev/null
            return 124
        fi
        sleep 0.1
        i=$((i + 1))
    done
    wait "$pid"
}

# ---- Tests -------------------------------------------------------------------

test_zero_prove() {
    local dir name="ZeroProve" stamp shared plain
    dir=$(fixture zeroprove)
    shared="$dir/obj/prove/Debug/$HOST_RID"
    stamp="$shared/wasm/$TFM/proved.stamp"
    if ! (cd "$dir" && dotnet prove skill >/dev/null 2>&1); then
        LOG=$WORK/prove-install.log
        if ! (cd "$dir" && dotnet new tool-manifest && dotnet tool install DotNetProve --version 0.1.14) > "$LOG" 2>&1; then
            fail "$name" "installing the local tool"; return
        fi
    fi
    if ! run_in "$dir" prove-plain build -p:ZeroProve=false; then
        fail "$name" "plain multi-target library"; return
    fi
    # The minimal Fedora image has od but no cmp. Compare every byte of the fixture.
    if ! plain=$(od -An -v -tx1 "$dir/bin/Debug/$TFM/zeroprove.dll") ||
       ! run_in "$dir" prove-ok build ||
       [ "$plain" != "$(od -An -v -tx1 "$dir/bin/Debug/$TFM/zeroprove.dll")" ] ||
       [ ! -f "$shared/uefi-x64/$TFM/zeroprove.dll" ] ||
       grep -aq FirmwareOnly "$shared/uefi-x64/$TFM/zeroprove.dll" ||
       ! grep -q 'ZeroProve checking zeroprove for uefi-x64 (64 bits)' "$LOG" ||
       ! grep -q 'ZeroProve checking zeroprove for win-x64 (64 bits)' "$LOG" ||
       ! grep -q 'ZeroProve checking zeroprove for wasm (32 bits)' "$LOG" ||
       [ ! -f "$stamp" ]; then
        fail "$name" "valid contract"; return
    fi
    if [ ! -f "$dir/obj/Debug/$TFM/zeroprove.dll" ] ||
       grep -aq Ensures "$dir/obj/Debug/$TFM/zeroprove.dll" ||
       ! grep -aq Ensures "$shared/wasm/$TFM/zeroprove.dll"; then
        fail "$name" "contract assembly isolation"; return
    fi
    if ! run_in "$dir" prove-again build || grep -q 'ZeroProve checking' "$LOG"; then
        fail "$name" "an unchanged project was checked again"; return
    fi
    # A single shared DLL truncates nint on 64-bit targets. Only an
    # explicitly targeted UEFI build selects the non-truncating branch.
    cp "$dir/Width.cs.in" "$dir/Width.cs"
    if run_in "$dir" prove-width build -p:ZeroTargets=wasm%3Buefi-x64 ||
       ! grep -q 'Widen (nint 32): proved' "$LOG" ||
       [ -f "$shared/uefi-x64/$TFM/proved.stamp" ] ||
       ! grep -Eq 'Width.cs\([0-9]+.*error PROVE001.*Widen .*64.*Ensures' "$LOG"; then
        fail "$name" "missed truncation in the shared library"; return
    fi
    if ! run_in "$dir" prove-firmware build -p:ZeroTarget=uefi-x64 ||
       ! grep -q 'Widen (nint 64): proved' "$LOG" ||
       ! grep -aq FirmwareOnly "$dir/obj/prove/Debug/uefi-x64/uefi-x64/$TFM/zeroprove.dll"; then
        fail "$name" "missed the explicit firmware build's symbols"; return
    fi
    sed -i.bak 's/? 0 : value/? -1 : value/' "$dir/Proof.cs"
    if run_in "$dir" prove-fail build ||
       ! grep -Eq 'Proof.cs\([0-9]+.*error' "$LOG" || [ -f "$stamp" ]; then
        fail "$name" "broken contract did not fail at its source"; return
    fi
    if run_in "$dir/native" prove-native build -p:ZeroTarget="$HOST_RID" ||
       ! grep -Eq 'Program.cs\([0-9]+.*error PROVE001.*Ensures' "$LOG"; then
        fail "$name" "missed the native OS or architecture branch"; return
    fi
    if [ -z "$(find "$dir/native/obj/native-generated" -name LibraryImports.g.cs -print -quit)" ] ||
       run_in "$dir/native" prove-native-again build -p:ZeroTarget="$HOST_RID" ||
       ! grep -Eq 'Program.cs\([0-9]+.*error PROVE001.*Ensures' "$LOG"; then
        fail "$name" "proof removed a native source generator's output"; return
    fi
    if run_in "$dir/caller" prove-caller build -p:ZeroTarget=wasm ||
       ! grep -Eq 'Caller.cs\([0-9]+.*error PROVE001.*Requires' "$LOG"; then
        fail "$name" "missed a referenced project's precondition"; return
    fi
    sed -i.bak '/Contract.Ensures/i\
        Contract.Requires(value >= 0);
' "$dir/caller/Caller.cs"
    if ! run_in "$dir/caller" prove-caller-ok build -p:ZeroTarget=wasm ||
       ! grep -q 'Measure (nint 32): proved' "$LOG"; then
        fail "$name" "caller satisfying the referenced contract"; return
    fi
    if run_in "$dir/fsharp" prove-fsharp build -c Release -p:ZeroTarget=wasm ||
       ! grep -Eq 'Proof.fs\([0-9]+.*error PROVE001.*Ensures' "$LOG" ||
       ! grep -Eq 'Proof.fs\([0-9]+.*error PROVE001.*Assert' "$LOG"; then
        fail "$name" "missed the F# assertion in Release"; return
    fi
    pass "$name"
}

test_hello_compiles() {
    local dir
    dir=$(fixture hello)
    if ! run_in "$dir" hello build; then fail "hello compiles" "dotnet build failed"; return; fi
    local dll=$dir/bin/Debug/$TFM/hello.dll
    if [ ! -f "$dll" ]; then fail "hello compiles" "no $dll"; return; fi
    # Metadata strings are NUL-terminated: an assembly reference is a whole one.
    if LC_ALL=C tr '\0' '\n' < "$dll" | grep -qx 'System.Runtime'; then
        fail "hello compiles" "the output references System.Runtime"; return
    fi
    pass "hello compiles"
}

test_console_is_an_error() {
    local dir
    dir=$(fixture console)
    if run_in "$dir" console build; then fail "a missing Console API is an error" "the build succeeded"; return; fi
    if ! grep -q 'CS0117' "$LOG"; then fail "a missing Console API is an error" "no CS0117"; return; fi
    pass "a missing Console API is an error"
}

test_unions_compile() {
    local dir
    dir=$(fixture union)
    if ! run_in "$dir" union build; then fail "unions compile" "dotnet build failed"; return; fi
    pass "unions compile"
}

test_plain_packages_refused() {
    local dir
    dir=$(fixture plainpkg)
    if run_in "$dir" plainpkg restore; then fail "plain packages refused" "restore succeeded"; return; fi
    if ! grep -q 'NU1202' "$LOG"; then fail "plain packages refused" "no NU1202"; return; fi
    pass "plain packages refused"
}

test_payload_complete() {
    local payload=$ROOT/sdk/ZeroCSharp.Sdk/payload f
    LOG=
    # start: a program's entry point; library: a native library's startup
    # (NativeLib=Shared); runtime: what both share.
    for f in ref/System.Private.CoreLib.dll ref/BflatLib.dll ref/Zero.Reflection.dll dotnet/Zero.Reflection.dll \
             ref/fsharp/System.Runtime.dll ref/fsharp/System.Runtime.Extensions.dll ref/fsharp/FSharp.Core.dll no-alloc/{desktop,llp64,c64,arm,wasm}.txt \
             native/linux-x64/zerocore.o native/linux-x64/library.o \
             native/linux-arm64/zerocore.o native/linux-arm64/library.o \
             native/linux-musl-{x64,arm64}/{crt1.o,crti.o,crtbegin.o,zerocore.o,runtime.o,libc.a,builtins.a,crtend.o,crtn.o} \
             native/linux-x64/cuda.o native/linux-arm64/cuda.o \
             native/win-x64/start.obj native/win-x64/runtime.obj native/win-x64/library.obj native/win-x64/zerocore.obj \
             native/win-arm64/start.obj native/win-arm64/runtime.obj native/win-arm64/library.obj native/win-arm64/zerocore.obj \
             native/osx-arm64/start.o native/osx-arm64/runtime.o native/osx-arm64/library.o native/osx-arm64/zerocore.o \
             native/osx-arm64/libSystem.tbd VERSIONS.txt \
             native/iossimulator-arm64/{start,runtime,zerocore,launch}.o native/iossimulator-arm64/{libSystem.tbd,boot.sh} \
             native/android-arm64/{zerocore,runtime}.o native/android-arm64/dotnet-run.sh \
             native/uefi-x64/{start,runtime,machine,stack,zerocore}.obj native/uefi-x64/libm.lib \
             native/uefi-arm64/{start,runtime,machine,stack,zerocore}.obj native/uefi-arm64/libm.lib \
             native/llp64/System.Private.CoreLib.dll \
             native/c64/System.Private.CoreLib.dll native/c64/runtime.c native/gpu/metal.m \
             native/cx16/System.Private.CoreLib.dll native/cx16/runtime.c native/cx16/math.c \
             native/wasm/System.Private.CoreLib.dll native/wasm/{runtime,simd,reactor}.c native/wasm/catch.s native/wasm/zero-dom.js \
             native/arm/System.Private.CoreLib.dll native/arm/{runtime,semihost,rp2350}.c native/arm/rp2350.S \
             native/arm/{an505,an386,rp2350}.ld.in \
             tools/zero-bitcode/zero-bitcode.dll tools/zero-bitcode/zero-bitcode.runtimeconfig.json tools/zero-bitcode/temporary-contracts.txt \
             tools/zero-bitcode/SharpCompress.dll tools/zero-bitcode/Mono.Cecil.dll tools/zero-bitcode/THIRD-PARTY-NOTICES.txt \
             analyzers/ZeroCSharp.LibraryImport.dll analyzers/ZeroCSharp.Json.dll analyzers/ZeroCSharp.Xml.dll analyzers/ZeroCSharp.Shapes.dll tools/zero-fsshapes/zero-fsshapes.dll tools/zero-fsshapes/FSharp.Compiler.Service.dll tools/zero-fsshapes/THIRD-PARTY-NOTICES.txt analyzers/ZeroCSharp.ThreadStatics.dll THIRD-PARTY-NOTICES.txt \
             dotnet/lib/Fibers.cs dotnet/lib/Tasks.cs dotnet/compat/{Shims,Fibers,Additions,SignalChain}.cs dotnet/compat-zero/{CryptoBridge,TlsBridge,ZeroStartup}.cs \
             dotnet/compat-net/{ZeroStartup.cs,ZeroLib.program.xml,ZeroLib.Net.program.xml} \
             dotnet/zero.editorconfig; do
        if [ ! -s "$payload/$f" ]; then fail "payload complete" "missing $f"; return; fi
    done
    # ZeroTarget=dotnet uses .NET's own hashes, ciphers and random numbers: lib/'s aren't in its sources.
    for f in "$payload"/dotnet/lib/Crypto*.cs "$payload/dotnet/lib/SslStream.cs" "$payload"/dotnet/lib/Tls*.cs; do
        [ -e "$f" ] || continue
        [ "$(basename "$f")" = CryptoX25519.cs ] && continue
        fail "payload complete" "dotnet/lib has $(basename "$f"): .NET's own must be used there"; return
    done
    if ! is_elf "$payload/native/linux-x64/zerocore.o" x86-64; then fail "payload complete" "linux-x64 object isn't x86-64"; return; fi
    if ! is_elf "$payload/native/linux-arm64/zerocore.o" aarch64; then fail "payload complete" "linux-arm64 object isn't aarch64"; return; fi
    if ! is_elf "$payload/native/linux-x64/library.o" x86-64; then fail "payload complete" "linux-x64 library.o isn't x86-64"; return; fi
    if ! is_elf "$payload/native/linux-arm64/library.o" aarch64; then fail "payload complete" "linux-arm64 library.o isn't aarch64"; return; fi
    if ! is_elf "$payload/native/linux-x64/cuda.o" x86-64; then fail "payload complete" "linux-x64 cuda.o isn't x86-64"; return; fi
    if ! is_elf "$payload/native/linux-arm64/cuda.o" aarch64; then fail "payload complete" "linux-arm64 cuda.o isn't aarch64"; return; fi
    for f in start.obj runtime.obj library.obj zerocore.obj; do
        if ! is_coff_x64 "$payload/native/win-x64/$f"; then fail "payload complete" "win-x64/$f isn't x64 COFF"; return; fi
    done
    for f in start.obj runtime.obj library.obj zerocore.obj; do
        if ! is_coff_arm64 "$payload/native/win-arm64/$f"; then fail "payload complete" "win-arm64/$f isn't arm64 COFF"; return; fi
    done
    for f in start runtime machine stack zerocore; do
        if ! is_coff_x64 "$payload/native/uefi-x64/$f.obj"; then fail "payload complete" "uefi-x64/$f.obj isn't x64 COFF"; return; fi
        if ! is_coff_arm64 "$payload/native/uefi-arm64/$f.obj"; then fail "payload complete" "uefi-arm64/$f.obj isn't arm64 COFF"; return; fi
    done
    for f in start.o runtime.o library.o zerocore.o; do
        if ! is_macho_arm64 "$payload/native/osx-arm64/$f"; then fail "payload complete" "osx-arm64/$f isn't arm64 Mach-O"; return; fi
    done
    if ! grep -q "install-name: *'/usr/lib/libSystem.B.dylib'" "$payload/native/osx-arm64/libSystem.tbd" ||
       ! grep -q "arm64-macos" "$payload/native/osx-arm64/libSystem.tbd"; then
        fail "payload complete" "libSystem.tbd doesn't name /usr/lib/libSystem.B.dylib for arm64-macos"; return
    fi
    # Apple's clang emits this call for large stack frames in runtime.o.
    if ! grep -qw ___chkstk_darwin "$payload/native/osx-arm64/libSystem.tbd"; then
        fail "payload complete" "libSystem.tbd lacks the Darwin stack probe"; return
    fi
    for f in start.o runtime.o zerocore.o launch.o; do
        if ! is_macho_arm64 "$payload/native/iossimulator-arm64/$f"; then fail "payload complete" "iossimulator-arm64/$f isn't arm64 Mach-O"; return; fi
        if [ "$(macho_platform "$payload/native/iossimulator-arm64/$f")" != 7 ]; then fail "payload complete" "iossimulator-arm64/$f isn't built for the iOS simulator"; return; fi
    done
    if ! grep -q "arm64-ios-simulator" "$payload/native/iossimulator-arm64/libSystem.tbd"; then
        fail "payload complete" "iossimulator-arm64/libSystem.tbd doesn't name arm64-ios-simulator"; return
    fi
    pass "payload complete"
}

# Trims the host's layout (sdk/trim-layout.sh) and builds with the result in a
# clean Ubuntu 24.04: nothing installed, so it must need nothing the layout or
# a stock system lacks. Slow (it traces builds in a container): run it by name.
test_trimmed_layout_builds() {
    local layout=${BFLAT_DIR:-$ROOT/../bflat/layouts/linux-glibc-$HOST_ARCH_NAME} out=$WORK/trimmed size
    LOG=$WORK/trim.log
    if ! sdk/trim-layout.sh "$layout" "$out" > "$LOG" 2>&1; then fail "trimmed layout builds" "trim-layout.sh failed"; return; fi
    size=$(du -sm "$out" | cut -f1)
    if [ "$size" -ge 150 ]; then fail "trimmed layout builds" "$size MB, not under 150"; return; fi
    LOG=$WORK/trim-build.log
    if ! docker run --rm --platform "linux/$DOCKER_ARCH" -v "$ROOT:/w" -v "$out:/bflat:ro" -w /w ubuntu:24.04 bash -c '
            set -e
            P=sdk/ZeroCSharp.Sdk/payload
            F="--stdlib:none --langversion preview --compiler-feature updated-memory-safety-rules --no-reflection -i libc -i libm.so.6"
            B="/bflat/bflat build samples/Strings.cs -r $P/ref/BflatLib.dll -r $P/ref/System.Private.CoreLib.dll $F"
            $B --arch arm64 --ldflags $P/native/linux-arm64/zerocore.o --ldflags "-z nostart-stop-gc" -o /tmp/s-arm64
            $B --arch x64 --ldflags $P/native/linux-x64/zerocore.o --ldflags "-z nostart-stop-gc" -o /tmp/s-x64
            $B --os windows --arch x64 --ldflags "/entry:zero_start $P/native/win-x64/start.obj $P/native/win-x64/runtime.obj $P/native/win-x64/zerocore.obj" -o /tmp/s.exe
            $B --os windows --arch arm64 --ldflags "/entry:zero_start $P/native/win-arm64/start.obj $P/native/win-arm64/runtime.obj $P/native/win-arm64/zerocore.obj" -o /tmp/s-arm64.exe
            /tmp/s-'"$HOST_ARCH_NAME"' > /dev/null' > "$LOG" 2>&1; then
        fail "trimmed layout builds" "building or running in ubuntu:24.04 failed"; return
    fi
    pass "trimmed layout builds ($size MB)"
}

test_host_packages() {
    local rid pkg size listing
    LOG=
    # Checked where the packages are made (Linux CI and the Mac); the Windows
    # job only builds with them.
    if [ "$HOST_OS" = Windows ]; then skip "host packages" "checked on Linux"; return; fi
    for rid in $ZERO_HOSTS; do
        pkg=$FEED/ZeroCSharp.Bflat.$rid.$VERSION.nupkg
        if [ ! -f "$pkg" ]; then fail "host packages" "no $(basename "$pkg")"; return; fi
        size=$(( $(wc -c < "$pkg") / 1000000 ))
        if [ "$size" -ge 100 ]; then fail "host packages" "$(basename "$pkg") is $size MB, not under 100"; return; fi
        # Listed once: grep -q stops reading early, which pipefail counts as a failure.
        listing=$(zip_list "$pkg" | sed 's/^/ /')
        local x=; [ "$rid" = win-x64 ] && x=.exe
        if ! grep -q " tools/bflat/bflat$x\$" <<< "$listing"; then fail "host packages" "$rid: no tools/bflat/bflat$x"; return; fi
        if ! grep -q " tools/bflat/bin/lld$x\$" <<< "$listing"; then fail "host packages" "$rid: no tools/bflat/bin/lld$x"; return; fi
        # The AGPL package must point to its exact source.
        if ! zip_cat "$pkg" "ZeroCSharp.Bflat.$rid.nuspec" | grep -qE 'commit="[0-9a-f]{40}"'; then
            fail "host packages" "$rid: the nuspec doesn't name the fork's commit"; return
        fi
    done
    pass "host packages ($ZERO_HOSTS)"
}

# ---- The native step (Linux hosts) -----------------------------------------

# #480 only fails with the IL scanner enabled (Release).
test_generic_witness() {
    local name="generic static interface dispatch" dir exe form
    can_build "$name" || return
    dir=$(fixture native witness-sample)
    cp samples/SvmRepro.cs "$dir/Program.cs"
    if ! run_in "$dir" witness-sample build -c Release; then fail "$name" "build failed"; return; fi
    exe=$(exe "$dir/bin/Release/$TFM/native")
    if ! "$exe" > "$WORK/witness.out" ||
        ! same_output "$WORK/witness.out" tests/expected/SvmRepro.txt "$WORK/witness.diff"; then
        fail "$name" "wrong visitor output"; return
    fi

    dir=$(fixture generic-witness)
    for form in PROPERTY ACCESSOR DIRECTIVE GROUP PLATFORM LOCAL FIELD INITIALIZER NOALLOC \
        CONSTRUCTOR OPERATOR CONVERSION; do
        if ! run_in "$dir" "witness-$form" build -c Release -p:Case="$form" -p:WarningsAsErrors=ZERO027 ||
            ! "$(exe "$dir/bin/Release/$TFM/Witness")"; then
            fail "$name" "$form failed"; return
        fi
    done

    # The app has no where clause. It inherits the constraint from a
    # different assembly through explicit interface implementation.
    dir=$(fixture app-with-lib witness-inherited)
    cat > "$dir/Geometry/Contracts.cs" <<'EOF'
public interface IMeasure<T> { static abstract int Measure<V>(T value); }
public interface IVisitor { int Size<T,W>(T value) where W : IMeasure<T>; }
public static class Visit
{
    public static int Read<V,T,W>(V visitor, T value)
        where V : struct, IVisitor where W : IMeasure<T> => visitor.Size<T,W>(value);
}
EOF
    cat > "$dir/App/Program.cs" <<'EOF'
using System.Runtime.CompilerServices;
struct Length : IMeasure<string>
{
    public static int Measure<V>(string value) => value.Length;
}
struct Visitor : IVisitor
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    int IVisitor.Size<T,W>(T value) => W.Measure<int>(value);
}
static class Program
{
    public static int Main()
    {
        return Visit.Read<Visitor, string, Length>(new Visitor(), "Ann") == 3 ? 0 : 1;
    }
}
EOF
    if ! run_in "$dir/App" witness-inherited build -c Release ||
        ! "$(exe "$dir/App/bin/Release/$TFM/App")"; then
        fail "$name" "inherited constraint failed"; return
    fi
    pass "$name"
}

test_exception_handling() {
    local name="native try/catch/finally" dir project cfg binary out
    can_build "$name" || return
    for project in csexceptions fsexceptions; do
        dir=$(fixture "$project")
        for cfg in Release Debug; do
            if ! run_in "$dir" "$project-$cfg" build -c "$cfg"; then
                fail "$name" "$project $cfg did not build"; return
            fi
            binary=$(exe "$dir/bin/$cfg/$TFM/$project")
            if ! out=$("$binary") || [ "$(echo "$out" | tr -d '\r')" != PASS ]; then
                fail "$name" "$project $cfg printed '$out'"; return
            fi
        done
    done
    for project in csexceptions fsexceptions; do
        dir=$(fixture "$project" "cleanup-$project")
        cp "sdk/test/fixtures/sequencecleanup/Program.${project:0:2}" "$dir/"
        if ! run_in "$dir" "$project-cleanup" run -c Release || ! grep -q '^PASS' "$LOG"; then
            fail "$name" "$project library enumerator disposal"; return
        fi
        if dotnet_target_usable; then
            if ! run_in "$dir" "$project-cleanup-net" run -p:ZeroTarget=dotnet -c Release || ! grep -q '^PASS' "$LOG"; then
                fail "$name" "$project .NET enumerator disposal"; return
            fi
        fi
    done
    dir=$(fixture csexceptions exceptions-filter)
    if run_in "$dir" exceptions-filter build -p:DefineConstants=FILTER ||
        ! grep -q 'ZERO039.*Filter.*exception filters' "$LOG"; then
        fail "$name" "conditional filter needs a diagnostic"; return
    fi
    if run_in "$dir" exceptions-iterator build -p:DefineConstants=ITERATOR ||
        ! grep -q 'ZERO039.*iterator state machines' "$LOG"; then
        fail "$name" "a suspended iterator needs a diagnostic"; return
    fi
    if run_in "$dir" exceptions-stack build -p:DefineConstants=STACK_BUFFER ||
        ! grep -q 'ZERO039.*StackBuffer.*stackalloc' "$LOG"; then
        fail "$name" "stackalloc in an outlined try needs a diagnostic"; return
    fi
    dir=$(fixture fsexceptions exceptions-sequence)
    if run_in "$dir" exceptions-save-error build -p:ZeroBuildsNative=false -p:DefineConstants=REJECT ||
        ! grep -q 'ZERO035: .*saveError .*array element' "$LOG"; then
        fail "$name" "a caught temporary escaped through an F# array"; return
    fi
    if run_in "$dir" exceptions-sequence build -p:DefineConstants=SEQUENCE ||
        ! grep -q 'ZERO039.*try/with in a sequence' "$LOG"; then
        fail "$name" "a handler that a sequence would ignore needs a diagnostic"; return
    fi
    pass "$name"
}

# The examples of docs/errors/ with ordinary handlers print what the
# pages say, and the ones in a scope leave nothing on the heap.
test_exception_examples() {
    local name="docs examples with try/catch/finally" project dir cfg exe
    can_build "$name" || return
    for project in cserrors fserrors; do
        dir=$(fixture "$project")
        for cfg in Release Debug; do
            if ! run_in "$dir" "$project-$cfg" build -c "$cfg"; then
                fail "$name" "$project $cfg did not build"; return
            fi
            exe=$(exe "$dir/bin/$cfg/$TFM/$project")
            # The message names the whole path of the missing file.
            if ! (cd "$dir" && "$exe") > "$WORK/$project.raw" 2>&1; then
                fail "$name" "$project $cfg failed: $(tail -c 300 "$WORK/$project.raw")"; return
            fi
            sed "s|'[^']*[/\\\\]b\\.txt'|'b.txt'|" "$WORK/$project.raw" > "$WORK/$project.out"
            if ! same_output "$WORK/$project.out" "$dir/expected.txt" "$WORK/$project.diff"; then
                fail "$name" "$project $cfg printed: $(head -c 300 "$WORK/$project.diff")"; return
            fi
        done
    done
    pass "$name"
}

# The guarded loop pass must use the copy with exception handlers.
test_exception_vector() {
    local name="native array loops with exception handlers" dir target action il
    can_build "$name" || return
    if ! command -v clang >/dev/null; then skip "$name" "needs clang"; return; fi
    target=linux-arm64
    action=build
    case "$HOST_RID" in
        linux-*|win-*) target=$HOST_RID; action=run ;;
    esac
    dir=$(fixture native exception-vector)
    sed 's/public static int Main()/public static int Run()/' samples/NBody.cs > "$dir/Program.cs"
    cat >> "$dir/Program.cs" <<'CS'
static class Entry
{
    public static int Main()
    {
        try { throw new FormatException(); }
        catch (FormatException) { return Program.Run(); }
        finally { Console.WriteLine("cleanup ran"); }
    }
}
CS
    il="$dir/obj/Release/$TFM/$target/loops/native.dll"
    if ! run_in "$dir" exception-vector "$action" -c Release -p:ZeroTarget="$target" ||
       ! grep -aq zero_simd_ "$il" || ! grep -aq ExceptionRegion "$il" ||
       { [ "$action" = run ] && ! grep -q 'cleanup ran' "$LOG"; }; then
        fail "$name" "expected a vectorized loop and a working handler"; return
    fi
    # In Debug with explicit optimization, the guarded copy must still
    # contain bflat's embedded portable PDB (MPDB).
    il="$dir/obj/Debug/$TFM/$target/loops/native.dll"
    if ! run_in "$dir" exception-vector-debug build -p:ZeroTarget="$target" -p:ZeroOptimizeFor=Speed ||
       ! grep -aq zero_simd_ "$il" || ! grep -aq MPDB "$il"; then
        fail "$name" "missing guarded loop or embedded Debug symbols"; return
    fi
    pass "$name"
}

test_exception_noalloc() {
    local name="native exception setup under NoAlloc" dir tool methods
    can_build "$name" || return
    dir=$(fixture exception-noalloc)
    # A clean stamp from a build with handlers off must not mask the warning.
    if ! run_in "$dir" noalloc-off build -p:ZeroExceptionHandling=false -p:WarningsAsErrors=ZERO027 ||
       run_in "$dir" noalloc-on build -p:WarningsAsErrors=ZERO027 ||
       ! grep -q 'ZERO027.*Checked.*Work.*exception.*setup' "$LOG"; then
        fail "$name" "expected a first-use allocation diagnostic"; return
    fi
    if ! grep -q 'ZERO027.*WaitChecked.*may wait for a lock.*AcceptedSetup.*ExceptionRegion.Protect' "$LOG"; then
        fail "$name" "accepted first-use allocation masked a wait"; return
    fi
    # Only Work and AcceptedSetup get a recovery point. ScopeOnly has
    # its own cleanup ticket and the step already has Catch.RunStep.
    tool=${NUGET_PACKAGES:-$HOME/.nuget/packages}/zerocsharp.sdk/$VERSION_FOLDER/payload/tools/zero-bitcode/zero-bitcode.dll
    if grep -q 'ZERO027.*Step.MoveNext' "$LOG" ||
       ! methods=$(dotnet "$tool" exception-methods "$dir/obj/Debug/$TFM/Program.dll") ||
       [ "$(echo "$methods" | grep -c '^protect ')" != 2 ]; then
        fail "$name" "unexpected recovery setup for a scope or builder catch"; return
    fi
    # Only the target assembly sees the handler under #if BFLAT.
    if run_in "$dir" noalloc-native build -p:DefineConstants=NATIVE_ONLY -p:WarningsAsErrors=ZERO027 ||
       ! grep -q 'ZERO027.*Checked.*Work.*exception.*setup' "$LOG"; then
        fail "$name" "missed a target-only handler"; return
    fi
    pass "$name"
}

test_exception_interrupt() {
    local name="ordinary catch inside an interrupt" target action dir
    can_build "$name" || return
    if [ "$HOST_RID" = osx-arm64 ] && ! docker info > /dev/null 2>&1; then
        skip "$name" "on a Mac the microcontrollers need Docker, which isn't running"; return
    fi
    dir=$(fixture exception-interrupt)
    action=build
    if command -v qemu-system-arm >/dev/null; then action=run; fi
    for target in pico2 r4; do
        if ! run_in "$dir" "exception-$target" "$action" -p:ZeroTarget="$target" -p:AllowUnsafeBlocks=true -p:WarningsAsErrors=ZERO027 ||
           { [ "$action" = run ] && ! grep -q PASS "$LOG"; }; then
            fail "$name" "$target $action failed"; return
        fi
        if [ "$action" = run ]; then
            if run_in "$dir" "exception-$target-resume" run --no-build -p:ZeroTarget="$target" -- resume ||
               ! grep -q 'Unhandled exception: IndexOutOfRangeException' "$LOG"; then
                fail "$name" "$target lost the interrupt fault after finally"; return
            fi
        fi
    done
    pass "$name ($action)"
}

test_exception_state() {
    local name="generic, temporary and async exception state" dir cfg binary out
    can_build "$name" || return
    dir=$(fixture exception-state)
    for cfg in Release Debug; do
        if ! run_in "$dir" "exception-state-$cfg" build -c "$cfg"; then
            fail "$name" "$cfg build failed"; return
        fi
        binary=$(exe "$dir/bin/$cfg/$TFM/State")
        if ! out=$("$binary" 2>&1) || [ "$(echo "$out" | tr -d '\r')" != PASS ]; then
            fail "$name" "$cfg printed '$out'"; return
        fi
        if run_in "$dir" "exception-state-$cfg-reject" build -c "$cfg" \
            -p:ZeroBuildsNative=false -p:DefineConstants=REJECT; then
            fail "$name" "$cfg accepted a temporary escape through a handler"; return
        fi
        local method
        for method in ReadAfterDisposal SaveError SaveBeforeClear SaveFromFinally FillBorrowed ClearSometimes RejectedFilter; do
            if ! grep -q "ZERO035: .*Program.$method " "$LOG"; then
                fail "$name" "$cfg missing ZERO035 for $method"; return
            fi
        done
        for method in ReadInCatch WriteInFinally; do
            if ! grep -q "ZERO036: .*Program.$method .*stale value reference" "$LOG"; then
                fail "$name" "$cfg missed stale dictionary reference in $method"; return
            fi
        done
    done
    dir=$(fixture exception-scopes)
    for cfg in Release Debug; do
        binary=$(exe "$dir/bin/$cfg/$TFM/Scopes")
        if ! run_in "$dir" "exception-scopes-$cfg" build -c "$cfg" || ! out=$("$binary" 2>&1) ||
           [ "$(echo "$out" | tr -d '\r')" != PASS ]; then
            fail "$name" "WinExe object scope cleanup failed ($cfg): $out"; return
        fi
    done
    local alias
    for alias in OUT_SCOPE REF_SCOPE REF_ALIAS; do
        if run_in "$dir" "exception-$alias" build -p:DefineConstants="$alias" ||
           ! grep -q 'ZERO039.*CopyFromCatch.*Arena.ObjectScope by reference' "$LOG"; then
            fail "$name" "missing scope alias diagnostic ($alias)"; return
        fi
    done
    for alias in LIVE_LASTING LIVE_GUARD; do
        if run_in "$dir" "exception-$alias" build -p:DefineConstants="$alias" ||
           ! grep -q 'ZERO039.*LiveOverride.*allocator override' "$LOG"; then
            fail "$name" "missing allocator override diagnostic ($alias)"; return
        fi
    done
    if run_in "$dir" exception-field build -p:DefineConstants=FIELD_SCOPE ||
       ! grep -q 'ZERO039.*FieldScope.*Arena.ObjectScope.*field' "$LOG"; then
        fail "$name" "missing object scope field diagnostic"; return
    fi
    for alias in GENERIC_FIELD NESTED_FIELD GENERIC_REF; do
        if run_in "$dir" "exception-$alias" build -p:DefineConstants="$alias" ||
           ! grep -q 'ZERO039.*GenericScope.*Arena.ObjectScope' "$LOG"; then
            fail "$name" "missing generic scope diagnostic ($alias)"; return
        fi
    done
    for alias in WRAPPED_SCOPE WRAPPED_CALL; do
        if run_in "$dir" "exception-$alias" build -p:DefineConstants="$alias" ||
           ! grep -q 'ZERO039.*WrappedScope.*struct containing Arena.ObjectScope' "$LOG"; then
            fail "$name" "missing nested object scope diagnostic ($alias)"; return
        fi
    done
    dir=$(fixture exception-exports)
    if ! run_in "$dir" exception-exports run -c Release; then
        fail "$name" "plain async with a named export failed"; return
    fi
    pass "$name"
}

# The #line directives mark the try helper, its caller, an unchanged
# method and the nested try/finally in a referenced assembly.
check_exception_symbols() {
    local name="source lines after exception rewriting" dwarfdump=$1 dir line
    dir=$(fixture exception-library wasm-exception-library)
    if ! run_in "$dir/App" wasm-exception-debug build -p:ZeroTarget=wasm -p:ZeroWasmDebug=true ||
        ! "$dwarfdump" --debug-line "$dir/App/bin/Debug/$TFM/wasm/App.wasm" > "$dir/lines.txt"; then
        fail "$name" "could not inspect WebAssembly debug lines"; return
    fi
    for line in 60101 60102 60103 60104 60105; do
        if ! grep -Eq "^0x[[:xdigit:]]+[[:space:]]+$line[[:space:]]" "$dir/lines.txt"; then
            fail "$name" "missing line $line"; return
        fi
    done
    pass "$name"
}

test_exception_library() {
    local name="exception cleanup across assemblies" dir binary mode expected out
    can_build "$name" || return
    dir=$(fixture exception-library)
    binary=$(exe "$dir/App/bin/Release/$TFM/App")
    # Reuse the same outputs. An opt-out must restore the original IL and
    # enabling it again must select the rewritten copy.
    for mode in default false true; do
        local args=(-c Release)
        expected=handled
        if [ "$mode" != default ]; then args+=("-p:ZeroExceptionHandling=$mode"); fi
        if [ "$mode" = false ]; then expected=escaped; fi
        if ! run_in "$dir/App" "exception-library-$mode" build "${args[@]}"; then
            fail "$name" "build failed ($mode)"; return
        fi
        if ! out=$("$binary") || [ "$(echo "$out" | tr -d '\r')" != "$expected" ]; then
            fail "$name" "$mode printed '$out', expected '$expected'"; return
        fi
    done
    pass "$name"
}

test_native_hello_runs() {
    local name="native hello runs" dir exe out
    can_build "$name" || return
    dir=$(fixture native)
    if ! run_in "$dir" native build; then fail "$name" "dotnet build failed"; return; fi
    exe=$(exe "$dir/bin/Debug/$TFM/native")
    if [ ! -x "$exe" ]; then fail "$name" "no $exe"; return; fi
    out=$("$exe"); if [ "$out" != hi ]; then fail "$name" "printed '$out'"; return; fi
    if ! is_host_program "$exe"; then fail "$name" "not a program for $HOST_RID"; return; fi
    pass "$name"
}

# ELF64, little endian. The program headers are still there after trimming.
# No PT_INTERP (3) or PT_DYNAMIC (2), even on hosts without readelf.
is_static_elf() {
    local offset size count type
    offset=$(od -An -tu8 -j32 -N8 "$1")
    size=$(od -An -tu2 -j54 -N2 "$1")
    count=$(od -An -tu2 -j56 -N2 "$1")
    (( size == 56 && count > 0 )) || return 1
    while (( count > 0 )); do
        type=$(od -An -tu4 -j"$((offset))" -N4 "$1") || return 1
        (( type != 2 && type != 3 )) || return 1
        offset=$((offset + size))
        count=$((count - 1))
    done
}

# The SDK links musl, including for C# and F# cross-builds. Build both
# architectures everywhere. Linux also runs the program for its own CPU.
test_musl() {
    local name="static musl" dir fs cfg arch cpu target exe lib
    can_build "$name" || return
    dir=$(fixture native musl)
    fs=$(fixture fstoplevel musl-fs)
    for cfg in "$dir/native.csproj" "$fs/fstoplevel.fsproj"; do
        sed -i.bak 's|</PropertyGroup>|<ZeroTargets>linux-musl-x64;linux-musl-arm64</ZeroTargets></PropertyGroup>|' "$cfg"
    done
    for cfg in Debug Release; do
        if ! run_in "$dir" musl-$cfg build -c "$cfg"; then fail "$name" "$cfg build failed"; return; fi
        if ! run_in "$fs" musl-fs-$cfg build -c "$cfg"; then fail "$name" "$cfg F# build failed"; return; fi
        for arch in x64 arm64; do
            target=linux-musl-$arch
            cpu=x86-64
            [ "$arch" = arm64 ] && cpu=aarch64
            for exe in "$dir/bin/$cfg/$TFM/$target/native" "$fs/bin/$cfg/$TFM/$target/fstoplevel"; do
                if ! is_elf "$exe" "$cpu"; then fail "$name" "wrong ELF architecture for $exe"; return; fi
                if [ "$cfg" = Release ] && [ "$(byte_at "$exe" 60)" != 0 ]; then fail "$name" "section headers remain in $exe"; return; fi
                if ! is_static_elf "$exe"; then fail "$name" "$exe is not static"; return; fi
            done
        done
        if [ "$HOST_OS" = Linux ]; then
            target=linux-musl-$HOST_ARCH_NAME
            if [ "$("$dir/bin/$cfg/$TFM/$target/native")" != hi ] ||
               [ "$("$fs/bin/$cfg/$TFM/$target/fstoplevel")" != 'Hello, top-level F#!' ]; then
                fail "$name" "$cfg program failed"; return
            fi
        fi
    done
    target=linux-musl-$HOST_ARCH_NAME
    lib="$dir/custom musl"
    mkdir -p "$lib"
    cp "$ROOT/sdk/ZeroCSharp.Sdk/payload/native/$target/"{crt1.o,crti.o,crtn.o,libc.a} "$lib/"
    if ! run_in "$dir" musl-custom build -p:ZeroTarget="$target" "-p:ZeroMuslDir=custom musl" ||
       ! grep -q 'custom musl/libc.a' "$dir/obj/Debug/$TFM/zero-link.$target.args"; then
        fail "$name" "custom musl directory not used"; return
    fi
    mv "$lib/libc.a" "$lib/absent"
    if run_in "$dir" musl-missing build -p:ZeroTarget="$target" "-p:ZeroMuslDir=custom musl" ||
       ! grep -q 'ZeroMuslDir must contain' "$LOG"; then
        fail "$name" "missing custom libc.a was not diagnosed"; return
    fi
    dir=$(fixture nativelib musl-shared)
    if run_in "$dir" musl-shared build -p:ZeroTarget="$target" || ! grep -q 'has no shared libraries' "$LOG"; then
        fail "$name" "NativeLib=Shared was not diagnosed"; return
    fi
    pass "$name"
}

# The two Linux SDK jobs run these once each, on their own CPU.
test_musl_samples() {
    local name="musl samples" target=linux-musl-$HOST_ARCH_NAME sample dir cfg expected
    linux_only "$name" || return
    for sample in Directories Network Threads Fibers Processes Timers Cultures Locales SmallExceptionTrace; do
        dir=$(fixture native "musl-$sample")
        cp "$ROOT/samples/$sample.cs" "$dir/Program.cs"
        cfg=Release
        expected=$ROOT/tests/expected/$sample.txt
        if [ "$sample" = SmallExceptionTrace ]; then
            cfg=Debug
            if [ "$HOST_ARCH_NAME" = x64 ]; then expected=$ROOT/tests/expected/ExceptionTraceOff.txt; fi
        fi
        if ! run_in "$dir" musl-$sample build -p:Nullable=enable -c "$cfg" -p:ZeroTarget="$target"; then fail "$name" "$sample build failed"; return; fi
        LOG=$dir/result
        if ! (cd "$dir" && run_limited 90 "$LOG" "$dir/bin/$cfg/$TFM/$target/native"); then fail "$name" "$sample failed"; return; fi
        # Fibers prints timings.
        if [ "$sample" != Fibers ] && ! same_output "$LOG" "$expected" "$dir/diff"; then
            fail "$name" "$sample: $(cat "$dir/diff")"; return
        fi
    done
    pass "$name"
}


test_musl_archive() {
    local name="musl static archive" dir target=linux-musl-$HOST_ARCH_NAME cpu=aarch64
    can_build "$name" || return
    if ! command -v clang >/dev/null || ! command -v ar >/dev/null; then skip "$name" "needs clang and ar"; return; fi
    [ "$HOST_ARCH_NAME" = x64 ] && cpu=x86_64
    dir=$(fixture linklib-app musl-archive)
    # S leaves out the index. Apple's ar writes an empty one for ELF.
    if ! echo 'int nl_add(int a, int b) { return a+b; }' | clang -target "$cpu-linux-musl" -x c - -c -o "$dir/add.o" ||
       ! ar rcS "$dir/libzlink.a" "$dir/add.o"; then fail "$name" "cannot build the archive"; return; fi
    touch "$dir/libzlink.so"
    if ! run_in "$dir" musl-archive build -p:ZeroTarget="$target" -p:ZeroLibraryPath=.; then fail "$name" "link by name failed"; return; fi
    if [ "$HOST_OS" = Linux ] && [ "$("$dir/bin/Debug/$TFM/$target/linklib-app")" != 'add 5' ]; then fail "$name" "archive call failed"; return; fi
    if run_in "$dir" musl-dynamic build -p:ZeroTarget="$target" -p:ZlinkPath=./libzlink.so || ! grep -q 'requires a static .a' "$LOG"; then
        fail "$name" "shared dependency was not diagnosed"; return
    fi
    dir=$(fixture nativesource musl-source)
    if ! run_in "$dir" musl-source build -p:ZeroTarget="$target" -p:EveryTarget=true; then fail "$name" "native source failed"; return; fi
    if [ "$HOST_OS" = Linux ] && [ "$("$dir/bin/Debug/$TFM/$target/nativesource")" != 'answer: 90' ]; then fail "$name" "native source call failed"; return; fi
    pass "$name"
}


test_cross_targets() {
    local name="cross targets" dir other other_arch
    can_build "$name" || return
    dir=$(fixture native cross)
    # Marshal takes Windows' allocators on Windows (LocalAlloc, CoTaskMemAlloc)
    # and NativeMemory on UEFI, which shares the LLP64 zerocore: the SDK's
    # Zero.Platform.Windows switch must drop the Windows calls there.
    cat > "$dir/Program.cs" <<'EOF'
public static class Program
{
    public static int Main()
    {
        System.Runtime.InteropServices.Marshal.FreeHGlobal(System.Runtime.InteropServices.Marshal.AllocHGlobal(16));
        System.Runtime.InteropServices.Marshal.FreeCoTaskMem(System.Runtime.InteropServices.Marshal.AllocCoTaskMem(16));
        Out.Line("hi");
        return 0;
    }
}
EOF
    if ! run_in "$dir" cross-win build -p:ZeroTarget=win-x64; then fail "$name" "win-x64 build failed"; return; fi
    if ! is_pe "$dir/bin/Debug/$TFM/win-x64/native.exe"; then fail "$name" "native.exe isn't a Windows program"; return; fi
    if ! LC_ALL=C grep -qai 'ole32\.dll' "$dir/bin/Debug/$TFM/win-x64/native.exe"; then fail "$name" "native.exe doesn't import the COM allocator from ole32.dll"; return; fi
    if ! run_in "$dir" cross-win-arm64 build -p:ZeroTarget=win-arm64; then fail "$name" "win-arm64 build failed"; return; fi
    if ! is_pe_for "$dir/bin/Debug/$TFM/win-arm64/native.exe" arm64; then fail "$name" "native.exe isn't a Windows arm64 program"; return; fi
    if [ "$HOST_ARCH_NAME" = x64 ]; then other=linux-arm64; other_arch=aarch64; else other=linux-x64; other_arch=x86-64; fi
    if ! run_in "$dir" cross-linux build -p:ZeroTarget=$other; then fail "$name" "$other build failed"; return; fi
    if ! is_elf "$dir/bin/Debug/$TFM/$other/native" "$other_arch"; then fail "$name" "not an ELF for $other_arch"; return; fi
    for other in x64 arm64; do
        if ! run_in "$dir" cross-uefi-$other build -p:ZeroTarget=uefi-$other; then fail "$name" "uefi-$other build failed"; return; fi
        if ! is_efi_app "$dir/bin/Debug/$TFM/uefi-$other/native.efi" $other; then fail "$name" "native.efi isn't a UEFI application for $other"; return; fi
    done
    pass "$name"
}

# ZeroTarget=android-arm64: an arm64 ELF that Android's loader starts
# (/system/bin/linker64), position-independent (e_type 3, ET_DYN). Built on
# every host; on a Linux arm64 host with Docker it also runs, in a container
# with Android's loader and C library from the repository's android/sysroot,
# as the repository's tests run Android programs on CI.
test_android_target() {
    local name="android target" dir program out
    can_build "$name" || return
    dir=$(fixture native android)
    if ! run_in "$dir" android build -p:ZeroTarget=android-arm64; then fail "$name" "android-arm64 build failed"; return; fi
    program=$dir/bin/Debug/$TFM/android-arm64/native
    if ! is_elf "$program" aarch64; then fail "$name" "not an arm64 ELF"; return; fi
    if [ "$(byte_at "$program" 16)" != 3 ]; then fail "$name" "not position-independent"; return; fi
    if ! grep -aq /system/bin/linker64 "$program"; then fail "$name" "doesn't ask for Android's loader"; return; fi
    if [ "$HOST_OS" = Linux ] && [ "$HOST_ARCH_NAME" = arm64 ] && command -v docker > /dev/null 2>&1; then
        docker image inspect ubuntu:24.04 > /dev/null 2>&1 || docker pull -q ubuntu:24.04 > /dev/null
        out=$(docker run --rm --user "$(id -u):$(id -g)" \
            -v "$ROOT/android/sysroot/system:/system:ro" -v "$ROOT/android/sysroot/linkerconfig:/linkerconfig:ro" \
            -v "$(dirname "$program"):/zero:ro" ubuntu:24.04 /zero/native 2>&1)
        if [ "$out" != hi ]; then fail "$name" "printed '$out' in the Android container"; return; fi
        pass "$name (ran in the Android container)"
        return
    fi
    pass "$name"
}

# ZeroTarget=c64: the first build downloads NativeAOT-LLVM and llvm-mos into
# ZERO_TOOLS_CACHE (zero-bitcode's Tools.cs). A .prg starts with the address it
# loads at, $0801, where BASIC programs start. Linux x64 and Windows x64 run
# the compiler themselves; a Mac runs it in Docker, and Linux arm64 has no
# llvm-mos, which the build says.
test_c64_target() {
    local name="c64 target" dir prg group
    can_build "$name" || return
    dir=$(fixture native c64)
    case "$HOST_RID" in
        linux-x64|win-x64) ;;
        osx-arm64)
            if ! docker info > /dev/null 2>&1; then skip "$name" "on a Mac the C64 needs Docker, which isn't running"; return; fi ;;
        linux-arm64)
            if run_in "$dir" c64 build -p:ZeroTarget=c64; then fail "$name" "the build succeeded on linux-arm64"; return; fi
            if ! grep -q "llvm-mos, the compiler for the 6502, has no build for Linux arm64" "$LOG"; then fail "$name" "no message about Linux arm64"; return; fi
            pass "$name"
            return ;;
        *) skip "$name" "not a host for the C64"; return ;;
    esac
    if ! run_in "$dir" c64 build -p:ZeroTarget=c64; then fail "$name" "dotnet build failed"; return; fi
    prg=$dir/bin/Debug/$TFM/c64/native.prg
    if [ ! -s "$prg" ]; then fail "$name" "no $prg"; return; fi
    if [ "$(head -c 2 "$prg" | od -An -tx1 | tr -d ' \n')" != 0108 ]; then fail "$name" "native.prg doesn't load at \$0801"; return; fi
    # A second build has nothing to do.
    if ! run_in "$dir" c64-again build -p:ZeroTarget=c64 -v:n; then fail "$name" "the second build failed"; return; fi
    if grep -q "c64-bitcode" "$LOG"; then fail "$name" "the second build compiled again"; return; fi
    # The project's options for the C64's stacks and multiplication reach
    # the link, and changing them links again.
    if ! run_in "$dir" c64-options build -p:ZeroTarget=c64 -p:ZeroC64FastMultiply=true -p:ZeroC64ShadowStack=512 -p:ZeroC64StackReserve=768 -v:n; then fail "$name" "the build with C64 options failed"; return; fi
    # The link reads them from a response file (a long command line passes
    # cmd.exe's 8191 characters on Windows).
    if ! grep -q -- "--shadow-stack 512 --stack-reserve 768 --fast-multiply" "$dir/obj/Debug/$TFM/c64/link.args"; then fail "$name" "the C64 options didn't reach the link"; return; fi
    if ! grep -q "c64-link .*@\".*link.args\"" "$LOG"; then fail "$name" "the link didn't read link.args"; return; fi
    # Together the handlers and the Catch.Run integration tests exceed
    # the machine's RAM. Keep each half small enough to run on the C64.
    dir=$(fixture csexceptions c64-exceptions)
    for group in HANDLERS_ONLY CATCH_API_ONLY; do
        if ! run_in "$dir" "c64-$group" build -c Release -p:ZeroTarget=c64 -p:DefineConstants="$group"; then
            fail "$name" "exception handling ($group) did not build"; return
        fi
    done
    pass "$name"
}

# Restore actual packages so missing build assets and references fail here.
test_optional_libraries() {
    local before=$passed
    test_package_apps "compression, cache and HTTP packages" optional http optionalfs
    if [ "$before" != "$passed" ]; then
        local dir
        dir=$(fixture optional cache-escape)
        if run_in "$dir" cache-escape build -c Release -p:DefineConstants=CACHE_ESCAPE ||
            ! grep -q 'ZERO035.*Program.Escape IL_' "$LOG" ||
            ! grep -q 'ZERO035.*Program.EscapeLookup IL_' "$LOG" ||
            ! grep -q 'ZERO036.*Program.UncheckedGet IL_.*CheckedStrings' "$LOG" ||
            ! grep -q 'ZERO036.*Program.UncheckedLookup IL_.*CheckedStrings' "$LOG" ||
            ! grep -q 'ZERO036.*Program.UnverifiedCache IL_' "$LOG"; then
            fail "temporary cache reads" "both escaping reads must be rejected"; return
        fi
        pass "temporary cache reads reject escapes"
        if [ "$HOST_OS" = Darwin ]; then
            dir=$(fixture optional cache-link)
            cat > "$dir/Program.cs" <<'EOF'
using Microsoft.Extensions.Caching.Memory;
using var cache = new MemoryCache(new MemoryCacheOptions());
cache.Set("answer", 42);
return cache.Get<int>("answer") == 42 ? 0 : 1;
EOF
            if ! run_in "$dir" cache-link build -c Release -p:ZeroStripSymbols=false ||
                ! nm "$dir/bin/Release/$TFM/optional" > "$dir/symbols" ||
                ! grep -q 'MemoryCache__' "$dir/symbols" ||
                grep -Eq 'StringStorage|BflatLib_Arena__Create|BflatLib_Catch__Recover' "$dir/symbols"; then
                fail "default cache" "expected unstripped cache code without the string storage runtime"; return
            fi
            pass "default cache omits string storage"
        fi
    fi
    if [ "$before" != "$passed" ] && [ "$HOST_OS" != Windows ] &&
        command -v python3 >/dev/null && openssl version 2>/dev/null | grep -Eq '^OpenSSL [34]\.'; then
        LOG=$WORK/http-pool-tls.log
        if python3 sdk/test/http-pool-tls.py "$WORK/http/bin/Debug/$TFM/http" > "$LOG" 2>&1; then
            pass "HTTPS connection reuse"
        else
            fail "HTTPS connection reuse" "trusted loopback failed"
        fi
    fi
}

test_logging() {
    test_package_apps "JSON Lines logging in C# and F#" logging loggingfs

    local app dir name="logging on .NET 11"
    if ! dotnet_target_usable; then
        skip "$name" "$DOTNET_TARGET_NEEDS"; return
    fi
    for app in logging loggingfs; do
        dir=$(fixture "$app" "$app-net")
        if ! run_in "$dir" "$app-net" run -p:ZeroTarget=dotnet -p:ZeroDotnetTypes=Net ||
            ! grep -q 'logging passed' "$LOG"; then
            fail "$name" "$app failed"; return
        fi
    done
    pass "$name"
}

# What .NET logs, without what is different in a file on Windows: the line end
# is \r\n, also in a JSON text, there are no color codes, and only ASCII is
# the same in the console's character set.
dotnet_log_text() {
    if [ "$HOST_OS" != Windows ]; then cat; return; fi
    LC_ALL=C tr -d '\200-\377' | LC_ALL=C sed -e 's/\\r\\n/\\n/g' -e "s/$(printf '\033')\[[0-9;]*m//g"
}

# One reference, without conditions, works for a native build and on .NET,
# where the package brings Microsoft's own.
test_one_reference() {
    local name="one package reference for native and .NET" dir app brought build
    can_build "$name" || return
    for app in onereference:Logging cachereference:Caching.Memory; do
        brought=Microsoft.Extensions.${app#*:}.dll
        app=${app%%:*}
        dir=$(fixture "$app")
        if ! run_in "$dir" "$app-build" build; then fail "$name" "$app failed to build"; return; fi
        LOG=$WORK/$app-run.log
        if ! run_limited 60 "$LOG" "$(exe "$dir/bin/Debug/$TFM/$app")" ||
            ! same_output "$LOG" "$dir/expected.txt" "$WORK/$app.diff"; then
            fail "$name" "$app printed something else natively"; return
        fi
        dotnet_target_usable || continue

        # Both at once, and .NET's own Task with ZeroDotnetTypes=Net.
        for build in both net; do
            dir=$(fixture "$app" "$app-$build")
            if [ "$build" = both ]; then
                sed "s|<OutputType>|<ZeroTargets>$HOST_RID;dotnet</ZeroTargets><OutputType>|" "$dir/$app.csproj" > "$dir/new" &&
                    mv "$dir/new" "$dir/$app.csproj"
                set -- build
            else
                set -- build -p:ZeroTarget=dotnet -p:ZeroDotnetTypes=Net
            fi
            if ! run_in "$dir" "$app-$build" "$@"; then fail "$name" "$app: the build of $build failed"; return; fi
            if [ ! -f "$dir/bin/Debug/net11.0/$brought" ]; then fail "$name" "$app: $build has no $brought"; return; fi
            LOG=$WORK/$app-$build-run.log
            if ! run_limited 60 "$LOG" dotnet "$dir/bin/Debug/net11.0/$app.dll" ||
                ! same_output "$LOG" "$dir/expected.txt" "$WORK/$app-$build.diff"; then
                fail "$name" "$app: $build printed something else on .NET"; return
            fi
        done
    done
    pass "$name"
    dotnet_target_usable || skip "$name, on .NET" "$DOTNET_TARGET_NEEDS"
}

# IOptions<T>, Get<T> and Bind: what they print is .NET 11's output.
test_options() {
    local name="Microsoft.Extensions.Options in C# and F#" dir app warning
    can_build "$name" || return
    for app in optbinding optextensions optextensionsfs optguide optguidefs; do
        dir=$(fixture "$app")
        if ! run_in "$dir" "$app-build" build; then fail "$name" "$app failed to build"; return; fi
        # OnChange never runs what it is given. F# has one number for all such warnings.
        case "$app" in
            optextensions)   warning='Program.cs([0-9]*,.*warning ZERO043: .*Settings are read once' ;;
            optextensionsfs) warning='Program.fs([0-9]*,.*warning FS0044: .*Settings are read once' ;;
            *)               warning= ;;
        esac
        if [ -n "$warning" ] && ! grep -q "$warning" "$LOG"; then fail "$name" "$app: no warning about OnChange"; return; fi
        if [ -z "$warning" ] && grep -q 'Settings are read once' "$LOG"; then fail "$name" "$app doesn't call OnChange"; return; fi
        LOG=$WORK/$app-run.log
        if ! run_limited 60 "$LOG" "$(exe "$dir/bin/Debug/$TFM/$app")"; then fail "$name" "$app failed to run"; return; fi
        if ! same_output "$LOG" "$dir/expected.txt" "$WORK/$app.diff"; then
            LOG=$WORK/$app.diff; fail "$name" "$app printed something else than on .NET"; return
        fi
    done
    pass "$name"

    # A program that binds nothing is compiled from its source; the next build must see that this has changed.
    name="settings in a class without exception handling"
    dir=$(fixture optplain optplain-steps)
    local step
    for step in Value Options Class Value; do
        if ! run_in "$dir" "optplain-$step" build -p:Step=$step; then fail "$name" "$step failed to build"; return; fi
        LOG=$WORK/optplain-$step-run.log
        if [ $step = Value ]; then echo "port 2525"; else cat "$dir/expected.txt"; fi > "$WORK/optplain-$step.txt"
        if ! run_limited 60 "$LOG" "$(exe "$dir/bin/Debug/$TFM/optplain")" || ! same_output "$LOG" "$WORK/optplain-$step.txt" "$WORK/optplain.diff"; then
            fail "$name" "$step went wrong"; return
        fi
    done
    pass "$name"

    # The build adds nothing to a program that only reads single settings, so a signed one is fine.
    name="single settings in a signed F# library"
    dir=$(fixture optsigned)
    if ! run_in "$dir" optsigned build; then fail "$name" "failed to build"; return; fi
    if [ ! -f "$dir/bin/Debug/$TFM/native/optsigned$HOST_LIB_EXT" ]; then fail "$name" "no library"; return; fi
    pass "$name"

    name="settings in a library field read by a module initializer"
    dir=$(fixture optstartup)
    if ! run_in "$dir/App" optstartup run || ! grep -qE $'^2525\r?$' "$LOG"; then
        fail "$name" "settings metadata was missing at startup"; return
    fi
    pass "$name"

    name="an unused settings overload in a native library"
    if ! run_in "$dir/Overload" optoverload build ||
        [ ! -f "$dir/Overload/bin/Debug/$TFM/native/Overload$HOST_LIB_EXT" ]; then
        fail "$name" "the string overload triggered settings binding"; return
    fi
    pass "$name"

    name="Microsoft.Extensions.Options leaves nothing behind"
    dir=$(fixture optleaks)
    if ! run_in "$dir" optleaks-build build; then fail "$name" "optleaks failed to build"; return; fi
    LOG=$WORK/optleaks-run.log
    if ! run_limited 60 "$LOG" "$(exe "$dir/bin/Debug/$TFM/optleaks")" || ! grep -q '^options leave nothing behind' "$LOG"; then
        fail "$name" "memory grew, or a value was lost"; return
    fi
    pass "$name"

    # The same programs with Microsoft's packages.
    name="Microsoft.Extensions.Options on .NET 11"
    if ! dotnet_target_usable; then skip "$name" "$DOTNET_TARGET_NEEDS"; return; fi
    for app in optbinding optextensions optextensionsfs optguide optguidefs; do
        dir=$(fixture "$app" "$app-net")
        if ! run_in "$dir" "$app-net-build" build -p:ZeroTarget=dotnet; then fail "$name" "$app failed to build for .NET"; return; fi
        LOG=$WORK/$app-net-run.log
        if ! (cd "$dir" && run_limited 60 "$LOG" dotnet run --no-build -p:ZeroTarget=dotnet) ||
            ! same_output "$LOG" "$dir/expected.txt" "$WORK/$app-net.diff"; then
            fail "$name" "$app: expected.txt isn't what .NET prints"; return
        fi
    done
    pass "$name"
}

# ILogger<T> and its console: what they print is .NET 11's output.
test_log_extensions() {
    local name="Microsoft.Extensions.Logging in C# and F#" dir app
    can_build "$name" || return
    for app in logextensions logguide logguidefs; do
        dir=$(fixture "$app")
        if ! run_in "$dir" "$app-build" build; then fail "$name" "$app failed to build"; return; fi
        LOG=$WORK/$app-run.log
        if ! (cd "$dir" && run_limited 60 "$LOG" "$(exe "bin/Debug/$TFM/$app")"); then fail "$name" "$app failed to run"; return; fi
        if ! same_output "$LOG" "$dir/expected.txt" "$WORK/$app.diff"; then
            LOG=$WORK/$app.diff; fail "$name" "$app printed something else than on .NET"; return
        fi
    done
    LOG=$WORK/logextensions-error.log
    if ! "$(exe "$WORK/logextensions/bin/Debug/$TFM/logextensions")" error 2> "$LOG" | grep -q 'on standard output' ||
        ! grep -q 'on standard error' "$LOG" || grep -q 'on standard output' "$LOG"; then
        fail "$name" "LogToStandardErrorThreshold"; return
    fi
    pass "$name"

    name="Microsoft.Extensions.Logging leaves nothing behind"
    dir=$(fixture logleaks)
    if ! run_in "$dir" logleaks-build build; then fail "$name" "logleaks failed to build"; return; fi
    LOG=$WORK/logleaks-run.log
    if ! run_limited 60 "$LOG" "$(exe "$dir/bin/Debug/$TFM/logleaks")" || ! grep -q '^logging leaves nothing behind' "$LOG"; then
        fail "$name" "memory grew"; return
    fi
    if ! grep -q '^passed on True' "$LOG"; then fail "$name" "a message wasn't passed on"; return; fi
    if ! grep -qE $'^early order [0-9]+\r?$' "$LOG"; then fail "$name" "an object lost what it made while it was logged in a scope"; return; fi
    if ! grep -q '^order 1|order 1 as x|line 2|own error 1.5|asked for own3' "$LOG" || ! grep -q '^20 errors in the writer' "$LOG"; then
        fail "$name" "the program's own code lost what it kept"; return
    fi
    if ! grep -q '"State":{"D":"NaN","F":"-Infinity"' "$LOG"; then fail "$name" "NaN in JSON"; return; fi
    if [ "$(tr -d '\r' < "$LOG" | grep -cE '^      thread [0-3] [0-9]+$')" != 4000 ]; then fail "$name" "threads cut each other's lines"; return; fi
    pass "$name"

    # A private enum prints its number: the build says so, also where generic
    # code logs it, but not for one that generic code never logs.
    name="Microsoft.Extensions.Logging of private enums"
    dir=$(fixture logguide loghidden)
    cat > "$dir/Program.cs" <<'EOF'
using System.Collections.Generic;
using Microsoft.Extensions.Logging;

Shop.Run(LoggerFactory.Create(b => b.AddConsole()).CreateLogger("Hidden"));

static class Shop
{
    enum Direct { None, One }
    enum Value { None, One }
    enum Item { None, One }
    enum Kept { None, One }
    enum Box { None, One }
    enum Silent { None, One }

    static void Note<T>(ILogger log, T value) => Pass(log, value);
    static void Pass<T>(ILogger log, T value) => log.LogInformation("note {A}", value);
    static void All<T>(ILogger log, List<T> values) => log.LogInformation("all {A}", values);
    static void Many<T>(ILogger log, T value) => log.LogInformation("many {A}{B}{C}{D}{E}{F}{G}", 0, 0, 0, 0, 0, 0, value);
    static bool Same<T>(ILogger log, T a, T b) { log.LogInformation("same"); return EqualityComparer<T>.Default.Equals(a, b); }

    sealed class Holds<T>(T value) { public void Write(ILogger log) => log.LogInformation("holds {A}", value); }

    public static void Run(ILogger log)
    {
        log.LogInformation("direct {A}", Direct.One);
        Note(log, Value.One);
        All(log, new List<Item> { Item.One });
        Many(log, Kept.One);
        new Holds<Box>(Box.One).Write(log);
        Same(log, Silent.One, Silent.None);
    }
}
EOF
    if ! run_in "$dir" loghidden run || ! grep -q 'holds 1' "$LOG"; then fail "$name" "loghidden failed"; return; fi
    local hidden
    for hidden in Direct Value Item Kept Box; do
        if ! grep -q "ZERO038.*Shop.$hidden" "$LOG"; then fail "$name" "no ZERO038 for $hidden"; return; fi
    done
    if grep -q "ZERO038.*Shop.Silent" "$LOG"; then fail "$name" "ZERO038 for an enum that isn't logged"; return; fi
    pass "$name"

    # A provider that keeps everything finds it unharmed after the scope.
    name="Microsoft.Extensions.Logging in a temporary scope"
    dir=$(fixture logscope)
    if ! run_in "$dir" logscope-build build; then fail "$name" "logscope failed to build"; return; fi
    # Only the logger that may keep its messages is warned about.
    if ! grep -q "Program.cs([0-9]*,.*warning ZERO042: Kept gets a copy" "$LOG" || grep 'warning ZERO042' "$LOG" | grep -vq 'ZERO042: Kept '; then
        fail "$name" "the warning ZERO042"; return
    fi
    LOG=$WORK/logscope-run.log
    if ! run_limited 60 "$LOG" "$(exe "$dir/bin/Debug/$TFM/logscope")"; then fail "$name" "logscope failed to run"; return; fi
    grep -v '^         at ' "$LOG" > "$WORK/logscope.txt" # code addresses
    if ! same_output "$WORK/logscope.txt" "$dir/expected.txt" "$WORK/logscope.diff"; then
        LOG=$WORK/logscope.diff; fail "$name" "a value was lost with the scope"; return
    fi
    local refused what
    for refused in 'VALUE:value of type Line' 'MANY:array of values' 'DIRECT:ILogger.Log' 'BEGIN:LoggerExtensions.BeginScope' \
        'ENABLED:may call Kept.IsEnabled' 'INHERITED:may call Curious.IsEnabled' 'BASE:may call Asks.IsEnabled' \
        'GENERICBASE:may call Remembers`1.IsEnabled' \
        'DEFAULT:may call ICurious.' 'GENERIC:value of type T' 'ADDRESS:s_kept' 'ADDRESSLOCAL:address-taken' \
        'ADDRESSLOGGED:a logged address' 'ADDRESSNULLABLE:a logged address' 'ADDRESSEVENT:a logged address' \
        'ADDRESSNAMED:a logged address' 'ADDRESSPASSED:a logged address' 'ADDRESSENTRY:a logged address' 'ADDRESSLATER:a logged address' \
        'EVENTNUMBER:s_event' 'EVENTMADE:s_event'; do
        what=${refused#*:}
        refused=${refused%%:*}
        if run_in "$dir" "logscope-$refused" build -p:DefineConstants="$refused" ||
            ! grep -Eq "ZERO03[56]: Work.(Refused|Pass) .*$what" "$LOG"; then
            fail "$name" "$refused wasn't refused"; return
        fi
    done
    # A library's scope is checked again with the program's loggers.
    dir=$(fixture loglibrary)
    if ! run_in "$dir/App" loglibrary run || ! grep -q "order 7, asked in the library" "$LOG"; then fail "$name" "loglibrary failed"; return; fi
    # Each logger that may keep its messages is warned about once, whichever project its base is in.
    if [ "$(grep -o 'ZERO042: [A-Za-z]*' "$LOG" | sort -u | tr '\n' ' ')" != "ZERO042: Finished ZERO042: Overrides " ]; then
        fail "$name" "the warnings ZERO042 of loglibrary"; return
    fi
    if run_in "$dir/App" loglibrary-refused build -p:DefineConstants=KEEPS ||
        ! grep -q 'ZERO036: Work.Send .*may call Mine.IsEnabled' "$LOG"; then
        fail "$name" "a library asked a logger that keeps what it makes"; return
    fi
    # Its generic code logs the enums of an F# program by name.
    dir=$(fixture loglibrary loglibraryfs)
    if ! run_in "$dir/AppFSharp" loglibraryfs run || ! grep -q "note Red" "$LOG" || ! grep -q "note Small, Large" "$LOG"; then
        fail "$name" "an F# enum that a library logs lost its name"; return
    fi
    # That program doesn't name the logging package anywhere.
    if ! grep -q 'ZERO042: Quiet ' "$LOG"; then fail "$name" "no ZERO042 for a logger with a library's base"; return; fi
    pass "$name"

    name="Microsoft.Extensions.Logging on WebAssembly"
    if [ "$HOST_OS" = Darwin ] && ! docker info > /dev/null 2>&1; then
        skip "$name" "WebAssembly needs Docker on macOS"
    else
        dir=$(fixture logguide logguide-wasm)
        if ! run_in "$dir" logguide-wasm run -p:ZeroTarget=wasm || ! grep -q 'Order 42 sent to Alice' "$LOG"; then
            fail "$name" "the WASI program failed"; return
        fi
        pass "$name"
    fi

    # The same programs with Microsoft's packages.
    name="Microsoft.Extensions.Logging on .NET 11"
    if ! dotnet_target_usable; then skip "$name" "$DOTNET_TARGET_NEEDS"; return; fi
    for app in logextensions logguide logguidefs; do
        dir=$(fixture "$app" "$app-net")
        if ! run_in "$dir" "$app-net-build" build -p:ZeroTarget=dotnet; then fail "$name" "$app failed to build for .NET"; return; fi
        LOG=$WORK/$app-net-run.log
        if ! (cd "$dir" && run_limited 60 "$LOG" dotnet run --no-build -p:ZeroTarget=dotnet); then fail "$name" "$app failed on .NET"; return; fi
        dotnet_log_text < "$LOG" > "$LOG.text"
        dotnet_log_text < "$dir/expected.txt" > "$LOG.expected"
        if ! same_output "$LOG.text" "$LOG.expected" "$WORK/$app-net.diff"; then
            fail "$name" "$app: expected.txt isn't what .NET prints: $(head -c 400 "$WORK/$app-net.diff")"; return
        fi
    done
    pass "$name"
}

test_script() {
    test_package_apps "ZeroScript package" script

    # Also consume the net11.0 asset in a plain .NET project without the zero SDK.
    if has_dotnet_11; then
        local dir name="ZeroScript on .NET 11"
        dir=$(fixture script script-net)
        cat > "$dir/script.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net11.0</TargetFramework>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="ZeroCSharp.Script" Version="$VERSION" />
  </ItemGroup>
</Project>
EOF
        if ! run_in "$dir" script-net run || ! grep -q "ZeroScript passed" "$LOG"; then
            fail "$name" "the .NET program failed"; return
        fi
        pass "$name"
    fi
}

test_configuration() {
    local dir app name="configuration on .NET 11"
    local -x ZERO_CONFIG_TEST_Server__Port=3000 ZERO_CONFIG_TEST_Nested__Value=a=b
    test_package_apps "Configuration package" configuration configurationfs

    # Run the same assertions against Microsoft's providers.
    if has_dotnet_11; then
        dir=$(fixture configuration configuration-net)
        cat > "$dir/configuration.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net11.0</TargetFramework>
  </PropertyGroup>
  <ItemGroup>
    <FrameworkReference Include="Microsoft.AspNetCore.App" />
  </ItemGroup>
</Project>
EOF
        if ! run_in "$dir" configuration-net run || ! grep -q "configuration passed" "$LOG"; then
            fail "$name" "the reference program failed"; return
        fi
        pass "$name"
    fi

    # The package itself, which brings those providers on .NET. They read
    # .NET's own streams, so the program must use those too.
    name="configuration with ZeroTarget=dotnet"
    if ! dotnet_target_usable; then skip "$name" "$DOTNET_TARGET_NEEDS"; return; fi
    for app in configuration configurationfs; do
        dir=$(fixture "$app" "$app-dotnet")
        if ! run_in "$dir" "$app-dotnet" run -p:ZeroTarget=dotnet -p:ZeroDotnetTypes=Net ||
            ! grep -q "passed" "$LOG"; then
            fail "$name" "$app failed"; return
        fi
    done
    pass "$name"
}

# The dependency injection container: its output is Microsoft's container's on
# .NET 11, scopes free what they made, and a registration that can't work
# stops the build.
test_injection() {
    local name="dependency injection in C# and F#" dir app kind line
    can_build "$name" || return
    for app in injection injectionopen injectionguide injectionguidefs; do
        dir=$(fixture "$app")
        if ! run_in "$dir" "$app-build" build; then fail "$name" "$app failed to build"; return; fi
        LOG=$WORK/$app-run.log
        if ! (cd "$dir" && run_limited 60 "$LOG" "$(exe "bin/Debug/$TFM/$app")"); then fail "$name" "$app failed to run"; return; fi
        if ! same_output "$LOG" "$(injection_expected "$app")" "$WORK/$app.diff"; then
            LOG=$WORK/$app.diff; fail "$name" "$app printed something else than on .NET"; return
        fi
    done
    pass "$name"
    test_package_apps "dependency injection in F# and in a server" injectionfs injectionopenfs injectionhttp

    name="dependency injection leaves nothing behind"
    dir=$(fixture injectionleaks)
    if ! run_in "$dir" injectionleaks-build build; then fail "$name" "injectionleaks failed to build"; return; fi
    for kind in plain throws constructor dispose missing ambiguous captive cycle rebuild async nested \
        fibers handed file filefails lazy lazyoutlives outlives deep fibercloses \
        fibercatches threads shared race home writer keptlambda; do
        LOG=$WORK/injectionleaks-$kind.log
        if ! (cd "$dir" && run_limited 60 "$LOG" "$(exe "bin/Debug/$TFM/injectionleaks")" "$kind" 2000); then
            fail "$name" "$kind"; return
        fi
    done
    pass "$name"

    name="objects stored in a try, next to the container"
    dir=$(fixture objectsintry)
    # An array literal is a statement for each element.
    { echo 'static class Many { public static int Count() { try { string[][] rows = new string[1][]; rows[0] = new[] {'
      awk 'BEGIN { for (i = 0; i < 12000; i++) printf "\"s%d\",\n", i }'
      echo '}; return rows[0].Length; } catch { return 0; } } }'; } > "$dir/Many.cs"
    echo 'if (Many.Count() != 12000) Console.WriteLine("wrong count");' > "$dir/last" &&
        awk -v last="$(cat "$dir/last")" '/^class Clock/ { print last } { print }' "$dir/Program.cs" > "$dir/new" && mv "$dir/new" "$dir/Program.cs"
    # Release leaves values on the stack that Debug keeps in locals.
    for kind in Debug Release; do
        if ! run_in "$dir" "objectsintry-$kind-build" build -c "$kind"; then fail "$name" "the $kind build failed"; return; fi
        LOG=$WORK/objectsintry-$kind-run.log
        if ! run_limited 60 "$LOG" "$(exe "$dir/bin/$kind/$TFM/objectsintry")" ||
            ! same_output "$LOG" "$dir/expected.txt" "$WORK/objectsintry.diff"; then
            fail "$name" "the $kind build printed something else"; return
        fi
    done
    pass "$name"

    name="dependency injection errors"
    dir=$(fixture injectionguide injection-errors)
    sed -i.bak 's/sealed class ShopClock/abstract class ShopClock/' "$dir/Program.cs"
    if run_in "$dir" injection-abstract build; then fail "$name" "an abstract class was accepted"; return; fi
    if ! grep -q "error ZERO041: Cannot instantiate implementation type 'ShopClock' for service type 'IClock'" "$LOG"; then
        fail "$name" "no ZERO041 for an abstract class"; return
    fi
    dir=$(fixture injection injection-lifetime)
    for kind in SCOPE_OUT SCOPE_REF SCOPE_FIELD SCOPE_STATIC SCOPE_ALIAS SCOPE_HOLDER SCOPE_CAPTURE \
                SCOPE_SAVE SCOPE_IDENTITY SCOPE_FORWARD SCOPE_ARRAY BOX_ARRAY BOX_FIELD BOX_STEP BOX_CAPTURE \
                BOX_LOCAL BOX_SWITCH BOX_SETTER BOX_EXCHANGE BOX_ALIAS BOX_PARAMETER BOX_ELEMENT \
                BOX_BRANCH BOX_BEFORE BOX_POINTER BOX_POINTED BOX_CLOSED BOX_MADE \
                BOX_THROW BOX_BETWEEN BOX_JAGGED BOX_CAST BOX_ALIAS_IF BOX_ALIAS_CALL BOX_STEP_ALIAS \
                BOX_WRAPPER BOX_WRAPPED BOX_HELD BOX_WHOLE BOX_CONDITION BOX_READ BOX_STEP_GENERIC BOX_CONSTRAINT \
                BOX_TYPED BOX_ITEM BOX_FIRST BOX_LOCK BOX_PASSED BOX_DELEGATE BOX_RAW BOX_ALL \
                BOX_OUT BOX_REF BOX_FINALLY BOX_PROPERTY BOX_SESSION BOX_RETRY BOX_GETTER \
                BOX_INNER_FINALLY BOX_GENERIC_CAST BOX_TAKEN BOX_FORWARD BOX_ARRAY_WRAPPER \
                BOX_RECAST BOX_RECAST_GETTER BOX_FRESH BOX_LAZY BOX_CLEANUP \
                BOX_DISPOSE BOX_HELPER_FIELD BOX_PROPERTY_ARRAY BOX_CHAIN BOX_PARTIAL \
                BOX_USING BOX_HOLDER_ARRAY BOX_FACTORY_ARRAY BOX_INTERFACE BOX_SERVICE; do
        # Release keeps the values on the stack.
        case $kind in BOX_LOCAL|BOX_SETTER|BOX_BRANCH|BOX_BETWEEN|BOX_READ) app=Release ;; *) app=Debug ;; esac
        if run_in "$dir" "injection-$kind" build -c "$app" -p:Case="$kind" ||
           ! grep -q 'ZERO039.*Indirect.*Recover.*ServiceScope' "$LOG"; then
            fail "$name" "missing service scope lifetime diagnostic ($kind)"; return
        fi
    done
    # In F# an array of objects may get anything but a scope, whichever branch it comes from.
    dir=$(fixture injectionfs injection-fsarray)
    cat > "$dir/Program.fs" <<'EOF'
module Program
open System
open Microsoft.Extensions.DependencyInjection

let provider = ServiceCollection().BuildServiceProvider()

#if BRANCH
let refused (kept: obj[]) (some: bool) =
    try
        kept[0] <- (if some then box (provider.CreateScope()) else box 5)
        failwith "after"
    with _ -> Console.WriteLine "handled"
refused (Array.zeroCreate 1) true
#endif
#if FLIPPED
let refused (kept: obj[]) (some: bool) =
    try
        kept[0] <- (if some then box 5 else box (provider.CreateScope()))
        failwith "after"
    with _ -> Console.WriteLine "handled"
refused (Array.zeroCreate 1) false
#endif
#if NAMED
let refused (kept: obj[]) =
    try
        let scopes = Array.init 1 (fun _ -> box (provider.CreateScope()))
        kept[0] <- box (scopes[0] :?> IServiceScope)
        failwith "after"
    with _ -> Console.WriteLine "handled"
refused (Array.zeroCreate 1)
#endif
#if ELEMENT
let refused (kept: obj[]) =
    try
        let scopes = Array.init 2 (fun _ -> provider.CreateScope() :> IServiceScope)
        kept[0] <- box scopes[0]
        failwith "after"
    with _ -> Console.WriteLine "handled"
refused (Array.zeroCreate 1)
#endif
#if RETRY
let rec retry count (factory: unit -> 'T) =
    try factory ()
    with ex -> if count = 0 then raise ex else retry (count - 1) factory
let mutable kept: obj = null
let refused () =
    try
        kept <- box (retry 1 (fun () -> provider.CreateScope()))
        failwith "after"
    with _ -> Console.WriteLine(isNull (kept :?> IServiceScope).ServiceProvider)
refused ()
#endif
#if PROPERTY
let mutable kept: obj = null
let refused () =
    try
        kept <- provider.CreateScope()
        failwith "after"
    with _ -> Console.WriteLine(isNull (kept :?> IServiceScope).ServiceProvider)
refused ()
#endif
#if TUPLE
let openBoth () = (provider.CreateScope() :> IServiceScope), DateTime.Now.Year
type Holder(scope: IServiceScope) =
    member _.Scope = scope
type Keeper() =
    let mutable kept: obj = null
    member _.refused () =
        try
            let scope, year = openBoth ()
            kept <- Holder scope
            failwith (string year)
        with _ -> Console.WriteLine(isNull (kept :?> Holder).Scope.ServiceProvider)
Keeper().refused ()
#endif
#if OPTION
let tryOpen () = if DateTime.Now.Year > 1 then Some (provider.CreateScope() :> IServiceScope) else None
type Holder(scope: IServiceScope) =
    member _.Scope = scope
type Keeper() =
    let mutable kept: obj = null
    member _.refused () =
        try
            match tryOpen () with
            | Some scope -> kept <- Holder scope
            | None -> ()
            failwith "after"
        with _ -> Console.WriteLine(isNull (kept :?> Holder).Scope.ServiceProvider)
Keeper().refused ()
#endif

type Color = Red = 0 | Blue = 1
type Point = { X: int }

let allowed (kept: obj[]) (some: bool) (name: string) (stream: IO.Stream) (owned: IDisposable[]) =
    try
        kept[0] <- box (if some then 5 else 6)
        kept[1] <- (if some then box 5 else box "text")
        kept[2] <- box name
        kept[3] <- box Color.Blue
        kept[4] <- box { X = 1 }
        kept[5] <- box (name.ToUpper())
        kept[6] <- null
        kept[7] <- (match name with "a" -> box 1.5 | "b" -> box 'c' | _ -> box [ 1; 2 ])
        kept[8] <- box (if some then name else "none")
        kept[9] <- box [| 1 |]
        kept[10] <- obj ()
        kept[11] <- kept[0]
        kept[12] <- box (stream :> IDisposable)
        owned[0] <- owned[1]
        kept[10] <- box owned[0]
        failwith "after"
    with e -> Console.WriteLine(e.Message + " " + string kept[0] + string kept[1] + string kept[2] + string kept[5] + string (isNull kept[6]) + string kept[11])

allowed (Array.zeroCreate 13) true "ann" (new IO.MemoryStream()) (Array.zeroCreate 2)

type Fake() =
    interface IServiceScope with
        member _.ServiceProvider = null
        member _.Dispose() = ()
let own (kept: IServiceScope[]) =
    try
        kept[0] <- null
        kept[1] <- (new Fake() :> IServiceScope)
        failwith "own scopes"
    with e -> Console.WriteLine e.Message
own (Array.zeroCreate 2)
EOF
    if ! run_in "$dir" injection-fsarray run || ! grep -q "after 55annANNTrue5" "$LOG" || ! grep -q "own scopes" "$LOG"; then fail "$name" "an F# array of objects in a try failed"; return; fi
    for kind in BRANCH FLIPPED ELEMENT NAMED TUPLE OPTION PROPERTY RETRY; do
        if run_in "$dir" "injection-fsarray-$kind" build -p:DefineConstants="$kind" || ! grep -q 'ZERO039.*refused.*ServiceScope' "$LOG"; then
            fail "$name" "an F# store of a scope was accepted ($kind)"; return
        fi
    done
    # The same in C#, which stores with another instruction.
    dir=$(fixture injectionguide injection-csarray)
    cat > "$dir/Program.cs" <<'EOF'
using System;
using Microsoft.Extensions.DependencyInjection;

var provider = new ServiceCollection().BuildServiceProvider();
Arrays.Fill(provider, new object?[8], new IDisposable?[1], args.Length == 0, new Plugin());

class Plugin { }
struct Holder(ServiceScope scope) { public ServiceScope Scope = scope; }

static class Arrays
{
    static object Compute() => new System.IO.MemoryStream();

    public static void Fill(ServiceProvider provider, object?[] kept, IDisposable?[] owned, bool some, Plugin plugin)
    {
        try
        {
#if BRANCH
            kept[0] = some ? (object)provider.CreateScope() : 5;
#elif CAST
            object scope = provider.CreateScope();
            kept[0] = (IServiceScope)scope;
#elif NULLED
            IServiceScope? scope = provider.CreateScope();
            kept[0] = (object?)scope ?? "none";
#elif TYPED
            owned[0] = some ? null : provider.CreateScope();
#elif TYPEDNULL
            IServiceScope? scope = provider.CreateScope();
            owned[0] = (IDisposable?)scope ?? owned[0];
#elif ASSIGNED
            object opened;
            kept[0] = opened = provider.CreateScope();
#elif HOLDER
            kept[0] = new Holder { Scope = provider.CreateScope() };
#elif HOLDERMADE
            kept[0] = new Holder(provider.CreateScope());
#endif
            kept[0] = some ? (object)5 : "text";
            for (int i = 1; i < 3; i++) kept[i] = new object();
            kept[3] = kept[0];
            kept[4] = (object?)(some ? "ann" : null);
            object last;
            kept[5] = plugin;
            kept[6] = last = "last";
            kept[7] = kept[4] as string ?? "none";
            // Values that are only known to be an object.
            object value = kept[0]!;
            kept[0] = value ?? "none";
            kept[0] = value ?? throw new ArgumentNullException();
            kept[0] = value == null ? "none" : value;
            kept[6] = last = Compute();
            owned[0] = (IDisposable)Compute();
            owned[0] = Compute() as IDisposable;
            owned[0] = some ? null : owned[0];
            owned[0] = some ? plugin as IDisposable : new System.IO.MemoryStream();
            owned[0] = plugin as IDisposable;
            owned[0] = (IDisposable)(object)new System.IO.MemoryStream();
            throw new InvalidOperationException("after");
        }
        catch (InvalidOperationException e) { Console.WriteLine(e.Message + " " + kept[0] + kept[3] + kept[4] + (kept[1] == kept[2])); }
    }
}
EOF
    if ! run_in "$dir" injection-csarray run || ! grep -q "after 55annFalse" "$LOG"; then fail "$name" "a C# array of objects in a try failed"; return; fi
    for kind in BRANCH CAST NULLED TYPED TYPEDNULL ASSIGNED HOLDER HOLDERMADE; do
        if run_in "$dir" "injection-csarray-$kind" build -p:DefineConstants="$kind" || ! grep -q 'ZERO039.*Fill.*ServiceScope' "$LOG"; then
            fail "$name" "a scope went into a C# array ($kind)"; return
        fi
    done
    dir=$(fixture injectionguide injection-boxed)
    cat >> "$dir/Program.cs" <<'EOF'
static class Scopes
{
    public static void Typed(ServiceProvider provider)
    {
        using IServiceScope scope = provider.CreateScope();
    }
    public static void Plain(ServiceProvider provider)
    {
        using var scope = provider.CreateScope();
        ServiceScope other = provider.CreateScope();
        Action close = other.Dispose;
        close();
    }
}
EOF
    if ! run_in "$dir" injection-boxed build; then fail "$name" "an IServiceScope variable stopped the build"; return; fi
    line=$(grep -n "using IServiceScope scope" "$dir/Program.cs" | cut -d: -f1)
    if ! grep -q "Program.cs($line,.*warning ZERO040: " "$LOG"; then
        fail "$name" "no ZERO040 for a scope kept as an IServiceScope"; return
    fi
    if grep "warning ZERO040" "$LOG" | grep -vq "Program.cs($line,"; then
        fail "$name" "ZERO040 for a scope that isn't boxed"; return
    fi
    # Nothing changed: it warns again, and as an error it fails every build.
    if ! run_in "$dir" injection-boxed-again build || ! grep -q "warning ZERO040: " "$LOG"; then
        fail "$name" "the second build didn't give ZERO040"; return
    fi
    for again in error error-again; do
        if run_in "$dir" injection-boxed-$again build -warnaserror:ZERO040 || ! grep -q "error ZERO040: " "$LOG"; then
            fail "$name" "ZERO040 as an error didn't stop the build ($again)"; return
        fi
    done
    dir=$(fixture injectionguide injection-spans)
    cat >> "$dir/Program.cs" <<'EOF'
static class Lists
{
    public static System.Collections.Generic.IEnumerable<T>? All<T>(IServiceProvider provider)
        where T : allows ref struct => provider.GetService<System.Collections.Generic.IEnumerable<T>>();
}
EOF
    if run_in "$dir" injection-spans build; then fail "$name" "a list of what may be a span was accepted"; return; fi
    if ! grep -q "error ZERO041: .*a list of services can't be of T, which 'allows ref struct'" "$LOG"; then
        fail "$name" "no ZERO041 for a list of what may be a span"; return
    fi
    # IEndless<int> needs IEndless<List<int>>, which needs IEndless<List<List<int>>>...
    # The build stops somewhere, and so must the program. (.NET's stack overflows.)
    dir=$(fixture injectionguide injection-endless)
    cat >> "$dir/Program.cs" <<'EOF'
interface IEndless<T> { }
sealed class Endless<T>(IEndless<System.Collections.Generic.List<T>> next) : IEndless<T>
{
    public IEndless<System.Collections.Generic.List<T>> Next => next;
}
static class Registrations
{
    public static void Ask()
    {
        var services = new ServiceCollection();
        services.AddSingleton(typeof(IEndless<>), typeof(Endless<>));
        services.BuildServiceProvider().GetRequiredService<IEndless<int>>();
    }
}
EOF
    sed -i.bak 's/^var services = .*/Registrations.Ask();&/' "$dir/Program.cs"
    for kind in list array; do
        if ! run_in "$dir" injection-endless-$kind build; then fail "$name" "a service that needs ever longer types failed to build ($kind)"; return; fi
        LOG=$WORK/injection-endless-$kind-run.log
        if run_limited 60 "$LOG" "$(exe "$dir/bin/Debug/$TFM/injectionguide")" ||
            ! grep -q "Unable to resolve service for type 'IEndless" "$LOG"; then
            fail "$name" "a service that needs ever longer types didn't fail ($kind)"; return
        fi
        sed -i.bak 's/System.Collections.Generic.List<T>/T[]/g' "$dir/Program.cs"
    done
    # A class whose typeof isn't where it is registered: the build can't know it.
    dir=$(fixture injectionguide injection-unknown)
    cat >> "$dir/Program.cs" <<'EOF'
static class Registrations
{
    static readonly Type[] s_types = [typeof(Store)];
    public static void Add(IServiceCollection services) => services.AddScoped(typeof(IStore), s_types[0]);
}
EOF
    sed -i.bak 's/^var services = .*/&Registrations.Add(services);/' "$dir/Program.cs"
    if ! run_in "$dir" injection-unknown build; then fail "$name" "the program with an unknown class failed to build"; return; fi
    LOG=$WORK/injection-unknown-run.log
    if run_limited 60 "$LOG" "$(exe "$dir/bin/Debug/$TFM/injectionguide")" ||
        ! grep -q "The build doesn't know the constructors of the class registered for 'IStore'" "$LOG"; then
        fail "$name" "a class the build didn't see was accepted"; return
    fi
    # The rewritten program keeps its source lines: messages after it name one.
    dir=$(fixture injectionguide injection-lines)
    cat >> "$dir/Program.cs" <<'EOF'
static class Round
{
    public static string s_saved = "";
    public static void Save(int number)
    {
        using var round = Temporary.Open();
        s_saved = "number " + number;
    }
}
EOF
    sed -i.bak 's/^Arena work = Arena.Create();/Round.Save(1);&/' "$dir/Program.cs"
    if run_in "$dir" injection-lines build; then fail "$name" "a kept temporary text was accepted"; return; fi
    line=$(grep -n 's_saved = "number' "$dir/Program.cs" | cut -d: -f1)
    if ! grep -q "Program.cs($line[,)].*ZERO03[56]" "$LOG"; then fail "$name" "no line number after the rewriting"; return; fi
    dir=$(fixture injectionguide injection-gpu)
    if run_in "$dir" injection-gpu build -p:ZeroGpu=Metal || ! grep -q "error ZERO034: ZeroCSharp.DependencyInjection can't be used" "$LOG"; then
        fail "$name" "a project with GPU kernels wasn't refused"; return
    fi
    # Without variance in interface calls, as on the Uno R4, delegates are still converted.
    dir=$(fixture injectionguide injection-novariance)
    cat > "$dir/Program.cs" <<'EOF'
using System;
using System.Collections.Generic;
using Microsoft.Extensions.DependencyInjection;

Func<string> text = () => "a text";
Action<IComparable> print = value => Console.WriteLine(value);
using (var provider = new ServiceCollection().AddSingleton<Func<object>>(text).AddSingleton(typeof(Func<IComparable>), text)
    .AddSingleton(typeof(Func<object>[]), new Func<string>[] { text }).AddSingleton(typeof(Action<string>), print)
    .AddSingleton(typeof(IEnumerable<string>[]), new List<string>[] { ["in a list"] }).BuildServiceProvider())
{
    Console.WriteLine(provider.GetRequiredService<Func<object>>()());
    Console.WriteLine(provider.GetRequiredService<Func<IComparable>>()());
    Console.WriteLine(provider.GetRequiredService<Func<object>[]>()[0]());
    provider.GetRequiredService<Action<string>>()("printed");
    foreach (string line in provider.GetRequiredService<IEnumerable<string>[]>()[0]) Console.WriteLine(line);
}
try
{
    using var provider = new ServiceCollection().AddSingleton(typeof(Func<string>), new object()).BuildServiceProvider();
    provider.GetRequiredService<Func<string>>();
}
catch (ArgumentException) { Console.WriteLine("an unrelated object"); }
if (args.Length == 0) return;
Func<List<string>> lists = () => ["a"];
new ServiceCollection().AddSingleton(typeof(Func<IEnumerable<object>>), lists);
Console.WriteLine("accepted");
EOF
    if ! run_in "$dir" injection-novariance build -p:ZeroVariantDispatch=false; then fail "$name" "ZeroVariantDispatch=false failed to build"; return; fi
    program=$(exe "$dir/bin/Debug/$TFM/injectionguide")
    LOG=$WORK/injection-novariance-run.log
    if ! run_limited 60 "$LOG" "$program" || [ "$(tr -d '\r' < "$LOG")" != "$(printf '%s\n' 'a text' 'a text' 'a text' printed 'in a list' 'an unrelated object')" ]; then
        fail "$name" "wrong answers with ZeroVariantDispatch=false"; return
    fi
    if run_limited 60 "$LOG" "$program" more || ! grep -q "need generic variance" "$LOG"; then
        fail "$name" "a conversion that needs variance was accepted"; return
    fi
    pass "$name"

    # Registrations are rewritten wherever native code is built.
    name="dependency injection in a native library and a WinExe"
    dir=$(fixture injectionguide injection-winexe)
    sed -i.bak 's/>Exe</>WinExe</' "$dir/injectionguide.csproj"
    if ! run_in "$dir" injection-winexe build; then fail "$name" "the WinExe failed to build"; return; fi
    LOG=$WORK/injection-winexe-run.log
    if ! run_limited 60 "$LOG" "$(exe "$dir/bin/Debug/$TFM/injectionguide")" ||
        { [ "$HOST_OS" != Windows ] && ! same_output "$LOG" "$(injection_expected injectionguide)" "$WORK/injection-winexe.diff"; }; then
        fail "$name" "the WinExe failed to run"; return
    fi
    # C#'s exports would be lost, which the build says. F# keeps them.
    dir=$(fixture injectionlib)
    if run_in "$dir" injectionlib build || ! grep -q "error ZERO034: .*DependencyInjection.* need a C# program .*no native exports" "$LOG"; then
        fail "$name" "a C# native library wasn't refused"; return
    fi
    dir=$(fixture injectionlibfs)
    if ! run_in "$dir" injectionlibfs build; then fail "$name" "the native library failed to build"; return; fi
    # Its own folder: a project file next to it would take the build over.
    mkdir -p "$WORK/injectionlib-host" && mv "$dir/host.cs" "$WORK/injectionlib-host/"
    if ! run_in "$WORK/injectionlib-host" injectionlib-host run host.cs -- \
            "$(native_path "$dir/bin/Debug/$TFM/native/injectionlibfs$HOST_LIB_EXT")" ||
        ! grep -q '^price 10' "$LOG" || ! grep -q '^total 49' "$LOG"; then
        fail "$name" "the native library didn't answer"; return
    fi
    pass "$name"

    # F#'s request loops keep their bounded memory next to the container:
    # the program compares it after 10 and 10,000 requests.
    name="dependency injection with F# request loops"
    dir=$(fixture fstemporaryasync injection-loops)
    if ! run_in "$dir" injection-loops build -p:Optimize=true -p:ZeroOptimizeFor=Speed \
            -p:DefineConstants=MEASURE%3BINJECTION -p:ZeroGuardPages=false -p:ZeroDebugChecks=false; then
        fail "$name" "failed to build"; return
    fi
    if grep "warning ZERO037:" "$LOG" | grep -qv "keep@"; then fail "$name" "a loop wasn't rewritten"; return; fi
    LOG=$WORK/injection-loops-run.log
    if ! run_limited 90 "$LOG" "$(exe "$dir/bin/Debug/$TFM/fstemporaryasync")"; then fail "$name" "a loop's memory grew"; return; fi
    pass "$name"

    name="dependency injection on WebAssembly"
    if [ "$HOST_OS" = Darwin ] && ! docker info > /dev/null 2>&1; then
        skip "$name" "WebAssembly needs Docker on macOS"
    else
        dir=$(fixture injectionguide injection-wasm)
        if ! run_in "$dir" injection-wasm run -p:ZeroTarget=wasm || ! grep -q 'save: cake at 9:00' "$LOG"; then
            fail "$name" "the WASI program failed"; return
        fi
        dir=$(fixture injectionopen injection-wasm-open)
        if ! run_in "$dir" injection-wasm-open run -p:ZeroTarget=wasm || ! grep -q 'open generics passed' "$LOG"; then
            fail "$name" "open generic services failed"; return
        fi
        pass "$name"
    fi

    # The same programs with Microsoft's container.
    name="dependency injection on .NET 11"
    if ! has_dotnet_11; then skip "$name" "needs the .NET SDK 11"; return; fi
    for app in injection injectionopen; do
        dir=$(fixture "$app" "$app-net")
        cat > "$dir/$app.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net11.0</TargetFramework>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.Extensions.DependencyInjection" Version="11.0.0" />
  </ItemGroup>
</Project>
EOF
        if ! run_in "$dir" "$app-net-build" build "$app.csproj"; then fail "$name" "$app failed to build for .NET"; return; fi
        LOG=$WORK/$app-net-run.log
        if ! run_limited 60 "$LOG" dotnet "$dir/bin/Debug/net11.0/$app.dll" ||
            ! same_output "$LOG" "$(injection_expected "$app")" "$WORK/$app-net.diff"; then
            fail "$name" "$app: expected.txt isn't what .NET prints"; return
        fi
    done
    pass "$name"

    name="dependency injection with ZeroTarget=dotnet"
    if ! dotnet_target_usable; then skip "$name" "$DOTNET_TARGET_NEEDS"; return; fi
    for app in injectionguide injectionguidefs; do
        dir=$(fixture "$app" "$app-net")
        if ! run_in "$dir" "$app-net" run -p:ZeroTarget=dotnet || ! grep -q '  save: cake at 9:00' "$LOG"; then
            fail "$name" "$app failed"; return
        fi
    done
    pass "$name"
}

# The guide's two programs print the same.
injection_expected() {
    case "$1" in injectionguidefs) set -- injectionguide ;; esac
    echo "$ROOT/sdk/test/fixtures/$1/expected.txt"
}

test_pipelines() {
    test_package_apps "Pipelines package" pipelines
}

test_authentication() {
    test_package_apps "HTTP authentication and authorization" authentication authenticationfs
}

test_http_server() {
    local before=$passed
    test_package_apps "HTTP server packages" httpserver httpserverfs sse websocket websocketclient
    if [ "$before" != "$passed" ] && [ "$HOST_OS" != Windows ] &&
        command -v python3 >/dev/null && openssl version 2>/dev/null | grep -Eq '^OpenSSL [34]\.'; then
        LOG=$WORK/websocket-peer.log
        if python3 sdk/test/websocket-peer.py "$WORK/websocketclient/bin/Debug/$TFM/websocketclient" > "$LOG" 2>&1; then
            pass "WebSocket client over TCP and TLS"
        else
            fail "WebSocket client over TCP and TLS" "loopback exchange failed"
        fi
    fi
}

test_package_apps() {
    local name="$1" dir app
    shift
    can_build "$name" || return
    for app in "$@"; do
        dir=$(fixture "$app")
        if ! run_in "$dir" "$app-build" build; then fail "$name" "$app failed to build"; return; fi
        LOG=$WORK/$app-run.log
        if ! (cd "$dir" && run_limited 60 "$LOG" "$(exe "bin/Debug/$TFM/$app")"); then
            fail "$name" "$app failed to run"; return
        fi
        if ! grep -q 'passed' "$LOG"; then fail "$name" "$app did not finish"; return; fi
    done
    pass "$name"
}

# The database packages link against the host's sqlite3 and libpq.
test_database() {
    local name="SQLite" dir app
    case "$HOST_OS" in
        Darwin) local ZeroLibraryPath=${ZeroLibraryPath:-"/opt/homebrew/opt/sqlite/lib;/opt/homebrew/opt/libpq/lib"}
                export ZeroLibraryPath
                if [ ! -f /opt/homebrew/opt/sqlite/lib/libsqlite3.dylib ] && [ -z "${ZERO_TEST_POSTGRES:-}" ]; then
                    skip "$name" "install sqlite with Homebrew"; return
                fi ;;
        Linux)  if ! compgen -G '/usr/lib/*/libsqlite3.so' >/dev/null && [ ! -e /usr/lib64/libsqlite3.so ] &&
                    [ -z "${ZeroLibraryPath:-}" ] && [ -z "${ZERO_TEST_POSTGRES:-}" ]; then
                    skip "$name" "install libsqlite3-dev"; return
                fi ;;
        *) skip "$name" "needs Linux or macOS"; return ;;
    esac
    local provider config
    for provider in sqlite postgres; do
        config=false
        if [ "$provider" = postgres ]; then
            name="PostgreSQL"
            if [ -z "${ZERO_TEST_POSTGRES:-}" ]; then
                skip "$name" "set ZERO_TEST_POSTGRES to a disposable database"; return
            fi
            config=true
        fi
        for app in database databasefs; do
            dir=$(fixture "$app" "$provider-$app")
            if ! run_in "$dir" "$provider-$app-build" build -p:TestPostgres="$config"; then
                fail "$name" "$app failed to build"; return
            fi
            LOG=$WORK/$provider-$app-run.log
            if ! (cd "$dir" && run_limited 90 "$LOG" "bin/Debug/$TFM/$app") || ! grep -q 'database passed' "$LOG"; then
                fail "$name" "$app failed"; return
            fi
        done
        pass "$name"
    done
}

test_optional_wasm() {
    local name="compression, cache and HTTP on WebAssembly" dir out
    can_build "$name" || return
    if [ "$HOST_OS" = Darwin ] && ! docker info > /dev/null 2>&1; then
        skip "$name" "WebAssembly needs Docker on macOS"; return
    fi
    dir=$(fixture optional optional-wasi)
    if ! run_in "$dir" optional-wasi run -p:ZeroTarget=wasm || ! grep -q 'cache and compression passed' "$LOG"; then
        fail "$name" "the WASI program failed"; return
    fi
    dir=$(fixture http http-page)
    if ! run_in "$dir" http-page build -p:ZeroTarget=wasm; then fail "$name" "HTTP page build failed"; return; fi
    out=$dir/bin/Debug/$TFM/wasm
    if [ ! -s "$out/zero-http.js" ]; then fail "$name" "the package did not supply zero-http.js"; return; fi
    local jspi=0
    if node -e 'process.exit(typeof WebAssembly.Suspending === "function" ? 0 : 1)' > /dev/null 2>&1; then
        LOG=$WORK/http-page-node.log
        if ! run_limited 60 "$LOG" node "$dir/check.mjs" "$out"; then fail "$name" "Fetch failed"; return; fi
        jspi=1
    fi
    # The browser reads DWARF directly, including members of referenced
    # libraries. Check the names used by Variables and reply.StatusCode.
    local dwarfdump
    dwarfdump=$(dotnet "${NUGET_PACKAGES:-$HOME/.nuget/packages}/zerocsharp.sdk/$VERSION_FOLDER/payload/tools/zero-bitcode/zero-bitcode.dll" tools wasi-sdk)/bin/llvm-dwarfdump
    if ! run_in "$dir" http-page-debug build -p:ZeroTarget=wasm -p:ZeroWasmDebug=true ||
        ! "$dwarfdump" --debug-info "$out/http.wasm" > "$dir/types.txt" ||
        ! grep -Fq '("HttpResponseMessage")' "$dir/types.txt" ||
        ! grep -Fq '("StatusCode")' "$dir/types.txt" ||
        ! grep -Fq '("ReasonPhrase")' "$dir/types.txt" ||
        grep -Fq '>k__BackingField"' "$dir/types.txt"; then
        fail "$name" "missing C# types or property names in HTTP page DWARF"; return
    fi
    if [ "$jspi" = 1 ]; then
        LOG=$WORK/http-page-debug-node.log
        if ! run_limited 60 "$LOG" node "$dir/check.mjs" "$out"; then fail "$name" "debug Fetch failed"; return; fi
        pass "$name"
    else
        pass "$name (HTTP built only, no Node with JSPI)"
    fi
}

# ZeroTarget=wasm: a WASI program, which dotnet run runs with wasmtime, and a
# module for a web page (ZeroWasmModule=page): samples/ZeroCounter.cs, checked
# by tests/web-counter.mjs against the zero-dom.js the build put next to it.
# NativeAOT-LLVM runs on Linux and Windows x64; a Mac runs it in Docker.
test_wasm_target() {
    local name="wasm target" dir wasm page out
    can_build "$name" || return
    case "$HOST_RID" in
        linux-x64|linux-arm64|win-x64) ;;
        osx-arm64)
            if ! docker info > /dev/null 2>&1; then skip "$name" "on a Mac WebAssembly needs Docker, which isn't running"; return; fi ;;
        *) skip "$name" "not a host for WebAssembly"; return ;;
    esac
    # Check both the length guard and the instructions in the linked
    # program. A successful specialization alone need not produce SIMD.
    local loop objdump
    loop=$(fixture native wasm-array-cs)
    cp samples/NBody.cs "$loop/Program.cs"
    if ! run_in "$loop" wasm-array-cs run -c Release -p:ZeroTarget=wasm ||
        ! grep -Fq '%known = icmp eq i32 %n, 5' "$loop/obj/Release/$TFM/wasm/bitcode/"*.simd.ll ||
        ! grep -q 'define internal void @.*__AdvanceScalar\.fixed' "$loop/obj/Release/$TFM/wasm/bitcode/"*.simd.ll ||
        ! grep -q -- '-0.169073022' "$LOG"; then
        fail "$name" "C# array specialization failed"; return
    fi
    objdump=$(dotnet "${NUGET_PACKAGES:-$HOME/.nuget/packages}/zerocsharp.sdk/$VERSION_FOLDER/payload/tools/zero-bitcode/zero-bitcode.dll" tools wasi-sdk)/bin/llvm-objdump
    if ! "$objdump" -d "$loop/bin/Release/$TFM/wasm/native.wasm" > "$loop/code.txt" ||
        ! grep -Fq 'f64x2.sqrt' "$loop/code.txt" || ! grep -Fq 'f64x2.div' "$loop/code.txt"; then
        fail "$name" "missing C# SIMD square root or division"; return
    fi
    loop=$(fixture wasmloops)
    cp scripts/nbody-autovec/Kernel.fs "$loop/"
    if ! run_in "$loop" wasm-array-fs run -c Release ||
        ! grep -Fq '%known = icmp eq i32 %n, 4' "$loop/obj/Release/$TFM/wasm/bitcode/"*.simd.ll ||
        ! grep -q 'define internal void @.*__advance\.fixed' "$loop/obj/Release/$TFM/wasm/bitcode/"*.simd.ll ||
        ! grep -q 'array loops passed' "$LOG"; then
        fail "$name" "F# array specialization or fallback failed"; return
    fi
    if ! "$objdump" -d "$loop/bin/Release/$TFM/wasm/wasmloops.wasm" > "$loop/code.txt" ||
        ! grep -Fq 'f64x2.mul' "$loop/code.txt"; then
        fail "$name" "missing F# SIMD multiply"; return
    fi
    dir=$(fixture native wasm)
    if ! run_in "$dir" wasm build -p:ZeroTarget=wasm; then fail "$name" "dotnet build failed"; return; fi
    wasm=$dir/bin/Debug/$TFM/wasm/native.wasm
    if [ ! -s "$wasm" ]; then fail "$name" "no $wasm"; return; fi
    if [ "$(head -c 4 "$wasm" | od -An -tx1 | tr -d ' \n')" != 0061736d ]; then fail "$name" "native.wasm isn't a WebAssembly module"; return; fi
    # A second build has nothing to do.
    # The module not written again is the signal, not the log's wording.
    touch "$WORK/wasm.stamp"
    if ! run_in "$dir" wasm-again build -p:ZeroTarget=wasm -v:n; then fail "$name" "the second build failed"; return; fi
    if [ "$wasm" -nt "$WORK/wasm.stamp" ]; then fail "$name" "the second build compiled again"; return; fi
    if ! run_in "$dir" wasm-run run -p:ZeroTarget=wasm; then fail "$name" "dotnet run failed"; return; fi
    if ! grep -qx "hi" "$LOG"; then fail "$name" "dotnet run didn't print hi"; return; fi
    # A program without Catch.Run needs no exception handling from the host.
    if ! "$objdump" -h "$wasm" > "$dir/sections.txt" || grep -qw TAG "$dir/sections.txt"; then
        fail "$name" "unexpected exception tag in the hello program"; return
    fi
    dir=$(fixture native wasm-catch)
    cat > "$dir/Program.cs" <<'CS'
using System;
using System.Runtime.CompilerServices;

public static class Program
{
    static readonly Exception Error = new Exception("test");
    static int InnerCatches;

    // Leave a frame in linear memory. Without restoring __stack_pointer
    // after a throw, repeated calls would run off the end of the stack.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Fail()
    {
        Span<byte> frame = stackalloc byte[4096];
        frame.Fill(42);
        if (frame[0] == 42) throw Error;
    }

    static void Nested()
    {
        var caught = Catch.Run(Fail);
        if (caught != Error) return;
        InnerCatches++;
        throw caught;
    }

    public static int Main()
    {
        for (int i = 0; i < 4096; i++)
            if (Catch.Run(Nested) != Error || InnerCatches != i + 1) return 1;
        if (Catch.Run(static () => { }) != null) return 2;
        Out.Line("recovered");
        return 0;
    }
}
CS
    if ! run_in "$dir" wasm-catch run -p:ZeroTarget=wasm || ! grep -qx recovered "$LOG"; then
        fail "$name" "nested throws or stack restoration failed"; return
    fi
    page=$(fixture wasmpage)
    cp "$ROOT/samples/ZeroCounter.cs" "$page/"
    if ! run_in "$page" wasm-page build; then fail "$name" "the page module's build failed"; return; fi
    wasm=$page/bin/Debug/$TFM/wasm/wasmpage.wasm
    out=$page/bin/Debug/$TFM/wasm
    if [ ! -s "$wasm" ] || [ ! -s "$out/zero-dom.js" ]; then fail "$name" "no wasmpage.wasm and zero-dom.js"; return; fi
    # The page: wwwroot/ as it is, and a ZeroPageFile from elsewhere.
    if [ ! -s "$out/index.html" ] || [ ! -s "$out/js/page.js" ] || [ ! -s "$out/extra.css" ]; then fail "$name" "the page wasn't copied next to the module"; return; fi
    # A changed page is copied again, though the module is up to date.
    echo '<p>changed</p>' >> "$page/wwwroot/index.html"
    touch "$WORK/wasmpage.stamp"
    if ! run_in "$page" wasm-page-again build -v:n; then fail "$name" "the page module's second build failed"; return; fi
    if [ "$wasm" -nt "$WORK/wasmpage.stamp" ]; then fail "$name" "a changed page compiled the module again"; return; fi
    if ! grep -q "changed" "$out/index.html"; then fail "$name" "the changed page wasn't copied"; return; fi
    if run_in "$page" wasm-page-run run; then fail "$name" "dotnet run of a page module succeeded"; return; fi
    if ! grep -q "runs in a web page" "$LOG"; then fail "$name" "no message that a page module runs in a web page"; return; fi
    # Toggle symbols in the same configuration to exercise incremental builds.
    local dwarfdump=${objdump%/*}/llvm-dwarfdump
    if ! run_in "$page" wasm-page-debug build -p:ZeroWasmDebug=true ||
        ! "$dwarfdump" --debug-line "$wasm" > "$page/lines.txt" ||
        ! grep -Fq 'ZeroCounter.cs' "$page/lines.txt" ||
        ! "$dwarfdump" --debug-info "$wasm" > "$page/types.txt" ||
        ! grep -Fq '("Span<char>")' "$page/types.txt" ||
        grep -Fq '("S_P_CoreLib_System_Span_1<Char>")' "$page/types.txt"; then
        fail "$name" "missing C# source locations or span names in debug module"; return
    fi
    if ! run_in "$page" wasm-page-stripped build || grep -aq '.debug_line' "$wasm"; then
        fail "$name" "the default build didn't strip DWARF"; return
    fi
    check_counter_page "$name" "$page" "$wasm"
    check_exception_symbols "$dwarfdump"
}

check_counter_page() {
    local name=$1 page=$2 wasm=$3
    if command -v node > /dev/null 2>&1; then
        sed "s|'../web/zero-dom.js'|'./bin/Debug/$TFM/wasm/zero-dom.js'|" "$ROOT/tests/web-counter.mjs" > "$page/web-counter.mjs"
        LOG=$page/web-counter.log
        if ! (cd "$page" && node web-counter.mjs "$wasm") > "$LOG" 2>&1; then
            fail "$name" "tests/web-counter.mjs failed on the page module"; return
        fi
        pass "$name"
    else
        pass "$name (page module not run: no node)"
    fi
}

# The output from fixtures/fsapp with two arguments, native and WASI.
FSAPP_OUTPUT=$'args: 2\nsum: 100\nrecords equal\narea: 7\nF# zero'

# Both F# entry point forms under wasmtime, then the F# implementation of
# <zero-counter> through the same page loader and DOM tests as the C# one.
test_fsharp_wasm() {
    local name="F# WebAssembly" dir page out code
    can_build "$name" || return
    if [ "$HOST_OS" = Darwin ] && ! docker info > /dev/null 2>&1; then
        skip "$name" "WebAssembly needs Docker on macOS"; return
    fi
    dir=$(fixture fsapp fsapp-wasm)
    run_in "$dir" fsapp-wasm run -p:ZeroTarget=wasm -- a b
    code=$?
    if [ "$code" != 7 ] || [ "$(tr -d '\r' < "$LOG" | tail -5)" != "$FSAPP_OUTPUT" ]; then
        fail "$name" "unexpected output or exit code ($code) from the WASI program"; return
    fi
    # The same project can switch from a page to a command without cleaning.
    # A stale page module has no _start to run under wasmtime.
    dir=$(fixture fstoplevel fstoplevel-wasm)
    if ! run_in "$dir" fstoplevel-page build -p:ZeroTarget=wasm -p:ZeroWasmModule=page; then
        fail "$name" "the top-level page build failed"; return
    fi
    if ! run_in "$dir" fstoplevel-wasm run -p:ZeroTarget=wasm || [ "$(tr -d '\r' < "$LOG" | tail -1)" != "Hello, top-level F#!" ]; then
        fail "$name" "the top-level WASI program failed"; return
    fi
    dir=$(fixture fstoplevel fs-wordcount-wasm)
    cp "$ROOT/samples/WordCount.fs" "$dir/Program.fs"
    if ! run_in "$dir" fs-wordcount-wasm run -p:ZeroTarget=wasm < "$ROOT/tests/input/WordCount.txt" ||
       [ "$(tr -d '\r' < "$LOG" | tail -1)" != "$(tr -d '\r' < "$ROOT/tests/expected/WordCount.txt")" ]; then
        fail "$name" "WordCount didn't match the native sample"; return
    fi
    page=$(fixture fswasmpage)
    cp "$ROOT/samples/ZeroCounter.fs" "$page/"
    mkdir -p "$page/wwwroot"
    cp "$ROOT/web/counter.html" "$page/wwwroot/"
    if ! run_in "$page" fswasmpage build; then fail "$name" "the page module's build failed"; return; fi
    out=$page/bin/Debug/$TFM/wasm
    if [ ! -s "$out/ZeroCounter.wasm" ] || [ ! -s "$out/zero-dom.js" ] || [ ! -s "$out/counter.html" ]; then
        fail "$name" "missing counter page files"; return
    fi
    # Even on hosts without Node, check the names the linker exports.
    local callback
    for callback in zero_connected zero_disconnected zero_event; do
        if ! tr -d '\r' < "$page/obj/Debug/$TFM/wasm/bitcode/exports.txt" | grep -x "$callback" > /dev/null; then
            fail "$name" "no export for $callback"; return
        fi
    done
    check_counter_page "$name" "$page" "$out/ZeroCounter.wasm"
}

# The tutorial's project (docs/platforms/web/keep-page-state-in-csharp.md): web/Kanban
# copied next to the page's .csproj builds, the prerender project writes the
# page with the board in it, and the output folder is the site, which
# tests/web-kanban.mjs tests as the repository's build.
test_web_tutorial() {
    local name="web components tutorial" dir out
    can_build "$name" || return
    case "$HOST_RID" in
        linux-x64|linux-arm64|win-x64) ;;
        osx-arm64)
            if ! docker info > /dev/null 2>&1; then skip "$name" "on a Mac WebAssembly needs Docker, which isn't running"; return; fi ;;
        *) skip "$name" "not a host for WebAssembly"; return ;;
    esac
    dir=$(fixture kanban)
    cp "$ROOT"/web/Kanban/*.cs "$dir/"
    cp -R "$ROOT/web/Kanban/wwwroot" "$dir/"
    cp "$ROOT"/web/Kanban/prerender/*.cs "$dir/prerender/"
    if ! run_in "$dir" kanban build; then fail "$name" "dotnet build failed"; return; fi
    out=$dir/bin/Debug/$TFM/wasm
    for f in Kanban.wasm zero-dom.js index.html kanban.js board.js; do
        if [ ! -s "$out/$f" ]; then fail "$name" "no $f in $out"; return; fi
    done
    # wasm\ on Windows: the folder ends in the system's separator.
    if ! grep -qE 'serve .*wasm[/\\]' "$LOG"; then fail "$name" "the build didn't say which folder to serve"; return; fi
    # Prerendered: the starting board is in the page.
    if ! grep -q 'shadowrootmode="open"' "$out/index.html" || ! grep -q '>Ship it</span>' "$out/index.html"; then
        fail "$name" "the page wasn't prerendered"; return
    fi
    if command -v node > /dev/null 2>&1; then
        if ! node "$ROOT/tests/web-kanban.mjs" "$out" > "$WORK/kanban-node.log" 2>&1; then
            fail "$name" "tests/web-kanban.mjs failed on the project's output (see $WORK/kanban-node.log)"; return
        fi
        pass "$name"
    else
        pass "$name (module not run: no node)"
    fi
}

# ZeroTarget=cx16, the Commander X16: built as for the C64, by the same hosts. A
# small program is one .prg; samples/SmallMath.cs doesn't fit the X16's fixed
# RAM, so it comes with its code in banks (NATIVE.BNK, named after the project)
# and with cx16/math.c from the package. Where x16emu is, it runs.
test_cx16_target() {
    local name="cx16 target" dir math out group
    can_build "$name" || return
    case "$HOST_RID" in
        linux-x64|win-x64) ;;
        osx-arm64)
            if ! docker info > /dev/null 2>&1; then skip "$name" "on a Mac the X16 needs Docker, which isn't running"; return; fi ;;
        linux-arm64)
            dir=$(fixture native cx16)
            if run_in "$dir" cx16 build -p:ZeroTarget=cx16; then fail "$name" "the build succeeded on linux-arm64"; return; fi
            if ! grep -q "llvm-mos, the compiler for the 6502, has no build for Linux arm64" "$LOG"; then fail "$name" "no message about Linux arm64"; return; fi
            pass "$name"
            return ;;
        *) skip "$name" "not a host for the X16"; return ;;
    esac
    dir=$(fixture native cx16)
    out=$dir/bin/Debug/$TFM/cx16
    if ! run_in "$dir" cx16 build -p:ZeroTarget=cx16; then fail "$name" "dotnet build failed"; return; fi
    if [ ! -s "$out/native.prg" ]; then fail "$name" "no $out/native.prg"; return; fi
    if [ "$(head -c 2 "$out/native.prg" | od -An -tx1 | tr -d ' \n')" != 0108 ]; then fail "$name" "native.prg doesn't load at \$0801"; return; fi
    if [ -e "$out/NATIVE.BNK" ]; then fail "$name" "a program that fits has a NATIVE.BNK"; return; fi
    if ! run_in "$dir" cx16-again build -p:ZeroTarget=cx16 -v:n; then fail "$name" "the second build failed"; return; fi
    if grep -q "c64-bitcode" "$LOG"; then fail "$name" "the second build compiled again"; return; fi

    # Check a real temporary scope with the 16-bit allocator. Keep the
    # emulator's disk in this test's own directory.
    local save
    save=$(fixture native cx16-save)
    cp sdk/test/fixtures/temporaryx16/Program.cs "$save/Program.cs"
    if ! run_in "$save" cx16-save build -p:ZeroTarget=cx16; then
        fail "$name" "temporary save failed to build"; return
    fi
    if bash -c 'source ./env.sh && find_x16_emulator > /dev/null' 2> /dev/null; then
        mkdir -p "$save/bin/cx16" "$save/cx16"
        cp env.sh "$save/"
        cp cx16/run.sh cx16/watch.py cx16/input.py "$save/cx16/"
        cp "$save/bin/Debug/$TFM/cx16/"{native.prg,NATIVE.BNK} "$save/bin/cx16/"
        LOG=$save/result
        if ! (cd "$save" && X16_SDCARD= cx16/run.sh native < /dev/null > "$LOG" 2>&1) ||
           ! grep -q 'saved' "$LOG" ||
           [ "$(od -An -tu1 "$save/bin/cx16/round.bin" | tr -d '[:space:]')" != 100 ]; then
            fail "$name" "temporary save should write byte 100 without heap growth"; return
        fi
    fi

    math=$(fixture native cx16-math)
    cp samples/SmallMathFunctions.cs "$math/Program.cs"
    out=$math/bin/Debug/$TFM/cx16
    if ! run_in "$math" cx16-math build -p:ZeroTarget=cx16; then fail "$name" "dotnet build of SmallMathFunctions failed"; return; fi
    if [ ! -s "$out/native.prg" ] || [ ! -s "$out/NATIVE.BNK" ]; then fail "$name" "no native.prg and NATIVE.BNK for SmallMathFunctions"; return; fi
    if ! bash -c 'source ./env.sh && find_x16_emulator > /dev/null' 2> /dev/null; then
        echo "     (no x16emu: built, not run)"
    else
        mkdir -p bin/cx16
        cp "$out/native.prg" bin/cx16/SdkSmallMathFunctions.prg
        cp "$out/NATIVE.BNK" bin/cx16/NATIVE.BNK
        LOG=$WORK/cx16-run.log
        if ! X16_SDCARD= cx16/run.sh SdkSmallMathFunctions < /dev/null > "$WORK/cx16.out" 2> "$LOG"; then
            fail "$name" "SmallMathFunctions failed in x16emu: $(tail -3 "$WORK/cx16.out" | tr '\n' ' ')"; return
        fi
        rm -f bin/cx16/SdkSmallMathFunctions.prg bin/cx16/NATIVE.BNK
        if ! same_output "$WORK/cx16.out" tests/expected/SmallMathFunctions.txt "$WORK/cx16.diff"; then
            fail "$name" "SmallMathFunctions's output: $(cat "$WORK/cx16.diff")"; return
        fi
    fi
    # Handlers and using need the runtime's saved stack position.
    for group in HANDLERS_ONLY CATCH_API_ONLY; do
        dir=$(fixture csexceptions "cx16-$group")
        if ! run_in "$dir" "cx16-$group" build -c Release -p:ZeroTarget=cx16 -p:DefineConstants="$group"; then
            fail "$name" "exception handling ($group) did not build"; return
        fi
    done
    # Cleaning takes the bank file with it.
    if ! run_in "$math" cx16-clean clean -p:ZeroTarget=cx16; then fail "$name" "dotnet clean failed"; return; fi
    if [ -e "$out/native.prg" ] || [ -e "$out/NATIVE.BNK" ]; then fail "$name" "dotnet clean left the program behind"; return; fi
    pass "$name"
}

# ZeroGpu=Metal: dotnet new zerogpu makes a program whose C# kernels run on
# the GPU, and which checks them against the CPU itself (exit code 0). It
# builds on an Apple Silicon Mac with Xcode's Metal Toolchain and Docker
# (NativeAOT-LLVM, as for the C64). The project's name has a dot, which
# NativeAOT's symbol names turn into _, where the build finds the kernels.
test_gpu_template() {
    local name="gpu template" dir=$WORK/gputemplate app out
    can_build "$name" || return
    if [ "$HOST_RID" != osx-arm64 ]; then skip "$name" "needs an Apple Silicon Mac"; return; fi
    if ! xcrun -f metal > /dev/null 2>&1; then skip "$name" "no Metal compiler (xcodebuild -downloadComponent MetalToolchain)"; return; fi
    if ! docker info > /dev/null 2>&1; then skip "$name" "on a Mac the kernels need Docker, which isn't running"; return; fi
    rm -rf "$dir" && mkdir -p "$dir"
    fixture hello gputemplate-config > /dev/null    # just for its nuget.config
    cp "$WORK/gputemplate-config/nuget.config" "$dir/"
    dotnet new uninstall ZeroCSharp.Templates > /dev/null 2>&1 || true
    if ! run_in "$dir" gpu-install new install "$FEED/ZeroCSharp.Templates.$VERSION.nupkg"; then fail "$name" "install failed"; return; fi
    if ! run_in "$dir" gpu-new new zerogpu -o Gpu.Kernels; then fail "$name" "dotnet new zerogpu failed"; return; fi
    app=$dir/Gpu.Kernels
    if ! grep -q "ZeroCSharp.Sdk/$VERSION" "$app/Gpu.Kernels.csproj"; then fail "$name" "the project isn't filled in"; return; fi
    if ! run_in "$app" gpu-build build; then fail "$name" "dotnet build failed"; return; fi
    if ! out=$("$app/bin/Debug/$TFM/Gpu.Kernels" 2>&1); then fail "$name" "the program failed: $out"; return; fi
    if [[ "$out" != *"Saxpy: 1048576 elements"*", 0 wrong"* ]] || [[ "$out" != *"Sum:   4718580 (the CPU says 4718580)"* ]]; then
        fail "$name" "printed '$out'"; return
    fi
    # A second build has nothing to compile; a changed kernel compiles again.
    if ! run_in "$app" gpu-again build -v:n; then fail "$name" "the second build failed"; return; fi
    if grep -q "gpu-bitcode" "$LOG"; then fail "$name" "the second build compiled the kernels again"; return; fi
    sed -i.bak 's/y\[i\] = a \* x\[i\] + y\[i\]/y[i] = a * x[i] + y[i] + 1/' "$app/Program.cs" && rm -f "$app/Program.cs.bak"
    if ! run_in "$app" gpu-changed build -v:n; then fail "$name" "the build after a change failed"; return; fi
    if ! grep -q "gpu-bitcode" "$LOG"; then fail "$name" "a changed kernel wasn't compiled again"; return; fi
    out=$("$app/bin/Debug/$TFM/Gpu.Kernels" 2>&1)
    if [[ "$out" != *"Saxpy: 1048576 elements"*", 1048576 wrong"* ]]; then fail "$name" "the changed kernel printed '$out'"; return; fi
    pass "$name"
}

# What ZeroGpu=Metal says where it can't build, on any host.
test_gpu_errors() {
    local name="gpu errors" dir
    can_build "$name" || return
    dir=$(fixture native gpuerrors)
    if run_in "$dir" gpu-vulkan build -p:ZeroGpu=Vulkan; then fail "$name" "ZeroGpu=Vulkan built"; return; fi
    if ! grep -q "ZeroGpu 'Vulkan' isn't supported. Use Metal" "$LOG"; then fail "$name" "no message about Vulkan"; return; fi
    if run_in "$dir" gpu-linux build -p:ZeroGpu=Metal -p:ZeroTarget=linux-x64; then fail "$name" "ZeroGpu=Metal built for linux-x64"; return; fi
    if ! grep -q "ZeroGpu=Metal builds for ZeroTarget osx-arm64" "$LOG"; then fail "$name" "no message about the target"; return; fi
    if [ "$HOST_RID" != osx-arm64 ]; then
        if run_in "$dir" gpu-host build -p:ZeroGpu=Metal -p:ZeroTarget=osx-arm64; then fail "$name" "ZeroGpu=Metal built off a Mac"; return; fi
        if ! grep -q "ZeroGpu=Metal builds on an Apple Silicon Mac" "$LOG"; then fail "$name" "no message about the host"; return; fi
    fi
    pass "$name"
}

# ZeroGpu=Cuda: the zerogpu template's program, built for
# NVIDIA GPUs on Linux. It needs a clang 18 or later with the NVPTX backend
# (Ubuntu 24.04's runners have one) and NativeAOT-LLVM (Docker on a Mac). No
# runner has an NVIDIA GPU, so on Linux the program must say there's no
# driver and exit 1, which checks that it links and starts; the kernels are
# checked as PTX (and by ptxas, where there is one) while it builds.
test_cuda_build() {
    local name="cuda build" dir=$WORK/cudabuild app out target c clang=
    can_build "$name" || return
    for c in clang clang-22 clang-21 clang-20 clang-19 clang-18 /opt/homebrew/opt/llvm/bin/clang; do
        if "$c" --print-targets 2>/dev/null | grep -q nvptx64 \
            && [ "$("$c" --version | sed -n 's/.*clang version \([0-9]*\).*/\1/p' | head -1)" -ge 18 ] 2>/dev/null; then
            clang=$c; break
        fi
    done
    if [ -z "$clang" ]; then skip "$name" "no clang 18 or later with the NVPTX backend"; return; fi
    if [ "$HOST_RID" = osx-arm64 ] && ! docker info > /dev/null 2>&1; then skip "$name" "on a Mac the kernels need Docker, which isn't running"; return; fi
    case "$HOST_RID" in linux-arm64) target=linux-arm64 ;; *) target=linux-x64 ;; esac
    rm -rf "$dir" && mkdir -p "$dir"
    fixture hello cudabuild-config > /dev/null    # just for its nuget.config
    cp "$WORK/cudabuild-config/nuget.config" "$dir/"
    dotnet new uninstall ZeroCSharp.Templates > /dev/null 2>&1 || true
    if ! run_in "$dir" cuda-install new install "$FEED/ZeroCSharp.Templates.$VERSION.nupkg"; then fail "$name" "install failed"; return; fi
    if ! run_in "$dir" cuda-new new zerogpu -o Cuda.Kernels; then fail "$name" "dotnet new zerogpu failed"; return; fi
    app=$dir/Cuda.Kernels
    if ! run_in "$app" cuda-build build -p:ZeroGpu=Cuda -p:ZeroTarget=$target -p:ZeroCudaClang="$clang"; then fail "$name" "dotnet build failed"; return; fi
    out=$app/bin/Debug/$TFM/$target/Cuda.Kernels
    [ -f "$out" ] || out=$app/bin/Debug/$TFM/Cuda.Kernels
    if [ ! -f "$out" ]; then fail "$name" "no program"; return; fi
    if ! grep -q "Saxpy" "$app/obj/Debug/$TFM/$target/gpu/kernels.ptx" 2>/dev/null \
        && ! grep -rq "\.entry Saxpy" "$app/obj" 2>/dev/null; then fail "$name" "no Saxpy kernel in the PTX"; return; fi
    if [ "$HOST_OS" = Linux ] && [ "$HOST_RID" = "$target" ]; then
        if out=$("$out" 2>&1); then fail "$name" "the program said it ran on a GPU: $out"; return; fi
        if [[ "$out" != *"gpu: no NVIDIA driver"* ]] || [[ "$out" != *"No GPU."* ]]; then fail "$name" "printed '$out'"; return; fi
    fi
    pass "$name"
}

# What ZeroGpu=Cuda says where it can't build, on any host.
test_cuda_errors() {
    local name="cuda errors" dir
    can_build "$name" || return
    dir=$(fixture native cudaerrors)
    if run_in "$dir" cuda-mac build -p:ZeroGpu=Cuda -p:ZeroTarget=osx-arm64; then fail "$name" "ZeroGpu=Cuda built for osx-arm64"; return; fi
    if ! grep -q "ZeroGpu=Cuda builds for ZeroTarget linux-x64 or linux-arm64" "$LOG"; then fail "$name" "no message about the target"; return; fi
    # The clang is checked before NativeAOT-LLVM runs, so this one is quick.
    if run_in "$dir" cuda-clang build -p:ZeroGpu=Cuda -p:ZeroTarget=linux-x64 -p:ZeroCudaClang=no-such-clang; then fail "$name" "built with no clang"; return; fi
    if ! grep -q "ZeroCudaClang no-such-clang: not found" "$LOG"; then fail "$name" "no message about the clang"; return; fi
    if grep -q "gpu-bitcode" "$LOG"; then fail "$name" "NativeAOT-LLVM ran before the clang was checked"; return; fi
    pass "$name"
}

# ZeroNativeSource: a project's own C and assembly for some targets, behind a
# feature switch. The host has none, so the C# answers (42) and the import is
# left out; the C64, the X16 and the microcontrollers link their file (whose
# function answers 90), and run it where an emulator is. The 6502 file
# .includes a file beside it; the microcontrollers' C includes a header from
# a sibling folder and one through ZeroNativeIncludePath (both mounted where
# clang runs in Docker), and its unused function is left out. Changing only
# an included file builds again. With the C (EveryTarget) or x64/arm64
# assembly (HostAssembly), the host's own program answers from them, compiled
# by a clang found on the host (skipped without one), and so do Linux and
# Windows x64 from it. A target name that isn't one and a missing file are
# ZERO021; a ZeroClang that isn't there is an error.
test_native_source() {
    local name="native source" dir out exe target
    can_build "$name" || return
    dir=$(fixture nativesource)
    if ! run_in "$dir" nativesource build; then fail "$name" "the host build failed"; return; fi
    exe=$(exe "$dir/bin/Debug/$TFM/nativesource")
    if [ "$("$exe")" != "answer: 42" ]; then fail "$name" "the host program didn't answer from C#: $("$exe")"; return; fi
    # The host's own target: its sources compiled by a clang found here.
    if ! run_in "$dir" nativesource-every build -p:EveryTarget=true; then
        if ! grep -q "needs clang" "$LOG"; then fail "$name" "the host build with C failed"; return; fi
        echo "     (no clang: the host's C and assembly not built)"
    else
        if [ "$("$exe")" != "answer: 90" ]; then fail "$name" "the host program didn't answer from its C: $("$exe")"; return; fi
        local fsdir fsexe
        fsdir=$(fixture fsnativefeature)
        fsexe=$(exe "$fsdir/bin/Release/$TFM/fsnativefeature")
        if ! run_in "$fsdir" fs-inline build -c Release -p:NativeAnswer=true -p:InlineSwitch=true || ! grep -q "warning ZERO031: .*Fixture.Answer" "$LOG"; then
            fail "$name" "no warning for an inlineable F# switch"; return
        fi
        if ! run_in "$fsdir" fs-native build -c Release -p:NativeAnswer=true || grep -q ZERO031 "$LOG" || [ "$("$fsexe")" != "answer: 90" ]; then
            fail "$name" "F# did not select the C routine cleanly"; return
        fi
        if ! run_in "$fsdir" fs-fallback build -c Release || [ "$("$fsexe")" != "answer: 42" ]; then
            fail "$name" "F# did not select the fallback"; return
        fi
        # A Feature no [FeatureSwitchDefinition] names (ZERO029), twice: a
        # failed build is no up-to-date one.
        for attempt in 1 2; do
            if run_in "$dir" nativesource-mismatch-host build -p:EveryTarget=true -p:AnswerFeature=Fixture.NativeAnser; then fail "$name" "the host build with a misspelled feature worked"; return; fi
            if ! grep -q "ZERO029: 'Fixture.NativeAnser' (Feature of the ZeroNativeSource 'native/answer.c') isn't the name of a \[FeatureSwitchDefinition\]" "$LOG"; then fail "$name" "no ZERO029 for the host build"; return; fi
        done
        # A program that doesn't call the source: no error, the link leaves it out.
        if ! run_in "$dir" nativesource-nocall build -p:EveryTarget=true -p:NoCall=true; then fail "$name" "the host build that doesn't call the source failed"; return; fi
        if [ "$("$exe")" != "answer: none" ]; then fail "$name" "the host program that doesn't call the source printed: $("$exe")"; return; fi
        if ! run_in "$dir" nativesource-every-recover build -p:EveryTarget=true; then fail "$name" "the host build after the misspelled feature failed"; return; fi
        if [ "$("$exe")" != "answer: 90" ]; then fail "$name" "the host program didn't answer from its C again: $("$exe")"; return; fi
        # Two names, one with a space after it, one the SDK's: as ILC gets them.
        if ! run_in "$dir" nativesource-two-features build -p:EveryTarget=true -p:TwoFeatures=true; then fail "$name" "the host build with two feature names failed"; return; fi
        if [ "$("$exe")" != "answer: 90" ]; then fail "$name" "the host program with two feature names didn't answer from its C: $("$exe")"; return; fi
        # Only a header changes: the program is built again, with it.
        cp "$dir/include/answer.h" "$WORK/nativesource-answer.h"
        echo '#define OFFSET 12' > "$dir/include/answer.h"
        if ! run_in "$dir" nativesource-every-header build -p:EveryTarget=true -v:n; then fail "$name" "the host build after changing a header failed"; return; fi
        if ! grep -q "native-objects" "$LOG"; then fail "$name" "changing include/answer.h didn't compile the host's C again"; return; fi
        if [ "$("$exe")" != "answer: 92" ]; then fail "$name" "the host program didn't answer 92 after its header changed: $("$exe")"; return; fi
        cp "$WORK/nativesource-answer.h" "$dir/include/answer.h"
        # An object gone (a partly restored obj/): compiled again.
        if ! run_in "$dir" nativesource-every-restored build -p:EveryTarget=true; then fail "$name" "the host build after restoring the header failed"; return; fi
        object=$(find "$dir/obj" -path "*/native/own-0.o" | head -1)
        if [ -z "$object" ]; then fail "$name" "no obj/.../native/own-0.o after the host build with C"; return; fi
        rm "$object"
        if ! run_in "$dir" nativesource-every-object build -p:EveryTarget=true -v:n; then fail "$name" "the host build after deleting own-0.o failed"; return; fi
        if ! grep -q "native-objects" "$LOG" || [ ! -f "$object" ]; then fail "$name" "deleting own-0.o didn't compile the host's C again"; return; fi
        if [ "$("$exe")" != "answer: 90" ]; then fail "$name" "the host program didn't answer 90 after own-0.o was made again: $("$exe")"; return; fi
        # dotnet clean takes the objects, their list and the dependency list.
        if ! run_in "$dir" nativesource-every-clean clean -p:EveryTarget=true; then fail "$name" "dotnet clean failed"; return; fi
        left=$(find "$dir/obj" \( -path "*/native/own-*" -o -path "*/native/objects" -o -name native.deps \) | head -3)
        if [ -n "$left" ]; then fail "$name" "dotnet clean left $left"; return; fi
        # Assembly: x64 or arm64, named as C names are on the host.
        if ! run_in "$dir" nativesource-asm build -p:HostAssembly=true; then fail "$name" "the host build with assembly failed"; return; fi
        if [ "$("$exe")" != "answer: 93" ]; then fail "$name" "the host program didn't answer from its assembly: $("$exe")"; return; fi
        # A ZeroClang that isn't there.
        if run_in "$dir" nativesource-noclang build -p:EveryTarget=true -p:ZeroClang=no-such-clang -p:IntermediateOutputPath=obj/noclang/; then fail "$name" "a build with ZeroClang=no-such-clang worked"; return; fi
        if ! grep -q "ZeroClang no-such-clang: not found" "$LOG"; then fail "$name" "no error for ZeroClang=no-such-clang"; return; fi
        # Other systems from this host (built, not run): ELF and COFF, x64.
        for target in linux-x64 win-x64; do
            [ "$target" = "$HOST_RID" ] && continue
            if ! run_in "$dir" nativesource-asm-$target build -p:HostAssembly=true -p:ZeroTarget=$target; then fail "$name" "the $target build with assembly failed"; return; fi
        done
    fi
    if run_in "$dir" nativesource-badtarget build -p:BadTarget=true; then fail "$name" "a source for target 'pico' built"; return; fi
    if ! grep -q "ZERO021: 'pico' (ZeroTarget of the ZeroNativeSource 'native/answer.c') isn't a target" "$LOG"; then fail "$name" "no ZERO021 for target 'pico'"; return; fi
    if run_in "$dir" nativesource-missing build -p:Missing=true -p:ZeroTarget=pico2; then fail "$name" "a missing source built"; return; fi
    if ! grep -q "ZERO021: The source 'no-such-file.s' (ZeroNativeSource) doesn't exist" "$LOG"; then fail "$name" "no ZERO021 for a missing source"; return; fi

    if [ "$HOST_RID" = osx-arm64 ] && ! docker info > /dev/null 2>&1; then
        echo "     (no Docker: the bitcode targets not built)"
        pass "$name"
        return
    fi
    for target in pico2 r4; do
        if ! run_in "$dir" nativesource-$target build -p:ZeroTarget=$target; then fail "$name" "the $target build failed"; return; fi
        out=$(ls "$dir/bin/Debug/$TFM/$target"/*.elf | head -1)
        if ! grep -q zn_answer "$out"; then fail "$name" "the $target program has no zn_answer"; return; fi
        if grep -q zn_unused "$out"; then fail "$name" "the $target program kept zn_unused, which nothing calls"; return; fi
        if command -v qemu-system-arm > /dev/null 2>&1; then
            if ! run_in "$dir" nativesource-run-$target run -p:ZeroTarget=$target < /dev/null; then fail "$name" "dotnet run in QEMU ($target) failed"; return; fi
            if ! grep -q "answer: 90" "$LOG"; then fail "$name" "the $target program didn't answer from its C"; return; fi
        fi
    done
    # Only a header of the C changes: the r4 program is built again.
    echo '#define OFFSET 11' > "$dir/include/answer.h"
    if ! run_in "$dir" nativesource-header build -p:ZeroTarget=r4 -v:n; then fail "$name" "the build after changing a header failed"; return; fi
    if ! grep -q "arm-link" "$LOG"; then fail "$name" "changing include/answer.h didn't build the r4 program again"; return; fi
    # Only the file an .incbin reads, in a file the preprocessor included, changes.
    printf 'v2' > "$dir/native/table.bin"
    if ! run_in "$dir" nativesource-incbin build -p:ZeroTarget=r4 -v:n; then fail "$name" "the build after changing table.bin failed"; return; fi
    if ! grep -q "arm-link" "$LOG"; then fail "$name" "changing native/table.bin didn't build the r4 program again"; return; fi
    if command -v qemu-system-arm > /dev/null 2>&1; then
        if ! run_in "$dir" nativesource-header-run run -p:ZeroTarget=r4 < /dev/null; then fail "$name" "dotnet run after changing a header failed"; return; fi
        if ! grep -q "answer: 91" "$LOG"; then fail "$name" "the r4 program didn't answer 91 after its header changed"; return; fi
    else
        echo "     (no qemu-system-arm: the microcontroller programs built, not run)"
    fi
    # After the header and .incbin checks, which a build here would weaken.
    if run_in "$dir" nativesource-mismatch-r4 build -p:ZeroTarget=r4 -p:AnswerFeature=Fixture.NativeAnser; then fail "$name" "the r4 build with a misspelled feature worked"; return; fi
    if ! grep -q "ZERO029: 'Fixture.NativeAnser' (Feature of the ZeroNativeSource 'native/answer.c')" "$LOG"; then fail "$name" "no ZERO029 for r4"; return; fi
    if ! run_in "$dir" nativesource-nocall-r4 build -p:ZeroTarget=r4 -p:NoCall=true; then fail "$name" "the r4 build that doesn't call the source failed"; return; fi
    if ! c64_usable; then
        echo "     (this host doesn't build for the C64 and the X16)"
        pass "$name"
        return
    fi
    local imports
    imports=$(fixture fsmosimports)
    for target in c64 cx16; do
        if run_in "$imports" mos-imports-$target build -p:ZeroTarget=$target; then fail "$name" "$target accepted native integers in an import"; return; fi
        if ! grep -q 'ZERO032: .*return type.*UIntPtr' "$LOG" || ! grep -q 'ZERO032: .*parameter 3.*IntPtr' "$LOG" || grep -q 'ZERO032: .*parameter [12] ' "$LOG"; then
            fail "$name" "$target should reject only the native integer result and parameter 3"; return
        fi
        if ! run_in "$dir" nativesource-$target build -p:ZeroTarget=$target; then fail "$name" "the $target build failed"; return; fi
        out=$dir/bin/Debug/$TFM/$target/nativesource.prg
        if ! grep -q cs_zn_answer "$out.elf"; then fail "$name" "the $target program has no cs_zn_answer"; return; fi
        if run_in "$dir" nativesource-mismatch-$target build -p:ZeroTarget=$target -p:AnswerFeature=Fixture.NativeAnser; then fail "$name" "the $target build with a misspelled feature worked"; return; fi
        if ! grep -q "ZERO029: 'Fixture.NativeAnser' (Feature of the ZeroNativeSource 'answer-6502.s')" "$LOG"; then fail "$name" "no ZERO029 for $target"; return; fi
    done
    # Only the file the assembly .includes changes: the C64 program is built again.
    echo 'ANSWER = 91' > "$dir/answer.inc"
    if ! run_in "$dir" nativesource-inc build -p:ZeroTarget=c64 -v:n; then fail "$name" "the build after changing answer.inc failed"; return; fi
    if ! grep -q "c64-link" "$LOG"; then fail "$name" "changing answer.inc didn't build the C64 program again"; return; fi
    # Only the file a labelled .incbin reads changes.
    printf 'v2' > "$dir/payload.bin"
    if ! run_in "$dir" nativesource-payload build -p:ZeroTarget=c64 -v:n; then fail "$name" "the build after changing payload.bin failed"; return; fi
    if ! grep -q "c64-link" "$LOG"; then fail "$name" "changing payload.bin didn't build the C64 program again"; return; fi
    # The C64's in VICE, where it is (c64/run.sh runs bin/c64/<name>.prg).
    if bash -c 'source ./env.sh && find_c64_emulator > /dev/null && [ -x "$LLVM_MOS/bin/llvm-nm" ]' 2> /dev/null; then
        mkdir -p bin/c64
        cp "$dir/bin/Debug/$TFM/c64/nativesource.prg" bin/c64/SdkNativeSource.prg
        cp "$dir/bin/Debug/$TFM/c64/nativesource.prg.elf" bin/c64/SdkNativeSource.prg.elf
        LOG=$WORK/nativesource-c64-run.log
        c64/run.sh SdkNativeSource < /dev/null > "$WORK/nativesource-c64.out" 2> "$LOG"
        local status=$?
        rm -f bin/c64/SdkNativeSource.prg bin/c64/SdkNativeSource.prg.elf
        if [ "$status" != 0 ]; then fail "$name" "the C64 program failed in VICE: $(tail -3 "$WORK/nativesource-c64.out" | tr '\n' ' ')"; return; fi
        if [ "$(cat "$WORK/nativesource-c64.out")" != "answer: 91" ]; then fail "$name" "the C64 program printed: $(cat "$WORK/nativesource-c64.out")"; return; fi
    else
        echo "     (no VICE or llvm-mos tools: the C64 program built, not run)"
    fi
    pass "$name"
}

# ZeroTarget=pico2 and r4: the first build downloads NativeAOT-LLVM and Arm
# Toolchain for Embedded into ZERO_TOOLS_CACHE (zero-bitcode's Tools.cs); a
# Mac runs both in Docker. The pico2 build makes the real board's UF2 (the
# RP2350's family, the vector table first and the boot ROM's IMAGE_DEF block
# at 0x40), its ELF, and QEMU's ELF; the r4's is for QEMU. Where
# qemu-system-arm is installed, dotnet run runs each there: a C# interrupt
# handler counts ten ticks and turns the LED over each time, and the program
# prints the arguments dotnet run passed (zero-bitcode qemu-run) and exits with
# their count. ZeroRun=board (a real Pico 2) can't run here: what's checked is
# that the board's program has its argument slot, and ZERO023.
test_arm_target() {
    local name="microcontroller targets" dir out target words
    can_build "$name" || return
    if [ "$HOST_RID" = osx-arm64 ] && ! docker info > /dev/null 2>&1; then
        skip "$name" "on a Mac the microcontrollers need Docker, which isn't running"; return
    fi
    dir=$(fixture blinky)
    if ! run_in "$dir" pico2 build -p:ZeroTarget=pico2; then fail "$name" "the pico2 build failed"; return; fi
    out=$dir/bin/Debug/$TFM/pico2
    for file in blinky.uf2 blinky.elf qemu/blinky.elf; do
        if [ ! -s "$out/$file" ]; then fail "$name" "no pico2/$file"; return; fi
    done
    # The first UF2 block: its magic, the family, and the IMAGE_DEF block in
    # the bytes it carries (at 32 in the block, 0x40 in flash).
    words=$(od -An -tx4 -N 32 "$out/blinky.uf2" | tr -s ' \n' ' ')
    if [[ "$words" != " 0a324655 9e5d5157 00002000 10000000 "*" e48bff59 " ]]; then fail "$name" "blinky.uf2's first block isn't an RP2350 one: $words"; return; fi
    words=$(od -An -tx4 -j $((32 + 0x40)) -N 20 "$out/blinky.uf2" | tr -s ' \n' ' ')
    if [ "$words" != " ffffded3 10210142 000001ff 00000000 ab123579 " ]; then fail "$name" "no IMAGE_DEF block at 0x40: $words"; return; fi
    if ! run_in "$dir" r4 build -p:ZeroTarget=r4; then fail "$name" "the r4 build failed"; return; fi
    if [ ! -s "$dir/bin/Debug/$TFM/r4/blinky.elf" ]; then fail "$name" "no r4/blinky.elf"; return; fi
    # A second build has nothing to do.
    if ! run_in "$dir" pico2-again build -p:ZeroTarget=pico2 -v:n; then fail "$name" "the second build failed"; return; fi
    if grep -q "arm-bitcode" "$LOG"; then fail "$name" "the second build compiled again"; return; fi
    if command -v qemu-system-arm > /dev/null 2>&1; then
        for target in pico2 r4; do
            run_in "$dir" run-$target run -p:ZeroTarget=$target -- one "two words" "" "50%,x" < /dev/null
            if [ $? != 4 ]; then fail "$name" "dotnet run in QEMU ($target) didn't exit with 4, its arguments' count"; return; fi
            if ! grep -q "ticks: 10, LED on: False" "$LOG"; then fail "$name" "dotnet run in QEMU ($target) printed something else"; return; fi
            if ! grep -q "argument: \[one\]" "$LOG" || ! grep -q "argument: \[two words\]" "$LOG" || ! grep -q "argument: \[\]" "$LOG" || ! grep -q "argument: \[50%,x\]" "$LOG"; then
                fail "$name" "dotnet run in QEMU ($target) didn't pass the arguments as they were"; return
            fi
        done
    else
        echo "     (no qemu-system-arm: built, not run)"
    fi
    # ZeroRun=board takes the arguments into a copy of the program; with no
    # serial port to read it stops before installing anything.
    if run_in "$dir" board run -p:ZeroTarget=pico2 -p:ZeroRun=board -p:ZeroBoardSerial=nothing-here -- one < /dev/null; then fail "$name" "ZeroRun=board ran without a board"; return; fi
    if ! grep -q "no serial port nothing-here\|Can't set up nothing-here\|There is no serial port nothing-here" "$LOG"; then fail "$name" "ZeroRun=board didn't stop at the missing serial port: $(grep -m1 'board-run' "$LOG")"; return; fi
    if run_in "$dir" run-bogus run -p:ZeroTarget=pico2 -p:ZeroRun=bogus < /dev/null || ! grep -q "ZERO023" "$LOG"; then fail "$name" "ZeroRun=bogus wasn't refused with ZERO023"; return; fi
    pass "$name"
}

# ZeroTarget=dotnet: the same project as an ordinary .NET program, with lib/
# compiled in. It needs the .NET SDK 11 (the program targets net11.0).
has_dotnet_11() { dotnet --list-sdks 2>/dev/null | grep -q '^11\.'; }
# Whether ZeroTarget=dotnet can build here: the .NET SDK 11, and on a Mac a
# payload with libzerocompat.dylib (one built off a Mac has none until CI's
# pack job adds it; Windows' libzerocompat.dll is in every payload).
DOTNET_TARGET_NEEDS="needs the .NET SDK 11, and on a Mac a payload with libzerocompat.dylib"
dotnet_target_usable() {
    has_dotnet_11 || return 1
    [ "$HOST_OS" != Darwin ] || [ -f "$ROOT/sdk/ZeroCSharp.Sdk/payload/dotnet/native/osx/libzerocompat.dylib" ]
}

test_dotnet_target() {
    local name="dotnet target" dir exe
    can_build "$name" || return
    if ! dotnet_target_usable; then skip "$name" "$DOTNET_TARGET_NEEDS"; return; fi
    dir=$(fixture dotnettarget)
    # Zero mode first: what the .NET build must print too.
    if ! run_in "$dir" dotnettarget-zero build; then fail "$name" "the zero-mode build failed"; return; fi
    exe=$(exe "$dir/bin/Debug/$TFM/dotnettarget")
    if ! (cd "$dir" && run_limited 60 "$WORK/dotnettarget-zero.txt" "$exe"); then fail "$name" "the zero-mode program failed"; return; fi
    if ! run_in "$dir" dotnettarget build -p:ZeroTarget=dotnet; then fail "$name" "the build for .NET failed"; return; fi
    # lib/'s own warnings stay out of the project's build.
    if grep -q 'warning' "$LOG" && ! grep -q ' 0 Warning(s)' "$LOG"; then fail "$name" "the build for .NET has warnings"; return; fi
    if [ ! -f "$dir/bin/Debug/net11.0/dotnettarget.dll" ]; then fail "$name" "no bin/Debug/net11.0/dotnettarget.dll"; return; fi
    LOG=$WORK/dotnettarget-dotnet.txt
    if ! (cd "$dir" && run_limited 60 "$LOG" dotnet bin/Debug/net11.0/dotnettarget.dll); then fail "$name" "the .NET program failed"; return; fi
    if [ "$(head -1 "$LOG")" != "on .NET" ] || [ "$(head -1 "$WORK/dotnettarget-zero.txt")" != "on zero" ]; then
        fail "$name" "the first lines aren't 'on zero' and 'on .NET'"; return
    fi
    tail -n +2 "$WORK/dotnettarget-zero.txt" > "$WORK/dotnettarget-zero.rest"
    tail -n +2 "$LOG" > "$WORK/dotnettarget-dotnet.rest"
    if ! same_output "$WORK/dotnettarget-dotnet.rest" "$WORK/dotnettarget-zero.rest" "$WORK/dotnettarget.diff"; then
        fail "$name" "on .NET it prints something else: $(cat "$WORK/dotnettarget.diff")"; return
    fi
    # NativeAOT: lib/ makes no code at run time, so it publishes without a
    # trim or AOT warning, and its fibers run.
    if ! run_in "$dir" dotnettarget-aot publish -c Release -p:ZeroTarget=dotnet -p:PublishAot=true; then
        fail "$name" "the NativeAOT publish failed"; return
    fi
    if grep -qE 'warning IL[0-9]+' "$LOG"; then fail "$name" "the NativeAOT publish has trim or AOT warnings: $(grep -oE 'warning IL[0-9]+[^[]*' "$LOG" | sort -u | head -3)"; return; fi
    LOG=$WORK/dotnettarget-aot.txt
    if ! (cd "$dir" && run_limited 60 "$LOG" "$(exe "bin/Release/net11.0/$HOST_RID/publish/dotnettarget")"); then fail "$name" "the NativeAOT program failed"; return; fi
    tail -n +2 "$LOG" > "$WORK/dotnettarget-aot.rest"
    if ! same_output "$WORK/dotnettarget-aot.rest" "$WORK/dotnettarget-zero.rest" "$WORK/dotnettarget-aot.diff"; then
        fail "$name" "with NativeAOT it prints something else: $(cat "$WORK/dotnettarget-aot.diff")"; return
    fi
    pass "$name"
}

# What `dotnet build` and `dotnet publish` leave for ZeroTarget=dotnet runs
# where it lands: in C# and F#, with lib/'s types and (F#) .NET's own, for any
# architecture and for this one, started from another folder. On macOS and
# Windows that takes the native helper library next to the program. Builds
# nothing native, so it runs on hosts that can't (Windows arm64).
test_dotnet_publish() {
    local name="dotnet publish" dir rid project types log out
    if ! dotnet_target_usable; then skip "$name" "$DOTNET_TARGET_NEEDS"; return; fi
    rid=$(dotnet --info | tr -d '\r' | sed -n 's/^ *RID: *//p' | head -1)
    # `dotnet --info` may name the distribution (ubuntu.24.04-x64).
    case "$rid" in
        win-* | osx-* | linux-*) ;;
        *) rid=linux-${rid##*-} ;;
    esac
    printf 'caf\303\251\n8 characters\n1 file\nchild exit 0, printed True\nsocket got 4 bytes\nstrlen 5\n' > "$WORK/dotnetpublish-Cs.expected"
    printf 'caf\303\251\n8 characters\ntask 42\nown import true\nown library 7\n' > "$WORK/dotnetpublish-Fs.expected"
    for project in Cs:Zero Fs:Zero Fs:Net; do
        types=${project#*:}
        project=${project%:*}
        log=dotnetpublish-$project-$types
        dir=$(fixture dotnetpublish "$log")
        mkdir -p "$dir/elsewhere"
        if ! run_in "$dir/$project" "$log-build" build -p:ZeroTarget=dotnet -p:ZeroDotnetTypes=$types ||
           ! run_in "$dir/$project" "$log-any" publish -c Release -p:ZeroTarget=dotnet -p:ZeroDotnetTypes=$types -o ../any ||
           ! run_in "$dir/$project" "$log-rid" publish -c Release -r "$rid" --self-contained false -p:ZeroTarget=dotnet -p:ZeroDotnetTypes=$types -o ../rid; then
            fail "$name" "$project with ZeroDotnetTypes=$types didn't build or publish"; return
        fi
        # Built for no one system, it runs on Windows too, from any host.
        for out in any/runtimes/win-x64 any/runtimes/win-arm64; do
            if [ ! -f "$dir/$out/native/libzerocompat.dll" ]; then
                fail "$name" "$project ($types): no $out/native/libzerocompat.dll"; return
            fi
        done
        for out in "$project/bin/Debug/net11.0" any rid; do
            LOG=$WORK/$log.txt
            if ! (cd "$dir/elsewhere" && run_limited 60 "$LOG" dotnet "../$out/$project.dll"); then
                fail "$name" "$project ($types) in $out failed"; return
            fi
            if ! same_output "$LOG" "$WORK/dotnetpublish-$project.expected" "$WORK/dotnetpublish.diff"; then
                fail "$name" "$project ($types) in $out: $(cat "$WORK/dotnetpublish.diff")"; return
            fi
        done
    done
    # An F# program starts with a startup hook: also in the ordinary build of
    # a project that publishes with NativeAOT. (A hook of the project's own can't
    # join it: a warning.)
    dir=$(fixture dotnetpublish dotnetpublish-hooks)/Fs
    sed 's|</Project>|<PropertyGroup><PublishAot>true</PublishAot></PropertyGroup></Project>|' "$dir/Fs.fsproj" > "$dir/Aot.fsproj"
    rm "$dir/Fs.fsproj"
    if ! run_in "$dir" dotnetpublish-hooks build Aot.fsproj -p:ZeroTarget=dotnet -p:AssemblyName=Fs; then fail "$name" "F# with PublishAot didn't build"; return; fi
    LOG=$WORK/dotnetpublish-hooks.txt
    if ! (cd "$dir" && run_limited 60 "$LOG" dotnet bin/Debug/net11.0/Fs.dll); then fail "$name" "the build of F# with PublishAot failed"; return; fi
    if ! same_output "$LOG" "$WORK/dotnetpublish-Fs.expected" "$WORK/dotnetpublish.diff"; then
        fail "$name" "the build of F# with PublishAot: $(cat "$WORK/dotnetpublish.diff")"; return
    fi
    if grep -q 'ZERO016' "$WORK/dotnetpublish-hooks.log" 2>/dev/null; then fail "$name" "F# without a hook of its own is warned about one"; return; fi
    echo '{ "configProperties": { "STARTUP_HOOKS": "Mine" } }' > "$dir/runtimeconfig.template.json"
    if ! run_in "$dir" dotnetpublish-hooks build Aot.fsproj -p:ZeroTarget=dotnet -p:AssemblyName=Fs ||
       ! grep -q 'warning ZERO016: STARTUP_HOOKS' "$LOG" ||
       ! grep -q '"STARTUP_HOOKS": "ZeroLib"' "$dir/bin/Debug/net11.0/Fs.runtimeconfig.json"; then
        fail "$name" "no warning about the project's own startup hook"; return
    fi
    # NativeAOT links what a program imports, so a process and a socket take
    # their own check. (Windows arm64's job has no NativeAOT linker set up.)
    if [ "$rid" = "$HOST_RID" ] && [ "$rid" != win-arm64 ]; then
        for project in Cs Fs; do
            log=dotnetpublish-$project-aot
            dir=$(fixture dotnetpublish "$log")
            if ! run_in "$dir/$project" "$log" publish -c Release -r "$rid" -p:ZeroTarget=dotnet -p:PublishAot=true -o ../aot; then
                fail "$name" "the NativeAOT publish of $project failed"; return
            fi
            # (FSharp.Core has two of its own, IL2104 and IL3053.)
            if grep 'warning IL' "$LOG" | grep -qv "Assembly 'FSharp.Core'"; then
                fail "$name" "the NativeAOT publish of $project has trim or AOT warnings: $(grep 'warning IL' "$LOG" | grep -v "Assembly 'FSharp.Core'" | head -2)"; return
            fi
            LOG=$WORK/$log.txt
            if ! (cd "$dir" && run_limited 60 "$LOG" "$(exe "aot/$project")"); then fail "$name" "the NativeAOT program $project failed"; return; fi
            if ! same_output "$LOG" "$WORK/dotnetpublish-$project.expected" "$WORK/dotnetpublish.diff"; then
                fail "$name" "$project with NativeAOT: $(cat "$WORK/dotnetpublish.diff")"; return
            fi
        done
    fi
    pass "$name"
}

# ZeroDotnetTypes=Net: .NET's own Task and streams in place of lib/'s, for a
# program that hands them to other .NET code.
test_dotnet_net_types() {
    local name="dotnet net types" dir
    can_build "$name" || return
    if ! dotnet_target_usable; then skip "$name" "$DOTNET_TARGET_NEEDS"; return; fi
    dir=$(fixture dotnetnet)
    if ! run_in "$dir" dotnetnet build -p:ZeroTarget=dotnet -p:ZeroDotnetTypes=Net; then fail "$name" "the build failed"; return; fi
    if grep -q 'warning' "$LOG" && ! grep -q ' 0 Warning(s)' "$LOG"; then fail "$name" "the build has warnings"; return; fi
    LOG=$WORK/dotnetnet.txt
    if ! (cd "$dir" && run_limited 60 "$LOG" dotnet bin/Debug/net11.0/dotnetnet.dll); then fail "$name" "the program failed"; return; fi
    cat > "$WORK/dotnetnet.expected" <<'EXPECTED'
Task is .NET's: True
Stream is .NET's: True
1000 characters, compressed to fewer than 100 bytes: True
after await, on the same thread: True
sum of squares 55
arena: 300
EXPECTED
    if ! same_output "$LOG" "$WORK/dotnetnet.expected" "$WORK/dotnetnet.diff"; then
        fail "$name" "it prints something else: $(cat "$WORK/dotnetnet.diff")"; return
    fi
    # NativeAOT, with lib/ as the ZeroCSharp.Dotnet.Net assembly: no trim or
    # AOT warning from it, and its fibers run.
    if ! run_in "$dir" dotnetnet-aot publish -c Release -p:ZeroTarget=dotnet -p:ZeroDotnetTypes=Net -p:PublishAot=true; then
        fail "$name" "the NativeAOT publish failed"; return
    fi
    if grep -qE 'warning IL[0-9]+' "$LOG"; then fail "$name" "the NativeAOT publish has trim or AOT warnings: $(grep -oE 'warning IL[0-9]+[^[]*' "$LOG" | sort -u | head -3)"; return; fi
    LOG=$WORK/dotnetnet-aot.txt
    if ! (cd "$dir" && run_limited 60 "$LOG" "$(exe "bin/Release/net11.0/$HOST_RID/publish/dotnetnet")"); then fail "$name" "the NativeAOT program failed"; return; fi
    if ! same_output "$LOG" "$WORK/dotnetnet.expected" "$WORK/dotnetnet-aot.diff"; then
        fail "$name" "with NativeAOT it prints something else: $(cat "$WORK/dotnetnet-aot.diff")"; return
    fi
    # The default is lib/'s own: the same program doesn't build with it (no StreamWriter there).
    dir=$(fixture dotnetnet dotnetnet-zero)
    if run_in "$dir" dotnetnet-zero build -p:ZeroTarget=dotnet; then fail "$name" "it built with lib/'s own types too"; return; fi
    dir=$(fixture dotnetnet dotnetnet-bad)
    if run_in "$dir" dotnetnet-bad build -p:ZeroTarget=dotnet -p:ZeroDotnetTypes=Bcl; then fail "$name" "ZeroDotnetTypes=Bcl built"; return; fi
    if ! grep -q "ZERO016" "$LOG" || ! grep -q "Zero .* or Net" "$LOG"; then fail "$name" "no ZERO016 for ZeroDotnetTypes=Bcl"; return; fi
    pass "$name"
}

# F# on ZeroTarget=dotnet: an F# library (task { } over Task.Run) used by an
# F# program, both on one lib/ assembly (ZeroCSharp.Dotnet). As in
# dotnet_target, zero mode first, and the .NET builds must print the same:
# with lib/'s types, and with .NET's own (ZeroDotnetTypes=Net).
test_dotnet_fsharp() {
    local name="dotnet fsharp" dir exe
    can_build "$name" || return
    if ! dotnet_target_usable; then skip "$name" "$DOTNET_TARGET_NEEDS"; return; fi
    if ! ls "$FEED"/ZeroCSharp.Dotnet.*.nupkg > /dev/null 2>&1; then fail "$name" "no ZeroCSharp.Dotnet in $FEED"; return; fi
    dir=$(fixture dotnetfsharp)
    if ! run_in "$dir/App" dotnetfsharp-zero build; then fail "$name" "the zero-mode build failed"; return; fi
    exe=$(exe "$dir/App/bin/Debug/$TFM/App")
    if ! (cd "$dir/App" && run_limited 60 "$WORK/dotnetfsharp-zero.txt" "$exe"); then fail "$name" "the zero-mode program failed"; return; fi
    if ! run_in "$dir/App" dotnetfsharp build -p:ZeroTarget=dotnet; then fail "$name" "the build for .NET failed"; return; fi
    if [ ! -f "$dir/App/bin/Debug/net11.0/App.dll" ] || [ ! -f "$dir/App/bin/Debug/net11.0/ZeroLib.dll" ]; then
        fail "$name" "no App.dll and ZeroLib.dll in bin/Debug/net11.0"; return
    fi
    LOG=$WORK/dotnetfsharp-dotnet.txt
    if ! (cd "$dir/App" && run_limited 60 "$LOG" dotnet bin/Debug/net11.0/App.dll); then fail "$name" "the .NET program failed"; return; fi
    without_cr "$LOG"
    if [ "$(head -1 "$LOG")" != "on .NET" ] || [ "$(head -1 "$WORK/dotnetfsharp-zero.txt")" != "on zero" ]; then
        fail "$name" "the first lines aren't 'on zero' and 'on .NET'"; return
    fi
    tail -n +2 "$WORK/dotnetfsharp-zero.txt" > "$WORK/dotnetfsharp-zero.rest"
    tail -n +2 "$LOG" > "$WORK/dotnetfsharp-dotnet.rest"
    if ! same_output "$WORK/dotnetfsharp-dotnet.rest" "$WORK/dotnetfsharp-zero.rest" "$WORK/dotnetfsharp.diff"; then
        fail "$name" "on .NET it prints something else: $(cat "$WORK/dotnetfsharp.diff")"; return
    fi
    # And with .NET's own Task (FSharp.Core's task { }, ZeroLib.Net): the same source.
    if ! run_in "$dir/App" dotnetfsharp-net build -p:ZeroTarget=dotnet -p:ZeroDotnetTypes=Net; then fail "$name" "the build with ZeroDotnetTypes=Net failed"; return; fi
    if [ ! -f "$dir/App/bin/Debug/net11.0/ZeroLib.Net.dll" ]; then fail "$name" "no ZeroLib.Net.dll with ZeroDotnetTypes=Net"; return; fi
    LOG=$WORK/dotnetfsharp-net.txt
    if ! (cd "$dir/App" && run_limited 60 "$LOG" dotnet bin/Debug/net11.0/App.dll); then fail "$name" "the program with ZeroDotnetTypes=Net failed"; return; fi
    without_cr "$LOG"
    tail -n +2 "$LOG" > "$WORK/dotnetfsharp-net.rest"
    if [ "$(head -1 "$LOG")" != "on .NET" ] || ! same_output "$WORK/dotnetfsharp-net.rest" "$WORK/dotnetfsharp-zero.rest" "$WORK/dotnetfsharp.diff"; then
        fail "$name" "with ZeroDotnetTypes=Net it prints something else: $(cat "$WORK/dotnetfsharp.diff")"; return
    fi
    # Write once, use anywhere: the library packed with ZeroDotnetTypes=Net,
    # installed in a plain C# project (no zero SDK), gets what it needs
    # (ZeroCSharp.Dotnet.Net, as a dependency) and gives the same answer.
    rm -rf "$WORK/dotnetfsharp-feed" "${NUGET_PACKAGES:-$HOME/.nuget/packages}/shapes"
    if ! run_in "$dir/Shapes" dotnetfsharp-pack pack -p:ZeroTarget=dotnet -p:ZeroDotnetTypes=Net -o "$WORK/dotnetfsharp-feed"; then fail "$name" "packing the library failed"; return; fi
    mkdir -p "$dir/PlainCs"
    cat > "$dir/PlainCs/PlainCs.csproj" <<'EOF2'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net11.0</TargetFramework>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Shapes" Version="1.0.0" />
  </ItemGroup>
</Project>
EOF2
    cat > "$dir/PlainCs/Program.cs" <<'EOF2'
using Microsoft.FSharp.Collections;
using System.Threading;
using System.Threading.Tasks;

// The fiber's awaits use its context. The plain .NET caller's await
// must not post back to the stopped scheduler (#444).
static async Task CheckFiber()
{
    var context = SynchronizationContext.Current;
    await Task.Yield();
    if (context == null || SynchronizationContext.Current != context)
        throw new System.Exception("Lost the fiber context");
}

Task work = null;
Fiber.Spawn(0, _ => { work = CheckFiber(); Fiber.Yield(); });
Fiber.Run();
if (SynchronizationContext.Current != null)
    throw new System.Exception("Fiber.Run left a context on the caller");
await Task.Yield();
await work;

var shapes = ListModule.OfArray(new[] { Shapes.Shape.NewCircle(1), Shapes.Shape.NewSquare(2), Shapes.Shape.NewCircle(3) });
System.Console.WriteLine($"total {Shapes.totalArea(shapes).Result}");
EOF2
    cat > "$dir/PlainCs/nuget.config" <<EOF2
<configuration>
  <packageSources>
    <clear />
    <add key="shapes" value="$(native_path "$WORK/dotnetfsharp-feed")" />
    <add key="zero" value="$(native_path "$FEED")" />
    <add key="nuget" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
</configuration>
EOF2
    if ! run_in "$dir/PlainCs" dotnetfsharp-plaincs build; then fail "$name" "a plain C# project with the packed library didn't build"; return; fi
    LOG=$WORK/dotnetfsharp-plaincs.txt
    if ! (cd "$dir/PlainCs" && run_limited 60 "$LOG" dotnet bin/Debug/net11.0/PlainCs.dll); then fail "$name" "the plain C# program failed"; return; fi
    without_cr "$LOG"
    if [ "$(cat "$LOG")" != "$(grep '^total ' "$WORK/dotnetfsharp-zero.txt")" ]; then
        fail "$name" "the plain C# program printed '$(cat "$LOG")', not zero mode's '$(grep '^total ' "$WORK/dotnetfsharp-zero.txt")'"; return
    fi
    # But an F# zero program built with lib/'s own Task can't take it: it would
    # get both lib/ assemblies (ZERO016).
    mkdir -p "$dir/Mixed"
    cp "$dir/PlainCs/nuget.config" "$dir/Mixed/"
    cat > "$dir/Mixed/Mixed.fsproj" <<EOF2
<Project Sdk="ZeroCSharp.Sdk/$VERSION">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="Program.fs" />
    <PackageReference Include="Shapes" Version="1.0.0" />
  </ItemGroup>
</Project>
EOF2
    echo 'printfn "%d" (Shapes.area (Shapes.Square 2))' > "$dir/Mixed/Program.fs"
    if run_in "$dir/Mixed" dotnetfsharp-mixed build -p:ZeroTarget=dotnet; then fail "$name" "a program built with lib/'s Task took a library built with ZeroDotnetTypes=Net"; return; fi
    if ! grep -q "ZERO016" "$LOG" || ! grep -q "built with ZeroDotnetTypes=Net" "$LOG"; then fail "$name" "no ZERO016 for mixing the two lib/ builds"; return; fi
    # With Net, C# zero projects take lib/ as the same assembly: a C# program
    # using the F# library and a C# zero library of its own.
    mkdir -p "$dir/CsLib" "$dir/CsApp"
    cat > "$dir/CsLib/CsLib.csproj" <<EOF2
<Project Sdk="ZeroCSharp.Sdk/$VERSION">
  <PropertyGroup>
    <OutputType>Library</OutputType>
  </PropertyGroup>
</Project>
EOF2
    cat > "$dir/CsLib/Doubler.cs" <<'EOF2'
using System.Threading.Tasks;

public static class Doubler
{
    // Through a channel between two fibers: lib/'s, beside .NET's Task.
    public static async Task<int> TwiceAsync(int x)
    {
        await Task.Delay(1);
        var work = new Work { Channel = new FiberChannel<int>(1), Input = x };
        Fiber.Spawn(work, static w => { w.Channel.Send(w.Input * 2); w.Channel.Close(); });
        Fiber.Spawn(work, static w => { while (w.Channel.Receive(out int v)) w.Result = v; });
        Fiber.Run();
        return work.Result;
    }

    sealed class Work
    {
        public FiberChannel<int> Channel;
        public int Input, Result;
    }
}
EOF2
    cat > "$dir/CsApp/CsApp.csproj" <<EOF2
<Project Sdk="ZeroCSharp.Sdk/$VERSION">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="../Shapes/Shapes.fsproj" />
    <ProjectReference Include="../CsLib/CsLib.csproj" />
  </ItemGroup>
</Project>
EOF2
    cat > "$dir/CsApp/Program.cs" <<'EOF2'
using System;
using Microsoft.FSharp.Collections;

var shapes = ListModule.OfArray(new[] { Shapes.Shape.NewCircle(1), Shapes.Shape.NewSquare(2), Shapes.Shape.NewCircle(3) });
Console.WriteLine($"total {Shapes.totalArea(shapes).Result}");
Console.WriteLine($"twice {await Doubler.TwiceAsync(21)}");
EOF2
    if ! run_in "$dir/CsApp" dotnetfsharp-csapp build -p:ZeroTarget=dotnet -p:ZeroDotnetTypes=Net; then fail "$name" "a C# program with the F# library and a C# library didn't build with Net"; return; fi
    LOG=$WORK/dotnetfsharp-csapp.txt
    if ! (cd "$dir/CsApp" && run_limited 60 "$LOG" dotnet bin/Debug/net11.0/CsApp.dll); then fail "$name" "the C# program with Net failed"; return; fi
    without_cr "$LOG"
    if [ "$(head -1 "$LOG")" != "$(grep '^total ' "$WORK/dotnetfsharp-zero.txt")" ] || [ "$(sed -n 2p "$LOG")" != "twice 42" ]; then
        fail "$name" "the C# program with Net printed: $(tr '\n' ' ' < "$LOG")"; return
    fi
    pass "$name"
}

# What ZeroTarget=dotnet doesn't build yet says so (ZERO016), and an older
# .NET SDK is told which one it needs.
test_dotnet_target_errors() {
    local name="dotnet target errors" dir
    # (With the .NET SDK 10, .NET's own NETSDK1045 for net11.0 comes first.)
    if has_dotnet_11; then
        dir=$(fixture fs-with-libs dotnet-cslib)
        if run_in "$dir/CsLib" dotnet-cslib build -p:ZeroTarget=dotnet; then fail "$name" "a C# library built"; return; fi
        if ! grep -q "ZERO016" "$LOG" || ! grep -q "not C# libraries" "$LOG"; then fail "$name" "no ZERO016 for a C# library"; return; fi
        # [ThreadStatic] fields the fibers of a thread can't share on .NET: a
        # warning for each, none for the one that is carried.
        dir=$(fixture threadstatic-warn)
        if ! run_in "$dir" threadstatic-warn build -p:ZeroTarget=dotnet; then fail "$name" "the [ThreadStatic] program didn't build"; return; fi
        if ! grep -q "ZERO024.*Hidden.t_secret.*declare 'Hidden' partial" "$LOG" || ! grep -q "ZERO024.*Hidden.t_point" "$LOG" \
            || ! grep -q "ZERO024.*Cache.t_items.*generic" "$LOG" \
            || ! grep -q "ZERO024.*Plain.t_x.*declare 'Plain' partial" "$LOG" \
            || ! grep -q "ZERO024.*Guarded.t_guarded.*drop 'readonly'" "$LOG"; then
            fail "$name" "no ZERO024 for each [ThreadStatic] field that isn't carried"; return
        fi
        if grep -q "ZERO024.*Carried" "$LOG"; then fail "$name" "ZERO024 for a [ThreadStatic] field that is carried"; return; fi
    fi
    dir=$(fixture dotnettarget dotnet-oldsdk)
    if run_in "$dir" dotnet-oldsdk build -p:ZeroTarget=dotnet -p:NETCoreSdkVersion=10.0.404; then fail "$name" "the build with the .NET SDK 10 succeeded"; return; fi
    if ! grep -q "ZERO016" "$LOG" || ! grep -q "11.0.100 or newer" "$LOG"; then fail "$name" "no ZERO016 for the .NET SDK 10"; return; fi
    pass "$name"
}

test_bad_target() {
    local name="bad target" dir
    can_build "$name" || return
    dir=$(fixture native badtarget)
    if run_in "$dir" bad-rid build -r linux-x64; then fail "$name" "accepted -r"; return; fi
    if ! grep -q 'ZERO030: .*ZeroTarget' "$LOG"; then fail "$name" "no guidance for -r"; return; fi
    if ! run_in "$dir" rid-dotnet msbuild -t:ZeroCheckRuntimeIdentifier -p:RuntimeIdentifier=linux-x64 -p:ZeroTargets=dotnet; then
        fail "$name" "rejected a RID for .NET alone"; return
    fi
    if run_in "$dir" rid-mixed msbuild -t:ZeroCheckRuntimeIdentifier -p:RuntimeIdentifier=linux-x64 "-p:ZeroTargets=linux-x64%3Bdotnet" || ! grep -q ZERO030 "$LOG"; then
        fail "$name" "missing ZERO030 for mixed targets"; return
    fi
    if ! run_in "$dir" uefi-define msbuild -p:ZeroTarget=uefi-arm64 -getProperty:DefineConstants || ! grep -qw UEFI "$LOG"; then
        fail "$name" "UEFI missing from the first compile"; return
    fi
    if run_in "$dir" badtarget build -p:ZeroTarget=mac-arm64; then fail "$name" "the build succeeded"; return; fi
    if ! grep -q 'linux-x64, linux-arm64, linux-musl-x64, linux-musl-arm64, win-x64' "$LOG"; then fail "$name" "the error doesn't list the targets"; return; fi
    pass "$name"
}

test_path_with_spaces() {
    local name="path with spaces" dir out
    can_build "$name" || return
    dir=$(fixture native "spaces dir/native")
    if ! run_in "$dir" spaces build; then fail "$name" "dotnet build failed"; return; fi
    out=$("$(exe "$dir/bin/Debug/$TFM/native")"); if [ "$out" != hi ]; then fail "$name" "printed '$out'"; return; fi
    pass "$name"
}

test_compile_items() {
    local name="compile items" dir out
    can_build "$name" || return
    dir=$(fixture subfolders)
    if ! run_in "$dir" subfolders build; then fail "$name" "dotnet build failed"; return; fi
    out=$("$(exe "$dir/bin/Debug/$TFM/subfolders")"); if [ "$out" != "from b" ]; then fail "$name" "printed '$out'"; return; fi
    pass "$name"
}

# Whether the last log shows bflat being run.
ran_bflat() { grep -qE 'tools/bflat/bflat(\.exe)?" build' "$LOG"; }

test_incremental() {
    local name="incremental" dir
    can_build "$name" || return
    dir=$(fixture native incremental)
    if ! run_in "$dir" incremental-1 build -v:n || ! ran_bflat; then fail "$name" "the first build didn't run bflat"; return; fi
    if ! run_in "$dir" incremental-2 build -v:n || ran_bflat; then fail "$name" "an unchanged project ran bflat again"; return; fi
    sleep 1; touch "$dir/Program.cs"
    if ! run_in "$dir" incremental-3 build -v:n || ! ran_bflat; then fail "$name" "a changed source didn't run bflat"; return; fi
    pass "$name"
}

test_bflat_failure_fails_the_build() {
    local name="bflat failure fails the build" dir
    can_build "$name" || return
    dir=$(fixture badimport)
    if run_in "$dir" badimport build; then fail "$name" "the build succeeded"; return; fi
    if ! ran_bflat; then fail "$name" "it failed before bflat ran"; return; fi
    # The build fails because bflat did (its command exited with an error), over
    # the import it can't bind.
    if ! grep -qE 'tools/bflat/bflat(\.exe)?" build @.*exited with code' "$LOG"; then fail "$name" "the failing command wasn't bflat"; return; fi
    # Debug isn't optimized, and bflat then fails before naming the function: on
    # the runtime support that binding at run time would need (zerocore/README.md).
    if ! grep -q 'InteropHelpers' "$LOG"; then fail "$name" "Debug: the error doesn't name InteropHelpers"; return; fi
    if run_in "$dir" badimport-release build -c Release; then fail "$name" "the Release build succeeded"; return; fi
    if ! grep -qE 'tools/bflat/bflat(\.exe)?" build @.*exited with code' "$LOG"; then fail "$name" "Release: the failing command wasn't bflat"; return; fi
    if ! grep -q 'nosuchfunction' "$LOG"; then fail "$name" "Release: the error doesn't name nosuchfunction"; return; fi
    pass "$name"
}

test_size() {
    local name="size" dir
    can_build "$name" || return
    dir=$(fixture native size)
    if ! run_in "$dir" size build -v:n -p:ZeroOptimizeFor=Size -p:ZeroVariantDispatch=false; then fail "$name" "dotnet build failed"; return; fi
    if ! grep -q 'bflat arguments:.* -Os' "$LOG"; then fail "$name" "bflat wasn't given -Os"; return; fi
    if ! grep -q 'bflat arguments:.*--feature Zero.VariantDispatch=false' "$LOG"; then fail "$name" "bflat did not receive ZeroVariantDispatch=false"; return; fi
    pass "$name"
}

# Release builds leave out debug information and the symbol table
# (ZeroStripSymbols), and changing the setting relinks: on macOS too, where
# ld64.lld's command line is a file of its own. Both targets build anywhere.
# elf_segments_end <file>: where the last segment of a 64-bit ELF program ends
# (the largest p_offset + p_filesz of its program headers).
elf_segments_end() {
    local phoff phentsize phnum i at offset size end=0
    read -r phoff < <(od -An -t u8 -j 32 -N 8 "$1")
    read -r phentsize phnum < <(od -An -t u2 -j 54 -N 4 "$1")
    for ((i = 0; i < phnum; i++)); do
        at=$((phoff + i * phentsize))
        read -r offset < <(od -An -t u8 -j $((at + 8)) -N 8 "$1")
        read -r size < <(od -An -t u8 -j $((at + 32)) -N 8 "$1")
        if ((offset + size > end)); then end=$((offset + size)); fi
    done
    echo "$end"
}

test_strip_symbols() {
    local name="strip symbols" dir t out stripped kept
    can_build "$name" || return
    for t in linux-x64 osx-arm64; do
        dir=$(fixture native "strip-$t")
        out="$dir/bin/Release/$TFM/$t/native"
        if ! run_in "$dir" "strip-$t" build -c Release -p:ZeroTarget=$t; then fail "$name" "$t: dotnet build -c Release failed"; return; fi
        stripped=$(wc -c < "$out")
        if ! run_in "$dir" "strip-$t-kept" build -c Release -p:ZeroTarget=$t -p:ZeroStripSymbols=false; then fail "$name" "$t: the build with ZeroStripSymbols=false failed"; return; fi
        kept=$(wc -c < "$out")
        if [ "$kept" -le "$stripped" ]; then fail "$name" "$t: ZeroStripSymbols=false didn't relink with symbols ($stripped, then $kept bytes)"; return; fi
    done
    # Linux: the stripped program has no section headers (e_shoff, at 40, is
    # 0), ends where its last segment does, and runs (on a Linux host, for
    # that host); with the crash trace asked for (StackTraceSupport=true) it
    # keeps its unwind tables, so it's larger.
    t=linux-x64
    if [ "$HOST_OS" = Linux ]; then t=$HOST_RID; fi
    dir=$(fixture native "strip-trim")
    out="$dir/bin/Release/$TFM/$t/native"
    if ! run_in "$dir" strip-trim build -c Release -p:ZeroTarget=$t; then fail "$name" "trim: dotnet build -c Release failed"; return; fi
    stripped=$(wc -c < "$out")
    if [ "$(od -An -t u8 -j 40 -N 8 "$out" | tr -d ' ')" != 0 ]; then fail "$name" "the Linux Release program still has section headers"; return; fi
    if [ "$(elf_segments_end "$out")" -ne "$stripped" ]; then fail "$name" "the Linux Release program ($stripped bytes) doesn't end where its last segment does ($(elf_segments_end "$out"))"; return; fi
    if [ "$HOST_OS" = Linux ] && [ "$("$out")" != hi ]; then fail "$name" "the trimmed Linux Release program didn't print hi"; return; fi
    if ! run_in "$dir" strip-trim-unwind build -c Release -p:ZeroTarget=$t -p:StackTraceSupport=true; then fail "$name" "trim: the build with StackTraceSupport=true failed"; return; fi
    kept=$(wc -c < "$out")
    if [ "$kept" -le "$stripped" ]; then fail "$name" "StackTraceSupport=true didn't keep the unwind tables ($stripped, then $kept bytes)"; return; fi
    pass "$name"
}

# A program stopped by a throw nothing caught prints where it was, one line
# of offsets under the message (Environment.FailFast): in Debug builds, and in
# others with StackTraceSupport=true, .NET's property. A Release build leaves
# the line out (bflat --feature), so it doesn't grow unasked.
test_crash_trace() {
    local name="crash trace" dir exe out config
    can_build "$name" || return
    dir=$(fixture crashtrace)
    for config in Debug Release-on Release; do
        case "$config" in
            Debug)      run_in "$dir" crashtrace-debug build -v:n ;;
            Release-on) run_in "$dir" crashtrace-release-on build -c Release -v:n -p:StackTraceSupport=true ;;
            Release)    run_in "$dir" crashtrace-release build -c Release -v:n ;;
        esac || { fail "$name" "$config: dotnet build failed"; return; }
        exe=$(exe "$dir/bin/${config%-on}/$TFM/crashtrace")
        out=$("$exe" 2>&1 | tr -d '\r')
        if [[ "$out" != *"Unhandled exception: stopped on purpose"* ]]; then fail "$name" "$config: no message: '$out'"; return; fi
        if [ "$config" = Release ]; then
            if ! grep -q 'bflat arguments:.*--feature Zero.Diagnostics.CrashTrace=false' "$LOG"; then fail "$name" "Release: bflat wasn't given the feature switch"; return; fi
            if grep -q '^at ' <<< "$out"; then fail "$name" "Release: printed a trace: '$out'"; return; fi
        else
            if grep -q 'bflat arguments:.*Zero.Diagnostics.CrashTrace=false' "$LOG"; then fail "$name" "$config: bflat was given the switch off"; return; fi
            if ! grep -qE '^at( \+0x[0-9a-f]+)+$' <<< "$out"; then fail "$name" "$config: no trace under the message: '$out'"; return; fi
        fi
    done
    pass "$name"
}

# Allocation-site traces use the same maps and streaming parser as crashes.
# Only leading runtime helpers disappear: similarly named application methods
# and any runtime frame below an application frame must remain.
test_allocation_report_names() {
    local name="allocation report names" dir=$WORK/allocation-report-names tool
    tool=$ROOT/sdk/ZeroCSharp.Sdk/payload/tools/zero-bitcode/zero-bitcode.dll
    mkdir -p "$dir"
    cat > "$dir/sites.map" <<'EOF'
             VMA              LMA     Size Align Out     In      Symbol
          400100           400100      100     16 .text
          400110           400110       10     1                 S_P_CoreLib_System_Runtime_AllocationReport__Allocate
          400120           400120       10     1                 S_P_CoreLib_System_Runtime_ObjectAllocator__AllocateFromHeap
          400130           400130       10     1                 S_P_CoreLib_System_Runtime_RuntimeExports__AllocateZeroed
          400140           400140       10     1                 S_P_CoreLib_System_Runtime_RuntimeExports__RhpNewArray
          400150           400150       10     1                 Example_Program__FirstSite
          400160           400160       10     1                 Example_System_Runtime_RuntimeExports__Allocate
          400170           400170       10     1                 S_P_CoreLib_System_Runtime_RuntimeExports__NewArray
          400180           400180       10     1                 S_P_CoreLib_System_Runtime_RuntimeExports__RhBox
EOF
    printf 'never freed: 117 bytes in 1 allocations\n  117 bytes in 1 allocations\nat +0x111 +0x121 +0x131 +0x141 +0x171 +0x181 +0x151 +0x161 +0x111\n' > "$dir/input.txt"
    LOG=$dir/named.log
    if ! dotnet "$tool" name-trace "$dir/sites.map" "$dir/input.txt" > "$LOG" 2>&1; then fail "$name" "name-trace failed"; return; fi
    cat > "$dir/expected.txt" <<'EOF'
never freed: 117 bytes in 1 allocations
  117 bytes in 1 allocations
   at Example_Program__FirstSite +0x1
   at Example_System_Runtime_RuntimeExports__Allocate +0x1
   at S_P_CoreLib_System_Runtime_AllocationReport__Allocate +0x1
EOF
    if ! same_output "$LOG" "$dir/expected.txt" "$dir/diff.txt"; then fail "$name" "$(cat "$dir/diff.txt")"; return; fi
    pass "$name"
}

# Reports run on normal return and Environment.Exit, independently of crash
# traces. The baseline includes a list object, but not its freed backing arrays
# or the arena's scoped array. Lasting() deliberately escapes that arena.
test_allocation_report() {
    local name="allocation report" dir exe map out base bytes count added mode status allocations frame tables
    can_build "$name" || return
    dir=$(fixture allocationreport)
    exe=$(exe "$dir/bin/Release/$TFM/allocationreport")
    map="$dir/bin/Release/$TFM/allocationreport.map"
    if ! run_in "$dir" allocationreport-off build -c Release -v:n; then fail "$name" "default build failed"; return; fi
    out=$("$exe" 1 2>&1)
    if [[ "$out" == *"never freed:"* ]] || [ -e "$map" ]; then fail "$name" "Release enabled allocation diagnostics by default"; return; fi
    if grep -q '<MethodCode Name="S_P_CoreLib_System_Runtime_AllocationReport__' "$dir/obj/Release/$TFM/zero-native.$HOST_RID.map.xml"; then
        fail "$name" "default-off program retained allocation report methods"; return
    fi
    if ! run_in "$dir" allocationreport-on build -c Release -v:n -p:ZeroAllocationReport=true -p:StackTraceSupport=false -p:ZeroUnwindTables=false; then fail "$name" "opt-in build failed"; return; fi
    if [ ! -s "$map" ]; then fail "$name" "Release opt-in wrote no map"; return; fi
    # The report walks the stack: through the unwind tables on x64, so they
    # stay; through frame records on linux-arm64, so they go there.
    tables=present
    if [ "$HOST_RID" = linux-arm64 ]; then tables=absent; fi
    if ! grep -q 'bflat arguments:.*--feature Zero.Diagnostics.AllocationReport=true' "$LOG" ||
       ! grep -q 'bflat arguments:.*--feature Zero.Diagnostics.CrashTrace=false' "$LOG" ||
       { [ "$tables" = present ] && grep -q 'bflat arguments:.*no-unwind-tables.ld' "$LOG"; } ||
       { [ "$tables" = absent ] && ! grep -q 'bflat arguments:.*no-unwind-tables.ld' "$LOG"; }; then
        fail "$name" "opt-in didn't keep the unwind tables it needs (expected: $tables)"; return
    fi
    base=$("$exe" 0 2>&1 | tr -d '\r')
    bytes=$(sed -n 's/^never freed: \([0-9]*\) bytes in [0-9]* allocations$/\1/p' <<< "$base")
    count=$(sed -n 's/^never freed: [0-9]* bytes in \([0-9]*\) allocations$/\1/p' <<< "$base")
    if [ -z "$bytes" ] || [ -z "$count" ] || [ "$bytes" -ge 4096 ]; then fail "$name" "scoped or freed arrays were counted: '$base'"; return; fi
    for mode in 1 2 3; do
        "$exe" "$mode" > "$WORK/allocationreport-out.txt" 2> "$WORK/allocationreport-saved.txt"
        status=$?
        if { [ "$mode" != 2 ] && [ "$status" != 0 ]; } || { [ "$mode" = 2 ] && [ "$status" != 23 ]; }; then fail "$name" "mode $mode: exit $status"; return; fi
        added=$(sed -n 's/^added bytes: \([0-9]*\)\r*$/\1/p' "$WORK/allocationreport-out.txt")
        if [ -z "$added" ]; then fail "$name" "mode $mode: missing allocation size"; return; fi
        # Three FirstSite, SecondSite, LastingSite and two strings; mode 3
        # adds 64 of each site per thread and this thread's statics.
        allocations=7
        [ "$mode" != 3 ] || allocations=264
        out=$(tr -d '\r' < "$WORK/allocationreport-saved.txt")
        if [ "$(grep -c '^never freed:' <<< "$out")" != 1 ] ||
           ! grep -qx "never freed: $((bytes + added)) bytes in $((count + allocations)) allocations" <<< "$out"; then
            fail "$name" "mode $mode: wrong never-freed totals: '$out'"; return
        fi
        if ! run_in "$dir" allocationreport-saved build -t:ZeroNameTrace -c Release -p:ZeroTrace="$WORK/allocationreport-saved.txt"; then fail "$name" "saved report naming failed"; return; fi
        # LastingSite allocates inside a using block. Its generated try
        # method must name the site even when the caller is off the trace.
        for frame in FirstSite SecondSite 'LastingSite_ZeroTry[0-9]+_[0-9]+_' ConcatFirst ConcatSecond; do
            if ! grep -Eq "_Program__${frame} \+0x" "$LOG"; then fail "$name" "missing $frame in named report"; return; fi
        done
        # Both reach the heap through String.Concat: still two sites.
        if ! awk '/[0-9]+ bytes in [0-9]+ allocations/ { if (a && b) both = 1; a = b = 0 }
                  /_Program__ConcatFirst \+0x/ { a = 1 }
                  /_Program__ConcatSecond \+0x/ { b = 1 }
                  END { if (a && b) both = 1; exit both }' "$LOG"; then
            fail "$name" "mode $mode: the two concatenations are one site"; return
        fi
        if grep -q '^   at S_P_CoreLib_System_Runtime_\(AllocationReport__\|RuntimeExports__Allocate\|ObjectAllocator__AllocateFromHeap\)' "$LOG"; then
            fail "$name" "named allocation sites start in runtime helpers"; return
        fi
    done
    if ! run_in "$dir" allocationreport-run run -c Release --no-build -p:ZeroAllocationReport=true -- 1; then fail "$name" "dotnet run failed"; return; fi
    if ! grep -q '_Program__FirstSite +0x' "$LOG"; then fail "$name" "Release dotnet run didn't name allocation sites"; return; fi
    pass "$name"
}

# The names for that line: Debug builds write the linker's map beside the
# program, and dotnet run names the trace from it (zero-bitcode run-named:
# the program runs with the console as it is, and the methods follow its
# trace line). A saved trace is named with the ZeroNameTrace target. Release
# builds, with no trace, write no map.
test_crash_trace_names() {
    local name="crash trace names" dir exe map out frames frame
    can_build "$name" || return
    dir=$(fixture crashtrace)
    exe=$(exe "$dir/bin/Debug/$TFM/crashtrace")
    map="$dir/bin/Debug/$TFM/crashtrace.map"
    # ILC names a method after the native program's assembly (a name of
    # the SDK's own), then <Type>__<Method>.
    frames=("_Program__Fail +0x" "_Program__Main +0x")
    if ! run_in "$dir" crashtrace-names build; then fail "$name" "dotnet build failed"; return; fi
    if [ ! -s "$map" ]; then fail "$name" "no link map at $map"; return; fi
    if run_in "$dir" crashtrace-names-run run --no-build; then fail "$name" "dotnet run exited with 0: $(tail -5 "$LOG")"; return; fi
    out=$(tr -d '\r' < "$LOG")
    if [[ "$out" != *"Unhandled exception: stopped on purpose"* ]] || ! grep -qE '^at( \+0x[0-9a-f]+)+$' <<< "$out"; then
        fail "$name" "dotnet run: no message and trace line: '$out'"; return
    fi
    for frame in "${frames[@]}"; do
        if [[ "$out" != *"$frame"* ]]; then fail "$name" "dotnet run didn't name '${frame% +0x}': '$out'"; return; fi
    done
    # FailFast and the code that got there aren't the program's: left out.
    if [[ "$(grep -m1 '^   at ' <<< "$out")" != *"_Program__Fail +0x"* ]]; then fail "$name" "the names don't start at Fail: '$out'"; return; fi
    "$exe" > /dev/null 2> "$WORK/crashtrace-saved.txt"
    if ! run_in "$dir" crashtrace-names-saved build -t:ZeroNameTrace -p:ZeroTrace="$WORK/crashtrace-saved.txt"; then fail "$name" "ZeroNameTrace failed: $(tail -5 "$LOG")"; return; fi
    out=$(tr -d '\r' < "$LOG")
    for frame in "${frames[@]}"; do
        if [[ "$out" != *"$frame"* ]]; then fail "$name" "ZeroNameTrace didn't name '${frame% +0x}': '$out'"; return; fi
    done
    if run_in "$dir" crashtrace-finally run -p:DefineConstants=WITH_FINALLY ||
       ! grep -q cleanup "$LOG" || [[ "$(grep -m1 '^   at ' "$LOG")" != *"_Program__Fail +0x"* ]]; then
        fail "$name" "finally lost the throwing frame"; return
    fi
    if ! run_in "$dir" crashtrace-names-release build -c Release; then fail "$name" "the Release build failed"; return; fi
    if [ -e "$dir/bin/Release/$TFM/crashtrace.map" ]; then fail "$name" "Release wrote a link map"; return; fi
    # A space in the project's path: the map's path goes to the linker
    # relative to the project, so it still splits nowhere. A space below the
    # project (its output folder): no map, and the build still works.
    dir=$(fixture crashtrace "space dir/crashtrace")
    if ! run_in "$dir" crashtrace-names-space build; then fail "$name" "the build in a folder with a space failed: $(tail -5 "$LOG")"; return; fi
    if [ ! -s "$dir/bin/Debug/$TFM/crashtrace.map" ]; then fail "$name" "no link map in a folder with a space"; return; fi
    if run_in "$dir" crashtrace-names-space-run run --no-build; then fail "$name" "dotnet run in a folder with a space exited with 0"; return; fi
    if [[ "$(tr -d '\r' < "$LOG")" != *"_Program__Fail +0x"* ]]; then fail "$name" "dotnet run in a folder with a space didn't name Fail: $(tail -5 "$LOG")"; return; fi
    if ! run_in "$dir" crashtrace-names-spaced-out build "-p:OutDir=out dir/"; then fail "$name" "the build with a space in OutDir failed: $(tail -5 "$LOG")"; return; fi
    if [ -e "$dir/out dir/crashtrace.map" ] && [ "$(uname)" != Darwin ]; then fail "$name" "a map with a space in its path was written"; return; fi
    pass "$name"
}

# ZeroIdeographOrders=false leaves out Chinese's own order of ideographs
# (bflat --feature): zh-CN then sorts them by radical and strokes, and the
# program is smaller.
test_ideograph_orders() {
    local name="ideograph orders" dir exe out full
    can_build "$name" || return
    dir=$(fixture sorting)
    exe=$(exe "$dir/bin/Release/$TFM/sorting")
    if ! run_in "$dir" sorting build -c Release; then fail "$name" "dotnet build failed"; return; fi
    out=$("$exe" | tr -d '\r'); if [ "$out" != "北京 上海 中国" ]; then fail "$name" "printed '$out', not pinyin order"; return; fi
    full=$(wc -c < "$exe")
    if ! run_in "$dir" sorting-root build -c Release -v:n -p:ZeroIdeographOrders=false; then fail "$name" "the build with ZeroIdeographOrders=false failed"; return; fi
    if ! grep -q 'bflat arguments:.*--feature Zero.Globalization.IdeographOrders=false' "$LOG"; then fail "$name" "bflat wasn't given the feature switch"; return; fi
    out=$("$exe" | tr -d '\r'); if [ "$out" != "上海 中国 北京" ]; then fail "$name" "printed '$out', not the root order"; return; fi
    if [ "$(wc -c < "$exe")" -ge $((full - 200000)) ]; then fail "$name" "not smaller ($full, then $(wc -c < "$exe") bytes)"; return; fi
    pass "$name"
}

# Debug builds have Arena.DebugChecks and Arena.PageProtection on from the first
# arena (ZeroDebugChecks and ZeroGuardPages, the feature switches
# Zero.DebugChecks and Zero.GuardPages); Release builds don't, and the
# properties decide either way. Android and .NET get DebugChecks only.
test_debug_guards() {
    local name="debug guards" dir out
    can_build "$name" || return
    dir=$(fixture guards)
    guards_run() { # <configuration>: the program's output, or "timed out"
        run_limited 60 "$WORK/guards-run.txt" "$(exe "$dir/bin/$1/$TFM/guards")" || { echo "failed or timed out"; return; }
        tr -d '\r' < "$WORK/guards-run.txt"
    }
    guards_dotnet() { # <configuration>: the .NET program's output
        (cd "$dir" && run_limited 60 "$WORK/guards-run.txt" dotnet "bin/$1/net11.0/guards.dll") || { echo "failed or timed out"; return; }
        tr -d '\r' < "$WORK/guards-run.txt"
    }
    if ! run_in "$dir" guards-debug build -v:n; then fail "$name" "dotnet build failed"; return; fi
    if ! grep -q 'bflat arguments:.*--feature Zero.DebugChecks=true --feature Zero.GuardPages=true' "$LOG"; then fail "$name" "Debug: bflat wasn't given both switches"; return; fi
    out=$(guards_run Debug)
    if [ "$out" != "checks True, pages True" ]; then fail "$name" "Debug printed '$out'"; return; fi
    if ! run_in "$dir" guards-release build -c Release -v:n; then fail "$name" "dotnet build -c Release failed"; return; fi
    if grep -q 'bflat arguments:.*Zero.DebugChecks\|bflat arguments:.*Zero.GuardPages' "$LOG"; then fail "$name" "Release: bflat was given a switch"; return; fi
    out=$(guards_run Release)
    if [ "$out" != "checks False, pages False" ]; then fail "$name" "Release printed '$out'"; return; fi
    if ! run_in "$dir" guards-no-pages build -p:ZeroGuardPages=false; then fail "$name" "Debug with ZeroGuardPages=false failed"; return; fi
    out=$(guards_run Debug)
    if [ "$out" != "checks True, pages False" ]; then fail "$name" "Debug with ZeroGuardPages=false printed '$out'"; return; fi
    if ! run_in "$dir" guards-no-checks build -p:ZeroDebugChecks=false; then fail "$name" "Debug with ZeroDebugChecks=false failed"; return; fi
    out=$(guards_run Debug)
    if [ "$out" != "checks False, pages True" ]; then fail "$name" "Debug with ZeroDebugChecks=false printed '$out'"; return; fi
    if ! run_in "$dir" guards-release-on build -c Release -p:ZeroDebugChecks=true -p:ZeroGuardPages=true; then fail "$name" "Release with both on failed"; return; fi
    out=$(guards_run Release)
    if [ "$out" != "checks True, pages True" ]; then fail "$name" "Release with both on printed '$out'"; return; fi
    # Android: DebugChecks without guard pages (the program isn't run here).
    if ! run_in "$dir" guards-android build -p:ZeroTarget=android-arm64 -v:n; then fail "$name" "android-arm64: dotnet build failed"; return; fi
    if ! grep -q 'bflat arguments:.*--feature Zero.DebugChecks=true' "$LOG" || grep -q 'bflat arguments:.*Zero.GuardPages' "$LOG"; then
        fail "$name" "android-arm64: bflat wasn't given DebugChecks alone"; return
    fi
    # Windows on arm64: both (CI runs Guards' pages- cases on windows-11-arm;
    # the program isn't run here).
    if ! run_in "$dir" guards-win-arm64 build -p:ZeroTarget=win-arm64 -v:n; then fail "$name" "win-arm64: dotnet build failed"; return; fi
    if ! grep -q 'bflat arguments:.*--feature Zero.DebugChecks=true --feature Zero.GuardPages=true' "$LOG"; then
        fail "$name" "win-arm64: bflat wasn't given both switches"; return
    fi
    # On .NET the switch reaches lib/ through the runtimeconfig.json; guard
    # pages stay off there.
    if dotnet_target_usable; then
        if ! run_in "$dir" guards-dotnet build -p:ZeroTarget=dotnet; then fail "$name" ".NET: dotnet build failed"; return; fi
        out=$(guards_dotnet Debug)
        if [ "$out" != "checks True, pages False" ]; then fail "$name" ".NET Debug printed '$out'"; return; fi
        if ! run_in "$dir" guards-dotnet-off build -p:ZeroTarget=dotnet -p:ZeroDebugChecks=false; then fail "$name" ".NET: the build with ZeroDebugChecks=false failed"; return; fi
        out=$(guards_dotnet Debug)
        if [ "$out" != "checks False, pages False" ]; then fail "$name" ".NET with ZeroDebugChecks=false printed '$out'"; return; fi
        if ! run_in "$dir" guards-dotnet-release build -c Release -p:ZeroTarget=dotnet; then fail "$name" ".NET: dotnet build -c Release failed"; return; fi
        out=$(guards_dotnet Release)
        if [ "$out" != "checks False, pages False" ]; then fail "$name" ".NET Release printed '$out'"; return; fi
    else
        echo "     (.NET: not tried, it $DOTNET_TARGET_NEEDS)"
    fi
    # The bitcode targets get the switches on zero-bitcode's command line:
    # changing one must still build the program again.
    if [ "$HOST_RID" != osx-arm64 ] || docker info > /dev/null 2>&1; then
        if ! run_in "$dir" guards-r4 build -p:ZeroTarget=r4; then fail "$name" "r4: dotnet build failed"; return; fi
        if ! run_in "$dir" guards-r4-on build -p:ZeroTarget=r4 -p:ZeroDebugChecks=true -v:n; then fail "$name" "r4: the build with ZeroDebugChecks=true failed"; return; fi
        if ! grep -q 'arm-bitcode.*--feature:Zero.DebugChecks=true' "$LOG"; then fail "$name" "r4: ZeroDebugChecks=true didn't build the program again with the switch"; return; fi
        if ! run_in "$dir" guards-r4-again build -p:ZeroTarget=r4 -p:ZeroDebugChecks=true -v:n; then fail "$name" "r4: the third build failed"; return; fi
        if grep -q 'arm-bitcode' "$LOG"; then fail "$name" "r4: the same build compiled again"; return; fi
    else
        echo "     (r4: not tried, on a Mac it needs Docker)"
    fi
    pass "$name"
}

# Debug builds aren't optimized (-O0), for debuggers; Release and a chosen
# ZeroOptimizeFor are; an unknown ZeroOptimizeFor is an error.
test_debug_unoptimized() {
    local name="debug unoptimized" dir
    can_build "$name" || return
    dir=$(fixture native debugopt)
    if ! run_in "$dir" debugopt-debug build -v:n; then fail "$name" "dotnet build failed"; return; fi
    if ! grep -q 'bflat arguments:.* -O0' "$LOG"; then fail "$name" "Debug: bflat wasn't given -O0"; return; fi
    if ! run_in "$dir" debugopt-release build -c Release -v:n; then fail "$name" "dotnet build -c Release failed"; return; fi
    if ! grep -q 'bflat arguments:' "$LOG"; then fail "$name" "Release: no bflat arguments line"; return; fi
    if grep -q 'bflat arguments:.* -O0' "$LOG"; then fail "$name" "Release: bflat was given -O0"; return; fi
    if ! run_in "$dir" debugopt-speed build -v:n -p:ZeroOptimizeFor=Speed; then fail "$name" "Debug with Speed failed"; return; fi
    if grep -q 'bflat arguments:.* -O0' "$LOG"; then fail "$name" "Debug with Speed: bflat was given -O0"; return; fi
    # dotnet publish builds Release (PublishRelease), as for .NET 8 and later.
    if ! run_in "$dir" debugopt-publish publish -v:n -o "$dir/out"; then fail "$name" "dotnet publish failed"; return; fi
    if ! grep -qE "Copying file from .*[/\\]bin[/\\]Release[/\\]$TFM[/\\]native(\.exe)?\"" "$LOG"; then fail "$name" "dotnet publish didn't publish the Release program"; return; fi
    if run_in "$dir" debugopt-bad build -p:ZeroOptimizeFor=Fast; then fail "$name" "ZeroOptimizeFor=Fast built"; return; fi
    if ! grep -q "ZeroOptimizeFor 'Fast' isn't supported" "$LOG"; then fail "$name" "ZeroOptimizeFor=Fast: no message"; return; fi
    pass "$name"
}

# Windows: the PDB next to a Debug program is the linker's, also after a build
# that changed nothing, and Microsoft's debugger engine (cdb, Windows SDK)
# stops on a line of Program.cs, reads its locals, and shows a span as text
# with the templates' zero.natvis, which VS Code's cppvsdbg loads.
test_windows_debugger() {
    local name="windows debugger" dir pdb line cdb natvis
    if [ "$HOST_OS" != Windows ]; then skip "$name" "Windows only"; return; fi
    dir=$(fixture debugme)
    pdb=$dir/bin/Debug/$TFM/debugme.pdb
    line=$(grep -n 'the breakpoint' "$dir/Program.cs" | cut -d: -f1)
    if ! run_in "$dir" debugme build; then fail "$name" "dotnet build failed"; return; fi
    if [ "$(head -c 24 "$pdb" 2> /dev/null)" != "Microsoft C/C++ MSF 7.00" ]; then fail "$name" "$pdb isn't the linker's PDB"; return; fi
    if ! run_in "$dir" debugme-again build; then fail "$name" "the second dotnet build failed"; return; fi
    if [ "$(head -c 24 "$pdb" 2> /dev/null)" != "Microsoft C/C++ MSF 7.00" ]; then fail "$name" "after a second build, $pdb isn't the linker's PDB"; return; fi
    cdb="/c/Program Files (x86)/Windows Kits/10/Debuggers/x64/cdb.exe"
    if [ ! -x "$cdb" ]; then fail "$name" "no cdb at $cdb"; return; fi
    natvis=$(native_path "$ROOT/sdk/ZeroCSharp.Templates/vscode/zero.natvis")
    LOG=$WORK/debugme-cdb.log
    (cd "$dir" && run_limited 300 "$LOG" "$cdb" -lines \
        -c ".nvload $natvis;bp \`debugme!Program.cs:$line\`;g;dv;dx word;q" "bin\\Debug\\$TFM\\debugme.exe")
    if ! grep -qE 'total = (0n)?45' "$LOG"; then fail "$name" "cdb didn't show total = 45 at Program.cs:$line"; return; fi
    if ! grep -q 'word *: *"zero" length=4' "$LOG"; then fail "$name" "with zero.natvis, cdb didn't show word as \"zero\""; return; fi
    pass "$name"
}

# The same breakpoint in LLDB. Test both expansion (Variables) and
# lookup by property name (Watch), alongside an ordinary field.
test_lldb_properties() {
    local name="LLDB properties" dir line formatter
    if [ "$HOST_OS" = Windows ] || ! command -v lldb >/dev/null ||
        ! lldb -b -o 'help type synthetic add' 2>/dev/null | grep -q -- '--recognizer-function'; then
        skip "$name" "needs LLDB with type recognizers"; return
    fi
    dir=$(fixture debugme debug-properties)
    line=$(grep -n 'the breakpoint' "$dir/Program.cs" | cut -d: -f1)
    if ! run_in "$dir" debug-properties build; then fail "$name" "dotnet build failed"; return; fi
    formatter="$ROOT/sdk/ZeroCSharp.Templates/vscode/zero_lldb.py"
    LOG=$WORK/debug-properties-lldb.log
    if ! (cd "$dir" && run_limited 60 "$LOG" lldb -b "bin/Debug/$TFM/debugme" \
        -o "command script import \"$formatter\"" -o "breakpoint set -f Program.cs -l $line" \
        -o run -o 'frame variable -D 2 item' -o 'frame variable item.Title' -o continue); then
        fail "$name" "could not inspect item"; return
    fi
    if grep -q 'k__BackingField' "$LOG" || ! grep -q 'Title = .*"zero"' "$LOG" ||
        ! grep -q 'item.Title = .*"zero"' "$LOG" || ! grep -q 'Count = 45' "$LOG"; then
        fail "$name" "missing property, string summary or original field"; return
    fi
    pass "$name"
}

# A macOS program's debug information stays in bflat's object in obj/: building
# for another target keeps it, and a missing one is rebuilt.
test_mac_debug_object_kept() {
    local name="mac debug object kept" dir object
    can_build "$name" || return
    dir=$(fixture native macdebug)
    object=$dir/obj/Debug/$TFM/zero-native.osx-arm64.o
    if ! run_in "$dir" macdebug-mac build -p:ZeroTarget=osx-arm64; then fail "$name" "the osx-arm64 build failed"; return; fi
    if [ ! -f "$object" ]; then fail "$name" "no $object"; return; fi
    if ! run_in "$dir" macdebug-win build -p:ZeroTarget=win-x64; then fail "$name" "the win-x64 build failed"; return; fi
    if [ ! -f "$object" ]; then fail "$name" "building for win-x64 removed the osx-arm64 object"; return; fi
    rm -f "$object"
    if ! run_in "$dir" macdebug-again build -p:ZeroTarget=osx-arm64; then fail "$name" "the second osx-arm64 build failed"; return; fi
    if [ ! -f "$object" ]; then fail "$name" "a missing object wasn't rebuilt"; return; fi
    pass "$name"
}

test_macos_error() {
    local name="macos error" dir
    if [ "$HOST_RID" != osx-x64 ]; then skip "$name" "Intel Macs only"; return; fi
    dir=$(fixture native macos)
    if run_in "$dir" macos build; then fail "$name" "the build succeeded"; return; fi
    if ! grep -qF "Zero C# builds on Apple Silicon Macs, not Intel ones" "$LOG"; then
        fail "$name" "not the macOS message"; return
    fi
    dir=$(fixture hello macos-library)
    if ! run_in "$dir" macos-library build; then fail "$name" "a library didn't build on macOS"; return; fi
    pass "$name"
}

# ---- Libraries ----------------------------------------------------------------

# app_with_lib <work dir>: the program and the Geometry library (from libs/).
app_with_lib() {
    local dir
    dir=$(fixture app-with-lib "$1")
    cp "$ROOT"/libs/Geometry/*.cs "$dir/Geometry/"
    echo "$dir"
}

test_project_reference() {
    local name="project reference" dir out
    can_build "$name" || return
    dir=$(app_with_lib projref)
    if ! run_in "$dir/App" projref build; then fail "$name" "dotnet build failed"; return; fi
    if grep -q 'FSharp.Core' "$dir/App/obj/Debug/$TFM/zero-native.args"; then
        fail "$name" "a C# library brought in FSharp.Core"; return
    fi
    out=$("$(exe "$dir/App/bin/Debug/$TFM/App")"); if [ "$out" != "Floor area: 37.00" ]; then fail "$name" "printed '$out'"; return; fi
    pass "$name"
}

test_library_change_rebuilds() {
    local name="library change rebuilds" dir out
    can_build "$name" || return
    dir=$(app_with_lib libchange)
    if ! run_in "$dir/App" libchange-1 build; then fail "$name" "the first build failed"; return; fi
    sleep 1
    sed -i.bak 's/double total = 0;/double total = 1;/' "$dir/Geometry/Measure.cs" && rm -f "$dir/Geometry/Measure.cs.bak"
    if ! run_in "$dir/App" libchange-2 build -v:n || ! ran_bflat; then fail "$name" "changing the library didn't run bflat"; return; fi
    out=$("$(exe "$dir/App/bin/Debug/$TFM/App")"); if [ "$out" != "Floor area: 38.00" ]; then fail "$name" "printed '$out'"; return; fi
    pass "$name"
}

# add_source <nuget.config> <name> <dir>: one more package source.
add_source() {
    local path; path=$(native_path "$3" | sed 's|\\|\\\\|g')
    sed -i.bak "s|<clear />|<clear />\n    <add key=\"$2\" value=\"$path\" />|" "$1" && rm -f "$1.bak"
}

test_pack_and_package_reference() {
    local name="pack and package reference" dir app out
    can_build "$name" || return
    dir=$(app_with_lib pack)
    rm -rf "$WORK/libfeed" "${NUGET_PACKAGES:-$HOME/.nuget/packages}/zerotest.geometry"
    if ! run_in "$dir/Geometry" pack-lib pack -o "$WORK/libfeed"; then fail "$name" "dotnet pack failed"; return; fi
    zip_list "$WORK/libfeed/ZeroTest.Geometry.1.0.0.nupkg" | sed 's/^/ /' > "$WORK/pack-list.txt" 2>&1
    if ! grep -q " lib/$TFM/Geometry.dll$" "$WORK/pack-list.txt"; then fail "$name" "the package has no lib/$TFM/Geometry.dll"; return; fi
    app=$(fixture app-with-pkg)/App
    add_source "$app/../nuget.config" libs "$WORK/libfeed"
    if ! run_in "$app" pkgref build; then fail "$name" "the program didn't build"; return; fi
    out=$("$(exe "$app/bin/Debug/$TFM/App")"); if [ "$out" != "Floor area: 37.00" ]; then fail "$name" "printed '$out'"; return; fi
    pass "$name"
}

# A package made for another SDK version (lib/zero01/, 0.1's framework) must be refused.
test_version_mismatch() {
    local name="version mismatch" app pkg=$WORK/oldfeed
    rm -rf "$pkg" "${NUGET_PACKAGES:-$HOME/.nuget/packages}/zerotest.geometry"
    mkdir -p "$pkg/src/lib/zero01"
    cp "$ROOT/sdk/ZeroCSharp.Sdk/payload/ref/BflatLib.dll" "$pkg/src/lib/zero01/Geometry.dll"
    printf '%s\n' '<?xml version="1.0"?>' \
        '<package><metadata><id>ZeroTest.Geometry</id><version>1.0.0</version><authors>test</authors><description>A zero library built for SDK 0.1.</description></metadata></package>' \
        > "$pkg/src/ZeroTest.Geometry.nuspec"
    zip_dir "$pkg/src" "$pkg/ZeroTest.Geometry.1.0.0.nupkg"
    app=$(fixture app-with-pkg oldpkg)/App
    add_source "$app/../nuget.config" old "$pkg"
    if run_in "$app" oldpkg restore; then fail "$name" "restore succeeded"; return; fi
    if ! grep -q "NU1202" "$LOG" || ! grep -q "zero01" "$LOG" || ! grep -q "$TFM" "$LOG"; then
        fail "$name" "no NU1202 naming zero01 and $TFM"; return
    fi
    pass "$name"
}

# ---- Templates ----------------------------------------------------------------

# Instantiate both languages in an isolated template store. Compile the
# actual client and server IL even on SDK hosts without Chromium or Node.
# test.sh --wasm TodoMvc exercises the native and .NET hosts in a browser.
test_todo_templates() {
    local name="TodoMVC templates" dir hive ext project app module
    dir=$(fixture hello todo-templates)
    hive=$(native_path "$dir/hive")
    if ! run_in "$dir" todo-install new install "$FEED/ZeroCSharp.Templates.$VERSION.nupkg" --debug:custom-hive "$hive"; then
        fail "$name" "install failed"; return
    fi
    for ext in cs fs; do
        app=Tasks-$ext
        module=Tasks_$ext
        local options=(zerotodo)
        if [ "$ext" = fs ]; then options+=(-lang 'F#'); fi
        if ! run_in "$dir" "todo-new-$ext" new "${options[@]}" -o "$app" --debug:custom-hive "$hive"; then
            fail "$name" "could not create $app"; return
        fi
        if ! grep -q '^#if REFERENCE' "$dir/$app/Server/Program.$ext" ||
            ! grep -Fq "/$module.wasm" "$dir/$app/Client/app.js" ||
            ! grep -Fq "$module.${ext}proj" "$dir/$app/.vscode/tasks.json" ||
            ! grep -Fq "$VERSION" "$dir/$app/Server.${ext}proj" ||
            [ ! -s "$dir/$app/.vscode/zero_lldb.py" ] || [ ! -s "$dir/$app/.config/dotnet-tools.json" ] ||
            [ ! -s "$dir/$app/.gitignore" ] || [ -e "$dir/$app/todos.db" ]; then
            fail "$name" "missing host, assets or project substitutions in $app"; return
        fi
        for project in Client/$module Server; do
            # Editors request compiler arguments before the first assembly exists.
            if ! run_in "$dir/$app" "todo-design-$ext" msbuild "$project.${ext}proj" -restore -t:Compile                 -p:DesignTimeBuild=true -p:SkipCompilerExecution=true -p:ProvideCommandLineArgs=true ||
                ! run_in "$dir/$app" "todo-compile-$ext" build "$project.${ext}proj" -c Proof                     -p:OutputType=Library -p:DefineConstants=CONTRACTS_FULL; then
                fail "$name" "$project.${ext}proj failed"; return
            fi
        done
    done
    pass "$name"
}

test_templates() {
    local name="templates" dir=$WORK/templates out file
    can_build "$name" || return
    rm -rf "$dir" && mkdir -p "$dir"
    fixture hello templates-config > /dev/null    # just for its nuget.config
    cp "$WORK/templates-config/nuget.config" "$dir/"
    dotnet new uninstall ZeroCSharp.Templates > /dev/null 2>&1 || true
    if ! run_in "$dir" templates-install new install "$FEED/ZeroCSharp.Templates.$VERSION.nupkg"; then fail "$name" "install failed"; return; fi
    if ! run_in "$dir" templates-new new zero -o Hello; then fail "$name" "dotnet new zero failed"; return; fi
    if ! run_in "$dir/Hello" templates-build build; then fail "$name" "the program didn't build"; return; fi
    out=$(echo Ann | "$(exe "$dir/Hello/bin/Debug/$TFM/Hello")")
    if [[ "$out" != *"Hello, Ann!"* ]]; then fail "$name" "printed '$out'"; return; fi
    # VS Code debugging: the program's name and folder filled in, and the rest.
    for file in launch.json tasks.json settings.json extensions.json zero_lldb.py zero.natvis; do
        if [ ! -f "$dir/Hello/.vscode/$file" ]; then fail "$name" "no .vscode/$file"; return; fi
    done
    if ! grep -q "\"\${workspaceFolder}/bin/Debug/$TFM/Hello\"" "$dir/Hello/.vscode/launch.json"; then fail "$name" "launch.json doesn't start bin/Debug/$TFM/Hello"; return; fi
    if grep -q '@ZERO_' "$dir/Hello/.vscode/launch.json"; then fail "$name" "launch.json has a placeholder left"; return; fi
    if ! run_in "$dir" templates-newlib new zerolib -o Lib; then fail "$name" "dotnet new zerolib failed"; return; fi
    if ! run_in "$dir/Lib" templates-pack pack -o "$dir/feed"; then fail "$name" "the library didn't pack"; return; fi
    # The F# ones: the same names, with -lang F#.
    if ! run_in "$dir" templates-new-fs new zero -lang F# -o FsHello; then fail "$name" "dotnet new zero -lang F# failed"; return; fi
    if [ ! -f "$dir/FsHello/FsHello.fsproj" ] || [ ! -f "$dir/FsHello/.vscode/launch.json" ]; then fail "$name" "no FsHello.fsproj or .vscode"; return; fi
    if ! run_in "$dir/FsHello" templates-build-fs build; then fail "$name" "the F# program didn't build"; return; fi
    out=$(echo Ann | "$(exe "$dir/FsHello/bin/Debug/$TFM/FsHello")")
    if [[ "$out" != *"Hello, Ann!"* ]]; then fail "$name" "the F# program printed '$out'"; return; fi
    if ! run_in "$dir" templates-newlib-fs new zerolib -lang F# -o FsLib; then fail "$name" "dotnet new zerolib -lang F# failed"; return; fi
    if ! run_in "$dir/FsLib" templates-pack-fs pack -o "$dir/feed"; then fail "$name" "the F# library didn't pack"; return; fi
    pass "$name"
}

# ---- From the final review -----------------------------------------------------

test_custom_packages_folder() {
    local name="custom packages folder" dir out
    can_build "$name" || return
    dir=$(fixture native pkgfolder)
    rm -rf "$WORK/pkgfolder-packages"
    # No trailing slash, as CI setups often write it.
    if ! (export NUGET_PACKAGES=$(native_path "$WORK/pkgfolder-packages"); run_in "$dir" pkgfolder build); then fail "$name" "dotnet build failed"; return; fi
    out=$("$(exe "$dir/bin/Debug/$TFM/native")"); if [ "$out" != hi ]; then fail "$name" "printed '$out'"; return; fi
    pass "$name"
}

test_dotnet_run() {
    local name="dotnet run" dir
    can_build "$name" || return
    dir=$(fixture native run)
    if ! run_in "$dir" run run; then fail "$name" "dotnet run failed"; return; fi
    if [ "$(tail -1 "$LOG")" != hi ]; then fail "$name" "didn't print hi"; return; fi
    pass "$name"
}

test_publish() {
    local name="publish" dir out
    can_build "$name" || return
    dir=$(fixture native publish)
    if ! run_in "$dir" publish publish -c Release -o "$dir/out"; then fail "$name" "dotnet publish failed"; return; fi
    if [ ! -x "$(exe "$dir/out/native")" ]; then fail "$name" "no native program in the publish folder"; return; fi
    if [ -e "$dir/out/native.dll" ]; then fail "$name" "the IL native.dll was published"; return; fi
    out=$("$(exe "$dir/out/native")"); if [ "$out" != hi ]; then fail "$name" "printed '$out'"; return; fi
    pass "$name"
}

test_extra_dll_imports() {
    local name="extra dll imports" dir
    can_build "$name" || return
    dir=$(fixture native dllimports)
    # libdl.so.2 is a Linux library: build for Linux on every host.
    local target=$HOST_RID; [ "$HOST_OS" = Windows ] && target=linux-x64
    if ! run_in "$dir" dllimports build -v:n "-p:ZeroDllImports=libdl.so.2;" -p:ZeroTarget=$target; then fail "$name" "dotnet build failed"; return; fi
    if ! grep -q 'bflat arguments:.* -i libc .*-i libdl.so.2' "$LOG" && ! grep -q 'bflat arguments:.* -i libdl.so.2 .*-i libc ' "$LOG"; then
        fail "$name" "libc and libdl.so.2 weren't both passed"; return
    fi
    pass "$name"
}

# [LibraryImport]s become [DllImport]s that bflat compiles, under both memory
# safety rules; what zero mode can't pass is an error naming it.
test_library_import() {
    local name="library import" dir out generated expect
    can_build "$name" || return
    dir=$(fixture libraryimport)
    if ! run_in "$dir" libraryimport build -v:n; then fail "$name" "dotnet build failed"; return; fi
    generated=$(find "$dir/obj" -name LibraryImports.g.cs | head -1)
    if [ -z "$generated" ] || ! grep -q 'DllImport("libc", EntryPoint = "qsort"' "$generated"; then fail "$name" "the generator wrote no [DllImport] for qsort"; return; fi
    if ! grep -q "bflat arguments:.*LibraryImports.g.cs" "$LOG"; then fail "$name" "bflat didn't get the generated file"; return; fi
    out=$("$(exe "$dir/bin/Debug/$TFM/libraryimport")" | tr -d '\r')
    if [ "$out" != "$(printf 'abs 5 7\ndiv 3 2\nstrlen 4\nqsort 1 2 3 4')" ]; then fail "$name" "printed '$out'"; return; fi
    if ! run_in "$dir" libraryimport-2 build -v:n || ran_bflat; then fail "$name" "an unchanged project ran bflat again"; return; fi
    if ! run_in "$dir" libraryimport-release build -c Release; then fail "$name" "the Release build failed"; return; fi
    out=$("$(exe "$dir/bin/Release/$TFM/libraryimport")" | tr -d '\r')
    if [ "$out" != "$(printf 'abs 5 7\ndiv 3 2\nstrlen 4\nqsort 1 2 3 4')" ]; then fail "$name" "Release printed '$out'"; return; fi

    dir=$(fixture libraryimport-classic)
    if ! run_in "$dir" libraryimport-classic build; then fail "$name" "the build under C#'s earlier rules failed"; return; fi
    out=$("$(exe "$dir/bin/Debug/$TFM/libraryimport-classic")" | tr -d '\r')
    if [ "$out" != "abs 5 strlen 4" ]; then fail "$name" "under C#'s earlier rules, printed '$out'"; return; fi

    dir=$(fixture libraryimport-errors)
    if run_in "$dir" libraryimport-errors build; then fail "$name" "the build with unsupported imports succeeded"; return; fi
    for expect in "ZERO013: 'Bad.puts(string)': parameter 'text' is string" \
                  "ZERO013: 'Bad.isatty(int)': it returns bool" \
                  "ZERO013: 'Bad.frexp_ref(double, ref int)': parameter 'exponent' is ref" \
                  "ZERO013: 'Bad.close(int)': SetLastError isn't supported" \
                  "ZERO013: 'Bad.getpid()': strings aren't marshalled" \
                  "ZERO013: 'Bad.getppid()': .MarshalAs. isn't supported" \
                  "ZERO013: 'Bad.flags(Flags)': parameter 'value' is Flags, whose field 'On' is bool" \
                  "ZERO013: 'Bad.money(decimal)': parameter 'value' is decimal" \
                  "ZERO013: 'Bad.toggle(Switch)': parameter 'value' is Switch, whose field 'Up' is bool" \
                  "ZERO013: 'Bad.call(delegate\*<int, void>)': parameter 'callback' is delegate\*<int, void>, a managed function pointer" \
                  "ZERO012: 'Bad.generic<T>(int)': a .LibraryImport. method can't be generic" \
                  "ZERO012: 'NotPartial.Inner.abs(int)': its type 'NotPartial' must be partial"; do
        if ! grep -q "$expect" "$LOG"; then fail "$name" "no error: $expect"; return; fi
    done
    # A method ZERO013 refuses still gets a body, so it isn't also CS8795 (no implementation).
    if grep -q "CS8795: Partial method 'Bad.puts" "$LOG"; then fail "$name" "a refused import was also CS8795"; return; fi
    pass "$name"
}

# A source generator of the project's own, as a project (a ProjectReference
# with OutputItemType="Analyzer" and nothing else): bflat gets what it wrote,
# for each target, and the same project builds for .NET. A file the generator
# no longer writes is deleted instead of compiled, and so is a generator the
# project no longer has: both would define a class twice here.
source_generator_prints() {
    [ "$("$1" | tr -d '\r' | tr '\n' ' ')" = "$2" ]
}
test_source_generator() {
    local name="source generator" dir app generated program
    can_build "$name" || return
    dir=$(fixture sourcegen)
    app=$dir/App
    generated=$app/obj/Debug/$TFM/generated/InputGen/InputGen.InputGenerator
    program=$(exe "$app/bin/Debug/$TFM/App")
    if ! run_in "$app" sourcegen build -v:n; then fail "$name" "dotnet build failed"; return; fi
    if ! grep -q "bflat arguments:.*Day1Input.g.cs" "$LOG"; then fail "$name" "bflat didn't get the generated file"; return; fi
    if ! source_generator_prints "$program" "12 50 "; then fail "$name" "printed '$("$program")'"; return; fi
    # Nothing changed: no compile, no bflat, and the generated files stay.
    if ! run_in "$app" sourcegen-unchanged build -v:n || ran_bflat; then fail "$name" "an unchanged project ran bflat again"; return; fi
    if [ ! -f "$generated/Day1Input.g.cs" ]; then fail "$name" "an unchanged build deleted the generated file"; return; fi
    # A second input: a second class, which the program uses.
    sleep 1
    printf '10\n20\n' > "$app/day2.txt"
    echo 'Console.WriteLine(Day2Input.Sum);' >> "$app/Program.cs"
    if ! run_in "$app" sourcegen-added build -v:n; then fail "$name" "the build with a second input failed"; return; fi
    if ! source_generator_prints "$program" "12 50 30 "; then fail "$name" "with a second input it printed '$("$program")'"; return; fi
    # The input is gone and the class is the project's own.
    sleep 1
    rm "$app/day2.txt"
    echo 'static class Day2Input { public const long Sum = 99; }' > "$app/Day2.cs"
    if ! run_in "$app" sourcegen-removed build -v:n; then fail "$name" "the build after an input was removed failed"; return; fi
    if [ -e "$generated/Day2Input.g.cs" ]; then fail "$name" "the removed input's generated file is still there"; return; fi
    if ! source_generator_prints "$program" "12 50 99 "; then fail "$name" "after an input was removed it printed '$("$program")'"; return; fi
    # A compile that fails still writes the generated files. Here the
    # input comes back with an error, then goes for good with the error
    # fixed: the failed compile's Day2Input.g.cs must not reach bflat.
    sleep 1
    rm "$app/Day2.cs"
    printf '10\n20\n' > "$app/day2.txt"
    echo 'int broken = "x";' > "$app/Broken.cs"
    if run_in "$app" sourcegen-broken build -v:n; then fail "$name" "a build with an error passed"; return; fi
    if [ ! -f "$generated/Day2Input.g.cs" ]; then fail "$name" "the failed compile wrote no Day2Input.g.cs (the case this checks is gone)"; return; fi
    sleep 1
    rm "$app/day2.txt" "$app/Broken.cs"
    echo 'static class Day2Input { public const long Sum = 99; }' > "$app/Day2.cs"
    if ! run_in "$app" sourcegen-fixed build -v:n; then fail "$name" "the build after a failed one failed"; return; fi
    if [ -e "$generated/Day2Input.g.cs" ]; then fail "$name" "the failed compile's generated file is still there"; return; fi
    if ! source_generator_prints "$program" "12 50 99 "; then fail "$name" "after a failed build it printed '$("$program")'"; return; fi
    # Only the native step runs again: the compile is up to date, and its files are still wanted.
    rm "$program"
    if ! run_in "$app" sourcegen-native-only build -v:n || ! ran_bflat; then fail "$name" "the build without the program failed"; return; fi
    if ! source_generator_prints "$program" "12 50 99 "; then fail "$name" "built again, it printed '$("$program")'"; return; fi
    if c64_usable; then
        if ! run_in "$app" sourcegen-c64 build -p:ZeroTarget=c64; then fail "$name" "the build for the C64 failed"; return; fi
        if [ "$(head -c 2 "$app/bin/Debug/$TFM/c64/App.prg" | od -An -tx1 | tr -d ' \n')" != 0108 ]; then fail "$name" "no C64 program"; return; fi
    fi
    if dotnet_target_usable; then
        if ! run_in "$app" sourcegen-dotnet build -p:ZeroTarget=dotnet; then fail "$name" "the build for .NET failed"; return; fi
        if [ "$(cd "$app" && dotnet bin/Debug/net11.0/App.dll | tr -d '\r' | tr '\n' ' ')" != "12 50 99 " ]; then fail "$name" "on .NET it printed something else"; return; fi
    fi
    # The project drops the generator and has the class itself: the
    # generator's folder is still in obj/, and bflat doesn't get it.
    sleep 1
    sed -i.bak -e '/InputGen/d' -e '/AdditionalFiles/d' "$app/App.csproj" && rm -f "$app/App.csproj.bak"
    echo 'static class Day1Input { public const long Sum = 1; public static System.ReadOnlySpan<int> Numbers => [2]; }' > "$app/Day1.cs"
    if ! run_in "$app" sourcegen-dropped build -v:n; then fail "$name" "the build without the generator failed"; return; fi
    if grep -q "bflat arguments:.*Day1Input.g.cs" "$LOG"; then fail "$name" "bflat got the dropped generator's file"; return; fi
    if ! source_generator_prints "$program" "1 4 99 "; then fail "$name" "without the generator it printed '$("$program")'"; return; fi
    pass "$name"
}

# The generator's reference in Directory.Build.targets, in a project that
# builds several targets, .NET's among them (two frameworks): the generator
# builds for its own framework, whatever the program's. An input whose name
# can't be a class gets the generator's error, not broken code.
test_source_generator_elsewhere() {
    local name="source generator elsewhere" dir app targets
    can_build "$name" || return
    dir=$(fixture sourcegen sourcegen-elsewhere)
    app=$dir/App
    targets=$HOST_RID
    if dotnet_target_usable; then
        targets="$targets;dotnet"
    fi
    sed -i.bak -e '/InputGen/d' -e "s|<OutputType>Exe</OutputType>|<OutputType>Exe</OutputType><ZeroTargets>$targets</ZeroTargets>|" "$app/App.csproj" && rm -f "$app/App.csproj.bak"
    cat > "$app/Directory.Build.targets" <<'EOF2'
<Project>
  <ItemGroup>
    <ProjectReference Include="../InputGen/InputGen.csproj" OutputItemType="Analyzer" />
  </ItemGroup>
</Project>
EOF2
    if ! run_in "$app" sourcegen-elsewhere build; then fail "$name" "dotnet build ($targets) failed"; return; fi
    if ! source_generator_prints "$(exe "$app/bin/Debug/$TFM/$HOST_RID/App")" "12 50 "; then fail "$name" "printed '$("$(exe "$app/bin/Debug/$TFM/$HOST_RID/App")")'"; return; fi
    case "$targets" in *dotnet*)
        if [ "$(cd "$app" && dotnet bin/Debug/net11.0/App.dll | tr -d '\r' | tr '\n' ' ')" != "12 50 " ]; then fail "$name" "on .NET it printed something else"; return; fi ;;
    esac
    echo 7 > "$app/day-2.txt"
    if run_in "$app" sourcegen-bad-name build; then fail "$name" "an input named day-2.txt built"; return; fi
    if ! grep -q "INPUT001: 'day-2.txt' would make the class 'Day-2Input'" "$LOG"; then fail "$name" "no INPUT001 for day-2.txt"; return; fi
    pass "$name"
}

# The same generator from a NuGet package (analyzers/dotnet/cs), with its
# project gone: the compiler gets it from the restored package, and bflat its
# file, also from a Roslyn version's folder of the package.
test_source_generator_package() {
    local name="source generator package" dir app program
    can_build "$name" || return
    dir=$(fixture sourcegen sourcegen-package)
    app=$dir/App
    program=$(exe "$app/bin/Debug/$TFM/App")
    rm -rf "${NUGET_PACKAGES:-$HOME/.nuget/packages}/zerotest.inputgen"
    # In a Roslyn version's folder, as packages that ship one generator per
    # Roslyn version do: the compiler picks it, and names its output folder
    # after the assembly, not the package.
    sed -i.bak 's|PackagePath="analyzers/dotnet/cs"|PackagePath="analyzers/dotnet/roslyn4.8/cs"|' "$dir/InputGen/InputGen.csproj" && rm -f "$dir/InputGen/InputGen.csproj.bak"
    if ! run_in "$dir/InputGen" sourcegen-pack pack -o "$dir/feed"; then fail "$name" "the generator didn't pack"; return; fi
    if ! zip_list "$dir/feed/ZeroTest.InputGen.1.0.0.nupkg" | grep -q '^analyzers/dotnet/roslyn4.8/cs/InputGen.dll$'; then fail "$name" "the package has no analyzers/dotnet/roslyn4.8/cs/InputGen.dll"; return; fi
    rm -rf "$dir/InputGen"
    add_source "$dir/nuget.config" generator "$dir/feed"
    sed -i.bak 's|<ProjectReference .*/>|<PackageReference Include="ZeroTest.InputGen" Version="1.0.0" PrivateAssets="all" />|' "$app/App.csproj" && rm -f "$app/App.csproj.bak"
    if ! run_in "$app" sourcegen-package build -v:n; then fail "$name" "dotnet build failed"; return; fi
    if ! grep -q "bflat arguments:.*Day1Input.g.cs" "$LOG"; then fail "$name" "bflat didn't get the generated file"; return; fi
    if ! source_generator_prints "$program" "12 50 "; then fail "$name" "printed '$("$program")'"; return; fi
    pass "$name"
}

# The same generator in an F# project: fsc runs no generators, so the SDK
# writes a C# library that runs them (obj/zero-generators/) and the program
# references it. Its classes (internal) are there for fsc and in the program,
# for the host, the C64 and .NET; an input added later gets its class, and a
# project without generators has no such library.
test_fsharp_source_generator() {
    local name="F# source generator" dir app program
    can_build "$name" || return
    dir=$(fixture sourcegen fssourcegen)
    app=$dir/FsApp
    program=$(exe "$app/bin/Debug/$TFM/FsApp")
    if ! run_in "$app" fssourcegen build -v:n; then fail "$name" "dotnet build failed"; return; fi
    if [ ! -f "$app/obj/zero-generators/FsApp.Generated.csproj" ]; then fail "$name" "no obj/zero-generators/FsApp.Generated.csproj"; return; fi
    if ! source_generator_prints "$program" "12 50 "; then fail "$name" "printed '$("$program")'"; return; fi
    if ! run_in "$app" fssourcegen-unchanged build -v:n || ran_bflat; then fail "$name" "an unchanged project ran bflat again"; return; fi
    sleep 1
    printf '10\n20\n' > "$app/day2.txt"
    echo 'Console.WriteLine(Day2Input.Sum)' >> "$app/Program.fs"
    if ! run_in "$app" fssourcegen-added build -v:n; then fail "$name" "the build with a second input failed"; return; fi
    if ! source_generator_prints "$program" "12 50 30 "; then fail "$name" "with a second input it printed '$("$program")'"; return; fi
    if c64_usable; then
        if ! run_in "$app" fssourcegen-c64 build -p:ZeroTarget=c64; then fail "$name" "the build for the C64 failed"; return; fi
        if [ "$(head -c 2 "$app/bin/Debug/$TFM/c64/FsApp.prg" | od -An -tx1 | tr -d ' \n')" != 0108 ]; then fail "$name" "no C64 program"; return; fi
    fi
    if dotnet_target_usable; then
        if ! run_in "$app" fssourcegen-dotnet build -p:ZeroTarget=dotnet; then fail "$name" "the build for .NET failed"; return; fi
        if [ "$(cd "$app" && dotnet bin/Debug/net11.0/FsApp.dll | tr -d '\r' | tr '\n' ' ')" != "12 50 30 " ]; then fail "$name" "on .NET it printed something else"; return; fi
        # Both in one build (ZeroTargets): the library gets .NET's framework too.
        rm -rf "$app/bin" "$app/obj/Debug"
        sed -i.bak "s|<OutputType>Exe</OutputType>|<OutputType>Exe</OutputType><ZeroTargets>$HOST_RID;dotnet</ZeroTargets>|" "$app/FsApp.fsproj" && rm -f "$app/FsApp.fsproj.bak"
        if ! run_in "$app" fssourcegen-targets build; then fail "$name" "the build with ZeroTargets $HOST_RID;dotnet failed"; return; fi
        if ! source_generator_prints "$(exe "$app/bin/Debug/$TFM/$HOST_RID/FsApp")" "12 50 30 "; then fail "$name" "with ZeroTargets the program printed something else"; return; fi
        if [ "$(cd "$app" && dotnet bin/Debug/net11.0/FsApp.dll | tr -d '\r' | tr '\n' ' ')" != "12 50 30 " ]; then fail "$name" "with ZeroTargets .NET printed something else"; return; fi
        sed -i.bak 's|<ZeroTargets>.*</ZeroTargets>||' "$app/FsApp.fsproj" && rm -f "$app/FsApp.fsproj.bak"
    fi
    # Without the generator: the program's own values, and no library.
    sleep 1
    sed -i.bak -e '/InputGen/d' -e '/AdditionalFiles/d' "$app/FsApp.fsproj" && rm -f "$app/FsApp.fsproj.bak"
    printf '%s\n' '[<AutoOpen>]' 'module Inputs' 'module Day1Input =' '    let Sum = 1' '    let Numbers = [| 2 |]' 'module Day2Input =' '    let Sum = 3' > "$app/Inputs.fs"
    sed -i.bak 's|<Compile Include="Program.fs" />|<Compile Include="Inputs.fs" /><Compile Include="Program.fs" />|' "$app/FsApp.fsproj" && rm -f "$app/FsApp.fsproj.bak"
    if ! run_in "$app" fssourcegen-dropped build -v:n; then fail "$name" "the build without the generator failed"; return; fi
    if grep -q 'FsApp.Generated -> ' "$LOG"; then fail "$name" "the build without the generator still built FsApp.Generated"; return; fi
    if ! source_generator_prints "$program" "1 4 3 "; then fail "$name" "without the generator it printed '$("$program")'"; return; fi
    pass "$name"
}

# An F# library with the generator, in a folder whose name MSBuild and XML
# both treat specially: a program referencing the library gets its generated
# library too (bflat needs it), dotnet pack puts that dll beside the
# library's instead of naming it as a package, and a generator can come from
# a package (PackageReference with OutputItemType="Analyzer").
test_fsharp_source_generator_library() {
    local name="F# source generator library" dir lib app program nupkg
    can_build "$name" || return
    dir=$(fixture sourcegen fssourcegen-lib)
    lib="$dir/A&B's lib \$(x)"
    app=$dir/LibApp
    mkdir -p "$lib" "$app"
    cp "$dir/FsApp/day1.txt" "$lib/"
    sed -e 's|<OutputType>Exe</OutputType>|<OutputType>Library</OutputType><PackageId>ZeroTest.FsGenLib</PackageId><Version>1.0.0</Version>|' \
        -e 's|Program.fs|Lib.fs|' "$dir/FsApp/FsApp.fsproj" > "$lib/FsLib.fsproj"
    printf '%s\n' 'module FsLib' 'let numbers () = Day1Input.Numbers.ToArray()' > "$lib/Lib.fs"
    sed -e 's|<Compile Include="Program.fs" />|<Compile Include="Program.fs" /><ProjectReference Include="../A\&amp;B'"'"'s lib %24(x)/FsLib.fsproj" />|' \
        -e '/InputGen/d' -e '/AdditionalFiles/d' "$dir/FsApp/FsApp.fsproj" > "$app/LibApp.fsproj"
    printf '%s\n' 'module Program' '[<EntryPoint>]' 'let main _ =' '    System.Console.WriteLine(Array.sum (FsLib.numbers ()))' '    0' > "$app/Program.fs"
    program=$(exe "$app/bin/Debug/$TFM/LibApp")
    if ! run_in "$app" fssourcegen-lib build -v:n; then fail "$name" "dotnet build failed"; return; fi
    if ! grep -q 'bflat arguments:.*FsLib.Generated.dll' "$LOG"; then fail "$name" "bflat didn't get FsLib.Generated.dll"; return; fi
    if [ "$("$program" | tr -d '\r')" != 12 ]; then fail "$name" "printed '$("$program")'"; return; fi
    if ! run_in "$lib" fssourcegen-lib-pack pack -o "$dir/feed"; then fail "$name" "the library didn't pack"; return; fi
    nupkg=$dir/feed/ZeroTest.FsGenLib.1.0.0.nupkg
    if ! zip_list "$nupkg" | grep -q "^lib/$TFM/FsLib.Generated.dll$"; then fail "$name" "the package has no lib/$TFM/FsLib.Generated.dll"; return; fi
    if zip_cat "$nupkg" '*.nuspec' | grep -q 'Generated'; then fail "$name" "the package depends on FsLib.Generated"; return; fi
    # The generator from a package instead of its project.
    rm -rf "${NUGET_PACKAGES:-$HOME/.nuget/packages}/zerotest.inputgen"
    if ! run_in "$dir/InputGen" fssourcegen-genpack pack -o "$dir/feed"; then fail "$name" "the generator didn't pack"; return; fi
    rm -rf "$dir/InputGen"
    add_source "$dir/nuget.config" generator "$dir/feed"
    # Without OutputItemType="Analyzer" the package's generator can't run:
    # ZERO026 says why the class is missing.
    sed -i.bak 's|<ProjectReference .*InputGen.*/>|<PackageReference Include="ZeroTest.InputGen" Version="1.0.0" PrivateAssets="all" />|' "$lib/FsLib.fsproj" && rm -f "$lib/FsLib.fsproj.bak"
    if run_in "$app" fssourcegen-lib-unmarked build; then fail "$name" "the generator's package without the mark built"; return; fi
    if ! grep -q 'ZERO026: The package ZeroTest.InputGen has C# analyzers or source generators' "$LOG"; then fail "$name" "no ZERO026 for the unmarked package"; return; fi
    sed -i.bak 's|PrivateAssets="all" />|PrivateAssets="all" OutputItemType="Analyzer" />|' "$lib/FsLib.fsproj" && rm -f "$lib/FsLib.fsproj.bak"
    rm -f "$program"
    if ! run_in "$app" fssourcegen-lib-package build -v:n; then fail "$name" "the build with the generator's package failed"; return; fi
    if [ "$("$program" | tr -d '\r')" != 12 ]; then fail "$name" "with the generator's package it printed '$("$program")'"; return; fi
    pass "$name"
}

# [JsonSerializable] contexts: the SDK's generator writes their code and bflat
# gets it; on ZeroTarget=dotnet the same program prints the same, with lib/'s
# JsonSerializer (the SDK's generator) and with .NET's (.NET's generator).
test_json_context() {
    local name="json context" dir exe expected
    can_build "$name" || return
    dir=$(fixture jsoncontext)
    if ! run_in "$dir" jsoncontext build -v:n; then fail "$name" "dotnet build failed"; return; fi
    # The generated code has handlers. bflat compiles it into the IL
    # input and builds the native entry from the rewritten assembly.
    if ! grep -q 'build-il @.*reflection/il.args' "$LOG" ||
       ! grep -q 'JsonContexts.g.cs' "$dir/obj/Debug/$TFM/$HOST_RID/reflection/il.args"; then
        fail "$name" "bflat didn't get the generated file"; return
    fi
    expected=$(printf '%s\n%s' '{"name":"line","points":[{"x":0,"y":0},{"x":3,"y":4}],"tags":{"width":2},"layer":null}' \
        'line: 2 points, last (3, 4), layer none')
    exe=$(exe "$dir/bin/Debug/$TFM/jsoncontext")
    if [ "$("$exe" | tr -d '\r')" != "$expected" ]; then fail "$name" "printed '$("$exe")'"; return; fi
    if ! dotnet_target_usable; then json_context_errors "$name"; return; fi
    if ! run_in "$dir" jsoncontext-dotnet build -p:ZeroTarget=dotnet; then fail "$name" "the build for .NET failed"; return; fi
    if [ "$(cd "$dir" && dotnet bin/Debug/net11.0/jsoncontext.dll | tr -d '\r')" != "$expected" ]; then fail "$name" "on .NET it printed something else"; return; fi
    if ! run_in "$dir" jsoncontext-net build -p:ZeroTarget=dotnet -p:ZeroDotnetTypes=Net; then fail "$name" "the build for .NET with .NET's types failed"; return; fi
    if [ "$(cd "$dir" && dotnet bin/Debug/net11.0/jsoncontext.dll | tr -d '\r')" != "$expected" ]; then fail "$name" "with .NET's types it printed something else"; return; fi
    json_context_errors "$name"
}

json_context_errors() {
    local name=$1 dir expect
    dir=$(fixture jsoncontext-errors)
    if run_in "$dir" jsoncontext-errors build; then fail "$name" "members it can't do built"; return; fi
    for expect in "ZERO019: 'Event.When': type 'System.DateTime' isn't supported yet" \
                  "ZERO019: 'Event.Payload': object members need polymorphism" \
                  "ZERO019: 'Event.Counts': type 'System.Collections.Generic.IList<int>' isn't supported yet" \
                  "ZERO019: 'Event.ById': only dictionaries with string keys are supported" \
                  "ZERO019: 'Event.Grid': only arrays of one dimension are supported"; do
        if ! grep -q "$expect" "$LOG"; then fail "$name" "no error: $expect"; return; fi
    done
    pass "$name"
}

# new XmlSerializer(typeof(T)): the SDK's generator writes the code and bflat
# gets it; on ZeroTarget=dotnet the same program prints the same, with lib/'s
# XmlSerializer (the SDK's generator) and with .NET's own.
test_xml_serializer() {
    local name="xml serializer" dir exe
    can_build "$name" || return
    dir=$(fixture xmlserializer)
    if ! run_in "$dir" xmlserializer build -v:n; then fail "$name" "dotnet build failed"; return; fi
    if ! grep -q "bflat arguments:.*XmlSerializers.g.cs" "$LOG"; then fail "$name" "bflat didn't get the generated file"; return; fi
    exe=$(exe "$dir/bin/Debug/$TFM/xmlserializer")
    "$exe" > "$WORK/xmlserializer.out" 2>&1
    if ! same_output "$WORK/xmlserializer.out" "$dir/expected.txt" "$WORK/xmlserializer.diff"; then fail "$name" "printed: $(head -c 400 "$WORK/xmlserializer.diff")"; return; fi
    if dotnet_target_usable; then
        if ! run_in "$dir" xmlserializer-dotnet build -p:ZeroTarget=dotnet; then fail "$name" "the build for .NET failed"; return; fi
        (cd "$dir" && dotnet bin/Debug/net11.0/xmlserializer.dll > "$WORK/xmlserializer-dotnet.out" 2>&1)
        if ! same_output "$WORK/xmlserializer-dotnet.out" "$dir/expected.txt" "$WORK/xmlserializer.diff"; then fail "$name" "on .NET it printed something else"; return; fi
        if ! run_in "$dir" xmlserializer-net build -p:ZeroTarget=dotnet -p:ZeroDotnetTypes=Net; then fail "$name" "the build for .NET with .NET's types failed"; return; fi
        (cd "$dir" && dotnet bin/Debug/net11.0/xmlserializer.dll > "$WORK/xmlserializer-net.out" 2>&1)
        if ! same_output "$WORK/xmlserializer-net.out" "$dir/expected.txt" "$WORK/xmlserializer.diff"; then fail "$name" "with .NET's types it printed something else"; return; fi
    fi
    dir=$(fixture xmlserializer-errors)
    if run_in "$dir" xmlserializer-errors build; then fail "$name" "members it can't do built"; return; fi
    if ! grep -q "ZERO020: .*When" "$LOG" || ! grep -q "ZERO020: .*Payload" "$LOG"; then fail "$name" "no ZERO020 for When and Payload"; return; fi
    pass "$name"
}

test_inherited_settings() {
    local name="inherited settings" dir out
    can_build "$name" || return
    dir=$(fixture inherited)
    if ! run_in "$dir" inherited build; then fail "$name" "dotnet build failed"; return; fi
    out=$("$(exe "$dir/bin/Debug/$TFM/inherited")"); if [ "$out" != hi ]; then fail "$name" "printed '$out'"; return; fi
    pass "$name"
}

test_clean_and_rebuild() {
    local name="clean and rebuild" dir
    can_build "$name" || return
    dir=$(fixture native clean)
    if ! run_in "$dir" clean-1 build; then fail "$name" "dotnet build failed"; return; fi
    if ! run_in "$dir" clean-2 clean; then fail "$name" "dotnet clean failed"; return; fi
    if [ -e "$(exe "$dir/bin/Debug/$TFM/native")" ]; then fail "$name" "dotnet clean left the native program"; return; fi
    if ! run_in "$dir" clean-3 build -v:n || ! ran_bflat; then fail "$name" "building after clean didn't run bflat"; return; fi
    pass "$name"
}

# ---- 0.1.1 ----------------------------------------------------------------------

# Like dotnet build -r: the default build's program is in bin/Debug/<framework>/,
# a ZeroTarget's in a folder named after it. Building for one keeps the others,
# and dotnet clean removes them all.
test_targets_side_by_side() {
    # The host's own target, run; and another one, checked: Windows from Linux,
    # Linux x64 from Windows.
    local name="targets side by side" dir out host=$HOST_RID other=win-x64 other_file
    can_build "$name" || return
    [ "$HOST_OS" = Windows ] && other=linux-x64
    dir=$(fixture native sidebyside)
    other_file=$dir/bin/Debug/$TFM/$other/native
    [ "$other" = win-x64 ] && other_file=$other_file.exe
    if ! run_in "$dir" sidebyside-1 build; then fail "$name" "the default build failed"; return; fi
    if ! run_in "$dir" sidebyside-2 build -p:ZeroTarget=$other; then fail "$name" "the $other build failed"; return; fi
    if ! run_in "$dir" sidebyside-3 build -p:ZeroTarget=$host; then fail "$name" "the $host build failed"; return; fi
    out=$("$(exe "$dir/bin/Debug/$TFM/native")" 2>/dev/null)
    if [ "$out" != hi ]; then fail "$name" "the default program is gone after building for other targets"; return; fi
    out=$("$(exe "$dir/bin/Debug/$TFM/$host/native")" 2>/dev/null)
    if [ "$out" != hi ]; then fail "$name" "no $host/native"; return; fi
    if [ "$other" = win-x64 ]; then is_pe "$other_file"; else is_elf "$other_file" x86-64; fi \
        || { fail "$name" "no $other program"; return; }
    if ! run_in "$dir" sidebyside-mac build -p:ZeroTarget=osx-arm64; then fail "$name" "the osx-arm64 build failed"; return; fi
    if ! is_macho_arm64 "$dir/bin/Debug/$TFM/osx-arm64/native"; then fail "$name" "no osx-arm64 program"; return; fi
    out=$("$(exe "$dir/bin/Debug/$TFM/$host/native")" 2>/dev/null)
    if [ "$out" != hi ]; then fail "$name" "$host/native is gone after building for osx-arm64"; return; fi
    if ! run_in "$dir" sidebyside-4 clean; then fail "$name" "dotnet clean failed"; return; fi
    if [ -e "$(exe "$dir/bin/Debug/$TFM/native")" ] || [ -e "$(exe "$dir/bin/Debug/$TFM/$host/native")" ] || [ -e "$other_file" ] ||
       [ -e "$dir/bin/Debug/$TFM/osx-arm64/native" ]; then
        fail "$name" "dotnet clean left a native program"; return
    fi
    pass "$name"
}

# Whether this host builds for the C64 (as test_c64_target decides).
c64_usable() {
    case "$HOST_RID" in
        linux-x64|win-x64) return 0 ;;
        osx-arm64) docker info > /dev/null 2>&1 ;;
        *) return 1 ;;
    esac
}

# ZeroTargets: the host's program, another system's, the C64's (where this
# host builds it) and .NET's (where it can), from one dotnet build. The native
# ones compile the IL once; a ZeroTarget given narrows the build to that one;
# dotnet run takes one; dotnet clean removes them all.
test_zero_targets() {
    local name="zero targets" dir out other=win-x64 other_file targets compiles want=1 t
    can_build "$name" || return
    [ "$HOST_OS" = Windows ] && other=linux-x64
    targets="$HOST_RID;$other"
    c64_usable && targets="$targets;c64"
    dotnet_target_usable && { targets="$targets;dotnet"; want=2; }
    dir=$(fixture zerotargets zerotargets-app)
    sed -i.bak "s|@ZERO_TARGETS@|$targets|" "$dir/zerotargets.csproj" && rm -f "$dir/zerotargets.csproj.bak"
    if ! run_in "$dir" zerotargets build -v:d; then fail "$name" "dotnet build failed ($targets)"; return; fi
    if grep -q 'warning ZERO025' "$LOG"; then fail "$name" "static check ran on SDK sources"; return; fi
    compiles=$(grep -c 'Building target "CoreCompile" completely' "$LOG")
    if [ "$compiles" != "$want" ]; then fail "$name" "the IL was compiled $compiles times, not $want ($targets)"; return; fi
    out=$("$(exe "$dir/bin/Debug/$TFM/$HOST_RID/zerotargets")" 2>/dev/null)
    if [ "$out" != "on zero" ]; then fail "$name" "the $HOST_RID program printed '$out'"; return; fi
    other_file=$dir/bin/Debug/$TFM/$other/zerotargets
    if [ "$other" = win-x64 ]; then is_pe "$other_file.exe"; else is_elf "$other_file" x86-64; fi \
        || { fail "$name" "no $other program"; return; }
    case "$targets" in *c64*)
        if [ "$(head -c 2 "$dir/bin/Debug/$TFM/c64/zerotargets.prg" | od -An -tx1 | tr -d ' \n')" != 0108 ]; then
            fail "$name" "no C64 program"; return
        fi ;;
    esac
    case "$targets" in *dotnet*)
        if run_in "$dir" zerotargets-multi-run run || ! grep -Eiq 'multiple frameworks|--framework|ZERO018' "$LOG"; then
            fail "$name" "missing target on run"; return
        fi
        if run_in "$dir" zerotargets-multi-publish publish || ! grep -Eq 'NETSDK1129|ZERO018' "$LOG"; then
            fail "$name" "missing target on publish"; return
        fi
        out=$(cd "$dir" && dotnet bin/Debug/net11.0/zerotargets.dll 2>&1 | tr -d '\r')
        if [ "$out" != "on .NET" ]; then fail "$name" "the .NET program printed '$out'"; return; fi ;;
    esac
    # Nothing native in the output folder itself: each target has its own.
    if [ -e "$(exe "$dir/bin/Debug/$TFM/zerotargets")" ]; then fail "$name" "a program in bin/Debug/$TFM itself"; return; fi
    # dotnet run takes one target.
    if run_in "$dir" zerotargets-run run -f "$TFM"; then fail "$name" "dotnet run without a ZeroTarget succeeded"; return; fi
    if ! grep -q "ZERO018" "$LOG"; then fail "$name" "dotnet run without a ZeroTarget gave no ZERO018"; return; fi
    if ! run_in "$dir" zerotargets-run1 run -p:ZeroTarget="$HOST_RID" || [ "$(grep -v '^ *$' "$LOG" | tail -1)" != "on zero" ]; then
        fail "$name" "dotnet run -p:ZeroTarget=$HOST_RID didn't print 'on zero'"; return
    fi
    # dotnet clean removes every target's program.
    if ! run_in "$dir" zerotargets-clean clean; then fail "$name" "dotnet clean failed"; return; fi
    for t in "$(exe "$dir/bin/Debug/$TFM/$HOST_RID/zerotargets")" "$other_file" "$other_file.exe" "$dir/bin/Debug/$TFM/c64/zerotargets.prg" "$dir/bin/Debug/net11.0/zerotargets.dll"; do
        if [ -e "$t" ]; then fail "$name" "dotnet clean left $t"; return; fi
    done
    # A ZeroTarget given builds that one target only.
    rm -rf "$dir/bin" "$dir/obj"
    if ! run_in "$dir" zerotargets-one build -p:ZeroTarget="$other"; then fail "$name" "the build for $other alone failed"; return; fi
    if [ -e "$dir/bin/Debug/$TFM/$HOST_RID" ] || [ -e "$dir/bin/Debug/net11.0" ] || [ -e "$dir/bin/Debug/$TFM/c64" ]; then
        fail "$name" "-p:ZeroTarget=$other built other targets too"; return
    fi
    if [ "$other" = win-x64 ]; then is_pe "$other_file.exe"; else is_elf "$other_file" x86-64; fi \
        || { fail "$name" "-p:ZeroTarget=$other didn't build $other"; return; }
    pass "$name"
}

# Enum names are registered by module initializers, which the C64 and the
# microcontrollers don't run: their programs leave out the names, the program's
# own and its library's (12 KB for one enum on the C64). The library's dll,
# which the same build makes for every target, keeps them.
test_small_targets_enum_names() {
    local name="enum names on small targets" dir out file targets="$HOST_RID;r4"
    can_build "$name" || return
    if [ "$HOST_RID" = osx-arm64 ] && ! docker info > /dev/null 2>&1; then
        skip "$name" "on a Mac the C64 and the microcontrollers need Docker, which isn't running"; return
    fi
    c64_usable && targets="$targets;c64"
    dir=$(fixture small-enums)
    sed -i.bak "s|@ZERO_TARGETS@|$targets|" "$dir/App/App.csproj" && rm -f "$dir/App/App.csproj.bak"
    if ! run_in "$dir/App" small-enums build; then fail "$name" "dotnet build failed ($targets)"; return; fi
    out=$("$(exe "$dir/App/bin/Debug/$TFM/$HOST_RID/App")" 2>/dev/null)
    if [ "$out" != "Magenta"$'\n'"Enormous" ]; then fail "$name" "the $HOST_RID program printed '$out'"; return; fi
    # Strings are UTF-16 in an assembly and in a program: here with a 1 for
    # each 0 byte, which grep doesn't take. (-c reads all of its input: with
    # -q, tr would fail, and pipefail with it.)
    has_text() {
        local one=$'\001'
        LC_ALL=C tr '\000' '\001' < "$1" | LC_ALL=C grep -ca -- "$(sed "s/./&$one/g" <<< "$2")" > /dev/null
    }
    if ! has_text "$dir/Paint/bin/Debug/$TFM/Paint.dll" Magenta; then fail "$name" "the library lost its names"; return; fi
    for file in r4/App.elf c64/App.prg; do
        case "$file$targets" in c64*c64 | r4*) ;; *) continue ;; esac
        if [ ! -s "$dir/App/bin/Debug/$TFM/$file" ]; then fail "$name" "no $file"; return; fi
        if has_text "$dir/App/bin/Debug/$TFM/$file" Magenta; then fail "$name" "$file has the library's names"; return; fi
        if has_text "$dir/App/bin/Debug/$TFM/$file" Enormous; then fail "$name" "$file has the program's names"; return; fi
    done
    pass "$name ($targets)"
}

# An F# library for zero03 and net11.0 (TargetFrameworks), used by an F#
# program for the host and .NET (ZeroTargets) through a ProjectReference; then
# packed (lib/zero03 and lib/net11.0) and installed in a zero program and in
# a plain .NET program, without the zero SDK.
test_zero_targets_library() {
    local name="zero targets library" dir pkg out files
    can_build "$name" || return
    if ! dotnet_target_usable; then skip "$name" "ZeroTarget=dotnet doesn't build here"; return; fi
    if ! ls "$FEED"/ZeroCSharp.Dotnet.*.nupkg > /dev/null 2>&1; then fail "$name" "no ZeroCSharp.Dotnet in $FEED"; return; fi
    dir=$(fixture zerotargets-fs)
    sed -i.bak "s|@ZERO_TARGETS@|$HOST_RID;dotnet|" "$dir/App/App.fsproj" && rm -f "$dir/App/App.fsproj.bak"
    if ! run_in "$dir/App" zerotargets-fs build; then fail "$name" "dotnet build failed"; return; fi
    out=$("$(exe "$dir/App/bin/Debug/$TFM/$HOST_RID/App")" 2>/dev/null)
    if [ "$out" != "hello app on zero" ]; then fail "$name" "the zero program printed '$out'"; return; fi
    out=$(cd "$dir/App" && dotnet bin/Debug/net11.0/App.dll 2>&1 | tr -d '\r')
    if [ "$out" != "hello app on .NET" ]; then fail "$name" "the .NET program printed '$out'"; return; fi
    rm -rf "$WORK/zerotargets-feed" "${NUGET_PACKAGES:-$HOME/.nuget/packages}/zerotest.greeting"
    if ! run_in "$dir/Lib" zerotargets-pack pack -o "$WORK/zerotargets-feed"; then fail "$name" "dotnet pack failed"; return; fi
    pkg=$WORK/zerotargets-feed/ZeroTest.Greeting.1.0.0.nupkg
    files=$(zip_list "$pkg")
    if ! grep -qx "lib/$TFM/Lib.dll" <<< "$files" || ! grep -qx "lib/net11.0/Lib.dll" <<< "$files"; then
        fail "$name" "the package hasn't lib/$TFM/Lib.dll and lib/net11.0/Lib.dll: $(tr '\n' ' ' <<< "$files")"; return
    fi
    if ! grep -q 'id="ZeroCSharp.Dotnet"' <<< "$(zip_cat "$pkg" ZeroTest.Greeting.nuspec)"; then fail "$name" "the package doesn't depend on ZeroCSharp.Dotnet for .NET"; return; fi
    # Installed: in a zero program, and in a .NET program without the zero SDK.
    mkdir -p "$dir/PkgZero" "$dir/PkgPlain"
    echo 'printfn "%s" (Greeting.hello "package")' | tee "$dir/PkgZero/Program.fs" > "$dir/PkgPlain/Program.fs"
    # ZERO only where the zero SDK builds (F# has no #error: a type error).
    printf 'module Check\n#if ZERO\nlet zeroDefined : int = "ZERO in a plain .NET build"\n#endif\n' > "$dir/PkgPlain/Check.fs"
    printf 'module Check\n#if !ZERO\nlet zeroMissing : int = "no ZERO in a zero build"\n#endif\n' > "$dir/PkgZero/Check.fs"
    cat > "$dir/PkgZero/PkgZero.fsproj" <<EOF2
<Project Sdk="ZeroCSharp.Sdk/$VERSION">
  <PropertyGroup><OutputType>Exe</OutputType></PropertyGroup>
  <ItemGroup><Compile Include="Check.fs" /><Compile Include="Program.fs" /><PackageReference Include="ZeroTest.Greeting" Version="1.0.0" /></ItemGroup>
</Project>
EOF2
    cat > "$dir/PkgPlain/PkgPlain.fsproj" <<'EOF2'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net11.0</TargetFramework></PropertyGroup>
  <ItemGroup><Compile Include="Check.fs" /><Compile Include="Program.fs" /><PackageReference Include="ZeroTest.Greeting" Version="1.0.0" /></ItemGroup>
</Project>
EOF2
    # With "/": sed would read a Windows path's "\a" as a control character.
    sed -i.bak "s|</packageSources>|<add key=\"greeting\" value=\"$(native_path "$WORK/zerotargets-feed" | tr '\\' /)\" /></packageSources>|" "$dir/nuget.config" && rm -f "$dir/nuget.config.bak"
    if ! run_in "$dir/PkgZero" zerotargets-pkgzero build; then fail "$name" "the zero program using the package didn't build"; return; fi
    out=$("$(exe "$dir/PkgZero/bin/Debug/$TFM/PkgZero")" 2>/dev/null)
    if [ "$out" != "hello package on zero" ]; then fail "$name" "the zero program using the package printed '$out'"; return; fi
    if ! run_in "$dir/PkgPlain" zerotargets-pkgplain build; then fail "$name" "the .NET program using the package didn't build"; return; fi
    out=$(cd "$dir/PkgPlain" && dotnet bin/Debug/net11.0/PkgPlain.dll 2>&1 | tr -d '\r')
    if [ "$out" != "hello package on .NET" ]; then fail "$name" "the .NET program using the package printed '$out'"; return; fi
    pass "$name"
}

# What several targets refuse: frameworks other than zero03 and .NET 11 or
# newer, ZeroTargets with dotnet and TargetFrameworks together, dotnet publish
# without a ZeroTarget. A TargetFramework from Directory.Build.props still
# leaves a zero project.
test_zero_targets_errors() {
    local name="zero targets errors" dir
    dir=$(fixture zerotargets zerotargets-errors)
    sed -i.bak "s|<ZeroTargets>@ZERO_TARGETS@</ZeroTargets>|<TargetFrameworks>\$(ZeroFramework);net8.0</TargetFrameworks>|" "$dir/zerotargets.csproj"
    if run_in "$dir" zerotargets-net8 build; then fail "$name" "TargetFrameworks with net8.0 built"; return; fi
    if ! grep -q "ZERO001" "$LOG" || ! grep -q "net8.0" "$LOG"; then fail "$name" "no ZERO001 naming net8.0"; return; fi
    sed "s|@ZERO_TARGETS@|linux-x64;dotnet</ZeroTargets><TargetFrameworks>\$(ZeroFramework);net11.0</TargetFrameworks><ZeroTargets>linux-x64;dotnet|" "$dir/zerotargets.csproj.bak" > "$dir/zerotargets.csproj"
    if run_in "$dir" zerotargets-both build; then fail "$name" "ZeroTargets and TargetFrameworks together built"; return; fi
    if ! grep -q "ZERO001" "$LOG" || ! grep -q "both ZeroTargets and TargetFrameworks" "$LOG"; then fail "$name" "no ZERO001 for ZeroTargets and TargetFrameworks"; return; fi
    sed "s|@ZERO_TARGETS@|linux-x64;win-x64|" "$dir/zerotargets.csproj.bak" > "$dir/zerotargets.csproj"
    if run_in "$dir" zerotargets-publish publish; then fail "$name" "dotnet publish without a ZeroTarget succeeded"; return; fi
    if ! grep -q "ZERO018" "$LOG"; then fail "$name" "dotnet publish without a ZeroTarget gave no ZERO018"; return; fi
    # A repository's TargetFramework (Directory.Build.props) isn't a target.
    sed "s|<ZeroTargets>@ZERO_TARGETS@</ZeroTargets>||" "$dir/zerotargets.csproj.bak" > "$dir/zerotargets.csproj"
    echo '<Project><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>' > "$dir/Directory.Build.props"
    rm -rf "$dir/bin" "$dir/obj"
    if ! run_in "$dir" zerotargets-dirtfm build; then fail "$name" "the build with Directory.Build.props' TargetFramework failed"; return; fi
    if [ -e "$dir/bin/Debug/net11.0" ] || ! ls "$dir/bin/Debug/$TFM/" > /dev/null 2>&1; then fail "$name" "Directory.Build.props' TargetFramework made a .NET build"; return; fi
    pass "$name"
}

# bflat compiles with the project's language version and compiler features,
# not fixed ones.
test_language_settings_forwarded() {
    local name="language settings forwarded" dir
    can_build "$name" || return
    dir=$(fixture native langver)
    if ! run_in "$dir" langver build -v:n -p:LangVersion=14 "-p:Features=strict"; then fail "$name" "dotnet build failed"; return; fi
    if ! grep -q 'bflat arguments:.* --langversion 14 ' "$LOG"; then fail "$name" "bflat wasn't given --langversion 14"; return; fi
    if ! grep -q 'bflat arguments:.* --compiler-feature strict ' "$LOG"; then fail "$name" "bflat wasn't given --compiler-feature strict"; return; fi
    if grep -q 'bflat arguments:.* --langversion preview' "$LOG"; then fail "$name" "bflat was still given --langversion preview"; return; fi
    pass "$name"
}

test_target_framework_is_an_error() {
    local name="target framework is an error" dir
    dir=$(fixture tfm)
    if run_in "$dir" tfm build; then fail "$name" "the build succeeded"; return; fi
    if ! grep -q "ZERO001" "$LOG" || ! grep -q "TargetFramework" "$LOG"; then fail "$name" "no ZERO001 error naming TargetFramework"; return; fi
    pass "$name"
}

# An older .NET SDK (Linux distributions package 10.0.1xx) fails at restore
# with ZERO014, not later with NETSDK1005. The version is passed as a global
# property: CI has only the newest SDK installed.
test_old_dotnet_sdk_refused() {
    local name="old .NET SDK refused" dir v
    dir=$(fixture native oldsdk)
    for v in 10.0.115 10.0.302 10.0.100-rc.2.25502.107; do
        if run_in "$dir" oldsdk build -p:NETCoreSdkVersion=$v; then fail "$name" "the build with $v succeeded"; return; fi
        if ! grep -q "ZERO014" "$LOG" || ! grep -q "10.0.400 or newer" "$LOG"; then fail "$name" "no ZERO014 for $v"; return; fi
    done
    if ! run_in "$dir" oldsdk restore -p:NETCoreSdkVersion=10.0.400; then fail "$name" "restore with 10.0.400 failed"; return; fi
    pass "$name"
}

# bflat already executable in a read-only packages folder (a shared or mounted
# cache): the build mustn't try to change it. As root, permissions don't stop
# chmod, so this can only fail when run as another user (as CI's runners are).
test_read_only_packages_folder() {
    local name="read-only packages folder" dir pkgs=$WORK/ro-packages out
    linux_only "$name" || return
    dir=$(fixture native readonly)
    chmod -R u+w "$pkgs" 2>/dev/null; rm -rf "$pkgs"
    if ! (export NUGET_PACKAGES=$pkgs; run_in "$dir" readonly-1 build); then fail "$name" "the first build failed"; return; fi
    chmod -R a-w "$pkgs"/zerocsharp.bflat.*
    sleep 1; touch "$dir/Program.cs"
    (export NUGET_PACKAGES=$pkgs; run_in "$dir" readonly-2 build -v:n)
    local rc=$?
    LOG=$WORK/readonly-2.log # run_in set it in the subshell
    chmod -R u+w "$pkgs"
    if [ $rc -ne 0 ]; then fail "$name" "building with a read-only packages folder failed"; return; fi
    if ! ran_bflat; then fail "$name" "the second build didn't run bflat"; return; fi
    out=$("$(exe "$dir/bin/Debug/$TFM/native")"); if [ "$out" != hi ]; then fail "$name" "printed '$out'"; return; fi
    pass "$name"
}

# The release workflow publishes only when the tag names the version packed.
test_release_tag_check() {
    local name="release tag check"
    LOG=$WORK/tagcheck.log
    # BFLAT_REF named: CI's environment sets it (sdk.yml).
    if ! BFLAT_REF=master sdk/check-tag.sh "sdk-v$RELEASE_VERSION" > "$LOG" 2>&1; then fail "$name" "sdk-v$RELEASE_VERSION was refused"; return; fi
    if BFLAT_REF=master sdk/check-tag.sh "sdk-v0.0.9" > "$LOG" 2>&1; then fail "$name" "sdk-v0.0.9 was accepted for $RELEASE_VERSION"; return; fi
    if ! grep -q "$RELEASE_VERSION" "$LOG"; then fail "$name" "the error doesn't name $RELEASE_VERSION"; return; fi
    # A release carries bflat from the fork's master, never a branch build.
    if BFLAT_REF=windows-lld sdk/check-tag.sh "sdk-v$RELEASE_VERSION" > "$LOG" 2>&1; then fail "$name" "a release from the fork branch windows-lld was accepted"; return; fi
    if ! grep -q "BFLAT_REF" "$LOG"; then fail "$name" "the error doesn't name BFLAT_REF"; return; fi
    if ! BFLAT_REF=master sdk/check-tag.sh "sdk-v$RELEASE_VERSION" > "$LOG" 2>&1; then fail "$name" "BFLAT_REF=master was refused"; return; fi
    pass "$name"
}

# ./build.sh --sdk-payload replaces its directory: only an empty one or an
# earlier payload, never a folder of something else.
test_payload_folder_guard() {
    local name="payload folder guard" dir=$WORK/notapayload
    rm -rf "$dir" && mkdir -p "$dir" && echo keep > "$dir/keep.txt"
    LOG=$WORK/payloadguard.log
    if ./build.sh --sdk-payload "${dir#$ROOT/}" > "$LOG" 2>&1; then fail "$name" "build.sh accepted the folder"; return; fi
    if [ ! -f "$dir/keep.txt" ]; then fail "$name" "the folder's files were removed"; return; fi
    if ! grep -q "isn't an SDK payload" "$LOG"; then fail "$name" "not the guard's message"; return; fi
    pass "$name"
}

# ZeroTarget from Directory.Build.targets, imported after the project: still a
# chosen target, with a folder of its own.
test_target_from_directory_targets() {
    # A target other than the host's: Windows from Linux, Linux x64 from Windows.
    local name="target from Directory.Build.targets" dir target=win-x64 program
    can_build "$name" || return
    [ "$HOST_OS" = Windows ] && target=linux-x64
    dir=$(fixture dirtargets)
    sed -i.bak "s|<ZeroTarget>win-x64</ZeroTarget>|<ZeroTarget>$target</ZeroTarget>|" "$dir/Directory.Build.targets" && rm -f "$dir/Directory.Build.targets.bak"
    if ! run_in "$dir" dirtargets build; then fail "$name" "dotnet build failed"; return; fi
    program=$dir/bin/Debug/$TFM/$target/dirtargets
    if [ "$target" = win-x64 ]; then is_pe "$program.exe"; else is_elf "$program" x86-64; fi \
        || { fail "$name" "no $target program in $target/"; return; }
    sed -i.bak "s|<ZeroTarget>$target</ZeroTarget>|<ZeroTarget>uefi-x64</ZeroTarget>|" "$dir/Directory.Build.targets"
    if ! run_in "$dir" dirtargets-uefi msbuild -getProperty:DefineConstants || ! grep -qw UEFI "$LOG"; then
        fail "$name" "UEFI missing when Directory.Build.targets selects uefi-x64"; return
    fi
    pass "$name"
}

# A project built with 0.1.0 (on nuget.org), then with this version: the
# program the new build makes must still be there afterwards.
test_upgrade_from_0_1_0() {
    local name="upgrade from 0.1.0" dir out
    linux_only "$name" || return
    dir=$(fixture native upgrade)
    sed -i.bak "s|ZeroCSharp.Sdk/$VERSION|ZeroCSharp.Sdk/0.1.0|" "$dir/native.csproj" && rm -f "$dir/native.csproj.bak"
    if ! run_in "$dir" upgrade-1 build; then fail "$name" "the 0.1.0 build failed"; return; fi
    sed -i.bak "s|ZeroCSharp.Sdk/0.1.0|ZeroCSharp.Sdk/$VERSION|" "$dir/native.csproj" && rm -f "$dir/native.csproj.bak"
    if ! run_in "$dir" upgrade-2 build; then fail "$name" "the $VERSION build failed"; return; fi
    out=$("$dir/bin/Debug/$TFM/native" 2>/dev/null); if [ "$out" != hi ]; then fail "$name" "the program is gone after the $VERSION build"; return; fi
    pass "$name"
}

# ---- 0.2 ------------------------------------------------------------------------

# 40 sources in a folder with a long name: their full paths alone pass cmd.exe's
# 8191-character limit, so bflat must get its arguments from a response file.
test_long_command_line() {
    local name="long command line" dir sub i main
    can_build "$name" || return
    dir=$(fixture native manyfiles)
    rm -f "$dir/Program.cs"
    sub="$dir/$(printf 'a%.0s' $(seq 1 120))"
    mkdir -p "$sub"
    main='public static class Program { public static int Main() { long n = 0;'
    # 80 files of ~160 characters each: past 8191 even on a short checkout path.
    for i in $(seq 1 80); do
        echo "public static class Part$i { public static long One() => 1; }" > "$sub/Part$i.cs"
        main="$main n += Part$i.One();"
    done
    echo "$main Out.Write(n); Out.Line(); return 0; } }" > "$dir/Program.cs"
    if ! run_in "$dir" manyfiles build -v:n; then fail "$name" "dotnet build failed"; return; fi
    if ! grep -qE 'tools/bflat/bflat(\.exe)?" build @.*reflection/direct.args' "$LOG"; then fail "$name" "bflat didn't get a response file"; return; fi
    # With no handlers bflat builds directly from the original sources.
    # Past cmd.exe's 8191-character limit, or the test proves nothing there.
    local len; len=$(wc -c < "$dir/obj/Debug/$TFM/$HOST_RID/reflection/direct.args" | tr -d ' ')
    if [ "$len" -le 8191 ]; then fail "$name" "the arguments are only $len characters"; return; fi
    local out; out=$("$(exe "$dir/bin/Debug/$TFM/native")" | tr -d '\r')
    if [ "$out" != 80 ]; then fail "$name" "printed '$out'"; return; fi
    pass "$name"
}

# From Windows, both Linux targets: ELF programs for their architectures.
test_windows_builds_linux() {
    local name="windows builds linux" dir
    if [ "$HOST_OS" != Windows ]; then skip "$name" "Windows only"; return; fi
    dir=$(fixture native winlinux)
    if ! run_in "$dir" winlinux-x64 build -p:ZeroTarget=linux-x64; then fail "$name" "the linux-x64 build failed"; return; fi
    if ! run_in "$dir" winlinux-arm64 build -p:ZeroTarget=linux-arm64; then fail "$name" "the linux-arm64 build failed"; return; fi
    if ! is_elf "$dir/bin/Debug/$TFM/linux-x64/native" x86-64; then fail "$name" "linux-x64/native isn't an x86-64 ELF"; return; fi
    if ! is_elf "$dir/bin/Debug/$TFM/linux-arm64/native" aarch64; then fail "$name" "linux-arm64/native isn't an aarch64 ELF"; return; fi
    # Kept for CI, which runs them on Linux (sdk.yml, windows-built-linux).
    mkdir -p "$WORK/windows-built/linux-x64" "$WORK/windows-built/linux-arm64"
    cp "$dir/bin/Debug/$TFM/linux-x64/native" "$WORK/windows-built/linux-x64/"
    cp "$dir/bin/Debug/$TFM/linux-arm64/native" "$WORK/windows-built/linux-arm64/"
    pass "$name"
}

# A packages folder with a space and a non-ASCII letter, as a Windows user
# profile can have (C:\Users\Zoë Ann\.nuget\packages).
test_unusual_packages_folder() {
    local name="unusual packages folder" dir out pkgs="$WORK/pkgs Zoë Ann"
    can_build "$name" || return
    dir=$(fixture native unusualpkgs)
    rm -rf "$pkgs"
    if ! (export NUGET_PACKAGES=$(native_path "$pkgs"); run_in "$dir" unusualpkgs build); then
        LOG=$WORK/unusualpkgs.log; fail "$name" "dotnet build failed"; return
    fi
    out=$("$(exe "$dir/bin/Debug/$TFM/native")"); if [ "$out" != hi ]; then fail "$name" "printed '$out'"; return; fi
    pass "$name"
}

# Lines piped from PowerShell or cmd end in \r\n: the program reads the name
# without the \r (the template's program, built for the host).
test_crlf_input() {
    local name="crlf input" dir=$WORK/crlf out
    can_build "$name" || return
    rm -rf "$dir" && mkdir -p "$dir"
    fixture hello crlf-config > /dev/null
    cp "$WORK/crlf-config/nuget.config" "$dir/"
    dotnet new uninstall ZeroCSharp.Templates > /dev/null 2>&1 || true
    if ! run_in "$dir" crlf-install new install "$FEED/ZeroCSharp.Templates.$VERSION.nupkg"; then fail "$name" "install failed"; return; fi
    if ! run_in "$dir" crlf-new new zero -o Hello; then fail "$name" "dotnet new zero failed"; return; fi
    if ! run_in "$dir/Hello" crlf-build build; then fail "$name" "the program didn't build"; return; fi
    out=$(printf 'Ann\r\n' | "$(exe "$dir/Hello/bin/Debug/$TFM/Hello")" | od -An -c | tr -s ' ')
    if [[ "$out" != *"A n n !"* ]]; then fail "$name" "printed:$out"; return; fi
    pass "$name"
}

# Build output in a folder with a space between the project and it (artifacts
# at the repository's root, in "art out"): bflat must hand the linker the
# runtime objects' paths whole. Same for the packages folder (above).
test_artifacts_path_with_spaces() {
    local name="artifacts path with spaces" dir program out
    can_build "$name" || return
    dir=$(fixture native artspace/native)
    rm -rf "$WORK/artspace/art out"
    if ! run_in "$dir" artifacts build -p:UseArtifactsOutput=true "-p:ArtifactsPath=$(native_path "$WORK/artspace/art out")"; then fail "$name" "dotnet build failed"; return; fi
    program=$(find "$WORK/artspace/art out/bin" -type f -name "$(basename "$(exe native)")" 2>/dev/null | head -1)
    if [ -z "$program" ]; then fail "$name" "no program under art out/bin"; return; fi
    out=$("$program"); if [ "$out" != hi ]; then fail "$name" "printed '$out'"; return; fi
    pass "$name"
}

# Static constructors reached from eight threads at once: each thread sees the
# type set up, the constructor runs once, re-entry and a two-thread cycle work.
# 20 runs, since a race shows up only sometimes.
test_static_constructor_threads() {
    local name="static constructor threads" dir out i status expected
    can_build "$name" || return
    dir=$(fixture cctor-threads)
    if ! run_in "$dir" cctor-threads build; then fail "$name" "dotnet build failed"; return; fi
    expected=$'values 7 7 7 7 7 7 7 7\nruns 1\nself ok\ncycle ok'
    for i in $(seq 1 20); do
        run_limited 30 "$WORK/cctor-threads.out" "$(exe "$dir/bin/Debug/$TFM/cctor-threads")"
        status=$?
        out=$(tr -d '\r' < "$WORK/cctor-threads.out")
        if [ "$status" -ne 0 ]; then fail "$name" "run $i: exit $status: $out"; return; fi
        if [ "$out" != "$expected" ]; then fail "$name" "run $i: $out"; return; fi
    done
    pass "$name"
}

# Console.Write shows its text at once, as in .NET, and a program that fails
# prints what Out still holds (part of a line) before the failure's message.
test_failure_keeps_output() {
    local name="console write and failure output" dir out status
    can_build "$name" || return
    dir=$(fixture failfast)
    if ! run_in "$dir" failfast build; then fail "$name" "dotnet build failed"; return; fi
    run_limited 30 "$WORK/failfast.out" "$(exe "$dir/bin/Debug/$TFM/failfast")"
    status=$?
    # Debug builds add a trace ("at +0x...") under the message; not checked here.
    out=$(tr -d '\r' < "$WORK/failfast.out" | grep -v '^at +0x')
    if [ "$status" -eq 0 ]; then fail "$name" "exit 0: $out"; return; fi
    if [ "$out" != "a b c IndexOutOfRangeException" ]; then fail "$name" "printed '$out'"; return; fi
    pass "$name"
}

# ---- Native libraries (NativeLib=Shared) --------------------------------------

# call_native <call-native-lib.sh args>: the .NET caller (a fresh copy of its
# fixture, with the test feed's nuget.config) on a library; output to a log.
call_native() {
    local caller
    caller=$(fixture nativelib-caller)
    LOG=$WORK/call-native.log
    ZERO_CALLER_DIR=$caller "$ROOT/sdk/test/call-native-lib.sh" "$@" > "$LOG" 2>&1
}

# build_nativelib <dir> <log> [dotnet build args]: builds a copy of
# fixtures/nativelib; NATIVELIB is then the host target's library.
build_nativelib() {
    local dir=$1 log=$2
    shift 2
    NATIVELIB=$dir/bin/Debug/$TFM/native/nativelib$HOST_LIB_EXT
    run_in "$dir" "$log" build "$@"
}

test_native_library_dotnet() {
    local name="native library dotnet" dir
    can_build "$name" || return
    dir=$(fixture nativelib)
    if ! build_nativelib "$dir" nativelib; then fail "$name" "dotnet build failed"; return; fi
    if [ ! -f "$NATIVELIB" ]; then fail "$name" "no native/nativelib$HOST_LIB_EXT"; return; fi
    if ! call_native "$NATIVELIB"; then fail "$name" "the .NET caller didn't get what it should"; return; fi
    pass "$name"
}

# Exactly the [UnmanagedCallersOnly(EntryPoint)] methods are exported (on
# Windows the caller's "hidden ok" line checks zerocore's symbols instead).
test_native_library_exports() {
    local name="native library exports" dir exported expected
    can_build "$name" || return
    dir=$(fixture nativelib nativelib-exports)
    if ! build_nativelib "$dir" nativelib-exports; then fail "$name" "dotnet build failed"; return; fi
    expected=$(printf '%s\n' nl_add nl_cctor_value nl_mul_long nl_negate nl_offset nl_remember nl_scale nl_slow_runs nl_slow_value nl_sum)
    case "$HOST_OS" in
        Linux)  exported=$(nm -D --defined-only "$NATIVELIB" | awk '{print $3}' | sed 's/@.*//' | sort) ;;
        Darwin) exported=$(nm -gU "$NATIVELIB" | awk '{print $3}' | sed 's/^_//' | sort) ;;
        *)      skip "$name" "checked by the caller's hidden line on Windows"; return ;;
    esac
    if [ "$exported" != "$expected" ]; then fail "$name" "exports: $(echo $exported)"; return; fi
    pass "$name"
}

# Two copies of one library in a process keep separate state.
test_native_library_two() {
    local name="native library two" dir
    can_build "$name" || return
    dir=$(fixture nativelib nativelib-two)
    if ! build_nativelib "$dir" nativelib-two; then fail "$name" "dotnet build failed"; return; fi
    mkdir -p "$WORK/two"
    cp "$NATIVELIB" "$WORK/two/a$HOST_LIB_EXT"
    cp "$NATIVELIB" "$WORK/two/b$HOST_LIB_EXT"
    if ! call_native two "$WORK/two/a$HOST_LIB_EXT" "$WORK/two/b$HOST_LIB_EXT"; then fail "$name" "the copies share state"; return; fi
    pass "$name"
}

# Loading and unloading a library again and again: each load's thread-local
# keys (Arena.Scratch, [ThreadStatic], CultureInfo, a static constructor run
# at run time) are deleted when it unloads, so they don't run out, and a
# thread that used the library ends without calling into it afterwards.
test_native_library_unload() {
    local name="native library unload" dir lib
    can_build "$name" || return
    dir=$(fixture nativelib-unload)
    if ! run_in "$dir" nativelib-unload build; then fail "$name" "dotnet build failed"; return; fi
    lib=$dir/bin/Debug/$TFM/native/nativelib-unload$HOST_LIB_EXT
    if ! call_native unload "$lib"; then fail "$name" "$(tail -3 "$LOG" | tr '\n' ' ')"; return; fi
    pass "$name"
}

test_native_library_errors() {
    local name="native library errors" dir
    dir=$(fixture native nativelib-exe)
    if run_in "$dir" nativelib-exe build -p:NativeLib=Shared || ! grep -q "set OutputType to Library" "$LOG"; then
        fail "$name" "NativeLib with an Exe wasn't refused"; return
    fi
    dir=$(fixture nativelib nativelib-static)
    if run_in "$dir" nativelib-static build -p:NativeLib=Static || ! grep -q "NativeLib 'Static' isn't supported" "$LOG"; then
        fail "$name" "NativeLib=Static wasn't refused"; return
    fi
    dir=$(fixture nativelib nativelib-wasm)
    if run_in "$dir" nativelib-wasm build -p:ZeroTarget=wasm || ! grep -q "ZeroTarget 'wasm' has no shared libraries" "$LOG"; then
        fail "$name" "a wasm library wasn't refused"; return
    fi
    dir=$(fixture native nativelib-ref/App)
    fixture nativelib nativelib-ref/nativelib > /dev/null
    sed -i.bak 's|</Project>|  <ItemGroup><ProjectReference Include="../nativelib/nativelib.csproj" /></ItemGroup>\n</Project>|' "$dir/native.csproj" && rm -f "$dir/native.csproj.bak"
    if run_in "$dir" nativelib-ref build || ! grep -q "references a native library (NativeLib=Shared): nativelib" "$LOG"; then
        fail "$name" "a ProjectReference to a native library wasn't refused"; return
    fi
    dir=$(fixture nativelib nativelib-run)
    if run_in "$dir" nativelib-run run || ! grep -qi "library" "$LOG"; then
        fail "$name" "dotnet run of a native library didn't fail saying it's a library"; return
    fi
    pass "$name"
}

test_native_library_not_packable() {
    local name="native library not packable" dir
    dir=$(fixture nativelib nativelib-pack)
    run_in "$dir" nativelib-pack pack
    if [ -n "$(find "$dir" -name '*.nupkg')" ]; then fail "$name" "dotnet pack made a package"; return; fi
    pass "$name"
}

test_native_library_publish() {
    local name="native library publish" dir
    can_build "$name" || return
    dir=$(fixture nativelib nativelib-publish)
    if ! run_in "$dir" nativelib-publish publish -c Release -o "$dir/out"; then fail "$name" "dotnet publish failed"; return; fi
    if [ ! -f "$dir/out/nativelib$HOST_LIB_EXT" ]; then fail "$name" "no nativelib$HOST_LIB_EXT in the publish folder"; return; fi
    if ! call_native "$dir/out/nativelib$HOST_LIB_EXT"; then fail "$name" "the published library doesn't work"; return; fi
    pass "$name"
}

test_native_library_incremental() {
    local name="native library incremental" dir
    can_build "$name" || return
    dir=$(fixture nativelib nativelib-incremental)
    if ! run_in "$dir" nativelib-incremental-1 build -v:n || ! ran_bflat; then fail "$name" "the first build didn't run bflat"; return; fi
    if ! run_in "$dir" nativelib-incremental-2 build -v:n || ran_bflat; then fail "$name" "an unchanged library ran bflat again"; return; fi
    sleep 1; touch "$dir/Exports.cs"
    if ! run_in "$dir" nativelib-incremental-3 build -v:n || ! ran_bflat; then fail "$name" "a changed export didn't run bflat"; return; fi
    pass "$name"
}

test_native_library_clean() {
    local name="native library clean" dir
    can_build "$name" || return
    dir=$(fixture nativelib nativelib-clean)
    if ! build_nativelib "$dir" nativelib-clean || [ ! -f "$NATIVELIB" ]; then fail "$name" "dotnet build failed"; return; fi
    if ! run_in "$dir" nativelib-clean-2 clean || [ -e "$NATIVELIB" ]; then fail "$name" "dotnet clean left the library"; return; fi
    pass "$name"
}

test_native_library_path_with_spaces() {
    local name="native library path with spaces" dir
    can_build "$name" || return
    dir=$(fixture nativelib "with spaces/native lib")
    if ! build_nativelib "$dir" nativelib-spaces; then fail "$name" "dotnet build failed"; return; fi
    if ! call_native "$NATIVELIB"; then fail "$name" "the .NET caller didn't get what it should"; return; fi
    pass "$name"
}

# A native library that uses a zero library (a ProjectReference) compiles it in.
test_native_library_with_zero_reference() {
    local name="native library with zero reference" dir
    can_build "$name" || return
    app_with_lib nativelib-zeroref > /dev/null
    dir=$(fixture nativelib nativelib-zeroref/nativelib)
    sed -i.bak 's|</Project>|  <ItemGroup><ProjectReference Include="../Geometry/Geometry.csproj" /></ItemGroup>\n</Project>|' "$dir/nativelib.csproj" && rm -f "$dir/nativelib.csproj.bak"
    cat > "$dir/Area.cs" <<'CS'
using System.Runtime.InteropServices;

public static class AreaExport
{
    [UnmanagedCallersOnly(EntryPoint = "nl_rect_area")]
    public static double RectArea(double width, double height) => new Geometry.Rect(width, height).Area;
}
CS
    if ! build_nativelib "$dir" nativelib-zeroref; then fail "$name" "dotnet build failed"; return; fi
    if ! call_native area "$NATIVELIB"; then fail "$name" "nl_rect_area didn't return 6"; return; fi
    pass "$name"
}

test_native_library_dotted_name() {
    local name="native library dotted name" dir lib
    can_build "$name" || return
    dir=$(fixture nativelib nativelib-dotted)
    if ! run_in "$dir" nativelib-dotted build -p:AssemblyName=My.Native; then fail "$name" "dotnet build failed"; return; fi
    lib=$dir/bin/Debug/$TFM/native/My.Native$HOST_LIB_EXT
    if [ ! -f "$lib" ]; then fail "$name" "no native/My.Native$HOST_LIB_EXT"; return; fi
    if ! call_native "$lib"; then fail "$name" "the .NET caller didn't get what it should"; return; fi
    pass "$name"
}

# c_compiler: a C compiler for the host's own target, if there is one.
c_compiler() {
    if [ -n "${CC:-}" ]; then echo "$CC"
    elif command -v cc > /dev/null; then echo cc
    elif command -v clang > /dev/null; then echo clang
    elif command -v gcc > /dev/null; then echo gcc
    else return 1; fi
}

# A C program loads the library (dlopen, or LoadLibrary on Windows) and prints
# the first eight lines the .NET caller prints.
test_native_library_c() {
    local name="native library c" dir cc caller out ldl=
    can_build "$name" || return
    if ! cc=$(c_compiler); then skip "$name" "no C compiler"; return; fi
    dir=$(fixture nativelib nativelib-c)
    if ! build_nativelib "$dir" nativelib-c; then fail "$name" "dotnet build failed"; return; fi
    [ "$HOST_OS" = Linux ] && ldl=-ldl
    caller=$(exe "$WORK/nativelib-c-caller")
    LOG=$WORK/nativelib-c-cc.log
    if ! "$cc" "$(native_path "$ROOT/sdk/test/fixtures/nativelib-c/main.c")" -o "$(native_path "$caller")" $ldl > "$LOG" 2>&1; then
        fail "$name" "the C caller didn't compile"; return
    fi
    out=$("$caller" "$(native_path "$NATIVELIB")" 2>&1 | tr -d '\r')
    if [ "$out" != "$(head -8 "$ROOT/sdk/test/fixtures/nativelib-caller/expected.txt" | tr -d '\r')" ]; then fail "$name" "printed: $(echo $out)"; return; fi
    pass "$name"
}

# A C program linked against the library (the soname / install name, and an
# rpath to its folder).
test_native_library_c_linked() {
    local name="native library c linked" dir cc caller out
    can_build "$name" || return
    if [ "$HOST_OS" = Windows ]; then skip "$name" "Linux and macOS"; return; fi
    if ! cc=$(c_compiler); then skip "$name" "no C compiler"; return; fi
    dir=$(fixture nativelib nativelib-c-linked)
    if ! build_nativelib "$dir" nativelib-c-linked; then fail "$name" "dotnet build failed"; return; fi
    caller=$WORK/nativelib-c-linked-caller
    LOG=$WORK/nativelib-c-linked-cc.log
    if ! "$cc" -DLINKED "$ROOT/sdk/test/fixtures/nativelib-c/main.c" "$NATIVELIB" -Wl,-rpath,"$(dirname "$NATIVELIB")" -o "$caller" > "$LOG" 2>&1; then
        fail "$name" "the C caller didn't link"; return
    fi
    out=$("$caller" 2>&1)
    if [ "$out" != "$(head -8 "$ROOT/sdk/test/fixtures/nativelib-caller/expected.txt" | tr -d '\r')" ]; then fail "$name" "printed: $(echo $out)"; return; fi
    pass "$name"
}

# A zero program loads a zero native library with dlopen: each keeps its own
# zerocore and statics.
test_native_library_with_zero_exe() {
    local name="native library with zero exe" dir lib out
    can_build "$name" || return
    if [ "$HOST_OS" = Windows ]; then skip "$name" "zero programs import at link time; dlopen is Linux and macOS"; return; fi
    lib=$(fixture nativelib nativelib-zeroexe-lib)
    if ! build_nativelib "$lib" nativelib-zeroexe-lib; then fail "$name" "the library's dotnet build failed"; return; fi
    dir=$(fixture nativelib-zero-caller)
    if ! run_in "$dir" nativelib-zero-caller build; then fail "$name" "the program's dotnet build failed"; return; fi
    out=$("$dir/bin/Debug/$TFM/nativelib-zero-caller" "$NATIVELIB" 2>&1)
    if [ "$out" != $'add 5\nremember 3\nown 1' ]; then fail "$name" "printed: $(echo $out)"; return; fi
    pass "$name"
}

# ZeroLinkLibrary: a zero program linked with a C library (here the nativelib
# fixture, built as libzlink), by name from ZeroLibraryPath and by path, and
# the errors for one that isn't there. The program binds the import when it's
# linked; at run time the system's loader finds the library.
test_link_library() {
    local name="link library" lib app native out implib
    can_build "$name" || return
    lib=$(fixture nativelib linklib-lib)
    if ! run_in "$lib" linklib-lib build -p:AssemblyName=libzlink; then fail "$name" "the library didn't build"; return; fi
    native=$lib/bin/Debug/$TFM/native
    # What a program links with: the library itself, or on Windows its import library.
    implib=$native/libzlink$HOST_LIB_EXT
    [ "$HOST_OS" = Windows ] && implib=$native/libzlink.lib
    app=$(fixture linklib-app)
    run_app() {
        case "$HOST_OS" in
            Windows) cp "$native/libzlink.dll" "$app/bin/Debug/$TFM/" && "$(exe "$app/bin/Debug/$TFM/linklib-app")" | tr -d '\r' ;;
            Darwin)  DYLD_LIBRARY_PATH=$native "$app/bin/Debug/$TFM/linklib-app" ;;
            *)       LD_LIBRARY_PATH=$native "$app/bin/Debug/$TFM/linklib-app" ;;
        esac
    }
    # By path, with the import named by DllImport.
    if ! run_in "$app" linklib-path build -v:n "-p:ZlinkPath=$(native_path "$implib")"; then fail "$name" "the build by path failed"; return; fi
    if ! grep -q -- "-i zlink" "$LOG"; then fail "$name" "bflat didn't get -i zlink"; return; fi
    out=$(run_app); if [ "$out" != "add 5" ]; then fail "$name" "by path, printed '$out'"; return; fi
    # Linux Release: a program that links a C library keeps the unwind tables
    # (lld would drop the library's too, and a static C++ one needs them to
    # throw), unless ZeroUnwindTables=false says to leave them out anyway.
    if [ "$HOST_OS" = Linux ]; then
        if ! run_in "$app" linklib-release build -c Release -v:n "-p:ZlinkPath=$(native_path "$implib")"; then fail "$name" "the Release build failed"; return; fi
        if grep -q 'bflat arguments:.*no-unwind-tables.ld' "$LOG"; then fail "$name" "Release: left out the unwind tables of a program that links a C library"; return; fi
        if ! run_in "$app" linklib-release-nounwind build -c Release -v:n "-p:ZlinkPath=$(native_path "$implib")" -p:ZeroUnwindTables=false; then fail "$name" "the Release build with ZeroUnwindTables=false failed"; return; fi
        if ! grep -q 'bflat arguments:.*no-unwind-tables.ld' "$LOG"; then fail "$name" "ZeroUnwindTables=false kept the unwind tables"; return; fi
        out=$(LD_LIBRARY_PATH=$native "$app/bin/Release/$TFM/linklib-app"); if [ "$out" != "add 5" ]; then fail "$name" "Release without unwind tables printed '$out'"; return; fi
    fi
    # By name: libzlink.so or .dylib in ZeroLibraryPath (Windows looks for zlink.lib).
    if [ "$HOST_OS" != Windows ]; then
        rm -rf "$app/bin" "$app/obj"
        if ! run_in "$app" linklib-name build "-p:ZeroLibraryPath=$native"; then fail "$name" "the build by name failed"; return; fi
        out=$(run_app); if [ "$out" != "add 5" ]; then fail "$name" "by name, printed '$out'"; return; fi
        # The library is an input: rebuilding it relinks the program.
        touch "$native/libzlink$HOST_LIB_EXT"
        if ! run_in "$app" linklib-relink build -v:n "-p:ZeroLibraryPath=$native" || ! grep -q "bflat arguments" "$LOG"; then
            fail "$name" "a newer library didn't relink"; return
        fi
    fi
    # Not found: by name, and by a path that doesn't exist.
    if run_in "$app" linklib-missing build "-p:ZeroLibraryPath=$WORK/nowhere"; then fail "$name" "built with no zlink anywhere"; return; fi
    if ! grep -q "ZERO010" "$LOG" || ! grep -q "zlink" "$LOG"; then fail "$name" "no ZERO010 naming zlink"; return; fi
    if run_in "$app" linklib-badpath build "-p:ZlinkPath=$(native_path "$WORK/nowhere/libzlink.so")"; then fail "$name" "built with a missing file"; return; fi
    if ! grep -q "ZERO010" "$LOG"; then fail "$name" "no ZERO010 for the missing file"; return; fi
    # Building for another system searches only ZeroLibraryPath.
    if run_in "$app" linklib-cross build -p:ZeroTarget=uefi-x64; then fail "$name" "the uefi-x64 build found zlink"; return; fi
    if ! grep -q "only ZeroLibraryPath is searched" "$LOG"; then fail "$name" "no ZERO010 asking for ZeroLibraryPath"; return; fi
    pass "$name"
}

# sdl3_package <dir> <feed>: the SDL 3 bindings (with SDL's Windows files,
# fetched once into the source folder) copied to <dir>/Sdl3, version filled
# in, packed into <feed>.
sdl3_package() {
    local dir=$1 feed=$2
    rm -rf "$dir" "$feed" "${NUGET_PACKAGES:-$HOME/.nuget/packages}/zerocsharp.sdl3/$VERSION_FOLDER"
    mkdir -p "$dir"
    "$ROOT/sdk/ZeroCSharp.SDL3/fetch-windows-sdl.sh" > "$WORK/sdl3-fetch.log" 2>&1 || { cat "$WORK/sdl3-fetch.log"; return 1; }
    cp -R "$ROOT/sdk/ZeroCSharp.SDL3" "$dir/Sdl3"
    rm -rf "$dir/Sdl3/obj" "$dir/Sdl3/bin"    # pack.sh's stage, an earlier build
    sed -i.bak "s|@ZERO_SDK_VERSION@|$VERSION|g" "$dir/Sdl3/ZeroCSharp.SDL3.csproj" && rm -f "$dir/Sdl3/ZeroCSharp.SDL3.csproj.bak"
    fixture hello "$(basename "$dir")-config" > /dev/null    # just for its nuget.config
    cp "$WORK/$(basename "$dir")-config/nuget.config" "$dir/"
    run_in "$dir/Sdl3" "$(basename "$dir")-pack" pack -o "$feed"
}

# A C library built against the system's C library, newer than the one
# bflat links with (exp@GLIBC_2.29 here; SDL built on Ubuntu 24.04 has
# GLIBC_2.34 and later): the program links, and runs on this system.
test_link_library_newer_glibc() {
    local name="link library newer glibc" dir app out cc
    linux_only "$name" || return
    cc=$(command -v cc || command -v gcc || command -v clang) || { skip "$name" "no C compiler"; return; }
    dir=$WORK/linklib-glibc
    rm -rf "$dir" && mkdir -p "$dir"
    printf '%s\n' '#include <math.h>' 'double nl_exp(double x) { return exp(x); }' > "$dir/zexp.c"
    if ! "$cc" -O0 -shared -fPIC -o "$dir/libzexp.so" "$dir/zexp.c" -lm > "$WORK/linklib-glibc-cc.log" 2>&1; then fail "$name" "the C library didn't build"; return; fi
    if ! LC_ALL=C grep -aq 'GLIBC_2\.\(29\|3[0-9]\)' "$dir/libzexp.so"; then skip "$name" "this system's exp isn't newer than bflat's"; return; fi
    app=$(fixture linklib-app linklib-glibc/App)
    cat > "$app/Program.cs" <<'CS'
using System.Runtime.InteropServices;

public static class Program
{
    [DllImport("zexp")] static safe extern double nl_exp(double x);

    public static int Main()
    {
        Out.Line($"exp {(int)(nl_exp(2.0) * 1000)}");
        Out.Flush();
        return 0;
    }
}
CS
    printf '%s\n' "<Project Sdk=\"ZeroCSharp.Sdk/$VERSION\">" '  <PropertyGroup><OutputType>Exe</OutputType></PropertyGroup>' \
        '  <ItemGroup><ZeroLinkLibrary Include="zexp" /></ItemGroup>' '</Project>' > "$app/linklib-app.csproj"
    if ! run_in "$app" linklib-glibc build "-p:ZeroLibraryPath=$dir"; then fail "$name" "the program didn't link"; return; fi
    out=$(LD_LIBRARY_PATH=$dir "$app/bin/Debug/$TFM/linklib-app"); if [ "$out" != "exp 7389" ]; then fail "$name" "printed '$out'"; return; fi
    pass "$name"
}

# A library's ZeroLinkLibrary items reach the programs using it: packed into
# its props file (names as they are, files inside the project packed with
# it, others not, with a warning), and through a ProjectReference.
test_link_library_passed_on() {
    local name="link library passed on" dir=$WORK/linklib-pass list props
    can_build "$name" || return
    if ! sdl3_package "$dir" "$WORK/linklib-feed"; then fail "$name" "the library didn't pack"; return; fi
    list=$(zip_list "$WORK/linklib-feed/ZeroCSharp.SDL3.$VERSION.nupkg")
    for f in buildTransitive/ZeroCSharp.SDL3.props native/win-x64/SDL3.lib native/win-x64/SDL3.dll native/win-x64/SDL-LICENSE.txt; do
        if ! grep -qx "$f" <<< "$list"; then fail "$name" "the package has no $f"; return; fi
    done
    # The props file as packed (the pack wrote it under obj/).
    props=$(cat "$dir"/Sdl3/obj/*/"$TFM"/zero-pack/ZeroCSharp.SDL3.props)
    if ! grep -q '<ZeroLinkLibrary Include="SDL3" ' <<< "$props"; then fail "$name" "the props don't name SDL3"; return; fi
    if ! grep -qF '<ZeroLinkLibrary Include="$(MSBuildThisFileDirectory)../native/win-x64/SDL3.lib" DllImport="SDL3" ZeroTarget="win-x64" RuntimeFile="$(MSBuildThisFileDirectory)../native/win-x64/SDL3.dll" />' <<< "$props"; then
        fail "$name" "the props don't point at the packed Windows files: $props"; return
    fi
    # A file outside the project isn't packed.
    sed -i.bak 's|<ZeroLinkLibrary Include="SDL3" />|<ZeroLinkLibrary Include="/no/such/libSDL3.so" />|' "$dir/Sdl3/ZeroCSharp.SDL3.csproj" && rm -f "$dir/Sdl3/ZeroCSharp.SDL3.csproj.bak"
    if ! run_in "$dir/Sdl3" linklib-pack-path pack -o "$WORK/linklib-feed2"; then fail "$name" "the library with a path didn't pack"; return; fi
    if ! grep -q "ZERO011" "$LOG"; then fail "$name" "no ZERO011 for a path"; return; fi
    # Through a ProjectReference: on Windows, the package's own files.
    sed -i.bak 's|<ZeroLinkLibrary Include="/no/such/libSDL3.so" />|<ZeroLinkLibrary Include="SDL3" />|' "$dir/Sdl3/ZeroCSharp.SDL3.csproj" && rm -f "$dir/Sdl3/ZeroCSharp.SDL3.csproj.bak"
    cp -R "$ROOT/sdk/test/fixtures/sdl3-app" "$dir/App"
    cp "$ROOT/sdk/ZeroCSharp.Templates/content/zerosdl/Program.cs" "$dir/App/"
    sed -i.bak 's|<PackageReference Include="ZeroCSharp.SDL3" Version="[^"]*" />|<ProjectReference Include="../Sdl3/ZeroCSharp.SDL3.csproj" />|; s|@ZERO_SDK_VERSION@|'"$VERSION"'|g' "$dir/App/App.csproj" && rm -f "$dir/App/App.csproj.bak"
    if ! run_in "$dir/App" linklib-projref build -v:n -p:ZeroTarget=win-x64; then fail "$name" "the win-x64 program didn't build through the reference"; return; fi
    if ! grep -q -- "-i SDL3" "$LOG" || [ ! -f "$dir/App/bin/Debug/$TFM/win-x64/SDL3.dll" ]; then fail "$name" "the program didn't get SDL3 from its reference"; return; fi
    pass "$name"
}

# The SDL 3 bindings package on Windows, built from any host: SDL's import
# library from the package, its DLL next to the program and in the publish
# folder; run on Windows (SDL's dummy video driver: CI has no display).
test_sdl3_windows() {
    local name="sdl3 windows" dir=$WORK/sdl3-win app out
    can_build "$name" || return
    if ! sdl3_package "$dir" "$WORK/sdl3-win-feed"; then fail "$name" "the bindings didn't pack"; return; fi
    app=$(fixture sdl3-app sdl3-win/App)
    cp "$ROOT/sdk/ZeroCSharp.Templates/content/zerosdl/Program.cs" "$app/"
    add_source "$app/nuget.config" sdl3 "$WORK/sdl3-win-feed"
    if ! run_in "$app" sdl3-win-build build -p:ZeroTarget=win-x64; then fail "$name" "the program didn't build"; return; fi
    if [ ! -f "$app/bin/Debug/$TFM/win-x64/SDL3.dll" ]; then fail "$name" "no SDL3.dll next to the program"; return; fi
    if ! run_in "$app" sdl3-win-publish publish -p:ZeroTarget=win-x64 -o "$(native_path "$app/pub")"; then fail "$name" "publish failed"; return; fi
    if [ ! -f "$app/pub/App.exe" ] || [ ! -f "$app/pub/SDL3.dll" ]; then fail "$name" "the publish folder lacks App.exe or SDL3.dll"; return; fi
    if ! ls "$app/bin/Debug/$TFM" | grep -qx ZeroCSharp.SDL3.dll; then fail "$name" "the bindings' IL isn't ZeroCSharp.SDL3.dll"; return; fi
    if [ "$HOST_OS" = Windows ]; then
        out=$(SDL_VIDEO_DRIVER=dummy SDL_RENDER_DRIVER=software "$app/pub/App.exe" --frames 30 2>&1 | tr -d '\r')
        if [ "$out" != "30 frames, square at 330,220" ]; then fail "$name" "printed '$out'"; return; fi
    fi
    pass "$name"
}

# The SDL 3 bindings package with the system's SDL 3, where it's installed:
# a program using it builds, and runs a few frames (Linux: offscreen; macOS:
# a real window).
test_sdl3() {
    local name="sdl3" dir=$WORK/sdl3 app out
    can_build "$name" || return
    case "$HOST_OS" in
        Linux)  compgen -G '/usr/lib/*/libSDL3.so' > /dev/null || [ -f /usr/local/lib/libSDL3.so ] || [ -f /usr/lib/libSDL3.so ] \
                    || { skip "$name" "SDL 3 isn't installed (libsdl3-dev)"; return; } ;;
        Darwin) [ -f /opt/homebrew/lib/libSDL3.dylib ] || { skip "$name" "SDL 3 isn't installed (brew install sdl3)"; return; } ;;
        *)      skip "$name" "Windows uses the package's own SDL (sdl3_windows)"; return ;;
    esac
    if ! sdl3_package "$dir" "$WORK/sdl3-feed"; then fail "$name" "the bindings didn't pack"; return; fi
    app=$(fixture sdl3-app sdl3/App)
    cp "$ROOT/sdk/ZeroCSharp.Templates/content/zerosdl/Program.cs" "$app/"
    add_source "$app/nuget.config" sdl3 "$WORK/sdl3-feed"
    if ! run_in "$app" sdl3-app build; then fail "$name" "the program didn't build"; return; fi
    if ls "$app/bin/Debug/$TFM" | grep -qx SDL3.dll; then fail "$name" "the Windows DLL was copied for $HOST_OS"; return; fi
    if [ "$HOST_OS" = Linux ]; then
        out=$(SDL_VIDEO_DRIVER=offscreen "$app/bin/Debug/$TFM/App" --frames 30 2>&1)
    else
        out=$("$app/bin/Debug/$TFM/App" --frames 30 2>&1)
    fi
    if [ "$out" != "30 frames, square at 330,220" ]; then fail "$name" "printed '$out'"; return; fi
    pass "$name"
}

# Every host builds the library for all five targets. CI runs the results on
# their own systems with sdk/test/call-native-lib.sh (sdk.yml: mac-programs,
# windows-built-linux, macos-built), from the folders these are copied to.
test_native_library_cross() {
    local name="native library cross" dir t f
    can_build "$name" || return
    dir=$(fixture nativelib nativelib-cross)
    for t in linux-x64 linux-arm64 win-x64 win-arm64 osx-arm64; do
        if ! run_in "$dir" "nativelib-cross-$t" build -p:ZeroTarget=$t; then fail "$name" "the $t build failed"; return; fi
        case "$t" in
            linux-*)   f=$dir/bin/Debug/$TFM/$t/native/nativelib.so; is_elf_shared "$f" ;;
            win-*)     f=$dir/bin/Debug/$TFM/$t/native/nativelib.dll; is_pe_dll "$f" && is_pe_for "$f" "${t#win-}" ;;
            osx-arm64) f=$dir/bin/Debug/$TFM/$t/native/nativelib.dylib; is_macho_dylib "$f" ;;
        esac || { fail "$name" "$t's library isn't a $t shared library"; return; }
        case "$HOST_OS:$t" in
            Windows:linux-*)  mkdir -p "$WORK/windows-built/$t" && cp "$f" "$WORK/windows-built/$t/" ;;
            Darwin:linux-* | Darwin:win-*) mkdir -p "$WORK/macos-built/$t" && cp "$f" "$WORK/macos-built/$t/" ;;
            *:osx-arm64)      [ "$HOST_OS" != Darwin ] && mkdir -p "$WORK/mac-built/$HOST_RID" && cp "$f" "$WORK/mac-built/$HOST_RID/" ;;
        esac
    done
    pass "$name"
}

# A name with a space: the output, the soname (Linux) and the install name
# (macOS) carry it whole.
test_native_library_name_with_spaces() {
    local name="native library name with spaces" dir lib
    can_build "$name" || return
    dir=$(fixture nativelib nativelib-spacename)
    if ! run_in "$dir" nativelib-spacename build "-p:AssemblyName=My Lib"; then fail "$name" "dotnet build failed"; return; fi
    lib="$dir/bin/Debug/$TFM/native/My Lib$HOST_LIB_EXT"
    if [ ! -f "$lib" ]; then fail "$name" "no native/My Lib$HOST_LIB_EXT"; return; fi
    if ! call_native "$lib"; then fail "$name" "the .NET caller didn't get what it should"; return; fi
    pass "$name"
}

# References the native-library check must let through: one only for build
# order (ReferenceOutputAssembly=false), and one to a project that doesn't
# exist (MSBuild warns about that one; the check mustn't make it an error).
test_native_library_reference_kinds() {
    local name="native library reference kinds" dir
    can_build "$name" || return
    dir=$(fixture native nativelib-order/App)
    fixture nativelib nativelib-order/nativelib > /dev/null
    sed -i.bak 's|</Project>|  <ItemGroup><ProjectReference Include="../nativelib/nativelib.csproj" ReferenceOutputAssembly="false" /></ItemGroup>\n</Project>|' "$dir/native.csproj" && rm -f "$dir/native.csproj.bak"
    if ! run_in "$dir" nativelib-order build; then fail "$name" "a build-order reference to a native library was refused"; return; fi
    if [ ! -f "$WORK/nativelib-order/nativelib/bin/Debug/$TFM/native/nativelib$HOST_LIB_EXT" ]; then fail "$name" "the build-order reference didn't build the library"; return; fi
    dir=$(fixture native nativelib-missing)
    sed -i.bak 's|</Project>|  <ItemGroup><ProjectReference Include="../nowhere/nowhere.csproj" /></ItemGroup>\n</Project>|' "$dir/native.csproj" && rm -f "$dir/native.csproj.bak"
    if run_in "$dir" nativelib-missing build; then :; fi
    if grep -q "MSB3202" "$LOG"; then fail "$name" "a missing project reference became an error (MSB3202)"; return; fi
    pass "$name"
}

# The docs' recipe: an ordinary .NET program whose ProjectReference builds the
# library and copies it next to the program (Targets="ZeroNativeLibraryFiles"),
# and which compiles the bindings the library's build writes, from a clean
# folder; .NET then finds the library by name. Publish takes the library too.
test_native_library_app_recipe() {
    local name="native library app recipe" dir out
    can_build "$name" || return
    dir=$(fixture nativelib-app)
    fixture nativelib nativelib-app/MathLib > /dev/null
    mv "$dir/MathLib/nativelib.csproj" "$dir/MathLib/MathLib.csproj"
    if ! run_in "$dir/App" nativelib-app build; then fail "$name" "dotnet build failed"; return; fi
    out=$(dotnet "$dir/App/bin/Debug/net10.0/App.dll" 2>&1 | tr -d '\r')
    if [ "$out" != $'add 5\noffset 11,22' ]; then fail "$name" "printed: $out"; return; fi
    if ! run_in "$dir/App" nativelib-app-publish publish -o "$dir/out"; then fail "$name" "dotnet publish failed"; return; fi
    if [ ! -f "$dir/out/MathLib$HOST_LIB_EXT" ]; then fail "$name" "no MathLib$HOST_LIB_EXT in the publish folder"; return; fi
    out=$(dotnet "$dir/out/App.dll" 2>&1 | tr -d '\r')
    if [ "$out" != $'add 5\noffset 11,22' ]; then fail "$name" "published, printed: $out"; return; fi
    pass "$name"
}

# The recipe as Visual Studio builds it, simulated: it builds the solution's
# projects itself (here, the library first) and asks a reference only for
# GetTargetPath, given the solution's configuration. The library answers with
# its native file, which is copied next to the program.
test_native_library_visual_studio() {
    local name="native library visual studio" dir lib app out
    can_build "$name" || return
    dir=$(fixture nativelib-app nativelib-vs)
    fixture nativelib nativelib-vs/MathLib > /dev/null
    mv "$dir/MathLib/nativelib.csproj" "$dir/MathLib/MathLib.csproj"
    lib=$(native_path "$dir/MathLib/MathLib.csproj"); app=$(native_path "$dir/App/App.csproj")
    cat > "$WORK/nativelib-vs.rsp" <<EOF
-p:BuildingInsideVisualStudio=true
"-p:CurrentSolutionConfigurationContents=<SolutionConfiguration><ProjectConfiguration Project=\\"{11111111-1111-1111-1111-111111111111}\\" AbsolutePath=\\"$lib\\" BuildProjectInSolution=\\"True\\">Debug|AnyCPU</ProjectConfiguration><ProjectConfiguration Project=\\"{22222222-2222-2222-2222-222222222222}\\" AbsolutePath=\\"$app\\" BuildProjectInSolution=\\"True\\">Debug|AnyCPU</ProjectConfiguration></SolutionConfiguration>"
EOF
    if ! run_in "$dir/MathLib" nativelib-vs-lib build "@$(native_path "$WORK/nativelib-vs.rsp")"; then fail "$name" "the library's build failed"; return; fi
    if ! run_in "$dir/App" nativelib-vs-app build "@$(native_path "$WORK/nativelib-vs.rsp")"; then fail "$name" "the program's build failed"; return; fi
    if [ ! -f "$dir/App/bin/Debug/net10.0/MathLib$HOST_LIB_EXT" ]; then fail "$name" "MathLib$HOST_LIB_EXT wasn't copied to the program"; return; fi
    out=$(dotnet "$dir/App/bin/Debug/net10.0/App.dll" 2>&1 | tr -d '\r')
    if [ "$out" != $'add 5\noffset 11,22' ]; then fail "$name" "printed: $out"; return; fi
    pass "$name"
}

# The bindings (bin/interoplib.Interop.cs) for every kind of type they copy,
# called by a .NET program that treats warnings as errors, through
# [LibraryImport] and again through [DllImport]; an export they can't declare
# is left out with ZERO008. The file is rewritten only when it
# changes, and dotnet clean removes it.
test_native_library_bindings() {
    local name="native library bindings" dir bindings generated
    can_build "$name" || return
    dir=$(fixture interoplib-app native-bindings/interoplib-app)
    fixture interoplib native-bindings/interoplib > /dev/null
    bindings=$WORK/native-bindings/interoplib/bin/interoplib.Interop.cs
    if ! run_in "$dir" native-bindings build; then fail "$name" "dotnet build failed"; return; fi
    if ! grep -q "ZERO008.*calendar_year.*CalendarTime" "$LOG"; then fail "$name" "no ZERO008 for calendar_year"; return; fi
    if grep -q "calendar_year" "$bindings"; then fail "$name" "the bindings declare calendar_year"; return; fi
    dotnet "$dir/bin/Debug/net10.0/interoplib-app.dll" > "$WORK/native-bindings.out" 2>&1
    if ! same_output "$WORK/native-bindings.out" "$dir/expected.txt" "$WORK/native-bindings.diff"; then
        fail "$name" "$(cat "$WORK/native-bindings.diff")"; return
    fi
    # [LibraryImport]: its generator wrote a file with the calls.
    generated=$dir/obj/Debug/net10.0/generated/Microsoft.Interop.LibraryImportGenerator
    if ! grep -rqs "shape_move" "$generated"; then fail "$name" "the bindings didn't use [LibraryImport]"; return; fi
    # ZERO_INTEROP_DLLIMPORT turns them back to [DllImport].
    rm -rf "$generated"
    if ! run_in "$dir" native-bindings-dllimport build -p:InteropDllImport=true; then fail "$name" "the [DllImport] build failed"; return; fi
    if grep -rqs "shape_move" "$generated"; then fail "$name" "ZERO_INTEROP_DLLIMPORT still used [LibraryImport]"; return; fi
    dotnet "$dir/bin/Debug/net10.0/interoplib-app.dll" > "$WORK/native-bindings.out" 2>&1
    if ! same_output "$WORK/native-bindings.out" "$dir/expected.txt" "$WORK/native-bindings.diff"; then
        fail "$name" "[DllImport]: $(cat "$WORK/native-bindings.diff")"; return
    fi
    sleep 1; touch "$WORK/native-bindings.stamp" "$WORK/native-bindings/interoplib/Api.cs"
    if ! run_in "$WORK/native-bindings/interoplib" native-bindings-2 build; then fail "$name" "the second build failed"; return; fi
    if [ "$bindings" -nt "$WORK/native-bindings.stamp" ]; then fail "$name" "unchanged bindings were written again"; return; fi
    if ! run_in "$WORK/native-bindings/interoplib" native-bindings-clean clean || [ -e "$bindings" ] || [ -e "${bindings%.cs}.fs" ]; then
        fail "$name" "dotnet clean left the bindings"; return
    fi
    pass "$name"
}

# ---- F# ----------------------------------------------------------------------

# An .fsproj: unions, records, lists, closures across two files, an
# [<EntryPoint>] that gets the arguments and returns the exit code.
test_fsharp_program() {
    local name="F# program" dir exe out code
    can_build "$name" || return
    dir=$(fixture fsapp)
    if ! run_in "$dir" fsapp build; then fail "$name" "dotnet build failed"; return; fi
    # The IL refers to zerocore by its own name, not the host's System.Runtime
    # (what fsc picks when it isn't given zerocore as System.Runtime.dll).
    if LC_ALL=C tr '\0' '\n' < "$dir/bin/Debug/$TFM/fsapp.dll" | grep -qx 'System.Runtime'; then
        fail "$name" "the IL references System.Runtime"; return
    fi
    exe=$(exe "$dir/bin/Debug/$TFM/fsapp")
    if ! is_host_program "$exe"; then fail "$name" "no program for $HOST_RID at $exe"; return; fi
    out=$("$exe" a b | tr -d '\r'); code=$?
    if [ "$out" != "$FSAPP_OUTPUT" ]; then fail "$name" "printed: $out"; return; fi
    "$exe" > /dev/null; code=$?
    if [ "$code" != 7 ]; then fail "$name" "exit code $code, not 7"; return; fi
    pass "$name"
}

# Top-level code in the last file, no [<EntryPoint>]: fsc's main@, in a class
# C# can't name, is reached through [UnsafeAccessor]; dotnet run runs it.
test_fsharp_top_level() {
    local name="F# top-level program" dir out
    can_build "$name" || return
    dir=$(fixture fstoplevel)
    if ! run_in "$dir" fstoplevel run; then fail "$name" "dotnet run failed"; return; fi
    out=$(tr -d '\r' < "$LOG" | tail -1)
    if [ "$out" != "Hello, top-level F#!" ]; then fail "$name" "printed: $out"; return; fi
    pass "$name"
}

# printf, sprintf, ksprintf through an inline wrapper, interpolated strings,
# and up to ten arguments: the text .NET's printf gives (expected.txt), and
# eprintfn on standard error.
test_fsharp_printf() {
    local name="F# printf" dir exe
    can_build "$name" || return
    dir=$(fixture fsprintf)
    if ! run_in "$dir" fsprintf build; then fail "$name" "dotnet build failed"; return; fi
    exe=$(exe "$dir/bin/Debug/$TFM/fsprintf")
    "$exe" > "$WORK/fsprintf.out" 2> "$WORK/fsprintf.err"
    if ! same_output "$WORK/fsprintf.out" "$dir/expected.txt" "$WORK/fsprintf.diff"; then
        fail "$name" "printed: $(head -c 300 "$WORK/fsprintf.diff")"; return
    fi
    if [ "$(tr -d '\r' < "$WORK/fsprintf.err")" != "to standard error 1" ]; then fail "$name" "standard error: $(cat "$WORK/fsprintf.err")"; return; fi
    pass "$name"
}

# Sequence expressions, comprehensions, and the Seq, List, Array, Map, Set and
# String modules, against .NET's output; optimized (state machines for seq { })
# and not (Seq.delay, Seq.append and the others the compiler calls instead).
test_fsharp_collections() {
    local name="F# collections" dir exe opt
    can_build "$name" || return
    dir=$(fixture fscollections)
    for opt in true false; do
        rm -rf "$dir/bin" "$dir/obj"
        if ! run_in "$dir" fscollections build -p:Optimize=$opt; then fail "$name" "dotnet build failed (Optimize=$opt)"; return; fi
        exe=$(exe "$dir/bin/Debug/$TFM/fscollections")
        "$exe" > "$WORK/fscollections.out" 2>&1
        if ! same_output "$WORK/fscollections.out" "$dir/expected.txt" "$WORK/fscollections.diff"; then
            fail "$name" "printed (Optimize=$opt): $(head -c 300 "$WORK/fscollections.diff")"; return
        fi
    done
    pass "$name"
}

# Use the same program with the SDK FSharp.Core and zero's three assemblies.
test_fsharp_core_apis() {
    local name="F# collections, events, tasks and cancellation" dir program opt types
    can_build "$name" || return
    dir=$(fixture fscoreapis)
    for opt in true false; do
        if ! run_in "$dir" fscoreapis build -t:Rebuild -p:Optimize=$opt; then
            fail "$name" "build failed (Optimize=$opt)"; return
        fi
        program=$(exe "$dir/bin/Debug/$TFM/fscoreapis")
        if ! "$program" > "$WORK/fscoreapis.out" ||
           ! same_output "$WORK/fscoreapis.out" "$dir/expected.txt" "$WORK/fscoreapis.diff"; then
            fail "$name" "unexpected output or exit status (Optimize=$opt)"; return
        fi
    done
    if dotnet_target_usable; then
        for types in Zero Net; do
            if ! run_in "$dir" "fscoreapis-$types" build -p:ZeroTarget=dotnet -p:ZeroDotnetTypes=$types ||
               ! dotnet "$dir/bin/Debug/net11.0/fscoreapis.dll" > "$WORK/fscoreapis.out" ||
               ! same_output "$WORK/fscoreapis.out" "$dir/expected.txt" "$WORK/fscoreapis.diff"; then
                fail "$name" ".NET comparison failed ($types)"; return
            fi
        done
    fi
    pass "$name"
}

test_reflection() {
    local name="C# and F# reflection" dir project program
    can_build "$name" || return
    fixture reflectlib > /dev/null
    for project in csreflect fsreflect cscalls fscalls csruntime; do
        dir=$(fixture "$project")
        if ! run_in "$dir" "$project" build -c Release; then fail "$name" "$project build failed"; return; fi
        program=$(exe "$dir/bin/Release/$TFM/$project")
        if ! "$program" > "$WORK/$project.out" || ! grep -q 'reflection passed' "$WORK/$project.out"; then
            fail "$name" "$project failed its reflection checks"; return
        fi
        if dotnet_target_usable; then
            if ! run_in "$dir" "$project-dotnet" build -p:ZeroTarget=dotnet -p:ZeroDotnetTypes=Net -c Release ||
               ! dotnet "$dir/bin/Release/net11.0/$project.dll" > "$WORK/$project-dotnet.out" ||
               ! same_output "$WORK/$project.out" "$WORK/$project-dotnet.out" "$WORK/$project.diff"; then
                fail "$name" "$project disagrees with .NET 11"; return
            fi
        fi
    done
    if ! run_in "$WORK/csreflect" reflect-uefi build -p:Case=CHECK_UEFI -p:ZeroTarget=uefi-x64 ||
       ! is_efi_app "$WORK/csreflect/bin/Debug/$TFM/uefi-x64/csreflect.efi" x64; then
        fail "$name" "UEFI reflection build failed"; return
    fi
    dir=$WORK/csruntime
    if run_in "$dir" reflect-unknown build -p:Case=UNRESOLVED || ! grep -q 'ZERO034.*ReflectAttribute' "$LOG"; then
        fail "$name" "expected ZERO034 for unresolved runtime queries"; return
    fi
    if ! run_in "$dir" reflect-errors build -c Release -p:Case=ERRORS ||
       ! "$(exe "$dir/bin/Release/$TFM/csruntime")"; then
        fail "$name" "runtime argument and type checks failed"; return
    fi
    if ! run_in "$dir" reflect-full build -c Release -p:Case=FULL -p:ZeroReflection=Full ||
       ! "$(exe "$dir/bin/Release/$TFM/csruntime")"; then
        fail "$name" "Full mode failed"; return
    fi
    if run_in "$WORK/csreflect" reflect-open build -p:Case=OPEN || ! grep -q 'ZERO034.*closed type' "$LOG"; then
        fail "$name" "expected ZERO034 for an open type"; return
    fi
    if run_in "$WORK/csreflect" reflect-span build -p:Case=SPAN || ! grep -q 'ZERO034.*cannot return' "$LOG"; then
        fail "$name" "expected ZERO034 for a byref-like value"; return
    fi
    pass "$name"
}

# Shapes (lib/Shapes.cs) in a C# SDK project: the SDK carries the [Shape]
# generator (sdk/ZeroCSharp.Shapes) and runs it. SPIKE (branch type-shapes-spike).
test_csharp_shapes() {
    local name="C# shapes" dir exe
    can_build "$name" || return
    dir=$(fixture csshapes)
    if ! run_in "$dir" csshapes build; then fail "$name" "dotnet build failed"; return; fi
    exe=$(exe "$dir/bin/Debug/$TFM/csshapes")
    "$exe" > "$WORK/csshapes.out" 2>&1
    if ! same_output "$WORK/csshapes.out" "$dir/expected.txt" "$WORK/csshapes.diff"; then
        fail "$name" "printed: $(head -c 300 "$WORK/csshapes.diff")"; return
    fi
    pass "$name"
}

# The native SDK runs the generator against a referenced zerocore and
# checks temporary scopes. Direct bflat builds see the source files instead.
bcl_sample() {
    local sample=$1 name=$2 dir exe
    can_build "$name" || return
    dir=$(fixture bclsample "$sample")
    cp "$ROOT/samples/$sample.cs" "$dir/Program.cs"
    if ! run_in "$dir" "$sample" build; then fail "$name" "dotnet build failed"; return; fi
    exe=$(exe "$dir/bin/Debug/$TFM/bclsample")
    if ! "$exe" > "$WORK/$sample.out" 2>&1 ||
       ! same_output "$WORK/$sample.out" "$ROOT/tests/expected/$sample.txt" "$WORK/$sample.diff"; then
        fail "$name" "unexpected output or exit status"; return
    fi
    pass "$name"
}
test_enum_events() {
    local name="a file-local enum beside one of the same name" dir
    bcl_sample EnumEvents "C# enum names and multicast delegates"
    can_build "$name" || return
    # Only Program.cs's Kind can have a table. A.cs comes first and must not
    # take its place.
    dir=$(fixture bclsample enumtwins)
    rm -f "$dir"/*.cs
    echo 'file enum Kind { A = 1 } static class A { internal static string Text() => $"{Kind.A}"; }' > "$dir/A.cs"
    echo 'System.Console.WriteLine($"{A.Text()} {Kind.B}"); enum Kind { B = 1 }' > "$dir/Program.cs"
    # A union's own text shows no case, so a hidden one is no reason to warn.
    echo 'file enum Case { C = 1 } file union Either(Case, int); file static class U { static string Text(Either e) => $"{e}"; }' > "$dir/U.cs"
    if ! run_in "$dir" enumtwins build -t:Rebuild; then fail "$name" "build failed"; return; fi
    if ! grep -q 'A.cs.*ZERO038' "$LOG"; then fail "$name" "no ZERO038 for the file-local enum"; return; fi
    if grep -q 'U.cs.*ZERO038' "$LOG"; then fail "$name" "ZERO038 for a union that prints no case"; return; fi
    if [ "$("$(exe "$dir/bin/Debug/$TFM/bclsample")" | tr -d "\r")" != "1 B" ]; then
        fail "$name" "expected 1 B"; return
    fi
    pass "$name"
}
# The F# compiler emits different IL with optimizations on. Test both
# forms and the separate assembly rewrite used by ZeroReflection.
test_fsharp_enum_events() {
    local name="F# enum names and multicast delegates" dir program mode
    can_build "$name" || return
    dir=$(fixture fsenumevents)
    for mode in Optimize=false Optimize=true ZeroReflection=Automatic; do
        if ! run_in "$dir" fsenumevents build -t:Rebuild "-p:$mode"; then
            fail "$name" "build failed ($mode)"; return
        fi
        program=$(exe "$dir/bin/Debug/$TFM/fsenumevents")
        if ! "$program" > "$WORK/fsenumevents.out" ||
           ! same_output "$WORK/fsenumevents.out" "$ROOT/tests/expected/EnumEvents.txt" "$WORK/fsenumevents.diff"; then
            fail "$name" "unexpected output or exit status ($mode)"; return
        fi
    done
    if dotnet_target_usable; then
        if ! run_in "$dir" fsenumevents-dotnet build -p:ZeroTarget=dotnet ||
           ! dotnet "$dir/bin/Debug/net11.0/fsenumevents.dll" > "$WORK/fsenumevents.out" ||
           ! same_output "$WORK/fsenumevents.out" "$ROOT/tests/expected/EnumEvents.txt" "$WORK/fsenumevents.diff"; then
            fail "$name" ".NET comparison failed"; return
        fi
    fi
    # Nothing here calls ToString: the box is the only sign that names are needed.
    printf '%s\n' 'type Job = | Paint = 1' '[<EntryPoint>]' 'let main _ =' \
        '    System.Console.WriteLine("{0}", Job.Paint)' '    0' > "$dir/Program.fs"
    if ! run_in "$dir" fsenumevents-format build -t:Rebuild || [ "$("$program" | tr -d '\r')" != Paint ]; then
        fail "$name" "a boxed enum printed its number"; return
    fi
    printf '%s\n' 'type Job = | Paint = 1' '[<EntryPoint>]' 'let main _ =' \
        '    System.Console.WriteLine(box (System.Nullable Job.Paint))' '    0' > "$dir/Program.fs"
    if ! run_in "$dir" fsenumevents-nullable build -t:Rebuild || [ "$("$program" | tr -d '\r')" != Paint ]; then
        fail "$name" "a boxed nullable enum printed its number"; return
    fi
    # Only the caller of generic code knows the enum.
    printf '%s\n' 'open System' 'open System.Runtime.CompilerServices' 'type Job = | Paint = 1' \
        '[<MethodImpl(MethodImplOptions.NoInlining)>]' "let show (job: Nullable<'T>) = String.Format(\"{0}\", job)" \
        '[<MethodImpl(MethodImplOptions.NoInlining)>]' "let outer (job: 'T) = show (Nullable job)" \
        '[<EntryPoint>]' 'let main _ =' '    Console.WriteLine(outer Job.Paint)' '    0' > "$dir/Program.fs"
    if ! run_in "$dir" fsenumevents-generic build -t:Rebuild || [ "$("$program" | tr -d '\r')" != Paint ]; then
        fail "$name" "a nullable enum in generic code printed its number"; return
    fi
    pass "$name"
}
test_versions() { bcl_sample Versions "Version parsing and formatting"; }
test_wide_integers() { bcl_sample WideIntegers "128-bit integer arithmetic"; }
test_ordered_collections() { bcl_sample OrderedCollections "Ordered collections and priority queues"; }
test_large_integers() { bcl_sample LargeIntegers "BigInteger arithmetic and arena rounds"; }
test_fsharp_bigint() {
    local name="F# bigint literals, arithmetic and byte arrays" dir program opt
    can_build "$name" || return
    dir=$(fixture fsbigint)
    for opt in true false; do
        if ! run_in "$dir" fsbigint build -t:Rebuild -p:Optimize=$opt; then
            fail "$name" "build failed (Optimize=$opt)"; return
        fi
        program=$(exe "$dir/bin/Debug/$TFM/fsbigint")
        if ! "$program" > "$WORK/fsbigint.out" ||
           ! same_output "$WORK/fsbigint.out" "$ROOT/tests/expected/LargeIntegers.txt" "$WORK/fsbigint.diff"; then
            fail "$name" "unexpected output or exit status (Optimize=$opt)"; return
        fi
    done
    if dotnet_target_usable; then
        if ! run_in "$dir" fsbigint-dotnet build -p:ZeroTarget=dotnet ||
           ! dotnet "$dir/bin/Debug/net11.0/fsbigint.dll" > "$WORK/fsbigint.out" ||
           ! same_output "$WORK/fsbigint.out" "$ROOT/tests/expected/LargeIntegers.txt" "$WORK/fsbigint.diff"; then
            fail "$name" ".NET comparison failed"; return
        fi
    fi
    pass "$name"
}
test_numeric_formatting() { bcl_sample NumericFormatting "Generic numeric formatting and magnitudes"; }
test_numeric_parsing() { bcl_sample NumericParsing "Generic numeric parsing and user-defined conversions"; }
test_binary_data() { bcl_sample BinaryData "Binary character reads and incremental text"; }
test_checked_numbers() { bcl_sample CheckedNumbers "Checked generic arithmetic"; }
test_immutable_updates() { bcl_sample ImmutableUpdates "Atomic immutable updates"; }
test_immutable_sorted_collections() { bcl_sample ImmutableSortedCollections "Immutable sorted collections"; }
test_immutable_sequences() { bcl_sample ImmutableSequences "Immutable lists, queues and stacks"; }
test_immutable_collections() { bcl_sample ImmutableCollections "Immutable collections"; }
test_frozen_collections() { bcl_sample FrozenCollections "Frozen dictionaries and sets"; }
test_alternate_lookups() { bcl_sample AlternateLookups "Alternate keys and span lookups"; }
test_concurrent_collections() { bcl_sample ConcurrentCollections "Concurrent collections and atomic batches"; }
test_generic_numbers() { bcl_sample GenericNumbers "Generic math conversions"; }
test_network_uris() { bcl_sample NetworkUris "Network URIs"; }

# Shapes (lib/Shapes.cs) from F#: hand-written shapes of a record, a union
# and a list, through lib's struct visitors, which zero mode resolves only if
# fsc calls them constrained (no generic virtual methods); both ways fsc
# optimizes, then on the C64. SPIKE (branch type-shapes-spike).
test_fsharp_shapes() {
    local name="F# shapes" dir exe opt prg
    can_build "$name" || return
    dir=$(fixture fsshapes)
    for opt in true false; do
        rm -rf "$dir/bin" "$dir/obj"
        if ! run_in "$dir" fsshapes build -p:Optimize=$opt; then fail "$name" "dotnet build failed (Optimize=$opt)"; return; fi
        exe=$(exe "$dir/bin/Debug/$TFM/fsshapes")
        "$exe" > "$WORK/fsshapes.out" 2>&1
        if ! same_output "$WORK/fsshapes.out" "$dir/expected.txt" "$WORK/fsshapes.diff"; then
            fail "$name" "printed (Optimize=$opt): $(head -c 300 "$WORK/fsshapes.diff")"; return
        fi
    done
    if ! c64_usable; then pass "$name (native only: this host doesn't build for the C64)"; return; fi
    if ! run_in "$dir" fsshapes-c64 build -p:ZeroTarget=c64; then fail "$name" "the C64 build failed"; return; fi
    prg=$dir/bin/Debug/$TFM/c64/fsshapes.prg
    echo "     (C64: $(wc -c < "$prg" | tr -d ' ') bytes)"
    if ! bash -c 'source ./env.sh && find_c64_emulator > /dev/null' 2> /dev/null; then
        echo "     (no VICE: built, not run)"
        pass "$name"
        return
    fi
    mkdir -p bin/c64
    cp "$prg" bin/c64/FsShapes.prg
    cp "$prg.elf" bin/c64/FsShapes.prg.elf
    LOG=$WORK/fsshapes-c64.log
    if ! c64/run.sh FsShapes > "$WORK/fsshapes-c64.out" 2> "$LOG"; then
        fail "$name" "the C64 program failed: $(tr '\n' ' ' < "$WORK/fsshapes-c64.out")"; return
    fi
    if ! same_output "$WORK/fsshapes-c64.out" "$dir/expected.txt" "$WORK/fsshapes.diff"; then
        fail "$name" "printed on the C64: $(cat "$WORK/fsshapes.diff")"; return
    fi
    pass "$name"
}

# Marked file followed by ordinary F#. Only the quoted bindings run on the
# build host. Splicing, local scope and host failures all go through the SDK.
test_fsharp_quotations() {
    local name="F# compile-time quotations" dir exe gen stamp bad
    can_build "$name" || return
    dir=$(fixture fsquotations "fs quotations")
    if ! run_in "$dir" quotes build -c Release; then fail "$name" "native build failed"; return; fi
    exe=$(exe "$dir/bin/Release/$TFM/fsquotations")
    if ! "$exe" > "$WORK/quotes.out" || ! same_output "$WORK/quotes.out" "$dir/expected.txt" "$WORK/quotes.diff"; then
        fail "$name" "wrong native result"; return
    fi
    gen=$(find "$dir/obj/Release/$TFM/zero-quotations" -name Kernel.fs)
    if [ ! -s "$gen" ]; then fail "$name" "no generated source"; return; fi
    stamp=$(stat -c %Y "$gen" 2>/dev/null || stat -f %m "$gen")
    sleep 1
    if ! run_in "$dir" quotes-again build -c Release ||
       [ "$stamp" != "$(stat -c %Y "$gen" 2>/dev/null || stat -f %m "$gen")" ]; then
        fail "$name" "an unchanged build regenerated the file"; return
    fi
    if dotnet_target_usable; then
        if ! run_in "$dir" quotes-net build -c Release -p:ZeroTarget=dotnet ||
           ! dotnet "$dir/bin/Release/net11.0/fsquotations.dll" > "$WORK/quotes-net.out" ||
           ! same_output "$WORK/quotes-net.out" "$dir/expected.txt" "$WORK/quotes-net.diff"; then
            fail "$name" ".NET build or output"; return
        fi
    fi
    sed 's/repeat 5)/repeat 4)/' "$ROOT/sdk/test/fixtures/fsquotations/Kernel.fs" > "$dir/Kernel.fs"
    if ! run_in "$dir" quotes-changed build -c Release || ! "$exe" > "$WORK/quotes-changed.out" ||
       ! grep -q 'five 121' "$WORK/quotes-changed.out"; then
        fail "$name" "editing a quotation did not update the result"; return
    fi
    # A marked file is the only place build-time evaluation is enabled.
    # Unmarked source is handed straight to fsc.
    sed -i.bak 's/ ZeroQuotations="true"//' "$dir/fsquotations.fsproj"
    if run_in "$dir" quotes-opt-out build -c Release -t:Rebuild || ! grep -q 'FS0039.*ZeroQuotation' "$LOG"; then
        fail "$name" "unexpected processing of unmarked source"; return
    fi
    mv "$dir/fsquotations.fsproj.bak" "$dir/fsquotations.fsproj"
    # Checked addition must never become unchecked addition. A misspelled
    # host name, an untyped quotation and a target capture must also fail.
    for bad in '<@ fun x -> Checked.(+) x 1 @>' '<@@ 1 @@>' '<@ missing @>' '<@ targetOnly @>' '<@ 1 / 2 @>'; do
        printf 'module Kernel\nlet targetOnly = 1\nlet bad = ZeroQuotation.compile %s\n' "$bad" > "$dir/Kernel.fs"
        if run_in "$dir" quotes-invalid build -c Release ||
           ! grep -Eq 'Kernel.fs\(3,[0-9]+\): error ZERO044:' "$LOG"; then
            fail "$name" "missing source diagnostic for $bad"; return
        fi
    done
    # Reading a marked binding must not leave FSI's implicit 'it' behind.
    cat > "$dir/Kernel.fs" <<'EOF'
module Kernel
let previous = ZeroQuotation.compile <@ 456 @>
let it = 123
let bad = ZeroQuotation.compile <@ %it + 1 @>
EOF
    if run_in "$dir" quotes-capture build -c Release ||
       ! grep -Eq "Kernel.fs\(4,[0-9]+\): error ZERO044: .*'it'" "$LOG"; then
        fail "$name" "a target binding captured the previous quotation"; return
    fi
    for bad in 'F x' '(x, y)'; do
        printf 'module Kernel\nlet %s = ZeroQuotation.compile <@ 1 @>\n' "$bad" > "$dir/Kernel.fs"
        if run_in "$dir" quotes-pattern build -c Release || ! grep -q 'ZERO044: Use a module binding' "$LOG"; then
            fail "$name" "accepted a parameter or destructuring pattern: $bad"; return
        fi
    done
    # fsc must still see the type constraint around the marker.
    echo 'module Kernel
let bad = (ZeroQuotation.compile <@ 123 @> : bool)' > "$dir/Kernel.fs"
    if run_in "$dir" quotes-type build -c Release || ! grep -q 'error FS0001' "$LOG"; then
        fail "$name" "target type constraint lost"; return
    fi
    cp "$ROOT/sdk/test/fixtures/fsquotations/Kernel.fs" "$dir/Kernel.fs"
    # The last file in an executable can omit its module declaration.
    # Two marked files retain their own scope and project order.
    dir=$(fixture fsquotations fsquotations-top)
    sed -i.bak 's/Include="Program.fs"/Include="Program.fs" ZeroQuotations="true"/' "$dir/fsquotations.fsproj"
    cat > "$dir/Program.fs" <<'EOF'
let compiled =
    ZeroQuotation.compile (
#if COMPILED
        <@ 1 @>
#else
        <@ 100 @>
#endif
    )
let it : int =
    ZeroQuotation.compile (
#if INTERACTIVE
        <@ 200 @>
#else
        <@ %compiled @>
#endif
    )
let delta =
    ZeroQuotation.compile
#if CHOICE
        <@ 2 @>
#else
        <@ 3 @>
#endif
let F = ZeroQuotation.compile <@ fun x -> x + %it @>
#if CHOICE
let step : int -> int = ZeroQuotation.compile <@ fun x -> (%F) x @>
#else
let step = (ZeroQuotation.compile <@ fun x -> x - %it @> : int -> int)
#endif
Out.Line("result ", int64 (step (Kernel.run 1) + delta))
EOF
    if ! run_in "$dir" quotes-top build -c Release ||
       [ "$("$(exe "$dir/bin/Release/$TFM/fsquotations")" | tr -d '\r')" != "result 42" ]; then
        fail "$name" "top-level program with two marked files"; return
    fi
    # Only OtherFlags changes between builds. Both passes must switch branches.
    exe=$(exe "$dir/bin/Release/$TFM/fsquotations")
    if ! run_in "$dir" quotes-define build -c Release -p:OtherFlags=--define:CHOICE ||
       [ "$("$exe" | tr -d '\r')" != "result 43" ] ||
       ! run_in "$dir" quotes-undefine build -c Release -p:OtherFlags=-d:OTHER ||
       [ "$("$exe" | tr -d '\r')" != "result 42" ]; then
        fail "$name" "changing compiler definitions did not select the correct quotation"; return
    fi
    pass "$name"
}

test_fsharp_quotations_c64() {
    local name="F# quotations on the C64" dir prg symbols
    if ! c64_usable; then skip "$name" "this host doesn't build for the C64"; return; fi
    dir=$(fixture fsquotations fsquotations-c64)
    prg=$dir/bin/Release/$TFM/c64/fsquotations.prg
    if ! run_in "$dir" quotes-hand build -c Release -p:ZeroTarget=c64 -p:Handwritten=true ||
       ! cp "$prg" "$WORK/quotes-hand.prg" ||
       ! run_in "$dir" quotes-c64 build -c Release -t:Rebuild -p:ZeroTarget=c64; then
        fail "$name" "C64 build failed"; return
    fi
    echo "     C64: handwritten $(wc -c < "$WORK/quotes-hand.prg") bytes, quoted $(wc -c < "$prg") bytes"
    if [ "$(wc -c < "$prg")" -gt "$(wc -c < "$WORK/quotes-hand.prg")" ]; then
        fail "$name" "the quoted program grew"; return
    fi
    symbols=$(dotnet "${NUGET_PACKAGES:-$HOME/.nuget/packages}/zerocsharp.sdk/$VERSION_FOLDER/payload/tools/zero-bitcode/zero-bitcode.dll" tools llvm-mos)/bin/llvm-nm
    symbols=$(exe "$symbols")
    if ! "$symbols" "$prg.elf" | grep -q 'Kernel__run'; then fail "$name" "kernel folded away"; return; fi
    if bash -c 'source ./env.sh && find_c64_emulator > /dev/null' 2>/dev/null; then
        mkdir -p bin/c64
        cp "$prg" bin/c64/FsQuotations.prg
        cp "$prg.elf" bin/c64/FsQuotations.prg.elf
        LOG=$WORK/quotes-vice.log
        if ! c64/run.sh FsQuotations > "$WORK/quotes-vice.out" 2> "$LOG" ||
           ! same_output "$WORK/quotes-vice.out" "$dir/expected.txt" "$WORK/quotes-vice.diff"; then
            fail "$name" "VICE run or output"; return
        fi
    else
        echo "     (no VICE: built, not run)"
    fi
    pass "$name"
}

# F# shapes written by zero-fsshapes (sdk/ZeroCSharp.FSharpShapes) for the
# [<Shape>] types of Types.fs: records, unions that reach themselves, enums,
# lists, options, arrays, tuples. Both ways fsc optimizes, on the C64 where
# this host builds for it, and on .NET with the same output.
test_fsharp_generated_shapes() {
    local name="F# generated shapes" dir exe opt prg
    can_build "$name" || return
    dir=$(fixture fsshapesgen)
    for opt in true false; do
        rm -rf "$dir/bin" "$dir/obj"
        if ! run_in "$dir" fsshapesgen build -p:Optimize=$opt; then fail "$name" "dotnet build failed (Optimize=$opt)"; return; fi
        exe=$(exe "$dir/bin/Debug/$TFM/fsshapesgen")
        "$exe" > "$WORK/fsshapesgen.out" 2>&1
        if ! same_output "$WORK/fsshapesgen.out" "$dir/expected.txt" "$WORK/fsshapesgen.diff"; then
            fail "$name" "printed (Optimize=$opt): $(head -c 600 "$WORK/fsshapesgen.diff")"; return
        fi
    done
    # A second build with nothing changed writes nothing: fsc has no reason to run.
    # GNU stat first: its -f is file-system status, which prints free-block
    # counts that change between builds; BSD stat refuses -c and prints nothing.
    local gen="$dir/obj/Debug/$TFM/zero-shapes/Shapes.g.fs" stamp
    stamp=$(stat -c %Y "$gen" 2>/dev/null || stat -f %m "$gen")
    if [ -z "$stamp" ]; then fail "$name" "no obj/Debug/$TFM/zero-shapes/Shapes.g.fs"; return; fi
    sleep 1
    if ! run_in "$dir" fsshapesgen-again build -p:Optimize=false; then fail "$name" "the second build failed"; return; fi
    if [ "$stamp" != "$(stat -c %Y "$gen" 2>/dev/null || stat -f %m "$gen")" ]; then
        fail "$name" "a build with nothing changed wrote Shapes.g.fs again"; return
    fi
    # A shape used in the file that declares its type: F# reads files in
    # order and Shapes.g.fs comes after it, so the tool says where to move it.
    cp "$dir/Types.fs" "$WORK/fsshapesgen-Types.fs"
    printf '\nlet early = DrawingShape { Title = ""; Layers = [] }\n' >> "$dir/Types.fs"
    if run_in "$dir" fsshapesgen-early build; then
        cp "$WORK/fsshapesgen-Types.fs" "$dir/Types.fs"
        fail "$name" "a shape used before Shapes.g.fs built"; return
    fi
    cp "$WORK/fsshapesgen-Types.fs" "$dir/Types.fs"
    if ! grep -q "error ZERO027: DrawingShape is generated after Types.fs" "$LOG"; then
        fail "$name" "no ZERO027 for a shape used before Shapes.g.fs: $(grep -m3 error "$LOG")"; return
    fi
    # [<Shape>] spelled another way still runs the tool (the SDK only runs
    # it for files whose attributes name Shape).
    sed 's/\[<Shape>\]/[< TypeShapes.Shape >]/' "$WORK/fsshapesgen-Types.fs" > "$dir/Types.fs"
    if ! run_in "$dir" fsshapesgen-spelled build; then
        cp "$WORK/fsshapesgen-Types.fs" "$dir/Types.fs"
        fail "$name" "[< TypeShapes.Shape >] didn't build: $(grep -m3 error "$LOG")"; return
    fi
    cp "$WORK/fsshapesgen-Types.fs" "$dir/Types.fs"
    if dotnet_target_usable; then
        if ! run_in "$dir" fsshapesgen-dotnet build -p:ZeroTarget=dotnet; then fail "$name" "the build for .NET failed"; return; fi
        LOG=$WORK/fsshapesgen-dotnet.txt
        if ! (cd "$dir" && run_limited 60 "$LOG" dotnet bin/Debug/net11.0/fsshapesgen.dll); then fail "$name" "the .NET program failed"; return; fi
        if ! same_output "$LOG" "$dir/expected.txt" "$WORK/fsshapesgen.diff"; then
            fail "$name" "on .NET it printed: $(head -c 600 "$WORK/fsshapesgen.diff")"; return
        fi
    fi
    if ! c64_usable; then pass "$name (native and .NET: this host doesn't build for the C64)"; return; fi
    if ! run_in "$dir" fsshapesgen-c64 build -p:ZeroTarget=c64; then fail "$name" "the C64 build failed"; return; fi
    prg=$dir/bin/Debug/$TFM/c64/fsshapesgen.prg
    echo "     (C64: $(wc -c < "$prg" | tr -d ' ') bytes)"
    if ! bash -c 'source ./env.sh && find_c64_emulator > /dev/null' 2> /dev/null; then
        echo "     (no VICE: built, not run)"
        pass "$name"
        return
    fi
    mkdir -p bin/c64
    cp "$prg" bin/c64/FsShapesGen.prg
    cp "$prg.elf" bin/c64/FsShapesGen.prg.elf
    LOG=$WORK/fsshapesgen-c64.log
    if ! c64/run.sh FsShapesGen > "$WORK/fsshapesgen-c64.out" 2> "$LOG"; then
        fail "$name" "the C64 program failed: $(tr '\n' ' ' < "$WORK/fsshapesgen-c64.out")"; return
    fi
    if ! same_output "$WORK/fsshapesgen-c64.out" "$dir/expected-c64.txt" "$WORK/fsshapesgen.diff"; then
        fail "$name" "printed on the C64: $(cat "$WORK/fsshapesgen.diff")"; return
    fi
    pass "$name"
}

# Thoth.Json (fsharp/thoth/): decoders, encoders, codecs and their error
# messages, against .NET's output with the Thoth.Json packages; both ways fsc
# optimizes.
test_fsharp_thoth() {
    local name="F# Thoth.Json" dir exe opt
    can_build "$name" || return
    dir=$(fixture fsthoth)
    for opt in true false; do
        rm -rf "$dir/bin" "$dir/obj"
        if ! run_in "$dir" fsthoth build -p:Optimize=$opt; then fail "$name" "dotnet build failed (Optimize=$opt)"; return; fi
        exe=$(exe "$dir/bin/Debug/$TFM/fsthoth")
        "$exe" > "$WORK/fsthoth.out" 2>&1
        if ! same_output "$WORK/fsthoth.out" "$dir/expected.txt" "$WORK/fsthoth.diff"; then
            fail "$name" "printed (Optimize=$opt): $(head -c 600 "$WORK/fsthoth.diff")"; return
        fi
    done
    pass "$name"
}

# The same Thoth.Json program on a microcontroller: F# through the bitcode
# route to the Pico 2, run in QEMU, printing what .NET prints.
test_fsharp_thoth_pico2() {
    local name="F# Thoth.Json on the Pico 2" dir
    can_build "$name" || return
    if [ "$HOST_RID" = osx-arm64 ] && ! docker info > /dev/null 2>&1; then
        skip "$name" "on a Mac the microcontrollers need Docker, which isn't running"; return
    fi
    dir=$(fixture fsthoth fsthoth-pico2)
    if ! run_in "$dir" fsthoth-pico2 build -p:ZeroTarget=pico2; then fail "$name" "the pico2 build failed"; return; fi
    if [ ! -s "$dir/bin/Debug/$TFM/pico2/fsthoth.uf2" ]; then fail "$name" "no pico2/fsthoth.uf2"; return; fi
    if ! command -v qemu-system-arm > /dev/null 2>&1; then
        echo "     (no qemu-system-arm: built, not run)"; pass "$name"; return
    fi
    if ! run_in "$dir" fsthoth-pico2-run run --no-build -p:ZeroTarget=pico2 < /dev/null; then fail "$name" "dotnet run in QEMU failed"; return; fi
    if ! same_output "$LOG" "$dir/expected.txt" "$WORK/fsthoth-pico2.diff"; then
        fail "$name" "printed: $(head -c 600 "$WORK/fsthoth-pico2.diff")"; return
    fi
    pass "$name"
}

# Computation expressions with the program's own builders (let!, and!,
# for, while, use, try/finally, custom operations) and lazy values, against
# .NET's output; both ways fsc optimizes.
test_fsharp_builders() {
    local name="F# builders and lazy" dir exe opt
    can_build "$name" || return
    dir=$(fixture fsbuilders)
    for opt in true false; do
        rm -rf "$dir/bin" "$dir/obj"
        if ! run_in "$dir" fsbuilders build -p:Optimize=$opt; then fail "$name" "dotnet build failed (Optimize=$opt)"; return; fi
        exe=$(exe "$dir/bin/Debug/$TFM/fsbuilders")
        "$exe" > "$WORK/fsbuilders.out" 2>&1
        if ! same_output "$WORK/fsbuilders.out" "$dir/expected.txt" "$WORK/fsbuilders.diff"; then
            fail "$name" "printed (Optimize=$opt): $(head -c 300 "$WORK/fsbuilders.diff")"; return
        fi
    done
    pass "$name"
}

# task { }, async { } and MailboxProcessor (fsharp/control/Control.fs),
# against .NET's output; both ways fsc optimizes.
test_fsharp_async() {
    local name="F# async, task and MailboxProcessor" dir exe opt
    can_build "$name" || return
    dir=$(fixture fsasync)
    for opt in true false; do
        rm -rf "$dir/bin" "$dir/obj"
        if ! run_in "$dir" fsasync build -p:Optimize=$opt; then fail "$name" "dotnet build failed (Optimize=$opt)"; return; fi
        exe=$(exe "$dir/bin/Debug/$TFM/fsasync")
        "$exe" > "$WORK/fsasync.out" 2>&1
        if ! same_output "$WORK/fsasync.out" "$dir/expected.txt" "$WORK/fsasync.diff"; then
            fail "$name" "printed (Optimize=$opt): $(head -c 300 "$WORK/fsasync.diff")"; return
        fi
    done
    pass "$name"
}

# Arena.DebugChecks with agents: a message made inside an arena scope and
# still queued when it ends stops the program; one taken before is fine.
test_fsharp_arena_post() {
    local name="F# message left queued from an arena scope" dir exe opt
    can_build "$name" || return
    dir=$(fixture fsarenapost)
    for opt in true false; do
        rm -rf "$dir/bin" "$dir/obj"
        if ! run_in "$dir" fsarenapost build -p:Optimize=$opt; then fail "$name" "dotnet build failed (Optimize=$opt)"; return; fi
        exe=$(exe "$dir/bin/Debug/$TFM/fsarenapost")
        if "$exe" > "$WORK/fsarenapost.out" 2>&1; then fail "$name" "the program didn't stop (Optimize=$opt)"; return; fi
        if ! grep -q 'taken inside: 1' "$WORK/fsarenapost.out" \
            || ! grep -q "still in an agent's queue as the scope ends" "$WORK/fsarenapost.out" \
            || grep -q 'not here' "$WORK/fsarenapost.out"; then
            fail "$name" "printed (Optimize=$opt): $(head -c 300 "$WORK/fsarenapost.out")"; return
        fi
    done
    pass "$name"
}

# Catch.result and Catch.Run: a raise comes back, a file opened with use is
# closed after it; optimized and not.
test_fsharp_catch() {
    local name="F# Catch" dir exe opt
    can_build "$name" || return
    dir=$(fixture fscatch)
    for opt in true false; do
        rm -rf "$dir/bin" "$dir/obj"
        if ! run_in "$dir" fscatch build -p:Optimize=$opt; then fail "$name" "dotnet build failed (Optimize=$opt)"; return; fi
        exe=$(exe "$dir/bin/Debug/$TFM/fscatch")
        (cd "$WORK" && "$exe") > "$WORK/fscatch.out" 2>&1
        if ! same_output "$WORK/fscatch.out" "$dir/expected.txt" "$WORK/fscatch.diff"; then
            fail "$name" "printed (Optimize=$opt): $(head -c 300 "$WORK/fscatch.diff")"; return
        fi
    done
    pass "$name"
}

# decimal (zerocore's, against .NET's results) and the math functions.
test_fsharp_decimal() {
    local name="F# decimal" dir exe
    can_build "$name" || return
    dir=$(fixture fsdecimal)
    if ! run_in "$dir" fsdecimal build; then fail "$name" "dotnet build failed"; return; fi
    exe=$(exe "$dir/bin/Debug/$TFM/fsdecimal")
    "$exe" > "$WORK/fsdecimal.out" 2>&1
    if ! same_output "$WORK/fsdecimal.out" "$dir/expected.txt" "$WORK/fsdecimal.diff"; then
        fail "$name" "printed: $(head -c 300 "$WORK/fsdecimal.diff")"; return
    fi
    pass "$name"
}

test_temporary_friend() {
    local name="temporary check preserves friend access" dir
    can_build "$name" || return
    dir=$(app_with_lib temporary-friend)
    # Roslyn and bflat use App. On macOS bflat emits an object first
    # and names the assembly after that object.
    cat > "$dir/Geometry/Friend.cs" <<'CS'
using System.Runtime.CompilerServices;
[assembly: InternalsVisibleTo("App")]
[assembly: InternalsVisibleTo("zero-native.osx-arm64")]
public static class Friend { internal static int Count() => 42; }
CS
    echo 'class Program { static int Main() => Friend.Count() - 42; }' > "$dir/App/Program.cs"
    if ! run_in "$dir/App" temporary-friend build ||
       ! "$(exe "$dir/App/bin/Debug/$TFM/App")"; then
        fail "$name" "friend access failed during build or execution"; return
    fi
    pass "$name"
}

test_temporary_dotnet() {
    local name="temporary on a GC-owned target" dir
    if ! dotnet_target_usable; then
        skip "$name" "$DOTNET_TARGET_NEEDS"; return
    fi
    dir=$(fixture fstemporary temporary-dotnet)
    sed -i.bak 's|<OutputType>|<TargetFrameworks>$(ZeroFramework);net11.0</TargetFrameworks><OutputType>|' "$dir/fstemporary.fsproj"
    # Native builds reject the opaque call below. The GC target permits it.
    if ! run_in "$dir" temporary-dotnet build -f net11.0 -p:Optimize=false -p:DefineConstants=OPAQUE; then
        fail "$name" "the .NET inner build failed"; return
    fi
    if ! dotnet "$dir/bin/Debug/net11.0/fstemporary.dll" > /dev/null; then
        fail "$name" "the .NET inner build failed to run"; return
    fi
    local project
    for project in cstemporaryasync fstemporaryasync; do
        dir=$(fixture "$project" "$project-dotnet")
        if ! run_in "$dir" "$project-dotnet" build -p:ZeroTarget=dotnet ||
           ! ZERO_GC_STRESS=1 run_limited 90 "$WORK/$project-dotnet.out" dotnet "$dir/bin/Debug/net11.0/$project.dll"; then
            fail "$name" "$project failed on .NET"; return
        fi
    done
    pass "$name"
}

# The guarded array-loop pass emits another IL copy. Its input must
# already contain the checked F# loop even when the array is unrelated.
test_temporary_vector() {
    local name="F# temporary loops with native array vectorization" dir target action obj
    can_build "$name" || return
    if ! command -v clang >/dev/null; then skip "$name" "needs clang"; return; fi
    target=linux-arm64
    action=build
    case "$HOST_RID" in
        linux-*|win-*) target=$HOST_RID; action=run ;;
    esac
    dir=$(fixture wasmloops temporary-vector)
    cp scripts/nbody-autovec/Kernel.fs "$dir/"
    cp sdk/test/fixtures/fstemporaryasync/Vectorized.fs "$dir/Program.fs"
    obj="$dir/obj/Release/$TFM/$target/loops"
    # dotnet run can suppress build messages. Check the native import
    # and the checked F# call in the same assembly passed to the linker.
    if ! run_in "$dir" temporary-vector "$action" -c Release -p:ZeroTarget="$target" ||
       ! grep -aq zero_simd_ "$obj/wasmloops.dll" ||
       ! grep -aq ForTemporary "$obj/wasmloops.dll" ||
       grep -q 'ZERO037:' "$LOG"; then
        fail "$name" "the final assembly must contain both transformations"; return
    fi
    pass "$name"
}

# Each task or fiber owns an arena and opens one scope per synchronous call.
test_temporary_arena() {
    local name="caller-owned temporary scopes" lang project dir opt guard expect
    can_build "$name" || return
    for lang in cs fs; do
        project=${lang}temporary
        dir=$(fixture "$project" "arena-round-$lang")
        cp "sdk/test/fixtures/temporarydocs/ArenaRound.$lang" "$dir/Program.$lang"
        for opt in true false; do
            # Only destroying the caller's arena requires unsafe.
            if ! run_in "$dir" "arena-$lang-$opt" build -t:Rebuild -p:AllowUnsafeBlocks=true -p:Optimize="$opt" ||
               ! run_limited 30 "$dir/result" "$(exe "$dir/bin/Debug/$TFM/$project")"; then
                fail "$name" "$lang failed with Optimize=$opt"; return
            fi
            for guard in ARENA_LEAK ARENA_RUN_LEAK ARENA_HANDLE ARENA_RETURN \
                         ARENA_TASK ARENA_FIBER ARENA_YIELD_LEAK LOCAL_PATH_LEAK \
                         LIST_RETURN LIST_STRUCT LIST_GENERIC BIGINT_LEAK BIGINT_ARRAY BIGINT_RETURN BIGINT_TEXT BIGINT_PROVIDER; do
                case "$guard" in
                    ARENA_LEAK|ARENA_RUN_LEAK|ARENA_HANDLE|ARENA_YIELD_LEAK|LOCAL_PATH_LEAK|BIGINT_LEAK|BIGINT_TEXT) expect='ZERO035: .*saved' ;;
                    BIGINT_ARRAY) expect='ZERO035: .*array element' ;;
                    ARENA_RETURN|LIST_RETURN|LIST_STRUCT|LIST_GENERIC|BIGINT_RETURN) expect='ZERO035: .*after disposal' ;;
                    BIGINT_PROVIDER) expect='ZERO036: .*BigInteger.Parse' ;;
                    ARENA_TASK) expect='ZERO036: .*Task.Run' ;;
                    ARENA_FIBER) expect='ZERO036: .*Fiber.Spawn' ;;
                esac
                if run_in "$dir" "arena-$lang-$opt-$guard" build -p:AllowUnsafeBlocks=true \
                    -p:ZeroBuildsNative=false -p:Optimize="$opt" -p:DefineConstants="$guard" ||
                   ! grep -q "$expect" "$LOG"; then
                    fail "$name" "$lang $guard expected $expect with Optimize=$opt"; return
                fi
            done
        done
        if [ "$HOST_OS" != Windows ] && has_dotnet_11; then
            if ! run_in "$dir" "arena-$lang-dotnet" build -p:ZeroTarget=dotnet -p:AllowUnsafeBlocks=true ||
               ! run_limited 30 "$dir/result" dotnet "$dir/bin/Debug/net11.0/$project.dll"; then
                fail "$name" "$lang failed on .NET"; return
            fi
        fi
    done
    pass "$name"
}

# Compile each complete program printed in the guides as the only source file.
test_temporary_docs() {
    local name="standalone guide examples" lang example expected project dir unsafe
    can_build "$name" || return
    for lang in cs fs; do
        project=${lang}temporary
        for example in Receipt Group Orders OrdersAsync Tickets Labels Messages PrintOrder SendOrder Requests; do
            unsafe=false
            case "$example" in
                Orders) expected=2000 ;;
                OrdersAsync) expected=4 ;;
                Receipt) expected='Dish: Soup x 2' ;;
                Tickets) expected=$'Ticket [Soup, Bread]\nTicket [Tea]\nDishes served: 3' ;;
                Messages) unsafe=true; expected=$'naïve café\nsnow ☃ and a clef 𝄞\n32\n-1' ;;
                Labels) expected='pineapple needs 13 columns' ;;
                PrintOrder) expected=$'APPLE: 3\nPEAR: 12' ;;
                SendOrder) expected='Sent order 7: APPLE x 3' ;;
                Requests) expected=$'1000 numbers: 500500\n10000000 numbers: too many\n2000 numbers: 2001000' ;;
                Group) expected=2 ;;
            esac
            dir=$(fixture "$project" "docs-$example-$lang")
            cp "sdk/test/fixtures/temporarydocs/$example.$lang" "$dir/Program.$lang"
            # Only the file example destroys an arena explicitly.
            if ! run_in "$dir" "docs-$example-$lang" build -p:AllowUnsafeBlocks="$unsafe"; then
                fail "$name" "$example.$lang failed to build"; return
            fi
            LOG="$dir/output.txt"
            if ! (cd "$dir" && run_limited 30 "$LOG" "$(exe "bin/Debug/$TFM/$project")") ||
               [ "$(tr -d '\r' < "$LOG")" != "$expected" ]; then
                fail "$name" "$example.$lang should print $expected"; return
            fi
        done
        dir=$(fixture "$project" "docs-Quiz-$lang")
        cp "sdk/test/fixtures/temporarydocs/Quiz.$lang" "$dir/Program.$lang"
        if ! run_in "$dir" "docs-Quiz-$lang" build ||
           ! "$(exe "$dir/bin/Debug/$TFM/$project")" < tests/input/Quiz.txt > "$dir/out" ||
           ! same_output "$dir/out" tests/expected/Quiz.txt "$dir/diff"; then
            fail "$name" "Quiz.$lang step 4"; return
        fi
        sed -i.bak 's/Questions = 6/Questions = 2/;s/Players = 1/Players = 2/' "$dir/Program.$lang"
        if ! run_in "$dir" "docs-pair-$lang" build ||
           ! printf '0\n5\n46\n5\n' | "$(exe "$dir/bin/Debug/$TFM/$project")" > "$dir/out" ||
           ! same_output "$dir/out" sdk/test/fixtures/temporarydocs/pair.txt "$dir/diff"; then
            fail "$name" "Quiz.$lang step 5"; return
        fi
        if ! printf '46\n5\n46\n5\n' | "$(exe "$dir/bin/Debug/$TFM/$project")" > "$dir/out" ||
           ! grep -q 'Perfect scores: 2' "$dir/out" || grep -q 'Mistakes:' "$dir/out"; then
            fail "$name" "Quiz.$lang tied scores"; return
        fi
    done
    pass "$name"
}

# Inject static stores into a copy of the SDK library. Even with the
# original signatures, the packaging pass must refuse the changed IL.
check_temporary_contracts() {
    local name=$1 kind=$2 script=$3 method expected
    local diagnostic='ZERO035: .*saved'
    if [ "$kind" = catch ]; then diagnostic='Cannot verify Catch.Run(Action) dispatch'; fi
    shift 3
    local payload="${NUGET_PACKAGES:-$HOME/.nuget/packages}/zerocsharp.sdk/$VERSION_FOLDER/payload"
    local tools=$payload/tools/zero-bitcode copy=$WORK/$kind-contracts
    mkdir -p "$copy"
    LOG=$WORK/$kind-contracts.log
    if ! dotnet fsi --reference:"$tools/Mono.Cecil.dll" --exec "sdk/test/fixtures/$script" \
        "$payload/ref/BflatLib.dll" "$copy" > "$LOG" 2>&1; then
        fail "$name" "could not build retaining $kind methods"; return 1
    fi
    for method in "$@"; do
        expected=$diagnostic
        if [ "$kind" = certificates ] && [ "$method" = Roots ]; then expected='ZERO035: .*X509Certificate2Collection::Add'; fi
        if [ "$kind" = console ] && [ "$method" = Buffer ]; then expected='ZERO035: .*In::Peek.*newarr'; fi
        if dotnet "$tools/zero-bitcode.dll" temporary-contracts "$copy/$method.dll" "$copy/new.txt" > "$LOG" 2>&1 ||
           ! grep -q "$expected" "$LOG"; then
            fail "$name" "generated a contract for retaining $method"; return 1
        fi
    done
}

test_temporary_culture() {
    check_temporary_text culture "temporary culture formatting" Save Return Case Provider Date Mixed Set
}

test_temporary_sorting() {
    check_temporary_text sorting "temporary text sorting" Save Item Return Unknown Choice Outer
}

test_temporary_json_reader() {
    check_temporary_text jsonreader "temporary UTF-8 JSON reader" Save Return Bytes Reader MixedReader Late Options Encoding
}

test_temporary_dates() {
    check_temporary_text dates "temporary date and time formatting" Save Return Provider Date Interval
}

test_temporary_builders() {
    check_temporary_text builders "temporary builders and formatting" \
        Save Return Draft Wrong Copy Older Array Object Custom Handler Reuse Late View
}

check_temporary_text() {
    local kind=$1 name=$2 lang project dir opt guard code expect
    local unsafe=false
    if [ "$kind" = builders ] || [ "$kind" = dates ]; then unsafe=true; fi
    shift 2
    can_build "$name" || return
    for lang in cs fs; do
        project=${lang}temporary
        dir=$(fixture "$project" "$kind-$lang")
        if [ "$kind-$lang" = dates-cs ]; then
            # Run the five original date excerpts verbatim inside CheckDates.
            awk '
                /docs:(formats|build|offsets|dateonly|timespan)$/ { keep=1; count++ }
                /docs:end/ { keep=0 }
                keep { print }
                END { if (count != 5) exit 1 }
            ' samples/Dates.cs > "$dir/dates.txt" || { fail "$name" "missing Dates.cs excerpts"; return; }
            sed "/insert: Dates.cs/r $dir/dates.txt" sdk/test/fixtures/temporarydates/Program.cs > "$dir/Program.cs"
        elif [ "$kind-$lang" = builders-cs ]; then
            # Run all four formatting excerpts verbatim inside CheckFormats.
            awk '
                /docs:(integers|doubles|decimal|format)$/ { keep=1; count++ }
                /docs:end/ { keep=0 }
                keep { print }
                END { if (count != 4) exit 1 }
            ' samples/Formats.cs > "$dir/formats.txt" || { fail "$name" "missing Formats.cs excerpts"; return; }
            sed "/insert: Formats.cs/r $dir/formats.txt" sdk/test/fixtures/temporarybuilders/Program.cs > "$dir/Program.cs"
        else
            cp "sdk/test/fixtures/temporary$kind/Program.$lang" "$dir/Program.$lang"
        fi
        # One warm-up followed by a hundred measured rounds.
        awk '{print; line[NR]=$0} END {for(i=0;i<100;i++) for(j=1;j<=NR;j++) print line[j]}' \
            "sdk/test/fixtures/temporary$kind/expected.txt" > "$dir/expected"
        for opt in true false; do
            if ! run_in "$dir" "$kind-$lang-$opt" build -p:AllowUnsafeBlocks="$unsafe" --no-incremental -p:Optimize="$opt" \
                -p:ZeroDebugChecks=true -p:ZeroGuardPages=true; then
                fail "$name" "$lang build with Optimize=$opt"; return
            fi
            LOG=$dir/result
            if ! (cd "$dir" && run_limited 30 "$LOG" "$(exe "bin/Debug/$TFM/$project")") ||
               ! same_output "$LOG" "$dir/expected" "$dir/diff"; then
                fail "$name" "$lang execution with Optimize=$opt"; return
            fi
            # Each invalid method should get its own diagnostic in one build.
            if run_in "$dir" "$kind-$lang-$opt-reject" build -p:AllowUnsafeBlocks="$unsafe" -p:ZeroBuildsNative=false \
                -p:Optimize="$opt" -p:DefineConstants=REJECT; then
                fail "$name" "$lang accepted unsafe $kind operations with Optimize=$opt"; return
            fi
            for guard in "$@"; do
                case "$guard" in
                    Wrong) code=036; expect='StrBuilder.Create' ;;
                    Copy) code=036; expect='StrBuilder.ToArenaString' ;;
                    Older) code=036; expect='builder from outside the scope' ;;
                    Array|Object) code=036; expect='Console.WriteLine' ;;
                    Custom) code=036; expect='String.Format with an unverified provider' ;;
                    Handler|Reuse)
                        [ "$lang" = cs ] || continue
                        code=036; expect='unverified builder or arena' ;;
                    View) [ "$lang" = cs ] || continue; code=035; expect='after disposal' ;;
                    Save) code=035; expect=saved ;;
                    Provider|Date|Mixed|Interval) code=036; expect='unverified format provider' ;;
                    Unknown|Choice) code=036; expect='unresolved callback' ;;
                    Reader|MixedReader) code=036; expect='JSON reader from outside the scope' ;;
                    Options) code=036; expect='Utf8JsonReader.ctor' ;;
                    Encoding) code=036; expect='Encoding.GetBytes' ;;
                    Outer) code=036; expect='sorting an outer list' ;;
                    Set) code=036; expect='set_CurrentCulture' ;;
                    *) code=035; expect='after disposal' ;;
                esac
                if ! grep -q "ZERO$code: .*[Bb]ad$guard.*$expect" "$LOG"; then
                    fail "$name" "$lang $guard expected $expect with Optimize=$opt"; return
                fi
            done
        done
    done
    if [ "$kind" = builders ]; then
        check_temporary_contracts "$name" builders temporarybuilders/RetainText.fsx \
            Create Format Literal Copy Concat Print || return
    fi
    if [ "$kind" = jsonreader ]; then
        check_temporary_contracts "$name" jsonreader temporaryjsonreader/RetainReader.fsx \
            ValueTextEquals GetString Error JsonException || return
    fi
    pass "$name"
}

test_temporary_regex() {
    local name="temporary regex replacement" lang project dir opt guard code expect i guards
    can_build "$name" || return
    for lang in cs fs; do
        project=${lang}temporary
        dir=$(fixture "$project" "regex-$lang")
        cp "sdk/test/fixtures/temporaryregex/Program.$lang" "$dir/Program.$lang"
        guards="Save Return ScopeReturn Other Pool Builder"
        if [ "$lang" = cs ]; then guards="$guards Callback"; fi
        for i in {1..11}; do
            if [ "$lang" = cs ]; then cat sdk/test/fixtures/temporaryregex/expected.txt
            else grep -v '^6 apples, 24 pears$' sdk/test/fixtures/temporaryregex/expected.txt; fi
        done > "$dir/expected"
        for opt in true false; do
            if ! run_in "$dir" "regex-$lang-$opt" build -p:AllowUnsafeBlocks=true --no-incremental -p:Optimize="$opt" \
                -p:ZeroDebugChecks=true -p:ZeroGuardPages=true; then
                fail "$name" "$lang build with Optimize=$opt"; return
            fi
            LOG=$dir/result
            if ! (cd "$dir" && run_limited 30 "$LOG" "$(exe "bin/Debug/$TFM/$project")") ||
               ! same_output "$LOG" "$dir/expected" "$dir/diff"; then
                fail "$name" "$lang execution with Optimize=$opt"; return
            fi
            # Each invalid method should get its own diagnostic in one build.
            if run_in "$dir" "regex-$lang-$opt-reject" build -p:AllowUnsafeBlocks=true -p:ZeroBuildsNative=false \
                -p:Optimize="$opt" -p:DefineConstants=REJECT; then
                fail "$name" "$lang accepted unsafe replacement with Optimize=$opt"; return
            fi
            for guard in $guards; do
                case "$guard" in
                    Save) code=035; expect=saved ;;
                    Return|ScopeReturn) code=035; expect='after disposal' ;;
                    *) code=036; expect='Regex call' ;;
                esac
                if ! grep -q "ZERO$code: .*[Bb]ad$guard .*$expect" "$LOG"; then
                    fail "$name" "$lang $guard expected $expect with Optimize=$opt"; return
                fi
            done
        done
    done
    check_temporary_contracts "$name" regex temporaryregex/RetainRegex.fsx \
        Replace Builder Expand TakeString || return
    pass "$name"
}

test_temporary_json_views() {
    local name="temporary JSON element operations" lang project dir opt guard code expect i
    can_build "$name" || return
    for lang in cs fs; do
        project=${lang}temporary
        dir=$(fixture "$project" "views-$lang")
        cp "sdk/test/fixtures/temporaryjsonviews/Program.$lang" "$dir/Program.$lang"
        for i in {1..11}; do cat sdk/test/fixtures/temporaryjsonviews/expected.txt; done > "$dir/expected"
        for opt in true false; do
            if ! run_in "$dir" "views-$lang-$opt" build --no-incremental -p:Optimize="$opt" \
                -p:ZeroDebugChecks=true -p:ZeroGuardPages=true; then
                fail "$name" "$lang build with Optimize=$opt"; return
            fi
            LOG=$dir/result
            if ! (cd "$dir" && run_limited 30 "$LOG" "$(exe "bin/Debug/$TFM/$project")") ||
               ! same_output "$LOG" "$dir/expected" "$dir/diff"; then
                fail "$name" "$lang execution with Optimize=$opt"; return
            fi
            # Each invalid method should get its own diagnostic in one build.
            if run_in "$dir" "views-$lang-$opt-reject" build -p:ZeroBuildsNative=false \
                -p:Optimize="$opt" -p:DefineConstants=REJECT; then
                fail "$name" "$lang accepted unsafe element operations with Optimize=$opt"; return
            fi
            for guard in Save Object Array Property Name Child Item Output Merged Bytes; do
                case "$guard" in
                    Save) code=035; expect=saved ;;
                    Output|Merged) code=036; expect=JsonElement.WriteTo ;;
                    *) code=035; expect='after disposal' ;;
                esac
                if ! grep -q "ZERO$code: .*[Bb]ad$guard .*$expect" "$LOG"; then
                    fail "$name" "$lang $guard expected $expect with Optimize=$opt"; return
                fi
            done
        done
    done
    check_temporary_contracts "$name" views temporaryjsonviews/RetainView.fsx \
        JsonElementEnumerateObject JsonElementEnumerateArray JsonElementget_ValueKind \
        JsonPropertyget_Name JsonPropertyget_Value ObjectEnumeratorGetEnumerator \
        ObjectEnumeratorMoveNext ObjectEnumeratorget_Current ObjectEnumeratorDispose \
        ArrayEnumeratorGetEnumerator ArrayEnumeratorMoveNext ArrayEnumeratorget_Current \
        ArrayEnumeratorDispose JsonElementWriteTo JsonElementWriteRow \
        JsonElementDeepEquals JsonElementUnorderedEquals Utf8JsonWriterWriteNumberValue || return
    pass "$name"
}

test_temporary_json_node() {
    local name="temporary JsonNode" lang project dir opt guard code expect i
    can_build "$name" || return
    for lang in cs fs; do
        project=${lang}temporary
        dir=$(fixture "$project" "nodes-$lang")
        cp "sdk/test/fixtures/temporaryjsonnode/Program.$lang" "$dir/Program.$lang"
        local sample=sdk/test/fixtures/temporaryjsonnode/expected.txt
        cat "$sample" > "$dir/expected"
        for i in {1..10}; do sed 's/"title": "Dune"/"title": "Emma"/' "$sample" >> "$dir/expected"; done
        for opt in true false; do
            if ! run_in "$dir" "nodes-$lang-$opt" build --no-incremental -p:Optimize="$opt" \
                -p:ZeroDebugChecks=true -p:ZeroGuardPages=true; then
                fail "$name" "$lang build with Optimize=$opt"; return
            fi
            LOG=$dir/result
            if ! (cd "$dir" && run_limited 30 "$LOG" "$(exe "bin/Debug/$TFM/$project")") ||
               ! same_output "$LOG" "$dir/expected" "$dir/diff"; then
                fail "$name" "$lang execution with Optimize=$opt"; return
            fi
            # Each invalid method should get its own diagnostic in one build.
            if run_in "$dir" "nodes-$lang-$opt-reject" build -p:ZeroBuildsNative=false \
                -p:Optimize="$opt" -p:DefineConstants=REJECT; then
                fail "$name" "$lang accepted unsafe nodes with Optimize=$opt"; return
            fi
            for guard in Save Child Text Path Value Parent Attach Append Insert Options Generic Merged Items Element; do
                code=036
                case "$guard" in
                    Save) code=035; expect=saved ;;
                    Child|Text|Path|Value) code=035; expect='after disposal' ;;
                    Parent|Attach|Element) expect=JsonNode.set_Item ;;
                    Append|Generic|Merged) expect=JsonArray.Add ;;
                    Insert) expect=JsonArray.Insert ;;
                    Items) expect=JsonArray.ctor ;;
                    Options) expect=JsonNode.ToJsonString ;;
                esac
                if ! grep -q "ZERO$code: .*[Bb]ad$guard .*$expect" "$LOG"; then
                    fail "$name" "$lang $guard expected $expect with Optimize=$opt"; return
                fi
            done
        done
    done
    check_temporary_contracts "$name" nodes temporaryjsonnode/RetainNode.fsx \
        JsonNodeParseString JsonNodeCreateNodeJsonElement JsonNodeAssignParentJsonNode JsonNodeget_ItemString \
        JsonNodeset_ItemString JsonNodeGetPath JsonNodeGetValue JsonNodeToJsonStringJsonSerializerOptions \
        JsonArrayget_List JsonArrayAddT JsonArrayInsertInt32 JsonObjectRemoveString \
        JsonValueCreateString JsonValuePrimitiveWriteToUtf8JsonWriter JsonValueOfElementWriteToUtf8JsonWriter \
        JsonSerializerOptionsset_WriteIndentedBoolean Comparer || return
    pass "$name"
}

test_temporary_dom() {
    local name="temporary XmlDocument" lang project dir opt guard expect cases
    can_build "$name" || return
    for lang in cs fs; do
        project=${lang}temporary
        dir=$(fixture "$project" "dom-$lang")
        cp "sdk/test/fixtures/temporarydom/Program.$lang" "$dir/Program.$lang"
        for opt in true false; do
            if ! run_in "$dir" "dom-$lang-$opt" build --no-incremental -p:Optimize="$opt" \
                -p:ZeroDebugChecks=true -p:ZeroGuardPages=true; then
                fail "$name" "$lang build with Optimize=$opt"; return
            fi
            LOG=$dir/result
            if ! (cd "$dir" && run_limited 30 "$LOG" "$(exe "bin/Debug/$TFM/$project")") ||
               ! without_cr "$LOG" ||
               [ "$(grep -Fxc 'Dune: 1965' "$LOG")" != 11 ] ||
               [ "$(grep -Fxc '1984: 1949' "$LOG")" != 11 ] ||
               [ "$(grep -Fxc '<library><book id="1" year="1966"><title>Dune</title><author>Frank Herbert</author></book><book id="3"><title>Emma</title><note>&lt;new&gt;</note></book></library>' "$LOG")" != 11 ] ||
               [ "$(grep -Fxc '<?xml version="1.0" encoding="utf-16"?>' "$LOG")" != 11 ] ||
               [ "$(grep -Fxc '    <title>1984</title>' "$LOG")" != 11 ] ||
               [ "$(grep -Fxc '<?xml version="1.0" encoding="utf-8"?><feed xmlns="http://www.w3.org/2005/Atom"><entry xml:lang="en"><title>Updates &amp; news</title></entry></feed>' "$LOG")" != 10 ]; then
                fail "$name" "$lang execution with Optimize=$opt"; return
            fi
            cases="SAVE CHILD LIST TEXT OUTER ATTACH OUTPUT"
            if [ "$lang" = cs ]; then cases="$cases MERGE TABLE WRITER CURSOR PRINT ITERATE"; fi
            for guard in $cases; do
                case "$guard" in
                    SAVE) expect='ZERO035: .*saved' ;;
                    CHILD|LIST|TEXT|CURSOR|PRINT) expect='ZERO035: .*after disposal' ;;
                    OUTER|MERGE) expect='ZERO036: .*XmlDocument.LoadXml' ;;
                    ATTACH) expect='ZERO036: .*XmlNode.AppendChild' ;;
                    OUTPUT) expect='ZERO036: .*XmlDocument.Save' ;;
                    TABLE) expect='ZERO036: .*XmlDocument.ctor' ;;
                    WRITER) expect='ZERO036: .*StringWriter.ctor' ;;
                    ITERATE) expect='ZERO036: .*GetEnumerator' ;;
                esac
                if run_in "$dir" "dom-$lang-$opt-$guard" build -p:ZeroBuildsNative=false \
                    -p:Optimize="$opt" -p:DefineConstants="$guard" ||
                   ! grep -q "$expect" "$LOG"; then
                    fail "$name" "$lang $guard expected $expect with Optimize=$opt"; return
                fi
            done
        done
    done
    check_temporary_contracts "$name" dom temporarydom/RetainDom.fsx \
        XmlImplementation.ctor NameTable.ctor NameTableAddString \
        XmlDocumentLoadXmlString XmlLoaderLoadXmlDocument XmlElementset_InnerXmlString XmlNodeAppendChildXmlNode \
        XmlDocumentGetElementsByTagNameString XmlElementListGetEnumerator XmlElementListEnumeratorget_Current \
        XmlEmptyElementListEnumeratorMoveNext XmlDocumentSaveTextWriter StringWriterWriteString \
        StringWriterToString TextWriterDispose StringWriterDisposeBoolean || return
    pass "$name"
}

test_temporary_xdocument() {
    local name="temporary XML documents" lang project dir opt guard expect cases
    can_build "$name" || return
    for lang in cs fs; do
        project=${lang}temporary
        dir=$(fixture "$project" "tree-$lang")
        cp "sdk/test/fixtures/temporaryxdocument/Program.$lang" "$dir/Program.$lang"
        for opt in true false; do
            if ! run_in "$dir" "tree-$lang-$opt" build --no-incremental -p:Optimize="$opt" \
                -p:ZeroDebugChecks=true -p:ZeroGuardPages=true; then
                fail "$name" "$lang build with Optimize=$opt"; return
            fi
            LOG=$dir/result
            if ! (cd "$dir" && run_limited 30 "$LOG" "$(exe "bin/Debug/$TFM/$project")") ||
               ! without_cr "$LOG" ||
               [ "$(grep -Fxc '<feed xmlns="http://www.w3.org/2005/Atom"><title>News</title><entry xml:lang="en"><title>Updates &amp; news</title></entry></feed>' "$LOG")" != 10 ]; then
                fail "$name" "$lang execution with Optimize=$opt"; return
            fi
            cases="SAVE TEXT CHILD SEQUENCE OUTER ATTACH CONTENT ATTRIBUTE"
            if [ "$lang" = cs ]; then
                cases="$cases MERGE ITERATOR FORMAT"
                if [ "$(grep -Fc '<book id="1" year="1966">' "$LOG")" != 11 ] ||
                   [ "$(grep -Fc '<author>Frank Herbert</author>' "$LOG")" != 11 ] ||
                   [ "$(grep -Fc '<title>Emma</title>' "$LOG")" != 11 ] ||
                   grep -Fq 'id="2"' "$LOG"; then
                    fail "$name" "wrong changes with Optimize=$opt"; return
                fi
            elif [ "$(grep -Fxc '<book><title>Emma</title></book>' "$LOG")" != 11 ]; then
                fail "$name" "wrong title with Optimize=$opt"; return
            fi
            for guard in $cases; do
                case "$guard" in
                    SAVE) expect='ZERO035: .*saved' ;;
                    TEXT|CHILD|SEQUENCE|FORMAT) expect='ZERO035: .*after disposal' ;;
                    OUTER|ATTACH|MERGE) expect='ZERO036: .*XContainer.Add' ;;
                    CONTENT) expect='ZERO036: .*XElement.*ctor' ;;
                    ATTRIBUTE) expect='ZERO036: .*XElement.SetAttributeValue' ;;
                    ITERATOR) expect='ZERO036: .*GetEnumerator' ;;
                esac
                if run_in "$dir" "tree-$lang-$opt-$guard" build -p:ZeroBuildsNative=false \
                    -p:Optimize="$opt" -p:DefineConstants="$guard" ||
                   ! grep -q "$expect" "$LOG"; then
                    fail "$name" "$lang $guard expected $expect with Optimize=$opt"; return
                fi
            done
        done
    done
    check_temporary_contracts "$name" tree temporaryxdocument/RetainTree.fsx \
        XDocumentParseString XElementParseString XContainerAddObject XElementSetAttributeValueXName \
        XElementget_Value XNodeToString XContainerGetElementsXName IteratorMoveNext \
        GetBorrow GetKey GetNameBorrow GetNameKey || return
    pass "$name"
}

test_temporary_xml_serializer() {
    local name="temporary XML serialization" dir opt guard code expect
    can_build "$name" || return
    dir=$(fixture cstemporary xml-serialization)
    cp sdk/test/fixtures/temporaryxmlserializer/Program.cs "$dir/"
    # Compile the annotated classes from the guide itself.
    echo '#nullable enable' > "$dir/Models.cs"
    sed -n '/^using System;/,/^namespace XmlSerializationSample;/p
        /^\/\/ docs:types$/,/^\/\/ docs:end$/p
        /^\/\/ docs:shapes$/,/^\/\/ docs:end$/p' samples/XmlSerialization.cs >> "$dir/Models.cs"
    awk '{print; line[NR]=$0} END {for(i=0;i<100;i++) for(j=1;j<=NR;j++) print line[j]}' \
        sdk/test/fixtures/temporaryxmlserializer/expected.txt > "$dir/expected"
    for opt in true false; do
        if ! run_in "$dir" "xml-serialization-$opt" build --no-incremental -p:Optimize="$opt" \
            -p:ZeroDebugChecks=true -p:ZeroGuardPages=true; then
            fail "$name" "build with Optimize=$opt"; return
        fi
        LOG=$dir/result
        if ! (cd "$dir" && run_limited 30 "$LOG" "$(exe "bin/Debug/$TFM/cstemporary")") ||
           ! same_output "$LOG" "$dir/expected" "$dir/diff"; then
            fail "$name" "execution with Optimize=$opt"; return
        fi
        if run_in "$dir" "xml-serialization-$opt-reject" build -p:ZeroBuildsNative=false \
            -p:Optimize="$opt" -p:DefineConstants=REJECT; then
            fail "$name" "accepted unsafe XML operations"; return
        fi
        for guard in Save Text Line Error Reader Writer Outer Namespace; do
            case "$guard" in
                Save) code=035; expect=saved ;;
                Text|Line|Error) code=035; expect='after disposal' ;;
                Reader|Outer) code=036; expect='XmlSerializer.Deserialize' ;;
                Writer) code=036; expect='XmlSerializer.Serialize' ;;
                Namespace) code=036; expect='XmlSerializerNamespaces.Add' ;;
            esac
            if ! grep -q "ZERO$code: .*Bad$guard.*$expect" "$LOG"; then
                fail "$name" "$guard expected $expect"; return
            fi
        done
        for guard in REGISTRY EQUALITY SETTER; do
            expect='XML serializer registration or model'
            if [ "$guard" = SETTER ]; then expect='WithHook.set_Text'; fi
            if run_in "$dir" "xml-serialization-$opt-$guard" build -p:ZeroBuildsNative=false \
                -p:Optimize="$opt" -p:DefineConstants="$guard" ||
               ! grep -q "ZERO036: .*$expect" "$LOG"; then
                fail "$name" "$guard expected $expect"; return
            fi
        done
    done
    # A referenced assembly could register another serializer. Use the
    # successful native build's DLL, not the last rejected one from obj.
    local payload="${NUGET_PACKAGES:-$HOME/.nuget/packages}/zerocsharp.sdk/$VERSION_FOLDER/payload"
    LOG=$WORK/xml-serialization-reference.log
    if dotnet "$payload/tools/zero-bitcode/zero-bitcode.dll" check-temporary \
        "$dir/bin/Debug/$TFM/cstemporary.dll" --references "$payload/ref/BflatLib.dll" \
        "$payload/ref/FSharp.Control.dll" > "$LOG" 2>&1 ||
       ! grep -q "ZERO036: .*XML serializer registration or model" "$LOG"; then
        fail "$name" "accepted an open XML serializer registry"; return
    fi
    check_temporary_contracts "$name" xml-serialization temporaryxmlserializer/RetainSerializer.fsx \
        Deserialize Serialize Callback ReadString WriteStartElement Add || return
    pass "$name"
}

test_temporary_xml() {
    local name="temporary XML" lang project dir opt guard expect cases
    can_build "$name" || return
    for lang in cs fs; do
        project=${lang}temporary
        dir=$(fixture "$project" "xml-$lang")
        cp "sdk/test/fixtures/temporaryxml/Program.$lang" "$dir/Program.$lang"
        for opt in true false; do
            if ! run_in "$dir" "xml-$lang-$opt" build --no-incremental -p:Optimize="$opt" \
                -p:ZeroDebugChecks=true -p:ZeroGuardPages=true; then
                fail "$name" "$lang build with Optimize=$opt"; return
            fi
            LOG=$dir/result
            if ! (cd "$dir" && run_limited 30 "$LOG" "$(exe "bin/Debug/$TFM/$project")") ||
               ! without_cr "$LOG" ||
               [ "$(grep -Fxc '<book id="7"><title>Dune &amp; Children &lt;1&gt;</title></book>' "$LOG")" != 11 ] ||
               [ "$(grep -Fxc '7' "$LOG")" != 11 ] ||
               [ "$(grep -Fxc 'Dune & Children <1>' "$LOG")" != 11 ]; then
                fail "$name" "$lang execution with Optimize=$opt"; return
            fi
            cases="SAVE WRITER TEXT INPUT SETTINGS OUTER"
            if [ "$lang" = cs ]; then
                cases="$cases TABLE MERGE SERIALIZER LATE"
                if [ "$(grep -Fxc '<feed xmlns="http://www.w3.org/2005/Atom"><m:entry p2:lang="en" xmlns:p2="urn:meta" xmlns:m="urn:media"><title>Hi</title></m:entry></feed>' "$LOG")" != 11 ]; then
                    fail "$name" "wrong namespaces with Optimize=$opt"; return
                fi
            fi
            for guard in $cases; do
                case "$guard" in
                    SAVE|WRITER) expect='ZERO035: .*saved' ;;
                    TEXT|LATE) expect='ZERO035: .*after disposal' ;;
                    INPUT|SETTINGS) expect='ZERO036: .*XmlReader.Create' ;;
                    TABLE) expect='ZERO036: .*XmlReaderSettings.set_NameTable' ;;
                    OUTER) expect='ZERO036: .*XmlWriter.Create' ;;
                    MERGE) expect='ZERO036: .*XmlReader.Read' ;;
                    SERIALIZER) expect='ZERO036: .*XmlSerializer.Deserialize' ;;
                esac
                if run_in "$dir" "xml-$lang-$opt-$guard" build -p:ZeroBuildsNative=false \
                    -p:Optimize="$opt" -p:DefineConstants="$guard" ||
                   ! grep -q "$expect" "$LOG"; then
                    fail "$name" "$lang $guard expected $expect with Optimize=$opt"; return
                fi
            done
        done
    done
    check_temporary_contracts "$name" xml temporaryxml/RetainXml.fsx \
        XmlReaderCreateTextReader XmlReaderReadToFollowingString XmlTextReaderImplRead \
        XmlReaderDispose XmlReaderDisposeBoolean XmlTextReaderImplClose \
        XmlWriterCreateStringBuilder XmlWriterWriteElementStringString XmlWellFormedWriterWriteEndElement \
        XmlWriterDispose XmlWriterDisposeBoolean XmlWellFormedWriterClose || return
    pass "$name"
}

check_temporary_json_errors() {
    local name=$1 dir=$2 label=$3 opt=$4
    if run_in "$dir" "$label-reject" build -p:ZeroBuildsNative=false -p:Optimize="$opt" -p:DefineConstants=REJECT; then
        fail "$name" "$label accepted escaping JSON data"; return 1
    fi
    if [[ $label == json-* ]]; then
        if ! grep -q 'ZERO035: .*[Bb]adPath.*savedPath' "$LOG" ||
           ! grep -q 'ZERO035: .*[Bb]adException.*after disposal' "$LOG" ||
           ! grep -q 'ZERO036: .*[Bb]adMessage.*get_Message' "$LOG"; then
            fail "$name" "$label missed a saved path, escaped exception or virtual getter"; return 1
        fi
    elif ! grep -q 'ZERO035: .*BadPath.*after disposal' "$LOG" ||
         ! grep -q 'ZERO035: .*savedPerson' "$LOG"; then
        fail "$name" "$label missed an escaped path or saved person"; return 1
    fi
}

test_temporary_json() {
    local name="temporary JSON documents" lang project dir opt guard expect
    can_build "$name" || return
    for lang in cs fs; do
        project=${lang}temporary
        dir=$(fixture "$project" "json-$lang")
        cp "sdk/test/fixtures/temporaryjson/Program.$lang" "$dir/Program.$lang"
        for opt in true false; do
            if ! run_in "$dir" "json-$lang-$opt" build --no-incremental -p:Optimize="$opt" \
                -p:ZeroDebugChecks=true -p:ZeroGuardPages=true; then
                fail "$name" "$lang build with Optimize=$opt"; return
            fi
            LOG=$dir/result
            if ! (cd "$dir" && run_limited 30 "$LOG" "$(exe "bin/Debug/$TFM/$project")") ||
               [ "$(grep -c '^Oslo$' "$LOG")" != 1 ] || [ "$(grep -c '^Rome$' "$LOG")" != 10 ]; then
                fail "$name" "$lang execution with Optimize=$opt"; return
            fi
            if [ "$(grep -Fxc 'Invalid JSON at line 2, byte 1' "$LOG")" != 101 ] ||
               [ "$(grep -Fxc 'Invalid JSON at line 0, byte 6' "$LOG")" != 101 ]; then
                fail "$name" "$lang wrong UTF-8 error location with Optimize=$opt"; return
            fi
            check_temporary_json_errors "$name" "$dir" "json-$lang-$opt" "$opt" || return
            for guard in DOC SAVE MERGE TEXT LATE STREAM; do
                case "$guard" in
                    DOC|SAVE|MERGE|TEXT) expect='ZERO035: .*saved' ;;
                    LATE) expect='ZERO035: .*after disposal' ;;
                    STREAM) expect='ZERO036: .*JsonDocument.Parse' ;;
                esac
                if run_in "$dir" "json-$lang-$opt-$guard" build -p:ZeroBuildsNative=false \
                    -p:Optimize="$opt" -p:DefineConstants="$guard" ||
                   ! grep -q "$expect" "$LOG"; then
                    fail "$name" "$lang $guard expected $expect with Optimize=$opt"; return
                fi
            done
        done
    done
    check_temporary_contracts "$name" json temporaryjson/RetainDocument.fsx Parse get_RootElement Dispose GetString \
        get_Path get_LineNumber get_BytePositionInLine || return
    pass "$name"
}

test_temporary_json_serializer() {
    local name="temporary JSON serialization" lang project dir opt guard expect cases
    can_build "$name" || return
    for lang in cs fs; do
        project=${lang}temporary
        dir=$(fixture "$project" "serializer-$lang")
        cp "sdk/test/fixtures/temporaryserializer/Program.$lang" "$dir/Program.$lang"
        for opt in true false; do
            if ! run_in "$dir" "serializer-$lang-$opt" build --no-incremental -p:Optimize="$opt" \
                -p:ZeroDebugChecks=true -p:ZeroGuardPages=true; then
                fail "$name" "$lang build with Optimize=$opt"; return
            fi
            LOG=$dir/result
            if ! (cd "$dir" && run_limited 30 "$LOG" "$(exe "bin/Debug/$TFM/$project")") ||
               ! without_cr "$LOG"; then
                fail "$name" "$lang execution with Optimize=$opt"; return
            fi
            cases=SAVE
            if [ "$lang" = cs ]; then
                if [ "$(grep -Fxc '{"Name":"Ada","Age":36}' "$LOG")" != 11 ] ||
                   [ "$(grep -Fxc '{"Name":"Alan","Age":41}' "$LOG")" != 11 ] ||
                   [ "$(grep -Fxc 'Up' "$LOG")" != 11 ] ||
                   [ "$(grep -Fxc '    "X": 1,' "$LOG")" != 11 ] ||
                   [ "$(grep -Fxc '    "Y": 2' "$LOG")" != 11 ]; then
                    fail "$name" "wrong object or options with Optimize=$opt"; return
                fi
                if [ "$(grep -Fxc 'Hello Ada' "$LOG")" != 101 ] ||
                   [ "$(grep -Fxc 'Invalid value at $.Age' "$LOG")" != 101 ] ||
                   [ "$(grep -Fxc 'There is no person in the text.' "$LOG")" != 101 ]; then
                    fail "$name" "wrong greeting or JSON path with Optimize=$opt"; return
                fi
                check_temporary_json_errors "$name" "$dir" "serializer-$lang-$opt" "$opt" || return
                cases="$cases NAME TEXT CTOR SETTER GETTER INFORMATION MERGE OUTER READ_HOOK WRITE_HOOK"
            elif [ "$(grep -Fxc '{"x":1,"y":2}' "$LOG")" != 11 ]; then
                fail "$name" "wrong point with Optimize=$opt"; return
            fi
            for guard in $cases; do
                case "$guard" in
                    SAVE|CTOR|READ_HOOK|WRITE_HOOK) expect='ZERO035: .*saved' ;;
                    NAME|TEXT) expect='ZERO035: .*after disposal' ;;
                    SETTER) expect='ZERO036: .*Person.set_Name' ;;
                    GETTER) expect='ZERO036: .*Point.get_X' ;;
                    INFORMATION) expect='ZERO036: .*JsonSerializer.Deserialize' ;;
                    MERGE) expect='ZERO036: .*JsonSerializer.Serialize' ;;
                    OUTER) expect='ZERO035: .*Name.*BackingField' ;;
                esac
                if run_in "$dir" "serializer-$lang-$opt-$guard" build -p:ZeroBuildsNative=false \
                    -p:Optimize="$opt" -p:DefineConstants="$guard" ||
                   ! grep -q "$expect" "$LOG"; then
                    fail "$name" "$lang $guard expected $expect with Optimize=$opt"; return
                fi
            done
        done
    done
    check_temporary_contracts "$name" serializer temporaryserializer/RetainSerializer.fsx \
        Serialize Write Deserialize Chars Bytes || return
    pass "$name"
}

test_temporary_json_writer() {
    local name="temporary JSON writers" lang project dir opt guard expect
    can_build "$name" || return
    for lang in cs fs; do
        project=${lang}temporary
        dir=$(fixture "$project" "json-writer-$lang")
        cp "sdk/test/fixtures/temporaryjsonwriter/Program.$lang" "$dir/Program.$lang"
        for opt in true false; do
            if ! run_in "$dir" "json-writer-$lang-$opt" build --no-incremental -p:Optimize="$opt" \
                -p:ZeroDebugChecks=true -p:ZeroGuardPages=true; then
                fail "$name" "$lang build with Optimize=$opt"; return
            fi
            LOG=$dir/result
            if ! (cd "$dir" && run_limited 30 "$LOG" "$(exe "bin/Debug/$TFM/$project")") ||
               ! without_cr "$LOG" ||
               [ "$(grep -Fxc '  "note": "say \u0022hi\u0022 \u003Cb\u003E",' "$LOG")" != 11 ] ||
               [ "$(grep -Fxc '{"note":"say \"hi\" <b>","ratio":0.5}' "$LOG")" != 11 ] ||
               [ "$(grep -Fxc '{"name":"Ada","born":1815}' "$LOG")" != 1 ] ||
               [ "$(grep -Fxc '{"name":"Alan","born":1912}' "$LOG")" != 10 ] ||
               [ "$(grep -Fxc '{"utc":"2026-12-01T09:30:00Z","istanbul":"2026-12-01T12:30:00.5+03:00"}' "$LOG")" != 11 ] ||
               [ "$(grep -Fxc '{"id":"ca761232-ed42-11ce-bacd-00aa0057b223"}' "$LOG")" != 11 ]; then
                fail "$name" "$lang execution with Optimize=$opt"; return
            fi
            for guard in OUTER MERGE OPTIONS RESET WRITER BUFFER TEXT LATE OLDER ENCODING; do
                case "$guard" in
                    RESET) expect='ZERO036: .*Utf8JsonWriter.Reset' ;;
                    OUTER|MERGE|OPTIONS) expect='ZERO036: .*Utf8JsonWriter.ctor' ;;
                    WRITER|BUFFER|TEXT) expect='ZERO035: .*saved' ;;
                    LATE) expect='ZERO035: .*after disposal' ;;
                    OLDER) expect='ZERO036: .*Utf8JsonWriter.WriteStringValue' ;;
                    ENCODING) expect='ZERO036: .*Encoding.GetString' ;;
                esac
                if run_in "$dir" "json-writer-$lang-$opt-$guard" build -p:ZeroBuildsNative=false \
                    -p:Optimize="$opt" -p:DefineConstants="$guard" ||
                   ! grep -q "$expect" "$LOG"; then
                    fail "$name" "$lang $guard expected $expect with Optimize=$opt"; return
                fi
            done
        done
    done
    check_temporary_contracts "$name" json-writer temporaryjsonwriter/RetainWriter.fsx \
        .ctor SetOptions WriteString Flush Dispose DateTime DateTimeOffset Guid WriteTrimmedDate WriteQuotedAscii || return
    pass "$name"
}

test_temporary_requests() {
    local name="temporary request results and failures" lang project dir opt guard code
    local tools=${NUGET_PACKAGES:-$HOME/.nuget/packages}/zerocsharp.sdk/$VERSION_FOLDER/payload/tools/zero-bitcode
    can_build "$name" || return
    for lang in cs fs; do
        project=${lang}temporary
        dir=$(fixture "$project" "requests-$lang")
        cp "sdk/test/fixtures/temporaryrequests/Program.$lang" "$dir/Program.$lang"
        for opt in true false; do
            if ! run_in "$dir" "requests-$lang-$opt" build --no-incremental -p:Optimize="$opt" \
                -p:ZeroDebugChecks=true -p:ZeroGuardPages=true; then
                fail "$name" "$lang build with Optimize=$opt"; return
            fi
            LOG=$dir/result
            if ! (cd "$dir" && run_limited 60 "$LOG" "$(exe "bin/Debug/$TFM/$project")") ||
               ! grep -q '^requests passed' "$LOG" || grep -qi unobserved "$LOG"; then
                fail "$name" "$lang execution with Optimize=$opt"; return
            fi
            if run_in "$dir" "requests-$lang-$opt-reject" build -p:ZeroBuildsNative=false \
                -p:Optimize="$opt" -p:DefineConstants=REJECT; then
                fail "$name" "$lang accepted unsafe requests with Optimize=$opt"; return
            fi
            for guard in Drop Pending Branch Twice Outer Save Body; do
                code=ZERO036
                case "$guard-$lang" in Save-*|Body-cs) code=ZERO035 ;; esac
                if ! grep -Eqi "$code: .*bad$guard( |@|>)" "$LOG"; then
                    fail "$name" "$lang expected $code for $guard with Optimize=$opt"; return
                fi
            done
        done
    done
    LOG=$dir/modified.log
    if ! dotnet fsi --reference:"$tools/Mono.Cecil.dll" --exec \
        sdk/test/fixtures/temporaryrequests/Retain.fsx "$tools/../../ref/BflatLib.dll" "$dir" > "$LOG" 2>&1; then
        fail "$name" "could not prepare altered libraries"; return
    fi
    for guard in Start get_Result WaitDone Resume Finish; do
        local reason='Cannot verify synchronous wait'
        case "$guard" in
            Start) reason='Cannot verify async handler signal' ;;
            Resume) reason='Cannot verify async handler completion' ;;
            Finish) reason='ZERO035: .*saved' ;;
        esac
        if dotnet "$tools/zero-bitcode.dll" temporary-contracts "$dir/$guard.dll" "$dir/new.txt" > "$LOG" 2>&1 ||
           ! grep -q "$reason" "$LOG"; then
            fail "$name" "accepted an altered $guard"; return
        fi
    done
    pass "$name"
}

test_temporary_rounds() {
    local name="temporary timers and shared counters" lang project dir opt guard code
    can_build "$name" || return
    for lang in cs fs; do
        project=${lang}temporary
        dir=$(fixture "$project" "rounds-$lang")
        cp "sdk/test/fixtures/temporaryrounds/Program.$lang" "$dir/Program.$lang"
        for opt in true false; do
            if ! run_in "$dir" "rounds-$lang-$opt" build --no-incremental -p:Optimize="$opt" \
                -p:ZeroDebugChecks=true -p:ZeroGuardPages=true; then
                fail "$name" "$lang build with Optimize=$opt"; return
            fi
            LOG=$dir/result
            if ! (cd "$dir" && run_limited 60 "$LOG" "$(exe "bin/Debug/$TFM/$project")") ||
               ! grep -q '^rounds passed' "$LOG" || grep -qi unobserved "$LOG"; then
                fail "$name" "$lang execution with Optimize=$opt"; return
            fi
            if run_in "$dir" "rounds-$lang-$opt-reject" build -p:ZeroBuildsNative=false \
                -p:Optimize="$opt" -p:DefineConstants=REJECT; then
                fail "$name" "$lang accepted unsafe rounds with Optimize=$opt"; return
            fi
            for guard in Save Outer Loop Wait Guard Cell; do
                code=ZERO036
                case "$guard-$lang" in
                    Save-*|Loop-cs) code=ZERO035 ;;
                    Guard-cs|Cell-cs) continue ;;
                esac
                local pattern="bad$guard( |@|>)"
                # Optimized F# can inline badSave into the delegate.
                if [ "$guard" = Save ]; then
                    pattern="(badSave|saveParent@[0-9]+[.]Invoke) .*field 'saved'"
                fi
                if ! grep -Eqi "$code: .*$pattern" "$LOG"; then
                    fail "$name" "$lang expected $code for $guard with Optimize=$opt"; return
                fi
            done
        done
    done
    pass "$name"
}

test_temporary_reflection() {
    local name="temporary reflection" lang project dir opt guard code cs
    local tools=${NUGET_PACKAGES:-$HOME/.nuget/packages}/zerocsharp.sdk/$VERSION_FOLDER/payload/tools/zero-bitcode
    local tool=$tools/zero-bitcode.dll ref=$tools/../../ref
    can_build "$name" || return
    for lang in cs fs; do
        project=${lang}temporary
        dir=$(fixture "$project" "reflection-$lang")
        cp "sdk/test/fixtures/temporaryreflection/Program.$lang" "$dir/Program.$lang"
        for opt in true false; do
            if ! run_in "$dir" "reflection-$lang-$opt" build --no-incremental -p:Optimize="$opt" \
                -p:ZeroReflection=Automatic -p:ZeroDebugChecks=true -p:ZeroGuardPages=true -p:DefineConstants=CHECK_HEAP; then
                fail "$name" "$lang build with Optimize=$opt"; return
            fi
            LOG=$dir/result
            if ! (cd "$dir" && run_limited 40 "$LOG" "$(exe "bin/Debug/$TFM/$project")"); then
                fail "$name" "$lang execution with Optimize=$opt"; return
            fi
            without_cr "$LOG"
            if [ "$(grep -cx 'Tier = gold' "$LOG")" != 102 ] || [ "$(grep -cx 'Total = 42' "$LOG")" != 201 ] ||
                ! grep -qx 'reflection passed' "$LOG" || grep -q 'Color' "$LOG"; then
                fail "$name" "$lang output with Optimize=$opt"; return
            fi
            if [ "$lang" = cs ]; then
                cs=$dir
                cp "$dir/obj/Debug/$TFM/$project.dll" "$dir/original.dll"
            fi
            if run_in "$dir" "reflection-$lang-$opt-reject" build -p:ZeroReflection=Automatic \
                -p:ZeroBuildsNative=false -p:Optimize="$opt" -p:DefineConstants=REJECT; then
                fail "$name" "$lang accepted unsafe reflection with Optimize=$opt"; return
            fi
            # PrintAll must reject the newly registered retaining getter as well.
            for guard in BadGetter BadConstructor BadOutside BadInvoke BadArray BadSetter PrintAll \
                         BadBox BadDescriptor BadInstance BadLate; do
                code=ZERO036
                case "$guard" in BadBox|BadDescriptor|BadInstance|BadLate) code=ZERO035 ;; esac
                if ! grep -qi "$code: .*$guard " "$LOG"; then
                    fail "$name" "$lang expected $code for $guard with Optimize=$opt"; return
                fi
            done
        done
        # The leaking getter exists in both builds, but only Full registers it.
        if ! run_in "$dir" "reflection-$lang-auto" build -p:ZeroReflection=Automatic \
                -p:ZeroBuildsNative=false -p:DefineConstants=FULL_ONLY ||
           run_in "$dir" "reflection-$lang-full" build -p:ZeroReflection=Full \
                -p:ZeroBuildsNative=false -p:DefineConstants=FULL_ONLY ||
           ! grep -qi 'ZERO036: .*PrintAll ' "$LOG"; then
            fail "$name" "$lang did not check the runtime lookup against the selected types"; return
        fi
        if dotnet_target_usable; then
            if ! run_in "$dir" "reflection-$lang-dotnet" build -p:ZeroReflection=Automatic \
                -p:ZeroTarget=dotnet -p:ZeroDotnetTypes=Net -c Release ||
                ! dotnet "$dir/bin/Release/net11.0/$project.dll" > "$dir/dotnet.out" ||
                ! grep -q 'reflection passed' "$dir/dotnet.out"; then
                fail "$name" "$lang .NET 11 comparison"; return
            fi
        fi
    done
    LOG=$cs/modified.log
    local api=$ref/Zero.Reflection.dll input=$cs/generated.dll
    local refs=("$ref/BflatLib.dll" "$ref/System.Private.CoreLib.dll")
    if ! dotnet "$tool" reflect "$cs/original.dll" "$input" "$api" "${refs[@]}" > "$LOG" 2>&1 ||
       ! dotnet "$tool" check-temporary "$input" --references "${refs[@]}" "$api" >> "$LOG" 2>&1 ||
       ! dotnet fsi --reference:"$tools/Mono.Cecil.dll" --exec sdk/test/fixtures/temporaryreflection/Retain.fsx \
           "$api" "$input" "$cs" >> "$LOG" 2>&1; then
        fail "$name" "could not prepare altered libraries"; return
    fi
    for guard in GetValue Call Getter; do
        local program=$input
        local extra=$api
        if [ "$guard" = Getter ]; then program=$cs/Getter.dll; else extra=$cs/$guard.dll; fi
        if dotnet "$tool" check-temporary "$program" --references "${refs[@]}" "$api" "$extra" > "$LOG" 2>&1 ||
           ! grep -q 'ZERO036: .*unverified reflection factory' "$LOG"; then
            fail "$name" "accepted a retaining $guard"; return
        fi
    done
    pass "$name"
}

test_temporary_channels() {
    local name="temporary fiber channels and pipes" lang project dir opt guard code
    local tools=${NUGET_PACKAGES:-$HOME/.nuget/packages}/zerocsharp.sdk/$VERSION_FOLDER/payload/tools/zero-bitcode
    can_build "$name" || return
    for lang in cs fs; do
        project=${lang}temporary
        dir=$(fixture "$project" "channels-$lang")
        cp "sdk/test/fixtures/temporarychannels/Program.$lang" "$dir/Program.$lang"
        awk 'BEGIN { for (i=0; i<101; i++) print "123123123"; print "channels passed" }' > "$dir/expected"
        for opt in true false; do
            if ! run_in "$dir" "channels-$lang-$opt" build --no-incremental -p:Optimize="$opt" \
                -p:ZeroDebugChecks=true -p:ZeroGuardPages=true; then
                fail "$name" "$lang build with Optimize=$opt"; return
            fi
            LOG=$dir/result
            if ! (cd "$dir" && run_limited 40 "$LOG" "$(exe "bin/Debug/$TFM/$project")") ||
               ! same_output "$LOG" "$dir/expected" "$dir/diff"; then
                fail "$name" "$lang execution with Optimize=$opt"; return
            fi
            if run_in "$dir" "channels-$lang-$opt-reject" build -p:ZeroBuildsNative=false \
                -p:Optimize="$opt" -p:DefineConstants=REJECT; then
                fail "$name" "$lang accepted unsafe fiber groups with Optimize=$opt"; return
            fi
            for guard in Missing Branch Gap Yield Action Outer Arena Send Pre After Pipe Save Log Buffer Nested; do
                code=ZERO036
                case "$guard" in Save|Log|Pipe|Buffer|Nested) code=ZERO035 ;; esac
                local pattern="[Bb]ad$guard"
                # Optimized F# can inline a worker into the delegate.
                if [ "$guard" = Save ]; then pattern="($pattern|saveParent@[0-9]+.Invoke)"; fi
                if [ "$guard" = Log ]; then pattern="($pattern|saveEntries@[0-9]+[.]Invoke)"; fi
                if ! grep -Eq "$code: .*$pattern " "$LOG"; then
                    fail "$name" "$lang expected $code for $guard with Optimize=$opt"; return
                fi
            done
        done
    done
    local lib=$tools/../../ref/BflatLib.dll diagnostic
    LOG=$dir/modified.log
    if ! dotnet fsi --reference:"$tools/Mono.Cecil.dll" --exec \
        sdk/test/fixtures/temporarychannels/Retain.fsx "$lib" "$dir" > "$LOG" 2>&1; then
        fail "$name" "could not modify scheduler and pipe"; return
    fi
    for guard in RunUntil Yield Write; do
        diagnostic="ZERO035: .*saved"
        if [ "$guard" = RunUntil ]; then diagnostic="Cannot verify that Fiber.Run waits"; fi
        if [ "$guard" = Yield ]; then diagnostic="Cannot verify Fiber.Yield"; fi
        if dotnet "$tools/zero-bitcode.dll" temporary-contracts "$dir/$guard.dll" "$dir/new.txt" > "$LOG" 2>&1 ||
           ! grep -q "$diagnostic" "$LOG"; then
            fail "$name" "accepted a modified $guard"; return
        fi
    done
    pass "$name"
}

test_temporary_script() {
    local name="temporary ZeroScript price lookups" lang dir opt guard
    local payload="${NUGET_PACKAGES:-$HOME/.nuget/packages}/zerocsharp.sdk/$VERSION_FOLDER/payload"
    can_build "$name" || return
    for lang in cs fs; do
        dir=$(fixture temporaryscript "rule-$lang")
        for opt in true false; do
            if ! run_in "$dir" "rule-$lang-$opt" build "Rule.${lang}proj" --no-incremental \
                -p:Optimize="$opt" -p:ZeroDebugChecks=true -p:ZeroGuardPages=true; then
                fail "$name" "$lang build with Optimize=$opt"; return
            fi
            LOG=$dir/result
            if ! (cd "$dir" && run_limited 45 "$LOG" "$(exe "bin/Debug/$TFM/Rule")") ||
               ! grep -q 'prices passed' "$LOG"; then
                fail "$name" "$lang execution with Optimize=$opt"; return
            fi
            if run_in "$dir" "rule-$lang-$opt-reject" build "Rule.${lang}proj" -p:ZeroBuildsNative=false \
                -p:Optimize="$opt" -p:DefineConstants=REJECT; then
                fail "$name" "$lang accepted unsafe calls"; return
            fi
            for guard in '035: .*[Bb]adText .*after disposal' '036: .*[Bb]adOutput .*ldsflda' \
                '036: .*[Bb]adAsync .*ScriptEngine.RunAsync'; do
                if ! grep -q "ZERO$guard" "$LOG"; then
                    fail "$name" "$lang expected ZERO$guard with Optimize=$opt"; return
                fi
            done
        done
        cp "$payload/ref/System.Private.CoreLib.dll" "$dir/other.dll"
        printf '\0' >> "$dir/other.dll"
        LOG=$dir/conflict.log
        if dotnet "$payload/tools/zero-bitcode/zero-bitcode.dll" check-temporary \
            "$dir/bin/Debug/$TFM/Rule.dll" --references "$payload/ref/BflatLib.dll" \
            "$payload/ref/System.Private.CoreLib.dll" "$dir/other.dll" > "$LOG" 2>&1 ||
           ! grep -q 'ZERO036: .*[Pp]rice .*Int32.TryParse with an unverified core' "$LOG"; then
            fail "$name" "$lang ignored conflicting core libraries"; return
        fi
    done
    pass "$name"
}

test_temporary_cache() {
    local name="temporary memory cache" lang project dir opt guard
    local packages=${NUGET_PACKAGES:-$HOME/.nuget/packages}
    local payload=$packages/zerocsharp.sdk/$VERSION_FOLDER/payload
    local tools=$payload/tools/zero-bitcode
    local cache=$packages/zerocsharp.memorycache/$VERSION_FOLDER/lib/$TFM/ZeroCSharp.MemoryCache.dll
    can_build "$name" || return
    for lang in cs fs; do
        project=optional
        if [ "$lang" = fs ]; then project=optionalfs; fi
        dir=$(fixture "$project" "cache-$lang")
        cp "sdk/test/fixtures/temporarycache/Program.$lang" "$dir/Program.$lang"
        for opt in true false; do
            if ! run_in "$dir" "cache-$lang-$opt" build --no-incremental -p:Optimize="$opt" \
                -p:ZeroDebugChecks=true -p:ZeroGuardPages=true; then
                fail "$name" "$lang build with Optimize=$opt"; return
            fi
            LOG=$dir/result
            if ! (cd "$dir" && run_limited 40 "$LOG" "$(exe "bin/Debug/$TFM/$project")") ||
               ! grep -q 'cache passed' "$LOG"; then
                fail "$name" "$lang execution with Optimize=$opt"; return
            fi
            if run_in "$dir" "cache-$lang-$opt-reject" build -p:ZeroBuildsNative=false \
                -p:Optimize="$opt" -p:DefineConstants=REJECT; then
                fail "$name" "$lang accepted unsafe cache code"; return
            fi
            for guard in '035: .*[Bb]adText .*after disposal' '035: .*[Bb]adCache .*after disposal' \
                '036: .*[Bb]adOuter ' '036: .*[Bb]adMixed ' '036: .*[Bb]adKey ' '036: .*[Bb]adLookup ' '036: .*[Bb]adOptions '; do
                if ! grep -q "ZERO$guard" "$LOG"; then
                    fail "$name" "$lang expected ZERO$guard with Optimize=$opt"; return
                fi
            done
        done
    done
    LOG=$dir/modified.log
    if ! dotnet fsi --reference:"$tools/Mono.Cecil.dll" --exec \
        sdk/test/fixtures/temporarycache/KeepKey.fsx "$cache" "$dir/other.dll" > "$LOG" 2>&1; then
        fail "$name" "could not modify cache"; return
    fi
    for guard in other.dll other.dll.key other.dll.clock; do
        if dotnet "$tools/zero-bitcode.dll" temporary-contracts "$payload/ref/BflatLib.dll" \
            "$dir/new.txt" "$dir/$guard" > "$LOG" 2>&1 || ! grep -q 'ZERO035: Cannot verify MemoryCache' "$LOG"; then
            fail "$name" "accepted an unsafe cache ($guard)"; return
        fi
    done
    if dotnet "$tools/zero-bitcode.dll" temporary-loops "$dir/bin/Debug/$TFM/$project.dll" --diagnose-only \
        "$payload/ref/FSharp.Control.dll" "$payload/ref/BflatLib.dll" "$cache" "$dir/other.dll" > "$LOG" 2>&1 ||
       ! grep -q 'ZERO036: .*MemoryCacheOptions' "$LOG"; then
        fail "$name" "accepted conflicting cache references"; return
    fi
    pass "$name"
}

test_temporary_threads() {
    local name="temporary thread calls" lang project dir opt guard
    local tools=${NUGET_PACKAGES:-$HOME/.nuget/packages}/zerocsharp.sdk/$VERSION_FOLDER/payload/tools/zero-bitcode
    can_build "$name" || return
    for lang in cs fs; do
        project=${lang}temporary
        dir=$(fixture "$project" "threads-$lang")
        cp "sdk/test/fixtures/temporarythreads/Program.$lang" "$dir/Program.$lang"
        for opt in true false; do
            if ! run_in "$dir" "threads-$lang-$opt" build --no-incremental -p:Optimize="$opt" \
                -p:ZeroDebugChecks=true -p:ZeroGuardPages=true; then
                fail "$name" "$lang build with Optimize=$opt"; return
            fi
            LOG=$dir/result
            if ! (cd "$dir" && run_limited 40 "$LOG" "$(exe "bin/Debug/$TFM/$project")") ||
               ! grep -q 'threads passed' "$LOG" || grep -qi unobserved "$LOG"; then
                fail "$name" "$lang execution with Optimize=$opt"; return
            fi
            if run_in "$dir" "threads-$lang-$opt-reject" build -p:ZeroBuildsNative=false \
                -p:Optimize="$opt" -p:DefineConstants=REJECT; then
                fail "$name" "$lang accepted unsafe thread calls"; return
            fi
            if ! grep -q "ZERO035: .*[Bb]adKeep .*through field 'kept'" "$LOG"; then
                fail "$name" "$lang kept the worker task with Optimize=$opt"; return
            fi
            for guard in Drop Skip Other Store Worker Source Publish; do
                if ! grep -q "ZERO036: .*[Bb]ad$guard " "$LOG"; then
                    fail "$name" "$lang expected ZERO036 for $guard with Optimize=$opt"; return
                fi
            done
        done
    done
    LOG=$dir/modified.log
    if ! dotnet fsi --reference:"$tools/Mono.Cecil.dll" --exec \
        sdk/test/fixtures/temporarythreads/SkipWait.fsx "$tools/../../ref/BflatLib.dll" "$dir/other.dll" > "$LOG" 2>&1; then
        fail "$name" "could not modify Task.Result"; return
    fi
    if dotnet "$tools/zero-bitcode.dll" temporary-contracts "$dir/other.dll" "$dir/new.txt" > "$LOG" 2>&1 ||
       ! grep -q 'Cannot verify thread completion through .*Task' "$LOG"; then
        fail "$name" "accepted a result that bypasses Wait"; return
    fi
    pass "$name"
}

test_temporary_waits() {
    local name="temporary fiber waits and timeouts" lang project dir opt guard code
    local tools=${NUGET_PACKAGES:-$HOME/.nuget/packages}/zerocsharp.sdk/$VERSION_FOLDER/payload/tools/zero-bitcode
    can_build "$name" || return
    for lang in cs fs; do
        project=${lang}temporary
        dir=$(fixture "$project" "waits-$lang")
        cp "sdk/test/fixtures/temporarywaits/Program.$lang" "$dir/Program.$lang"
        for opt in true false; do
            if ! run_in "$dir" "waits-$lang-$opt" build --no-incremental -p:Optimize="$opt" \
                -p:ZeroDebugChecks=true -p:ZeroGuardPages=true; then
                fail "$name" "$lang build with Optimize=$opt"; return
            fi
            LOG=$dir/result
            if ! (cd "$dir" && run_limited 40 "$LOG" "$(exe "bin/Debug/$TFM/$project")") ||
               ! grep -q 'waits passed' "$LOG" || grep -qi unobserved "$LOG" ||
               [ "$(grep -c 'gave up' "$LOG")" != 2 ] || ! grep -q 'news page' "$LOG" ||
               ! grep -q 'toast for table 4: ready' "$LOG" || ! grep -q 'tea for table 4: ready' "$LOG"; then
                fail "$name" "$lang execution with Optimize=$opt"; return
            fi
            if run_in "$dir" "waits-$lang-$opt-reject" build -p:ZeroBuildsNative=false \
                -p:Optimize="$opt" -p:DefineConstants=REJECT; then
                fail "$name" "$lang accepted unsafe waits with Optimize=$opt"; return
            fi
            for guard in Delay Wait Race Source Register Outer Async Provider Save After; do
                code=ZERO036
                case "$guard" in Save|After) code=ZERO035 ;; esac
                if ! grep -q "$code: .*[Bb]ad$guard " "$LOG"; then
                    fail "$name" "$lang expected $code for $guard with Optimize=$opt"; return
                fi
            done
        done
    done
    local lib=$tools/../../ref/BflatLib.dll diagnostic
    LOG=$dir/modified.log
    if ! dotnet fsi --reference:"$tools/Mono.Cecil.dll" --exec \
        sdk/test/fixtures/temporarywaits/Retain.fsx "$lib" "$dir" > "$LOG" 2>&1; then
        fail "$name" "could not modify wait methods"; return
    fi
    for guard in Dispose Unlink Register WaitForNextTick; do
        diagnostic="ZERO035: .*saved"
        case "$guard" in Dispose|Unlink) diagnostic="Cannot verify cancellation callback removal" ;; esac
        if dotnet "$tools/zero-bitcode.dll" temporary-contracts "$dir/$guard.dll" "$dir/new.txt" > "$LOG" 2>&1 ||
           ! grep -q "$diagnostic" "$LOG"; then
            fail "$name" "accepted a retaining $guard"; return
        fi
    done
    pass "$name"
}

test_temporary_compression() {
    local name="temporary compression and ZIP files" lang project dir opt guard code kind
    local packages=${NUGET_PACKAGES:-$HOME/.nuget/packages}
    local payload=$packages/zerocsharp.sdk/$VERSION_FOLDER/payload
    local tools=$payload/tools/zero-bitcode
    local lib=$packages/zerocsharp.compression/$VERSION_FOLDER/lib/$TFM/ZeroCSharp.Compression.dll
    can_build "$name" || return
    for lang in cs fs; do
        project=${lang}temporary
        dir=$(fixture "$project" "compression-$lang")
        cp "sdk/test/fixtures/temporarycompression/Program.$lang" "$dir/Program.$lang"
        sed -i.bak 's|</Project>|<ItemGroup><PackageReference Include="ZeroCSharp.Compression" Version="$(ZeroSdkVersion)" /></ItemGroup></Project>|' \
            "$dir/$project.${lang}proj"
        for opt in true false; do
            if ! run_in "$dir" "compression-$lang-$opt" build --no-incremental -p:Optimize="$opt" \
                -p:ZeroDebugChecks=true -p:ZeroGuardPages=true; then
                fail "$name" "$lang build with Optimize=$opt"; return
            fi
            # ZipArchiveMode.Create and ExtractToFile need fresh paths.
            mkdir "$dir/$opt"
            LOG=$dir/result
            if ! (cd "$dir/$opt" && run_limited 90 "$LOG" "$(exe "../bin/Debug/$TFM/$project")"); then
                fail "$name" "$lang execution with Optimize=$opt"; return
            fi
            if ! same_output "$LOG" "sdk/test/fixtures/temporarycompression/expected.txt" "$dir/diff"; then
                fail "$name" "$lang output with Optimize=$opt: $(cat "$dir/diff")"; return
            fi
            if [ "$opt" = true ]; then
                cp "$lib" "$dir/other.dll"
                printf '\0' >> "$dir/other.dll"
                LOG=$dir/conflict.log
                if dotnet "$tools/zero-bitcode.dll" check-temporary "$dir/bin/Debug/$TFM/$project.dll" \
                    --references "$payload/ref/BflatLib.dll" "$lib" "$dir/other.dll" > "$LOG" 2>&1 ||
                   ! grep -q 'ZERO036: .*[Pp]ack ' "$LOG" || ! grep -q 'ZERO036: .*[Ll]istZip ' "$LOG"; then
                    fail "$name" "$lang accepted conflicting compression libraries"; return
                fi
            fi
            if run_in "$dir" "compression-$lang-$opt-reject" build -p:ZeroBuildsNative=false \
                -p:Optimize="$opt" -p:DefineConstants=REJECT; then
                fail "$name" "$lang accepted unsafe code with Optimize=$opt"; return
            fi
            for guard in Save Name List Result Outer Copy Archive Entry Mixed; do
                code=ZERO036
                case "$guard" in Save|Name|List|Result) code=ZERO035 ;; esac
                if ! grep -q "$code: .*[Bb]ad$guard " "$LOG"; then
                    fail "$name" "$lang expected $code for $guard with Optimize=$opt"; return
                fi
            done
        done
    done
    LOG=$dir/modified.log
    if ! dotnet fsi --reference:"$tools/Mono.Cecil.dll" --exec \
        sdk/test/fixtures/temporarycompression/Retain.fsx "$lib" "$dir" > "$LOG" 2>&1; then
        fail "$name" "could not modify compression library"; return
    fi
    for kind in CompressionStream ZipArchiveEntry; do
        if dotnet "$tools/zero-bitcode.dll" temporary-contracts "$payload/ref/BflatLib.dll" \
            "$dir/new.txt" "$dir/$kind.dll" > "$LOG" 2>&1 || ! grep -q 'ZERO035: .*saved' "$LOG"; then
            fail "$name" "accepted a retaining $kind"; return
        fi
    done
    pass "$name"
}

test_temporary_database() {
    local name="temporary database commands" lang project dir opt guard code cases lib
    local packages=${NUGET_PACKAGES:-$HOME/.nuget/packages}
    local payload=$packages/zerocsharp.sdk/$VERSION_FOLDER/payload
    local data=$packages/zerocsharp.data/$VERSION_FOLDER/lib/$TFM/ZeroCSharp.Data.dll
    local sqlite=$packages/zerocsharp.data.sqlite/$VERSION_FOLDER/lib/$TFM/ZeroCSharp.Data.Sqlite.dll
    local pg=$packages/zerocsharp.data.postgresql/$VERSION_FOLDER/lib/$TFM/ZeroCSharp.Data.PostgreSql.dll
    can_build "$name" || return
    case "$HOST_OS" in
        Darwin) if [ -z "${ZeroLibraryPath:-}" ] &&
                   { [ ! -f /opt/homebrew/opt/sqlite/lib/libsqlite3.dylib ] ||
                     [ ! -f /opt/homebrew/opt/libpq/lib/libpq.dylib ]; }; then
                    skip "$name" "install sqlite and libpq with Homebrew"; return
                fi
                local ZeroLibraryPath=${ZeroLibraryPath:-"/opt/homebrew/opt/sqlite/lib;/opt/homebrew/opt/libpq/lib"}
                export ZeroLibraryPath ;;
        Linux)  if [ -z "${ZeroLibraryPath:-}" ]; then
                    for lib in sqlite3 pq; do
                        if ! compgen -G "/usr/lib/*/lib$lib.so" >/dev/null && [ ! -e "/usr/lib64/lib$lib.so" ]; then
                            skip "$name" "install libsqlite3-dev and libpq-dev"; return
                        fi
                    done
                fi ;;
        *) skip "$name" "needs Linux or macOS"; return ;;
    esac
    for lang in cs fs; do
        project=database
        if [ "$lang" = fs ]; then project=databasefs; fi
        dir=$(fixture "$project" "temporary-data-$lang")
        cp "sdk/test/fixtures/temporarydatabase/Program.$lang" "$dir/Program.$lang"
        # Compile both providers in the same program.
        sed -i.bak 's/PackageReference Condition="[^"]*"/PackageReference/' "$dir/$project.${lang}proj"
        for opt in true false; do
            if ! run_in "$dir" "database-$lang-$opt" build --no-incremental -p:Optimize="$opt" \
                -p:ZeroDebugChecks=true -p:ZeroGuardPages=true; then
                fail "$name" "$lang build with Optimize=$opt"; return
            fi
            LOG=$dir/result
            if ! (cd "$dir" && run_limited 90 "$LOG" "bin/Debug/$TFM/$project") ||
               ! grep -q "SQLite passed" "$LOG" ||
               { [ -n "${ZERO_TEST_POSTGRES:-}" ] && ! grep -q "PostgreSQL passed" "$LOG"; }; then
                fail "$name" "$lang execution with Optimize=$opt"; return
            fi
            # An earlier valid reference must not mask a renamed DLL with the same identity.
            if [ "$opt" = true ]; then
                for lib in "$data" "$sqlite" "$pg"; do
                    cp "$lib" "$dir/other.dll"
                    printf '\0' >> "$dir/other.dll"
                    LOG=$dir/conflict.log
                    if dotnet "$payload/tools/zero-bitcode/zero-bitcode.dll" check-temporary \
                        "$dir/bin/Debug/$TFM/$project.dll" --references "$payload/ref/BflatLib.dll" \
                        "$data" "$sqlite" "$pg" "$dir/other.dll" > "$LOG" 2>&1 ||
                       ! grep -q 'ZERO036: .*[Cc]ountItems ' "$LOG"; then
                        fail "$name" "$lang ignored conflicting $lib"; return
                    fi
                done
            fi
            if run_in "$dir" "database-$lang-$opt-reject" build -p:ZeroBuildsNative=false \
                -p:Optimize="$opt" -p:DefineConstants=REJECT; then
                fail "$name" "$lang accepted unsafe database code with Optimize=$opt"; return
            fi
            cases="Save Text Owner Base Async Reader Tx Parameter"
            if [ "$lang" = cs ]; then cases="$cases Replace"; fi
            for guard in $cases; do
                code=ZERO036
                case "$guard" in Save|Text) code=ZERO035 ;; esac
                if ! grep -q "$code: .*[Bb]ad$guard " "$LOG"; then
                    fail "$name" "$lang expected $code for $guard with Optimize=$opt"; return
                fi
            done
        done
    done
    local tools=$payload/tools/zero-bitcode diagnostic
    LOG=$dir/modified.log
    if ! dotnet fsi --reference:"$tools/Mono.Cecil.dll" --exec \
        sdk/test/fixtures/temporarydatabase/Retain.fsx "$data" "$dir" > "$LOG" 2>&1; then
        fail "$name" "could not modify the database library"; return
    fi
    for lib in DbDataReader DbTransaction ReversedGuard SkipClear; do
        diagnostic="ZERO035: .*saved"
        if [ "$lib" != DbDataReader ]; then diagnostic="Cannot verify cleanup"; fi
        if dotnet "$tools/zero-bitcode.dll" temporary-contracts "$payload/ref/BflatLib.dll" \
            "$dir/new.txt" "$dir/$lib.dll" "$sqlite" "$pg" > "$LOG" 2>&1 ||
           ! grep -q "$diagnostic" "$LOG"; then
            fail "$name" "accepted a retaining $lib"; return
        fi
    done
    pass "$name"
    if [ -z "${ZERO_TEST_POSTGRES:-}" ]; then
        skip "temporary PostgreSQL execution" "set ZERO_TEST_POSTGRES to a disposable database"
    fi
}

test_temporary_arrays() {
    local name="temporary arrays, lists and numeric spans" lang project dir opt guard config how
    local payload="${NUGET_PACKAGES:-$HOME/.nuget/packages}/zerocsharp.sdk/$VERSION_FOLDER/payload"
    can_build "$name" || return
    for lang in cs fs; do
        project=${lang}temporary
        dir=$(fixture "$project" "arrays-$lang")
        cp "sdk/test/fixtures/temporaryarrays/Program.$lang" "$dir/Program.$lang"
        # Release: only there do two loops share a local.
        for opt in true false release; do
            config=Debug how=-p:Optimize=$opt
            [ "$opt" != release ] || config=Release how=-p:Configuration=Release
            if ! run_in "$dir" "arrays-$lang-$opt" build --no-incremental "$how" \
                -p:ZeroDebugChecks=true -p:ZeroGuardPages=true; then
                fail "$name" "$lang build with Optimize=$opt"; return
            fi
            LOG=$dir/result
            if ! (cd "$dir" && run_limited 45 "$LOG" "$(exe "bin/$config/$TFM/$project")") ||
               ! grep -q '^arrays passed' "$LOG"; then
                fail "$name" "$lang execution with Optimize=$opt"; return
            fi
            if run_in "$dir" "arrays-$lang-$opt-reject" build -p:ZeroBuildsNative=false \
                "$how" -p:DefineConstants=REJECT; then
                fail "$name" "$lang accepted an escaping array or span"; return
            fi
            for guard in Bits Copy Span; do
                if ! grep -q "ZERO035: .*[Bb]ad$guard .*after disposal" "$LOG"; then
                    fail "$name" "$lang expected ZERO035 for $guard with Optimize=$opt"; return
                fi
            done
            for guard in 'OuterList .*a list element' 'EitherList .*a list element' 'InnerList .*a list element' \
                'ListItem .*after disposal' 'ListSave .*saved' \
                'EachSave .*saved' 'EachAdd .*a list element' 'EachInner .*a list element' \
                'EachItem .*after disposal'; do
                if ! grep -q "ZERO035: .*[Bb]ad$guard" "$LOG"; then
                    fail "$name" "$lang expected ZERO035 for bad$guard with Optimize=$opt"; return
                fi
            done
            # The enumerator itself, and helpers with a finally: C# only.
            [ "$lang" = fs ] || for guard in '035: .*BadEachHelper .*after disposal' '035: .*BadEachWalker .*walker' \
                '035: .*BadEachRound .*after disposal' '035: .*BadEachLater .*after disposal' \
                '035: .*BadSometimes .*after disposal' '035: .*BadNextRound .*after disposal' \
                '035: .*BadFinallySometimes .*after disposal' '035: .*BadFinallyReads .*after disposal' \
                '035: .*BadFinallyInner .*after disposal' '035: .*BadFinallyCatch .*after disposal' \
                '035: .*BadFinallyWithin .*after disposal' '035: .*BadFinallyReturn .*after disposal' \
                '035: .*BadCatchInFinally .*after disposal' \
                '035: .*BadReference .*after disposal' '036: .*BadEachFinally .*CountAndSave'; do
                if ! grep -q "ZERO$guard" "$LOG"; then
                    fail "$name" "expected ZERO$guard with Optimize=$opt"; return
                fi
            done
            if ! grep -q 'ZERO036: .*[Bb]adStrings .*RuntimeHelpers.GetSubArray' "$LOG"; then
                fail "$name" "$lang accepted a reference array with Optimize=$opt"; return
            fi
        done
        cp "$payload/ref/System.Private.CoreLib.dll" "$dir/other.dll"
        printf '\0' >> "$dir/other.dll"
        LOG=$dir/conflict.log
        if dotnet "$payload/tools/zero-bitcode/zero-bitcode.dll" check-temporary \
            "$dir/bin/Debug/$TFM/$project.dll" --references "$payload/ref/BflatLib.dll" \
            "$payload/ref/System.Private.CoreLib.dll" "$dir/other.dll" > "$LOG" 2>&1; then
            fail "$name" "$lang accepted conflicting core libraries"; return
        fi
        for guard in '[Cc]ountBelow' '[Cc]heckCopy' '[Cc]loserToKitten' '[Hh]ighest'; do
            if ! grep -q "ZERO036: .*$guard " "$LOG"; then
                fail "$name" "$lang ignored conflicting core libraries in $guard"; return
            fi
        done
    done
    pass "$name"
}

test_temporary_tensors() {
    local name="temporary tensor views and results" lang project dir opt guard code cases i
    local payload="${NUGET_PACKAGES:-$HOME/.nuget/packages}/zerocsharp.sdk/$VERSION_FOLDER/payload"
    can_build "$name" || return
    for lang in cs fs; do
        project=${lang}temporary
        dir=$(fixture "$project" "tensors-$lang")
        cp "sdk/test/fixtures/temporarytensors/Program.$lang" "$dir/Program.$lang"
        for i in 1 2 3; do
            cat sdk/test/fixtures/temporarytensors/expected.txt
        done > "$dir/expected"
        for opt in true false; do
            if ! run_in "$dir" "tensors-$lang-$opt" build --no-incremental -p:Optimize="$opt" \
                -p:ZeroDebugChecks=true -p:ZeroGuardPages=true; then
                fail "$name" "$lang build with Optimize=$opt"; return
            fi
            LOG=$dir/result
            if ! (cd "$dir" && run_limited 60 "$LOG" "$(exe "bin/Debug/$TFM/$project")"); then
                fail "$name" "$lang execution with Optimize=$opt"; return
            fi
            if ! same_output "$LOG" "$dir/expected" "$dir/diff"; then
                fail "$name" "$lang output with Optimize=$opt: $(cat "$dir/diff")"; return
            fi
            if run_in "$dir" "tensors-$lang-$opt-reject" build -p:ZeroBuildsNative=false \
                -p:Optimize="$opt" -p:DefineConstants=REJECT; then
                fail "$name" "$lang accepted unsafe tensor code with Optimize=$opt"; return
            fi
            cases="Save Return Mask Outer Late Text Wrap Choice Type"
            if [ "$lang" = cs ]; then cases="$cases Cached"; fi
            for guard in $cases; do
                code=ZERO035
                if [ "$guard" = Type ]; then code=ZERO036; fi
                if ! grep -q "$code: .*[Bb]ad$guard " "$LOG"; then
                    fail "$name" "$lang expected $code for $guard with Optimize=$opt"; return
                fi
            done
        done
        # Same assembly identity and APIs, different bytes under another name.
        # The real core first must not hide the conflict.
        cp "$payload/ref/System.Private.CoreLib.dll" "$dir/other.dll"
        printf '\0' >> "$dir/other.dll"
        LOG=$dir/conflict.log
        if dotnet "$payload/tools/zero-bitcode/zero-bitcode.dll" check-temporary \
            "$dir/bin/Debug/$TFM/$project.dll" --references "$payload/ref/BflatLib.dll" \
            "$payload/ref/System.Private.CoreLib.dll" "$dir/other.dll" > "$LOG" 2>&1 ||
           ! grep -q 'ZERO036: .*[Hh]alfSum ' "$LOG"; then
            fail "$name" "$lang ignored a conflicting core library"; return
        fi
    done
    pass "$name"
}

test_temporary_processes() {
    local name="synchronous temporary processes" lang project dir opt guard code i
    can_build "$name" || return
    for lang in cs fs; do
        project=${lang}temporary
        dir=$(fixture "$project" "processes-$lang")
        cp "sdk/test/fixtures/temporaryprocesses/Program.$lang" "$dir/Program.$lang"
        for i in 1 2 3 4 5; do
            printf 'a b\nHELLO\nWORLD\nerror: problem\nAda\nPIPE\n'
        done > "$dir/expected"
        for opt in true false; do
            if ! run_in "$dir" "processes-$lang-$opt" build --no-incremental -p:Optimize="$opt" \
                -p:ZeroDebugChecks=true -p:ZeroGuardPages=true; then
                fail "$name" "$lang build with Optimize=$opt"; return
            fi
            LOG=$dir/result
            if ! (cd "$dir" && run_limited 60 "$LOG" "$(exe "bin/Debug/$TFM/$project")"); then
                fail "$name" "$lang execution with Optimize=$opt"; return
            fi
            if ! same_output "$LOG" "$dir/expected" "$dir/diff"; then
                fail "$name" "$lang output with Optimize=$opt: $(cat "$dir/diff")"; return
            fi
            if run_in "$dir" "processes-$lang-$opt-reject" build -p:ZeroBuildsNative=false \
                -p:Optimize="$opt" -p:DefineConstants=REJECT; then
                fail "$name" "$lang accepted unsafe process code with Optimize=$opt"; return
            fi
            for guard in Save Return Line Pipe Arguments Info Outer Input Handle Async Alias; do
                case "$guard" in
                    Save|Return|Line|Pipe) code=ZERO035 ;;
                    *) code=ZERO036 ;;
                esac
                if ! grep -q "$code: .*[Bb]ad$guard " "$LOG"; then
                    fail "$name" "$lang expected $code for $guard with Optimize=$opt"; return
                fi
            done
        done
    done
    check_temporary_contracts "$name" processes temporaryprocesses/RetainProcess.fsx \
        Capture Dispose Directory Environment Output Lines Pipe Start Close Wait Arguments Stream Flush Writer || return
    pass "$name"
}

test_temporary_network() {
    local name="temporary sockets and DNS" lang project dir opt guard expect
    can_build "$name" || return
    for lang in cs fs; do
        project=${lang}temporary
        dir=$(fixture "$project" "network-$lang")
        cp "sdk/test/fixtures/temporarynetwork/Program.$lang" "$dir/Program.$lang"
        for opt in true false; do
            if ! run_in "$dir" "network-$lang-$opt" build --no-incremental -p:Optimize="$opt" \
                -p:ZeroDebugChecks=true -p:ZeroGuardPages=true; then
                fail "$name" "$lang build with Optimize=$opt"; return
            fi
            LOG=$dir/result
            if ! (cd "$dir" && run_limited 45 "$LOG" "$(exe "bin/Debug/$TFM/$project")") ||
               [ "$(tr -d '\r' < "$LOG")" != $'hello\nno connection\n127.0.0.1\n::1' ]; then
                fail "$name" "$lang execution with Optimize=$opt"; return
            fi
            if run_in "$dir" "network-$lang-$opt-reject" build -p:ZeroBuildsNative=false \
                -p:Optimize="$opt" -p:DefineConstants=REJECT; then
                fail "$name" "$lang accepted unsafe socket operations with Optimize=$opt"; return
            fi
            for guard in Address Text Alias Socket Stream Client Error Throw Endpoint TimedEndpoint TimedSocket Outer Async; do
                case "$guard" in
                    Throw) expect='ZERO036: .*[Bb]adThrow .*Refused.ctor' ;;
                    Alias) expect='ZERO036: .*[Bb]adAlias .*Object.ToString' ;;
                    Endpoint|TimedEndpoint|TimedSocket) expect="ZERO036: .*[Bb]ad$guard .*TryConnect" ;;
                    Outer) expect='ZERO036: .*[Bb]adOuter .*TcpClient.GetStream' ;;
                    Async) expect='ZERO036: .*[Bb]adAsync .*TcpClient.ConnectAsync' ;;
                    *) expect="ZERO035: .*[Bb]ad$guard .*after disposal" ;;
                esac
                if ! grep -q "$expect" "$LOG"; then
                    fail "$name" "$lang expected $expect with Optimize=$opt"; return
                fi
            done
        done
    done
    check_temporary_contracts "$name" network temporarynetwork/Retain.fsx \
        Lookup BeginLookup Address Family Connect TimedConnect Dispose Stream Write Read \
        AcceptClient TryAccept ReadArray WriteArray StreamDispose StreamClose \
        TlsCtor Handshake TlsDispose TlsRead TlsWrite Host Run || return
    pass "$name"
}

test_temporary_tls() {
    check_temporary_crypto tls "temporary TLS connections"
}

test_temporary_certificates() {
    check_temporary_crypto certificates "temporary certificate checks"
}

test_temporary_crypto() {
    check_temporary_crypto crypto "temporary cryptography examples"
}

check_temporary_crypto() {
    local kind=$1 name=$2 lang project dir opt guard expect guards script=temporary-tls.py
    if ! command -v python3 >/dev/null || ! openssl version 2>/dev/null | grep -Eq '^OpenSSL [34]\.' ||
       [ "$HOST_OS" = Windows ]; then
        skip "$name" "needs Python 3 and OpenSSL 3 or 4 on Unix"; return
    fi
    can_build "$name" || return
    if [ "$kind" = crypto ]; then
        script=temporary-crypto.py
        guards="Mac Random Hex File Rsa Cipher Import Outer"
    elif [ "$kind" = certificates ]; then
        guards="Certificate Store Issuer Purpose Policy Error"
    else
        guards="Error Line Stream Options Callback"
    fi
    for lang in cs fs; do
        project=${lang}temporary
        dir=$(fixture "$project" "$kind-$lang")
        cp "sdk/test/fixtures/temporary$kind/Program.$lang" "$dir/Program.$lang"
        for opt in true false; do
            if ! run_in "$dir" "$kind-$lang-$opt" build --no-incremental -p:Optimize="$opt" \
                -p:ZeroDebugChecks=true -p:ZeroGuardPages=true; then
                fail "$name" "$lang build with Optimize=$opt"; return
            fi
            LOG=$dir/result
            if ! python3 "sdk/test/$script" "$(exe "$dir/bin/Debug/$TFM/$project")" "$kind" > "$LOG" 2>&1; then
                fail "$name" "$lang execution with Optimize=$opt"; return
            fi
            if run_in "$dir" "$kind-$lang-$opt-reject" build -p:ZeroBuildsNative=false \
                -p:Optimize="$opt" -p:DefineConstants=REJECT; then
                fail "$name" "$lang accepted unsafe $kind operations with Optimize=$opt"; return
            fi
            for guard in $guards; do
                case "$guard" in
                    Import) expect='ZERO036: .*[Bb]adImport .*ImportSubjectPublicKeyInfo' ;;
                    Outer) expect='ZERO036: .*[Bb]adOuter .*ChaCha20Poly1305.Encrypt' ;;
                    Issuer|Purpose) expect="ZERO036: .*[Bb]ad$guard .*Collection.Add" ;;
                    Policy) expect='ZERO036: .*[Bb]adPolicy .*set_ChainPolicy' ;;
                    Stream) expect='ZERO036: .*[Bb]adStream .*SslStream.ctor' ;;
                    Options) expect='ZERO036: .*[Bb]adOptions .*TryAuthenticateAsClient' ;;
                    Callback) expect='ZERO036: .*[Bb]adCallback .*RemoteCertificateValidationCallback' ;;
                    *) expect="ZERO035: .*[Bb]ad$guard .*after disposal" ;;
                esac
                if ! grep -q "$expect" "$LOG"; then
                    fail "$name" "$lang expected $expect with Optimize=$opt"; return
                fi
            done
        done
    done
    if [ "$kind" = crypto ]; then
        check_temporary_contracts "$name" crypto temporarycrypto/Retain.fsx \
            Mac Compare Random Encrypt Decrypt CipherDispose Import Verify RsaDispose File core/Hex || return
        local payload="${NUGET_PACKAGES:-$HOME/.nuget/packages}/zerocsharp.sdk/$VERSION_FOLDER/payload"
        for lang in cs fs; do
            project=${lang}temporary
            LOG="$WORK/crypto-$lang/conflict.log"
            if dotnet "$payload/tools/zero-bitcode/zero-bitcode.dll" check-temporary \
                "$WORK/crypto-$lang/bin/Debug/$TFM/$project.dll" --references "$payload/ref/BflatLib.dll" \
                "$payload/ref/System.Private.CoreLib.dll" "$WORK/crypto-contracts/core/System.Private.CoreLib.dll" > "$LOG" 2>&1 ||
               ! grep -q 'ZERO036: .*[Pp]rintRequestId .*Convert.ToHexString' "$LOG"; then
                fail "$name" "$lang ignored conflicting core libraries"; return
            fi
        done
    elif [ "$kind" = certificates ]; then
        check_temporary_contracts "$name" certificates temporarycertificates/Retain.fsx \
            Read Der Host CertificateDispose Build ChainDispose Issuer Purpose Roots || return
    fi
    pass "$name"
}

test_temporary_file_operations() {
    local name="temporary file operations and metadata" lang project dir opt guard expect
    can_build "$name" || return
    for lang in cs fs; do
        project=${lang}temporary
        dir=$(fixture "$project" "fileops-$lang")
        cp "sdk/test/fixtures/temporaryfileops/Program.$lang" "$dir/Program.$lang"
        for opt in true false; do
            if ! run_in "$dir" "fileops-$lang-$opt" build --no-incremental -p:Optimize="$opt" \
                -p:ZeroDebugChecks=true -p:ZeroGuardPages=true; then
                fail "$name" "$lang build with Optimize=$opt"; return
            fi
            LOG=$dir/result
            # The filesystem supplies the UTC timestamp. Check its shape
            # and the file size for the warm-up and all 100 rounds.
            if ! (cd "$dir" && run_limited 45 "$LOG" "$(exe "bin/Debug/$TFM/$project")") ||
               ! awk '{
                    sub(/\r$/, "")
                    if (NR % 2 && $0 != "notes.txt: 6 bytes") exit 1
                    if (!(NR % 2) && !/^[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9] [0-9][0-9]:[0-9][0-9]$/) exit 1
                } END { if (NR != 202) exit 1 }' "$LOG"; then
                fail "$name" "$lang execution with Optimize=$opt"; return
            fi
            if run_in "$dir" "fileops-$lang-$opt-reject" build -p:ZeroBuildsNative=false \
                -p:Optimize="$opt" -p:DefineConstants=REJECT; then
                fail "$name" "$lang accepted unsafe file operations with Optimize=$opt"; return
            fi
            for guard in Info Name Path Date Merge; do
                case "$guard" in
                    Path) expect='ZERO035: .*[Bb]adPath .*saved' ;;
                    Merge) expect='ZERO036: .*[Bb]adMerge .*FileInfo.get_Length' ;;
                    *) expect="ZERO035: .*[Bb]ad$guard .*after disposal" ;;
                esac
                if ! grep -q "$expect" "$LOG"; then
                    fail "$name" "$lang expected $expect with Optimize=$opt"; return
                fi
            done
        done
    done
    check_temporary_contracts "$name" fileops temporaryfileops/Retain.fsx \
        Copy Move Delete Transfer CheckPath Constructor Base Refresh Name Date || return
    pass "$name"
}

# Console.ReadLine and Console.Read read standard input for a warm-up round
# and 100 measured ones, then the end of the input.
test_temporary_console() {
    local name="temporary console input" lang project dir opt guard inlined
    local fixtures=sdk/test/fixtures/temporaryconsole
    can_build "$name" || return
    for lang in cs fs; do
        project=${lang}temporary
        dir=$(fixture "$project" "console-$lang")
        cp "$fixtures/Program.$lang" "$dir/Program.$lang"
        : > "$dir/input"
        : > "$dir/expected"
        for _ in $(seq 101); do
            cat "$fixtures/input.txt" >> "$dir/input"
            cat "$fixtures/expected.txt" >> "$dir/expected"
        done
        echo "Your name? 0 dishes, 0" >> "$dir/expected"
        for opt in true false; do
            # An F# temporary { } is only allowed where the compiler inlines it.
            inlined=()
            if [ "$lang-$opt" = fs-true ]; then inlined=(-p:DefineConstants=INLINED); fi
            if ! run_in "$dir" "console-$lang-$opt" build --no-incremental -p:Optimize="$opt" \
                -p:ZeroDebugChecks=true -p:ZeroGuardPages=true ${inlined[@]+"${inlined[@]}"}; then
                fail "$name" "$lang build with Optimize=$opt"; return
            fi
            LOG=$dir/result
            if ! (cd "$dir" && run_limited 30 "$LOG" bash -c 'exec "$0" < input' "$(exe "bin/Debug/$TFM/$project")") ||
               ! same_output "$LOG" "$dir/expected" "$dir/diff"; then
                fail "$name" "$lang execution with Optimize=$opt"; return
            fi
            if run_in "$dir" "console-$lang-$opt-reject" build -p:ZeroBuildsNative=false \
                -p:Optimize="$opt" -p:DefineConstants=REJECT; then
                fail "$name" "$lang kept console input with Optimize=$opt"; return
            fi
            for guard in 'Return .*after disposal' 'Save .*saved' 'Array .*an array element' \
                'Word .*saved' 'Late .*after disposal'; do
                if ! grep -q "ZERO035: .*[Bb]ad$guard" "$LOG"; then
                    fail "$name" "$lang expected ZERO035 for bad$guard with Optimize=$opt"; return
                fi
            done
            for guard in 'Line.*Console.ReadLine' 'Char.*Console.Read\.'; do
                if [ "$lang" = cs ] && ! grep -q "ZERO036: .*BadAsync$guard" "$LOG"; then
                    fail "$name" "expected ZERO036 for BadAsync$guard with Optimize=$opt"; return
                fi
            done
        done
    done
    check_temporary_contracts "$name" console temporaryconsole/Retain.fsx Line Builder Buffer || return
    pass "$name"
}

# F#'s printf, printfn and sprintf: a warm-up round and 100 measured ones.
test_temporary_printf() {
    local name="temporary F# printf" dir opt guard inlined method
    local fixtures=sdk/test/fixtures/temporaryprintf
    can_build "$name" || return
    dir=$(fixture fstemporary printf-fs)
    cp "$fixtures/Program.fs" "$dir/Program.fs"
    awk '{print; line[NR]=$0} END {for(i=0;i<100;i++) for(j=1;j<=NR;j++) print line[j]
        print "before 5\nin 1\n1 1 b\nin 2\n2 2 b\nagain 5\nafter 5\n5 5 a5 c\nbuilt 3"}' \
        "$fixtures/expected.txt" > "$dir/expected"
    for opt in true false; do
        # A temporary { } is only allowed where the compiler inlines it.
        inlined=()
        if [ "$opt" = true ]; then inlined=(-p:DefineConstants=INLINED); fi
        if ! run_in "$dir" "printf-$opt" build --no-incremental -p:Optimize="$opt" \
            -p:ZeroDebugChecks=true -p:ZeroGuardPages=true ${inlined[@]+"${inlined[@]}"}; then
            fail "$name" "build with Optimize=$opt"; return
        fi
        LOG=$dir/result
        if ! (cd "$dir" && run_limited 30 "$LOG" "$(exe "bin/Debug/$TFM/fstemporary")") ||
           ! same_output "$LOG" "$dir/expected" "$dir/diff"; then
            fail "$name" "execution with Optimize=$opt"; return
        fi
        cp "$dir/bin/Debug/$TFM/fstemporary.dll" "$dir/good-$opt.dll"
        if run_in "$dir" "printf-$opt-reject" build -p:ZeroBuildsNative=false \
            -p:Optimize="$opt" -p:DefineConstants=REJECT; then
            fail "$name" "accepted unsafe printf calls with Optimize=$opt"; return
        fi
        for guard in '35: .*badReturn .*after disposal' "35: .*badSave .*field 'saved'" \
            "35: .*badPartial .*field 'printer'" '36: .*badError .*eprintf' '36: .*badObject .*type Dish' \
            '36: .*badFive .*type Dish' '36: .*badHole .*box' '36: .*badFunction .*%a or %t' \
            '36: .*badThen .*ksprintf' '36: .*badVia .*ksprintf' \
            "35: .*badNote .*field 'saved'" "35: .*badLevel.*field 'saved'" '36: .*badFormat .*PrintfFormat' '36: .*badArray .*format values' \
            '36: .*badBranch .*ToString' \
            '36: .*badCaptures .*get_Captures' '36: .*badSink' \
            '36: .*badExposed ' '35: .*badLater .*after disposal' '35: .*badShow .*after disposal' \
            '36: .*badBeside.* an unresolved callback' '36: .*badEither.* an unresolved callback'; do
            if ! grep -q "ZERO0$guard" "$LOG"; then
                fail "$name" "expected ZERO0$guard with Optimize=$opt"; return
            fi
        done
    done
    cp "$fixtures/Handlers.fs" "$dir/Program.fs"
    echo "  Ada " > "$dir/input"
    printf '%s\n' 'cell 5' 'done 0' 2 'no cell 7' 'done 7' -1 '<6>' nothing caught 'read Ada' 6 'a 5' 'b 7' 'again 42' 'again 42' > "$dir/expected"
    for opt in true false; do
        if ! run_in "$dir" "printf-$opt-handlers" build --no-incremental -p:Optimize="$opt" \
            -p:ZeroDebugChecks=true -p:ZeroGuardPages=true; then
            fail "$name" "handlers build with Optimize=$opt"; return
        fi
        LOG=$dir/result
        if ! (cd "$dir" && run_limited 30 "$LOG" bash -c 'exec "$0" < input' "$(exe "bin/Debug/$TFM/fstemporary")") ||
           ! same_output "$LOG" "$dir/expected" "$dir/diff"; then
            fail "$name" "handlers execution with Optimize=$opt"; return
        fi
        if run_in "$dir" "printf-$opt-handlers-reject" build -p:ZeroBuildsNative=false \
            -p:Optimize="$opt" -p:DefineConstants=REJECT; then
            fail "$name" "accepted unsafe handlers with Optimize=$opt"; return
        fi
        for guard in Text Catch Finally Box Round Line; do
            if ! grep -q "ZERO035: .*bad$guard " "$LOG"; then
                fail "$name" "expected ZERO035 for bad$guard with Optimize=$opt"; return
            fi
        done
    done
    cp "$fixtures/Target.fs" "$dir/Program.fs"
    for opt in true false; do
        if run_in "$dir" "printf-$opt-target" build -p:ZeroBuildsNative=false -p:Optimize="$opt" ||
           ! grep -q 'ZERO036: .*badTarget .*a printf to PrintfToOut' "$LOG" ||
           ! grep -q 'ZERO036: .*badUnset .*a printf to PrintfToOut' "$LOG"; then
            fail "$name" "accepted an output of the program's own with Optimize=$opt"; return
        fi
    done
    # The packaging pass reads the library's side of printf. It must refuse
    # one that keeps the text, the values or the text's builder, there or on
    # the way to the console.
    local payload="${NUGET_PACKAGES:-$HOME/.nuget/packages}/zerocsharp.sdk/$VERSION_FOLDER/payload"
    local tools=$payload/tools/zero-bitcode
    for method in Text Values Builder Captures Jump Dispose ToString Instance Held \
        Other Again Cell Output Choice Keep Value Copy Struct Generic Around Open Twice Lost Clear Grow \
        Raw Echo Skip Local Inside Invoke IndirectInvoke; do
        rm -rf "$WORK/printf-$method"
        cp -R "$payload/ref" "$WORK/printf-$method"
    done
    LOG=$WORK/printf-contracts.log
    if ! dotnet fsi --reference:"$tools/Mono.Cecil.dll" --exec "$fixtures/Retain.fsx" \
        "$payload/ref" "$WORK/printf" > "$LOG" 2>&1; then
        fail "$name" "could not build a retaining printf"; return
    fi
    for method in Text Values Builder Captures Jump Dispose ToString Instance Held \
        Other Again Cell Output Choice Keep Value Copy Struct Generic Around Open Twice Lost Clear Grow \
        Raw Echo Skip Local Inside Invoke IndirectInvoke; do
        if dotnet "$tools/zero-bitcode.dll" temporary-contracts "$WORK/printf-$method/BflatLib.dll" \
            "$WORK/printf-$method/new.txt" > "$LOG" 2>&1 || ! grep -qE 'ZERO035: .*(saved|Holder::|stelem.ref|IDisposable|Once::Held|Twice::|set_[Cc]ontents|Deliver<Keeper>|only return what|leaves a format scope open|out of its format scope|must return null|initobj|ldflda|StringBuilder)|through .*IPrintfTarget::Write|PrintfSink.*through .*::Invoke' "$LOG"; then
            fail "$name" "generated a contract for retaining $method"; return
        fi
    done
    # A program that brings such a library gets no printf in a scope at all.
    for opt in true false; do
        LOG=$dir/other-$opt.log
        if ! dotnet "$tools/zero-bitcode.dll" check-temporary "$dir/good-$opt.dll" --references \
            "$payload/ref/BflatLib.dll" "$payload/ref/System.Private.CoreLib.dll" \
            "$payload/ref/fsharp/FSharp.Core.dll" "$payload/ref/FSharp.Printf.dll" > "$LOG" 2>&1; then
            fail "$name" "refused the SDK's own printf with Optimize=$opt"; return
        fi
        if dotnet "$tools/zero-bitcode.dll" check-temporary "$dir/good-$opt.dll" --references \
            "$payload/ref/BflatLib.dll" "$payload/ref/System.Private.CoreLib.dll" \
            "$payload/ref/fsharp/FSharp.Core.dll" "$WORK/printf-Text/FSharp.Printf.dll" > "$LOG" 2>&1 ||
           ! grep -q 'ZERO036: .*handed ' "$LOG" || ! grep -q 'ZERO036: .*order ' "$LOG"; then
            fail "$name" "accepted a printf that keeps its text with Optimize=$opt"; return
        fi
    done
    pass "$name"
}

test_temporary_recovery() {
    local name="temporary file recovery" lang project dir opt expect
    can_build "$name" || return
    for lang in cs fs; do
        project=${lang}temporary
        dir=$(fixture "$project" "recovery-$lang")
        cp "sdk/test/fixtures/temporaryrecovery/Program.$lang" "$dir/Program.$lang"
        for opt in true false; do
            if ! run_in "$dir" "recovery-$lang-$opt" build --no-incremental -p:Optimize="$opt" \
                -p:ZeroDebugChecks=true -p:ZeroGuardPages=true; then
                fail "$name" "$lang build with Optimize=$opt"; return
            fi
            LOG=$dir/result
            if ! (cd "$dir" && run_limited 45 "$LOG" "$(exe "bin/Debug/$TFM/$project")") ||
               [ "$(grep -c '^one$' "$LOG")" != 101 ] ||
               ! grep -q '^recovery passed' "$LOG"; then
                fail "$name" "$lang execution with Optimize=$opt"; return
            fi
            if run_in "$dir" "recovery-$lang-$opt-reject" build -p:ZeroBuildsNative=false \
                -p:Optimize="$opt" -p:DefineConstants=REJECT; then
                fail "$name" "$lang accepted unsafe recovery with Optimize=$opt"; return
            fi
            for expect in "ZERO035: .*through field 'saved'" 'ZERO036: .*[Bb]adCatch .*unresolved callback' \
                'ZERO035: .*[Bb]adReturn .*after disposal'; do
                if ! grep -q "$expect" "$LOG"; then
                    fail "$name" "$lang expected $expect with Optimize=$opt"; return
                fi
            done
        done
    done
    pass "$name"
}

# A finally in a scope, also when an exception runs it.
test_temporary_finally() {
    local name="finally blocks in temporary scopes" lang project dir opt guard cases
    can_build "$name" || return
    for lang in cs fs; do
        project=${lang}temporary
        dir=$(fixture "$project" "finally-$lang")
        cp "sdk/test/fixtures/temporaryfinally/Program.$lang" "$dir/Program.$lang"
        cases='Store Round PutBack Reset Before Maybe'
        [ "$lang" = fs ] || cases='Action Cached BeforeClear Store Round Inner Caught PutBack Reset Lookup Before Out NullKey KeyRound Second Filter Clear Again Sometimes AfterNull Unset StoreNull NullList CatchStore CatchAfter CatchRound CatchFilter CatchFinally Later Null Boxed Maybe'
        for opt in true false; do
            if ! run_in "$dir" "finally-$lang-$opt" build --no-incremental -p:Optimize="$opt" \
                -p:ZeroDebugChecks=true -p:ZeroGuardPages=true; then
                fail "$name" "$lang build with Optimize=$opt"; return
            fi
            LOG=$dir/result
            if ! (cd "$dir" && run_limited 45 "$LOG" "$(exe "bin/Debug/$TFM/$project")") ||
               [ "$(grep -c 'nothing read' "$LOG")" != 3 ] || ! grep -q '^finally passed' "$LOG"; then
                fail "$name" "$lang execution with Optimize=$opt"; return
            fi
            if run_in "$dir" "finally-$lang-$opt-reject" build -p:ZeroBuildsNative=false \
                -p:Optimize="$opt" -p:DefineConstants=REJECT; then
                fail "$name" "$lang accepted a finally that uses freed memory with Optimize=$opt"; return
            fi
            for guard in $cases; do
                if ! grep -q "ZERO035: .*[Bb]ad$guard" "$LOG"; then
                    fail "$name" "$lang expected ZERO035 for bad$guard with Optimize=$opt"; return
                fi
            done
            if [ "$lang" = cs ] && ! grep -q 'ZERO036: .*BadAddress .*value' "$LOG"; then
                fail "$name" "expected parameter name for BadAddress with Optimize=$opt"; return
            fi
            if [ "$lang" = cs ] && ! grep -q 'ZERO036: .*BadGrow .*stale value reference' "$LOG"; then
                fail "$name" "$lang expected ZERO036 for BadGrow with Optimize=$opt"; return
            fi
            for guard in $([ "$lang" = fs ] || echo NullKeeper NullGeneric NullMethod); do
                if ! grep -q "ZERO036: .*Bad$guard .*Keep" "$LOG"; then
                    fail "$name" "$lang expected ZERO036 for Bad$guard with Optimize=$opt"; return
                fi
            done
            if [ "$lang" = cs ] && ! grep -q 'ZERO036: .*Replace ' "$LOG"; then
                fail "$name" "$lang expected ZERO036 in the helper of BadHelper with Optimize=$opt"; return
            fi
            for guard in Store Round; do
                if ! grep -q "ZERO035: .*[Bb]ad$guard.*An exception can run this finally" "$LOG"; then
                    fail "$name" "$lang didn't name the exception for bad$guard with Optimize=$opt"; return
                fi
            done
        done
    done
    pass "$name"
}

test_temporary_streams() {
    local name="synchronous temporary streams" lang project dir opt guard cases expect
    can_build "$name" || return
    for lang in cs fs; do
        project=${lang}temporary
        dir=$(fixture "$project" "streams-$lang")
        cp "sdk/test/fixtures/temporarystreams/Program.$lang" "$dir/Program.$lang"
        for opt in true false; do
            if ! run_in "$dir" "streams-$lang-$opt" build --no-incremental -p:Optimize="$opt" \
                -p:ZeroDebugChecks=true -p:ZeroGuardPages=true; then
                fail "$name" "$lang build with Optimize=$opt"; return
            fi
            LOG=$dir/result
            if ! (cd "$dir" && run_limited 30 "$LOG" "$(exe "bin/Debug/$TFM/$project")"); then
                fail "$name" "$lang execution with Optimize=$opt"; return
            fi
            if [ "$(grep -c '^0123--6789one$' "$LOG")" != 11 ] ||
               [ "$(sed -n '2,4p' "$LOG")" != $'one\ntwo\nthree' ]; then
                fail "$name" "$lang wrong log contents with Optimize=$opt"; return
            fi
            if run_in "$dir" "streams-$lang-$opt-output" build -p:ZeroBuildsNative=false \
                -p:Optimize="$opt" -p:DefineConstants=OUTPUT; then
                fail "$name" "$lang accepted unsafe stream output with Optimize=$opt"; return
            fi
            for guard in Writer Encoding Copy Source Return Open; do
                case "$guard" in
                    Writer|Encoding) expect="ZERO036: .*[Bb]ad$guard .*StreamWriter.ctor" ;;
                    Copy|Source) expect="ZERO036: .*[Bb]ad$guard .*Stream.CopyTo" ;;
                    Return|Open) expect="ZERO035: .*[Bb]ad$guard .*after disposal" ;;
                esac
                if ! grep -q "$expect" "$LOG"; then
                    fail "$name" "$lang expected $expect with Optimize=$opt"; return
                fi
            done
            cases="ESCAPE RETAIN"
            if [ "$lang" = cs ]; then cases="$cases MERGE LATE"; fi
            for guard in $cases; do
                case "$guard" in
                    ESCAPE) expect='ZERO035: .*saved' ;;
                    RETAIN|MERGE) expect='ZERO036: .*StreamReader.ctor' ;;
                    LATE) expect='ZERO035: .*after disposal' ;;
                esac
                if run_in "$dir" "streams-$lang-$opt-$guard" build -p:ZeroBuildsNative=false \
                    -p:Optimize="$opt" -p:DefineConstants="$guard" ||
                   ! grep -q "$expect" "$LOG"; then
                    fail "$name" "$lang $guard expected $expect with Optimize=$opt"; return
                fi
            done
        done
    done
    # Keep the SDK intact. Only the compiler's references change.
    local payload="${NUGET_PACKAGES:-$HOME/.nuget/packages}/zerocsharp.sdk/$VERSION_FOLDER/payload"
    local copy=$WORK/streams-contracts tool=$payload/tools/zero-bitcode/zero-bitcode.dll
    local lib=$copy/ref/BflatLib.dll altered
    mkdir -p "$copy/ref"
    cp -R "$payload/ref/." "$copy/ref/"
    LOG=$WORK/streams-contracts.log
    if ! dotnet fsi --reference:"$payload/tools/zero-bitcode/Mono.Cecil.dll" \
        --exec sdk/test/fixtures/temporarystreams/RetainReader.fsx \
        "$payload/ref/BflatLib.dll" "$lib" "$copy/dispose.dll" "$copy" > "$LOG" 2>&1; then
        fail "$name" "could not build altered stream libraries"; return
    fi
    for altered in "$lib" "$copy/dispose.dll" "$copy/StreamWriter-.ctor-4.dll" "$copy/StreamWriter-Flush-1.dll" \
        "$copy/TextWriter-WriteLine-1.dll" "$copy/TextWriter-Dispose-0.dll" "$copy/StreamWriter-Dispose-1.dll" \
        "$copy/Stream-CopyTo-1.dll" "$copy/Stream-CopyTo-2.dll"; do
        if dotnet "$tool" temporary-contracts "$altered" "$copy/new.txt" > "$LOG" 2>&1 ||
           ! grep -q 'ZERO035: .*saved' "$LOG"; then
            fail "$name" "generated contracts for $altered"; return
        fi
    done
    if dotnet "$tool" temporary-contracts "$copy/TryOpen.dll" "$copy/new.txt" > "$LOG" 2>&1 ||
       ! grep -q 'Cannot verify FileStream.TryOpen' "$LOG"; then
        fail "$name" "accepted a TryOpen that retains its path"; return
    fi
    if dotnet "$tool" temporary-contracts "$copy/StreamWriter-Flush.dll" "$copy/new.txt" > "$LOG" 2>&1 ||
       ! grep -q 'Cannot verify dispatch of System.Void System.IO.TextWriter::Flush' "$LOG"; then
        fail "$name" "missed altered dispatch for StreamWriter.Flush"; return
    fi
    local owner method
    for owner in TextReader StreamReader; do
        for method in ReadLine ReadToEnd; do
            altered=$copy/$owner-$method.dll
            if dotnet "$tool" temporary-contracts "$altered" "$copy/new.txt" > "$LOG" 2>&1 ||
               ! grep -Fq "Cannot verify StreamReader.$method dispatch" "$LOG"; then
                fail "$name" "missed altered dispatch for $owner.$method"; return
            fi
        done
    done
    if dotnet "$tool" temporary-loops "$WORK/streams-fs/bin/Debug/$TFM/fstemporary.dll" \
        --diagnose-only "$payload/ref/FSharp.Control.dll" "$lib" > "$LOG" 2>&1 ||
       ! grep -q 'contracts do not match' "$LOG"; then
        fail "$name" "ignored the F# library reference"; return
    fi
    if dotnet "$tool" check-temporary "$WORK/streams-cs/bin/Debug/$TFM/cstemporary.dll" \
        --references "$payload/ref/BflatLib.dll" "$copy/dispose.dll" > "$LOG" 2>&1 ||
       ! grep -q 'contracts do not match' "$LOG"; then
        fail "$name" "accepted a conflicting renamed library"; return
    fi
    for lang in cs fs; do
        if run_in "$WORK/streams-$lang" "streams-$lang-refdir" build --no-incremental \
            -p:ZeroBuildsNative=false "-p:ZeroRefDir=$copy/ref/" ||
           ! grep -q 'contracts do not match' "$LOG"; then
            fail "$name" "$lang ignored ZeroRefDir"; return
        fi
    done
    pass "$name"
}

# Exercise the I/O worker with a new handler, then reuse it after warm-up.
test_temporary_files() {
    local name="async temporary files" lang project dir opt level mode guard case cases expect expected feature
    can_build "$name" || return
    for lang in cs fs; do
        project=${lang}temporaryasync
        dir=$(fixture "$project" "files-$lang")
        cp "sdk/test/fixtures/temporaryfiles/Program.$lang" "$dir/Program.$lang"
        expected=$'Ticket 0: APPLE x 3\n1.5\n42\nhello'
        cases="SAVE_FIELD SAVE_BYTES SAVE_BUFFER DROP_READ DROP_WRITE LATER"
        if [ "$lang" = cs ]; then cases="$cases POLL COMPOSITE"; fi
        for opt in true false; do
            level=None
            if [ "$opt" = true ]; then level=Speed; fi
            for guard in true false; do
                mode=NATIVE_TEST
                if [ "$guard" = false ]; then mode=MEASURE; fi
                if ! run_in "$dir" "files-$lang-$opt-$mode" build --no-incremental \
                    -p:Optimize=$opt -p:ZeroOptimizeFor=$level -p:DefineConstants=$mode \
                    -p:ZeroGuardPages=$guard -p:ZeroDebugChecks=$guard; then
                    fail "$name" "$project build ($level $mode)"; return
                fi
                LOG=$WORK/files-$lang-$opt-$mode.out
                if ! (cd "$dir" && run_limited 60 "$LOG" "$(exe "bin/Debug/$TFM/$project")") ||
                   [ "$(tr -d '\r' < "$LOG")" != "$expected" ]; then
                    fail "$name" "$project execution ($level $mode)"; return
                fi
            done
            # Fail allocation after queuing a raw job, then after returning
            # the write task to the handler. Both must drain before reuse.
            for feature in FILE_OOM_RAW_JOB FILE_OOM; do
                if ! run_in "$dir" "files-$lang-$opt-$feature" build --no-incremental \
                    -p:Optimize=$opt -p:ZeroOptimizeFor=$level "-p:DefineConstants=$feature" \
                    -p:ZeroGuardPages=true -p:ZeroDebugChecks=true; then
                    fail "$name" "$project build ($level $feature)"; return
                fi
                LOG=$WORK/files-$lang-$opt-$feature.out
                if ! (cd "$dir" && run_limited 60 "$LOG" "$(exe "bin/Debug/$TFM/$project")") ||
                   grep -qi 'unobserved' "$LOG"; then
                    fail "$name" "$project execution ($level $feature)"; return
                fi
            done
            for case in $cases; do
                case "$case" in
                    SAVE_*) expect="ZERO035: .*static store"
                        if [ "$lang" = fs ]; then expect="ZERO036: .*set_saved"; fi ;;
                    COMPOSITE) expect="ZERO036: .*Console.WriteLine" ;;
                    *) expect="ZERO036: .*file operation without a direct await" ;;
                esac
                if run_in "$dir" "files-$lang-$opt-$case" build -p:ZeroBuildsNative=false \
                    -p:Optimize=$opt -p:DefineConstants="$case" ||
                   ! grep -q "$expect" "$LOG"; then
                    fail "$name" "$project missed $case with Optimize=$opt"; return
                fi
            done
        done
    done
    pass "$name"
}

test_temporary_websocket() {
    local name="temporary WebSocket conversations" lang project dir opt guard tls=
    if ! command -v python3 >/dev/null; then skip "$name" "needs Python 3"; return; fi
    if [ "$HOST_OS" != Windows ] && openssl version 2>/dev/null | grep -Eq '^OpenSSL [34]\.'; then
        tls=tls
    fi
    can_build "$name" || return
    for lang in cs fs; do
        project=websocketclient
        if [ "$lang" = fs ]; then project=httpserverfs; fi
        dir=$(fixture temporarywebsocket "temporary-websocket-$lang")
        sed -e "s/@ZERO_SDK_VERSION@/$VERSION/g" -e '/Include="ZeroCSharp.HttpServer"/d' \
            "sdk/test/fixtures/$project/$project.${lang}proj" > "$dir/$project.${lang}proj"
        for opt in true false; do
            if ! run_in "$dir" "temporary-websocket-$lang-$opt" build --no-incremental -p:Optimize="$opt" \
                -p:ZeroDebugChecks=true -p:ZeroGuardPages=true; then
                fail "$name" "$lang build with Optimize=$opt"; return
            fi
            LOG=$dir/result
            if ! python3 sdk/test/websocket-peer.py "$(exe "$dir/bin/Debug/$TFM/$project")" temporary $tls > "$LOG" 2>&1; then
                fail "$name" "$lang execution with Optimize=$opt"; return
            fi
            if run_in "$dir" "temporary-websocket-$lang-$opt-reject" build -p:ZeroBuildsNative=false \
                -p:Optimize="$opt" -p:DefineConstants=REJECT; then
                fail "$name" "$lang accepted unsafe WebSocket code"; return
            fi
            for guard in '035: .*[Bb]adReply .*after disposal' '036: .*[Bb]adSocket .*ClientWebSocket'; do
                if ! grep -q "ZERO$guard" "$LOG"; then
                    fail "$name" "$lang expected ZERO$guard with Optimize=$opt"; return
                fi
            done
        done
    done
    local packages=${NUGET_PACKAGES:-$HOME/.nuget/packages}
    local payload=$packages/zerocsharp.sdk/$VERSION_FOLDER/payload
    local tools=$payload/tools/zero-bitcode
    local http=$packages/zerocsharp.http/$VERSION_FOLDER/lib/$TFM/ZeroCSharp.Http.dll
    local compression=$packages/zerocsharp.compression/$VERSION_FOLDER/lib/$TFM/ZeroCSharp.Compression.dll
    LOG=$dir/contract.log
    if ! dotnet fsi --reference:"$tools/Mono.Cecil.dll" --exec \
        sdk/test/fixtures/temporarywebsocket/SkipReader.fsx "$http" "$dir/other.dll" > "$LOG" 2>&1; then
        fail "$name" "could not prepare altered WebSocket"; return
    fi
    if dotnet "$tools/zero-bitcode.dll" temporary-contracts "$payload/ref/BflatLib.dll" \
        "$dir/new.txt" "$compression" "$dir/other.dll" > "$LOG" 2>&1 ||
       ! grep -q 'Cannot verify WebSocket exchange through Dispose' "$LOG"; then
        fail "$name" "accepted a socket that does not join the reader"; return
    fi
    local app=$dir/bin/Debug/$TFM/httpserverfs.dll
    if ! dotnet "$tools/zero-bitcode.dll" temporary-loops "$app" --diagnose-only \
        "$payload/ref/FSharp.Control.dll" "$payload/ref/BflatLib.dll" "$http" > "$LOG" 2>&1; then
        fail "$name" "refused the original HTTP library"; return
    fi
    if dotnet "$tools/zero-bitcode.dll" temporary-loops "$app" --diagnose-only \
        "$payload/ref/FSharp.Control.dll" "$payload/ref/BflatLib.dll" "$dir/other.dll" > "$LOG" 2>&1 ||
       ! grep -q 'ZERO036: .*ClientWebSocket.ExchangeText' "$LOG"; then
        fail "$name" "accepted the altered HTTP library with the original contracts"; return
    fi
    pass "$name"
}

test_temporary_sse() {
    local name="temporary server-sent events" lang project dir opt guard
    local packages=${NUGET_PACKAGES:-$HOME/.nuget/packages}
    local payload=$packages/zerocsharp.sdk/$VERSION_FOLDER/payload
    local tools=$payload/tools/zero-bitcode
    local http=$packages/zerocsharp.http/$VERSION_FOLDER/lib/$TFM/ZeroCSharp.Http.dll
    local compression=$packages/zerocsharp.compression/$VERSION_FOLDER/lib/$TFM/ZeroCSharp.Compression.dll
    can_build "$name" || return
    for lang in cs fs; do
        project=httpserver
        if [ "$lang" = fs ]; then project=httpserverfs; fi
        dir=$(fixture temporarysse "temporary-sse-$lang")
        sed "s/@ZERO_SDK_VERSION@/$VERSION/g" "sdk/test/fixtures/$project/$project.${lang}proj" \
            > "$dir/$project.${lang}proj"
        # One warm-up and ten more connections, including empty and multiline data.
        awk 'BEGIN {for(i=0;i<11;i++) print "tick 3\ntick 2\ntick 1\nmessage \nmessage one\ntwo"}' \
            > "$dir/expected"
        for opt in true false; do
            if ! run_in "$dir" "temporary-sse-$lang-$opt" build --no-incremental -p:Optimize="$opt" \
                -p:ZeroDebugChecks=true -p:ZeroGuardPages=true; then
                fail "$name" "$lang build with Optimize=$opt"; return
            fi
            LOG=$dir/result
            if ! (cd "$dir" && run_limited 45 "$LOG" "$(exe "bin/Debug/$TFM/$project")") ||
               ! same_output "$LOG" "$dir/expected" "$dir/diff"; then
                fail "$name" "$lang execution with Optimize=$opt"; return
            fi
            if run_in "$dir" "temporary-sse-$lang-$opt-reject" build -p:ZeroBuildsNative=false \
                -p:Optimize="$opt" -p:DefineConstants=REJECT; then
                fail "$name" "$lang accepted unsafe event code"; return
            fi
            for guard in '035: .*[Bb]adItem .*after disposal' '035: .*[Bb]adText .*after disposal' \
                '035: .*[Bb]adReader .*after disposal' '036: .*[Bb]adCursor .*MoveNext' \
                "035: .*[Ss]ave .*through field 'saved'"; do
                if ! grep -q "ZERO$guard" "$LOG"; then
                    fail "$name" "$lang expected ZERO$guard with Optimize=$opt"; return
                fi
            done
        done
    done
    LOG=$dir/contract.log
    if ! dotnet fsi --reference:"$tools/Mono.Cecil.dll" --exec \
        sdk/test/fixtures/temporarysse/KeepCurrent.fsx "$http" "$dir/other.dll" "$dir/copy.dll" > "$LOG" 2>&1; then
        fail "$name" "could not prepare altered parser"; return
    fi
    if dotnet "$tools/zero-bitcode.dll" temporary-contracts "$payload/ref/BflatLib.dll" \
        "$dir/new.txt" "$compression" "$dir/other.dll" > "$LOG" 2>&1 ||
       ! grep -q 'Cannot verify SseReader clearing Current' "$LOG"; then
        fail "$name" "accepted a cursor retaining Current"; return
    fi
    if dotnet "$tools/zero-bitcode.dll" temporary-contracts "$payload/ref/BflatLib.dll" \
        "$dir/new.txt" "$compression" "$dir/copy.dll" > "$LOG" 2>&1 ||
       ! grep -q 'Cannot verify SSE storage in .*::Process' "$LOG"; then
        fail "$name" "accepted a cursor saving a second copy of Current"; return
    fi
    pass "$name"
}

test_temporary_http_docs() {
    local name="temporary HTTP examples" lang project dir opt guard expect
    local packages=${NUGET_PACKAGES:-$HOME/.nuget/packages}
    local payload=$packages/zerocsharp.sdk/$VERSION_FOLDER/payload
    local tools=$payload/tools/zero-bitcode
    local http=$packages/zerocsharp.http/$VERSION_FOLDER/lib/$TFM/ZeroCSharp.Http.dll
    local compression=$packages/zerocsharp.compression/$VERSION_FOLDER/lib/$TFM/ZeroCSharp.Compression.dll
    can_build "$name" || return
    for lang in cs fs; do
        project=httpserver
        if [ "$lang" = fs ]; then project=httpserverfs; fi
        dir=$(fixture temporaryhttpdocs "http-docs-$lang")
        sed "s/@ZERO_SDK_VERSION@/$VERSION/g" "sdk/test/fixtures/$project/$project.${lang}proj" \
            > "$dir/$project.${lang}proj"
        # One async batch, then one warm-up and a hundred measured rounds.
        printf '100\nfirst visit\nwelcome back\n' > "$dir/expected"
        awk '{line[NR]=$0} END {for(i=0;i<101;i++) for(j=1;j<=NR;j++) print line[j]}' \
            "$dir/expected.txt" >> "$dir/expected"
        for opt in true false; do
            if ! run_in "$dir" "http-docs-$lang-$opt" build --no-incremental -p:Optimize="$opt" \
                -p:ZeroDebugChecks=true -p:ZeroGuardPages=true; then
                fail "$name" "$lang build with Optimize=$opt"; return
            fi
            if grep -q 'ZERO037' "$LOG"; then
                fail "$name" "$lang request loop retains continuations with Optimize=$opt"; return
            fi
            LOG=$dir/result
            if ! (cd "$dir" && run_limited 45 "$LOG" "$(exe "bin/Debug/$TFM/$project")") ||
               ! same_output "$LOG" "$dir/expected" "$dir/diff"; then
                fail "$name" "$lang execution with Optimize=$opt"; return
            fi
            if [ "$opt" = true ]; then
                LOG=$dir/headers.log
                if ! dotnet fsi --reference:"$tools/Mono.Cecil.dll" --exec \
                    sdk/test/fixtures/temporaryhttpdocs/RetainHeaders.fsx "$http" "$dir/other.dll" \
                    "$dir/stream.dll" "$dir/reply.dll" > "$LOG" 2>&1; then
                    fail "$name" "could not prepare altered HTTP library"; return
                fi
                if dotnet "$tools/zero-bitcode.dll" temporary-contracts "$payload/ref/BflatLib.dll" \
                    "$dir/new.txt" "$compression" "$dir/other.dll" > "$LOG" 2>&1 ||
                   ! grep -q 'Cannot verify HttpHeaders.TryGetValues' "$LOG"; then
                    fail "$name" "accepted a retaining header lookup"; return
                fi
                for guard in stream reply; do
                    if dotnet "$tools/zero-bitcode.dll" temporary-contracts "$payload/ref/BflatLib.dll" \
                        "$dir/new.txt" "$compression" "$dir/$guard.dll" > "$LOG" 2>&1 ||
                       ! grep -q 'Cannot verify HTTP streaming through .*::Dispose' "$LOG"; then
                        fail "$name" "accepted a retaining $guard Dispose"; return
                    fi
                done
                if dotnet "$tools/zero-bitcode.dll" check-temporary "$dir/bin/Debug/$TFM/$project.dll" \
                    --references "$payload/ref/BflatLib.dll" "$http" "$dir/other.dll" > "$LOG" 2>&1 ||
                   ! grep -q 'ZERO036: .*[Dd]ownload .*unverified HTTP streaming' "$LOG" ||
                   ! grep -q 'ZERO036: .*[Ss]howLocation .*unverified HTTP headers' "$LOG"; then
                    fail "$name" "$lang accepted conflicting HTTP libraries"; return
                fi
            fi
            if run_in "$dir" "http-docs-$lang-$opt-reject" build -p:ZeroBuildsNative=false \
                -p:Optimize="$opt" -p:DefineConstants=REJECT; then
                fail "$name" "$lang accepted unsafe calls with Optimize=$opt"; return
            fi
            for guard in Save Return Unknown Body Values Cursor Value Mixed Output Stream Content Detached Lease Replace Async; do
                case "$guard" in
                    Save) expect="035: .*through field 'saved'" ;;
                    Unknown) expect='036: .*[Bb]adUnknown.*unresolved callback' ;;
                    Mixed) expect='036: .*[Bb]adMixed.*GetEnumerator' ;;
                    Detached|Lease|Replace)
                        if [ "$guard" = Replace ] && [ "$lang" = fs ]; then continue; fi
                        expect="036: .*[Bb]ad$guard .*without using or use" ;;
                    Async) expect='036: .*[Bb]adAsync .*Stream.ReadAsync' ;;
                    Output)
                        expect='036: .*BadOutput.*ldsflda'
                        if [ "$lang" = fs ]; then
                            expect='036: .*badTuple.*unverified values'
                            if [ "$opt" = true ]; then expect='036: .*badTuple.*GetEnumerator'; fi
                        fi ;;
                    *) expect="035: .*[Bb]ad$guard .*after disposal" ;;
                esac
                if ! grep -q "ZERO$expect" "$LOG"; then
                    fail "$name" "$lang $guard expected $expect with Optimize=$opt"; return
                fi
            done
        done
    done
    check_temporary_contracts "$name" catch temporaryhttpdocs/RetainAction.fsx Run Invoke || return
    pass "$name"
}

test_temporary_http() {
    local name="temporary HTTP requests" project dir opt case expect cases
    can_build "$name" || return
    for project in cstemporaryhttp fstemporaryhttp; do
        dir=$(fixture "$project")
        for opt in true false; do
            if ! run_in "$dir" "$project-$opt" build --no-incremental -p:Optimize=$opt \
                -p:ZeroDebugChecks=true -p:ZeroGuardPages=true; then
                fail "$name" "$project build with Optimize=$opt"; return
            fi
            LOG=$WORK/$project-$opt.out
            if ! run_limited 30 "$LOG" "$(exe "$dir/bin/Debug/$TFM/$project")" ||
               ! grep -q "temporary HTTP passed" "$LOG"; then
                fail "$name" "$project execution with Optimize=$opt"; return
            fi
            if ! run_in "$dir" "$project-$opt-join" build --no-incremental -p:Optimize=$opt \
                -p:DefineConstants=HELPER_OOM -p:ZeroDebugChecks=true -p:ZeroGuardPages=true; then
                fail "$name" "$project join failure build with Optimize=$opt"; return
            fi
            LOG=$WORK/$project-$opt-join.out
            if ! run_limited 30 "$LOG" "$(exe "$dir/bin/Debug/$TFM/$project")" ||
               ! grep -q "temporary HTTP passed" "$LOG" || grep -qi unobserved "$LOG"; then
                fail "$name" "$project join failure with Optimize=$opt"; return
            fi
            cases="ESCAPE ASYNC_ESCAPE DETACH TRY_ESCAPE"
            if [ "$project" = cstemporaryhttp ]; then cases="$cases LATE STREAM SYNC_DETACH POLL TRY_OUT TRY_OUTER TRY_FINALLY OWN_ENCODING OWN_DISPOSABLE"; fi
            for case in $cases; do
                case "$case" in
                    ESCAPE|TRY_ESCAPE|TRY_FINALLY) expect='ZERO035: .*saved' ;;
                    OWN_ENCODING|OWN_DISPOSABLE) expect="ZERO035: .*field 'kept'" ;;
                    TRY_OUT) expect='ZERO036: .*ldsflda' ;;
                    TRY_OUTER) expect='ZERO036: .*TrySend on an object from outside the scope' ;;
                    ASYNC_ESCAPE)
                        expect='ZERO035: .*static store'
                        if [ "$project" = fstemporaryhttp ]; then expect='ZERO036: .*set_saved'; fi ;;
                    LATE) expect='ZERO035: .*after disposal' ;;
                    STREAM|SYNC_DETACH) expect='ZERO036: .*HttpClient.Get' ;;
                    POLL|DETACH) expect='ZERO036: .*without a direct await' ;;
                esac
                if run_in "$dir" "$project-$opt-$case" build -p:ZeroBuildsNative=false \
                    -p:Optimize=$opt -p:DefineConstants="$case" ||
                   ! grep -q "$expect" "$LOG"; then
                    fail "$name" "$project missed $case with Optimize=$opt"; return
                fi
            done
        done
    done
    pass "$name"
}

test_temporary_async() {
    local name="async temporary lifetimes" project dir opt level guard mode case program
    local payload="${NUGET_PACKAGES:-$HOME/.nuget/packages}/zerocsharp.sdk/$VERSION_FOLDER/payload"
    can_build "$name" || return
    for project in cstemporaryasync fstemporaryasync; do
        dir=$(fixture "$project")
        program=$(exe "$dir/bin/Debug/$TFM/$project")
        for opt in true false; do
            level=None
            if [ "$opt" = true ]; then level=Speed; fi
            for guard in true false; do
                mode=NATIVE_TEST
                if [ "$guard" = false ]; then mode=MEASURE; fi
                if ! run_in "$dir" "$project-$opt-$mode" build --no-incremental \
                    -p:Optimize=$opt -p:ZeroOptimizeFor=$level -p:DefineConstants=$mode \
                    -p:ZeroGuardPages=$guard -p:ZeroDebugChecks=$guard; then
                    fail "$name" "$project build ($level $mode)"; return
                fi
                # Only keep captures a list. Verified loops, including
                # integer remainder, must stay on the bounded path.
                if [ "$project" = fstemporaryasync ] &&
                    { ! grep -q "warning ZERO037: .*keep@" "$LOG" ||
                      grep "warning ZERO037:" "$LOG" | grep -qv "keep@"; }; then
                    fail "$name" "unexpected request loop diagnostics ($level $mode)"; return
                fi
                # A direct invocation can write the checked copy in the
                # current directory without naming a parent directory.
                if [ "$project-$opt-$mode" = fstemporaryasync-true-MEASURE ]; then
                    LOG=$WORK/temporary-loop-filename.log
                    if ! (cd "$dir" && dotnet "$payload/tools/zero-bitcode/zero-bitcode.dll" temporary-loops \
                            "obj/Debug/$TFM/$project.dll" output.dll "$payload/ref/FSharp.Control.dll") > "$LOG" 2>&1 ||
                       ! grep -aq ForTemporary "$dir/output.dll"; then
                        fail "$name" "rewrite to a bare filename"; return
                    fi
                fi
                LOG=$WORK/$project-$opt-$mode.out
                if ! run_limited 90 "$LOG" "$program" || grep -qi 'unobserved' "$LOG"; then
                    fail "$name" "$project execution ($level $mode)"; return
                fi
            done
            # Fail the first allocation between starting a pending helper
            # and registering its caller, with and without guard pages.
            if ! run_in "$dir" "$project-$opt-join" build --no-incremental \
                -p:Optimize=$opt -p:ZeroOptimizeFor=$level -p:DefineConstants=HELPER_OOM \
                -p:ZeroGuardPages=$opt -p:ZeroDebugChecks=$opt; then
                fail "$name" "$project join failure build ($level)"; return
            fi
            LOG=$WORK/$project-$opt-join.out
            if ! run_limited 90 "$LOG" "$program" || grep -qi 'unobserved' "$LOG"; then
                fail "$name" "$project join failure execution ($level)"; return
            fi
            if [ "$project" = cstemporaryasync ]; then
                LOG=$WORK/$project-$opt-alter.log
                if ! dotnet fsi --reference:"$payload/tools/zero-bitcode/Mono.Cecil.dll" \
                    --exec "$dir/EarlyCompletion.fsx" "$dir/obj/Debug/$TFM/$project.dll" \
                    "$dir/early.dll" "$dir/resume.dll" "$dir/awaiter.dll" "$dir/builder.dll" \
                    "$dir/factory.dll" "$dir/leaf.dll" > "$LOG" 2>&1; then
                    fail "$name" "altering state machine with Optimize=$opt"; return
                fi
                local reason
                for case in early resume awaiter builder factory leaf; do
                    reason="Suspended without a direct await"
                    if [ "$case" = factory ]; then reason="nonstandard async method builder"; fi
                    if [ "$case" = leaf ]; then reason="wait that does not return straight"; fi
                    LOG=$WORK/$project-$opt-$case.log
                    if dotnet "$payload/tools/zero-bitcode/zero-bitcode.dll" check-temporary \
                        "$dir/$case.dll" > "$LOG" 2>&1 ||
                        ! grep -q "ZERO036: .*$reason" "$LOG"; then
                        fail "$name" "missed altered $case path with Optimize=$opt"; return
                    fi
                done
                for case in MACHINE_CTOR MACHINE_STEP; do
                    reason="state machine constructor"
                    if [ "$case" = MACHINE_STEP ]; then reason="IAsyncStateMachine.MoveNext"; fi
                    if run_in "$dir" "$project-$opt-$case" build -p:ZeroBuildsNative=false \
                        -p:Optimize=$opt -p:DefineConstants="$case" ||
                        ! grep -q "ZERO036: .*$reason" "$LOG"; then
                        fail "$name" "$project missed $case with Optimize=$opt"; return
                    fi
                done
            fi
            for case in LEAK DETACH OPAQUE IGNORE REGISTER FIBER THREAD \
                HELPER_LEAK HELPER_DETACH HELPER_DROP HELPER_AWAITER HELPER_LATER HELPER_CYCLE; do
                if run_in "$dir" "$project-$opt-$case" build -p:ZeroBuildsNative=false \
                    -p:Optimize=$opt -p:DefineConstants="$case" ||
                    ! grep -Eq 'ZERO03[56]:' "$LOG"; then
                    fail "$name" "$project missed $case with Optimize=$opt"; return
                fi
            done
        done
    done
    pass "$name"
}

test_temporary() {
    local name="checked temporary scopes" project dir opt exe case expect
    can_build "$name" || return
    for project in cstemporary fstemporary; do
        dir=$(fixture "$project")
        for opt in true false; do
            local constants=CHECK_HEAP
            if [ "$project" = fstemporary ] && [ "$opt" = false ]; then
                # The closure would be allocated before Run opens its scope.
                if run_in "$dir" "$project-retained" build --no-incremental -p:Optimize=false -p:ZeroBuildsNative=false ||
                   ! grep -q 'ZERO036: .*not inlined.*Temporary.Open' "$LOG"; then
                    fail "$name" "expected a lexical scope suggestion for the retained F# closure"; return
                fi
                constants=LEXICAL
            fi
            if ! run_in "$dir" "$project-$opt" build --no-incremental -p:Optimize=$opt -p:DefineConstants="$constants"; then
                fail "$name" "$project failed to build with Optimize=$opt"; return
            fi
            exe=$(exe "$dir/bin/Debug/$TFM/$project")
            local summary=$'fruit:3\n1.5'
            if [ "$project" = cstemporary ]; then summary+=$'\nPrice: 1.50'; fi
            if ! "$exe" > "$dir/out" || [ "$(tr -d '\r' < "$dir/out")" != "$summary" ]; then
                fail "$name" "$project failed to print its summary or reuse storage with Optimize=$opt"; return
            fi
            if grep -q 'ZERO007' "$LOG"; then
                fail "$name" "$project unexpectedly requires a safety annotation"; return
            fi
            for case in LEAK LATE OPAQUE OUTER CAPTURE UNPAIRED CARRY CARRY_DIRECT NATIVE_LEAK START_TASK START_FIBER \
                CTOR_THIS CTOR_ARGUMENT CTOR_ALIAS CTOR_LIST CTOR_CALL URI_STRING URI_LATE \
                BRANCH_LEAK LOOP_LEAK EARLY_LEAK MIXED_OWNER BRANCH_LATE BRANCH_CARRY FINALLY_FIELD FINALLY_LOOP \
                DICT_LEAK LOOKUP_LEAK TEXT_LEAK URI_LEAK DICT_ALIAS TEXT_OUTER URI_OUTER \
                DICT_OUTER CUSTOM_KEY OBJECT_APPEND CUSTOM_COMPARER URI_CACHE LOOKUP_LATE \
                SLOT_EDIT SLOT_LATE SLOT_STACK SLOT_OUTER \
                CALLBACK_STORE CALLBACK_RESULT CALLBACK_TARGET CALLBACK_LATE CALLBACK_MIX \
                CALLBACK_UNKNOWN CALLBACK_SINGLETON CALLBACK_ELEMENT CALLBACK_ARRAY \
                SAVE_FIELD SAVE_ARRAY SAVE_HELPER LATE_TEXT COMPOSITE CUSTOM_FORMAT LATE_VIEW; do
                if [ "$project" = fstemporary ]; then
                    case "$case" in
                        LEAK|LATE|OPAQUE|SAVE_FIELD|SAVE_ARRAY|SAVE_HELPER|LATE_TEXT|COMPOSITE|BRANCH_LEAK|TEXT_LEAK|CALLBACK_STORE|CALLBACK_UNKNOWN|CALLBACK_SINGLETON|CALLBACK_ELEMENT) ;;
                        *) continue ;;
                    esac
                elif [ "$case" = CALLBACK_SINGLETON ] || [ "$case" = CALLBACK_ELEMENT ]; then
                    continue
                fi
                local native=false
                case "$case" in
                    START_TASK) expect='ZERO036: .*Task.Run' ;;
                    START_FIBER) expect='ZERO036: .*Fiber.Spawn' ;;
                    NATIVE_LEAK) native=true; expect='ZERO035: .*s_cache' ;;
                    UNPAIRED) expect='ZERO036: .*unpaired Open' ;;
                    LEAK) expect='ZERO035: .*cells.*s_cache' ;;
                    CALLBACK_STORE|CALLBACK_RESULT|CALLBACK_SINGLETON|CALLBACK_ELEMENT) expect='ZERO035: .*s_cache' ;;
                    CALLBACK_ARRAY) expect='ZERO035: .*array element' ;;
                    CALLBACK_TARGET) expect='ZERO035: .*Saved' ;;
                    CALLBACK_UNKNOWN|CALLBACK_MIX) expect='ZERO036: .*unresolved callback' ;;
                    DICT_LEAK|LOOKUP_LEAK|TEXT_LEAK|URI_LEAK|FINALLY_FIELD|FINALLY_LOOP) expect='ZERO035: .*s_text' ;;
                    DICT_ALIAS|TEXT_OUTER|OBJECT_APPEND) expect='ZERO036: .*StringBuilder.Append' ;;
                    URI_OUTER) expect='ZERO036: .*UriBuilder.set_Query' ;;
                    SLOT_EDIT|SLOT_STACK) expect='ZERO036: .*stale value reference' ;;
                    SLOT_OUTER) expect='ZERO036: .*unverified dictionary' ;;
                    DICT_OUTER) expect='ZERO036: .*Dictionary.*Add' ;;
                    URI_CACHE) expect='ZERO036: .*UriBuilder.get_Uri' ;;
                    CUSTOM_KEY|CUSTOM_COMPARER) expect='ZERO036: .*Dictionary.*ctor' ;;
                    CTOR_THIS) expect='ZERO035: .*s_endpoint' ;;
                    CTOR_ARGUMENT|CTOR_ALIAS) expect='ZERO035: .*Address' ;;
                    CTOR_LIST|MIXED_OWNER) expect='ZERO036: .*growth of an outer list' ;;
                    CTOR_CALL) expect='ZERO036: .*Console.WriteLine' ;;
                    URI_STRING) expect='ZERO035: .*s_host' ;;
                    BRANCH_LEAK|LOOP_LEAK) expect='ZERO035: .*s_cache' ;;
                    LATE|LATE_TEXT|LATE_VIEW|CARRY|CARRY_DIRECT|URI_LATE|EARLY_LEAK|LOOKUP_LATE|SLOT_LATE|CALLBACK_LATE|BRANCH_LATE|BRANCH_CARRY) expect='ZERO035: .*after disposal' ;;
                    SAVE_FIELD) expect='ZERO035: .*s_item' ;;
                    SAVE_ARRAY) expect='ZERO035: .*s_parts' ;;
                    SAVE_HELPER) expect='ZERO035: .*s_saved' ;;
                    COMPOSITE) expect='ZERO036: .*Console.Write\.' ;;
                    CUSTOM_FORMAT) expect='ZERO036: .*InterpolatedHandler.AppendFormatted' ;;
                    OUTER) expect='ZERO035: .*Saved' ;;
                    OPAQUE) expect='ZERO036: .*Console.WriteLine' ;;
                    CAPTURE) expect='ZERO03[56]: .*' ;;
                esac
                if run_in "$dir" "$project-$opt-$case" build -p:ZeroBuildsNative="$native" -p:Optimize=$opt -p:DefineConstants="$case" ||
                   ! grep -q "$expect" "$LOG"; then
                    fail "$name" "$project $case expected $expect with Optimize=$opt"; return
                fi
            done
        done
    done
    pass "$name"
}

# Memory lifetimes from F#: an arena, F# lists and closures in an object
# scope (static constructors that first run inside it allocate outside it,
# or DebugChecks stops the program), Arena.Scratch. Both ways fsc optimizes.
test_fsharp_memory() {
    local name="F# memory" dir exe opt
    can_build "$name" || return
    dir=$(fixture fsmemory)
    for opt in true false; do
        rm -rf "$dir/bin" "$dir/obj"
        if ! run_in "$dir" fsmemory build -p:Optimize=$opt; then fail "$name" "dotnet build failed (Optimize=$opt)"; return; fi
        exe=$(exe "$dir/bin/Debug/$TFM/fsmemory")
        "$exe" > "$WORK/fsmemory.out" 2>&1
        if ! same_output "$WORK/fsmemory.out" "$dir/expected.txt" "$WORK/fsmemory.diff"; then
            fail "$name" "printed (Optimize=$opt): $(head -c 300 "$WORK/fsmemory.diff")"; return
        fi
    done
    pass "$name"
}

# sdk/test/fixtures/fs-must-not-compile/cases/*.fs: F# programs the build
# must refuse, each with the error it must give on its first line
# (// expect: FS0406). They check that nothing from an Arena.Scratch scope
# can outlive the callback: by fsc's rules for ref structs, and, for a ref
# struct as the by-ref state, where F# ignores C#'s `scoped`, by the SDK's
# own check (ZERO006).
test_fsharp_must_not_compile() {
    local name="F# must not compile" dir file case expected failures=""
    dir=$(fixture fs-must-not-compile)
    for file in "$dir"/cases/*.fs; do
        case=$(basename "$file" .fs)
        expected=$(sed -n '1s|^// expect: ||p' "$file")
        cp "$file" "$dir/Program.fs"
        if run_in "$dir" "fs-must-not-compile-$case" build; then
            failures+=" $case (it built)"
        elif [ -z "$expected" ] || ! grep -q "error $expected" "$LOG"; then
            failures+=" $case (not refused with ${expected:-an // expect: line})"
        fi
    done
    if [ -n "$failures" ]; then fail "$name" "$failures"; return; fi
    pass "$name"
}

# ZERO006 is for libraries too: the check runs after every F# compile.
test_fsharp_scratch_ref_struct_state() {
    local name="F# Scratch ref struct state in a library" dir
    dir=$(fixture fsmemory fsmemory-own-state)
    sed -i.bak 's|<OutputType>Exe</OutputType>|<OutputType>Library</OutputType>|' "$dir/fsmemory.fsproj" && rm -f "$dir/fsmemory.fsproj.bak"
    cat > "$dir/Program.fs" <<'EOF'
module Leak
// Not a record: fsc after 10.0.402 gives records a ToString that boxes them,
// which a ref struct can't be (FS0412).
[<Struct; System.Runtime.CompilerServices.IsByRefLike>]
type Holder =
    val mutable Kept: System.Span<int>
let leak () =
    let mutable h = Holder()
    Arena.Scratch(&h, ScratchAction<Holder>(fun scratch state -> state.Kept <- scratch.AllocSpan<int>(4)))
    h.Kept.Length
EOF
    if run_in "$dir" fsmemory-own-state build; then fail "$name" "a library with a ref struct state built"; return; fi
    if ! grep -q 'ZERO006.*Holder, as its state' "$LOG"; then fail "$name" "no ZERO006 for the library's Holder state"; return; fi
    pass "$name"
}

# ZERO007: F# calls to members C# marks `unsafe` are warned about unless the
# function is marked [<Safety "why">] or [<RequiresUnsafe>]. The fixture tags
# each line that must warn with "// warns"; exactly those are reported, with
# their file and line, whichever way fsc optimizes (a small marked function
# isn't copied into its callers), and the program builds and runs. A build
# with nothing changed warns again: warnings stay until they're dealt with.
test_fsharp_unsafe_calls() {
    local name="F# unsafe calls" dir exe opt want got
    can_build "$name" || return
    dir=$(fixture fsunsafe)
    want=$(grep -n '// warns' "$dir/Program.fs" | cut -d: -f1 | tr '\n' ' ')
    for opt in true false; do
        rm -rf "$dir/bin" "$dir/obj"
        if ! run_in "$dir" fsunsafe build -p:Optimize=$opt; then fail "$name" "dotnet build failed (Optimize=$opt)"; return; fi
        got=$(tr -d '\r' < "$LOG" | sed -n 's/.*Program\.fs(\([0-9]*\),[0-9]*): warning ZERO007.*/\1/p' | sort -un | tr '\n' ' ')
        if [ "$got" != "$want" ]; then fail "$name" "warned for lines $got, not $want (Optimize=$opt)"; return; fi
        if ! grep -q 'warning ZERO007: Program.callsUnsafeFunction calls Program.endFrames, which is unsafe' "$LOG"; then
            fail "$name" "the call to an F# [<RequiresUnsafe>] function isn't named (Optimize=$opt)"; return
        fi
        if ! grep -q 'warning ZERO007: Program.unmarkedLambda calls Arena.OpenScope (in a lambda' "$LOG"; then
            fail "$name" "a lambda's call isn't reported for its function (Optimize=$opt)"; return
        fi
        exe=$(exe "$dir/bin/Debug/$TFM/fsunsafe")
        "$exe" > "$WORK/fsunsafe.out" 2>&1
        if ! same_output "$WORK/fsunsafe.out" "$dir/expected.txt" "$WORK/fsunsafe.diff"; then
            fail "$name" "printed (Optimize=$opt): $(head -c 300 "$WORK/fsunsafe.diff")"; return
        fi
    done
    if ! run_in "$dir" fsunsafe-again build; then fail "$name" "the second build failed"; return; fi
    if ! grep -q 'warning ZERO007' "$LOG"; then fail "$name" "a build with nothing changed didn't warn again"; return; fi
    # As an error, it fails every build, not only the first.
    if run_in "$dir" fsunsafe-error build -p:WarningsAsErrors=ZERO007; then fail "$name" "built with WarningsAsErrors=ZERO007"; return; fi
    if run_in "$dir" fsunsafe-error-again build -p:WarningsAsErrors=ZERO007; then fail "$name" "the second build with WarningsAsErrors=ZERO007 passed"; return; fi
    pass "$name"
}

# ZERO025: a static filled outside a static constructor, in C# and F#. Each
# fixture marks the lines that must warn with `// warns`; the stores under
# ObjectAllocator.Lasting(), of null, of a literal, in a static constructor or
# F# module initialization, the [ScopeSafe] one and the compiler's lambda
# caches must not. Built with and without Optimize; the programs still run.
test_statics_filled_on_first_use() {
    local name="statics filled on first use" fixture file dir want got opt exe cs_dir
    can_build "$name" || return
    for fixture in csstatics:Program.cs fsstatics:Caches.fs; do
        file=${fixture#*:}
        dir=$(fixture "${fixture%%:*}")
        [ "${fixture%%:*}" = csstatics ] && cs_dir=$dir
        want=$(grep -n '// warns' "$dir/$file" | cut -d: -f1 | tr '\n' ' ')
        for opt in true false; do
            rm -rf "$dir/bin" "$dir/obj"
            if ! run_in "$dir" "${fixture%%:*}" build -p:Optimize=$opt; then fail "$name" "dotnet build of ${fixture%%:*} failed (Optimize=$opt)"; return; fi
            got=$(tr -d '\r' < "$LOG" | sed -n "s/.*${file//./\\.}(\([0-9]*\),[0-9]*): warning ZERO025.*/\1/p" | sort -un | tr '\n' ' ')
            if [ "$got" != "$want" ]; then fail "$name" "${fixture%%:*} warned for lines $got, not $want (Optimize=$opt)"; return; fi
            if grep 'warning ZERO025' "$LOG" | grep -v "$file(" | grep -q .; then
                fail "$name" "${fixture%%:*}: a ZERO025 warning without a line: $(grep -m1 'warning ZERO025' "$LOG" | grep -v "$file(")"; return
            fi
            exe=$(exe "$dir/bin/Debug/$TFM/${fixture%%:*}")
            "$exe" > "$WORK/${fixture%%:*}.out" 2>&1
            if ! same_output "$WORK/${fixture%%:*}.out" "$dir/expected.txt" "$WORK/${fixture%%:*}.diff"; then
                fail "$name" "${fixture%%:*} printed (Optimize=$opt): $(head -c 300 "$WORK/${fixture%%:*}.diff")"; return
            fi
        done
    done
    if ! grep -q 'warning ZERO025: Caches.Get fills the static Caches.Instance outside a static constructor' "$WORK/csstatics.log"; then
        fail "$name" "an auto-property's store isn't named by the property"; return
    fi
    if ! grep -q 'warning ZERO025: Caches.AddAll (in a lambda, closure or async method) fills the static Caches.s_trail' "$WORK/csstatics.log" \
        || ! grep -q 'warning ZERO025: Caches.addAll (in a lambda, closure or async method) fills the static Caches.trail' "$WORK/fsstatics.log"; then
        fail "$name" "a lambda's store isn't named by the function around it"; return
    fi
    if ! grep -q 'warning ZERO025: Caches.unitOf fills the static Caches.units outside a static constructor' "$WORK/fsstatics.log"; then
        fail "$name" "a module's let mutable isn't named as the module's value"; return
    fi
    # Warned again in a build with nothing changed (the project the loop
    # built, not a fresh copy); as an error, every build fails.
    dir=$cs_dir
    if ! run_in "$dir" csstatics-again build; then fail "$name" "the second build failed"; return; fi
    if ! grep -q 'warning ZERO025' "$LOG"; then fail "$name" "a build with nothing changed didn't warn again"; return; fi
    if run_in "$dir" csstatics-error build -p:WarningsAsErrors=ZERO025; then fail "$name" "built with WarningsAsErrors=ZERO025"; return; fi
    if run_in "$dir" csstatics-error-again build -p:WarningsAsErrors=ZERO025; then fail "$name" "the second build with WarningsAsErrors=ZERO025 passed"; return; fi
    # ZeroStaticsCheck=false turns it off.
    if ! run_in "$dir" csstatics-off build -p:ZeroStaticsCheck=false --no-incremental; then fail "$name" "the build with ZeroStaticsCheck=false failed"; return; fi
    if grep -q 'warning ZERO025' "$LOG"; then fail "$name" "ZeroStaticsCheck=false still warned"; return; fi
    pass "$name"
}

# ZERO027: an interrupt handler, or a method marked
# [NoAlloc] or [NoLock], that allocates or may wait for a lock, directly or
# through lib/ (the package's no-alloc/*.txt), in programs for the Pico 2,
# the host and Windows, and in a library built for the host. Each fixture line
# marked "// warns" warns, and nothing else. csnoalloc and fsnoalloc are the
# examples of docs/memory/checks/check-a-method-never-allocates.md. Only the IL (ZeroBuildsNative=false): the check runs
# after CoreCompile, and the pico2 link needs Docker on a Mac.
test_handlers_that_allocate() {
    local name="handlers that allocate or wait" fixture file dir want got
    can_build "$name" || return
    for fixture in cshandlers:Program.cs cshandlershost:Program.cs cshandlerswin:Program.cs fshandlers:Program.fs cshandlerslib:Helpers.cs csnoalloc:Program.cs fsnoalloc:Program.fs; do
        file=${fixture#*:}
        dir=$(fixture "${fixture%%:*}")
        want=$(grep -n '// warns' "$dir/$file" | cut -d: -f1 | tr '\n' ' ')
        if ! run_in "$dir" "${fixture%%:*}" build -p:ZeroBuildsNative=false; then fail "$name" "dotnet build of ${fixture%%:*} failed: $(grep -m1 'error' "$LOG")"; return; fi
        got=$(tr -d '\r' < "$LOG" | sed -n "s/.*${file//./\\.}(\([0-9]*\),[0-9]*): warning ZERO027.*/\1/p" | sort -un | tr '\n' ' ')
        if [ "$got" != "$want" ]; then fail "$name" "${fixture%%:*} warned for lines $got, not $want: $(grep -m3 'warning ZERO027' "$LOG")"; return; fi
        if grep 'warning ZERO027' "$LOG" | grep -v "$file(" | grep -q .; then
            fail "$name" "${fixture%%:*}: a ZERO027 warning without a line: $(grep -m1 'warning ZERO027' "$LOG" | grep -v "$file(")"; return
        fi
    done
    if grep -q 'warning ZERO027: Handlers.LockOnce .*Monitor.Exit' "$WORK/cshandlers.log" ||
       ! grep -q 'warning ZERO027: Handlers.CatchesAllocation .*allocates: .*Make' "$WORK/cshandlers.log"; then
        fail "$name" "incorrect lock or Catch.Run diagnostic"; return
    fi
    if ! grep -q 'warning ZERO027: Handlers.Prints runs in an interrupt and allocates: Int32.ToString: System.Number::FormatInt64' "$WORK/cshandlers.log"; then
        fail "$name" "a call into lib/ isn't followed through the summary"; return
    fi
    if ! grep -q 'warning ZERO027: Handlers.Locks runs in an interrupt and may wait for a lock' "$WORK/cshandlers.log" \
        || ! grep -q 'warning ZERO027: Program.locks is marked \[NoLock\] and may wait for a lock' "$WORK/fshandlers.log"; then
        fail "$name" "a lock isn't reported as a wait"; return
    fi
    if ! grep -q 'warning ZERO027: Handlers.MarkedMalloc is marked \[NoAlloc\] and allocates' "$WORK/cshandlers.log"; then
        fail "$name" "the program's own P/Invoke of malloc isn't reported"; return
    fi
    if ! grep -q "warning ZERO027: Handlers.CallsDelegate runs in an interrupt and calls code the check can't see" "$WORK/cshandlers.log"; then
        fail "$name" "a delegate's call isn't reported"; return
    fi
    if ! grep -q 'ViaField runs in an interrupt and allocates: Handlers.Throws: new InvalidOperationException' "$WORK/cshandlers.log" ||
       ! grep -q 'ViaLocal runs in an interrupt and allocates: new InvalidOperationException' "$WORK/cshandlers.log" ||
       ! grep -q 'Attach passes an unresolved function pointer' "$WORK/cshandlers.log"; then
        fail "$name" "indirect handlers or their exception allocations were missed"; return
    fi
    if ! grep -q 'ArenaList.Get on first use' "$WORK/csnoalloc.log" ||
       ! grep -q 'MemoryExtensions.Sort on first use' "$WORK/csnoalloc.log" ||
       ! grep -q 'Dict.TryGet on first use' "$WORK/csnoalloc.log" ||
       ! grep -q 'Program.Average assumes successful checks' "$WORK/csnoalloc.log"; then
        fail "$name" "first-use costs or implicit checks were missed"; return
    fi
    if ! run_in "$WORK/cshandlershost" cshandlershost-wasm build -p:ZeroBuildsNative=false -p:ZeroTarget=wasm ||
       ! grep -q 'warning ZERO027: Program.Formats' "$LOG" || grep -q 'warning ZERO027: Program.Allocate' "$LOG"; then
        fail "$name" "WebAssembly must use its own allocator summary"; return
    fi
    # Checked once per target: the same project built for the Pico 2 after
    # the host (obj/ shared, the IL unchanged) is checked again, against
    # the microcontrollers' summary.
    if ! run_in "$WORK/cshandlershost" cshandlershost-pico2 build -p:ZeroBuildsNative=false -p:ZeroTarget=pico2; then fail "$name" "the Pico 2 build of cshandlershost failed"; return; fi
    if ! grep -q 'warning ZERO027: Program.Locks' "$LOG"; then fail "$name" "the Pico 2 build after the host's wasn't checked"; return; fi
    # A clean check leaves a stamp, so the next build skips it; one stamp
    # per target, or the host's would keep the Pico 2 build from being
    # checked at all. (The Pico 2 build's IncrementalClean then removes the
    # host's: a host build after it checks again.)
    dir=$(fixture cshandlersclean)
    if ! run_in "$dir" cshandlersclean build -p:ZeroBuildsNative=false; then fail "$name" "the host build of cshandlersclean failed"; return; fi
    if grep -q 'warning ZERO027' "$LOG"; then fail "$name" "cshandlersclean warned: $(grep -m1 'warning ZERO027' "$LOG")"; return; fi
    local stamps
    stamps=$(find "$dir/obj" -name 'zero-handlers-check.*stamp' | wc -l | tr -d ' ')
    if [ "$stamps" != 1 ]; then fail "$name" "the clean host build left $stamps stamps, not 1"; return; fi
    if ! run_in "$dir" cshandlersclean-pico2 build -p:ZeroBuildsNative=false -p:ZeroTarget=pico2; then fail "$name" "the Pico 2 build of cshandlersclean failed"; return; fi
    if [ -z "$(find "$dir/obj" -name 'zero-handlers-check.pico2.stamp')" ]; then fail "$name" "the clean Pico 2 build after the host's wasn't checked (no stamp of its own)"; return; fi
    # An unreadable summary must leave no clean stamp, even on a rebuild.
    if ! run_in "$dir" cshandlers-missing build -p:ZeroBuildsNative=false -p:ZeroTarget=pico2 -p:_ZeroHandlerSummaries=missing.txt ||
       ! grep -q 'ZERO027 skipped' "$LOG" || [ -n "$(find "$dir/obj" -name 'zero-handlers-check.pico2.stamp')" ]; then
        fail "$name" "a missing summary was silent or cached as clean"; return
    fi
    if dotnet_target_usable; then
        if ! run_in "$dir" cshandlers-dotnet build -p:ZeroTarget=dotnet ||
           ! grep -q 'ZERO027 skipped for ZeroTarget=dotnet' "$LOG"; then
            fail "$name" "missing .NET notice"; return
        fi
    fi
    # ZeroHandlersCheck=false turns it off.
    if ! run_in "$WORK/cshandlers" cshandlers-off build -p:ZeroBuildsNative=false -p:ZeroHandlersCheck=false --no-incremental; then fail "$name" "the build with ZeroHandlersCheck=false failed"; return; fi
    if grep -q 'warning ZERO027' "$LOG" || ! grep -q 'ZERO027 skipped because ZeroHandlersCheck=false' "$LOG"; then
        fail "$name" "ZeroHandlersCheck=false should only print a skip notice"; return
    fi
    pass "$name"
}

# ZERO028: an arena, ArenaList or Dict shared between threads, in C# and F#
# (scripts/thread-capture's rules, run by zero-bitcode thread-capture): each
# line marked "// warns" warns, at that line, and no other; one through a
# helper of the program's and one through lib/'s StrDict, whose code the
# check follows. ZeroThreadCaptureCheck=false turns it off.
test_threads_shared() {
    local name="arenas and collections shared between threads" fixture file dir want got
    can_build "$name" || return
    for fixture in cssharedthreads:Program.cs fssharedthreads:Program.fs; do
        file=${fixture#*:}
        dir=$(fixture "${fixture%%:*}")
        want=$(grep -n '// warns' "$dir/$file" | cut -d: -f1 | tr '\n' ' ')
        if ! run_in "$dir" "${fixture%%:*}" build -p:ZeroBuildsNative=false; then fail "$name" "dotnet build of ${fixture%%:*} failed: $(grep -m1 'error' "$LOG")"; return; fi
        got=$(tr -d '\r' < "$LOG" | sed -n "s/.*${file//./\\.}(\([0-9]*\),[0-9]*): warning ZERO028.*/\1/p" | sort -un | tr '\n' ' ')
        if [ "$got" != "$want" ]; then fail "$name" "${fixture%%:*} warned for lines $got, not $want: $(grep -m3 'warning ZERO028' "$LOG")"; return; fi
    done
    if ! grep -q 'warning ZERO028: Program.AddsThroughStrDict the body given to Parallel.For changes state (StrDict`1::Set -> ' "$WORK/cssharedthreads.log"; then
        fail "$name" "a change through lib/'s StrDict isn't followed: $(grep -m1 'AddsThroughStrDict' "$WORK/cssharedthreads.log")"; return
    fi
    if ! run_in "$WORK/cssharedthreads" cssharedthreads-off build -p:ZeroBuildsNative=false -p:ZeroThreadCaptureCheck=false --no-incremental; then fail "$name" "the build with ZeroThreadCaptureCheck=false failed"; return; fi
    if grep -q 'warning ZERO028' "$LOG"; then fail "$name" "ZeroThreadCaptureCheck=false still warned"; return; fi
    pass "$name"
}

# ZERO007 across libraries: a C# zero library's own `unsafe` method, and an
# F# library's [<RequiresUnsafe>] function, are unsafe to call from F#; an F#
# library's function with [<Safety>] is not, and the library itself builds
# without warnings.
test_fsharp_unsafe_calls_libraries() {
    local name="F# unsafe calls into libraries" dir out
    can_build "$name" || return
    dir=$(fixture fs-with-libs fs-unsafe-libs)
    cat > "$dir/CsLib/Raw.cs" <<'EOF'
namespace CsLib;

public static class Raw
{
    /// <safety>index must be inside the array.</safety>
    public static unsafe int At(int[] items, int index)
    {
        unsafe { fixed (int* p = items) return p[index]; } // SAFETY: the caller's promise.
    }

    public static int First(int[] items) => items[0];
}
EOF
    cat >> "$dir/FsLib/Tree.fs" <<'EOF'

module Frames =
    let frame = Arena.Create(1024un)

    // Not small: fsc would copy a small one into the caller.
    [<RequiresUnsafe>]
    let reset (times: int) =
        for _ in 1 .. times do
            frame.Reset()
        for _ in 1 .. times do
            frame.Reset()

    [<Safety "the frame is this module's own and holds nothing">]
    let clear () = frame.Reset()
EOF
    cat > "$dir/App/Program.fs" <<'EOF'
module Program

[<Safety "index 0 of an array of one">]
let marked () = CsLib.Raw.At([| 7 |], 0)

[<EntryPoint>]
let main _ =
    let second = CsLib.Raw.At([| 1; 2 |], 1)
    FsLib.Frames.reset 1
    FsLib.Frames.clear ()
    Out.Line("libraries: ", int64 (second + marked () + CsLib.Raw.First([| 3 |])))
    0
EOF
    if ! run_in "$dir/App" fs-unsafe-libs run; then fail "$name" "dotnet run failed"; return; fi
    out=$(tr -d '\r' < "$LOG" | tail -1)
    if [ "$out" != "libraries: 12" ]; then fail "$name" "printed: $out"; return; fi
    if ! grep -q 'Program\.fs(8,.*warning ZERO007: Program.main calls Raw.At, which is unsafe' "$LOG"; then fail "$name" "no ZERO007 for the C# library's unsafe method"; return; fi
    if ! grep -q 'Program\.fs(9,.*warning ZERO007: Program.main calls Frames.reset, which is unsafe' "$LOG"; then fail "$name" "no ZERO007 for the F# library's [<RequiresUnsafe>] function"; return; fi
    if [ "$(grep -c 'warning ZERO007' "$LOG")" != "$(grep -c 'Program\.fs([89],.*warning ZERO007' "$LOG")" ]; then
        fail "$name" "other ZERO007 warnings: $(grep 'warning ZERO007' "$LOG" | grep -v 'Program\.fs([89],' | head -c 300)"; return
    fi
    pass "$name"
}

# An F# program referencing a C# zero library and an F# one.
test_fsharp_libraries() {
    local name="F# with libraries" dir out
    can_build "$name" || return
    dir=$(fixture fs-with-libs)
    if ! run_in "$dir/App" fs-with-libs run; then fail "$name" "dotnet run failed"; return; fi
    out=$(tr -d '\r' < "$LOG" | tail -3)
    if [ "$out" != $'C# library: 42\nF# library: 17\nfound 8' ]; then fail "$name" "printed: $out"; return; fi
    pass "$name"
}

# The C# compiler needs the library's option type. Both native compilers
# need FSharp.Core, and the linked library's table must be checked too.
test_csharp_fsharp_library() {
    local name="C# with an F# library" dir out
    can_build "$name" || return
    dir=$(fixture cs-with-fs)
    if ! run_in "$dir/App" cs-with-fs build -c Release -p:TreatWarningsAsErrors=true; then fail "$name" "build failed"; return; fi
    if grep -q 'ZERO024: Lookup.table' "$LOG"; then fail "$name" "consumer warned about a dependency"; return; fi
    if ! run_in "$dir/App" cs-with-fs-opt-in build -c Release -p:ZeroCheckReferencedTables=true; then
        fail "$name" "opt-in build failed"; return
    fi
    if ! grep -q 'Lookup.fs(3,.*warning ZERO024: Lookup.table.*64 elements' "$LOG"; then
        fail "$name" "no ZERO024 for the library's table"; return
    fi
    out=$("$(exe "$dir/App/bin/Release/$TFM/App")" | tr -d '\r\n')
    if [ "$out" != "lookup: 42" ]; then fail "$name" "printed: $out"; return; fi
    if run_in "$dir/App" cs-with-fs-again build -c Release -p:ZeroCheckReferencedTables=true -p:WarningsAsErrors=ZERO024; then
        fail "$name" "incremental build ignored WarningsAsErrors"; return
    fi
    if ! grep -q 'error ZERO024: Lookup.table' "$LOG"; then fail "$name" "no incremental ZERO024 error"; return; fi
    if ! run_in "$dir/App" cs-with-fs-nowarn build -c Release -p:ZeroCheckReferencedTables=true -p:NoWarn=ZERO024; then fail "$name" "NoWarn build failed"; return; fi
    if grep -q 'warning ZERO024' "$LOG"; then fail "$name" "NoWarn still warned"; return; fi
    pass "$name"
}

test_csharp_fsharp_library_bitcode() {
    local name="C# with an F# library on bitcode targets" dir target file targets=r4
    can_build "$name" || return
    if [ "$HOST_RID" = osx-arm64 ] && ! docker info > /dev/null 2>&1; then
        skip "$name" "on a Mac the C64 and the microcontrollers need Docker, which isn't running"; return
    fi
    c64_usable && targets="c64 r4"
    dir=$(fixture cs-with-fs cs-with-fs-bitcode)
    for target in $targets; do
        if ! run_in "$dir/App" "cs-with-fs-$target" build -c Release -p:ZeroCheckReferencedTables=true -p:ZeroTarget="$target"; then
            fail "$name" "$target build failed"; return
        fi
        case "$target" in c64) file=App.prg ;; r4) file=App.elf ;; esac
        if [ ! -s "$dir/App/bin/Release/$TFM/$target/$file" ]; then fail "$name" "no $target/$file"; return; fi
        if ! grep -q 'warning ZERO024: Lookup.table.*64 elements' "$LOG"; then
            fail "$name" "no ZERO024 for the library on $target"; return
        fi
    done
    pass "$name ($targets)"
}

# The other targets: bflat writes the program under another name (it names
# the C# entry program's assembly after it), the build copies it.
test_fsharp_cross_targets() {
    local name="F# cross targets" dir other other_arch
    can_build "$name" || return
    dir=$(fixture fsapp fs-cross)
    if ! run_in "$dir" fs-cross-win build -p:ZeroTarget=win-x64; then fail "$name" "win-x64 build failed"; return; fi
    if ! is_pe "$dir/bin/Debug/$TFM/win-x64/fsapp.exe"; then fail "$name" "fsapp.exe isn't a Windows program"; return; fi
    if [ "$HOST_ARCH_NAME" = x64 ]; then other=linux-arm64; other_arch=aarch64; else other=linux-x64; other_arch=x86-64; fi
    if ! run_in "$dir" fs-cross-linux build -p:ZeroTarget=$other; then fail "$name" "$other build failed"; return; fi
    if ! is_elf "$dir/bin/Debug/$TFM/$other/fsapp" "$other_arch"; then fail "$name" "not an ELF for $other_arch"; return; fi
    if ! run_in "$dir" fs-cross-uefi build -p:ZeroTarget=uefi-x64; then fail "$name" "uefi-x64 build failed"; return; fi
    if ! is_efi_app "$dir/bin/Debug/$TFM/uefi-x64/fsapp.efi" x64; then fail "$name" "fsapp.efi isn't a UEFI application"; return; fi
    pass "$name"
}

# The C64 game in F# (samples/Paddles.fs): it builds for the C64 and fits;
# where VICE and ./setup.sh --c64's tools are, it plays its test match, which
# must be the C# game's (tests/expected/Paddles.txt): the same score, hits
# and frames, and nothing allocated while playing.
test_fsharp_c64() {
    local name="F# on the C64" dir prg size
    can_build "$name" || return
    case "$HOST_RID" in
        linux-x64|win-x64) ;;
        osx-arm64)
            if ! docker info > /dev/null 2>&1; then skip "$name" "on a Mac the C64 needs Docker, which isn't running"; return; fi ;;
        *) skip "$name" "not a host for the C64"; return ;;
    esac
    dir=$(fixture fspaddles)
    if ! run_in "$dir" fspaddles build -p:ZeroTarget=c64; then fail "$name" "dotnet build failed"; return; fi
    prg=$dir/bin/Debug/$TFM/c64/fspaddles.prg
    if [ ! -s "$prg" ]; then fail "$name" "no $prg"; return; fi
    if [ "$(head -c 2 "$prg" | od -An -tx1 | tr -d ' \n')" != 0108 ]; then fail "$name" "fspaddles.prg doesn't load at \$0801"; return; fi
    # About 50 KB for the program, its heap and its stack.
    size=$(wc -c < "$prg" | tr -d ' ')
    if [ "$size" -gt 45000 ]; then fail "$name" "fspaddles.prg is $size bytes, more than 45000"; return; fi
    if ! bash -c 'source ./env.sh && find_c64_emulator > /dev/null && [ -x "$LLVM_MOS/bin/llvm-nm" ]' 2> /dev/null; then
        echo "     (no VICE or ./setup.sh --c64 tools: built, not run)"
        pass "$name"
        return
    fi
    mkdir -p bin/c64
    cp "$prg" bin/c64/FsPaddles.prg
    cp "$prg.elf" bin/c64/FsPaddles.prg.elf
    LOG=$WORK/fspaddles-run.log
    if ! c64/run.sh FsPaddles < tests/input/Paddles.txt > "$WORK/fspaddles.out" 2> "$LOG"; then
        fail "$name" "the test match failed: $(tr '\n' ' ' < "$WORK/fspaddles.out")"; return
    fi
    if ! same_output "$WORK/fspaddles.out" tests/expected/Paddles.txt "$WORK/fspaddles.diff"; then
        fail "$name" "not the C# game's match: $(cat "$WORK/fspaddles.diff")"; return
    fi
    pass "$name"
}

test_fsharp_span_helpers() {
    local name="F# span helpers" dir mode handler prg
    can_build "$name" || return
    dir=$(fixture fstoplevel fs-span-helpers)
    cp "$ROOT/samples/SpanHelpers.fs" "$dir/Program.fs"
    if ! run_in "$dir" fs-span-zero build -p:WarningsAsErrors=FS0009; then fail "$name" "zero build failed"; return; fi
    if ! "$(exe "$dir/bin/Debug/$TFM/fstoplevel")" > "$WORK/fs-span.out" ||
       ! same_output "$WORK/fs-span.out" "$ROOT/tests/expected/SpanHelpers.fs.txt" "$WORK/fs-span.diff"; then
        fail "$name" "zero output differs"; return
    fi
    if dotnet_target_usable; then
        for mode in Zero Net; do
            if ! run_in "$dir" "fs-span-dotnet-$mode" build -p:ZeroTarget=dotnet -p:ZeroDotnetTypes="$mode" -p:WarningsAsErrors=FS0009; then
                fail "$name" ".NET $mode build failed"; return
            fi
            if ! dotnet "$dir/bin/Debug/net11.0/fstoplevel.dll" > "$WORK/fs-span.out" ||
               ! same_output "$WORK/fs-span.out" "$ROOT/tests/expected/SpanHelpers.fs.txt" "$WORK/fs-span.diff"; then
                fail "$name" ".NET $mode output differs"; return
            fi
        done
        # Without the explicit open, an ordinary Net consumer gets no Span module.
        sed '/^open Microsoft.FSharp.Core.ZeroSpanHelpers/d' "$ROOT/samples/SpanHelpers.fs" > "$dir/Program.fs"
        if run_in "$dir" fs-span-no-open build -p:ZeroTarget=dotnet -p:ZeroDotnetTypes=Net ||
           ! grep -q "FS0039.*stackalloc" "$LOG"; then
            fail "$name" "Net package still opens the helpers"; return
        fi
    else
        echo "     (.NET builds unavailable on this host)"
    fi
    # A tiny program that exercises the inline helpers on a 16-bit target.
    # A symbol search cannot tell whether an inline function ran.
    if c64_usable; then
        cat > "$dir/Program.fs" <<'FS'
open System
open System.Runtime.CompilerServices

[<MethodImpl(MethodImplOptions.NoInlining)>]
let roundtrip count =
    let words = Span.stackalloc<uint16> count
    words[0] <- 123us
    let bytes = Span.cast<uint16, byte> words
    let view = Span.castReadOnly<byte, uint16> (Span.asReadOnly bytes)
    int view[0] + view.Length

// Exactly 0x8000 bytes. Widening the native size as signed rejects it.
Out.Write(int64 (roundtrip 16384))
Out.Line()
FS
        if ! run_in "$dir" fs-span-c64 build -c Release -p:ZeroTarget=c64 -p:ZeroC64StackReserve=32768; then
            fail "$name" "C64 build failed"; return
        fi
        prg="$dir/bin/Release/$TFM/c64/fstoplevel.prg"
        if bash -c 'source ./env.sh && find_c64_emulator > /dev/null && [ -x "$LLVM_MOS/bin/llvm-nm" ]' 2>/dev/null; then
            mkdir -p bin/c64
            cp "$prg" bin/c64/FsSpan.prg
            cp "$prg.elf" bin/c64/FsSpan.prg.elf
            LOG=$WORK/fs-span-c64-run.log
            if ! c64/run.sh FsSpan </dev/null > "$WORK/fs-span-c64.out" 2> "$LOG" ||
               [ "$(tr -d '\r\n' < "$WORK/fs-span-c64.out")" != 16507 ]; then
                fail "$name" "C64 span roundtrip failed"; return
            fi
        else
            echo "     (no VICE or C64 tools: built, not run)"
        fi
    else
        echo "     (this host cannot build for the C64)"
    fi
    for handler in 'with _ ->' finally; do
        cat > "$dir/Program.fs" <<FS
open System
let test n =
    try Out.Line("try")
    $handler
        let values = Span.stackalloc<int> n
        Out.Write(int64 values.Length)
test 3
FS
        if run_in "$dir" "fs-span-${handler%% *}" build || ! grep -q 'ZERO015.*Span.stackalloc' "$LOG"; then
            fail "$name" "missing diagnostic for $handler"; return
        fi
    done
    pass "$name"
}

test_fsharp_incremental() {
    local name="F# incremental" dir
    can_build "$name" || return
    dir=$(fixture fsapp fs-incremental)
    if ! run_in "$dir" fs-incremental-1 build -v:n || ! ran_bflat; then fail "$name" "the first build didn't run bflat"; return; fi
    if ! run_in "$dir" fs-incremental-2 build -v:n || ran_bflat; then fail "$name" "an unchanged project ran bflat again"; return; fi
    sleep 1; touch "$dir/Shapes.fs"
    if ! run_in "$dir" fs-incremental-3 build -v:n || ! ran_bflat; then fail "$name" "a changed source didn't run bflat"; return; fi
    pass "$name"
}

test_fsharp_publish() {
    local name="F# publish" dir exe
    can_build "$name" || return
    dir=$(fixture fsapp fs-publish)
    if ! run_in "$dir" fs-publish publish -o "$(native_path "$dir/out")"; then fail "$name" "dotnet publish failed"; return; fi
    exe=$(exe "$dir/out/fsapp")
    if ! is_host_program "$exe"; then fail "$name" "no program in the publish folder"; return; fi
    if [ -f "$dir/out/fsapp.dll" ]; then fail "$name" "the IL was published"; return; fi
    "$exe" > /dev/null
    if [ $? != 7 ]; then fail "$name" "the published program didn't run"; return; fi
    pass "$name"
}

# An F# native library: fixtures/nativelib's exports written in F#
# (structs, pointers, static initialization), called by the same C program,
# loaded at run time and linked. bflat exports what it compiles from C#, so
# the SDK makes a C# export for each F# one.
test_fsharp_native_library() {
    local name="F# native library" dir lib cc caller out exported ldl=
    can_build "$name" || return
    dir=$(fixture fsnativelib)
    if ! run_in "$dir" fsnativelib build; then fail "$name" "dotnet build failed"; return; fi
    lib=$dir/bin/Debug/$TFM/native/fsnativelib$HOST_LIB_EXT
    if [ ! -f "$lib" ]; then fail "$name" "no $lib"; return; fi
    local expected
    expected=$(printf '%s\n' nl_add nl_cctor_value nl_mul_long nl_negate nl_offset nl_remember nl_scale nl_sum)
    case "$HOST_OS" in
        Linux)  exported=$(nm -D --defined-only "$lib" | awk '{print $3}' | sed 's/@.*//' | sort) ;;
        Darwin) exported=$(nm -gU "$lib" | awk '{print $3}' | sed 's/^_//' | sort) ;;
        *)      exported=$expected
                if [ ! -f "$dir/bin/Debug/$TFM/native/fsnativelib.lib" ]; then fail "$name" "no import library"; return; fi ;;
    esac
    if [ "$exported" != "$expected" ]; then fail "$name" "exports: $(echo $exported)"; return; fi
    if ! cc=$(c_compiler); then skip "$name" "no C compiler"; return; fi
    [ "$HOST_OS" = Linux ] && ldl=-ldl
    caller=$(exe "$WORK/fsnativelib-caller")
    LOG=$WORK/fsnativelib-cc.log
    if ! "$cc" "$(native_path "$ROOT/sdk/test/fixtures/nativelib-c/main.c")" -o "$(native_path "$caller")" $ldl > "$LOG" 2>&1; then
        fail "$name" "the C caller didn't compile"; return
    fi
    expected=$(head -8 "$ROOT/sdk/test/fixtures/nativelib-caller/expected.txt" | tr -d '\r')
    out=$("$caller" "$(native_path "$lib")" 2>&1 | tr -d '\r')
    if [ "$out" != "$expected" ]; then fail "$name" "printed: $(echo $out)"; return; fi
    if [ "$HOST_OS" != Windows ]; then
        caller=$WORK/fsnativelib-linked-caller
        if ! "$cc" -DLINKED "$ROOT/sdk/test/fixtures/nativelib-c/main.c" "$lib" -Wl,-rpath,"$(dirname "$lib")" -o "$caller" > "$LOG" 2>&1; then
            fail "$name" "the linked C caller didn't link"; return
        fi
        out=$("$caller" 2>&1)
        if [ "$out" != "$expected" ]; then fail "$name" "linked, printed: $(echo $out)"; return; fi
    fi
    pass "$name"
}

# The other targets' libraries, and Windows' import library, which the SDK
# makes again: bflat's names the DLL it was built as (zero-native.dll).
test_fsharp_native_library_cross() {
    local name="F# native library cross" dir other other_arch
    can_build "$name" || return
    dir=$(fixture fsnativelib fsnativelib-cross)
    if ! run_in "$dir" fsnativelib-cross-win build -p:ZeroTarget=win-x64; then fail "$name" "win-x64 build failed"; return; fi
    if ! is_pe_dll "$dir/bin/Debug/$TFM/win-x64/native/fsnativelib.dll"; then fail "$name" "no Windows DLL"; return; fi
    if ! LC_ALL=C grep -aq 'fsnativelib\.dll' "$dir/bin/Debug/$TFM/win-x64/native/fsnativelib.lib"; then
        fail "$name" "the import library doesn't name fsnativelib.dll"; return
    fi
    # arm64: the import library is made for its machine (/machine:arm64).
    if ! run_in "$dir" fsnativelib-cross-win-arm64 build -p:ZeroTarget=win-arm64; then fail "$name" "win-arm64 build failed"; return; fi
    if ! is_pe_dll "$dir/bin/Debug/$TFM/win-arm64/native/fsnativelib.dll" || ! is_pe_for "$dir/bin/Debug/$TFM/win-arm64/native/fsnativelib.dll" arm64; then
        fail "$name" "no Windows arm64 DLL"; return
    fi
    if ! LC_ALL=C grep -aq 'fsnativelib\.dll' "$dir/bin/Debug/$TFM/win-arm64/native/fsnativelib.lib"; then
        fail "$name" "the arm64 import library doesn't name fsnativelib.dll"; return
    fi
    if [ "$HOST_ARCH_NAME" = x64 ]; then other=linux-arm64; other_arch=aarch64; else other=linux-x64; other_arch=x86-64; fi
    if ! run_in "$dir" fsnativelib-cross-linux build -p:ZeroTarget=$other; then fail "$name" "$other build failed"; return; fi
    if ! is_elf_shared "$dir/bin/Debug/$TFM/$other/native/fsnativelib.so"; then fail "$name" "no shared library for $other"; return; fi
    pass "$name"
}

# An F# library's bindings, made from its IL, called from C#.
test_fsharp_native_library_bindings() {
    local name="F# native library bindings" dir
    can_build "$name" || return
    dir=$(fixture fsnativelib-app fs-bindings/fsnativelib-app)
    fixture fsnativelib fs-bindings/fsnativelib > /dev/null
    if ! run_in "$dir" fs-bindings build; then fail "$name" "dotnet build failed"; return; fi
    dotnet "$dir/bin/Debug/net10.0/fsnativelib-app.dll" > "$WORK/fs-bindings.out" 2>&1
    if ! same_output "$WORK/fs-bindings.out" "$dir/expected.txt" "$WORK/fs-bindings.diff"; then
        fail "$name" "$(cat "$WORK/fs-bindings.diff")"; return
    fi
    pass "$name"
}

# An F# program calls a C# native library through the F# bindings
# (bin/MathLib.Interop.fs); the library is copied to the program's folder.
test_fsharp_program_calls_native_library() {
    local name="F# program calls native library" dir out
    can_build "$name" || return
    dir=$(fixture nativelib-fsapp)
    fixture nativelib nativelib-fsapp/MathLib > /dev/null
    mv "$dir/MathLib/nativelib.csproj" "$dir/MathLib/MathLib.csproj"
    if ! run_in "$dir/App" nativelib-fsapp build; then fail "$name" "dotnet build failed"; return; fi
    if [ ! -f "$dir/App/bin/Debug/net10.0/MathLib$HOST_LIB_EXT" ]; then fail "$name" "MathLib$HOST_LIB_EXT wasn't copied to the program"; return; fi
    out=$(dotnet "$dir/App/bin/Debug/net10.0/App.dll" 2>&1 | tr -d '\r')
    if [ "$out" != $'add 5\noffset 11,22' ]; then fail "$name" "printed: $out"; return; fi
    pass "$name"
}

# The F# bindings of every kind of type (fixtures/interoplib), called from F#:
# the same output as the C# program's.
test_fsharp_native_library_bindings_all_types() {
    local name="F# bindings of every type" dir
    can_build "$name" || return
    dir=$(fixture interoplib-fsapp fs-all-bindings/interoplib-fsapp)
    fixture interoplib fs-all-bindings/interoplib > /dev/null
    if ! run_in "$dir" fs-all-bindings build; then fail "$name" "dotnet build failed"; return; fi
    dotnet "$dir/bin/Debug/net10.0/interoplib-fsapp.dll" > "$WORK/fs-all-bindings.out" 2>&1
    if ! same_output "$WORK/fs-all-bindings.out" "$ROOT/sdk/test/fixtures/interoplib-app/expected.txt" "$WORK/fs-all-bindings.diff"; then
        fail "$name" "$(cat "$WORK/fs-all-bindings.diff")"; return
    fi
    pass "$name"
}

# An export C can't call (a bool) or reach (a private function): ZERO005.
test_fsharp_native_library_errors() {
    local name="F# native library errors" dir
    dir=$(fixture fsnativelib fsnativelib-errors)
    printf '\n    [<UnmanagedCallersOnly(EntryPoint = "nl_flag")>]\n    let flag (b: bool) = b\n' >> "$dir/Exports.fs"
    if run_in "$dir" fsnativelib-errors build; then fail "$name" "a bool export built"; return; fi
    if ! grep -q 'ZERO005.*nl_flag.*bool' "$LOG"; then fail "$name" "no ZERO005 for the bool"; return; fi
    dir=$(fixture fsnativelib fsnativelib-errors)
    printf '\n    [<UnmanagedCallersOnly(EntryPoint = "nl_hidden")>]\n    let private hidden (x: int) = x\n' >> "$dir/Exports.fs"
    if run_in "$dir" fsnativelib-errors-private build; then fail "$name" "a private export built"; return; fi
    if ! grep -q 'ZERO005.*nl_hidden.*public' "$LOG"; then fail "$name" "no ZERO005 for the private function"; return; fi
    pass "$name"
}

ALL_TESTS=(zero_prove temporary temporary_arena temporary_docs temporary_async temporary_requests temporary_rounds temporary_reflection temporary_channels temporary_waits temporary_threads temporary_cache temporary_script temporary_compression temporary_database temporary_arrays temporary_tensors temporary_processes temporary_network temporary_tls temporary_certificates temporary_crypto temporary_file_operations temporary_console temporary_printf temporary_recovery temporary_streams temporary_json temporary_json_reader temporary_regex temporary_builders temporary_dates temporary_culture temporary_sorting temporary_json_views temporary_json_node temporary_json_writer temporary_json_serializer temporary_xml temporary_xml_serializer temporary_xdocument temporary_dom temporary_files temporary_http temporary_http_docs temporary_sse temporary_websocket temporary_vector temporary_friend temporary_dotnet host_packages payload_complete handlers_that_allocate threads_shared hello_compiles console_is_an_error old_dotnet_sdk_refused unions_compile plain_packages_refused
    optional_libraries optional_wasm configuration injection
    pipelines http_server authentication script logging log_extensions one_reference options
    database
    fsharp_wasm
    generic_witness
    native_hello_runs exception_handling exception_examples exception_library exception_state exception_noalloc exception_interrupt exception_vector musl musl_archive cross_targets android_target c64_target cx16_target wasm_target web_tutorial arm_target native_source gpu_template gpu_errors cuda_build cuda_errors bad_target dotnet_target dotnet_publish dotnet_net_types dotnet_fsharp dotnet_target_errors path_with_spaces compile_items incremental
    bflat_failure_fails_the_build size strip_symbols crash_trace crash_trace_names allocation_report_names allocation_report ideograph_orders debug_unoptimized debug_guards mac_debug_object_kept windows_debugger lldb_properties macos_error
    project_reference library_change_rebuilds pack_and_package_reference version_mismatch templates todo_templates
    custom_packages_folder dotnet_run publish extra_dll_imports library_import source_generator source_generator_package source_generator_elsewhere fsharp_source_generator fsharp_source_generator_library json_context xml_serializer inherited_settings clean_and_rebuild
    targets_side_by_side zero_targets zero_targets_library small_targets_enum_names zero_targets_errors language_settings_forwarded target_framework_is_an_error read_only_packages_folder
    release_tag_check payload_folder_guard target_from_directory_targets upgrade_from_0_1_0
    long_command_line windows_builds_linux unusual_packages_folder crlf_input
    artifacts_path_with_spaces trim_windows_layout trim_stamp llama_template sdl_template pico_template
    framework_from_property newer_sdk_library
    native_array_loops mac_target mac_target_links_libm_and_threads mac_target_path_with_spaces mac_target_undefined_import
    ios_simulator_target ios_simulator_errors
    trim_macos_layout mac_host_builds_all_targets mac_target_common_libc mac_target_user_tbd mac_target_newer_dylib
    zero_skill port_check first_port
    tutorial_steps fsharp_doc_samples doc_programs simd_instruction_set static_constructor_threads comptime comptime_limits comptime_bitcode fsharp_tables fsharp_tables_c64 failure_keeps_output
    native_library_dotnet native_library_exports native_library_two native_library_unload native_library_errors
    native_library_not_packable native_library_publish native_library_incremental native_library_clean
    native_library_path_with_spaces native_library_with_zero_reference native_library_dotted_name
    native_library_c native_library_c_linked native_library_with_zero_exe native_library_cross
    link_library link_library_passed_on link_library_newer_glibc sdl3 sdl3_windows
    native_library_name_with_spaces native_library_reference_kinds native_library_app_recipe native_library_bindings
    native_library_visual_studio
    fsharp_program fsharp_printf fsharp_printf_scope invalid_il_fails_the_build extended_layout extended_layout_c64 extended_layout_dotnet fsharp_collections fsharp_shapes fsharp_generated_shapes csharp_shapes enum_events fsharp_enum_events versions wide_integers ordered_collections large_integers fsharp_bigint concurrent_collections alternate_lookups frozen_collections immutable_collections immutable_sequences immutable_sorted_collections immutable_updates generic_numbers checked_numbers binary_data numeric_parsing numeric_formatting network_uris fsharp_thoth fsharp_thoth_pico2 fsharp_builders fsharp_async fsharp_arena_post fsharp_catch fsharp_memory fsharp_must_not_compile fsharp_scratch_ref_struct_state fsharp_unsafe_calls fsharp_unsafe_calls_libraries statics_filled_on_first_use fsharp_decimal fsharp_top_level fsharp_libraries fsharp_cross_targets fsharp_incremental fsharp_publish fsharp_c64 fsharp_span_helpers
    fsharp_core_apis
    fsharp_quotations
    fsharp_quotations_c64
    reflection
    temporary_finally
    csharp_fsharp_library csharp_fsharp_library_bitcode
    fsharp_native_library fsharp_native_library_cross fsharp_native_library_errors
    fsharp_native_library_bindings fsharp_program_calls_native_library fsharp_native_library_bindings_all_types)

# sdk/trim-windows-layout.sh with a stub objdump: a DLL that lld.exe imports
# is found whatever its capitals, and an objdump failure stops the trim
# instead of leaving the DLLs out.
test_trim_windows_layout() {
    local name="trim windows layout" d=$WORK/trimwin
    rm -rf "$d" && mkdir -p "$d/linux/bin" "$d/linux/lib" "$d/win/bin" "$d/win/lib" "$d/stub"
    touch "$d/linux/bflat" "$d/linux/bin/lld" "$d/linux/libfoo.so" "$d/linux/lib/zero.txt"
    touch "$d/win/bflat.exe" "$d/win/bin/lld.exe" "$d/win/foo.dll" "$d/win/lib/zero.txt" "$d/win/bin/Zlib1.dll"
    cat > "$d/stub/objdump" <<'STUB'
#!/usr/bin/env bash
[ -n "${STUB_FAIL:-}" ] && { echo "objdump: file format not recognized" >&2; exit 1; }
case "$2" in *lld.exe) printf '\tDLL Name: ZLIB1.DLL\r\n\tDLL Name: KERNEL32.dll\r\n' ;; esac
STUB
    chmod +x "$d/stub/objdump"
    LOG=$d/trim.log
    if ! PATH="$d/stub:$PATH" sdk/trim-windows-layout.sh "$d/win" "$d/linux" "$d/out" > "$LOG" 2>&1; then fail "$name" "the trim failed"; return; fi
    if [ -z "$(find "$d/out/bin" -name Zlib1.dll)" ]; then fail "$name" "bin/Zlib1.dll (imported as ZLIB1.DLL) is missing"; return; fi
    if [ ! -f "$d/out/foo.dll" ] || [ ! -f "$d/out/lib/zero.txt" ]; then fail "$name" "the mapped files are missing"; return; fi
    if STUB_FAIL=1 PATH="$d/stub:$PATH" sdk/trim-windows-layout.sh "$d/win" "$d/linux" "$d/out" > "$LOG" 2>&1; then fail "$name" "an objdump failure was ignored"; return; fi
    if ! grep -q "objdump" "$LOG"; then fail "$name" "the error doesn't name objdump"; return; fi
    pass "$name"
}

# sdk/trim-host.sh redoes a trimmed layout when any file it copied changes in
# the full layout, and names what's missing instead of failing on a cd.
test_trim_stamp() {
    local name="trim stamp" d=$WORK/trimstamp
    rm -rf "$d" && mkdir -p "$d/layouts/windows-x64/bin" "$d/layouts/windows-x64/lib" "$d/trimmed/linux-x64/bin" "$d/trimmed/linux-x64/lib" "$d/stub"
    touch "$d/trimmed/linux-x64/bflat" "$d/trimmed/linux-x64/bin/lld" "$d/trimmed/linux-x64/lib/zero.txt"
    touch "$d/layouts/windows-x64/bflat.exe" "$d/layouts/windows-x64/bin/lld.exe"
    echo one > "$d/layouts/windows-x64/lib/zero.txt"
    printf '#!/usr/bin/env bash\ntrue\n' > "$d/stub/objdump" && chmod +x "$d/stub/objdump"
    LOG=$d/trim.log
    if ! PATH="$d/stub:$PATH" sdk/trim-host.sh win-x64 "$d/layouts" "$d/trimmed" > "$LOG" 2>&1; then fail "$name" "the first trim failed"; return; fi
    echo two > "$d/layouts/windows-x64/lib/zero.txt"
    if ! PATH="$d/stub:$PATH" sdk/trim-host.sh win-x64 "$d/layouts" "$d/trimmed" > "$LOG" 2>&1; then fail "$name" "the second trim failed"; return; fi
    if [ "$(cat "$d/trimmed/win-x64/lib/zero.txt")" != two ]; then fail "$name" "a changed lib/ file didn't redo the trim"; return; fi
    rm -rf "$d/trimmed/linux-x64" "$d/trimmed/win-x64"
    if PATH="$d/stub:$PATH" sdk/trim-host.sh win-x64 "$d/layouts" "$d/trimmed" > "$LOG" 2>&1; then fail "$name" "win-x64 trimmed without a linux-x64 one"; return; fi
    if ! grep -q "linux-x64" "$LOG"; then fail "$name" "the error doesn't name linux-x64"; return; fi
    pass "$name"
}

# dotnet new zerollama: the Llama sample as a project, with the model from the
# ZeroCSharp.Stories260K package. It tells the repo sample's story, word for
# word, and builds for another target too.
test_llama_template() {
    local name="llama template" dir=$WORK/llamatemplate out other
    can_build "$name" || return
    rm -rf "$dir" && mkdir -p "$dir"
    fixture hello llamatemplate-config > /dev/null    # just for its nuget.config
    cp "$WORK/llamatemplate-config/nuget.config" "$dir/"
    dotnet new uninstall ZeroCSharp.Templates > /dev/null 2>&1 || true
    if ! run_in "$dir" llama-install new install "$FEED/ZeroCSharp.Templates.$VERSION.nupkg"; then fail "$name" "install failed"; return; fi
    if ! run_in "$dir" llama-new new zerollama -o Story; then fail "$name" "dotnet new zerollama failed"; return; fi
    if ! run_in "$dir/Story" llama-build build; then fail "$name" "the program didn't build"; return; fi
    out=$("$(exe "$dir/Story/bin/Debug/$TFM/Story")" | tr -d '\r')
    if [ "$out" != "$(tr -d '\r' < "$ROOT/tests/expected/Llama.txt")" ]; then fail "$name" "printed '$out'"; return; fi
    out=$(printf 'The dog ran.\n' | "$(exe "$dir/Story/bin/Debug/$TFM/Story")" -c -s 3 | tr -d '\r')
    if [[ "$out" != *"Tell a story together"* ]] || [ "$(wc -l <<< "$out")" -lt 3 ]; then fail "$name" "-c printed '$out'"; return; fi
    case "$HOST_RID" in win-x64) other=linux-x64 ;; *) other=win-x64 ;; esac
    if ! run_in "$dir/Story" llama-other build -p:ZeroTarget=$other; then fail "$name" "the $other build failed"; return; fi
    pass "$name"
}

# dotnet new zerosdl: the SDL 3 window, with ZeroCSharp.SDL3 from the feed.
# Every host builds it for Windows (SDL's DLL from the package next to it);
# where SDL 3 is installed, or on Windows, it runs a few frames headless.
test_sdl_template() {
    local name="sdl template" dir=$WORK/sdltemplate out run=
    can_build "$name" || return
    if [ ! -f "$FEED/ZeroCSharp.SDL3.$VERSION.nupkg" ]; then fail "$name" "the feed has no ZeroCSharp.SDL3"; return; fi
    rm -rf "$dir" "${NUGET_PACKAGES:-$HOME/.nuget/packages}/zerocsharp.sdl3/$VERSION_FOLDER" && mkdir -p "$dir"
    fixture hello sdltemplate-config > /dev/null    # just for its nuget.config
    cp "$WORK/sdltemplate-config/nuget.config" "$dir/"
    dotnet new uninstall ZeroCSharp.Templates > /dev/null 2>&1 || true
    if ! run_in "$dir" sdl-install new install "$FEED/ZeroCSharp.Templates.$VERSION.nupkg"; then fail "$name" "install failed"; return; fi
    if ! run_in "$dir" sdl-new new zerosdl -o Game; then fail "$name" "dotnet new zerosdl failed"; return; fi
    if ! grep -q "ZeroCSharp.Sdk/$VERSION" "$dir/Game/Game.csproj" || [ ! -f "$dir/Game/.vscode/launch.json" ]; then fail "$name" "the project isn't filled in"; return; fi
    if ! run_in "$dir/Game" sdl-win build -p:ZeroTarget=win-x64; then fail "$name" "the win-x64 build failed"; return; fi
    if ! ls "$dir/Game/bin/Debug/$TFM/win-x64" | grep -qx SDL3.dll; then fail "$name" "no SDL3.dll next to the Windows program"; return; fi
    case "$HOST_OS" in
        Windows) run=win ;;
        Linux)   compgen -G '/usr/lib/*/libSDL3.so' > /dev/null && run=linux ;;
        Darwin)  [ -f /opt/homebrew/lib/libSDL3.dylib ] && run=mac ;;
    esac
    if [ -n "$run" ]; then
        if ! run_in "$dir/Game" sdl-build build; then fail "$name" "the program didn't build"; return; fi
        case "$run" in
            win)   out=$(SDL_VIDEO_DRIVER=dummy SDL_RENDER_DRIVER=software "$(exe "$dir/Game/bin/Debug/$TFM/Game")" --frames 30 2>&1 | tr -d '\r') ;;
            linux) out=$(SDL_VIDEO_DRIVER=offscreen "$dir/Game/bin/Debug/$TFM/Game" --frames 30 2>&1) ;;
            mac)   out=$("$dir/Game/bin/Debug/$TFM/Game" --frames 30 2>&1) ;;
        esac
        if [ "$out" != "30 frames, square at 330,220" ]; then fail "$name" "printed '$out'"; return; fi
    fi
    pass "$name"
}

# dotnet new zeropico: a microcontroller program, for the Pico 2 by default and
# for the Uno R4 with --board r4. Both build; where qemu-system-arm is
# installed, dotnet run blinks in QEMU and prints its two lines.
test_pico_template() {
    local name="pico template" dir=$WORK/picotemplate board out
    can_build "$name" || return
    if [ "$HOST_RID" = osx-arm64 ] && ! docker info > /dev/null 2>&1; then
        skip "$name" "on a Mac the microcontrollers need Docker, which isn't running"; return
    fi
    rm -rf "$dir" && mkdir -p "$dir"
    fixture hello picotemplate-config > /dev/null    # just for its nuget.config
    cp "$WORK/picotemplate-config/nuget.config" "$dir/"
    dotnet new uninstall ZeroCSharp.Templates > /dev/null 2>&1 || true
    if ! run_in "$dir" pico-install new install "$FEED/ZeroCSharp.Templates.$VERSION.nupkg"; then fail "$name" "install failed"; return; fi
    for board in pico2 r4; do
        if ! run_in "$dir" pico-new-$board new zeropico -o Blinky-$board --board $board; then fail "$name" "dotnet new zeropico --board $board failed"; return; fi
        if ! grep -q "<ZeroTarget>$board</ZeroTarget>" "$dir/Blinky-$board/Blinky-$board.csproj"; then fail "$name" "the $board project doesn't target $board"; return; fi
        if ! run_in "$dir/Blinky-$board" pico-build-$board build; then fail "$name" "the $board program didn't build"; return; fi
        if command -v qemu-system-arm > /dev/null 2>&1; then
            if ! run_in "$dir/Blinky-$board" pico-run-$board run < /dev/null; then fail "$name" "dotnet run ($board) failed"; return; fi
            out=$(grep -E "Hello from C#|Blinked for" "$LOG" | tr -d '\r')
            if [ "$out" != $'Hello from C# on a microcontroller!\nBlinked for 5 seconds.' ]; then fail "$name" "dotnet run ($board) printed '$out'"; return; fi
        fi
    done
    if [ ! -s "$dir/Blinky-pico2/bin/Debug/$TFM/pico2/Blinky-pico2.uf2" ]; then fail "$name" "no .uf2 for the Pico 2"; return; fi
    pass "$name"
}

# The framework is ZeroFramework's (sdk/version.props), not made from the
# version: builds go to bin/<config>/<it>/, packed libraries to lib/<it>/
# with build/<id>.props naming the SDK version that built them.
test_framework_from_property() {
    local name="framework from property" framework dir list
    framework=$(sed -n 's|.*<ZeroFramework>\(.*\)</ZeroFramework>.*|\1|p' sdk/version.props)
    if [ -z "$framework" ]; then fail "$name" "sdk/version.props has no ZeroFramework"; return; fi
    if [ "$TFM" != "$framework" ]; then fail "$name" "TFM is $TFM, ZeroFramework $framework"; return; fi
    dir=$(app_with_lib frameworkprop)
    if ! run_in "$dir/Geometry" frameworkprop-pack pack -o "$WORK/frameworkfeed"; then fail "$name" "dotnet pack failed"; return; fi
    if [ ! -f "$dir/Geometry/bin/Release/$framework/Geometry.dll" ]; then fail "$name" "no bin/Release/$framework/Geometry.dll"; return; fi
    list=$(zip_list "$WORK/frameworkfeed/ZeroTest.Geometry.1.0.0.nupkg")
    if ! grep -qx "lib/$framework/Geometry.dll" <<< "$list"; then fail "$name" "the package has no lib/$framework/Geometry.dll"; return; fi
    if ! grep -qx "build/ZeroTest.Geometry.props" <<< "$list"; then fail "$name" "the package has no build/ZeroTest.Geometry.props"; return; fi
    pass "$name"
}

# A library built by a newer SDK may use what this one lacks: ZERO002, naming
# both versions. One from the same SDK, or an older (prerelease) one, builds.
test_newer_sdk_library() {
    local name="newer sdk library" dir src v app
    can_build "$name" || return
    dir=$(app_with_lib newersdk)
    rm -rf "$WORK/newersdk-feed" "$WORK/newersdk-src"
    if ! run_in "$dir/Geometry" newersdk-pack pack -o "$WORK/newersdk-feed"; then fail "$name" "dotnet pack failed"; return; fi
    for v in 99.0.0 "$VERSION" 0.3.0-preview1; do
        src=$WORK/newersdk-src/$v
        mkdir -p "$src" "$WORK/newersdk-feeds/$v"
        zip_extract "$WORK/newersdk-feed/ZeroTest.Geometry.1.0.0.nupkg" "$src"
        if [ ! -f "$src/build/ZeroTest.Geometry.props" ]; then fail "$name" "the package has no build/ZeroTest.Geometry.props"; return; fi
        # NuGet imports buildTransitive/'s copy when there is one: change both.
        for f in "$src/build/ZeroTest.Geometry.props" "$src/buildTransitive/ZeroTest.Geometry.props"; do
            sed -i.bak "s|SdkVersion=\"[^\"]*\"|SdkVersion=\"$v\"|" "$f" && rm -f "$f.bak"
        done
        rm -f "$WORK/newersdk-feeds/$v/ZeroTest.Geometry.1.0.0.nupkg"
        zip_dir "$src" "$WORK/newersdk-feeds/$v/ZeroTest.Geometry.1.0.0.nupkg"
        rm -rf "${NUGET_PACKAGES:-$HOME/.nuget/packages}/zerotest.geometry"
        app=$(fixture app-with-pkg "newersdk-app-$v")/App
        add_source "$app/../nuget.config" libs "$WORK/newersdk-feeds/$v"
        if [ "$v" = 99.0.0 ]; then
            if run_in "$app" "newersdk-$v" build; then fail "$name" "a library from SDK 99.0.0 was accepted"; return; fi
            if ! grep -q ZERO002 "$LOG" || ! grep -q "99.0.0" "$LOG" || ! grep -q "$VERSION" "$LOG"; then fail "$name" "no ZERO002 naming 99.0.0 and $VERSION"; return; fi
        elif ! run_in "$app" "newersdk-$v" build; then
            fail "$name" "a library from SDK $v was refused"; return
        fi
    done
    pass "$name"
}

# Compile for ELF and COFF. Run on a matching Linux or Windows host.
test_native_array_loops() {
    local name="native array loops" dir target action obj pattern file
    can_build "$name" || return
    if ! command -v clang >/dev/null; then skip "$name" "needs clang"; return; fi
    for target in linux-arm64 linux-x64 win-arm64 win-x64; do
        action=build
        [ "$HOST_RID" != "$target" ] || action=run
        pattern='(sqrt|mul)pd'
        file=loop.o
        [[ "$target" != win-* ]] || file=loop.obj
        [[ "$target" != *-arm64 ]] || pattern='f(sqrt|mul).*\.2d'
        dir=$(fixture native "$target-array-cs")
        cp samples/NBody.cs "$dir/Program.cs"
        obj="$dir/obj/Release/$TFM/$target/loops"
        if ! run_in "$dir" "$target-array-cs" "$action" -c Release -p:ZeroTarget="$target" ||
            [ ! -s "$obj/$file" ] || ! grep -Eq "$pattern" "$obj/loop.s" ||
            { [ "$action" = run ] && ! grep -q -- '-0.169073022' "$LOG"; }; then
            fail "$name" "$target C# loop failed"; return
        fi
        # The wrapper uses the project's language version. A custom
        # TargetName changes the file the tool receives in both languages.
        if [ "$target" = linux-arm64 ]; then
            if ! run_in "$dir" "$target-csharp14" build -c Release -p:ZeroTarget="$target" -p:TargetName=CustomCS -p:LangVersion=14 -p:Features=strict ||
                [ ! -s "$obj/$file" ]; then
                fail "$name" "C# 14 could not compile the optimized entry point"; return
            fi
        fi
        # A missing compiler on a rebuild must leave no previous object.
        if ! run_in "$dir" "$target-no-clang" build -c Release -p:ZeroTarget="$target" -p:ZeroClang=missing-zero-clang ||
            [ -f "$obj/$file" ]; then
            fail "$name" "$target stale optimization without Clang"; return
        fi
        # Clang can be installed without a backend for this target.
        # Its diagnostic must not turn the fallback into an MSBuild error.
        if [ "$target" = linux-arm64 ] && [ "$HOST_OS" != Windows ]; then
            printf '%s\n' '#!/bin/sh' 'echo "clang: error: unsupported target" >&2' 'exit 1' > "$dir/reject-clang"
            chmod +x "$dir/reject-clang"
            if ! run_in "$dir" "$target-rejected" build -c Release -p:ZeroTarget="$target" -p:ZeroClang="$dir/reject-clang" ||
                [ -f "$obj/$file" ] || ! grep -q 'unsupported target' "$LOG"; then
                fail "$name" "Clang diagnostic prevented fallback"; return
            fi
        fi
        # An index derived from the step count can escape the array.
        # Check the generated code without running the invalid program.
        sed '/static void AdvanceScalar/,/^    }/s/ref bodies\[j\];/ref bodies[steps];/' \
            samples/NBody.cs > "$dir/Program.cs"
        if ! run_in "$dir" "$target-unproven" build -c Release -p:ZeroTarget="$target" ||
            [ -f "$obj/$file" ] || ! grep -q zero_unproven_access "$obj/loop.s"; then
            fail "$name" "$target unproven access was not rejected"; return
        fi
        # bflat roots named exports in its entry assembly. Moving this
        # program behind the generated wrapper would drop that root.
        cp samples/NBody.cs "$dir/Program.cs"
        cat > "$dir/Export.cs" <<'CS'
static class Exports
{
    [System.Runtime.InteropServices.UnmanagedCallersOnly(EntryPoint = "loop_export")]
    public static int Value() => 42;
}
CS
        if ! run_in "$dir" "$target-export" build -c Release -p:ZeroTarget="$target" ||
            [ -f "$obj/$file" ]; then
            fail "$name" "$target lost the entry assembly with a native export"; return
        fi
        cat > "$dir/Export.cs" <<'CS'
static class Exports
{
    [System.Runtime.RuntimeExport("loop_export")]
    public static int Value() => 42;
}
CS
        if ! run_in "$dir" "$target-runtime-export" build -c Release -p:ZeroTarget="$target" ||
            [ -f "$obj/$file" ]; then
            fail "$name" "$target lost the entry assembly with a runtime export"; return
        fi
        dir=$(fixture wasmloops "$target-array-fs")
        cp scripts/nbody-autovec/Kernel.fs "$dir/"
        obj="$dir/obj/Release/$TFM/$target/loops"
        if ! run_in "$dir" "$target-array-fs" "$action" -c Release -p:ZeroTarget="$target" ||
            [ ! -s "$obj/$file" ] || ! grep -Eq "$pattern" "$obj/loop.s" ||
            { [ "$action" = run ] && ! grep -q 'array loops passed' "$LOG"; }; then
            fail "$name" "$target F# loop or length fallback failed"; return
        fi
        if [ "$action" = run ] && [ "$HOST_OS" = Linux ]; then
            if ! clang "$dir/readonly-mass.c" "$obj/$file" -o "$dir/readonly-mass" || ! "$dir/readonly-mass"; then
                fail "$name" "$target loop wrote an untouched field"; return
            fi
        fi
        # With no EntryPoint attribute, fsc emits main@ inside a
        # <StartupCode$...> type. The normal F# SDK wrapper calls it.
        sed '/EntryPoint/d' sdk/test/fixtures/wasmloops/Program.fs > "$dir/Program.fs"
        printf '\ndo main () |> ignore\n' >> "$dir/Program.fs"
        if ! run_in "$dir" "$target-top-level" "$action" -c Release -p:ZeroTarget="$target" -p:TargetName=CustomFS ||
            [ ! -s "$obj/$file" ] ||
            { [ "$action" = run ] && ! grep -q 'array loops passed' "$LOG"; }; then
            fail "$name" "$target F# top-level loop failed"; return
        fi
    done
    pass "$name"
}

# osx-arm64 from any build machine: bflat compiles, ld64.lld links against the
# payload's libSystem.tbd. The programs are kept in $WORK/mac-built/<host>/
# for CI, which runs them on a Mac (sdk.yml, *-built-macos).
test_mac_target() {
    local name="mac target" dir
    can_build "$name" || return
    if [ "$HOST_RID" = osx-arm64 ]; then
        dir=$(fixture native mac-array-cs)
        cp samples/NBody.cs "$dir/Program.cs"
        if ! run_in "$dir" mac-array-cs run -c Release -p:ZeroTarget=osx-arm64 ||
            [ ! -s "$dir/obj/Release/$TFM/zero-native.osx-arm64.o.simd.o" ] ||
            ! grep -Fq 'fsqrt.2d' "$dir/obj/Release/$TFM/zero-native.osx-arm64.o.loops.s" ||
            ! grep -q -- '-0.169073022' "$LOG"; then
            fail "$name" "C# native array loop failed"; return
        fi
        # A global type and a namespaced one flatten to the same name.
        # Rebuild in place to catch a leftover optimized object as well.
        echo 'static class NBodySample_Program { public static void AdvanceScalar() {} }' > "$dir/Collision.cs"
        if ! run_in "$dir" mac-array-collision run -c Release -p:ZeroTarget=osx-arm64 ||
            [ -f "$dir/obj/Release/$TFM/zero-native.osx-arm64.o.simd.o" ] ||
            ! grep -q -- '-0.169073022' "$LOG"; then
            fail "$name" "ambiguous native method name did not fall back"; return
        fi
        dir=$(fixture wasmloops mac-array-fs)
        cp scripts/nbody-autovec/Kernel.fs "$dir/"
        if ! run_in "$dir" mac-array-fs run -c Release -p:ZeroTarget=osx-arm64 ||
            [ ! -s "$dir/obj/Release/$TFM/zero-native.osx-arm64.o.simd.o" ] ||
            ! grep -Fq 'fmul.2d' "$dir/obj/Release/$TFM/zero-native.osx-arm64.o.loops.s" ||
            ! grep -q 'array loops passed' "$LOG"; then
            fail "$name" "F# native array loop or fallback failed"; return
        fi
        if ! clang "$dir/readonly-mass.c" "$dir/obj/Release/$TFM/zero-native.osx-arm64.o.simd.o" -o "$dir/readonly-mass" ||
            ! "$dir/readonly-mass"; then
            fail "$name" "native loop wrote an untouched field or skipped the optimized path"; return
        fi
    fi
    dir=$(fixture native mactarget)
    if ! run_in "$dir" mactarget build -p:ZeroTarget=osx-arm64; then fail "$name" "dotnet build failed"; return; fi
    if ! is_macho_arm64 "$dir/bin/Debug/$TFM/osx-arm64/native"; then fail "$name" "osx-arm64/native isn't an arm64 Mach-O program"; return; fi
    mkdir -p "$WORK/mac-built/$HOST_RID"
    cp "$dir/bin/Debug/$TFM/osx-arm64/native" "$WORK/mac-built/$HOST_RID/native"
    pass "$name"
}

# Threads and libm on macOS come from libSystem: the link must find them all.
test_mac_target_links_libm_and_threads() {
    local name="mac target links libm and threads" dir
    can_build "$name" || return
    dir=$(fixture threads macthreads)
    if ! run_in "$dir" macthreads build -p:ZeroTarget=osx-arm64; then fail "$name" "dotnet build failed"; return; fi
    if ! is_macho_arm64 "$dir/bin/Debug/$TFM/osx-arm64/threads"; then fail "$name" "osx-arm64/threads isn't an arm64 Mach-O program"; return; fi
    mkdir -p "$WORK/mac-built/$HOST_RID"
    cp "$dir/bin/Debug/$TFM/osx-arm64/threads" "$WORK/mac-built/$HOST_RID/threads"
    pass "$name"
}

# ZeroTarget=iossimulator-arm64: bflat's macOS object, marked as built for the
# iOS simulator (zero-bitcode macho-platform) and linked by the package's
# ld64.lld, so every host builds it. A path with spaces and a non-ASCII
# letter goes through the build and through dotnet run's launcher. On a Mac
# with a simulator, dotnet run starts it in the project's folder, with its
# arguments, and returns its exit code.
test_ios_simulator_target() {
    local name="ios simulator target" dir program code
    can_build "$name" || return
    dir=$(fixture iosrun "ios space/Zoë Ann")
    if ! run_in "$dir" iossim build -p:ZeroTarget=iossimulator-arm64; then fail "$name" "dotnet build failed"; return; fi
    program=$dir/bin/Debug/$TFM/iossimulator-arm64/iosrun
    if ! is_macho_arm64 "$program"; then fail "$name" "no arm64 Mach-O program"; return; fi
    if [ "$(macho_platform "$program")" != 7 ]; then fail "$name" "the program isn't built for the iOS simulator"; return; fi
    if [ "$HOST_RID" != osx-arm64 ]; then pass "$name (built; running needs a Mac)"; return; fi
    if ! xcrun simctl list devices available 2> /dev/null | grep -qE '^ +iPhone'; then
        skip "$name" "built; no iPhone simulator to run it in (Xcode's iOS platform)"; return
    fi
    code=0
    run_in "$dir" iossim-run run -p:ZeroTarget=iossimulator-arm64 -- "an argument" é || code=$?
    if [ "$code" != 3 ]; then fail "$name" "dotnet run exited with $code, not the program's 3"; return; fi
    if [ "$(tail -3 "$LOG")" != "$(printf 'in the project folder\nan argument\né')" ]; then
        fail "$name" "dotnet run printed something else"; return
    fi
    pass "$name"
}

# The iOS simulator takes programs only: no native libraries, no GPU kernels.
test_ios_simulator_errors() {
    local name="ios simulator errors" dir
    can_build "$name" || return
    dir=$(fixture nativelib iossimlib)
    if run_in "$dir" iossim-lib build -p:ZeroTarget=iossimulator-arm64; then fail "$name" "a native library built for the simulator"; return; fi
    if ! grep -q "ZeroTarget 'iossimulator-arm64' has no shared libraries" "$LOG"; then fail "$name" "no message about native libraries"; return; fi
    dir=$(fixture native iossimgpu)
    if run_in "$dir" iossim-gpu build -p:ZeroTarget=iossimulator-arm64 -p:ZeroGpu=Metal; then fail "$name" "ZeroGpu=Metal built for the simulator"; return; fi
    if ! grep -q "ZeroGpu=Metal builds for ZeroTarget osx-arm64" "$LOG"; then fail "$name" "no message about the GPU"; return; fi
    pass "$name"
}

test_mac_target_path_with_spaces() {
    local name="mac target path with spaces" dir
    can_build "$name" || return
    dir=$(fixture native "mac space/Zoë Ann")
    if ! run_in "$dir" macspaces build -p:ZeroTarget=osx-arm64; then fail "$name" "dotnet build failed"; return; fi
    if ! is_macho_arm64 "$dir/bin/Debug/$TFM/osx-arm64/native"; then fail "$name" "no arm64 Mach-O program"; return; fi
    pass "$name"
}

# A library built for a newer macOS than programs target (Homebrew's, built
# for the Mac it's on): lld's "has version 27.0, which is newer than target
# minimum of 12.0" isn't a warning, only a message in a -v:n log. The library
# is the nativelib fixture, linked again by the package's lld for macOS 27.
test_mac_target_newer_dylib() {
    local name="mac target newer dylib" lib app args lld newer out
    can_build "$name" || return
    lib=$(fixture nativelib macnewer-lib)
    if ! run_in "$lib" macnewer-lib build -p:ZeroTarget=osx-arm64; then fail "$name" "the library didn't build"; return; fi
    lld=${NUGET_PACKAGES:-$HOME/.nuget/packages}/zerocsharp.bflat.$HOST_RID/$VERSION_FOLDER/tools/bflat/bin/lld
    [ "$HOST_OS" = Windows ] && lld=$lld.exe
    newer=$(native_path "$WORK/macnewer/libnewer.dylib" | tr '\\' '/')
    mkdir -p "$WORK/macnewer"
    args=$(ls "$lib"/obj/Debug/"$TFM"/zero-link.osx-arm64.args)
    sed -e 's/-platform_version macos 12.0 12.0/-platform_version macos 27.0 27.0/' \
        -e 's|-install_name "@rpath/nativelib.dylib"|-install_name "@rpath/libnewer.dylib"|' \
        -e 's|-o "[^"]*"|-o "'"$newer"'"|' "$args" > "$WORK/macnewer/link.args"
    if ! "$lld" -flavor darwin @"$(native_path "$WORK/macnewer/link.args")" > "$WORK/macnewer-lld.log" 2>&1; then fail "$name" "relinking for macOS 27 failed"; return; fi
    app=$WORK/macnewer/App
    mkdir -p "$app"
    cp "$(fixture hello macnewer-config)/nuget.config" "$app/"
    printf '%s\n' "<Project Sdk=\"ZeroCSharp.Sdk/$VERSION\">" '  <PropertyGroup><OutputType>Exe</OutputType></PropertyGroup>' \
        "  <ItemGroup><ZeroLinkLibrary Include=\"$newer\" DllImport=\"newer\" /></ItemGroup>" '</Project>' > "$app/App.csproj"
    cat > "$app/Program.cs" <<'CS'
using System.Runtime.InteropServices;

public static class Program
{
    [DllImport("newer", EntryPoint = "nl_add")] static safe extern int Add(int a, int b);

    public static int Main()
    {
        Out.Line($"add {Add(2, 3)}");
        Out.Flush();
        return 0;
    }
}
CS
    if ! run_in "$app" macnewer-app build -p:ZeroTarget=osx-arm64; then fail "$name" "the program didn't build"; return; fi
    if grep -q "newer than target minimum" "$LOG" || ! grep -q " 0 Warning(s)" "$LOG"; then fail "$name" "the version line is a warning"; return; fi
    if ! run_in "$app" macnewer-app-v build -p:ZeroTarget=osx-arm64 --no-incremental -v:n || ! grep -q "newer than target minimum" "$LOG"; then
        fail "$name" "the version line isn't in the -v:n log"; return
    fi
    if [ "$HOST_OS" = Darwin ]; then
        out=$(DYLD_LIBRARY_PATH=$WORK/macnewer "$app/bin/Debug/$TFM/osx-arm64/App")
        if [ "$out" != "add 5" ]; then fail "$name" "printed '$out'"; return; fi
    fi
    pass "$name"
}

# A C function libSystem.tbd doesn't list: the link fails, naming it.
test_mac_target_undefined_import() {
    local name="mac target undefined import" dir
    can_build "$name" || return
    dir=$(fixture native macundefined)
    cat > "$dir/Program.cs" <<'CS'
using System.Runtime.InteropServices;
public static class Program
{
    [DllImport("libc")] static safe extern int zero_no_such_function();
    public static int Main() => zero_no_such_function();
}
CS
    if run_in "$dir" macundefined build -p:ZeroTarget=osx-arm64; then fail "$name" "the build succeeded"; return; fi
    if ! grep -q "_zero_no_such_function" "$LOG"; then fail "$name" "the error doesn't name _zero_no_such_function"; return; fi
    pass "$name"
}

# sdk/trim-macos-layout.sh with a stub otool: the linux-arm64 list mapped to
# macOS names (.so -> .dylib), plus a dylib bflat loads, found whatever its
# capitals; an otool failure stops the trim instead of leaving dylibs out.
test_trim_macos_layout() {
    local name="trim macos layout" d=$WORK/trimmac
    rm -rf "$d" && mkdir -p "$d/linux/bin" "$d/linux/lib/linux" "$d/mac/bin" "$d/mac/lib/linux" "$d/stub"
    touch "$d/linux/bflat" "$d/linux/bin/lld" "$d/linux/libjitinterface_arm64.so" "$d/linux/lib/linux/zero.txt"
    touch "$d/mac/bflat" "$d/mac/bin/lld" "$d/mac/libjitinterface_arm64.dylib" "$d/mac/lib/linux/zero.txt" "$d/mac/libExtra.dylib" "$d/mac/unused.dylib"
    cat > "$d/stub/otool" <<'STUB'
#!/usr/bin/env bash
[ -n "${STUB_FAIL:-}" ] && { echo "otool: can't open file" >&2; exit 1; }
echo "$2:"
case "$2" in *bflat) printf '\t@rpath/LIBEXTRA.dylib (compatibility version 1.0.0)\n\t/usr/lib/libSystem.B.dylib (compatibility version 1.0.0)\n' ;; esac
STUB
    chmod +x "$d/stub/otool"
    LOG=$d/trim.log
    if ! PATH="$d/stub:$PATH" sdk/trim-macos-layout.sh "$d/mac" "$d/linux" "$d/out" > "$LOG" 2>&1; then fail "$name" "the trim failed"; return; fi
    if [ ! -f "$d/out/libjitinterface_arm64.dylib" ] || [ ! -f "$d/out/lib/linux/zero.txt" ] || [ ! -f "$d/out/bin/lld" ]; then fail "$name" "the mapped files are missing"; return; fi
    if [ -z "$(find "$d/out" -maxdepth 1 -name libExtra.dylib)" ]; then fail "$name" "libExtra.dylib (loaded as LIBEXTRA.dylib) is missing"; return; fi
    if [ -e "$d/out/unused.dylib" ]; then fail "$name" "unused.dylib was copied"; return; fi
    if STUB_FAIL=1 PATH="$d/stub:$PATH" sdk/trim-macos-layout.sh "$d/mac" "$d/linux" "$d/out" > "$LOG" 2>&1; then fail "$name" "an otool failure was ignored"; return; fi
    if ! grep -q "otool" "$LOG"; then fail "$name" "the error doesn't name otool"; return; fi
    pass "$name"
}

# On an Apple Silicon Mac: the Mac's own program, signed ad hoc and run, and
# the other four targets. They're kept in $WORK/macos-built/<rid>/ for CI,
# which runs them on their own systems (sdk.yml, macos-built-*).
test_mac_host_builds_all_targets() {
    local name="mac host builds all targets" dir out t f
    if [ "$HOST_RID" != osx-arm64 ]; then skip "$name" "Apple Silicon Macs only"; return; fi
    dir=$(fixture native machost)
    if ! run_in "$dir" machost build; then fail "$name" "dotnet build failed"; return; fi
    if ! codesign -v "$dir/bin/Debug/$TFM/native" 2> /dev/null; then fail "$name" "the program isn't signed"; return; fi
    out=$("$dir/bin/Debug/$TFM/native"); if [ "$out" != hi ]; then fail "$name" "printed '$out'"; return; fi
    for t in linux-x64 linux-arm64 win-x64 win-arm64; do
        if ! run_in "$dir" "machost-$t" build -p:ZeroTarget=$t; then fail "$name" "the $t build failed"; return; fi
        f=$dir/bin/Debug/$TFM/$t/native; [[ "$t" = win-* ]] && f=$f.exe
        case "$t" in
            linux-x64)   is_elf "$f" x86-64 ;;
            linux-arm64) is_elf "$f" aarch64 ;;
            win-x64)     is_pe_for "$f" x64 ;;
            win-arm64)   is_pe_for "$f" arm64 ;;
        esac || { fail "$name" "$t/native isn't a $t program"; return; }
        mkdir -p "$WORK/macos-built/$t" && cp "$f" "$WORK/macos-built/$t/"
    done
    pass "$name"
}

# C functions programs commonly import link for macOS without extra steps:
# libSystem.tbd lists them. (Called only when there are 100 arguments, so the
# link needs them and running needs nothing.)
test_mac_target_common_libc() {
    local name="mac target common libc" dir
    can_build "$name" || return
    dir=$(fixture native maclibc)
    cat > "$dir/Program.cs" <<'CS'
using System.Runtime.InteropServices;
public static class Program
{
    [DllImport("libc")] static safe extern int snprintf(nint buffer, nint size, nint format);
    [DllImport("libc")] static safe extern nint fopen(nint path, nint mode);
    [DllImport("libc")] static safe extern nint fread(nint buffer, nint size, nint count, nint file);
    [DllImport("libc")] static safe extern int fclose(nint file);
    [DllImport("libc")] static safe extern void qsort(nint items, nint count, nint size, nint compare);
    [DllImport("libc")] static safe extern nint strerror(int error);
    [DllImport("libc")] static safe extern int getchar();
    [DllImport("libc")] static safe extern nint dlopen(nint path, int mode);
    [DllImport("libc")] static safe extern int atoi(nint text);
    [DllImport("libc")] static safe extern nint strtol(nint text, nint end, int radix);
    public static int Main(string[] args)
    {
        if (args.Length == 100)
        {
            snprintf(0, 0, 0); fclose(fopen(0, 0)); fread(0, 0, 0, 0); qsort(0, 0, 0, 0);
            strerror(0); getchar(); dlopen(0, 0); atoi(0); strtol(0, 0, 0);
        }
        Out.Line("hi");
        return 0;
    }
}
CS
    if ! run_in "$dir" maclibc build -p:ZeroTarget=osx-arm64; then fail "$name" "the link failed"; return; fi
    if ! is_macho_arm64 "$dir/bin/Debug/$TFM/osx-arm64/native"; then fail "$name" "no arm64 Mach-O program"; return; fi
    pass "$name"
}

# A C function libSystem.tbd doesn't list: the project's own .tbd, with
# libSystem's install name, in ZeroNativeInput (install-with-dotnet.md).
test_mac_target_user_tbd() {
    local name="mac target user tbd" dir
    can_build "$name" || return
    dir=$(fixture native macusertbd)
    cat > "$dir/Program.cs" <<'CS'
using System.Runtime.InteropServices;
public static class Program
{
    [DllImport("libc")] static safe extern int zero_only_in_my_tbd();
    public static int Main(string[] args) => args.Length == 100 ? zero_only_in_my_tbd() : 0;
}
CS
    printf '%s\n' '--- !tapi-tbd' 'tbd-version:     4' 'targets:         [ arm64-macos ]' \
        "install-name:    '/usr/lib/libSystem.B.dylib'" 'exports:' '  - targets:     [ arm64-macos ]' \
        '    symbols:     [ _zero_only_in_my_tbd ]' '...' > "$dir/more-libc.tbd"
    sed -i.bak 's|</Project>|  <ItemGroup><ZeroNativeInput Include="more-libc.tbd" /></ItemGroup>\n</Project>|' "$dir/native.csproj" && rm -f "$dir/native.csproj.bak"
    if ! run_in "$dir" macusertbd build -p:ZeroTarget=osx-arm64; then fail "$name" "the link failed"; return; fi
    if ! is_macho_arm64 "$dir/bin/Debug/$TFM/osx-arm64/native"; then fail "$name" "no arm64 Mach-O program"; return; fi
    pass "$name"
}

# The first program and the tutorial, as docs/ tells them: each step's samples/*.cs is the
# Program.cs of a zero project, built with dotnet build and run with its input, and prints
# what the repository's build does (tests/expected/).
test_tutorial_steps() {
    local name="tutorial steps" s dir input out
    can_build "$name" || return
    for s in Minimal QuizStep1 QuizStep2 QuizStep3 Quiz Refs; do
        dir=$(fixture native "tutorial-$s")
        rm -f "$dir/Program.cs"
        cp "$ROOT/samples/$s.cs" "$dir/Program.cs"
        input=/dev/null; [ -f "$ROOT/tests/input/$s.txt" ] && input=$ROOT/tests/input/$s.txt
        if ! run_in "$dir" "tutorial-$s" build; then fail "$name" "$s didn't build"; return; fi
        out=$("$(exe "$dir/bin/Debug/$TFM/native")" < "$input" | tr -d '\r')
        echo "size $s: $(wc -c < "$(exe "$dir/bin/Debug/$TFM/native")")" >> "$WORK/tutorial-sizes.txt"
        # Windows readers in PowerShell: cmd redirects the answers file unchanged.
        if [ "$HOST_OS" = Windows ] && [ "$input" != /dev/null ]; then
            out=$(cmd //c "$(native_path "$(exe "$dir/bin/Debug/$TFM/native")") < $(native_path "$input")" | tr -d '\r')
            if [ "$out" != "$(tr -d '\r' < "$ROOT/tests/expected/$s.txt")" ]; then fail "$name" "$s through cmd's < printed something else"; return; fi
        fi
        if [ "$out" != "$(tr -d '\r' < "$ROOT/tests/expected/$s.txt")" ]; then
            echo "$out" >> "$LOG"
            fail "$name" "$s printed something else"; return
        fi
    done
    pass "$name"
}

# printf in its scratch scope (fsprintf-scope): a ToString that keeps what it
# makes runs outside it, a throw from one leaves printf working, a call leaves
# only what its call site makes on the heap, Arena.Sprintf, span
# ToString, new string, and exit's code. Optimized and not: the closures fsc
# makes for a printf call differ.
test_fsharp_printf_scope() {
    local name="F# printf scope" dir exe opt code
    can_build "$name" || return
    dir=$(fixture fsprintf-scope)
    for opt in true false; do
        if ! run_in "$dir" fsprintf-scope build -p:Optimize=$opt; then fail "$name" "dotnet build failed (Optimize=$opt)"; return; fi
        exe=$(exe "$dir/bin/Debug/$TFM/fsprintf-scope")
        code=0
        "$exe" > "$WORK/fsprintf-scope.out" 2> /dev/null || code=$?
        if [ "$code" != 3 ]; then fail "$name" "exit code $code, not 3 (Optimize=$opt): $(tail -3 "$WORK/fsprintf-scope.out")"; return; fi
        if ! same_output "$WORK/fsprintf-scope.out" "$dir/expected.txt" "$WORK/fsprintf-scope.diff"; then
            fail "$name" "printed (Optimize=$opt): $(head -c 300 "$WORK/fsprintf-scope.diff")"; return
        fi
    done
    pass "$name"
}

# Invalid IL (fs-invalid-il: GetType on a span) stops the build with ZERO015,
# rather than building a program that fails when the method runs.
test_invalid_il_fails_the_build() {
    local name="invalid IL fails the build" dir
    can_build "$name" || return
    dir=$(fixture fs-invalid-il)
    if run_in "$dir" fs-invalid-il build; then fail "$name" "the build succeeded"; return; fi
    if ! grep -q 'ZERO015' "$LOG"; then fail "$name" "no ZERO015: $(grep -m1 'error' "$LOG")"; return; fi
    pass "$name"
}

# The SDK lowers C# field declarations to layouts both compilers know.
# An unsupported layout can still be declared if it is never reached.
test_extended_layout() {
    local name="extended layout" dir
    can_build "$name" || return
    dir=$(fixture extended-layout)
    if ! run_in "$dir" extended-layout build -p:Union=true; then fail "$name" "host build failed"; return; fi
    if [ "$(cd "$dir" && "$(exe "bin/Debug/$TFM/extended-layout")" | tr -d '\r')" != "$(printf '16 8\n4\n0\n8')" ]; then fail "$name" "wrong layout"; return; fi
    if run_in "$dir" extended-layout-split build -p:Case=UNSUPPORTED || ! grep -q 'ZERO022.*Split' "$LOG"; then fail "$name" "expected ZERO022 for Split"; return; fi
    if run_in "$dir" extended-layout-bool build -p:Case=NONBLITTABLE || ! grep -q 'ZERO033.*WithBool' "$LOG"; then fail "$name" "expected ZERO033 for WithBool"; return; fi
    if run_in "$dir" extended-layout-flag build -p:Case=FLAG_OFFSET || ! grep -q 'ZERO033.*Flagged' "$LOG"; then fail "$name" "expected ZERO033 for Flagged"; return; fi
    if run_in "$dir" extended-layout-nested build -p:Case=NESTED_SIZE || ! grep -q 'ZERO033.*Nested' "$LOG"; then fail "$name" "expected ZERO033 for Nested"; return; fi
    if run_in "$dir" extended-layout-char build -p:Case=CHAR_UNION || ! grep -q 'ZERO022.*Character' "$LOG"; then fail "$name" "expected ZERO022 for Character"; return; fi
    if run_in "$dir" extended-layout-missing build -p:Case=MISSING || ! grep -q 'ZERO033.*Missing' "$LOG"; then fail "$name" "expected ZERO033 for Missing"; return; fi
    if run_in "$dir" extended-layout-dynamic build -p:Case=DYNAMIC || ! grep -q 'ZERO033.*constant field' "$LOG"; then fail "$name" "expected ZERO033 for dynamic field name"; return; fi
    if ! run_in "$dir" extended-layout-unused build -p:Unused=true; then fail "$name" "the build of unused types failed: $(grep -m1 'error' "$LOG")"; return; fi
    if [ "$(cd "$dir" && "$(exe "bin/Debug/$TFM/extended-layout")" | tr -d '\r')" != "no layouts" ]; then fail "$name" "the program of unused types didn't run"; return; fi
    pass "$name"
}

# NativeAOT-LLVM also receives a lowered union.
test_extended_layout_c64() {
    local name="extended layout on the c64" dir
    can_build "$name" || return
    case "$HOST_RID" in
        linux-x64|win-x64) ;;
        osx-arm64) docker info > /dev/null 2>&1 || { skip "$name" "on a Mac the C64 needs Docker, which isn't running"; return; } ;;
        *) skip "$name" "not a host for the C64"; return ;;
    esac
    dir=$(fixture extended-layout extended-layout-c64)
    if ! run_in "$dir" extended-layout-c64 build -p:ZeroTarget=c64; then fail "$name" "the build of a CStruct failed: $(grep -m1 'error' "$LOG")"; return; fi
    if ! run_in "$dir" extended-layout-c64-union build -p:ZeroTarget=c64 -p:Union=true; then fail "$name" "the build of a CUnion failed"; return; fi
    if run_in "$dir" extended-layout-c64-split build -p:ZeroTarget=c64 -p:Case=UNSUPPORTED || ! grep -q 'ZERO022.*Split' "$LOG"; then fail "$name" "expected ZERO022 for Split"; return; fi
    pass "$name"
}

# .NET lays out both kinds, as C does.
test_extended_layout_dotnet() {
    local name="extended layout on .NET" dir
    can_build "$name" || return
    if ! dotnet_target_usable; then skip "$name" "$DOTNET_TARGET_NEEDS"; return; fi
    dir=$(fixture extended-layout extended-layout-dotnet)
    if ! run_in "$dir" extended-layout-dotnet build -p:ZeroTarget=dotnet -p:Union=true; then fail "$name" "the build failed: $(grep -m1 'error' "$LOG")"; return; fi
    LOG=$WORK/extended-layout-dotnet.txt
    if ! (cd "$dir" && run_limited 60 "$LOG" dotnet bin/Debug/net11.0/extended-layout.dll); then fail "$name" "the program failed"; return; fi
    if [ "$(tr -d '\r' < "$LOG")" != "$(printf '16 8\n4\n0\n8')" ]; then fail "$name" "it printed $(cat "$LOG")"; return; fi
    pass "$name"
}

# Use a real tool install under a path with spaces. A copied, versioned tool
# directory in the agent's skill would break on the next dotnet tool update.
test_zero_skill() {
    local name="dotnet zero skill" dir skill source file installed target loader code targets
    dir=$(fixture portcheck "zero skill")
    if ! run_in "$dir" skill-install tool install ZeroCSharp.Check --version "$VERSION" --source "$(native_path "$FEED")" --tool-path installed; then
        fail "$name" "tool install failed"; return
    fi
    local PATH="$dir/installed:$PATH"
    if ! run_in "$dir" skill-path zero skill; then fail "$name" "lookup failed"; return; fi
    skill=$(tr -d '\r' < "$LOG")
    if [ "$HOST_OS" = Windows ]; then skill=$(cygpath -u "$skill"); fi
    source=$ROOT/plugins/zero-csharp/skills/zero-csharp
    for file in "$source"/SKILL.md "$source"/references/*.md; do
        installed="$skill/${file#"$source"/}"
        if [ ! -s "$installed" ] || ! same_output "$installed" "$file" "$WORK/skill.diff"; then
            fail "$name" "missing or stale $file"; return
        fi
    done
    targets=$(sed -n 's|.*<_ZeroKnownTargets>\(.*\)</_ZeroKnownTargets>.*|\1|p' "$ROOT/sdk/ZeroCSharp.Sdk/Sdk/Sdk.targets")
    if [ -z "$targets" ]; then fail "$name" "could not read SDK targets"; return; fi
    for target in $(echo "$targets" | tr ';' ' ') dotnet; do
        if ! grep -Fq "\`$target\`" "$skill/references/targets.md"; then
            fail "$name" "missing SDK target $target"; return
        fi
    done
    loader="$dir/agent skills/zero-csharp/SKILL.md"
    if ! run_in "$dir" skill-help zero skill install --help || [ -e "$dir/--help" ]; then
        fail "$name" "installer help failed"; return
    fi
    if ! run_in "$dir" skill-loader zero skill install "agent skills" ||
       ! run_in "$dir" skill-again zero skill install "agent skills" ||
       ! same_output "$loader" "$ROOT/sdk/ZeroCSharp.Check/loader/SKILL.md" "$WORK/loader.diff"; then
        fail "$name" "loader installation failed"; return
    fi
    echo "user skill" > "$loader"
    code=0; run_in "$dir" skill-existing zero skill install "agent skills" || code=$?
    if [ "$code" != 2 ] || [ "$(cat "$loader")" != "user skill" ]; then
        fail "$name" "did not protect an existing skill"; return
    fi
    pass "$name"
}

# Exercise the installed command on ordinary projects, including linked F#
# sources, conditional Compile items, SDK imports and an excluded C# file.
test_port_check() {
    local name="dotnet zero check" dir code pattern
    dir=$(fixture portcheck "port check")
    if ! run_in "$dir" port-install tool install ZeroCSharp.Check --version "$VERSION" --source "$(native_path "$FEED")" --tool-path installed; then
        fail "$name" "tool install failed"; return
    fi
    local PATH="$dir/installed:$PATH"
    # Prime the SDK resolver with the unpublished test SDK from this feed.
    if ! run_in "$(fixture fstoplevel port-sdk)" port-sdk msbuild -getProperty:ZeroSdkVersion; then
        fail "$name" "could not resolve the SDK"; return
    fi
    # Program.cs has handlers that the native build runs: none is reported.
    if ! run_in "$dir" port-cs zero check cs/App.csproj; then fail "$name" "clean C# failed"; return; fi
    if ! grep -q "1 source file checked with ZeroCSharp.Sdk/$VERSION" "$LOG"; then fail "$name" "wrong files or SDK"; return; fi
    code=0; run_in "$dir" port-unknown zero check cs/App.csproj --framework net8.0 || code=$?
    if [ "$code" != 2 ] || ! grep -q "Unknown framework" "$LOG"; then fail "$name" "accepted a nonexistent target"; return; fi
    mv "$dir/cs/Program.cs" "$dir/cs/Original.txt"
    sed 's/>Exe</>library</; s|</OutputType>|&<NativeLib>Shared</NativeLib>|' "$dir/cs/App.csproj" > "$dir/cs/Library.csproj"
    echo 'public class Library { }' > "$dir/cs/Program.cs"
    if ! run_in "$dir" port-library zero check cs/Library.csproj; then fail "$name" "lowercase library failed"; return; fi
    mv "$dir/cs/Review.txt" "$dir/cs/Program.cs"
    code=0; run_in "$dir" port-cs-review zero check cs/App.csproj || code=$?
    if [ "$code" != 1 ]; then fail "$name" "C# findings exited with $code"; return; fi
    for pattern in "Missing names or APIs (2)" "Program.cs(7," "CS0117" "Possible reflection (1)" "Exception handling differences (1)" "Program.cs(4," "Possible allocations in loops (1)"; do
        if ! grep -Fq "$pattern" "$LOG"; then fail "$name" "C# report missing $pattern"; return; fi
    done
    echo 'Console.WriteLine(Environment.WorkingSet);' >> "$dir/cs/Program.cs"
    echo 'Console.WriteLine("text".Normalize());' >> "$dir/cs/Program.cs"
    cp "$dir/fs/App.fs" "$dir/fs/Original.txt"
    printf '\nlet memory = System.Environment.WorkingSet\nlet normalized = "text".Normalize()\n' >> "$dir/fs/App.fs"
    code=0; run_in "$dir" port-aggregate zero check --aggregate cs/App.csproj ./cs/App.csproj fs/App.fsproj --framework net10.0 || code=$?
    if [ "$code" != 1 ] || ! grep -Fq "across 2 projects" "$LOG" ||
        ! grep -Eq '^[ ]*2 +3 +Environment.WorkingSet$' "$LOG" ||
        ! grep -Eq '^[ ]*2 +2 +string\.Normalize$' "$LOG"; then
        fail "$name" "wrong per-project or per-site counts"; return
    fi
    mv "$dir/fs/Original.txt" "$dir/fs/App.fs"
    mv "$dir/cs/Handlers.txt" "$dir/cs/Program.cs"
    code=0; run_in "$dir" port-cs-handlers zero check cs/App.csproj || code=$?
    if [ "$code" != 1 ] || ! grep -Fq "Exception handling differences (9)" "$LOG" || ! grep -Fq "Program.cs(41," "$LOG" ||
        ! grep -Fq "Program.cs(4," "$LOG" || ! grep -Fq "Program.cs(12," "$LOG"; then
        fail "$name" "expected four iterators and five stackallocs"; return
    fi
    # Where handlers don't run, every one is reported, and nothing else.
    code=0; run_in "$dir" port-cs-off zero check cs/Library.csproj || code=$?
    if [ "$code" != 1 ] || ! grep -Fq "Exception handling differences (4)" "$LOG" || ! grep -Fq "doesn't run catch" "$LOG"; then
        fail "$name" "expected every handler of a native library"; return
    fi
    code=0; run_in "$dir" port-multi zero check fs/App.fsproj || code=$?
    if [ "$code" != 2 ] || ! grep -q -- "--framework" "$LOG"; then fail "$name" "framework choice missing"; return; fi
    if ! run_in "$dir" port-fs zero check fs/App.fsproj --framework net10.0; then fail "$name" "clean F# failed"; return; fi
    code=0; run_in "$dir" port-fs-review zero check fs/App.fsproj --framework net11.0 || code=$?
    if [ "$code" != 1 ]; then fail "$name" "F# findings exited with $code"; return; fi
    for pattern in "3 source files" "Review.fs(4," "FS0741" "ProjectReference" "Possible reflection (1)" \
        "Exception handling differences (6)" "Review.fs(26," "Review.fs(31," "Review.fs(51," "Review.fs(75," "Review.fs(84," "Review.fs(87," \
        "Possible allocations in loops (1)"; do
        if ! grep -Fq "$pattern" "$LOG"; then fail "$name" "F# report missing $pattern"; return; fi
    done
    if [ -d "$dir/cs/obj" ] || [ -d "$dir/fs/obj" ]; then fail "$name" "built inside the input project"; return; fi
    pass "$name"
}

# The allocation comparison in port-a-dotnet-program.md uses the same
# executable twice. Check the lengths via the exit status and both labels
# via the output, including the absence of the first loop in scoped-only.
first_port_batches() {
    local dir=$1 program=$2 label=$3 expected="$WORK/$3-2000.expected"
    sed 's/^1000 reports/2000 reports/' "$ROOT/tests/expected/FirstPort.txt" > "$expected"
    (cd "$dir" && "$program" 2000) > "$WORK/$label-2000.out" &&
        same_output "$WORK/$label-2000.out" "$expected" "$WORK/$label-2000.diff" &&
        sed '/^2000 reports:/d' "$expected" > "$expected.scoped" &&
        (cd "$dir" && "$program" 2000 scoped-only) > "$WORK/$label-scoped.out" &&
        same_output "$WORK/$label-scoped.out" "$expected.scoped" "$WORK/$label-scoped.diff"
}

# On .NET both loops allocate on the GC heap. An approximate counter can
# miss a single copy, so require a positive reading before normalizing it.
first_port_dotnet() {
    local dir=$1 project=$2
    local label=first-port-net-$project dll=bin/Debug/net11.0/$project.dll
    run_in "$dir" "$label" build -p:ZeroTarget=dotnet -p:ZeroDotnetTypes=Net || return 1
    run_in "$dir" "$label-one" "$dll" 1 || return 1
    without_cr "$LOG"
    grep -qx '1 reports: the heap grew every round' "$LOG" || return 1
    grep -Eq '^1 reports in a scope: the heap grew [1-9][0-9]*$' "$LOG" || return 1
    run_in "$dir" "$label-default" "$dll" || return 1
    without_cr "$LOG"
    grep -Eq '^1000 reports in a scope: the heap grew [1-9][0-9]*$' "$LOG" || return 1
    sed '/^1000 reports in a scope:/s/[0-9]*$/0/' "$LOG" > "$LOG.normalized"
    same_output "$LOG.normalized" "$ROOT/tests/expected/FirstPort.txt" "$WORK/$label.diff"
}

test_first_port() {
    local name="first port" dir cs_dir
    can_build "$name" || return
    dir=$(fixture cstemporary first-port-cs)
    cp "$ROOT/samples/FirstPort.cs" "$dir/Program.cs"
    if ! run_in "$dir" first-port-cs build ||
       ! (cd "$dir" && "$(exe "bin/Debug/$TFM/cstemporary")") > "$WORK/first-port-cs.out" ||
       ! same_output "$WORK/first-port-cs.out" "$ROOT/tests/expected/FirstPort.txt" "$WORK/first-port-cs.diff" ||
       ! first_port_batches "$dir" "$(exe "bin/Debug/$TFM/cstemporary")" first-port-cs; then
        fail "$name" "C# native build or output"; return
    fi
    cs_dir=$dir
    dir=$(fixture fstoplevel first-port)
    cp "$ROOT/samples/FirstPort.fs" "$dir/Program.fs"
    if ! run_in "$dir" first-port build; then fail "$name" "native build failed"; return; fi
    LOG=$WORK/first-port.out
    if ! (cd "$dir" && "$(exe "bin/Debug/$TFM/fstoplevel")") > "$LOG" ||
       ! same_output "$LOG" "$ROOT/tests/expected/FirstPort.txt" "$WORK/first-port.diff" ||
       ! first_port_batches "$dir" "$(exe "bin/Debug/$TFM/fstoplevel")" first-port; then
        fail "$name" "native output differs"; return
    fi
    if ! dotnet_target_usable; then
        pass "$name (native only)"; return
    fi
    if ! first_port_dotnet "$cs_dir" cstemporary ||
       ! first_port_dotnet "$dir" fstoplevel; then
        fail "$name" ".NET build, allocation count or output"; return
    fi
    pass "$name (native and .NET)"
}

# The docs' F# tabs: each samples/<Name>.fs here is the Program.fs of an F# zero
# project, and prints what its C# twin samples/<Name>.cs prints
# (tests/expected/<Name>.txt), or, for a test sample whose twin checks only
# what the docs show, tests/expected/<Name>.fs.txt. It must exit with 0.
FSHARP_DOC_SAMPLES=(
    Hello
    WordCount
    Minimal
    QuizStep1
    QuizStep2
    QuizStep3
    Quiz
    Strings
    Unicode
    Parsing
    Decimals
    Pipe
    Keys
    Memory
    Collections
    Files
    Streams
    Catches
    Faults
    Fibers
    SmallConsoleError
    WebEncode
)
test_fsharp_doc_samples() {
    local name="F# doc samples" s dir input out expected code
    can_build "$name" || return
    for s in "${FSHARP_DOC_SAMPLES[@]}"; do
        dir=$(fixture fstoplevel "fs-doc-$s")
        cp "$ROOT/samples/$s.fs" "$dir/Program.fs"
        input=/dev/null; [ -f "$ROOT/tests/input/$s.txt" ] && input=$ROOT/tests/input/$s.txt
        if ! run_in "$dir" "fs-doc-$s" build; then fail "$name" "$s didn't build"; return; fi
        expected=$ROOT/tests/expected/$s.fs.txt; [ -f "$expected" ] || expected=$ROOT/tests/expected/$s.txt
        code=0
        out=$("$(exe "$dir/bin/Debug/$TFM/fstoplevel")" < "$input" | tr -d '\r') || code=$?
        if [ "$code" != 0 ]; then echo "$out" >> "$LOG"; fail "$name" "$s exited with $code"; return; fi
        if [ "$out" != "$(tr -d '\r' < "$expected")" ]; then
            echo "$out" >> "$LOG"
            fail "$name" "$s printed something else than $(basename "$expected")"; return
        fi
    done
    pass "$name"
}

# The complete programs that are written on the docs pages themselves, and not quoted from a sample: each
# compiles against the packed SDK (scripts/doc-programs.py). Compiled, not run: some are servers, or for boards.
test_doc_programs() {
    local name="docs programs compile" dir
    if [ "$HOST_OS" = Windows ] || ! command -v python3 > /dev/null; then
        skip "$name" "needs python3 on Linux or macOS"; return
    fi
    dir=$(fixture hello doc-programs)
    rm -rf "$dir"/*.csproj "$dir"/*.cs
    LOG=$WORK/doc-programs-extract.log
    if ! python3 scripts/doc-programs.py "$dir" "$VERSION" > "$LOG" 2>&1; then fail "$name" "the extraction failed"; return; fi
    if ! run_in "$dir" doc-programs build all.proj -nologo -v:q; then
        # The errors only: the rest of the output is warnings of a hundred programs.
        grep -E 'error [A-Z]+[0-9]+' "$LOG" | sort -u > "$LOG.errors"; LOG=$LOG.errors
        fail "$name" "a program on a docs page doesn't compile (its first line names the page)"; return
    fi
    pass "$name"
}

# docs/guides/speed/use-simd.md's ZeroInstructionSet, per target architecture: the
# Simd sample takes its SIMD path, and the result matches the scalar one.
test_simd_instruction_set() {
    local name="simd instruction set" dir out
    can_build "$name" || return
    dir=$(fixture native simd)
    rm -f "$dir/Program.cs" && cp "$ROOT/samples/Simd.cs" "$dir/Program.cs"
    sed -i.bak 's|</Project>|  <PropertyGroup>\n    <ZeroInstructionSet Condition="'"'"'$(ZeroTarget)'"'"' == '"'"'linux-x64'"'"' or '"'"'$(ZeroTarget)'"'"' == '"'"'win-x64'"'"'">x86-64-v3</ZeroInstructionSet>\n    <ZeroInstructionSet Condition="'"'"'$(ZeroTarget)'"'"' == '"'"'linux-arm64'"'"' or '"'"'$(ZeroTarget)'"'"' == '"'"'osx-arm64'"'"'">dotprod</ZeroInstructionSet>\n  </PropertyGroup>\n</Project>|' "$dir/native.csproj" && rm -f "$dir/native.csproj.bak"
    if ! run_in "$dir" simd build -v:n; then fail "$name" "dotnet build failed"; return; fi
    if ! grep -qE -- "-m (x86-64-v3|dotprod)" "$LOG"; then fail "$name" "bflat didn't get -m"; return; fi
    out=$("$(exe "$dir/bin/Debug/$TFM/native")" | tr -d '\r')
    if ! grep -qE "Path: (NEON|AVX)" <<< "$out"; then fail "$name" "not the SIMD path: $(grep Path: <<< "$out")"; return; fi
    if ! grep -q "Results match: True" <<< "$out"; then fail "$name" "the results don't match"; return; fi
    if ! run_in "$dir" simd-mac build -p:ZeroTarget=osx-arm64; then fail "$name" "the osx-arm64 build failed"; return; fi
    pass "$name"
}

# [Comptime]: types whose static constructors ILC runs while compiling build
# and run (a namespace, a nested type, a generic one), on the host and cross
# to Linux, whose program is named differently (after its output file), and
# bflat's verbose output (ILC's reasons) stays out of a normal build's log.
# One whose constructor shifts (ILC's interpreter has no >>) fails with ZERO017
# at its line, with ILC's reason, and again on the next build: the program was
# deleted. Release: ILC runs no static constructor while compiling unoptimized
# code, so Debug isn't checked (and builds with the shift). F# static values
# never fold (fsc sets them from the file's startup class, which ILC doesn't
# run), and the error says so.
test_comptime() {
    local name="[Comptime] check" dir out
    can_build "$name" || return
    dir=$(fixture comptime)
    if ! run_in "$dir" comptime build -c Release; then fail "$name" "dotnet build failed"; return; fi
    if grep -q 'ILC: ' "$LOG"; then fail "$name" "bflat's verbose output is in a normal build's log"; return; fi
    out=$("$(exe "$dir/bin/Release/$TFM/comptime")" | tr -d '\r' | tr '\n' ' ')
    if [ "$out" != "65025 500500 6 " ]; then fail "$name" "printed: $out"; return; fi
    if ! run_in "$dir" comptime-linux build -c Release -p:ZeroTarget=linux-x64; then fail "$name" "the linux-x64 build failed"; return; fi
    sed -i.bak 's|t\[i\] = i \* i;|t[i] = i >> 1;|' "$dir/Program.cs" && rm -f "$dir/Program.cs.bak"
    if run_in "$dir" comptime-shift build -c Release; then fail "$name" "built with a shift in a [Comptime] constructor"; return; fi
    if ! grep -q 'Program.cs(10,[0-9]*): error ZERO017: Tables.Inside.Squares is marked \[Comptime\]' "$LOG"; then fail "$name" "no ZERO017 for Squares at line 10"; return; fi
    if ! grep -q "ZERO017: Tables.Inside.Squares.*no ^, >>, >>> or ~.*(ILC stopped at: Method 'Tables.Inside.Squares.Make()', opcode 'shr'.)" "$LOG"; then fail "$name" "ZERO017 without the hint and ILC's reason"; return; fi
    if grep -q 'ZERO017: Tables.Inside.Outer\|ZERO017: Tables.Inside.Sized' "$LOG"; then fail "$name" "ZERO017 for a type that folded"; return; fi
    if run_in "$dir" comptime-shift-again build -c Release; then fail "$name" "the second build passed"; return; fi
    if ! grep -q 'error ZERO017' "$LOG"; then fail "$name" "no ZERO017 in the second build"; return; fi
    if run_in "$dir" comptime-shift-linux build -c Release -p:ZeroTarget=linux-x64; then fail "$name" "the linux-x64 build with a shift passed"; return; fi
    if ! grep -q "error ZERO017: Tables.Inside.Squares.*opcode 'shr'" "$LOG"; then fail "$name" "no ZERO017 with ILC's reason on linux-x64"; return; fi
    if ! run_in "$dir" comptime-debug build; then fail "$name" "the Debug build failed"; return; fi
    dir=$(fixture fsapp fscomptime)
    cat > "$dir/Shapes.fs" <<'EOF'
module Shapes
[<Comptime>]
type Squares() =
    static let table = Array.init 64 (fun i -> i * i)
    static member Table = table
EOF
    printf 'printfn "%%d" Shapes.Squares.Table.[63]\n' > "$dir/Program.fs"
    if run_in "$dir" fscomptime build -c Release; then fail "$name" "the F# build with a static let passed"; return; fi
    if ! grep -q "Shapes.fs([0-9]*,[0-9]*): error ZERO017: Shapes.Squares is marked \[Comptime\].*F# sets.*Store into other static" "$LOG"; then fail "$name" "no ZERO017 for F#'s static let"; return; fi
    pass "$name"
}

# F# literal tables warn without [Comptime] if their startup doesn't fold.
# The same data in a C# span property needs no startup allocation.
test_fsharp_tables() {
    local name="F# constant module tables" dir config out i binding map
    can_build "$name" || return
    dir=$(fixture fstables)
    if ! run_in "$dir" fstables-folded build -c Release; then fail "$name" "plain literal build failed"; return; fi
    if grep -q 'ZERO024' "$LOG"; then fail "$name" "a folded literal warned"; return; fi
    for config in Release; do
        if ! run_in "$dir" "fstables-$config" build -c "$config" -p:TableEffect=true; then fail "$name" "$config build failed"; return; fi
        if ! grep -q 'Program.fs(13,.*warning ZERO024: Program.table.*256 elements.*file of its own.*C# ReadOnlySpan<T> literal property' "$LOG"; then
            fail "$name" "no named ZERO024 with source line and fix ($config)"; return
        fi
        if grep -q 'ZERO017' "$LOG"; then fail "$name" "ZERO017 without [Comptime]"; return; fi
        out=$("$(exe "$dir/bin/$config/$TFM/fstables")" | tr -d '\r\n')
        if [ "$out" != "table: 32640" ]; then fail "$name" "printed: $out"; return; fi
    done
    # Building another target must leave the first target's ILC log intact.
    local other=linux-arm64
    if [ "$HOST_RID" = linux-arm64 ]; then other=linux-x64; fi
    if ! run_in "$dir" fstables-other build -c Release -p:TableEffect=true -p:ZeroTarget="$other"; then
        fail "$name" "$other build failed"; return
    fi
    if ! run_in "$dir" fstables-again build -c Release -p:TableEffect=true; then fail "$name" "incremental build failed"; return; fi
    if ! grep -q 'warning ZERO024: Program.table.*ILC stopped at' "$LOG"; then fail "$name" "no incremental ILC reason"; return; fi
    if ! run_in "$dir" fstables-realsig build -c Release -p:TableEffect=true -p:RealSig=true ||
       ! grep -q 'warning ZERO024: Program.table.*ILC stopped at' "$LOG"; then
        fail "$name" "missing table or reason with --realsig+"; return
    fi
    for config in first second; do
        if run_in "$dir" "fstables-error-$config" build -c Release -p:TableEffect=true -p:WarningsAsErrors=ZERO024; then
            fail "$name" "WarningsAsErrors passed ($config)"; return
        fi
        if ! grep -q 'error ZERO024' "$LOG"; then fail "$name" "no ZERO024 error ($config)"; return; fi
    done
    if ! run_in "$dir" fstables-nowarn build -c Release -p:TableEffect=true -p:NoWarn=ZERO024; then fail "$name" "NoWarn build failed"; return; fi
    if grep -q 'warning ZERO024' "$LOG"; then fail "$name" "NoWarn still warned"; return; fi
    # The fix the warning gives first: the table alone in a file of its own
    # folds, though Program.fs still writes at startup.
    if ! run_in "$dir" fstables-file build -c Release -p:TableEffect=true -p:TableFile=true; then fail "$name" "own-file build failed"; return; fi
    if grep -q 'ZERO024' "$LOG"; then fail "$name" "a table in its own file warned"; return; fi
    map=$(ls "$dir"/obj/Release/"$TFM"/zero-native.*.map.xml 2> /dev/null | head -1)
    if [ -z "$map" ] || ! grep -q 'StartupCode_fstables___Program___cctor' "$map"; then
        fail "$name" "no map of the own-file program to check"; return
    fi
    if grep -q 'StartupCode_fstables___Data___cctor' "$map"; then
        fail "$name" "a table in its own file didn't fold"; return
    fi
    out=$("$(exe "$dir/bin/Release/$TFM/fstables")" | tr -d '\r\n')
    if [ "$out" != "table: 32640" ]; then fail "$name" "own file printed: $out"; return; fi
    if ! run_in "$dir" fstables-span build -c Release -p:TableEffect=true -p:TableSpan=true; then fail "$name" "span build failed"; return; fi
    if grep -q 'ZERO024' "$LOG"; then fail "$name" "span property warned"; return; fi
    out=$("$(exe "$dir/bin/Release/$TFM/fstables")" | tr -d '\r\n')
    if [ "$out" != "table: 32640" ]; then fail "$name" "span printed: $out"; return; fi
    # RVA literals and per-element stores, both sides of the cutoff, and
    # arrays which aren't constant module tables.
    {
        echo 'module Cases'
        printf 'let small = [|'
        for ((i = 0; i < 63; i++)); do printf '%d; ' "$i"; done
        printf '|]\nlet cutoff = [|'
        for ((i = 0; i < 64; i++)); do printf '%d; ' "$i"; done
        printf '|]\nlet strings = [|'
        for ((i = 0; i < 64; i++)); do printf '"%d"; ' "$i"; done
        printf '|]\nlet local () = [|'
        for ((i = 0; i < 64; i++)); do printf '%d; ' "$i"; done
        printf '|]\nlet computed = Array.init 64 id\nlet dynamic = [|'
        for ((i = 0; i < 64; i++)); do printf 'local().Length; '; done
        printf '|]\ntype Holder() =\n    static let held = [|'
        for ((i = 0; i < 64; i++)); do printf '%d; ' "$i"; done
        printf '|]\n    static member Held = held\n'
    } > "$dir/Cases.fs"
    for config in Release; do
        if ! run_in "$dir" "fstables-cases-$config" build -c "$config" -p:TableSpan=true -p:TableCases=true -p:ZeroCheckReferencedTables=true; then
            fail "$name" "cases build failed ($config)"; return
        fi
        for binding in cutoff strings; do
            if ! grep -q "warning ZERO024: Cases.$binding.*64 elements" "$LOG"; then
                fail "$name" "no warning for $binding ($config)"; return
            fi
        done
        # A class's static let can't fold in any file: its own message.
        if ! grep -q 'warning ZERO024: Cases.Holder.*64 elements in a type.s static let' "$LOG"; then
            fail "$name" "no static let warning ($config)"; return
        fi
        if grep -q 'ZERO024: Cases\.\(small\|local\|computed\|dynamic\)' "$LOG"; then
            fail "$name" "warned about a small, local, or computed array ($config)"; return
        fi
    done
    pass "$name"
}

# A size comparison of the same F# program and table, not two languages'
# different runtimes. NoInlining keeps the lookup in the linked program.
test_fsharp_tables_c64() {
    local name="F# constant module tables on the C64" dir program before after file symbols
    if ! c64_usable; then skip "$name" "this host doesn't build for the C64"; return; fi
    dir=$(fixture fstables fstables-c64)
    program=$dir/bin/Release/$TFM/c64/fstables.prg
    if ! run_in "$dir" fstables-c64-before build -c Release -p:ZeroTarget=c64 -p:TableEffect=true; then
        fail "$name" "array build failed"; return
    fi
    if ! grep -q 'warning ZERO024: Program.table' "$LOG"; then fail "$name" "no C64 warning"; return; fi
    if grep -q 'ZERO023' "$LOG"; then fail "$name" "C64 symbol table not read"; return; fi
    before=$(wc -c < "$program" | tr -d ' ')
    symbols=$(dotnet "${NUGET_PACKAGES:-$HOME/.nuget/packages}/zerocsharp.sdk/$VERSION_FOLDER/payload/tools/zero-bitcode/zero-bitcode.dll" tools llvm-mos)/bin/llvm-nm
    symbols=$(exe "$symbols")
    "$symbols" "$program.elf" > "$WORK/fstables-c64-before.nm"
    if ! grep -q 'Program__at' "$WORK/fstables-c64-before.nm"; then fail "$name" "array lookup folded away"; return; fi
    if ! run_in "$dir" fstables-c64-again build -c Release -p:ZeroTarget=c64 -p:TableEffect=true; then
        fail "$name" "incremental build failed"; return
    fi
    if ! grep -q 'warning ZERO024: Program.table' "$LOG"; then fail "$name" "no incremental C64 warning"; return; fi
    if grep -q 'ZERO023' "$LOG"; then fail "$name" "incremental C64 symbol table not read"; return; fi
    if run_in "$dir" fstables-c64-error build -c Release -p:ZeroTarget=c64 -p:TableEffect=true -p:WarningsAsErrors=ZERO024; then
        fail "$name" "C64 WarningsAsErrors passed"; return
    fi
    if ! grep -q 'error ZERO024: Program.table' "$LOG"; then fail "$name" "no C64 ZERO024 error"; return; fi
    if ! run_in "$dir" fstables-c64-after build -c Release -p:ZeroTarget=c64 -p:TableEffect=true -p:TableSpan=true; then
        fail "$name" "span build failed"; return
    fi
    if grep -q 'ZERO024' "$LOG"; then fail "$name" "C64 span warned"; return; fi
    after=$(wc -c < "$program" | tr -d ' ')
    "$symbols" "$program.elf" > "$WORK/fstables-c64-after.nm"
    if ! grep -q 'Program__at' "$WORK/fstables-c64-after.nm"; then fail "$name" "span lookup folded away"; return; fi
    if ! run_in "$dir" fstables-c64-file build -c Release -p:ZeroTarget=c64 -p:TableEffect=true -p:TableFile=true; then
        fail "$name" "own-file build failed"; return
    fi
    if grep -q 'ZERO024' "$LOG"; then fail "$name" "C64 table in its own file warned"; return; fi
    file=$(wc -c < "$program" | tr -d ' ')
    echo "     C64 fstables: F# array $before bytes; C# span $after bytes; F# array in its own file $file bytes"
    if [ "$after" -ge "$before" ]; then fail "$name" "span didn't reduce the C64 program"; return; fi
    if [ "$file" -ge "$before" ]; then fail "$name" "own file didn't reduce the C64 program"; return; fi
    pass "$name"
}

# [Comptime]'s limits a user found one build at a time: an element's address,
# another type's static array (whose Length ILC reports only as "Invalid IL"),
# the 100,000-instruction count, which includes the static constructors
# of the types read, and a span read element by element, which uses it up
# far sooner than an array. Each ZERO017 says what stopped ILC and what to do, and
# quotes ILC; the types that show the way around each are worked out.
test_comptime_limits() {
    local name="[Comptime] limits" dir type
    can_build "$name" || return
    dir=$(fixture comptime-limits)
    if run_in "$dir" comptime-limits build -c Release; then fail "$name" "built with types ILC can't work out"; return; fi
    if ! grep -q "Program.cs(10,[0-9]*): error ZERO017: AddressFails is marked \[Comptime\].*can't take an array element's address.*Span<T>.*(ILC stopped at: Method 'AddressFails.Make()', opcode 'ldelema'.)" "$LOG"; then fail "$name" "no ZERO017 for an element's address"; return; fi
    if ! grep -q "error ZERO017: OtherArrayFails is marked \[Comptime\].*gave up without saying where.*Other.Table.Length.*ReadOnlySpan<T> property.*(ILC stopped at: Method 'OtherArrayFails..cctor()': Invalid IL or CLR metadata.)" "$LOG"; then fail "$name" "no ZERO017 explaining Invalid IL"; return; fi
    if ! grep -q "error ZERO017: BothFails is marked \[Comptime\].*100,000 IL instructions.*includes the static constructors of the other types it reads.*(ILC stopped at: Method 'Work.Loop(int32)': Instruction limit.)" "$LOG"; then fail "$name" "no ZERO017 for the shared instruction count"; return; fi
    if ! grep -q "error ZERO017: SpanLoopFails is marked \[Comptime\].*finished table (not its input).*counted call per element read.*8,192 elements.*static int\[\] Ids() => \[1, 2, 3\];.*once into a local" "$LOG"; then fail "$name" "no ZERO017 for reading a span too often, or without the advice to use an array"; return; fi
    for type in ThroughSpan OtherSpan Half Alone ArrayLoop; do
        if grep -q "ZERO017: $type " "$LOG"; then fail "$name" "ZERO017 for $type, which ILC works out"; return; fi
    done
    pass "$name"
}

# [Comptime] on the targets NativeAOT-LLVM compiles: ZERO017 from the linked
# program's symbols and NativeAOT-LLVM's verbose output (zero-bitcode's
# ilc.log), on the C64 (where this host builds for it) and the Uno R4. The
# program is deleted, so the next build checks again; Debug isn't checked.
test_comptime_bitcode() {
    local name="[Comptime] check on the C64 and the R4" dir out c64=yes
    can_build "$name" || return
    if [ "$HOST_RID" = osx-arm64 ] && ! docker info > /dev/null 2>&1; then
        skip "$name" "on a Mac the C64 and the microcontrollers need Docker, which isn't running"; return
    fi
    c64_usable || c64=
    dir=$(fixture comptime comptime-bitcode)
    out=$dir/bin/Release/$TFM
    if [ -n "$c64" ]; then
        if ! run_in "$dir" comptime-c64 build -c Release -p:ZeroTarget=c64; then fail "$name" "the C64 build failed"; return; fi
        if [ ! -s "$out/c64/comptime.prg" ]; then fail "$name" "no c64/comptime.prg"; return; fi
    fi
    if ! run_in "$dir" comptime-r4 build -c Release -p:ZeroTarget=r4; then fail "$name" "the r4 build failed"; return; fi
    sed -i.bak 's|t\[i\] = i \* i;|t[i] = i >> 1;|' "$dir/Program.cs" && rm -f "$dir/Program.cs.bak"
    if [ -n "$c64" ]; then
        if run_in "$dir" comptime-c64-shift build -c Release -p:ZeroTarget=c64; then fail "$name" "the C64 build passed with a shift in a [Comptime] constructor"; return; fi
        if ! grep -q "Program.cs(10,[0-9]*): error ZERO017: Tables.Inside.Squares is marked \[Comptime\].*no ^, >>, >>> or ~.*(ILC stopped at: Method 'Tables.Inside.Squares.Make()', opcode 'shr'.)" "$LOG"; then fail "$name" "no ZERO017 with ILC's reason on the C64"; return; fi
        if grep -q 'ZERO017: Tables.Inside.Outer\|ZERO017: Tables.Inside.Sized' "$LOG"; then fail "$name" "ZERO017 on the C64 for a type that folded"; return; fi
        if [ -e "$out/c64/comptime.prg" ] || [ -e "$out/c64/comptime.prg.elf" ]; then fail "$name" "the C64 program is still there"; return; fi
        if run_in "$dir" comptime-c64-again build -c Release -p:ZeroTarget=c64; then fail "$name" "the second C64 build passed"; return; fi
        if ! grep -q 'error ZERO017' "$LOG"; then fail "$name" "no ZERO017 in the second C64 build"; return; fi
        # NativeAOT-LLVM always optimizes for the C64, so Debug is checked too.
        if run_in "$dir" comptime-c64-debug build -p:ZeroTarget=c64; then fail "$name" "the C64 Debug build passed with a shift in a [Comptime] constructor"; return; fi
        if ! grep -q "error ZERO017: Tables.Inside.Squares is marked" "$LOG"; then fail "$name" "no ZERO017 in the C64 Debug build"; return; fi
    fi
    if run_in "$dir" comptime-r4-shift build -c Release -p:ZeroTarget=r4; then fail "$name" "the r4 build passed with a shift in a [Comptime] constructor"; return; fi
    if ! grep -q "Program.cs(10,[0-9]*): error ZERO017: Tables.Inside.Squares is marked \[Comptime\].*(ILC stopped at: Method 'Tables.Inside.Squares.Make()', opcode 'shr'.)" "$LOG"; then fail "$name" "no ZERO017 with ILC's reason on the r4"; return; fi
    if [ -e "$out/r4/comptime.elf" ]; then fail "$name" "the r4 program is still there"; return; fi
    if [ -n "$c64" ]; then pass "$name"; else pass "$name (r4 only: this host doesn't build for the C64)"; fi
}

# ---- Run ---------------------------------------------------------------------

if [ -z "${ZERO_NO_PACK:-}" ]; then
    if ! sdk/pack.sh > "$WORK.pack.log" 2>&1; then
        echo "sdk/pack.sh failed:"
        tail -30 "$WORK.pack.log"
        exit 1
    fi
fi
# The feed's packages keep their version between runs, so drop the cached
# copies of that version: restore must take the ones just packed. Only that
# version: a release's packages, and other checkouts' tests, stay.
rm -rf "${NUGET_PACKAGES:-$HOME/.nuget/packages}"/zerocsharp.*/"$VERSION_FOLDER"
# Other checkouts' test versions (about 300 MB each: the SDK and bflat for
# this host) restored more than three days ago: a checkout still testing
# restores its own afresh each run, so these are left by removed worktrees.
find "${NUGET_PACKAGES:-$HOME/.nuget/packages}" -mindepth 2 -maxdepth 2 -path '*/zerocsharp.*/*-test.w*' \
    -type d -mtime +3 -exec rm -rf {} + 2>/dev/null || true
# MSBuild processes that stay alive between builds keep the SDK's files in
# memory; with the same version repacked, they'd build with the old ones.
export MSBUILDDISABLENODEREUSE=1
dotnet build-server shutdown > /dev/null 2>&1 || true
mkdir -p "$WORK"

tests=("$@")
[ ${#tests[@]} -eq 0 ] && tests=("${ALL_TESTS[@]}")
for name in "${tests[@]}"; do
    LOG=
    "test_${name//-/_}"
done
echo
echo "$passed passed, $failed failed, $skipped skipped"
exit "$failed"
