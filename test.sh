#!/usr/bin/env bash
# Builds every sample and checks that it still behaves: each must exit with 0
# (the test samples exit with their number of failed checks), and those whose
# output is the same on every run must print exactly what tests/expected holds.
#
# A sample with a tests/input/<Sample>.txt reads it as standard input; the
# others get an empty one.
#
# Guards (or the sample selected below) runs for each tests/expected/Guards.fail
# case with the first field as its argument. Each run makes a mistake that
# lib/ must end the program for: the exit code must not be 0, and the output
# must hold every other field of the line (fields are separated by "|").
#
# Usage:  ./test.sh            native, for this machine (or BFLAT_ARCH)
#         ./test.sh --wasm     WebAssembly (needs ./setup.sh --wasm)
#         ./test.sh --wasm Beacon   compare the C# and F# canvas games (needs Node)
#         ./test.sh --wasm TodoMvc  C# and F# pages with both SQLite hosts
#                              (.NET 11, Node 24, npm, SQLite 3.37+, optional CHROMIUM)
#         ./test.sh --wasm PixelPost  standalone canvas and browser storage
#         ./test.sh --dos      DOS, on an emulated 386 with 4 MB (needs ./setup.sh --dos)
#         ./test.sh --c64      Commodore 64, in VICE (needs ./setup.sh --c64): the
#                              samples that fit in it, which the Small ones are made to
#         ./test.sh --cx16     Commander X16, in x16emu (needs ./setup.sh --cx16 and x16emu,
#                              see env.sh): the samples that fit in it
#         ./test.sh --cx16-audio  its sound: records SoundDemo and PcmDemo in the emulator, with a window, and
#                              measures pitch, partials, speaker and volume (needs numpy)
#         ./test.sh --pico2    Raspberry Pi Pico 2 (Cortex-M33), in QEMU (needs ./setup.sh --arm)
#         ./test.sh --r4       Arduino Uno R4 (Cortex-M4, 32 KB of RAM), in QEMU: the
#                              samples that fit in it
#         ./test.sh --riscv    RISC-V (the Pico 2's Hazard3 cores), in QEMU (needs Docker)
#         ./test.sh --win      Windows x64, under Wine in a container
#         ./test.sh --win-arm64  Windows arm64, on Windows on arm64, programs built elsewhere (CI)
#         ./test.sh --mac      macOS, natively (on a Mac with Apple Silicon)
#         ./test.sh --ios      iOS, in the simulator (on a Mac with Apple Silicon and Xcode's iOS platform)
#         ./test.sh --android  Android arm64, through adb (a phone, or Android Studio's emulator);
#                              ANDROID_RUN=container: in an arm64 Linux container (android/sysroot)
#         ./test.sh --uefi     UEFI, in QEMU on OVMF, for BFLAT_ARCH (x64 or arm64)
#         ./test.sh --all      native, the other architecture (macOS only, run
#                              under emulation), Windows, macOS (on Apple
#                              Silicon), and WebAssembly, DOS, the C64 and
#                              the microcontrollers if set up
#         ./test.sh --update   native, and rewrite tests/expected from the output
# Env:    BFLAT_DIR, BFLAT_FORK, BFLAT_ARCH, WASM_TOOLS (see env.sh)
set -euo pipefail
# ZERO_C64_HEAP_MARGIN=<bytes>: --c64 builds with this much less heap (default 64,
#   0 for none; see build.sh).
# ZERO_UEFI_JOBS=<n>: --uefi runs its samples in n QEMUs at once (default: the
# processors, at most 4).
# ZERO_GUARDS=1 (build.sh) runs every sample with Arena.DebugChecks and
# Arena.PageProtection on from the first arena, as the SDK's Debug builds do: on
# the targets bflat builds (native, --mac, --ios, --win, --android, --uefi).
# The bitcode builds (WebAssembly, DOS, the C64, the microcontrollers) don't
# take it, as they don't take SortingRoot's switch.
# ZERO_TEST_HOOKS=1 (build.sh) enables the hooks- cases in Guards and Leaks,
# the races in NetworkRaces, and FiberOrder's random orders. Without it only
# the exit codes of NetworkRaces and FiberOrder are checked.
# ZERO_GUARD_OVERRUNS=1 (build.sh) includes guard pages: the skips below for
# ZERO_GUARD_PAGES apply to it too.
[ -z "${ZERO_GUARD_OVERRUNS:-}" ] || export ZERO_GUARD_PAGES=1
cd "$(dirname "$0")"
source ./env.sh

# The Small samples are tests sized for a machine with little memory: what the
# larger ones check, in pieces that each fit in a Commodore 64.
# The lists have one sample per line, so pull requests that add different
# samples change different lines and merge without conflicts.
SMALL_SAMPLES=(
    SmallStrings
    SmallBuilders
    SmallIntegers
    SmallDoubles
    SmallVectors
    SmallObjects
    SvmRepro
    SmallEquality
    SmallArena
    SmallNative
    SmallNativeSource
    SmallLists
    SmallBuffers
    SmallOrdering
    SmallLinq
    SmallDicts
    SmallStrDicts
    SmallText
    SmallFloats
    SmallMath
    SmallTrig
    SmallUnicode
    SmallEncoding
    SmallFormats
    SmallDoubleFormats
    SmallDecimalFormats
    SmallParsing
    SmallGuids
    SmallGuidParsing
    SmallUtf8Parsing
    SmallKeys
    SmallFibers
    SmallChannels
    SmallScratch
    SmallTemporary
    SmallCatches
    SmallExceptionTrace
    SmallOutOfMemory
    SmallScratchBuffer
    SmallFormatScope
    SmallDot
    SmallStack
    SmallScript
    SmallConsoleError
    SmallBarriers
    SmallLayouts
    SmallUnaligned
    SmallTypeShapes
)
SAMPLES=(
    Tiny
    Minimal
    Hello
    Arena
    ArenaCopies
    Collections
    GenericNumbers
    CheckedNumbers
    NumericParsing
    NumericFormatting
    NetworkUris
    Versions
    LargeIntegers
    WideIntegers
    BinaryData
    VirtualTest
    Casts
    Core
    Atomics
    ModuleInitializers
    EnumEvents
    Platform
    Bits
    Tables
    Files
    Paths
    Streams
    Catches
    Faults
    ScratchCatches
    Network
    NetworkRaces
    FiberOrder
    Processes
    Directories
    Dice
    RandomApi
    Pipe
    WordCount
    Env
    GenericStatics
    Simd
    Kernels
    Strings
    LineSums
    OrderQueue
    WordGroups
    CountPrimes
    StringFuzz
    WebEncode
    QuizStep1
    QuizStep2
    QuizStep3
    Quiz
    Guards
    BuildGuards
    Queries
    CollectionQueries
    ScratchQueries
    Threads
    ConcurrentCollections
    AlternateLookups
    FrozenCollections
    ImmutableCollections
    ImmutableSequences
    ImmutableSortedCollections
    ImmutableUpdates
    Fibers
    Timers
    Tasks
    AsyncLocals
    Records
    Equality
    Shapes
    ScriptDemo
    ScriptAsync
    Refs
    Patterns
    Scratch
    Links
    Llama
    Unicode
    Numerics
    Crypto
    CryptoErrors
    Certificates
    NameConstraints
    CryptoRandom
    Formats
    Parsing
    Decimals
    Cultures
    CollationThreads
    Dates
    DateParsing
    Casing
    CustomFormats
    Locales
    Sorting
    SortingRoot
    Leaks
    ExceptionTraceOff
    Keys
    Tensors
    TensorsAvx
    QueriesAvx
    Avx2Ops
    Vectors
    NBody
    TensorTypes
    NetCollections
    OrderedCollections
    LeetCode75
    Linq
    LinqErrors
    Unboxing
    Json
    JsonErrors
    JsonDocuments
    JsonNodes
    JsonSerialization
    JsonSerializationErrors
    XmlWriting
    XmlReading
    XDocuments
    XmlDocuments
    XmlSerialization
    KanbanRules
    FirstPort
    "${SMALL_SAMPLES[@]}"
    SmallMathFunctions
)

# As in build.sh: several exception tests also need fibers. The pure
# Catch.Run tests work on both WASI and the browser page.
NOT_WASM=" Fibers CollationThreads Timers Tasks ScriptAsync AsyncLocals SmallFibers SmallChannels SmallScratch SmallCatches ExceptionTraceOff ScratchCatches SmallFormatScope Network NetworkRaces FiberOrder Processes Catches SortingRoot Leaks "
# Samples UEFI can't run (as in build.sh): lib/ has directories only on Linux,
# macOS, Windows and WebAssembly.
NOT_UEFI=" Directories Network NetworkRaces Processes Leaks Faults "
# Samples the docs site's browser page can't run (docs/content/run-wasm.js):
# it has no files or directories.
NOT_PAGE=" Files Streams Directories FirstPort "
# Simd and Kernels print timings, so only their exit code is checked.
TIMED=" Simd Kernels Fibers Tasks "
# Arena and Collections print byte counts that depend on the pointer size, so
# on WebAssembly, DOS and microcontrollers (32-bit) only their exit code is checked.
POINTER_SIZED=" Arena Collections "
# Simd and Kernels aren't built for DOS: they benchmark SIMD instructions,
# which a 386 doesn't have.
# Vga is a game for DOS and UEFI; "Vga test" plays by itself and reports.
DOS_SAMPLES=(
    Tiny
    Minimal
    Hello
    Arena
    ArenaCopies
    Collections
    GenericNumbers
    CheckedNumbers
    NumericParsing
    NumericFormatting
    NetworkUris
    Versions
    LargeIntegers
    WideIntegers
    BinaryData
    VirtualTest
    Casts
    Core
    Atomics
    ModuleInitializers
    EnumEvents
    Bits
    Files
    Paths
    Streams
    Catches
    Faults
    ScratchCatches
    Dice
    RandomApi
    Pipe
    Env
    GenericStatics
    Strings
    LineSums
    OrderQueue
    WordGroups
    CountPrimes
    StringFuzz
    QuizStep1
    QuizStep2
    QuizStep3
    Quiz
    Guards
    Queries
    CollectionQueries
    ScratchQueries
    Threads
    ConcurrentCollections
    AlternateLookups
    FrozenCollections
    ImmutableCollections
    ImmutableSequences
    ImmutableSortedCollections
    ImmutableUpdates
    Records
    Equality
    Shapes
    ScriptDemo
    ScriptAsync
    Refs
    Patterns
    Fibers
    Timers
    Tasks
    AsyncLocals
    Scratch
    Links
    Llama
    Unicode
    Numerics
    Crypto
    CryptoErrors
    Certificates
    Formats
    Parsing
    Decimals
    Cultures
    Dates
    DateParsing
    Casing
    CustomFormats
    Locales
    Sorting
    Keys
    Tensors
    TensorTypes
    Vectors
    NBody
    NetCollections
    OrderedCollections
    LeetCode75
    Linq
    LinqErrors
    Unboxing
    Json
    JsonErrors
    JsonDocuments
    JsonNodes
    JsonSerialization
    JsonSerializationErrors
    XmlWriting
    XmlReading
    XDocuments
    XmlDocuments
    XmlSerialization
    "${SMALL_SAMPLES[@]}"
    Vga
)
# A C64 has 50 KB for a program and its memory: these fit. C64Demo and Paddles
# are for the C64 only; they check themselves, at the key tests/input types.
# (QuizStep3 fits too, but its input has bytes no C64 keyboard can type.)
C64_SAMPLES=(
    Tiny
    NBody
    Minimal
    Hello
    VirtualTest
    QuizStep1
    QuizStep2
    Refs
    "${SMALL_SAMPLES[@]}"
    C64Demo
    Paddles
    C64Reu
    C64RomOut
)
# A Commander X16 has 38 KB of fixed RAM for a program and its memory, 12 KB
# less than a C64. Some of these, including NBody, fit by keeping part of
# their code in banked RAM (sdk/ZeroCSharp.Bitcode/X16.cs).
# CX16Demo, Mouse, ClockSeed, ScreenModes, BitmapDemo, BitmapShapes, TileDemo, VeraFxDemo, SoundDemo,
# PcmDemo and ColumnsDemo are for the X16 only (lib/CX16.cs, and CX16.Bitmap, Tiles, Affine, Fm and Pcm
# in it); each checks itself. Those that wait for a key (CX16Demo, Mouse, BitmapDemo, TileDemo,
# VeraFxDemo) are given the one in tests/input.
CX16_SAMPLES=(
    Tiny
    Minimal
    VirtualTest
    QuizStep1
    QuizStep2
    Refs
    SmallStrings
    SmallIntegers
    SmallObjects
    SvmRepro
    SmallArena
    SmallLists
    SmallBuffers
    SmallDicts
    SmallStrDicts
    SmallText
    SmallUnicode
    SmallEncoding
    SmallDecimalFormats
    SmallKeys
    SmallBuilders
    SmallDoubles
    SmallFloats
    SmallFormats
    SmallDoubleFormats
    NBody
    CX16Demo
    BanksDemo
    BanksFill
    BankedDemo
    BankedListDemo
    BankLoad
    BanksWithCode
    Mouse
    DiskFiles
    SmallMath
    SmallTrig
    SmallMathFunctions
    ClockSeed
    ScreenModes
    BitmapDemo
    TileDemo
    BitmapShapes
    SoundDemo
    VeraFxDemo
    ColumnsDemo
    PcmDemo
    DiskList
    DiskFolders
    DiskChange
    DiskInfo
    SmallFibers
    SmallChannels
    SmallScratch
    SmallCatches
    SmallNativeSource
)
# Microcontrollers: no SIMD to benchmark, no PC screen for Vga. Blink,
# Registers, Interrupts, Spi, Shared and PioAsm are theirs only, and check
# themselves (Pins, Buses, Cores, Pio and Oled too, but they need the real chip:
# ./run.sh --pico2 --board Pins).
# The Uno R4
# has 32 KB of RAM for a program's data, stacks and heap: these fit.
ARM_SAMPLES=(
    Tiny
    Minimal
    Hello
    Arena
    Collections
    GenericNumbers
    CheckedNumbers
    NumericParsing
    NumericFormatting
    NetworkUris
    Versions
    LargeIntegers
    WideIntegers
    BinaryData
    VirtualTest
    Casts
    Core
    Atomics
    Bits
    Files
    Paths
    Streams
    Catches
    ScratchCatches
    Dice
    RandomApi
    Pipe
    Env
    GenericStatics
    Strings
    LineSums
    OrderQueue
    WordGroups
    CountPrimes
    QuizStep1
    QuizStep2
    QuizStep3
    Quiz
    Guards
    Queries
    CollectionQueries
    ScratchQueries
    Threads
    ConcurrentCollections
    AlternateLookups
    FrozenCollections
    ImmutableCollections
    ImmutableSequences
    ImmutableSortedCollections
    ImmutableUpdates
    Fibers
    Timers
    Tasks
    AsyncLocals
    Records
    Equality
    Shapes
    ScriptDemo
    ScriptAsync
    Refs
    Patterns
    Scratch
    Links
    Llama
    Unicode
    Numerics
    Crypto
    CryptoErrors
    Certificates
    Formats
    Parsing
    Decimals
    Cultures
    Dates
    DateParsing
    Casing
    CustomFormats
    Locales
    Keys
    Tensors
    TensorTypes
    Vectors
    NBody
    NetCollections
    OrderedCollections
    LeetCode75
    Linq
    LinqErrors
    Unboxing
    Json
    JsonErrors
    JsonDocuments
    JsonNodes
    JsonSerialization
    JsonSerializationErrors
    XmlWriting
    XmlReading
    XDocuments
    XmlDocuments
    "${SMALL_SAMPLES[@]}"
    Blink
    Registers
    Interrupts
    InterruptCatches
    Ticks
    Spi
    Shared
    PioAsm
)
# RISC-V gets the Pico 2's samples (the same chip, its other cores) but
# these: Blink checks Cortex-M's SysTick registers; Interrupts and InterruptCatches use Arm's
# interrupt controller (NVIC, lib/Interrupts.cs); Spi runs QEMU mps2-an505's PL022;
# Shared uses the Cortex-M's interrupt masking (CriticalSection); Ticks needs
# a timer, which QEMU's empty machine hasn't (the RISC-V ticks run only on a board).
NOT_RISCV=" Blink Interrupts InterruptCatches Spi Shared Ticks "
# Arena, Collections, Files, Strings, Queries, Threads, Fibers, Patterns,
# Scratch, Links, Unicode, Cultures and Locales (each culture's names and
# formats are decoded onto the heap) and Equality (SmallEquality is its part
# for small machines) need more (Arena, for one, allocates a 16 KB
# array; Fibers runs three fibers of 5 KB at once). Links passes, but with
# less than 2 KB to spare, so a small change elsewhere would break it.
R4_SAMPLES=(
    Tiny
    NBody
    Minimal
    Hello
    VirtualTest
    Casts
    Core
    Bits
    Dice
    RandomApi
    Pipe
    Env
    GenericStatics
    QuizStep1
    QuizStep2
    QuizStep3
    Quiz
    Guards
    Records
    Shapes
    Refs
    Dates
    DateParsing
    Casing
    CustomFormats
    "${SMALL_SAMPLES[@]}"
    Blink
    Interrupts
    InterruptCatches
    Ticks
    Shared
)

EXPECTED=tests/expected
failures=0

# Each program run gets this many seconds (ZERO_TEST_TIMEOUT; 0 for no
# limit), so a hung one fails with its name instead of running until CI's
# six-hour job limit. Generous, for the emulators (Bochs, VICE, QEMU).
# perl's alarm, because macOS has no timeout(1); a stopped run exits with
# 142 (SIGALRM).
TEST_TIMEOUT=${ZERO_TEST_TIMEOUT:-900}

# $1: a label for the report; $2: "native", "wasm", "dos", ...; $3: "check" or "update"
run_all() {
    local label=$1 target=$2 mode=$3 name guard_sample out status expected argument input line missing i
    local timeout_status=142
    local fields=()
    local run=(./run.sh)
    local samples=("${SAMPLES[@]}")
    if [ "$target" = wasm ]; then
        run+=(--wasm)
        samples=()
        for name in "${SAMPLES[@]}"; do
            [[ "$NOT_WASM" == *" $name "* ]] || samples+=("$name")
        done
    fi
    # The same modules, run the way the docs site's browser page runs them.
    if [ "$target" = page ]; then
        # Earlier Node versions gate standard try_table behind this flag.
        run=(node)
        if node --experimental-wasm-exnref -e '' >/dev/null 2>&1; then
            run+=(--experimental-wasm-exnref)
        fi
        run+=(scripts/run-in-page.mjs)
        samples=()
        for name in "${SAMPLES[@]}"; do
            [[ "$NOT_WASM$NOT_PAGE" == *" $name "* ]] || samples+=("$name")
        done
    fi
    [ "$target" = win ] && run+=(--win)
    [ "$target" = win-arm64 ] && run+=(--win-arm64)
    [ "$target" = mac ] && run+=(--mac)
    [ "$target" = ios ] && run+=(--ios)
    [ "$target" = android ] && run+=(--android)
    if [ "$target" = uefi ]; then
        run+=(--uefi)
        samples=(Vga)
        for name in "${SAMPLES[@]}"; do
            [[ "$NOT_UEFI" == *" $name "* ]] || samples+=("$name")
        done
    fi
    if [ "$target" = dos ]; then
        run+=(--dos)
        samples=("${DOS_SAMPLES[@]}")
    fi
    if [ "$target" = c64 ]; then
        run+=(--c64)
        samples=("${C64_SAMPLES[@]}")
    fi
    if [ "$target" = cx16 ]; then
        run+=(--cx16)
        samples=("${CX16_SAMPLES[@]}")
    fi
    if [ "$target" = pico2 ]; then
        run+=(--pico2)
        samples=("${ARM_SAMPLES[@]}")
    fi
    if [ "$target" = r4 ]; then
        run+=(--r4)
        samples=("${R4_SAMPLES[@]}")
    fi
    if [ "$target" = riscv ]; then
        run+=(--riscv)
        samples=()
        for name in "${ARM_SAMPLES[@]}"; do
            [[ "$NOT_RISCV" == *" $name "* ]] || samples+=("$name")
        done
    fi
    # TEST_SHARD=i/n: only every n-th sample, starting at the i-th (1-based),
    # for running a target's samples in several processes (test_uefi).
    if [ -n "${TEST_SHARD:-}" ]; then
        local shard=${TEST_SHARD%/*} shards=${TEST_SHARD#*/} picked=()
        for i in "${!samples[@]}"; do
            [ $((i % shards + 1)) = "$shard" ] && picked+=("${samples[$i]}")
        done
        samples=("${picked[@]}")
    fi
    if [ "$TEST_TIMEOUT" != 0 ] && [ "$target" = win-arm64 ]; then
        # On Windows the alarm stops only Git Bash's stand-in for the program,
        # not the program itself: Git Bash's timeout stops that too.
        run=(timeout "$TEST_TIMEOUT" "${run[@]}")
        timeout_status=124
    elif [ "$TEST_TIMEOUT" != 0 ]; then
        run=(perl -e 'alarm shift; exec @ARGV or die "$ARGV[0]: $!\n"' "$TEST_TIMEOUT" "${run[@]}")
    fi

    echo
    echo "== $label"
    for name in "${samples[@]}"; do
        # ZERO_GUARD_PAGES=1 (build.sh) runs every sample with Arena.PageProtection
        # on. These two use freed memory on purpose, to show what a stale
        # pointer reads, so with it they are stopped, as they must be.
        # (With ZERO_GUARDS they turn guard pages off before their first
        # arena, which that build allows.)
        if [ -n "${ZERO_GUARD_PAGES:-}" ] && { [ "$name" = Arena ] || [ "$name" = Refs ]; }; then
            echo "skip $name (uses freed memory on purpose)"
            continue
        fi
        # BuildGuards turns guard pages off, which a build with them on
        # throughout (ZERO_GUARD_PAGES) doesn't allow.
        if [ -n "${ZERO_GUARD_PAGES:-}" ] && [ "$name" = BuildGuards ]; then
            echo "skip $name (guard pages can't be turned off in this build)"
            continue
        fi
        status=0
        argument=
        [ "$name" = Vga ] && argument=test
        input=tests/input/$name.txt
        [ -f "$input" ] || input=/dev/null
        # shellcheck disable=SC2086
        out=$("${run[@]}" "$name" $argument < "$input" 2>&1) || status=$?
        # The C library's puts ends lines with "\r\n" on Windows, as it should.
        [[ "$target" = win* ]] && out=${out//$'\r'/}
        expected=$EXPECTED/$name.txt
        # With ZERO_GUARD_OVERRUNS every allocation is a block of its own and
        # nothing grows in place, so the bytes an arena used differ: those
        # lines (Collections prints one) are left out of the comparison.
        # On UEFI the shell can't send standard output and standard error to
        # one file, so efi/run.sh prints the program's OUT.TXT, then its
        # ERR.TXT: SmallConsoleError's "out" lines come first, each stream
        # still in its own order.
        if [ "$target" = uefi ] && [ "$name" = SmallConsoleError ] && [ "$mode" != update ]; then
            expected=$(mktemp)
            { grep '^out ' "$EXPECTED/$name.txt"; grep -v '^out ' "$EXPECTED/$name.txt"; } > "$expected"
        fi
        # Leaks' report says where each leak was made: a trace, whose offsets
        # change with every build and whose outer frames differ by target.
        # Each trace becomes one line here; the names are checked below.
        if [ "$name" = Leaks ]; then
            out=$(echo "$out" | awk '/^(at \+0x|   at )/ { if (!t) print "   at ..."; t = 1; next } { t = 0; print }')
        fi
        if [ -n "${ZERO_GUARD_OVERRUNS:-}" ] && [ -f "$expected" ] && grep -q '^Arena used:' "$expected"; then
            out=$(echo "$out" | grep -v '^Arena used:' || true)
            expected=$(mktemp)
            grep -v '^Arena used:' "$EXPECTED/$name.txt" > "$expected" || true
        fi

        if [ "$status" = "$timeout_status" ]; then
            echo "FAIL $name: still running after ${TEST_TIMEOUT}s, stopped (ZERO_TEST_TIMEOUT)"
            echo "$out" | tail -5 | sed 's/^/       /'
            failures=$((failures + 1))
        elif [ "$status" != 0 ]; then
            echo "FAIL $name: exit code $status"
            # The checks that failed, wherever in the output they are (the
            # test samples print "failed: <check>" and "FAIL <section>"),
            # then how the output ended.
            echo "$out" | grep -E '^ *(failed:|FAIL )' | head -10 | sed 's/^/       /' || true
            echo "$out" | tail -5 | sed 's/^/       /'
            failures=$((failures + 1))
        elif { { [ "$name" = NetworkRaces ] || [ "$name" = FiberOrder ]; } && [ -z "${ZERO_TEST_HOOKS:-}" ]; } || [[ "$TIMED" == *" $name "* ]] || { { [ "$target" = wasm ] || [ "$target" = page ] || [ "$target" = dos ] || [ "$target" = pico2 ] || [ "$target" = r4 ] || [ "$target" = riscv ]; } && [[ "$POINTER_SIZED" == *" $name "* ]]; }; then
            echo "ok   $name (exit code only)"
        elif [ "$mode" = update ]; then
            mkdir -p "$EXPECTED"
            echo "$out" > "$expected"
            echo "ok   $name (expected output updated)"
        elif [ ! -f "$expected" ]; then
            echo "FAIL $name: no $expected (run ./test.sh --update)"
            failures=$((failures + 1))
        elif [ "$out" != "$(cat "$expected")" ]; then
            echo "FAIL $name: output differs from $expected"
            diff <(echo "$out") "$expected" | head -10 | sed 's/^/       /' || true
            failures=$((failures + 1))
        else
            echo "ok   $name"
        fi
    done

    # Built with ZERO_STACK_CHECK, recursion that leaves less than an eighth
    # of the machine stack must stop the program at exit, saying so
    # (zerocore/native/stack-check.h). About 29/32 of each target's stack:
    # deep enough to trip the check, short of running off the end.
    if [ -n "${ZERO_STACK_CHECK:-}" ] && [[ " ${samples[*]} " == *" SmallStack "* ]]; then
        depth= stack="machine stack"
        case "$target" in
            r4) depth=3712 ;;                          # 4 KB (arm/an386.ld.in)
            pico2) depth=14848 ;;                      # 16 KB (arm/an505.ld.in)
            riscv) depth=14848 ;;                      # 16 KB (riscv/qemu.ld.in)
            dos) depth=237568 ;;                       # 256 KB (build.sh, /stack)
            # On the C64 the 6502's own stack (page 1, return addresses) runs
            # out first: 700 bytes deep takes about 222 of its 245.
            c64) depth=700 stack="processor stack" ;;
        esac
        if [ -n "$depth" ]; then
            status=0
            out=$(echo "$depth" | "${run[@]}" SmallStack 2>&1) || status=$?
            if [ "$status" = 0 ] || [[ "$out" != *"Stack check: the $stack "*"less than 1/8"* ]]; then
                echo "FAIL SmallStack $depth: not stopped with the message (exit code $status)"
                echo "$out" | tail -3 | sed 's/^/       /'
                failures=$((failures + 1))
            else
                echo "ok   SmallStack $depth (stopped, as it must be)"
            fi
        fi
    fi

    # Guards and Files don't fit in a C64 or an X16.
    { [ "$target" = c64 ] || [ "$target" = cx16 ]; } && return

    while IFS= read -r line; do
        [ -n "$line" ] || continue
        IFS='|' read -r -a fields <<< "$line"
        name=${fields[0]}
        if [[ "$name" == hooks-* && -z "${ZERO_TEST_HOOKS:-}" ]]; then
            continue
        fi
        # Built with guard pages on, the stale list touches freed memory
        # before DebugChecks gets to report it.
        { [ -n "${ZERO_GUARD_PAGES:-}" ] || [ -n "${ZERO_GUARDS:-}" ]; } && { [ "$name" = list-after-reset ] || [ "$name" = order-after-reset ] || [ "$name" = top-after-reset ]; } && continue
        # Per-allocation guards discard every block on Reset, even with
        # keepCapacity. The single-threaded targets ignore guard pages.
        if [ -n "${ZERO_GUARD_OVERRUNS:-}" ] && [ "$name" = capacity-growth ]; then
            case "$target" in
                native|mac|win|win-arm64|ios|android) continue ;;
            esac
        fi
        # The hooks-fiber- cases need fibers, which WebAssembly doesn't run.
        if [[ "$name" == hooks-fiber-* ]]; then
            case "$target" in
                wasm|page) continue ;;
            esac
        fi
        # The threads- cases need threads: two of them inside a list at once.
        # WebAssembly, DOS, UEFI and the microcontrollers run on one.
        if [[ "$name" == threads-* ]]; then
            case "$target" in
                wasm|page|dos|uefi|pico2|r4|riscv) continue ;;
            esac
        fi
        # The fault- cases need a fault at address 0, or a check in the
        # compiled code; UEFI has neither (memory there reads).
        if [[ "$name" == fault-* ]] && [ "$target" = uefi ]; then
            continue
        fi
        # The signal- cases need signals: Linux, macOS, Android. And a real
        # kernel's: x64 Linux emulated on arm64 (Rosetta in Docker) drops a
        # signal a handler sends itself while that signal is blocked.
        if [[ "$name" == signal-* ]]; then
            case "$target" in
                wasm|page|dos|uefi|pico2|r4|riscv|win|win-arm64) continue ;;
                native) [ "$BFLAT_ARCH" = "$HOST_ARCH" ] || continue ;;
            esac
        fi
        # The pages- cases need Arena.PageProtection, which is there only where
        # the system can protect pages (lib/ArenaGuard.cs); elsewhere the
        # mistakes they make go unnoticed, as they do without it.
        if [[ "$name" == pages-* ]]; then
            case "$target" in
                wasm|page|dos|uefi|pico2|r4|riscv) continue ;;
            esac
        fi
        # The wrap32- cases make a size that only a 32-bit one wraps; a
        # 64-bit target can give that much memory.
        if [[ "$name" == wrap32-* ]]; then
            case "$target" in
                wasm|page|dos|pico2|r4|riscv) ;;
                *) continue ;;
            esac
        fi
        # The big- cases need up to 8 MB of memory: more than DOS and the
        # microcontrollers have.
        if [[ "$name" == big-* ]]; then
            case "$target" in
                dos|pico2|r4|riscv) continue ;;
            esac
        fi
        status=0
        # Keep these features out of Guards on flash-limited boards.
        case "$name" in
            random-*) guard_sample=RandomApi ;;
            temporary-order) guard_sample=SmallTemporary ;;
            *) guard_sample=Guards ;;
        esac
        out=$("${run[@]}" "$guard_sample" "$name" < /dev/null 2>&1) || status=$?
        missing=
        for ((i = 1; i < ${#fields[@]}; i++)); do
            [[ "$out" == *"${fields[$i]}"* ]] || missing=${fields[$i]}
        done
        if [ "$status" = 0 ]; then
            echo "FAIL $guard_sample $name: the program wasn't stopped"
            failures=$((failures + 1))
        elif [ "$status" = "$timeout_status" ]; then
            echo "FAIL $guard_sample $name: still running after ${TEST_TIMEOUT}s, stopped (ZERO_TEST_TIMEOUT)"
            failures=$((failures + 1))
        elif [ -n "$missing" ]; then
            echo "FAIL $guard_sample $name: stopped (exit code $status) without the message \"$missing\""
            echo "$out" | tail -3 | sed 's/^/       /'
            failures=$((failures + 1))
        else
            echo "ok   $guard_sample $name (stopped, as it must be)"
        fi
    done < "$EXPECTED/Guards.fail"

    # A program stopped by a mistake prints where it was, and run.sh names the
    # methods from the symbols the build kept (Environment.FailFast,
    # zero-bitcode name-trace): Guards' "throw" case throws in Throw, which Main
    # called. (The other targets print no trace, or the C64's own.)
    # Naming needs dotnet, zero-bitcode and perl; without them run.sh shows
    # the offsets only, and the check is skipped.
    local symbols= why=
    case "$target" in
        native) symbols=bin/sym/Guards.map ;;
        android) symbols=bin/android/sym/Guards.map ;;
        mac|ios) symbols=bin/$target/sym/Guards.map ;;
        win) symbols=bin/win/Guards.map ;;
    esac
    if [ -n "$symbols" ]; then
        if ! command -v dotnet > /dev/null || [ ! -f bin/tools/zero-bitcode/zero-bitcode.dll ]; then
            why="no zero-bitcode or dotnet"
        elif ! command -v perl > /dev/null; then
            why="no perl"
        elif [ ! -e "$symbols" ]; then
            why="no $symbols"
        fi
    fi
    case "$target" in
        native|mac|win|ios|android)
            status=0
            if [ -n "$why" ]; then
                echo "skip Guards throw names Throw and Main in its trace ($why)"
            elif out=$("${run[@]}" Guards throw < /dev/null 2>&1) || status=$?; \
                [ "$status" != 0 ] && [[ "$out" == *"at Guards_GuardsSample_Program__Throw +0x"* ]] \
                && [[ "$out" == *"at Guards_GuardsSample_Program__Main +0x"* ]]; then
                echo "ok   Guards throw names Throw and Main in its trace"
            else
                echo "FAIL Guards throw: no trace naming Throw and Main (exit code $status)"
                echo "$out" | tail -5 | sed 's/^/       /'
                failures=$((failures + 1))
            fi
            ;;
    esac

    # Leaks' report names where each leak was made: first, the program's
    # method that called Arena.Create, AllocateObjectsHere, NativeMemory.Alloc
    # or Marshal.AllocHGlobal (name-trace leaves the library's frames out);
    # the growth watch's, the method whose scope's end restored the arena.
    if [[ " ${samples[*]} " == *" Leaks "* ]] && [ -n "$symbols" ]; then
        local leaks_symbols=${symbols/Guards/Leaks}
        status=0
        if [ -n "$why" ] || [ ! -e "$leaks_symbols" ]; then
            echo "skip Leaks names where each leak was made (${why:-no $leaks_symbols})"
        elif out=$("${run[@]}" Leaks < /dev/null 2>&1) || status=$?; \
            [ "$status" = 0 ] \
            && [[ "$out" == *"arenas never destroyed (\"request\"), made at:"$'\n'"   at Leaks_LeaksSample_Program__HandleRequest +0x"* ]] \
            && [[ "$out" == *"object scopes never disposed, opened at:"$'\n'"   at Leaks_LeaksSample_Program__OpenAndForget +0x"* ]] \
            && [[ "$out" == *"(160 bytes), allocated at:"$'\n'"   at Leaks_LeaksSample_Program__Parse +0x"* ]] \
            && [[ "$out" == *"(48 bytes), allocated at:"$'\n'"   at Leaks_LeaksSample_Program__Interop +0x"* ]] \
            && [[ "$out" == *"Restores, restored at:"$'\n'"   at Leaks_LeaksSample_Program__Grow +0x"* ]]; then
            echo "ok   Leaks names where each leak was made"
        else
            echo "FAIL Leaks: the report doesn't start its traces with HandleRequest, OpenAndForget, Parse, Interop and Grow (exit code $status)"
            echo "$out" | tail -12 | sed 's/^/       /'
            failures=$((failures + 1))
        fi
    fi

    # A caught exception's StackTrace is the same kind of line: with its
    # "trace" argument SmallExceptionTrace prints the first one, and the
    # throw's method must be in it (not only the runtime's throw helpers).
    if [[ " ${samples[*]} " == *" SmallExceptionTrace "* ]] && [ -n "$symbols" ]; then
        symbols=${symbols/Guards/SmallExceptionTrace}
        [[ "$why" != "no "*.map ]] || why=
        [ -n "$why" ] || [ -e "$symbols" ] || why="no $symbols"
        status=0
        if [ -n "$why" ]; then
            echo "skip SmallExceptionTrace trace names ThrowDeep ($why)"
        elif out=$("${run[@]}" SmallExceptionTrace trace < /dev/null 2>&1) || status=$?; \
            [ "$status" = 0 ] && [[ "$out" == *"_Program__ThrowDeep +0x"* ]]; then
            echo "ok   SmallExceptionTrace trace names ThrowDeep"
        else
            echo "FAIL SmallExceptionTrace trace: no line naming ThrowDeep (exit code $status)"
            echo "$out" | tail -5 | sed 's/^/       /'
            failures=$((failures + 1))
        fi
    fi

    # Console.Error writes to standard error, not standard output: with it
    # thrown away, only SmallConsoleError's "out" lines are left. (Where the
    # runner joins the two, or the system has no standard error, as DOS and
    # the C64, the sample's expected output above is the whole check.)
    if [[ " ${samples[*]} " == *" SmallConsoleError "* ]]; then
        case "$target" in
            native|mac|win|win-arm64|wasm)
                status=0
                out=$("${run[@]}" SmallConsoleError < /dev/null 2> /dev/null) || status=$?
                [[ "$target" = win* ]] && out=${out//$'\r'/}
                expected=$(grep '^out ' "$EXPECTED/SmallConsoleError.txt")
                if [ "$status" != 0 ] || [ "$out" != "$expected" ]; then
                    echo "FAIL SmallConsoleError without standard error (exit code $status)"
                    diff <(echo "$expected") <(echo "$out") | head -5 | sed 's/^/       /'
                    failures=$((failures + 1))
                else
                    echo "ok   SmallConsoleError without standard error"
                fi
                ;;
        esac
    fi

    # A file name outside ASCII must reach the system as it was written: Files
    # makes one and leaves it, and it must be here under exactly that name.
    # (Not on DOS, whose names are 8.3, nor UEFI, whose files are on a disk image.)
    # (Nor the Uno R4, which Files doesn't fit in.)
    # (Nor the browser page, which has no files.)
    if [ "$target" != dos ] && [ "$target" != uefi ] && [ "$target" != r4 ] && [ "$target" != page ]; then
        name="zero é☃𝄞.tmp"
        rm -f -- "$name"
        status=0
        "${run[@]}" Files --keep "$name" < /dev/null > /dev/null 2>&1 || status=$?
        # On an Android device the file is there: fetched back by that name.
        if [ "$target" = android ] && [ "${ANDROID_RUN:-}" != container ] && [ "$status" = 0 ]; then
            adb=$(sh android/boot.sh < /dev/null)
            "$adb" pull "/data/local/tmp/zero/$name" "$name" < /dev/null > /dev/null 2>&1 || true
            "$adb" shell rm -f "'/data/local/tmp/zero/$name'" < /dev/null > /dev/null 2>&1 || true
        fi
        if [ "$status" != 0 ]; then
            echo "FAIL Files --keep: exit code $status"
            failures=$((failures + 1))
        elif [ ! -f "$name" ]; then
            echo "FAIL Files --keep: no file named \"$name\" (the name was garbled)"
            failures=$((failures + 1))
        else
            echo "ok   Files --keep (a name outside ASCII)"
        fi
        rm -f -- "$name"
    fi

    # A fiber that overflows its stack must stop the program: the guard page
    # does it where there is one, and on UEFI and DOS, which have none, the
    # check of the stack's bottom does, with a message.
    if [[ " ${samples[*]} " == *" Fibers "* ]]; then
        status=0
        out=$("${run[@]}" Fibers overflow < /dev/null 2>&1) || status=$?
        if [ "$status" = 0 ]; then
            echo "FAIL Fibers overflow: the program wasn't stopped"
            failures=$((failures + 1))
        elif [ "$status" = "$timeout_status" ]; then
            echo "FAIL Fibers overflow: still running after ${TEST_TIMEOUT}s, stopped (ZERO_TEST_TIMEOUT)"
            failures=$((failures + 1))
        elif { [ "$target" = uefi ] || [ "$target" = dos ]; } && [[ "$out" != *"Fiber 1 overflowed its stack"* ]]; then
            echo "FAIL Fibers overflow: stopped (exit code $status) without the message"
            echo "$out" | tail -3 | sed 's/^/       /'
            failures=$((failures + 1))
        else
            echo "ok   Fibers overflow (stopped, as it must be)"
        fi
    fi

    # Code outside the fibers reading a Lazy<T> or a type whose factory or
    # static constructor a suspended fiber of its own scheduler is running
    # could never go on: zerocore stops the program with a message instead
    # of waiting forever.
    if [[ " ${samples[*]} " == *" Fibers "* ]]; then
        for fiber_case in "lazy-on-scheduler|Lazy<T>: the value factory is suspended" \
                    "cctor-on-scheduler|Static constructor: the initializer is suspended"; do
            argument=${fiber_case%%|*}
            status=0
            out=$("${run[@]}" Fibers "$argument" < /dev/null 2>&1) || status=$?
            if [ "$status" = "$timeout_status" ]; then
                echo "FAIL Fibers $argument: still running after ${TEST_TIMEOUT}s, stopped (ZERO_TEST_TIMEOUT)"
                failures=$((failures + 1))
            elif [ "$status" = 0 ] || [[ "$out" != *"${fiber_case#*|}"* ]]; then
                echo "FAIL Fibers $argument: not stopped with the message (exit code $status)"
                echo "$out" | tail -3 | sed 's/^/       /'
                failures=$((failures + 1))
            else
                echo "ok   Fibers $argument (stopped, as it must be)"
            fi
        done
    fi

    # A fiber waiting for a lock its thread took outside the fibers can never
    # get it: lib/Monitor.cs stops the program with a message instead.
    if [[ " ${samples[*]} " == *" Fibers "* ]]; then
        status=0
        out=$("${run[@]}" Fibers deadlock < /dev/null 2>&1) || status=$?
        if [ "$status" = 0 ] || [[ "$out" != *"took outside the fibers"* ]]; then
            echo "FAIL Fibers deadlock: not stopped with the message (exit code $status)"
            echo "$out" | tail -3 | sed 's/^/       /'
            failures=$((failures + 1))
        else
            echo "ok   Fibers deadlock (stopped, as it must be)"
        fi
    fi

    # A fiber that keeps its thread longer than Fiber.WatchdogMilliseconds
    # without yielding must stop the program, saying which and for how long.
    if [[ " ${samples[*]} " == *" Fibers "* ]]; then
        status=0
        out=$("${run[@]}" Fibers hog < /dev/null 2>&1) || status=$?
        if [ "$status" = 0 ] || [[ "$out" != *"Fiber 1 ran for"* ]] || [[ "$out" != *"a fiber kept its thread too long"* ]]; then
            echo "FAIL Fibers hog: not stopped with the message (exit code $status)"
            echo "$out" | tail -3 | sed 's/^/       /'
            failures=$((failures + 1))
        else
            echo "ok   Fibers hog (stopped, as it must be)"
        fi
    fi

    # A single-threaded run cannot detect a missing or reversed fence.
    # Check the actual IR compiled for each half of the publication sample.
    if [[ "$target" = pico2 || "$target" = r4 ]] && [[ " ${samples[*]} " == *" SmallBarriers "* ]]; then
        ir=bin/$target/obj/SmallBarriers
        if awk '
            /^define / { method = $0 }
            /fence release/ && method ~ /__Publish\(/ { published = 1 }
            /fence acquire/ && method ~ /__ReadPublished\(/ { readBack = 1 }
            END { exit !(published && readBack) }
        ' "$ir"/*.ll; then
            echo "ok   SmallBarriers IR (release before publication, acquire on read)"
        else
            echo "FAIL SmallBarriers IR: expected release in Publish and acquire in ReadPublished (see $ir/*.ll)"
            failures=$((failures + 1))
        fi
    fi

    # Only programs using both interrupts and Catch.Run need the slots.
    # Attaching a handler alone must not retain the block of catch hooks.
    if [[ " ${samples[*]} " == *" InterruptCatches "* ]]; then
        if awk '
            /Runtime_CatchFrames("|$|_Oom)/ && FILENAME ~ /\/Interrupts\// { unexpected = 1 }
            /CatchFrames_InterruptErrors/ {
                if (FILENAME ~ /\/InterruptCatches\//) found = 1
                else unexpected = 1
            }
            END { exit !(found && !unexpected) }
        ' "bin/$target/obj/"{InterruptCatches,SmallCatches,Interrupts}/data.s; then
            echo "ok   interrupt exceptions only with handlers and Catch.Run"
        else
            echo "FAIL unexpected catch storage (see bin/$target/obj/*/data.s)"
            failures=$((failures + 1))
        fi

        # A plain store of s_throw can be paired with an earlier store,
        # letting a handler skip setup before s_fail is ready.
        ir=bin/$target/obj/InterruptCatches
        if awk '
            /^define .*CatchFrames__Run\(/ { run = 1 }
            /^}/ { run = 0 }
            run && /load atomic volatile i32, ptr .* acquire/ { readHook = 1 }
            run && /store .*CatchFrames__Fail / { fail = 1 }
            run && /store atomic volatile i32 .*CatchFrames__Throw .* release/ {
                published = readHook && fail
            }
            END { exit !published }
        ' "$ir"/*.ll; then
            echo "ok   Catch.Run publishes the hooks with release/acquire"
        else
            echo "FAIL Catch.Run hook ordering (see $ir/*.ll)"
            failures=$((failures + 1))
        fi

        # Lazy has an internal mark, but no public catch in this handler.
        # Building an unhandled-exception message here would call malloc.
        status=0
        out=$("${run[@]}" InterruptCatches lazy < /dev/null 2>&1) || status=$?
        if [ "$status" = 0 ] || [[ "$out" != *"IndexOutOfRangeException"* ]] || [[ "$out" == *"Unhandled exception"* ]]; then
            echo "FAIL InterruptCatches lazy: expected FailFast (exit code $status)"
            echo "$out" | tail -3 | sed 's/^/       /'
            failures=$((failures + 1))
        else
            echo "ok   InterruptCatches lazy (internal mark alone cannot catch)"
        fi
    fi

    # Without a mark of its own a handler must stop the program, even
    # when the code it interrupted is inside a Catch.Run.
    if [[ " ${samples[*]} " == *" Blink "* ]]; then
        status=0
        out=$("${run[@]}" Blink throw < /dev/null 2>&1) || status=$?
        if [ "$status" = 0 ] || [[ "$out" != *"Unhandled exception: thrown in an interrupt handler"* ]]; then
            echo "FAIL Blink throw: not stopped with the message (exit code $status)"
            echo "$out" | tail -3 | sed 's/^/       /'
            failures=$((failures + 1))
        else
            echo "ok   Blink throw (stopped, as it must be)"
        fi

        # Failed index and alignment checks: stopped too, with FailFast's message
        # and no exception made (no "Unhandled exception"): making one would
        # be a malloc in the handler (issue #450).
        local failure_case
        for failure_case in "fail:IndexOutOfRangeException" "misaligned:datatype misalignment"; do
            status=0
            out=$("${run[@]}" Blink "${failure_case%%:*}" < /dev/null 2>&1) || status=$?
            if [ "$status" = 0 ] || [[ "$out" != *"${failure_case#*:}"* ]] || [[ "$out" == *"Unhandled exception"* ]]; then
                echo "FAIL Blink ${failure_case%%:*}: not stopped with FailFast's message (exit code $status)"
                echo "$out" | tail -3 | sed 's/^/       /'
                failures=$((failures + 1))
            else
                echo "ok   Blink ${failure_case%%:*} (stopped, as it must be)"
            fi
        done

        # Interlocked's additions must survive an interrupt handler adding
        # to the same counter. QEMU runs this one instruction at a time, so
        # that interrupts come in anywhere; the plain counter beside it must
        # lose additions, or the run proved nothing.
        status=0
        out=$(ARM_QEMU_OPTIONS="-accel tcg,one-insn-per-tb=on" "${run[@]}" Blink atomic < /dev/null 2>&1) || status=$?
        if [ "$status" != 0 ] || [[ "$out" != *"Interlocked: no addition lost"* ]]; then
            echo "FAIL Blink atomic: Interlocked lost additions to an interrupt (exit code $status)"
            echo "$out" | tail -3 | sed 's/^/       /'
            failures=$((failures + 1))
        elif [[ "$out" != *"read, add, write: additions lost"* ]]; then
            echo "FAIL Blink atomic: no interrupt came between a read and a write, so nothing was tested"
            echo "$out" | tail -3 | sed 's/^/       /'
            failures=$((failures + 1))
        else
            echo "ok   Blink atomic (Interlocked kept every addition; plain code lost some)"
        fi

        # Data written before a Volatile.Write flag is there when a handler
        # sees the flag with Volatile.Read.
        status=0
        out=$(ARM_QEMU_OPTIONS="-accel tcg,one-insn-per-tb=on" "${run[@]}" Blink order < /dev/null 2>&1) || status=$?
        if [ "$status" != 0 ] || [[ "$out" != *"data never older than the flag"* ]]; then
            echo "FAIL Blink order: a handler saw the flag before the data (exit code $status)"
            echo "$out" | tail -3 | sed 's/^/       /'
            failures=$((failures + 1))
        else
            echo "ok   Blink order (release/acquire: data before flag)"
        fi

        # And the orderings arm-ir gives them, in the code clang compiled:
        # acquire loads, release stores, seq_cst read-modify-writes, and no
        # call to the functions left.
        ir=bin/$target/obj/Blink
        if ! grep -q "load atomic volatile i32, ptr .* acquire" "$ir"/*.ll \
            || ! grep -q "store atomic volatile i32 .* release" "$ir"/*.ll \
            || ! grep -q "atomicrmw add ptr .* seq_cst" "$ir"/*.ll \
            || ! grep -q "^ *fence seq_cst" "$ir"/*.ll \
            || grep -q "@cell\.Zero\(Register\|Volatile\|Atomic[A-Za-z]*\)\(8\|16\|32\)\b.*= load\|call .*@Zero\(Register\|Volatile\)[A-Za-z]*\(8\|16\|32\)(" "$ir"/*.ll; then
            echo "FAIL Blink IR: Volatile/Interlocked not lowered to acquire/release/seq_cst (see $ir/*.ll)"
            failures=$((failures + 1))
        else
            echo "ok   Blink IR (acquire loads, release stores, seq_cst read-modify-writes)"
        fi
    fi

    # A C# handler interrupting another (priorities changed behind
    # Interrupts' back) and a line enabled without a handler must stop the
    # program, saying so (arm/runtime.c).
    if [[ " ${samples[*]} " == *" Interrupts "* ]]; then
        for mode in "nested:interrupted another" "unattached:has no handler"; do
            status=0
            out=$("${run[@]}" Interrupts "${mode%%:*}" < /dev/null 2>&1) || status=$?
            if [ "$status" = 0 ] || [[ "$out" != *"${mode#*:}"* ]]; then
                echo "FAIL Interrupts ${mode%%:*}: not stopped with the message (exit code $status)"
                echo "$out" | tail -3 | sed 's/^/       /'
                failures=$((failures + 1))
            else
                echo "ok   Interrupts ${mode%%:*} (stopped, as it must be)"
            fi
        done
    fi

    # A critical section entered inside itself must stop the program; and
    # with QEMU taking one instruction at a time, a pair the ticks' handler
    # reads inside the lock is never half changed, while without the lock
    # it is (the control: interrupts really came in between).
    # On the microcontrollers, running off the shadow stack's end must stop
    # the program, saying so (the guard after it, arm/bare-metal.c), not
    # overwrite what follows. Elsewhere there's no shadow stack.
    if [[ " ${samples[*]} " == *" Guards "* ]] && { [ "$target" = pico2 ] || [ "$target" = r4 ] || [ "$target" = riscv ]; }; then
        status=0
        out=$("${run[@]}" Guards shadow-overflow < /dev/null 2>&1) || status=$?
        if [ "$status" = 0 ] || [[ "$out" != *"Stack overflow: the shadow stack"* ]]; then
            echo "FAIL Guards shadow-overflow: not stopped with the message (exit code $status)"
            echo "$out" | tail -3 | sed 's/^/       /'
            failures=$((failures + 1))
        else
            echo "ok   Guards shadow-overflow (stopped, as it must be)"
        fi
    fi

    if [[ " ${samples[*]} " == *" Shared "* ]]; then
        # The same with interrupts held off, where the fault comes as a
        # HardFault (arm/runtime.c: zero_escalated_guard_fault).
        status=0
        out=$("${run[@]}" Shared overflow < /dev/null 2>&1) || status=$?
        if [ "$status" = 0 ] || [[ "$out" != *"Stack overflow: the shadow stack"* ]]; then
            echo "FAIL Shared overflow: not stopped with the message (exit code $status)"
            echo "$out" | tail -3 | sed 's/^/       /'
            failures=$((failures + 1))
        else
            echo "ok   Shared overflow (stopped, as it must be)"
        fi
        status=0
        out=$("${run[@]}" Shared reenter < /dev/null 2>&1) || status=$?
        if [ "$status" = 0 ] || [[ "$out" != *"already inside the critical section"* ]]; then
            echo "FAIL Shared reenter: not stopped with the message (exit code $status)"
            echo "$out" | tail -3 | sed 's/^/       /'
            failures=$((failures + 1))
        else
            echo "ok   Shared reenter (stopped, as it must be)"
        fi
        status=0
        out=$(ARM_QEMU_OPTIONS="-accel tcg,one-insn-per-tb=on" "${run[@]}" Shared control < /dev/null 2>&1) || status=$?
        if [ "$status" = 134 ] && [ -z "${out//[[:space:]]/}" ]; then
            # Every way the program stops prints first (arm/bare-metal.c), and
            # picolibc's fault handler prints the registers and exits with 1:
            # a SIGABRT with nothing printed is QEMU's own.
            echo "FAIL Shared control: QEMU itself stopped (exit code 134, nothing printed by the program)"
            failures=$((failures + 1))
        elif [ "$status" != 0 ] || [[ "$out" != *"PASS"* ]]; then
            echo "FAIL Shared control: checks failed with interrupts between any two instructions (exit code $status)"
            echo "$out" | grep -E '^ *FAIL' | head -5 | sed 's/^/       /'
            echo "$out" | tail -5 | sed 's/^/       /'
            failures=$((failures + 1))
        elif [[ "$out" != *"without the lock: seen half changed"* ]]; then
            echo "FAIL Shared control: no interrupt came between two writes, so nothing was tested"
            failures=$((failures + 1))
        else
            echo "ok   Shared control (the lock held; without it, the pair was seen half changed)"
        fi
    fi

    # Awaiting a canceled task plainly, ThrowIfCancellationRequested on a
    # canceled token, ReadAsync on a closed channel, a timer's reused
    # ValueTask a second time, a throw in an async void method, and one in
    # async Main after an await, releasing a full semaphore, and an async
    # method busy past Fiber.WatchdogMilliseconds must end the program with a
    # message.
    if [[ " ${samples[*]} " == *" Tasks "* ]] && [ "$target" != c64 ]; then
        cases=("canceled|A task was canceled." "throw|The operation was canceled." "closed|The channel has been closed." "twice|awaited after its operation was reused" "void-throw|Unhandled exception: thrown in an async void method" "main-throw|Unhandled exception: thrown in async Main" "full|would exceed the maximum" "hog|An async method ran for" "delay-in-scope|a Task.Delay hasn't finished")
        cases+=("local-in-scope|Arena.Reset: AsyncLocal.Value points at an object it is about to free"
                "await-in-scope|Arena.Restore: a task observer hasn't finished"
                "all-in-scope|Arena.Reset: a task observer hasn't finished"
                "any-in-scope|Arena.Destroy: a task observer hasn't finished"
                "wait-in-scope|Arena.Reset: a task observer hasn't finished"
                "again-in-scope|Arena.Reset: a task observer hasn't finished")
        # Only where there are threads to complete it from.
        case $target in dos|uefi|pico2|r4|riscv|c64|wasm|page) ;; *) cases+=("crossthread|completed from another thread" "crossthread-fault|completed from another thread" "crossthread-tryfault|completed from another thread" "thread-call-in-scope|a Task.RunOnThread call hasn't finished" "thread-target-in-scope|a Task.RunOnThread call hasn't finished" "file-in-scope|an async file operation hasn't finished") ;; esac
        for case in "${cases[@]}"; do
            arg=${case%%|*}
            message=${case#*|}
            status=0
            out=$("${run[@]}" Tasks "$arg" < /dev/null 2>&1) || status=$?
            rm -f TASKSX.TMP # file-in-scope's, left by the stop
            if [ "$status" = 0 ] || [[ "$out" != *"$message"* ]]; then
                echo "FAIL Tasks $arg: not stopped with the message (exit code $status)"
                echo "$out" | tail -3 | sed 's/^/       /'
                failures=$((failures + 1))
            else
                echo "ok   Tasks $arg (stopped, as it must be)"
            fi
        done

        # A faulted task nothing awaited is reported when Main returns, and
        # when Environment.Exit ends the program; one awaited after it
        # faulted isn't; the exit code stays.
        for case in "unobserved|0" "unobserved-exit|3"; do
            arg=${case%%|*}
            expected=${case#*|}
            status=0
            out=$("${run[@]}" Tasks "$arg" < /dev/null 2>&1) || status=$?
            if [ "$status" != "$expected" ] || [[ "$out" != *"Unobserved task exception: a task faulted and nothing awaited it: never awaited"* ]] || [[ "$out" == *"awaited late"* ]]; then
                echo "FAIL Tasks $arg: not reported as it must be (exit code $status)"
                echo "$out" | tail -3 | sed 's/^/       /'
                failures=$((failures + 1))
            else
                echo "ok   Tasks $arg (reported)"
            fi
        done

        # Faults passed on by Task.Run of an async lambda and by WaitAsync,
        # awaited through the outer task: nothing is left to report.
        status=0
        out=$("${run[@]}" Tasks forwarded < /dev/null 2>&1) || status=$?
        if [ "$status" != 0 ] || [[ "$out" == *"Unobserved task exception"* ]]; then
            echo "FAIL Tasks forwarded: reported a fault that was awaited (exit code $status)"
            echo "$out" | tail -3 | sed 's/^/       /'
            failures=$((failures + 1))
        else
            echo "ok   Tasks forwarded (nothing reported)"
        fi
    fi

    # Main returning with a timer still running, never given Fiber.Run, must
    # stop the program with a message. (A C64 program gets no arguments.)
    if [[ " ${samples[*]} " == *" Timers "* ]] && [ "$target" != c64 ]; then
        status=0
        out=$("${run[@]}" Timers forgotten < /dev/null 2>&1) || status=$?
        if [ "$status" = 0 ] || [[ "$out" != *"Main returned with a timer still running"* ]]; then
            echo "FAIL Timers forgotten: not stopped with the message (exit code $status)"
            echo "$out" | tail -3 | sed 's/^/       /'
            failures=$((failures + 1))
        else
            echo "ok   Timers forgotten (stopped, as it must be)"
        fi
    fi
}

# zerocore/native puts the interface dispatch stub in a section of its own,
# which lld drops from a program that makes no interface call (with the
# resolver it calls), even when it uses the write barriers beside it, as
# ModuleInitializers does.
#
# The fork compiles zerocore's Rhp* helpers in only when the code calls them
# (src/bflat/ZeroHelperExports.cs, which reaches ILC's private dependency
# graph by reflection): Minimal, which only calls puts, must have none of
# them, and Casts, which allocates and makes interface calls, must have
# RhpNewFast and RhpResolveInterfaceMethod (run_all runs it). A newer ILC that
# breaks that hook shows up here or at the link.
#
# Checked on symbols, so built again with them and then without, as the other
# tests expect.
check_dispatch_stub() {
    local status=0 symbols helper
    KEEP_SYMBOLS=1 ./build.sh ModuleInitializers Casts Minimal > /dev/null
    # nm's output read first: grep -q stopping at a match would end nm with
    # SIGPIPE, which pipefail counts as the pipeline failing.
    symbols=$(nm bin/ModuleInitializers)
    if grep -q RhpInitialDynamicInterfaceDispatch <<< "$symbols"; then
        echo "FAIL dispatch stub: ModuleInitializers, which makes no interface call, has it"
        status=1
    else
        echo "ok   dispatch stub: left out of ModuleInitializers"
    fi
    symbols=$(nm bin/Casts)
    if grep -q RhpInitialDynamicInterfaceDispatch <<< "$symbols"; then
        echo "ok   dispatch stub: in Casts, which makes interface calls"
    else
        echo "FAIL dispatch stub: Casts makes interface calls but hasn't got it"
        status=1
    fi
    for helper in RhpNewFast RhpResolveInterfaceMethod; do
        if grep -q " $helper\$" <<< "$symbols"; then
            echo "ok   helpers on demand: $helper in Casts, which calls it"
        else
            echo "FAIL helpers on demand: Casts calls $helper but hasn't got it"
            status=1
        fi
    done
    symbols=$(nm bin/Minimal) || return 1
    for helper in RhpNewFast RhpResolveInterfaceMethod RhpThrowEx; do
        if grep -q " $helper\$" <<< "$symbols"; then
            echo "FAIL helpers on demand: $helper in Minimal, which doesn't call it"
            status=1
        else
            echo "ok   helpers on demand: $helper left out of Minimal"
        fi
    done
    ./build.sh ModuleInitializers Casts Minimal > /dev/null
    return $status
}

test_native() {
    local status=0
    ./build.sh > /dev/null
    run_all "native $BFLAT_ARCH" native "${1:-check}"
    check_dispatch_stub || failures=$((failures + 1))
    # What the compiler must refuse (tests/must-not-compile).
    ./build.sh --must-not-compile || status=$?
    failures=$((failures + status))
}

test_canvas() {
    if ! ./build.sh --wasm PixelPost || ! node tests/web-canvas.mjs; then
        echo "FAIL PixelPost"
        failures=$((failures + 1))
    fi
}

test_wasm() {
    ./build.sh --wasm > /dev/null
    run_all "WebAssembly" wasm check
    if command -v node > /dev/null; then
        run_all "WebAssembly in the docs site's browser page (under Node)" page check
        node tests/web-beacon.mjs bin/wasm/Beacon || failures=$((failures + 1))
        test_web_component
        test_canvas
    else
        echo "(skipping the browser page and web components: no node)"
    fi
    test_todomvc
}

# Keep the standalone WASM suite usable with the smaller toolchain.
# Explicit TodoMVC runs and CI must fail if prerequisites are missing.
test_todomvc() {
    if ! command -v node >/dev/null || ! command -v npm >/dev/null ||
        ! node -e 'process.exit(Number(process.versions.node.split(".")[0]) >= 24 ? 0 : 1)' ||
        ! dotnet --version 2>/dev/null | grep -Eq '^(1[1-9]|[2-9][0-9]+)[.]' ||
        { [ "$(uname -s)" = Linux ] && [ ! -f /usr/include/sqlite3.h ] &&
          [ -z "${ZeroLibraryPath:-}" ]; }; then
        echo "TodoMvc needs .NET SDK 11, Node 24, npm and SQLite 3.37+ (libsqlite3-dev on Linux)"
        if [ -n "${CI:-}" ] || [ "${1:-}" = required ]; then
            failures=$((failures + 1))
        else
            echo "(skipping TodoMvc)"
        fi
        return
    fi
    echo "== TodoMvc (C# and F#, WebAssembly, native and ASP.NET Core)"
    if ./build.sh --wasm TodoMvc && web/TodoMvc/run.sh --test &&
        web/TodoMvc/run.sh --fsharp --test; then
        echo "ok   TodoMvc"
    else
        echo "FAIL TodoMvc"
        failures=$((failures + 1))
    fi
}

# <zero-counter> and the Kanban page: modules for a page (WEB_SAMPLES and
# web/<Name>/ in build.sh), not programs, so they aren't in SAMPLES. tests/web-counter.mjs loads it through
# web/zero-dom.js with a fake DOM and clicks its buttons.
test_web_component() {
    local out status=0
    echo
    echo "== WebAssembly web component (under Node)"
    if ! ./build.sh --wasm ZeroCounter > /dev/null; then
        echo "FAIL ZeroCounter: didn't build"; failures=$((failures + 1)); return
    fi
    out=$(node tests/web-counter.mjs bin/wasm/ZeroCounter.wasm 2>&1) || status=$?
    if [ "$status" != 0 ] || [[ "$out" != *"All checks passed."* ]]; then
        echo "FAIL ZeroCounter: exit code $status"
        echo "$out" | grep -v '^ok' | tail -8 | sed 's/^/       /'
        failures=$((failures + 1))
    else
        echo "ok   ZeroCounter (its own checks)"
    fi
    # The Kanban page (web/Kanban): its module through board.js, as the page
    # calls it; build.sh leaves both in bin/wasm/Kanban/.
    status=0
    if ! ./build.sh --wasm Kanban > /dev/null; then
        echo "FAIL Kanban: didn't build"; failures=$((failures + 1)); return
    fi
    out=$(node tests/web-kanban.mjs bin/wasm/Kanban 2>&1) || status=$?
    if [ "$status" != 0 ] || [[ "$out" != *"All checks passed."* ]]; then
        echo "FAIL Kanban: exit code $status"
        echo "$out" | grep -v '^ok' | tail -8 | sed 's/^/       /'
        failures=$((failures + 1))
    else
        echo "ok   Kanban (its own checks)"
    fi
}

GPU_SAMPLES=(
    Gpu
    GpuGrep
    GpuJson
)

# Only the final verdict is stable. The other lines include timings.
test_gpu() {
    local name out status
    ./build.sh --gpu > /dev/null
    echo
    echo "== GPU (Metal), macOS arm64"
    for name in "${GPU_SAMPLES[@]}"; do
        status=0
        out=$(./run.sh --gpu "$name" < /dev/null 2>&1) || status=$?
        if [ "$status" != 0 ] || ! tail -1 <<< "$out" | diff -q "tests/expected/$name.txt" - > /dev/null; then
            echo "FAIL $name: exit code $status"
            echo "$out" | tail -8 | sed 's/^/       /'
            failures=$((failures + 1))
        else
            echo "ok   $name (its own checks)"
        fi
    done
    python3 scripts/check-gpu-input.py || failures=$((failures + 1))
}

# The GPU build up to AIR, with no Mac (CI runs it on Linux): every kernel
# of a GPU sample must still turn into one, so a change to zerocore, lib/ or
# the compiler that makes NativeAOT-LLVM's output something ll2air doesn't
# know fails here rather than on someone's Mac. ./test.sh --gpu goes on to
# compile the kernels with Metal and run them.
test_gpu_air() {
    local name want got
    echo
    echo "== GPU kernels up to AIR (no Metal)"
    if ! ./build.sh --gpu-air > "$TMPDIR_GPU_AIR" 2>&1; then
        echo "FAIL ./build.sh --gpu-air"
        tail -8 "$TMPDIR_GPU_AIR" | sed 's/^/       /'
        failures=$((failures + 1))
        return
    fi
    for name in "${GPU_SAMPLES[@]}"; do
        want=$(grep -c '\[RuntimeExport("' "samples/$name.cs")
        got=$(grep -c '^define void @' "bin/gpu/obj/$name/kernels.ll")
        if [ "$got" != "$want" ]; then
            echo "FAIL $name: $got kernels in AIR, $want in the source"
            failures=$((failures + 1))
        else
            echo "ok   $name ($got kernels)"
        fi
    done
}

test_mac() {
    ./build.sh --mac > /dev/null
    run_all "macOS arm64" mac check
}

test_ios() {
    ./build.sh --ios > /dev/null
    run_all "iOS simulator arm64" ios check
}

test_android() {
    ./build.sh --android > /dev/null
    run_all "Android arm64" android check
}

test_win() {
    ./build.sh --win > /dev/null
    # Build the Wine image now, if needed, so its build log doesn't end up in
    # the first program's output.
    ensure_win_image > /dev/null
    run_all "Windows x64 (Wine)" win check
}

# On Windows on arm64 only (CI's windows-arm64-native job), with the programs
# already in bin/win-arm64: bflat can't run there, and arm64 Wine can't run
# them elsewhere. Build them with ./build.sh --win-arm64 on Linux or macOS.
test_win_arm64() {
    if ! is_windows_arm64; then
        echo "Error: ./test.sh --win-arm64 runs on Windows on arm64, with bin/win-arm64 built by ./build.sh --win-arm64 elsewhere; this is $(windows_arch_seen)." >&2
        exit 1
    fi
    run_all "Windows arm64" win-arm64 check
}

# Each program boots the firmware in QEMU: about 11 s each on an arm64 host
# without KVM, so the samples run in ZERO_UEFI_JOBS processes at once
# (default: the processors, at most 4), each with its own work folder, and
# their reports are printed one after another.
test_uefi() {
    mkdir -p bin/uefi
    ${CC:-cc} -O2 -Wall tests/uefi-clock.c -o bin/uefi/check-clock
    bin/uefi/check-clock || failures=$((failures + 1))
    ./build.sh --uefi > /dev/null
    local jobs=${ZERO_UEFI_JOBS:-$(getconf _NPROCESSORS_ONLN 2>/dev/null || echo 1)} i out=bin/uefi/shards
    [ "$jobs" -gt 4 ] && [ -z "${ZERO_UEFI_JOBS:-}" ] && jobs=4
    if [ "$jobs" -le 1 ]; then
        run_all "UEFI $BFLAT_ARCH (QEMU, OVMF)" uefi check
        return
    fi
    rm -rf "$out" && mkdir -p "$out"
    for ((i = 1; i <= jobs; i++)); do
        (
            failures=0
            export TEST_SHARD=$i/$jobs UEFI_WORK=bin/uefi/run-$i
            run_all "UEFI $BFLAT_ARCH (QEMU, OVMF), part $i of $jobs" uefi check
            echo "$failures" > "$out/$i.failures"
        ) > "$out/$i.log" 2>&1 &
    done
    wait
    for ((i = 1; i <= jobs; i++)); do
        cat "$out/$i.log"
        failures=$((failures + $(cat "$out/$i.failures" 2>/dev/null || echo 1)))
    done
}

# build.sh --dos also checks every program for instructions newer than a 386.
test_dos() {
    tests/dos-clock/run.sh || failures=$((failures + 1))
    # Only scalar results pass through the x87 rounding helper.
    local vector='  %v = fadd <2 x float> %x, <float 1.0, float 2.0>'
    if [ "$(echo "$vector" | awk -f dos/round-float.awk)" != "$vector" ]; then
        echo "FAIL DOS float rounding changed a vector instruction"
        failures=$((failures + 1))
    fi
    ./build.sh --dos > /dev/null
    local emulator cpu=486
    emulator=$(find_dos_emulator)
    [ "$emulator" = bochs ] && cpu=i386
    run_all "DOS ($emulator, ${DOS_CPU:-$cpu}, ${DOS_MEMORY:-4} MB)" dos check
}

test_cx16() {
    tests/cx16-math.sh
    ./build.sh --cx16 > /dev/null
    local card name out status
    card=$(find_x16_sdcard) || card=
    unset X16_SDCARD        # the samples run on the host folder; those with files on the card too, below
    run_all "Commander X16 (x16emu)" cx16 check
    # Once more with all of their own code in banks: a runtime function that switches banks
    # must not have been built into it (FIXED_RAM in cx16/runtime.c). BankedDemo's Main is
    # larger than a bank, so the build has to leave it where it is (it once retried for ever).
    for name in BanksFill BankLoad DiskFiles BankedDemo; do
        ZERO_CX16_BANK=Program ./build.sh --cx16 "$name" > /dev/null
        status=0
        out=$(X16_TIMEOUT=60 ./run.sh --cx16 "$name" < /dev/null 2>&1) || status=$?
        if [ "$status" = 0 ] && [ "$out" = "$(cat "$EXPECTED/$name.txt")" ]; then
            echo "ok   $name (its code in banks)"
        else
            echo "FAIL $name with its code in banks: exit code $status"
            echo "$out" | tail -5 | sed 's/^/       /'
            failures=$((failures + 1))
        fi
        ./build.sh --cx16 "$name" > /dev/null
    done
    # A method too large for a bank is named: BankedListDemo needs banks, and its Main is.
    # (The output is read whole first: grep -q would leave the build writing into a closed pipe.)
    out=$(./build.sh --cx16 BankedListDemo 2>&1) || true
    if grep -q "Program__Main is [0-9]* bytes, too large for a bank" <<< "$out"; then
        echo "ok   a method too large for a bank is named"
    else
        echo "FAIL the build doesn't name BankedListDemo's Main as too large for a bank"
        failures=$((failures + 1))
    fi
    # The emulator's host folder is forgiving where the SD card's own DOS isn't: the
    # samples that use the disk run on a card image too.
    if [ -n "$card" ]; then
        for name in DiskFiles DiskList DiskInfo DiskFolders DiskChange BankLoad; do
            status=0
            out=$(X16_SDCARD=$card ./run.sh --cx16 "$name" < /dev/null 2>&1) || status=$?
            # (the emulator says that it has a card)
            out=${out#SD card attached.$'\n'}
            if [ "$status" = 0 ] && [ "$out" = "$(cat "$EXPECTED/$name.txt")" ]; then
                echo "ok   $name (on an SD card)"
            else
                echo "FAIL $name on an SD card: exit code $status"
                echo "$out" | tail -5 | sed 's/^/       /'
                failures=$((failures + 1))
            fi
        done
    else
        echo "(skipping the SD card: no sdcard.img.zip next to x16emu; set X16_SDCARD)"
    fi
}

test_c64() {
    tests/c64-math/run.sh
    tests/c64-libm/run.sh
    # What zero-bitcode must refuse for the C64 (tests/c64-must-not-build).
    ./build.sh --c64-must-not-build || failures=$((failures + $?))
    # With 64 bytes less heap than the programs get (ZERO_C64_HEAP_MARGIN,
    # build.sh): a change that takes the last bytes of a program's heap
    # (8 bytes did, twice: #200, #215) fails here, on its own pull request,
    # not on master after the next change that fits on its own.
    ZERO_C64_HEAP_MARGIN=${ZERO_C64_HEAP_MARGIN-64} ./build.sh --c64 > /dev/null
    # Each program's size, against master's (scripts/sizes.sh); not
    # with ZERO_STACK_CHECK, whose runtime is bigger.
    [ -n "${ZERO_STACK_CHECK:-}" ] || scripts/sizes.sh c64 || failures=$((failures + 1))
    tests/c64-exit/run.sh
    # With a 512 KB REU, for C64Reu; the other samples don't use it.
    C64_VICE_OPTIONS="-reu -reusize 512" run_all "Commodore 64 (VICE)" c64 check
}

test_pico2() {
    tests/arm-vectors/run.sh || failures=$((failures + 1))
    ./build.sh --pico2 > /dev/null
    run_all "Raspberry Pi Pico 2, Cortex-M33 (QEMU mps2-an505)" pico2 check
}

test_riscv() {
    ./build.sh --riscv > /dev/null
    run_all "RISC-V, the Pico 2's Hazard3 cores (QEMU)" riscv check
}

test_r4() {
    ./build.sh --r4 > /dev/null
    # Each program's flash and RAM, against master's (scripts/sizes.sh); not
    # with ZERO_STACK_CHECK, whose runtime is bigger.
    [ -n "${ZERO_STACK_CHECK:-}" ] || scripts/sizes.sh r4 || failures=$((failures + 1))
    run_all "Arduino Uno R4, Cortex-M4 with 32 KB of RAM (QEMU mps2-an386)" r4 check
}

case "${1:-}" in
    "")       test_native ;;
    --update) test_native update ;;
    --wasm)
        if [ "${2:-}" = PixelPost ]; then
            test_canvas
            exit "$failures"
        fi
        if [ "${2:-}" = TodoMvc ]; then test_todomvc required
        elif [ "${2:-}" = Beacon ]; then
            ./build.sh --wasm Beacon
            node tests/web-beacon.mjs bin/wasm/Beacon
        else test_wasm
        fi ;;
    --dos)    test_dos ;;
    --c64)    test_c64 ;;
    --cx16)   test_cx16 ;;
    --cx16-audio) cx16/test-audio.sh ;;
    --pico2)  test_pico2 ;;
    --r4)     test_r4 ;;
    --riscv)  test_riscv ;;
    --win)    test_win ;;
    --win-arm64) test_win_arm64 ;;
    --mac)    test_mac ;;
    --ios)    test_ios ;;
    --android) test_android ;;
    --gpu)    test_gpu ;;
    --gpu-air) TMPDIR_GPU_AIR=$(mktemp); test_gpu_air; rm -f "$TMPDIR_GPU_AIR" ;;
    --uefi)   test_uefi ;;
    --all)
        test_native
        if [ "$(uname -s)" = Darwin ]; then
            host=$BFLAT_ARCH
            if [ "$host" = arm64 ]; then other=x64; else other=arm64; fi
            export BFLAT_ARCH=$other
            test_native
            # Leave bin/ holding binaries for this machine again.
            export BFLAT_ARCH=$host
            ./build.sh > /dev/null
        else
            echo
            echo "(skipping the other architecture: running it needs emulation, which this script only sets up on macOS)"
        fi
        if [ "$(uname -s)" = Darwin ] && [ "$(uname -m)" = arm64 ]; then
            test_mac
            if [ -x "$WASM_ILC" ] && xcrun -f metal > /dev/null 2>&1; then
                test_gpu
            else
                echo
                echo "(skipping the GPU: run ./setup.sh --wasm and xcodebuild -downloadComponent MetalToolchain first)"
            fi
        fi
        if command -v docker >/dev/null 2>&1 && find_dos_clang > /dev/null; then
            test_win
        else
            echo
            echo "(skipping Windows: needs Docker and a clang with the x86 target)"
        fi
        if [ -x "$WASM_ILC" ] && [ -x "$WASI_SDK/bin/clang" ]; then
            test_wasm
        else
            echo
            echo "(skipping WebAssembly: run ./setup.sh --wasm first)"
        fi
        if [ -x "$WASM_ILC" ] && [ -f "$DOS_BOOT" ] && find_dos_clang > /dev/null && find_dos_emulator > /dev/null; then
            test_dos
        else
            echo
            echo "(skipping DOS: run ./setup.sh --dos first)"
        fi
        if [ -x "$WASM_ILC" ] && [ -x "$LLVM_MOS/bin/mos-c64-clang" ] && find_c64_emulator > /dev/null; then
            test_c64
        else
            echo
            echo "(skipping the Commodore 64: run ./setup.sh --c64 first)"
        fi
        if [ -x "$WASM_ILC" ] && [ -x "$LLVM_MOS/bin/mos-cx16-clang" ] && find_x16_emulator > /dev/null; then
            test_cx16
        else
            echo
            echo "(skipping the Commander X16: needs ./setup.sh --cx16 and x16emu, see env.sh)"
        fi
        if [ -x "$WASM_ILC" ] && [ -x "$ARM_TOOLCHAIN/bin/clang" ] && command -v qemu-system-arm > /dev/null; then
            test_pico2
            test_r4
        else
            echo
            echo "(skipping the microcontrollers: run ./setup.sh --arm first)"
        fi
        ;;
    *) echo "Usage: ./test.sh [--wasm | --dos | --c64 | --cx16 | --cx16-audio | --pico2 | --r4 | --win | --win-arm64 | --mac | --ios | --android | --gpu | --gpu-air | --uefi | --all | --update]" >&2; exit 2 ;;
esac

echo
if [ "$failures" = 0 ]; then
    echo "All tests passed."
else
    echo "$failures test(s) FAILED."
    exit 1
fi
