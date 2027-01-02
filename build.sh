#!/usr/bin/env bash
# Builds the samples with the bflat fork, which compiles C# 15 with the updated
# memory safety rules in one step. They run without .NET's runtime: the core
# library is zerocore/ (see zerocore/README.md), compiled from source here.
#
# On macOS bflat runs in a Linux container (see docker/Dockerfile); the
# binaries in ./bin are Linux binaries, so use ./run.sh to run them.
#
# With --wasm, builds WebAssembly modules (bin/wasm/*.wasm, WASI) instead, with
# NativeAOT-LLVM and the WASI SDK (./setup.sh --wasm downloads them).
#
# With --dos, builds 32-bit DOS programs for a 386 and later (bin/dos/*.exe),
# with NativeAOT-LLVM and a clang that has the x86 target (./setup.sh --dos).
#
# With --c64, builds Commodore 64 programs (bin/c64/*.prg), with NativeAOT-LLVM
# and llvm-mos, a compiler for the 6502 (./setup.sh --c64).
#
# With --cx16, builds Commander X16 programs (bin/cx16/*.prg), the same way: an
# X16 is a 65C02 with 38 KB of fixed RAM (./setup.sh --cx16 fetches llvm-mos).
#
# With --pico2 or --r4, builds programs for a Cortex-M microcontroller: the
# Raspberry Pi Pico 2 or the Arduino Uno R4 (bin/pico2/*.elf, bin/r4/*.elf),
# with NativeAOT-LLVM and Arm Toolchain for Embedded (./setup.sh --arm).
#
# With --riscv, builds the same programs for 32-bit RISC-V, the Pico 2's
# Hazard3 cores (bin/riscv/*.elf), from the Cortex-M bitcode, with clang and
# picolibc in a Docker image (docker/riscv.Dockerfile); ./run.sh --riscv runs
# them in QEMU.
#
# With --win, builds 64-bit Windows programs (bin/win/*.exe), with bflat and
# a clang that has the x86 target for the small C and assembly part.
# With --win-arm64, the same for Windows on arm64 (bin/win-arm64/*.exe).
#
# With --uefi, builds UEFI programs (bin/uefi/*.efi), which the firmware
# starts without an operating system, for BFLAT_ARCH (x64 or arm64).
#
# With --gpu (on a Mac with Apple Silicon), builds macOS programs whose C#
# kernels run on the GPU (bin/gpu/*; lib/Gpu.cs, gpu/), with NativeAOT-LLVM
# (./setup.sh --wasm) and Apple's Metal Toolchain
# (xcodebuild -downloadComponent MetalToolchain).
#
# With --mac (on a Mac with Apple Silicon), builds macOS programs (bin/mac/*)
# that run directly, without the container: bflat compiles, Xcode's clang links.
# With MAC_OBJECTS_PREBUILT=1 it only links, using the object files already in
# bin/mac/obj (from `./build.sh --native-mac-objects <samples>` on Linux), and
# needs neither bflat nor Docker: that is how CI's macOS job works.
#
# With --ios (on a Mac with Apple Silicon), builds iOS programs for the
# simulator (bin/ios/*), from the --mac objects; ./run.sh --ios runs them.
#
# With --android, builds command-line programs for Android on arm64
# (bin/android/*), with bflat and Android's C library from its layout, no NDK;
# ./run.sh --android runs them on a phone or emulator, through adb.
#
# Usage:  ./build.sh [--wasm | --dos | --c64 | --cx16 | --pico2 | --r4 | --riscv | --win | --win-arm64 | --mac | --ios | --android | --gpu | --uefi] [Sample ...]
#         ./build.sh --wasm Beacon           standalone canvas game (C# and F#)
#         ./build.sh --wasm TodoMvc          SDK page (.NET 11, Node 24 and npm)
#         ./build.sh --wasm PixelPost        standalone canvas with browser storage
#         ./build.sh --gpu-air [Sample ...]  the GPU build up to AIR, without a Mac (no program)     default: all samples
#         ./build.sh --cuda-ptx [Sample ...] the kernels as PTX for NVIDIA GPUs, checked by ptxas
#         ./build.sh --cuda [Sample ...]     Linux programs that run them through CUDA
#         ./build.sh --sdk-payload <dir>     what the ZeroCSharp.Sdk package carries (sdk/)
#         ./build.sh --dotnet-compat         libzerocompat.dll, which dotnet/test.sh needs on Windows (dotnet/out/win-*)
#         ./build.sh --must-not-compile      check that tests/must-not-compile/*.cs are refused
#         ./build.sh --c64-must-not-build    check that zero-bitcode refuses tests/c64-must-not-build/*.cs for the C64
#         ./build.sh --il                    zerocore for each kind of target and lib/, as IL only
#         ./build.sh --generate [--mac | ...] [Sample...]  prepare sources and tools for a split build
# Env:    BFLAT_DIR, BFLAT_FORK, BFLAT_ARCH, WASM_TOOLS, DOS_CLANG (see env.sh),
#         BFLAT_EXTRA_FLAGS (see bflat_flags), KEEP_SYMBOLS (see LINK_FLAGS), ZERO_PREINIT_LOG (see preinit_log),
#         ZERO_STACK_CHECK, ZERO_C64_HEAP_MARGIN, ZERO_GUARD_PAGES, ZERO_GUARD_OVERRUNS, ZERO_FIBER_WATCHDOG, ZERO_TEST_HOOKS (see CSHARP_FLAGS),
#         ZERO_GUARDS, ZERO_LEAK_REPORT, ZERO_ALLOCATION_REPORT (1: report never-freed heap allocations; see bflat_flags),
#         PICO2_CLOCK (12 keeps a real Pico 2 at 12 MHz instead of 150; see env.sh)
#         ARM_DEBUG (1: --pico2, --r4 and --riscv programs carry C# lines for a debugger)
set -euo pipefail
cd "$(dirname "$0")"
source ./env.sh

# The Small samples are tests sized for a machine with little memory: what
# Strings, Casts, Collections and the others check, in pieces that each fit
# in a Commodore 64. They run on every target.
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
    SmallHandlers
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
ALL_SAMPLES=(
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
    Https
    CryptoRandom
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
# WebAssembly can't switch stacks. Even the small catch tests below
# exercise fibers. The other excluded samples need sockets, processes,
# a stack walk or feature switches (SortingRoot and ExceptionTraceOff).
# Modules for web pages rather than WASI programs: see build_wasm_ir. A program
# in a folder of its own under web/ is one too.
WEB_SAMPLES=" ZeroCounter "
NOT_WASM=" Fibers Timers Tasks ScriptAsync AsyncLocals SmallFibers SmallChannels SmallScratch SmallCatches ExceptionTraceOff ScratchCatches SmallFormatScope Network NetworkRaces FiberOrder Processes Catches Https SortingRoot Leaks "
# Programs with kernels for the GPU (Metal): only --gpu builds them.
GPU_SAMPLES=(
    Gpu
    GpuGrep
    GpuJson
)
# Simd and Kernels benchmark SIMD instructions, which a 386 doesn't have.
# Vga is a game for DOS and UEFI (lib/Dos.cs, lib/Uefi.cs: graphics, keyboard, clock).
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
# A C64 program has about 50 KB for its code, data, heap and stack together,
# and the default is the samples that fit. Any sample can be asked for by
# name; the linker says by how much it is too big. C64Demo, Paddles and C64Reu
# are for the C64 only (lib/C64.cs: the screen, the video chip, the keyboard,
# an REU).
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
    SmallHandlers
    SmallNativeSource
)
# A microcontroller has no SIMD to benchmark, and Vga is a PC game. Blink is
# for microcontrollers only (lib/Board.cs: the LED, registers, a timer), and
# so is Registers (the RP2350's registers as types, lib/Registers.cs; not on
# the Uno R4: it borrows 16 KB of RAM to point them at), Interrupts (the
# NVIC, lib/Interrupts.cs), Shared (RingBuffer, CriticalSection), Spi (the
# SPI driver on QEMU's PL022: Pico 2 only), PioAsm (the PIO assembler: Pico
# 2 only), Pins, Buses, Cores, Pio and UsbConsole (the RP2350's pins,
# buses, second core, PIO, DMA and USB, and Power for sleeping with the
# clocks stopped: Pico 2 only, and run only on the chip: test.sh leaves
# them out), and PicoHardware (the examples of
# docs/platforms/microcontrollers/use-pico2-hardware.md, also only on the chip), and Oled (an
# SSD1306 screen on I2C, only on the chip). The Uno R4
# has 32 KB of RAM, for the data, the stacks and the heap: these fit.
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
    Pins
    Spi
    Buses
    Shared
    Cores
    PioAsm
    Pio
    UsbConsole
    PicoHardware
    Oled
    Power
)
# Arena, Collections, Files, Strings, Queries, Threads, Fibers, Patterns,
# Scratch, Links, Unicode and Equality (SmallEquality is its part for small
# machines) need more (Arena, for one, allocates a 16 KB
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
# RISC-V gets the Pico 2's samples (the same chip, its other cores) but
# these: Blink checks Cortex-M's SysTick registers; Interrupts, InterruptCatches and Pins use
# Arm's interrupt controller (NVIC, lib/Interrupts.cs); Spi runs QEMU mps2-an505's PL022;
# Shared and Cores use the Cortex-M's interrupt masking (CriticalSection);
# UsbConsole and PicoHardware attach handlers to the NVIC; Power's clock
# changes are arm/rp2350.c's. Ticks needs a
# timer, and QEMU's empty machine has none (riscv/runtime.c: the RISC-V ticks
# are untested until they run on a board).
NOT_RISCV=" Blink Interrupts InterruptCatches Pins Spi Shared Cores UsbConsole PicoHardware Ticks Power "
RISCV_SAMPLES=()
for name in "${ARM_SAMPLES[@]}"; do
    [[ "$NOT_RISCV" == *" $name "* ]] || RISCV_SAMPLES+=("$name")
done
# UEFI gets every sample but these, and Vga too (lib/Uefi.cs has what it uses
# of lib/Dos.cs). Directories needs directories, which lib/ has only on Linux,
# macOS, Windows and WebAssembly.
NOT_UEFI=" Directories Network NetworkRaces Processes Https Leaks Faults "
UEFI_SAMPLES=(Vga)
for name in "${ALL_SAMPLES[@]}"; do
    [[ "$NOT_UEFI" == *" $name "* ]] || UEFI_SAMPLES+=("$name")
done

# Language version and memory safety rules for every sample.
CSHARP_FLAGS=(--langversion preview --compiler-feature updated-memory-safety-rules)

# ZERO_GUARD_PAGES=1 builds lib/ with Arena.PageProtection on from the start, for
# running every sample with it: memory an arena frees is taken away, so any
# use of it afterwards stops the program (lib/ArenaGuard.cs). A build switch,
# not a variable the programs read: reading one would put the guard-page code
# in every program. The fiber scheduler also checks its lists in this build
# and with ZERO_TEST_HOOKS (Fiber.ListsChecked, lib/Fibers.cs).
[ -z "${ZERO_GUARD_PAGES:-}" ] || CSHARP_FLAGS+=(-d ZERO_GUARD_PAGES)
# ZERO_GUARD_OVERRUNS=1: PageProtection.Overruns, so every arena allocation
# ends at a page without access, and an overrun stops the program
# (lib/ArenaGuard.cs). It includes ZERO_GUARD_PAGES.
[ -z "${ZERO_GUARD_OVERRUNS:-}" ] || CSHARP_FLAGS+=(-d ZERO_GUARD_PAGES -d ZERO_GUARD_OVERRUNS)
# ZERO_FIBER_WATCHDOG=1 builds lib/ with Fiber.WatchdogMilliseconds at 200
# from the start: a fiber (or an async method) that keeps its thread longer
# without yielding stops the program (lib/Fibers.cs).
[ -z "${ZERO_FIBER_WATCHDOG:-}" ] || CSHARP_FLAGS+=(-d ZERO_FIBER_WATCHDOG)
# ZERO_TEST_HOOKS=1 builds lib/ with the hooks that samples/NetworkRaces.cs
# uses to force one interleaving of two threads at a time (lib/TestHooks.cs).
# Guards also uses hooks to force cleanup record allocation to fail, and to
# make mistakes in the fiber scheduler, and FiberOrder to run fibers in random
# orders. Without it the hooks are not in lib/, and NetworkRaces and FiberOrder
# only say so.
[ -z "${ZERO_TEST_HOOKS:-}" ] || CSHARP_FLAGS+=(-d ZERO_TEST_HOOKS)

# ZERO_STACK_CHECK=1 builds the C64's, DOS's and the microcontrollers'
# runtimes to fill their stacks with a pattern before Main and see at exit how
# much of it was overwritten: a program that left less than an eighth of a
# stack stops (exit code 134) and says which. On those targets running off a
# stack corrupts memory without a word. ZERO_STACK_CHECK=2 also says how much
# of each stack every program used. (zerocore/native/stack-check.h)
NATIVE_STACK_CHECK=()
C64_STACK_CHECK=()
case "${ZERO_STACK_CHECK:-}" in
    "") ;;
    1|2) NATIVE_STACK_CHECK=(-DZERO_STACK_CHECK="$ZERO_STACK_CHECK" -Izerocore/native)
         # On the C64 the check's code (about 800 bytes) comes out of the
         # shadow stack (1024 of 2048), or the biggest samples would have no
         # heap left: stricter, as a program with an eighth of 1024 left has
         # more with 2048.
         C64_STACK_CHECK=(--stack-check "$ZERO_STACK_CHECK") ;;
    *) echo "Error: ZERO_STACK_CHECK is 1 or 2, not '$ZERO_STACK_CHECK'" >&2; exit 1 ;;
esac

# ZERO_C64_HEAP_MARGIN=<bytes> builds the C64's programs with that much less
# heap: the room left for the soft stack (1024 bytes, llvm-mos's default)
# grows by it, and the heap ends that much sooner. test.sh --c64 builds with
# 64, so a change that takes the last bytes of a program's heap fails on its
# own pull request; code and statics sit in front of the heap there, and 8
# bytes more of them ran SmallScratch out on master twice (#200, #215). To
# find how much heap a program has to spare, raise it until the program runs
# out (Arena: out of memory).
C64_HEAP_MARGIN=()
case "${ZERO_C64_HEAP_MARGIN:-}" in
    "" | 0) ;;
    *[!0-9]*) echo "Error: ZERO_C64_HEAP_MARGIN is a number of bytes, not '$ZERO_C64_HEAP_MARGIN'" >&2; exit 1 ;;
    *) C64_HEAP_MARGIN=(--stack-reserve $((1024 + ZERO_C64_HEAP_MARGIN))) ;;
esac

# zerocore/ is the core library: object, string, Span<T>, and the runtime code
# the compiler expects to find (allocation, casts, static fields). bflat only
# accepts a custom core library under the name System.Private.CoreLib.
# --stdlib:none means "no built-in library": every build references this one.
CORE=bin/System.Private.CoreLib.dll
CORE_FLAGS=(--stdlib:none --langversion preview)
# Windows and UEFI: the same, with -d LLP64, for C's long (CLong, CULong),
# which is 32 bits there and pointer-sized on Linux and macOS.
LLP64_CORE=bin/llp64/System.Private.CoreLib.dll

# lib/ is compiled once into an IL assembly that the samples reference with -r,
# the way a C program links a library, except the assembly's metadata replaces
# the header files. It holds IL, not native code: each sample's bflat build
# compiles the parts it uses, for its own -m flags, into a single binary.
# -O matters: unlike bflat build, build-il doesn't optimize unless asked.
LIB=bin/BflatLib.dll

# What every native build needs besides the sources:
# --no-reflection   bflat assumes a library named System.Private.CoreLib is
#                   .NET's and would look for its reflection support
# -i libc ...       bind [DllImport("libc")] at link time; binding at run time
#                   needs runtime support zerocore doesn't have
NATIVE_FLAGS=(--no-reflection -i libc -i libm.so.6)

check_sample() {
    # Web samples build only as modules for a page (--wasm). A program in a
    # folder of its own under web/ (see sample_sources, sample_refs) builds
    # natively too, to be checked there first; only build_native and
    # build_wasm_ir know its references.
    if [ "${TARGET:-}" = wasm ] && [[ "$WEB_SAMPLES" == *" $1 "* ]]; then
        return 0
    fi
    if [ -f "web/$1/canvas" ] && [ "${TARGET:-}" != wasm ]; then
        echo "Use ./build.sh --wasm $1 for a canvas page" >&2
        return 1
    fi
    if [ "$1" = TodoMvc ]; then
        if [ "${TARGET:-}" = wasm ]; then return 0; fi
        echo "Use ./build.sh --wasm TodoMvc or dotnet run --project web/TodoMvc" >&2
        return 1
    fi
    if [ -d "web/$1" ]; then
        case "${TARGET:-native}" in
            native|wasm) return 0 ;;
            *) echo "web/$1 builds only natively or with --wasm" >&2; return 1 ;;
        esac
    fi
    case " ${ALL_SAMPLES[*]} " in
        *" $1 "*) ;;
        *) echo "Unknown sample: $1 (known: ${ALL_SAMPLES[*]})" >&2; return 1 ;;
    esac
}

bflat_flags() {
    # BFLAT_EXTRA_FLAGS: more flags for every sample, e.g. -O0 to test the
    # unoptimized code that the SDK's Debug builds make.
    echo ${BFLAT_EXTRA_FLAGS:-}
    # ZERO_GUARDS=1: Arena.DebugChecks and Arena.PageProtection on from the first
    # arena, as in the SDK's Debug builds (lib/Arena.cs, GuardsFromBuild).
    [ -z "${ZERO_GUARDS:-}" ] || echo --feature Zero.DebugChecks=true --feature Zero.GuardPages=true
    # ZERO_LEAK_REPORT=1: when Main returns, what it left behind more than
    # once from the same place (zerocore's LeakReport), as in the SDK's
    # Debug builds. Leaks always has it.
    { [ -n "${ZERO_LEAK_REPORT:-}" ] || [ "$1" = Leaks ]; } && echo --feature Zero.LeakReport=true
    [ "${ZERO_ALLOCATION_REPORT:-}" != 1 ] || echo --feature Zero.Diagnostics.AllocationReport=true
    case "$1" in
        # The smallest program: no trace when it fails (Environment.FailFast).
        Tiny) echo -Os --feature Zero.Diagnostics.CrashTrace=false ;;
        # SmallExceptionTrace with tracing off: no buffer, StackTrace null.
        ExceptionTraceOff) echo --feature Zero.Diagnostics.CrashTrace=false ;;
        # Sorting without the ideograph orders (zerocore's Switches).
        SortingRoot) echo --feature Zero.Globalization.IdeographOrders=false ;;
        # Zero mode has no runtime CPU detection, so SIMD extensions must be part of
        # the baseline. x64: AVX2/FMA (Haswell, 2013, or newer). arm64 always has
        # NEON; dotprod (SDOT, for int8) needs ARMv8.2+, e.g. Apple M1 or Cortex-A76.
        # TensorsAvx is Tensors built for AVX, so both of TensorPrimitives' x64
        # paths are tested: SSE2 (Tensors) and AVX (TensorsAvx). QueriesAvx is
        # Queries built for AVX2, for Seq's 8-lane Sum, Min and Max.
        Simd | Kernels | Llama | TensorsAvx | QueriesAvx | Avx2Ops)
            if [ "$BFLAT_ARCH" = x64 ]; then echo -m x86-64-v3; else echo -m dotprod; fi ;;
    esac
}

# arm64 links with 64 KB segment alignment by default, which pads even Tiny
# (~5 KB of code) to ~200 KB. 4 KB pages give the same sizes as x64, but the
# binaries then won't load on 16 KB/64 KB-page kernels (Asahi Linux, some
# servers); set ARM64_MAX_PAGE_SIZE=65536 for those.
ARM64_MAX_PAGE_SIZE=${ARM64_MAX_PAGE_SIZE:-4096}
# zerocore's few assembly routines (zerocore/native), linked into every binary.
CORE_NATIVE=bin/zerocore-$BFLAT_ARCH.o
LINK_FLAGS=(--ldflags "$CORE_NATIVE")
if [ "$BFLAT_ARCH" = arm64 ]; then
    LINK_FLAGS+=(--ldflags "-z max-page-size=$ARM64_MAX_PAGE_SIZE")
fi
# Linux programs are built as releases: without debug information and with no
# symbol table (the linker drops it, so this works whatever the architecture),
# and not position-independent, which leaves out the relocations ASLR needs.
# Together that is 55 to 70% of a program. They also leave out the section
# headers (about 2.5 KB: the table and the sections' names, which only tools
# that take a program apart read; trim_elf cuts what lld leaves in their
# place). KEEP_SYMBOLS=1 keeps all of it, for gdb or perf.
if [ -z "${KEEP_SYMBOLS:-}" ]; then
    LINK_FLAGS+=(--no-debug-info --no-pie --ldflags --strip-all --ldflags "-z nosectionheader")
fi

# unwind_flags SAMPLE: a sample built without either diagnostic trace leaves out the
# unwind tables too, 15 to 20% of a program: nothing else reads them
# (sdk/ZeroCSharp.Sdk/Sdk/no-unwind-tables.ld says why). On arm64 the traces
# follow frame records instead (arm64.S's ZeroBacktrace), so every sample
# leaves them out.
unwind_flags() {
    local flags=" $(bflat_flags "$1" | tr '\n' ' ') "
    if [ -z "${KEEP_SYMBOLS:-}" ] && { [ "$BFLAT_ARCH" = arm64 ] || { [[ "$flags" == *" Zero.Diagnostics.CrashTrace=false "* ]] && [[ "$flags" != *" Zero.Diagnostics.AllocationReport=true "* ]]; }; }; then
        echo --ldflags -T --ldflags sdk/ZeroCSharp.Sdk/Sdk/no-unwind-tables.ld
    fi
}

# trim_elf FILE: cuts a 64-bit ELF program after the end of its last segment.
# lld's -z nosectionheader leaves the space where the section headers would
# have been, as zeros; nothing that runs the program reads past the segments.
# Refuses a program that still has section headers, which this would cut.
trim_elf() {
    local file=$1 phoff phentsize phnum shoff i at offset size end=0
    if [ "$(od -An -c -N 6 "$file" | tr -d ' ')" != '177ELF002001' ]; then
        echo "Error: $file isn't a 64-bit little-endian ELF program" >&2
        return 1
    fi
    read -r phoff < <(od -An -t u8 -j 32 -N 8 "$file")
    read -r shoff < <(od -An -t u8 -j 40 -N 8 "$file")
    read -r phentsize phnum < <(od -An -t u2 -j 54 -N 4 "$file")
    if [ "$shoff" != 0 ]; then
        echo "Error: $file still has section headers" >&2
        return 1
    fi
    for ((i = 0; i < phnum; i++)); do
        at=$((phoff + i * phentsize))
        read -r offset < <(od -An -t u8 -j $((at + 8)) -N 8 "$file")
        read -r size < <(od -An -t u8 -j $((at + 32)) -N 8 "$file")
        if ((offset + size > end)); then end=$((offset + size)); fi
    done
    if ((end > $(wc -c < "$file"))); then
        echo "Error: a segment of $file runs past the end of the file" >&2
        return 1
    fi
    truncate -s "$end" "$file"
}

# $1: a program to link. The flags that make the linker write its map next to
# it, in sym/<name>.map (bin/sym/Guards.map): every symbol's address, which
# zero-bitcode name-trace names the methods in the trace a failing program
# prints with (Environment.FailFast), though the program has no symbols.
link_map() {
    mkdir -p "$(dirname "$1")/sym"
    echo --ldflags "-Map=$(dirname "$1")/sym/$(basename "$1").map"
}

# The sources of a sample: samples/<name>.cs, plus anything generated for it;
# TensorsAvx, QueriesAvx and ExceptionTraceOff are samples/Tensors.cs,
# samples/Queries.cs and samples/SmallExceptionTrace.cs again, built with
# other flags.
# Llama compiles its model and tokenizer in as byte literals, generated from
# models/ into bin/gen/Stories260K.cs (scripts/llama-model-cs.sh).
# A program's references beyond lib/: for one in web/<Name>/, the assemblies
# its build put in bin/web/<Name>/ (F# it calls, with the FSharp.Core it was
# compiled against, put there by the page's own build script).
sample_refs() {
    local ref
    for ref in bin/web/"$1"/*.dll; do
        [ -f "$ref" ] && echo "-r $ref"
    done
    return 0
}

sample_sources() {
    # A web sample with a folder of its own (web/<Name>/): its C# files, and
    # the assemblies in bin/web/<Name>/ (sample_refs).
    if [ -d "web/$1" ]; then
        if [ -f "web/$1/canvas" ]; then echo web/Canvas.cs; fi
        echo web/"$1"/*.cs
        return
    fi
    if [ "$1" = TensorsAvx ]; then
        echo samples/Tensors.cs
        return
    fi
    if [ "$1" = QueriesAvx ]; then
        echo samples/Queries.cs
        return
    fi
    if [ "$1" = LeetCode75 ]; then
        echo samples/LeetCode75.cs samples/LeetCode75/*.cs
        return
    fi
    # The Kanban page's rules and HTML (web/Kanban), tested natively.
    if [ "$1" = KanbanRules ]; then
        echo samples/KanbanRules.cs web/Kanban/KanbanBoard.cs web/Kanban/KanbanHtml.cs
        return
    fi
    # A page's prerender (web/<Name>/prerender/, built and run by build_wasm_link):
    # its C#, and the page's C# files that export nothing to the page.
    if [[ "$1" == *Prerender ]] && [ -d "web/${1%Prerender}/prerender" ]; then
        echo web/"${1%Prerender}"/prerender/*.cs
        grep -L UnmanagedCallersOnly web/"${1%Prerender}"/*.cs
        return
    fi
    if [ "$1" = ExceptionTraceOff ]; then
        echo samples/SmallExceptionTrace.cs
        return
    fi
    if needs_layouts "samples/$1.cs"; then
        cat "bin/gen/layouts/$1/sources.txt"
    else
        echo "samples/$1.cs"
    fi
    if [ "$1" = GpuGrep ] || [ "$1" = GpuJson ]; then
        echo samples/GpuInput.cs
    fi
    # zero-generate deletes the output when no generator emitted code.
    if [ -f "bin/gen/$1.g.cs" ]; then
        echo "bin/gen/$1.g.cs"
    fi
    if [ "$1" = Llama ]; then
        scripts/llama-model-cs.sh bin/gen/Stories260K.cs
        echo bin/gen/Stories260K.cs
    fi
}

# A sample's own C and assembly, as an SDK project's ZeroNativeSource items
# (docs/guides/libraries/write-c-and-assembly.md): samples/native/<Sample>/, a file for
# each processor, named *-6502.s (the C64 and the X16) or *-arm.S (the
# Cortex-M boards), .c, .s or .S. The builds that compile one turn on the
# sample's feature switch; the others run its C#.
native_feature() {
    case "$1" in
        SmallNativeSource) echo Samples.Bytes.NativeSum ;;
    esac
}

# $1: processor (6502, arm); $2: sample. The sample's files for it.
native_sources() {
    local file
    for file in "samples/native/$2/"*"-$1".*; do
        case "$file" in
            *.c | *.s | *.S) echo "$file" ;;
        esac
    done
}

# $1: processor; $2: sample. The ILC flag that turns the sample's switch on,
# when it has files for the processor.
native_ilc_flags() {
    local feature
    feature=$(native_feature "$2")
    if [ -n "$feature" ] && [ -n "$(native_sources "$1" "$2")" ]; then
        echo "--feature:$feature=true"
    fi
}

# $1: llvm-nm; $2: the linked program; the rest: its native files. Every
# function they define (.globl) must be in the program: if the switch didn't
# turn on, nothing calls them, the linker drops them, and the program passes
# its test with the C#, which isn't what it is there to test.
check_native_linked() {
    local nm=$1 program=$2 file symbol symbols
    shift 2
    # The names the program defines, one per line, read once: piping llvm-nm
    # into grep -q, which stops at a match, would end llvm-nm with SIGPIPE,
    # which pipefail counts as the check failing. Whole names, compared as
    # text: a name may hold . or $, and cell.zn_x (the import's cell) is not
    # zn_x.
    symbols=$("$nm" --defined-only "$program" | awk '{ print $NF }')
    for file in "$@"; do
        for symbol in $(sed -n 's/^[[:space:]]*\.globl[[:space:]]\{1,\}\([A-Za-z_.$][A-Za-z0-9_.$]*\).*/\1/p' "$file"); do
            if ! grep -qxF -- "$symbol" <<< "$symbols"; then
                echo "Error: $program has no $symbol from $file: nothing calls it. Does the sample's [FeatureSwitchDefinition] name $(native_feature "$(basename "$(dirname "$file")")") (native_feature)?" >&2
                exit 1
            fi
        done
    done
}

check_bflat() {
    if [ ! -x "$BFLAT_DIR/bflat" ]; then
        echo "Error: no bflat at $BFLAT_DIR" >&2
        echo "       Build the fork's layouts (README, \"Getting bflat\") or set BFLAT_DIR." >&2
        exit 1
    fi
}

# $1: output assembly; the rest: extra flags (-d WASM for the WebAssembly build).
build_core() {
    local out=$1
    shift
    mkdir -p "$(dirname "$out")"
    echo "[bflat] zerocore/ -> $out"
    # shellcheck disable=SC2046
    "$BFLAT_DIR/bflat" build-il $(find zerocore -name '*.cs' | sort) -O "${CORE_FLAGS[@]}" "$@" -o "$out"
}

# Any assembler for the target will do: the cross one from the build image, or
# plain `as` when building on the target's own architecture.
build_core_native() {
    local triple as
    case "$BFLAT_ARCH" in
        x64)   triple=x86_64-linux-gnu ;;
        arm64) triple=aarch64-linux-gnu ;;
    esac
    if command -v "$triple-as" >/dev/null 2>&1; then
        as=$triple-as
    elif [ "$BFLAT_ARCH" = "$HOST_ARCH" ] && command -v as >/dev/null 2>&1; then
        as=as
    else
        echo "Error: no assembler for $BFLAT_ARCH. Install binutils (binutils-$triple to cross-compile)." >&2
        exit 1
    fi
    echo "[as]    zerocore/native/$BFLAT_ARCH.S -> $CORE_NATIVE"
    "$as" "zerocore/native/$BFLAT_ARCH.S" -o "$CORE_NATIVE"
    # A native library's startup (NativeLib=Shared), for the SDK's payload.
    if [ -n "${LIBRARY_NATIVE:-}" ]; then
        echo "[as]    zerocore/native/library-$BFLAT_ARCH.S -> $LIBRARY_NATIVE"
        "$as" "zerocore/native/library-$BFLAT_ARCH.S" -o "$LIBRARY_NATIVE"
    fi
}

# Your own libraries: each folder in libs/ is compiled, like lib/, into an IL
# assembly, bin/libs/<folder>.dll, and every program references all of them.
# A library can use zerocore, lib/ and the libraries before it in name order.
# LIB_REFS holds the -r flags for lib/ and these.
LIB_REFS=(-r "$LIB")

build_bflat_lib() {
    echo "[bflat] lib/*.cs -> $LIB"
    "$BFLAT_DIR/bflat" build-il lib/*.cs -O --stdlib:none -r "$CORE" "${CSHARP_FLAGS[@]}" "$@" --target Shared -o "$LIB"
}

build_lib() {
    local dir name refs
    build_bflat_lib "$@"
    LIB_REFS=(-r "$LIB")
    for dir in libs/*/; do
        [ -d "$dir" ] || continue
        name=$(basename "$dir")
        refs=("${LIB_REFS[@]}")
        mkdir -p bin/libs
        echo "[bflat] libs/$name/*.cs -> bin/libs/$name.dll"
        "$BFLAT_DIR/bflat" build-il "$dir"*.cs -O --stdlib:none -r "$CORE" "${refs[@]}" "${CSHARP_FLAGS[@]}" \
            --target Shared -o "bin/libs/$name.dll"
        LIB_REFS+=(-r "bin/libs/$name.dll")
    done
}

# An explicit try opts a sample into the SDK pass. Arena measures the raw
# allocator layout, Guards checks an unhandled throw, and Catches tests
# jumping across a finally. GPU kernels don't support generated handlers.
needs_handlers() {
    case "$1" in Arena|Guards|Catches) return 1 ;; esac
    [[ " ${GPU_SAMPLES[*]} " != *" $1 "* ]] || return 1
    local name=$1 files=() result tool=bin/tools/zero-generate/zero-generate.dll
    shift
    while [ "$1" != -- ]; do files+=("$1"); shift; done
    shift # -- separates the source paths from the compiler flags
    # Only parse candidates. Roslyn rules out comments and inactive code
    # (e.g. ArenaCopies has try blocks only under #if ZERO_DOTNET).
    grep -qw try "${files[@]}" || return 1
    if [ ! -f "$tool" ] || ! command -v dotnet >/dev/null 2>&1; then
        # A sample with just a line comment such as // docs:try needs no probe.
        grep -hw try "${files[@]}" | grep -v '^[[:space:]]*//' >/dev/null || return 1
        check_without_sdk "$name" "${files[@]}" -- "$@"
        return 1
    fi
    result=$(dotnet "$tool" --has-try "${files[@]}" -- "$@" "${CSHARP_FLAGS[@]}") || exit 1
    [ "$result" = yes ]
}

# Without the SDK, ask bflat's own C# lexer. In a disposable copy only,
# a # immediately after the keyword is a misplaced directive (CS1040).
# In comments, strings and disabled #if branches it stays text. This keeps
# handler-free programs buildable without a second C# preprocessor.
check_without_sdk() {
    local name=$1 dir=bin/handler-probes/$1 file sources=()
    shift
    mkdir -p "$dir" || exit 1
    while [ "$1" != -- ]; do
        file="$dir/${#sources[@]}.cs"
        sed -E 's/(^|[^[:alnum:]_@])try([^[:alnum:]_]|$)/\1try#\2/g' "$1" > "$file" || exit 1
        sources+=("$file")
        shift
    done
    shift
    # shellcheck disable=SC2046
    if ! "$BFLAT_DIR/bflat" build-il "${sources[@]}" "${LIB_REFS[@]}" $(sample_refs "$name") \
            -r "$CORE" --stdlib:none "${CSHARP_FLAGS[@]}" "$@" -o "$dir/probe.dll" > "$dir/build.log" 2>&1; then
        if grep -q 'error CS1040:' "$dir/build.log"; then missing_handler_tools "$name"; fi
        cat "$dir/build.log" >&2
        exit 1
    fi
}

missing_handler_tools() {
    echo "Error: $1 needs the .NET SDK (10 or newer) to rewrite exception handlers." >&2
    exit 1
}

# Remember the target defines for the matching handler-enabled core. Build
# that pair once per batch, separately from the ordinary IL used by --il,
# the proofs and programs that cannot afford larger recovery records.
build_sample_lib() {
    HANDLER_CORE=
    if [ "$#" -gt 0 ]; then
        HANDLER_FLAGS=("${@:2}")
        build_core "$@"
    fi
    build_lib
}

HANDLER_DIR=bin/handlers
handler_refs() {
    if [ -n "$HANDLER_CORE" ]; then return; fi
    [ -f bin/tools/zero-bitcode/zero-bitcode.dll ] || missing_handler_tools "$2"
    local target=$1 reference=$CORE lib
    local CORE=$HANDLER_DIR/ref/System.Private.CoreLib.dll LIB=$HANDLER_DIR/ref/BflatLib.dll
    build_core "$CORE" -d ZERO_SDK
    build_bflat_lib -d ZERO_SDK
    "$BFLAT_DIR/bflat" build-il sdk/ZeroCSharp.Reflection/Reflect.cs -O --stdlib:none \
        -r "$CORE" "${CSHARP_FLAGS[@]}" --target Shared -o "$HANDLER_DIR/ref/Zero.Reflection.dll"
    HANDLER_CORE=$CORE
    if [ "$target" != "$reference" ]; then
        HANDLER_CORE=$HANDLER_DIR/${target#bin/}
        build_core "$HANDLER_CORE" -d ZERO_SDK "${HANDLER_FLAGS[@]}"
    fi
    # Register library foreach loops for cleanup on a throw. Limit this
    # pass to the fresh copies for this build, even if other targets exist.
    zero_bitcode library-enumerators "$CORE" "$LIB" "$HANDLER_CORE"
    HANDLER_LIBS=()
    HANDLER_REFS=(-r "$LIB")
    for lib in "${LIB_REFS[@]:2}"; do
        [ "$lib" = -r ] && continue
        HANDLER_LIBS+=("$lib")
        HANDLER_REFS+=(-r "$HANDLER_DIR/libs/${lib##*/}")
    done
    zero_bitcode exception-libraries "$CORE" "$HANDLER_DIR/libs" "${HANDLER_LIBS[@]}"
}

rewrite_handlers() {
    local input=$1 output=$2 args=("${HANDLER_LIBS[@]}")
    shift 2
    # The rewriter inspects fields of external structs in protected code.
    # Give its resolver the same extra references as build-il.
    while [ "$#" -gt 0 ]; do
        case "$1" in
            --entry) args+=("$1") ;;
            -r|--reference) args+=("$2"); shift ;;
        esac
        shift
    done
    zero_bitcode reflect "$input" "$output" "$HANDLER_DIR/ref/Zero.Reflection.dll" \
        --exceptions --no-reflection "${args[@]}"
}

# The detector and build-il must see the same definitions as bflat build.
# System.CommandLine accepts both separated and joined option values.
native_il_flags() {
    local flag option next= optimize=-O
    NATIVE_IL_FLAGS=(-d "$1" -d "$(echo "$2" | tr a-z A-Z)")
    for flag in ${BFLAT_EXTRA_FLAGS:-}; do
        if [ -n "$next" ]; then NATIVE_IL_FLAGS+=("$flag"); next=; continue; fi
        option=${flag%%[=:]*}
        case "$option" in
            -O0|--no-optimization)
                case "$flag" in *[=:]false) optimize=-O ;; *) optimize= ;; esac ;;
            -d|--define|-r|--reference|--compiler-feature|-res|--resource)
                NATIVE_IL_FLAGS+=("$option")
                if [ "$flag" = "$option" ]; then next=1
                else NATIVE_IL_FLAGS+=("${flag#*[=:]}")
                fi ;;
            -d?*)   NATIVE_IL_FLAGS+=(-d "${flag#-d}") ;;
            -res?*) NATIVE_IL_FLAGS+=(-res "${flag#-res}") ;;
            -r?*)   NATIVE_IL_FLAGS+=(-r "${flag#-r}") ;;
        esac
    done
    if [ -n "$optimize" ]; then NATIVE_IL_FLAGS+=("$optimize"); fi
}

# UEFI and the split macOS build only need zero-bitcode for handlers.
# Use the same OS, architecture and flags as the later native_inputs call.
prepare_native_handlers() {
    local name sources=()
    command -v dotnet >/dev/null 2>&1 || return 0
    native_il_flags "$1" "$2"
    shift 2
    for name in "$@"; do
        # shellcheck disable=SC2207
        sources=($(sample_sources "$name"))
        if needs_handlers "$name" "${sources[@]}" -- "${NATIVE_IL_FLAGS[@]}"; then
            build_bitcode_tool
            return
        fi
    done
}

# bflat build takes C# sources. As in the SDK, give it a small entry
# point calling the rewritten assembly, whose name must differ from the
# final program's. Unchanged IL (e.g. an optimized-away try) keeps
# the direct source build, including its native exports.
native_inputs() {
    local name=$1 core=$2 os=$3 arch=$4 loop=${5:-} dir=$HANDLER_DIR/$1
    native_il_flags "$os" "$arch"
    # shellcheck disable=SC2207
    NATIVE_SOURCES=($(sample_sources "$name"))
    NATIVE_INPUTS=("${NATIVE_SOURCES[@]}" "${LIB_REFS[@]}" -r "$core")
    if needs_handlers "$name" "${NATIVE_SOURCES[@]}" -- "${NATIVE_IL_FLAGS[@]}"; then
        handler_refs "$core" "$name"
        mkdir -p "$dir/input"
        local extra=()
        # shellcheck disable=SC2207
        extra=($(sample_refs "$name"))
        "$BFLAT_DIR/bflat" build-il "${NATIVE_SOURCES[@]}" "${LIB_REFS[@]}" "${extra[@]}" -r "$core" --stdlib:none \
            "${CSHARP_FLAGS[@]}" "${NATIVE_IL_FLAGS[@]}" \
            -o "$dir/input/$name.Program.dll"
        rewrite_handlers "$dir/input/$name.Program.dll" "$dir/$name.Program.dll" --entry \
            "${NATIVE_IL_FLAGS[@]}" "${extra[@]}"
        if [ "$(cat "$dir/entry-mode.txt")" = wrapper ]; then
            NATIVE_INPUTS=("$dir/Entry.cs" -r "$dir/$name.Program.dll" "${HANDLER_REFS[@]}" -r "$HANDLER_CORE")
        fi
    elif [ -n "$loop" ] && [ -s "$loop" ]; then
        dir=${loop%/*}
        NATIVE_INPUTS=("$dir/Entry.cs" -r "$dir/$name.Numeric.dll" --ldflags "$loop" "${LIB_REFS[@]}" -r "$core")
    fi
}

# ZERO_PREINIT_LOG=<file>: native samples are built with bflat --verbose, where
# ILC says which static constructors it couldn't run while compiling; the ones
# of lib/ and zerocore are appended to the file, after the sample's name, for
# scripts/preinit-check/check.sh. bflat's other output is shown as usual.
preinit_log() {
    local name=$1 line
    while IFS= read -r line; do
        case "$line" in
            "ILC: Could not preinitialize '[S.P.CoreLib]"* | "ILC: Could not preinitialize '[BflatLib]"*)
                echo "$name: ${line#ILC: }" >> "$ZERO_PREINIT_LOG" ;;
            "ILC: "*) ;;
            *) echo "$line" ;;
        esac
    done
}

# As in the SDK, only explain an actual ILC layout failure. A declaration
# used exclusively on .NET must not stop a native build.
report_layouts() {
    local list="bin/gen/layouts/$1/unsupported.txt"
    if [ -s "$list" ] && grep -q ThrowTypeLoadException "$2"; then
        # NativeAOT-LLVM already supports CStruct (kind 0).
        awk -v compiler="$3" 'compiler != "bitcode" || $1 != 0 { sub(/^[^ ]+ /, ""); print }' "$list" >&2
    fi
}

compile_sample() {
    local name=$1 dir="bin/gen/layouts/$1"
    shift
    if [ ! -s "$dir/unsupported.txt" ]; then
        "$BFLAT_DIR/bflat" build "$@"
    elif "$BFLAT_DIR/bflat" build "$@" 2>&1 | tee "$dir/bflat.log"; then
        return 0
    else
        report_layouts "$name" "$dir/bflat.log" bflat
        return 1
    fi
}

# On a Mac bflat runs in Docker, while dotnet and Clang run on the
# host. Keep the candidate IL and the optimized files under bin/.
build_loop_il() {
    local rid=$1 name dir os=LINUX core=$CORE
    shift
    check_bflat
    build_core "$CORE"
    if [[ "$rid" == win-* ]]; then
        os=WINDOWS
        core=$LLP64_CORE
        build_core "$core" -d LLP64
    fi
    build_lib
    for name in "$@"; do
        dir="bin/$rid/loops/$name"
        mkdir -p "$dir"
        # shellcheck disable=SC2046
        "$BFLAT_DIR/bflat" build-il $(sample_sources "$name") "${LIB_REFS[@]}" $(sample_refs "$name") \
            -r "$core" --stdlib:none "${CSHARP_FLAGS[@]}" -O -d "$os" -d "$(echo "${rid#*-}" | tr a-z A-Z)" \
            -d ZERO_NATIVE_LOOPS -o "$dir/$name.Numeric.dll"
    done
}

prepare_native_loops() {
    local rid=$1 clang=$2 obj=loop.o
    shift 2
    if [[ "$rid" == win-* ]]; then obj=loop.obj; fi
    local name dir root="bin/$rid/loops" candidates=() sources=()
    for name in "$@"; do
        if [ -f "$root/$name/optimized/$obj" ]; then rm -f "$root/$name/optimized/$obj"; fi
    done
    if [ -n "${BFLAT_EXTRA_FLAGS:-}" ] || [ ! -f bin/tools/zero-bitcode/zero-bitcode.dll ] ||
            ! command -v "$clang" >/dev/null; then return; fi
    for name in "$@"; do
        # shellcheck disable=SC2207
        sources=($(sample_sources "$name"))
        if grep -qF Sqrt "${sources[@]}" && grep -qw struct "${sources[@]}" && grep -qw double "${sources[@]}"; then
            candidates+=("$name")
        fi
    done
    if [ "${#candidates[@]}" -eq 0 ]; then return; fi
    run loop-il "$rid" "${candidates[@]}"
    for name in "${candidates[@]}"; do
        dir="$root/$name"
        zero_bitcode native-loops "$rid" "$dir/$name.Numeric.dll" "$dir/optimized" "$clang"
    done
}

build_native() {
    local name
    check_bflat
    build_core "$CORE"
    build_core_native
    build_sample_lib
    for name in "$@"; do
        echo "[bflat] $name -> bin/$name"
        native_inputs "$name" "$CORE" LINUX "$BFLAT_ARCH" "bin/linux-$BFLAT_ARCH/loops/$name/optimized/loop.o"
        if [ -n "${ZERO_PREINIT_LOG:-}" ]; then
            # shellcheck disable=SC2046
            compile_sample "$name" "${NATIVE_INPUTS[@]}" $(sample_refs "$name") --stdlib:none "${CSHARP_FLAGS[@]}" \
                "${NATIVE_FLAGS[@]}" --arch "$BFLAT_ARCH" $(bflat_flags "$name") "${LINK_FLAGS[@]}" $(unwind_flags "$name") \
                $(link_map "bin/$name") -o "bin/$name" --verbose 2>&1 | preinit_log "$name"
        else
            # shellcheck disable=SC2046
            compile_sample "$name" "${NATIVE_INPUTS[@]}" $(sample_refs "$name") --stdlib:none "${CSHARP_FLAGS[@]}" \
                "${NATIVE_FLAGS[@]}" --arch "$BFLAT_ARCH" $(bflat_flags "$name") "${LINK_FLAGS[@]}" $(unwind_flags "$name") \
                $(link_map "bin/$name") -o "bin/$name"
        fi
        if [ -z "${KEEP_SYMBOLS:-}" ]; then trim_elf "bin/$name"; fi
    done
}

# zerocore's WebAssembly build differs in how it finds static fields (-d WASM).
WASM_CORE=bin/wasm/System.Private.CoreLib.dll

check_wasm() {
    if [ ! -x "$WASM_ILC" ] || [ ! -x "$WASI_SDK/bin/clang" ]; then
        echo "Error: no WebAssembly toolchain in $WASM_TOOLS. Run ./setup.sh --wasm" >&2
        exit 1
    fi
}

# Source -> IL (bflat, as for the native build) -> LLVM bitcode (NativeAOT-LLVM).
# $1: sample; $2: directory for the output; $3: zerocore's WebAssembly build;
# $4: how to optimize (default -O; --Os favors size over speed); the rest:
# more ILC flags.
# Leaves $name.N.bc (bitcode: the code) and two WASM object files that need no
# compiling: $name.bc (the program's data) and $name.external.o.
compile_bitcode() {
    local name=$1 obj=$2 core=$3 optimize=${4:--O}
    shift $(($# < 4 ? $# : 4))
    rm -rf "$obj"
    mkdir -p "$obj"

    # These targets run no [ModuleInitializer] (zerocore/Runtime/Startup.cs):
    # leave out the names and delegates that generated ones register.
    local defines=()
    case "$core" in "${C64_CORE:-}" | "${CX16_CORE:-}" | "${ARM_CORE:-}") defines=(-d NO_MODULE_INITIALIZERS) ;; esac
    # BITCODE_SOURCES: a program's files instead of the sample's.
    local sources=() input=$obj/$name.dll
    local LIB_REFS=("${LIB_REFS[@]}")
    # shellcheck disable=SC2207
    sources=(${BITCODE_SOURCES:-$(sample_sources "$name")})
    if [ -z "${BITCODE_SOURCES:-}" ] && needs_handlers "$name" "${sources[@]}" -- "${defines[@]}"; then
        handler_refs "$core" "$name"
        mkdir -p "$obj/input"
        input=$obj/input/$name.dll
    fi
    # Web page references belong only to this program, never the shared
    # set of rewritten libraries.
    local extra=()
    if [ "$core" = "$WASM_CORE" ]; then
        # shellcheck disable=SC2207
        extra=($(sample_refs "$name"))
    fi
    "$BFLAT_DIR/bflat" build-il "${sources[@]}" "${LIB_REFS[@]}" "${extra[@]}" -r "$CORE" -O --stdlib:none "${CSHARP_FLAGS[@]}" "${defines[@]}" -o "$input"
    if [ "$input" != "$obj/$name.dll" ]; then
        rewrite_handlers "$input" "$obj/$name.dll" "${extra[@]}"
        core=$HANDLER_CORE
        LIB_REFS=("${HANDLER_REFS[@]}")
    fi
    LIB_REFS+=("${extra[@]}")

    compile_il_bitcode "$name" "$obj" "$core" "$optimize" "$@"
}

# Both bflat and fsc produce an entry assembly for NativeAOT-LLVM.
compile_il_bitcode() {
    local name=$1 obj=$2 core=$3 optimize=$4
    shift 4
    # NativeAOT-LLVM compiles copies in which the objects that C# keeps in
    # hidden static fields stay out of arenas (CompilerCaches.cs). bflat does
    # that itself for native programs.
    local item assemblies=() refs=()
    for item in "${LIB_REFS[@]}"; do
        [ "$item" = -r ] || assemblies+=("$item")
    done
    zero_bitcode compiler-caches "$core" "$obj/assemblies" "$obj/$name.dll" "$core" "${assemblies[@]}"
    for item in "${assemblies[@]}"; do
        refs+=(-r "$obj/assemblies/$(basename "$item")")
    done

    # --directpinvoke binds [DllImport("libc")] and ("libm.so.6") at link time,
    # to the target's C library.
    local ilc=("$WASM_ILC" "$obj/assemblies/$name.dll" "${refs[@]}" -r "$obj/assemblies/$(basename "$core")" --reflectiondata:none \
            --generateunmanagedentrypoints:System.Private.CoreLib \
            --targetos:wasi --targetarch:wasm "$optimize" --wasm-global-base:1024 \
            --codegenopt:Target=wasm32-unknown-wasip2 --codegenopt:LlvmExceptionHandlingModel=emulated \
            --directpinvoke:libc --directpinvoke:libm.so.6 "$@" -o:"$obj/$name.bc")
    if ! "${ilc[@]}" > "$obj/ilc.log" 2>&1; then
        cat "$obj/ilc.log" >&2
        # #683: the parallel scanner can crash during its first walk of
        # a module. Retry only this signature, once, keeping both logs.
        if grep -Fq 'System.NullReferenceException' "$obj/ilc.log" &&
           grep -Fq 'LazyGenericsSupport.GraphBuilder.WalkMethod' "$obj/ilc.log" &&
           grep -Fq 'ILScanner.CompileMultiThreaded' "$obj/ilc.log"; then
            echo "ILC scanner crashed compiling $name. Retrying on one thread." >&2
            mv "$obj/ilc.log" "$obj/ilc-parallel.log"
            if "${ilc[@]}" --parallelism:1 > "$obj/ilc.log" 2>&1; then
                return 0
            fi
            cat "$obj/ilc.log" >&2
        fi
        report_layouts "$name" "$obj/ilc.log" bitcode
        exit 1
    fi
}

# Bitcode (against zerocore's WebAssembly build) -> WASM objects (clang) -> one
# module, linked with wasm/runtime.c and wasm/catch.s (zerocore's native half),
# wasm/simd.c (SIMD kernels for TensorPrimitives and lib/Kernels.cs) and
# WASI's C library.
build_wasm_ir() {
    local name obj bc
    check_bflat
    check_wasm
    build_core "$CORE"
    # WASM_SIMD: only this build has wasm/simd.c linked in, so only here does
    # zerocore's PackedSimd.IsSupported say true (DOS, C64 and ARM build
    # zerocore with -d WASM too).
    build_sample_lib "$WASM_CORE" -d WASM -d WASI -d WASM_SIMD
    # simd128 is in every WebAssembly engine since 2021 (Chrome 91, Firefox 89,
    # Safari 16.4, wasmtime, Node 16.4).
    "$WASI_SDK/bin/clang" -target wasm32-wasip1 -O2 -msimd128 -Wall -Wextra -c wasm/simd.c -o bin/wasm/simd.o
    "$WASI_SDK/bin/clang" -target wasm32-wasip1 -mexception-handling -c wasm/catch.s -o bin/wasm/catch.o
    for name in "$@"; do
        echo "[wasm]  $name -> bin/wasm/$name.wasm"
        obj=bin/wasm/obj/$name
        # A module for a web page (web/zero-dom.js): its [UnmanagedCallersOnly]
        # methods are compiled and exported for the page to call (ILC writes
        # their names to exports.txt), and it is a WASI reactor
        # (web/reactor.c), which stays loaded after Main returns.
        local entries=()
        if [[ "$WEB_SAMPLES" == *" $name "* ]] || [ -d "web/$name" ]; then
            entries=("--generateunmanagedentrypoints:$name" "--exportsfile:$obj/exports.txt" --export-unmanaged-entrypoints)
        fi
        compile_bitcode "$name" "$obj" "$WASM_CORE" -O "${entries[@]}"
        if LC_ALL=C grep -qaF llvm.sqrt.f64 "$obj/$name".*.bc; then
            for bc in "$obj/$name".*.bc; do
                if LC_ALL=C grep -qaE 'llvm[.]sqrt[.]f64|RhpNewArrayFastAlign8' "$bc"; then
                    "$WASI_SDK/bin/clang" "$bc" -target wasm32-unknown-wasip2 -S -emit-llvm -o "$bc.loops.ll"
                fi
            done
        fi
    done
}

# Run fsc on the host once wasm-ir has built zerocore. Like the SDK's page
# build, give ILC the F# entry assembly itself so it sees the render export.
build_beacon_fsharp() {
    local obj=bin/wasm/obj/BeaconFS sdk=${ZERO_FSHARP_SDK:-}
    if [ -z "$sdk" ]; then
        sdk=$(dotnet --list-sdks | awk '{v=$1; d=$2} END {gsub(/[][]/, "", d); print d "/" v}')
    fi
    rm -rf "$obj"
    mkdir -p "$obj"
    cp "$LIB" "$obj/"
    ZERO_FSHARP_SDK="$sdk" fsharp/build-core.sh "$CORE" "$obj/BflatLib.dll" "$obj/ref"
    dotnet "$sdk/FSharp/fsc.dll" --nologo --noframework --targetprofile:netcore \
        --reflectionfree --optimize+ --deterministic+ --nowarn:75,202 \
        --metadataversion:v4.0.30319 --target:exe -r:"$obj/ref/System.Runtime.dll" \
        -r:"$obj/ref/System.Runtime.Extensions.dll" -r:"$obj/ref/FSharp.Core.dll" \
        --out:"$obj/BeaconFS.dll" web/Beacon/Beacon.fs
}

# Beacon has one export, no Main startup, managed data or WASI imports.
# Omit ILC's data and import objects so a dependency fails at link time.
link_beacon() {
    local name=$1 page=$2 ext=$3 obj=bin/wasm/obj/$1
    if [ "$ext" = fs ]; then
        local LIB_REFS=(-r "$obj/ref/FSharp.Core.dll" -r "$obj/ref/System.Runtime.Extensions.dll")
        compile_il_bitcode "$name" "$obj" "$WASM_CORE" -O \
            "--generateunmanagedentrypoints:$name" "--exportsfile:$obj/exports.txt" --export-unmanaged-entrypoints
    fi
    "$WASI_SDK/bin/clang" -target wasm32-wasip1 -Wno-override-module -Oz -flto \
        "$obj/$name".*.bc wasm/runtime.c -nostdlib -Wl,--no-entry,--export=render \
        -Wl,--strip-all,--compress-relocations,--fatal-warnings -o "bin/wasm/$name.wasm"
    mkdir -p "$page"
    cp "bin/wasm/$name.wasm" "$page/Beacon.wasm"
    cp web/Beacon/wwwroot/game.js "$page/"
    LC_ALL=C awk -v ext="$ext" -v wasm="$(wc -c < "$page/Beacon.wasm")" \
        -v js="$(wc -c < "$page/game.js")" -f web/Beacon/sizes.awk \
        web/Beacon/wwwroot/index.html > "$page/index.html"
}

build_wasm_link() {
    local name obj bc
    for name in "$@"; do
        obj=bin/wasm/obj/$name
        if [ "$name" = Beacon ]; then
            link_beacon Beacon bin/wasm/Beacon cs
            link_beacon BeaconFS bin/wasm/Beacon/fsharp fs
            continue
        fi
        local web=()
        # Standalone canvases supply their own entry points. Link only reachable
        # code and fail if the renderer needs WASI or managed startup data.
        if [ -f "web/$name/canvas" ]; then
            local page=bin/wasm/$name
            "$WASI_SDK/bin/clang" -target wasm32-wasip1 -Wno-override-module -Oz -flto \
                "$obj/$name".*.bc wasm/runtime.c -DZERO_CANVAS -nostdlib \
                -Wl,--no-entry,--no-stack-first,--global-base=$((1024 + 1024 * 1024)) \
                -Wl,--export=render,--export=width,--export=height,--export=documentBytes,--export=stateBytes \
                -Wl,--strip-all,--compress-relocations,--fatal-warnings -o "bin/wasm/$name.wasm"
            # As for DOM pages below, discard assets from earlier builds.
            rm -rf "$page"
            mkdir -p "$page"
            cp -R "web/$name/wwwroot/." "$page/"
            cp "bin/wasm/$name.wasm" web/zero-canvas.js "$page/"
            if grep -qx storage "web/$name/canvas"; then
                cp web/zero-storage.js "$page/"
            fi
            continue
        fi
        # The entry points the page calls, as ILC compiled them from the
        # [UnmanagedCallersOnly(EntryPoint = ...)] attributes: one name a line.
        if [ -f "$obj/exports.txt" ]; then
            web=(-mexec-model=reactor web/reactor.c)
            local export
            while read -r export; do
                [ -n "$export" ] && web+=("-Wl,--export=$export")
            done < "$obj/exports.txt"
        fi

        # A larger unroll budget than -O2's 150: the null check on every ref
        # into an array (#407) makes a loop look bigger than it is, so a loop
        # over an [InlineArray(5)] stayed a loop. Unrolled, n-body in wasmtime
        # runs 1.91 s instead of 2.40 s (Rust: 1.75 s), and the samples grow
        # 2% in all (2000: 1.86 s, 4.6%; -O3's 300 changes nothing). Only
        # here: the other bitcode targets favor size.
        for bc in "$obj/$name".*.bc; do
            if [ -f "$bc.simd.ll" ]; then
                local flags=(-target wasm32-unknown-wasip2 -O3 -msimd128 -ffp-contract=off
                    -mllvm -combiner-global-alias-analysis=false -mllvm -disable-lsr
                    -mllvm -unroll-threshold=2000)
                "$WASI_SDK/bin/clang" "${flags[@]}" -fno-slp-vectorize -fno-vectorize -emit-llvm -c \
                    "$bc.simd.ll" -o "$bc.unrolled"
                "$WASI_SDK/bin/clang" "${flags[@]}" -x ir "$bc.unrolled" -c -o "${bc%.bc}.o"
                continue
            fi
            "$WASI_SDK/bin/clang" "$bc" -c -o "${bc%.bc}.o" -target wasm32-unknown-wasip2 -O2 \
                -mllvm -combiner-global-alias-analysis=false -mllvm -disable-lsr \
                -mllvm -unroll-threshold=500
        done
        cp "$obj/$name.bc" "$obj/$name.data.o"

        # wasip1, not wasip2: a WASI 0.2 exit only says success or failure, and the
        # samples report failures in their exit code. --no-stack-first: WASI SDK 34
        # puts the stack first by default, which clashes with the 1 KB global base.
        # --fatal-warnings: if wasm/runtime.c's signature for a function no longer
        # matches what NativeAOT-LLVM's code calls, wasm-ld only warns and links a
        # trap; this makes it a build error instead.
        "$WASI_SDK/bin/clang" -target wasm32-wasip1 -Os "$obj"/*.o bin/wasm/simd.o bin/wasm/catch.o wasm/runtime.c "${web[@]}" -lm -o "bin/wasm/$name.wasm" \
            -Wl,--no-stack-first -Wl,--global-base=1024 -Wl,-z,stack-size=1048576 \
            -Wl,--strip-all -Wl,--gc-sections -Wl,--fatal-warnings
        # A page with a folder of its own and a page in it (web/<Name>/wwwroot/):
        # the module, web/zero-dom.js and the page together in
        # bin/wasm/<Name>/, as the SDK's build leaves them, ready to serve.
        if [ -d "web/$name/wwwroot" ]; then
            local page=bin/wasm/$name
            rm -rf "$page"
            mkdir -p "$page"
            cp "bin/wasm/$name.wasm" web/zero-dom.js "$page/"
            cp -R "web/$name/wwwroot/." "$page/"
            # A prerender (web/<Name>/prerender/): a native program, built
            # for this machine and run, that writes the page with its first
            # state already in it.
            if [ -d "web/$name/prerender" ]; then
                build_native "${name}Prerender"
                "bin/${name}Prerender" "web/$name/wwwroot" "$page"
            fi
        fi
    done
}

# ---- DOS ---------------------------------------------------------------------
#
# The same bitcode as for WebAssembly, compiled for a 386 instead. Three steps,
# because on macOS the first and last run in the build container (bflat,
# NativeAOT-LLVM and bflat's linker are Linux programs) and the middle one on
# the Mac (its clang has the x86 target; the WASI SDK's doesn't):
#
#   build_dos_bitcode   C# -> bitcode, against zerocore's single-threaded
#                       32-bit build (the WebAssembly one)
#   build_dos_objects   bitcode -> 386 object files; the program's data, which
#                       NativeAOT-LLVM writes as a WebAssembly object file, is
#                       rewritten as assembly by zero-bitcode (wasm2i386)
#   build_dos_link      -> a 32-bit Windows console program, which the HX DOS
#                       extender runs under DOS, with dos/runtime.c as its C
#                       library and zerocore's native half

# zero-bitcode (sdk/ZeroCSharp.Bitcode): turns NativeAOT-LLVM's output into
# sources for DOS and the C64 and names crash traces. A .NET program; it runs
# on the host, not in the build container.
build_bitcode_tool() {
    if ! command -v dotnet >/dev/null 2>&1; then
        echo "Error: the .NET SDK (10 or newer) is needed to build zero-bitcode, the tool in sdk/ZeroCSharp.Bitcode" >&2
        exit 1
    fi
    mkdir -p bin/tools
    if ! dotnet build sdk/ZeroCSharp.Bitcode -c Release -o bin/tools/zero-bitcode -v q -nologo > bin/tools/zero-bitcode.log 2>&1; then
        cat bin/tools/zero-bitcode.log >&2
        exit 1
    fi
}

build_trace_tool() {
    if ! command -v dotnet >/dev/null 2>&1 || ! (build_bitcode_tool); then
        rm -rf bin/tools/zero-bitcode
        echo "Warning: crash traces will not be named without zero-bitcode." >&2
    fi
}

zero_bitcode() {
    dotnet bin/tools/zero-bitcode/zero-bitcode.dll "$@"
}

# The source generators of the SDK (sdk/ZeroCSharp.Json, for [JsonSerializable]
# contexts; sdk/ZeroCSharp.Xml, for `new XmlSerializer(typeof(T))`;
# sdk/ZeroCSharp.Shapes, for [Shape(typeof(T))]), which
# bflat can't run: zero-generate (sdk/ZeroCSharp.Generate) runs them on the
# host before the build, over every sample, and writes what they generate to
# bin/gen/<sample>.g.cs (sample_sources). It needs the .NET SDK. Without it,
# only the samples that surely need a generator can't be built: no text match
# finds them all (an enum can print its name without being named).
needs_generators() {
    grep -Eq '\[JsonSerializable|new XmlSerializer\(|\[Shape\(|Enum\.|Delegate\.|event[[:space:]]|enum[[:space:]]' "$1" ||
        { grep -Eq 'Action|Func<|delegate ' "$1" && grep -Eq '[+-]=' "$1"; }
}

needs_layouts() {
    # The samples declare their own static interface methods. Only
    # zero-layouts can tell which calls need a scanner root (#480).
    grep -Eq 'ExtendedLayout|SizeOf|OffsetOf|static[[:space:]]+(abstract|virtual)|(abstract|virtual)[[:space:]]+static' "$1"
}

# bflat build defines the target OS and architecture. build-il, used
# for bitcode, defines only BFLAT. Bind the same #if branches as bflat.
layout_defines() {
    local os arch=$BFLAT_ARCH
    echo "-d BFLAT"
    case "$TARGET" in
        native|cuda)   os=LINUX ;;
        win|win-arm64) os=WINDOWS; arch=$WIN_ARCH ;;
        mac|ios)       os=MACOS; arch=arm64 ;;
        android)       os=LINUX; arch=arm64 ;;
        uefi)          os=UEFI ;;
        *)             return 0 ;;
    esac
    printf -- '-d %s\n' "$os" "$(echo "$arch" | tr a-z A-Z)"
}

# Run before entering the build container, as for the source generators.
generate_layouts() {
    local name dir built= flag last=
    for name in "$@"; do
        if [ ! -f "samples/$name.cs" ] || ! needs_layouts "samples/$name.cs"; then continue; fi
        if [ -z "$built" ]; then
            dotnet build sdk/ZeroCSharp.Layouts -c Release -o bin/tools/zero-layouts -v q -nologo
            built=1
        fi
        dir=bin/gen/layouts/$name
        mkdir -p "$dir"
        {
            echo "samples/$name.cs"
            layout_defines
            for flag in "${CSHARP_FLAGS[@]}"; do
                if [ "$last" = -d ]; then echo "-d $flag"; fi
                last=$flag
            done
            find zerocore -name '*.cs' | sed 's/^/-s /'
            printf -- '-s %s\n' lib/*.cs
        } > "$dir/inputs.txt"
        dotnet bin/tools/zero-layouts/zero-layouts.dll "$dir" "$dir/inputs.txt" || exit 1
    done
}

generate_sources() {
    generate_layouts "$@"
    local wanted=() name web=
    for name in "$@"; do
        if [ -f "samples/$name.cs" ]; then wanted+=("samples/$name.cs"); fi
        if [ -d "web/$name" ]; then web=1; fi
    done
    # A web-only build can still need zero-generate --has-try.
    [ ${#wanted[@]} -gt 0 ] || [ -n "$web" ] || return 0
    if ! command -v dotnet >/dev/null 2>&1; then
        for name in "${wanted[@]}"; do
            if needs_generators "$name"; then
                echo "Error: the .NET SDK (10 or newer) is needed to run the source generators of $name (sdk/ZeroCSharp.Generate)" >&2
                exit 1
            fi
        done
        return 0
    fi
    mkdir -p bin/tools
    if ! dotnet build sdk/ZeroCSharp.Generate -c Release -o bin/tools/zero-generate -v q -nologo > bin/tools/zero-generate.log 2>&1; then
        cat bin/tools/zero-generate.log >&2
        exit 1
    fi
    [ ${#wanted[@]} -gt 0 ] || return 0
    dotnet bin/tools/zero-generate/zero-generate.dll bin/gen "${wanted[@]}" -- $(find zerocore -name '*.cs' | sort) lib/*.cs || exit 1
}

DOS_CORE=bin/dos/System.Private.CoreLib.dll
# Windows object files (COFF), C calling convention, nothing newer than a 386.
DOS_TARGET=(-target i386-pc-windows-gnu -march=i386)

check_dos_ilc() {
    if [ ! -x "$WASM_ILC" ]; then
        echo "Error: no NativeAOT-LLVM in $WASM_TOOLS. Run ./setup.sh --dos" >&2
        exit 1
    fi
}

build_dos_bitcode() {
    local name
    check_bflat
    check_dos_ilc
    build_core "$CORE"
    build_sample_lib "$DOS_CORE" -d WASM
    for name in "$@"; do
        echo "[dos]   $name -> bitcode"
        compile_bitcode "$name" "bin/dos/obj/$name" "$DOS_CORE"
    done
}

# $1: clang; the rest: samples.
build_dos_objects() {
    local clang=$1 name obj out source bc
    shift
    "$clang" "${DOS_TARGET[@]}" -O2 -ffreestanding -fno-builtin -Wall -Wextra ${NATIVE_STACK_CHECK[@]+"${NATIVE_STACK_CHECK[@]}"} -c dos/runtime.c -o bin/dos/obj/runtime.o
    for name in "$@"; do
        echo "[dos]   $name -> 386 code"
        obj=bin/dos/obj/$name
        out=$obj/i386
        mkdir -p "$out"

        zero_bitcode wasm2i386 "$obj/$name.bc" "$out/data"
        if [ -f "$obj/$name.external.o" ]; then
            zero_bitcode wasm2i386 "$obj/$name.external.o" "$out/external"
        fi
        for source in "$out"/*.s; do
            "$clang" "${DOS_TARGET[@]}" -c "$source" -o "$source.o"
        done
        for source in "$out"/*.c; do
            [ -f "$source" ] || continue
            "$clang" "${DOS_TARGET[@]}" -O2 -ffreestanding -c "$source" -o "$source.o"
        done

        for bc in "$obj/$name".*.bc; do
            source=$out/$(basename "${bc%.bc}")
            # The flag compiled code checks after every call (RhpExceptionThrown)
            # is declared thread-local. These programs have one thread, and
            # Windows-style thread-local storage costs three more memory reads
            # per check, so make it an ordinary variable: bitcode -> text ->
            # edit -> object file.
            "$clang" "${DOS_TARGET[@]}" -Wno-override-module -S -emit-llvm "$bc" -o "$source.bc.ll"
            sed -E 's/^(@[A-Za-z0-9_.$]+ = external) thread_local /\1 /' "$source.bc.ll" |
                awk -f dos/round-float.awk > "$source.ll"
            rm "$source.bc.ll"
            # As a word: a string constant's symbol can contain it ("thread-local").
            if grep -qw thread_local "$source.ll"; then
                echo "Error: thread-local variables left in $source.ll" >&2
                exit 1
            fi
            "$clang" "${DOS_TARGET[@]}" -O2 -c "$source.ll" -o "$source.o"
        done
    done
}

build_dos_link() {
    local name
    check_bflat
    for name in "$@"; do
        echo "[dos]   $name -> bin/dos/$name.exe"
        # /safeseh:no: no table of Windows exception handlers; there are none.
        "$BFLAT_DIR/bin/lld" -flavor link /nologo "/out:bin/dos/$name.exe" /subsystem:console \
            /entry:start /nodefaultlib /safeseh:no /stack:262144 /opt:ref \
            bin/dos/obj/runtime.o "bin/dos/obj/$name/i386"/*.o "$BFLAT_DIR/lib/windows/x86/kernel32.lib"
    done
}

# "Runs on a 386" is easy to break without noticing: one atomic operation or
# byte swap and the compiler emits a 486 instruction, and most emulators run it
# anyway. So disassemble each program and refuse anything newer than a 386 and
# its 387 coprocessor. $1: llvm-objdump; the rest: samples.
NEWER_THAN_386='^(cmov|fcmov|fu?comip? |fisttp|bswap|cmpxchg|xadd|cpuid|rdtsc|rdmsr|wrmsr|rdpmc|invd|wbinvd|invlpg|sysenter|sysexit|ud2|prefetch|cvt|nopw|nopl|[lms]fence|pause|emms|fxsave|fxrstor|popcnt|lzcnt|tzcnt|movbe|<unknown>)|xmm|ymm|%mm[0-7]'

# LLVM writes a count of trailing zeros as `rep bsf` (which disassembles as
# tzcnt) whenever it doesn't optimize for size: on a 386 that's `nop; bsf`,
# in place (sdk/ZeroCSharp.Bitcode/DosBsf.cs says why). $1: llvm-objdump; the
# rest: samples.
plain_bsf() {
    local objdump=$1 name addresses
    shift
    for name in "$@"; do
        addresses=$("$objdump" -d --no-show-raw-insn "bin/dos/$name.exe" | awk '$2 ~ /^tzcnt[lw]?$/ { print $1 }')
        [ -z "$addresses" ] || zero_bitcode dos-bsf "bin/dos/$name.exe" $addresses
    done
}

check_386() {
    local objdump=$1 name bad
    shift
    for name in "$@"; do
        bad=$("$objdump" -d --no-show-raw-insn "bin/dos/$name.exe" \
            | awk '/^ *[0-9a-f]+:/ { print $2, $3, $4 }' | grep -E "$NEWER_THAN_386" | sort | uniq -c || true)
        if [ -n "$bad" ]; then
            echo "Error: bin/dos/$name.exe has instructions a 386 can't run:" >&2
            echo "$bad" >&2
            exit 1
        fi
    done
}

# ---- Commodore 64 ------------------------------------------------------------
#
# The same bitcode again, for a processor with 16-bit addresses. Two steps:
# on macOS the first runs in the build container and the second on the Mac,
# where llvm-mos is.
#
#   build_c64_bitcode   C# -> bitcode, against zerocore's single-threaded
#                       32-bit build (the WebAssembly one)
#   build_c64_programs  bitcode -> .prg: zero-bitcode's ll2mos rewrites the
#                       code for 2-byte pointers, its wasm2mos the data, and
#                       llvm-mos compiles and links both with c64/runtime.c
#                       (zerocore's native half) and its C library

C64_CORE=bin/c64/System.Private.CoreLib.dll

check_c64() {
    if [ ! -x "$LLVM_MOS/bin/mos-c64-clang" ]; then
        echo "Error: no llvm-mos in $C64_TOOLS. Run ./setup.sh --c64" >&2
        exit 1
    fi
}

build_c64_bitcode() {
    local name
    check_bflat
    check_dos_ilc
    build_core "$CORE"
    build_sample_lib "$C64_CORE" -d WASM -d C64 -d MOS6502
    for name in "$@"; do
        echo "[c64]   $name -> bitcode"
        # --Os: for size, not speed. The compiler then keeps one copy of each
        # loop (for speed it makes a second one without bounds checks).
        compile_bitcode "$name" "bin/c64/obj/$name" "$C64_CORE" --Os $(native_ilc_flags 6502 "$name")
    done
}

# The shadow stack each C64 program gets (C# keeps object references on it).
# 2048 bytes by default; a program that needs the memory for its heap or its
# soft stack, and uses little of this, gets less. ZERO_STACK_CHECK=2 says how
# much each one uses.
c64_shadow_stack() {
    case "$1" in
        SmallDoubles) echo 512 ;; # uses 96; its soft stack needs the room
        SmallScratch | SmallFormats | SmallConsoleError | SmallCatches) echo 512 ;; # use 112, 164, 172, 200; their heaps need the room
        SmallFormatScope) echo 512 ;; # uses 108; its fibers need the room
        SmallOrdering) echo 2048 ;; # uses 1420, also with ZERO_STACK_CHECK: Main's queries each keep their own room (1284 bytes)
        *) if [ -n "${ZERO_STACK_CHECK:-}" ]; then echo 1024; else echo 2048; fi ;;
    esac
}

# tests/c64-must-not-build/*.cs: C64 programs zero-bitcode must refuse, each
# with a piece of the message it must give on its first line (// expect:
# ...). The bitcode is made in the build container, the link (which refuses)
# on the host.
build_c64_must_not_build_bitcode() {
    local file name
    check_bflat
    check_dos_ilc
    build_core "$CORE"
    build_core "$C64_CORE" -d WASM -d C64
    build_lib
    for file in tests/c64-must-not-build/*.cs; do
        name=$(basename "$file" .cs)
        BITCODE_SOURCES=$file compile_bitcode "$name" "bin/c64/must-not-build/$name" "$C64_CORE" --Os
    done
}

check_c64_must_not_build() {
    local file name expected out failures=0
    for file in tests/c64-must-not-build/*.cs; do
        name=$(basename "$file" .cs)
        expected=$(sed -n '1s|^// expect: ||p' "$file")
        if out=$(zero_bitcode c64-link "bin/c64/must-not-build/$name" "$name" c64/runtime.c "bin/c64/must-not-build/$name.prg" \
                --llvm-mos "$LLVM_MOS" --libm efi/libm 2>&1); then
            echo "FAIL c64-must-not-build $name: it built"
            failures=$((failures + 1))
        elif [ -z "$expected" ] || [[ "$out" != *"$expected"* ]]; then
            echo "FAIL c64-must-not-build $name: not refused with \"${expected:-(no // expect: line)}\""
            echo "$out" | tail -2 | sed 's/^/       /'
            failures=$((failures + 1))
        else
            echo "ok   c64-must-not-build $name"
        fi
    done
    return "$failures"
}

build_c64_programs() {
    local name source
    local -a sources files
    for name in "$@"; do
        echo "[c64]   $name -> bin/c64/$name.prg"
        # zero-bitcode (sdk/ZeroCSharp.Bitcode/C64.cs): the bitcode, rewritten
        # for the 6502 (ll2mos, wasm2mos) and linked by llvm-mos with
        # c64/runtime.c, retrying a method that runs out of the 6502's
        # registers on its own. The linker also leaves bin/c64/$name.prg.elf,
        # with the symbols: c64/run.sh looks an address up in it.
        # --source: the sample's own 6502 files, compiled with the rest.
        sources=()
        files=()
        while IFS= read -r source; do files+=("$source"); done < <(native_sources 6502 "$name")
        for source in ${files[@]+"${files[@]}"}; do
            sources+=(--source "$source")
        done
        zero_bitcode c64-link "bin/c64/obj/$name" "$name" c64/runtime.c "bin/c64/$name.prg" --llvm-mos "$LLVM_MOS" --libm efi/libm \
            --shadow-stack "$(c64_shadow_stack "$name")" ${C64_STACK_CHECK[@]+"${C64_STACK_CHECK[@]}"} \
            ${C64_HEAP_MARGIN[@]+"${C64_HEAP_MARGIN[@]}"} ${sources[@]+"${sources[@]}"}
        check_native_linked "$LLVM_MOS/bin/llvm-nm" "bin/c64/$name.prg.elf" ${files[@]+"${files[@]}"}
    done
}

# ---- Commander X16 -----------------------------------------------------------
#
# The Commodore 64's pipeline with another config for llvm-mos (mos-cx16.cfg)
# and another runtime (cx16/runtime.c); the bitcode is the same.

CX16_CORE=bin/cx16/System.Private.CoreLib.dll

check_cx16() {
    if [ ! -x "$LLVM_MOS/bin/mos-cx16-clang" ]; then
        echo "Error: no llvm-mos in $C64_TOOLS. Run ./setup.sh --cx16" >&2
        exit 1
    fi
}

build_cx16_bitcode() {
    local name
    check_bflat
    check_dos_ilc
    build_core "$CORE"
    # No [ModuleInitializer] support, as on the C64 (zerocore/Runtime/Startup.cs).
    build_sample_lib "$CX16_CORE" -d WASM -d MOS6502 -d NO_MODULE_INITIALIZERS
    for name in "$@"; do
        echo "[cx16]  $name -> bitcode"
        compile_bitcode "$name" "bin/cx16/obj/$name" "$CX16_CORE" --Os $(native_ilc_flags 6502 "$name")
    done
}

build_cx16_programs() {
    local name source
    local -a sources files
    for name in "$@"; do
        echo "[cx16]  $name -> bin/cx16/$name.prg"
        # SmallArena keeps an arena of 4 KB while it tries arenas with limits: it wants
        # more heap than the build leaves by itself (ZERO_CX16_HEAP, sdk/ZeroCSharp.Bitcode/X16.cs).
        local heap=
        [ "$name" = SmallArena ] && heap=8192
        sources=()
        files=()
        while IFS= read -r source; do files+=("$source"); done < <(native_sources 6502 "$name")
        for source in ${files[@]+"${files[@]}"}; do
            sources+=(--source "$source")
        done
        ZERO_CX16_HEAP=${ZERO_CX16_HEAP:-$heap} zero_bitcode cx16-link "bin/cx16/obj/$name" "$name" cx16/runtime.c "bin/cx16/$name.prg" --llvm-mos "$LLVM_MOS" \
            ${sources[@]+"${sources[@]}"}
        check_native_linked "$LLVM_MOS/bin/llvm-nm" "bin/cx16/$name.prg.elf" ${files[@]+"${files[@]}"}
    done
}

# ---- Cortex-M microcontrollers -----------------------------------------------
#
# The same bitcode once more, for a 32-bit Arm microcontroller (see env.sh for
# the boards). Little-endian with 4-byte pointers, like WebAssembly, so clang
# compiles it as it is. Two steps, as for the C64:
#
#   build_arm_bitcode   C# -> bitcode (in the build container on macOS), the
#                       same for every board: bin/arm/obj/<Sample>
#   build_arm_programs  bitcode -> an ELF program for one board, with Arm
#                       Toolchain for Embedded's clang, on this machine:
#                       zero-bitcode's wasm2arm writes the data as assembly,
#                       and arm/runtime.c is zerocore's native half

ARM_CORE=bin/arm/System.Private.CoreLib.dll

check_arm() {
    if [ ! -x "$ARM_TOOLCHAIN/bin/clang" ]; then
        echo "Error: no Arm Toolchain for Embedded in $ARM_TOOLS. Run ./setup.sh --arm" >&2
        exit 1
    fi
}

# Where build_arm_bitcode leaves the bitcode for $1 (arm or riscv): apart, as
# a sample with native routines is compiled with its switch on for one and off
# for the other.
arm_bitcode_dir() {
    case "$1" in
        riscv) echo bin/riscv/bitcode ;;
        *) echo bin/arm/obj ;;
    esac
}

# $1: the board or processor (pico2, r4 or riscv): a sample's
# native routines (samples/native/<Sample>/*-<processor>.*) and the switch
# that calls them come only with its own; the rest: samples.
build_arm_bitcode() {
    local processor=$1 name
    local variant=true
    if [ "$processor" = pico2 ]; then processor=arm; fi
    if [ "$processor" = r4 ]; then
        processor=arm
        variant=false
    fi
    shift
    check_bflat
    check_dos_ilc
    build_core "$CORE"
    # INTERRUPTS: Volatile.Read and Write are calls that arm-ir turns into
    # volatile loads and stores (zerocore/System/Threading.cs). No
    # [ModuleInitializer] support: its startup loop would cost every
    # program ~270 bytes of flash (zerocore/Runtime/Startup.cs).
    build_sample_lib "$ARM_CORE" -d WASM -d INTERRUPTS -d NO_MODULE_INITIALIZERS
    for name in "$@"; do
        echo "[arm]   $name -> bitcode"
        # ARM_DEBUG=1: C# lines and variables for a debugger (DWARF), at the
        # cost of some flash: less is inlined.
        compile_bitcode "$name" "$(arm_bitcode_dir "$processor")/$name" "$ARM_CORE" -O --feature:Zero.VariantDispatch="$variant" $(native_ilc_flags "$processor" "$name") ${ARM_DEBUG:+-g}
    done
}

# ARM_DEBUG=1: next to PROGRAM.elf, PROGRAM.statics.elf, which tells a debugger
# where the static fields are (zero-bitcode debug-statics): ILC -g leaves them
# out. Only for the debugger; nothing of it goes into the program.
# $1: the program; $2: its assembly.
arm_debug_statics() {
    [ -n "${ARM_DEBUG:-}" ] || return 0
    # Use the exact assemblies ILC saw, including the matching runtime.
    zero_bitcode debug-statics "$1" "${1%.elf}.statics.elf" "${2%/*}"/assemblies/*.dll --arm "$ARM_TOOLCHAIN"
}

# $1: the board; the rest: samples.
build_arm_programs() {
    local board=$1 name obj out source bc
    local -a files
    local clang=$ARM_TOOLCHAIN/bin/clang
    shift
    arm_board "$board"
    mkdir -p "bin/$board/obj"
    # A section per function: --gc-sections then drops what a program never
    # calls, so a stub (mkdir, readlink...) costs only the programs using it.
    "$clang" "${ARM_TARGET[@]}" "${ARM_DEFINES[@]}" -Os -ffunction-sections -fdata-sections -Wall -Wextra ${NATIVE_STACK_CHECK[@]+"${NATIVE_STACK_CHECK[@]}"} -c arm/runtime.c -o "bin/$board/obj/runtime.o"
    "$clang" "${ARM_TARGET[@]}" "${ARM_DEFINES[@]}" -Os -ffunction-sections -fdata-sections -Wall -Wextra -c arm/semihost.c -o "bin/$board/obj/semihost.o"
    # picolibc's linker script places everything; the board's says where its
    # flash and RAM are.
    "$clang" -E -P -x c -DLIBC_LD_FILE=picolibcpp.ld "$ARM_LAYOUT" -o "bin/$board/obj/layout.ld"
    # For the Pico 2, the real chip's too: its memory map, its boot block,
    # and arm/rp2350.c instead of semihosting.
    if [ "$board" = pico2 ]; then
        mkdir -p "bin/$board/board"
        "$clang" "${ARM_TARGET[@]}" "${ARM_DEFINES[@]}" -Os -ffunction-sections -fdata-sections -Wall -Wextra -c arm/rp2350.c -o "bin/$board/obj/rp2350.o"
        "$clang" "${ARM_TARGET[@]}" -c arm/rp2350.S -o "bin/$board/obj/rp2350-boot.o"
        "$clang" -E -P -x c -DLIBC_LD_FILE=picolibcpp.ld arm/rp2350.ld.in -o "bin/$board/obj/rp2350.ld"
    fi
    for name in "$@"; do
        echo "[$board] $name -> bin/$board/$name.elf"
        obj=bin/arm/obj/$name
        out=bin/$board/obj/$name
        rm -rf "$out"
        mkdir -p "$out"

        # No `volatile` fields: the compiler drops the keyword (ZERO019,
        # sdk/ZeroCSharp.Bitcode/VolatileFields.cs).
        zero_bitcode check-volatile "$obj/$name.dll" "$LIB" "$ARM_CORE"

        zero_bitcode wasm2arm "$obj/$name.bc" "$out/data"
        if [ -f "$obj/$name.external.o" ]; then
            zero_bitcode wasm2arm "$obj/$name.external.o" "$out/external"
        fi
        for source in "$out"/*.s; do
            "$clang" "${ARM_TARGET[@]}" -c "$source" -o "$source.o"
        done
        for source in "$out"/*.c; do
            [ -f "$source" ] || continue
            "$clang" "${ARM_TARGET[@]}" -Os -ffreestanding -c "$source" -o "$source.o"
        done
        for bc in "$obj/$name".*.bc; do
            source=$out/$(basename "${bc%.bc}")
            "$clang" "${ARM_TARGET[@]}" -Wno-override-module -S -emit-llvm "$bc" -o "$source.ll"
        done
        # The sample's own Cortex-M files, a section per function as for
        # the runtime (zero-bitcode arm-link compiles an SDK project's so).
        files=()
        while IFS= read -r source; do files+=("$source"); done < <(native_sources arm "$name")
        for source in ${files[@]+"${files[@]}"}; do
            "$clang" "${ARM_TARGET[@]}" "${ARM_DEFINES[@]}" -Os -ffunction-sections -fdata-sections -Wall -Wextra \
                -I"$(dirname "$source")" -c "$source" -o "$out/native-$(basename "$source").o"
        done
        # No thread-local storage (one thread: see DOS), and volatile reads
        # and writes put back (sdk/ZeroCSharp.Bitcode/ArmIr.cs).
        zero_bitcode arm-ir "$out"/*.ll
        for source in "$out"/*.ll; do
            "$clang" "${ARM_TARGET[@]}" -Wno-override-module -Os -c "$source" -o "${source%.ll}.o"
        done

        # crt0-semihost: picolibc's startup code, which gets the command line
        # from the host; libsemihost: its file functions, done by the host.
        # --wrap=read: arm/semihost.c reads piped standard input from a file;
        # --wrap=_exit: it names a shadow stack overflow after a HardFault.
        "$clang" "${ARM_TARGET[@]}" -nostartfiles -lcrt0-semihost -lsemihost \
            -T "bin/$board/obj/layout.ld" -Wl,--gc-sections -Wl,--wrap=read -Wl,--wrap=_exit \
            -o "bin/$board/$name.elf" "bin/$board/obj/runtime.o" "bin/$board/obj/semihost.o" "$out"/*.o
        check_native_linked "$ARM_TOOLCHAIN/bin/llvm-nm" "bin/$board/$name.elf" ${files[@]+"${files[@]}"}
        arm_debug_statics "bin/$board/$name.elf" "$obj/$name.dll"

        # The real Pico 2: picolibc's crt0-hosted (the plain crt0 never returns
        # from main, so it would never exit), arm/rp2350.c for
        # the chip, and the program again as a UF2 file, for copying to the
        # board when it shows up as a USB drive.
        if [ "$board" = pico2 ]; then
            "$clang" "${ARM_TARGET[@]}" -nostartfiles -lcrt0-hosted \
                -T "bin/$board/obj/rp2350.ld" -Wl,--gc-sections \
                -o "bin/$board/board/$name.elf" "bin/$board/obj/runtime.o" "bin/$board/obj/rp2350.o" \
                "bin/$board/obj/rp2350-boot.o" "$out"/*.o
            zero_bitcode elf2uf2 "bin/$board/board/$name.elf" "bin/$board/board/$name.uf2"
            arm_debug_statics "bin/$board/board/$name.elf" "$obj/$name.dll"
        fi
    done
}

# ---- 32-bit RISC-V microcontrollers ---------------------------------------------
#
# The Cortex-M bitcode, built again into bin/riscv/bitcode (without the
# Cortex-M samples' native routines), compiled for RISC-V instead (see
# env.sh): zero-bitcode's wasm2riscv writes the data as assembly here, and
# riscv/compile.sh does the rest in the zero-riscv-tools image, built on
# first use: clang, picolibc and riscv/runtime.c, which shares
# arm/bare-metal.c and arm/semihost.c with the Cortex-M programs.

riscv_tools() {
    if ! docker image inspect "$RISCV_IMAGE" >/dev/null 2>&1; then
        echo "[riscv] building the $RISCV_IMAGE image (docker/riscv.Dockerfile)"
        docker build -q --platform "$DOCKER_PLATFORM" -t "$RISCV_IMAGE" -f docker/riscv.Dockerfile docker >/dev/null
    fi
    docker run --rm --platform "$DOCKER_PLATFORM" -v "$PWD:/w" -w /w \
        -e RISCV_EXTRA_CFLAGS="${NATIVE_STACK_CHECK[*]-}" "$RISCV_IMAGE" "$@"
}

build_riscv_programs() {
    local name obj out
    mkdir -p bin/riscv/obj
    for name in "$@"; do
        echo "[riscv] $name -> bin/riscv/$name.elf"
        obj=bin/riscv/bitcode/$name
        out=bin/riscv/obj/$name
        rm -rf "$out"
        mkdir -p "$out"
        zero_bitcode wasm2riscv "$obj/$name.bc" "$out/data"
        if [ -f "$obj/$name.external.o" ]; then
            zero_bitcode wasm2riscv "$obj/$name.external.o" "$out/external"
        fi
    done
    riscv_tools riscv/compile.sh "$@"
}

print_riscv_sizes() {
    local name programs=()
    echo
    for name in "$@"; do
        programs+=("bin/riscv/$name.elf")
    done
    riscv_tools llvm-size "${programs[@]}" | awk '
        NR > 1 { name = $6; sub(".*/", "", name); sub("[.]elf$", "", name)
                 printf "%-14s flash %7d bytes, RAM %7d bytes before the heap\n", name, $1 + $2, $2 + $3 }'
}

# Flash (code and data) and RAM (data, the stacks and what's left for the heap
# is the rest) of each program. $1: the board; the rest: samples.
print_arm_sizes() {
    local board=$1 name
    shift
    echo
    for name in "$@"; do
        "$ARM_TOOLCHAIN/bin/llvm-size" "bin/$board/$name.elf" | awk -v name="$name" \
            'NR == 2 { printf "%-14s flash %7d bytes, RAM %7d bytes before the heap\n", name, $1 + $2, $2 + $3 }'
    done
}

# Windows, x64 (--win, bin/win) or arm64 (--win-arm64, bin/win-arm64; WIN_ARCH
# says which). The same bflat compiles the samples, against zerocore built with
# -d LLP64 (LLP64_CORE), with two Windows object files linked in:
#   win/start.c, win/runtime.c  the entry point; write/read/clock_gettime
#                               on top of kernel32 (the rest of the C library
#                               is Windows' own Universal CRT)
#   zerocore/native/win-<arch>.S  x64.S or arm64.S for the Windows calling
#                               convention
# clang compiles both on the host (Xcode's on macOS), like dos/runtime.c.
# Not from the environment: --win is x64, --win-arm64 / --native-win-arm64
# choose arm64, and --sdk-payload builds both in turn.
WIN_ARCH=x64
win_dirs() {
    if [ "$WIN_ARCH" = arm64 ]; then
        WIN_BIN=bin/win-arm64
        WIN_TARGET=(-target aarch64-pc-windows-msvc)
    else
        WIN_BIN=bin/win
        WIN_TARGET=(-target x86_64-pc-windows-msvc)
    fi
    WIN_OBJ=$WIN_BIN/obj
}
win_dirs

# $1: clang
build_win_objects() {
    local clang=$1
    mkdir -p "$WIN_OBJ"
    local name
    echo "[clang] win/{start,runtime,library}.c, zerocore/native/win-$WIN_ARCH.S -> $WIN_OBJ"
    # -funwind-tables: without it clang gives these functions no unwind data
    # (.pdata), and the walk behind Environment.FailFast's trace can't step
    # past a C function that has a frame (ZeroBacktrace's own, for one).
    for name in start runtime library; do
        "$clang" "${WIN_TARGET[@]}" -O2 -ffreestanding -fno-builtin -funwind-tables -ffunction-sections -fdata-sections -Wall -Wextra -c "win/$name.c" -o "$WIN_OBJ/$name.obj"
    done
    "$clang" "${WIN_TARGET[@]}" -c "zerocore/native/win-$WIN_ARCH.S" -o "$WIN_OBJ/zerocore.obj"
}

# libzerocompat.dll (dotnet/native/compat-win.c): win/runtime.c for .NET to load,
# which ZeroTarget=dotnet and dotnet/test.sh use on Windows. clang compiles on
# the host, bflat's linker links (link_dotnet_compat, in the container on
# macOS): there is no Windows linker on a Mac.
# $1: clang, $2: the directory that gets win-x64/ and win-arm64/
build_dotnet_compat() {
    local clang=$1 dir=$2 arch
    for arch in x64 arm64; do
        WIN_ARCH=$arch
        win_dirs
        mkdir -p "$dir/win-$arch" "$WIN_OBJ"
        echo "[clang] dotnet/native/compat-win.c, win/runtime.c -> $dir/win-$arch/libzerocompat.dll"
        "$clang" "${WIN_TARGET[@]}" -O2 -ffreestanding -fno-builtin -funwind-tables -ffunction-sections -fdata-sections -Wall -Wextra -DZERO_DOTNET_COMPAT -c win/runtime.c -o "$WIN_OBJ/compat-runtime.obj"
        "$clang" "${WIN_TARGET[@]}" -O2 -ffreestanding -fno-builtin -Wall -Wextra -c dotnet/native/compat-win.c -o "$WIN_OBJ/compat-win.obj"
        run dotnet-compat "$arch" "$dir/win-$arch/libzerocompat.dll"
    done
    WIN_ARCH=x64
    win_dirs
}

# $1: x64 or arm64, $2: the DLL. /noentry: nothing to set up when it loads.
link_dotnet_compat() {
    local arch=$1 dll=$2 lib=$BFLAT_DIR/lib/windows/$1
    check_bflat
    WIN_ARCH=$arch
    win_dirs
    "$BFLAT_DIR/bin/lld" -flavor link /dll /noentry /nologo /nodefaultlib /opt:ref /brepro "/machine:$arch" \
        /def:dotnet/native/libzerocompat.def "/out:$dll" "/implib:$WIN_OBJ/libzerocompat.lib" \
        "$WIN_OBJ/compat-runtime.obj" "$WIN_OBJ/compat-win.obj" \
        "$lib"/api-ms-win-crt-*.lib "$lib/kernel32.lib" "$lib/ntdll.lib" "$lib/shcrt.lib"
}

build_win_arm64() {
    WIN_ARCH=arm64
    win_dirs
    build_win "$@"
}

build_win() {
    local name
    check_bflat
    build_core "$CORE"
    build_sample_lib "$LLP64_CORE" -d LLP64
    for name in "$@"; do
        echo "[bflat] $name -> $WIN_BIN/$name.exe"
        # /entry: bflat names __managed__Main, which expects argc and argv;
        # zero_start (win/start.c) makes them first. The later /entry wins.
        # /stack: the main thread's 8 MB, as on Linux and macOS and as lib/'s
        # worker threads have (lib/Threads.cs NativeThread), not 1 MB.
        native_inputs "$name" "$LLP64_CORE" WINDOWS "$WIN_ARCH" "bin/win-$WIN_ARCH/loops/$name/optimized/loop.obj"
        # shellcheck disable=SC2046
        compile_sample "$name" "${NATIVE_INPUTS[@]}" --stdlib:none \
            "${CSHARP_FLAGS[@]}" "${NATIVE_FLAGS[@]}" --os windows --arch "$WIN_ARCH" --feature Zero.Platform.Windows=true $(BFLAT_ARCH=$WIN_ARCH bflat_flags "$name") \
            --ldflags "/entry:zero_start /stack:8388608 /wrap:getenv /wrap:fopen /wrap:remove /wrap:mkdir /wrap:rmdir /wrap:rename /wrap:getcwd /wrap:chdir /wrap:socket /wrap:bind /wrap:listen /wrap:accept /wrap:connect /wrap:sendto /wrap:recvfrom /wrap:shutdown /wrap:close /wrap:setsockopt /wrap:getsockopt /wrap:getsockname /wrap:getpeername /wrap:getaddrinfo /wrap:freeaddrinfo /wrap:gethostname $WIN_OBJ/start.obj $WIN_OBJ/runtime.obj $WIN_OBJ/zerocore.obj /map:$WIN_BIN/$name.map" -o "$WIN_BIN/$name.exe"
        rm -f "$WIN_BIN/$name.pdb"
    done
}

# macOS on Apple Silicon. bflat has no Mach-O linker, so it only compiles
# (--os macos -c, in the container), and the Mac's own clang and linker do
# the rest, with two macOS files:
#   mac/start.c, mac/runtime.c  main; clock_gettime for the samples' clock
#   zerocore/native/mac-arm64.S arm64.S, as a Mach-O object
MAC_OBJ=bin/mac/obj

build_mac_objects() {
    local name
    check_bflat
    build_core "$CORE"
    build_sample_lib
    mkdir -p "$MAC_OBJ"
    for name in "$@"; do
        echo "[bflat] $name -> $MAC_OBJ/$name.o"
        native_inputs "$name" "$CORE" MACOS arm64
        # shellcheck disable=SC2046
        compile_sample "$name" "${NATIVE_INPUTS[@]}" --stdlib:none \
            "${CSHARP_FLAGS[@]}" "${NATIVE_FLAGS[@]}" --os macos --arch arm64 -c \
            $(BFLAT_ARCH=arm64 bflat_flags "$name") -o "$MAC_OBJ/$name.o"
        # Preserve matching release IL for the Mac link step. A cheap
        # source filter avoids recompiling programs without numeric loops.
        rm -f "$MAC_OBJ/$name.dll"
        if [[ "${NATIVE_INPUTS[0]}" == "$HANDLER_DIR/"* ]]; then continue; fi
        local sources=("${NATIVE_SOURCES[@]}")
        if [ -z "${BFLAT_EXTRA_FLAGS:-}" ] && grep -qF Sqrt "${sources[@]}" &&
                grep -qw struct "${sources[@]}" && grep -qw double "${sources[@]}"; then
            "$BFLAT_DIR/bflat" build-il "${sources[@]}" "${LIB_REFS[@]}" -r "$CORE" --stdlib:none \
                "${CSHARP_FLAGS[@]}" -d ARM64 -d MACOS -O -o "$MAC_OBJ/$name.dll"
        fi
    done
}

# $1: clang; the rest: samples.
# $1: clang. What every macOS program links besides its own object.
build_mac_runtime() {
    local clang=$1
    echo "[clang] mac/start.c, mac/runtime.c, zerocore/native/mac-arm64.S -> $MAC_OBJ"
    "$clang" -arch arm64 -O2 -Wall -Wextra -c mac/start.c -o "$MAC_OBJ/start.o"
    "$clang" -arch arm64 -O2 -Wall -Wextra -c mac/runtime.c -o "$MAC_OBJ/runtime.o"
    "$clang" -arch arm64 -c zerocore/native/mac-arm64.S -o "$MAC_OBJ/zerocore.o"
}

build_mac_link() {
    local clang=$1 name
    shift
    build_mac_runtime "$clang"
    mkdir -p bin/mac/sym
    for name in "$@"; do
        echo "[ld]    $name -> bin/mac/$name"
        # Keep the input object intact for link-only builds and iOS.
        local program=("$MAC_OBJ/$name.o")
        if [ -f "$MAC_OBJ/$name.dll" ] && [ -f bin/tools/zero-bitcode/zero-bitcode.dll ]; then
            local obj="$MAC_OBJ/$name.link.o"
            cp "$MAC_OBJ/$name.o" "$obj"
            zero_bitcode mac-loops "$obj" "$MAC_OBJ/$name.dll" "$clang"
            if [ -f "$obj.simd.o" ]; then program=("$obj" "$obj.simd.o"); fi
        fi
        # zerocore's module list: mac/start.c copies the section's entries
        # into a table in mac-arm64.S (lld, which the SDK uses, can't -alias).
        "$clang" -arch arm64 -o "bin/mac/$name" "${program[@]}" "$MAC_OBJ/start.o" "$MAC_OBJ/runtime.o" "$MAC_OBJ/zerocore.o" \
            -Wl,-dead_strip -Xlinker -map -Xlinker "bin/mac/sym/$name.map"
        if [ -z "${KEEP_SYMBOLS:-}" ]; then strip "bin/mac/$name"; fi
    done
}

# ---- iOS simulator -------------------------------------------------------------
#
# iOS programs, for the simulator on a Mac with Apple Silicon (bin/ios/*). The
# program's object is the macOS one (build_mac_objects): iOS runs the same
# arm64 code, but the object says it was built for macOS, and Apple's linker
# won't put it in an iOS program, so zero-bitcode macho-platform marks a copy
# as built for the simulator. mac/'s C files compile again, for the simulator.
# The programs run with ./run.sh --ios, through `xcrun simctl spawn`, without
# an app bundle (ios/launch.c starts them in the caller's directory).
IOS_OBJ=bin/ios/obj
# The oldest iOS the programs start on.
IOS_MIN=${IOS_MIN:-17.0}

build_ios_link() {
    local clang=$1 name sdk target
    shift
    sdk=$(xcrun --sdk iphonesimulator --show-sdk-path)
    target=arm64-apple-ios$IOS_MIN-simulator
    mkdir -p "$IOS_OBJ" bin/ios/sym
    echo "[clang] mac/start.c, mac/runtime.c, zerocore/native/mac-arm64.S -> $IOS_OBJ (iOS simulator)"
    "$clang" -target "$target" -isysroot "$sdk" -O2 -Wall -Wextra -c mac/start.c -o "$IOS_OBJ/start.o"
    "$clang" -target "$target" -isysroot "$sdk" -O2 -Wall -Wextra -c mac/runtime.c -o "$IOS_OBJ/runtime.o"
    "$clang" -target "$target" -isysroot "$sdk" -c zerocore/native/mac-arm64.S -o "$IOS_OBJ/zerocore.o"
    # ios/run.sh's launcher, which starts a program in the caller's directory.
    "$clang" -target "$target" -isysroot "$sdk" -O2 -Wall -Wextra ios/launch.c -o "$IOS_OBJ/launch"
    for name in "$@"; do
        cp "$MAC_OBJ/$name.o" "$IOS_OBJ/$name.o"
        zero_bitcode macho-platform "$IOS_OBJ/$name.o" ios-simulator "$IOS_MIN"
        echo "[ld]    $name -> bin/ios/$name"
        "$clang" -target "$target" -isysroot "$sdk" -o "bin/ios/$name" \
            "$IOS_OBJ/$name.o" "$IOS_OBJ/start.o" "$IOS_OBJ/runtime.o" "$IOS_OBJ/zerocore.o" \
            -Wl,-dead_strip -Xlinker -map -Xlinker "bin/ios/sym/$name.map"
        if [ -z "${KEEP_SYMBOLS:-}" ]; then strip "bin/ios/$name"; fi
    done
}

# ---- Android -----------------------------------------------------------------
#
# Command-line programs for Android on arm64 (bin/android/*), the kind adb
# shell runs; no app. bflat compiles and links them as for Linux, against
# Android's C library, Bionic (--libc bionic), which its layout carries, so
# no Android NDK is needed. android/runtime.c gives lib/ the glibc names
# Bionic lacks; any clang compiles it (on the host, as win/'s files).
ANDROID_OBJ=bin/android/obj

# $1: clang
build_android_objects() {
    mkdir -p "$ANDROID_OBJ"
    echo "[clang] android/runtime.c -> $ANDROID_OBJ/runtime.o"
    "$1" -target aarch64-linux-android21 -O2 -ffreestanding -fPIC -Wall -Wextra -c android/runtime.c -o "$ANDROID_OBJ/runtime.o"
}

build_android() {
    local name strip=()
    check_bflat
    build_core "$CORE"
    BFLAT_ARCH=arm64 CORE_NATIVE=$ANDROID_OBJ/zerocore.o build_core_native
    build_sample_lib
    # Stripped as the Linux programs are, but position-independent: Android
    # runs nothing else. A link map in bin/android/sym (link_map).
    [ -z "${KEEP_SYMBOLS:-}" ] && strip=(--no-debug-info --ldflags --strip-all)
    for name in "$@"; do
        echo "[bflat] $name -> bin/android/$name"
        # 16 KB pages: Android 15 and later run on phones with them, and
        # Google Play asks for it; a 4 KB-page phone loads these too.
        native_inputs "$name" "$CORE" LINUX arm64
        # shellcheck disable=SC2046
        compile_sample "$name" "${NATIVE_INPUTS[@]}" --stdlib:none \
            "${CSHARP_FLAGS[@]}" "${NATIVE_FLAGS[@]}" --os linux --arch arm64 --libc bionic \
            $(BFLAT_ARCH=arm64 bflat_flags "$name") "${strip[@]}" \
            --ldflags "$ANDROID_OBJ/zerocore.o $ANDROID_OBJ/runtime.o -z max-page-size=16384" $(link_map "bin/android/$name") -o "bin/android/$name"
    done
}

# ---- GPU (Metal) -------------------------------------------------------------
#
# A macOS program whose kernels (its [RuntimeExport] methods) also run on the
# GPU. The same C# is compiled twice:
#   build_gpu_bitcode   C# -> bitcode, as for WebAssembly (in the build
#                       container on macOS); the kernels are taken from it
#   build_mac_objects   C# -> a macOS object, the whole program (as --mac)
# and on the Mac, build_gpu_link:
#   bitcode -> text IR (clang) -> the kernels as AIR, the LLVM dialect Apple's
#   Metal compiler reads (zero-bitcode ll2air) -> metallib (metal, metallib),
#   which the program carries; then the object + gpu/metal.m (Metal behind the
#   C functions lib/Gpu.cs calls) + mac/'s runtime -> bin/gpu/<Sample>
GPU_OBJ=bin/gpu/obj

build_gpu_bitcode() {
    local name
    check_bflat
    check_dos_ilc
    build_core "$CORE"
    build_core "$WASM_CORE" -d WASM
    build_lib
    for name in "$@"; do
        echo "[gpu]   $name -> bitcode"
        # ILC compiles a program's [RuntimeExport] methods, called or not, when
        # asked for its entry points: the kernels need nothing on the CPU to call them.
        compile_bitcode "$name" "$GPU_OBJ/$name" "$WASM_CORE" -O "--generateunmanagedentrypoints:$name"
    done
}

# The GPU build up to AIR, where no Mac is needed (./build.sh --gpu-air; CI's
# Linux runners): the bitcode as text, by the WASI SDK's clang. ll2air then
# runs on the host.
build_gpu_ir() {
    local name bc
    check_wasm
    build_gpu_bitcode "$@"
    for name in "$@"; do
        rm -rf "$GPU_OBJ/$name/ll" && mkdir -p "$GPU_OBJ/$name/ll"
        for bc in "$GPU_OBJ/$name/$name".*.bc; do
            "$WASI_SDK/bin/clang" -Wno-override-module -S -emit-llvm "$bc" -o "$GPU_OBJ/$name/ll/$(basename "${bc%.bc}").ll"
        done
    done
}

# Apple's Metal compiler, which Xcode downloads separately.
check_metal() {
    if ! xcrun -f metal > /dev/null 2>&1 || ! xcrun -f metallib > /dev/null 2>&1; then
        echo "Error: no Metal compiler. Install Xcode, then: xcodebuild -downloadComponent MetalToolchain" >&2
        exit 1
    fi
}

# $1: clang; the rest: samples.
build_gpu_link() {
    local clang=$1 name obj
    shift
    build_mac_runtime "$clang"
    for name in "$@"; do
        obj=$GPU_OBJ/$name
        # The program's [RuntimeExport] methods -> AIR -> a metallib, in
        # kernels.o; and gpu/metal.m -> metal.o (sdk/ZeroCSharp.Bitcode/Gpu.cs).
        echo "[gpu]   $name kernels -> $obj/kernels.metallib"
        zero_bitcode gpu-kernels "$obj" "$name" gpu/metal.m "$obj"
        echo "[ld]    $name -> bin/gpu/$name"
        "$clang" -arch arm64 -o "bin/gpu/$name" "$MAC_OBJ/$name.o" "$MAC_OBJ/start.o" "$MAC_OBJ/runtime.o" \
            "$MAC_OBJ/zerocore.o" "$obj/metal.o" "$obj/kernels.o" -framework Metal -framework Foundation -Wl,-dead_strip
        if [ -z "${KEEP_SYMBOLS:-}" ]; then strip "bin/gpu/$name"; fi
    done
}

# ---- UEFI --------------------------------------------------------------------
#
# Programs the firmware starts, before any operating system: bin/uefi/*.efi,
# for x64 or arm64 (BFLAT_ARCH). bflat compiles and links them (--os uefi: the
# Windows calling convention, an EFI application, no import libraries), and
# efi/ stands in for the C library, which doesn't exist there:
#   efi/start.c, efi/<arch>.S   the entry point, arguments, a larger stack
#   efi/runtime.c               memory, write/read, the clock, pthreads, abort,
#                               on top of the firmware's boot services
#   efi/machine.c               what lib/Uefi.cs calls: screen, keys, files
#   efi/libm/                   the math functions, from musl (efi/libm/COPYRIGHT)
#   zerocore/native/win-<arch>.S  zerocore's routines, Windows calling convention
# clang compiles them on the host (Xcode's on macOS), like win/, and bflat's
# linker bundles libm into a library, so a program only gets what it calls.
UEFI_OBJ=bin/uefi/obj-$BFLAT_ARCH
# Each function in its own section, so the linker leaves out what isn't called.
UEFI_CFLAGS=(-O2 -ffreestanding -fno-builtin -fno-stack-protector -fno-math-errno -ffunction-sections -fdata-sections)

uefi_triple() {
    case "$BFLAT_ARCH" in
        x64)   echo x86_64-pc-windows-msvc ;;
        arm64) echo aarch64-pc-windows-msvc ;;
    esac
}

# $1: clang
build_uefi_objects() {
    local clang=$1 triple name source object
    triple=$(uefi_triple)
    mkdir -p "$UEFI_OBJ/libm"
    echo "[clang] efi/{start,runtime,machine}.c, efi/$BFLAT_ARCH.S, zerocore/native/win-$BFLAT_ARCH.S -> $UEFI_OBJ"
    for name in start runtime machine; do
        "$clang" -target "$triple" "${UEFI_CFLAGS[@]}" -Wall -Wextra -c "efi/$name.c" -o "$UEFI_OBJ/$name.obj"
    done
    "$clang" -target "$triple" -c "efi/$BFLAT_ARCH.S" -o "$UEFI_OBJ/stack.obj"
    # ZERO_UEFI: no thread information block for the fiber switch to update.
    "$clang" -target "$triple" -DZERO_UEFI -c "zerocore/native/win-$BFLAT_ARCH.S" -o "$UEFI_OBJ/zerocore.obj"
    echo "[clang] efi/libm/*.c -> $UEFI_OBJ/libm"
    for source in efi/libm/*.c; do
        object=$UEFI_OBJ/libm/$(basename "$source" .c).obj
        if [ "$source" -nt "$object" ] || [ efi/libm/include/libm.h -nt "$object" ]; then
            # -w: musl's code, kept as it is
            "$clang" -target "$triple" "${UEFI_CFLAGS[@]}" -std=c99 -w -Iefi/libm/include -c "$source" -o "$object"
        fi
    done
}

# $1: a folder of objects (build_uefi_objects's), whose libm/*.obj become libm.lib
build_uefi_lib() {
    check_bflat
    echo "[lld]   $1/libm/*.obj -> $1/libm.lib"
    "$BFLAT_DIR/bin/lld" -flavor link /lib /out:"$1/libm.lib" "$1"/libm/*.obj
}

build_uefi() {
    local name
    check_bflat
    build_core "$CORE"
    build_sample_lib "$LLP64_CORE" -d LLP64
    build_uefi_lib "$UEFI_OBJ"
    for name in "$@"; do
        echo "[bflat] $name -> bin/uefi/$name.efi"
        native_inputs "$name" "$LLP64_CORE" UEFI "$BFLAT_ARCH"
        # shellcheck disable=SC2046
        compile_sample "$name" "${NATIVE_INPUTS[@]}" --stdlib:none \
            "${CSHARP_FLAGS[@]}" "${NATIVE_FLAGS[@]}" --os uefi --arch "$BFLAT_ARCH" --feature Zero.Platform.Windows=false $(bflat_flags "$name") \
            --ldflags "$UEFI_OBJ/start.obj $UEFI_OBJ/runtime.obj $UEFI_OBJ/machine.obj $UEFI_OBJ/stack.obj $UEFI_OBJ/zerocore.obj $UEFI_OBJ/libm.lib" \
            -o "bin/uefi/$name.efi"
        rm -f "bin/uefi/$name.pdb"
    done
}

# ---- The SDK's payload -------------------------------------------------------
#
# What the ZeroCSharp.Sdk package (sdk/) carries, so that users build without
# this repository: zerocore and lib/ as IL assemblies, zerocore's assembly
# routines and a native library's startup (library-*.S) for each Linux
# architecture, and win/ and mac/'s C files (start, runtime, library) and the Windows
# routines as COFF objects. $1: the payload directory.
build_sdk_payload() {
    local dir=$1 arch
    # Generated recovery marks need the same
    # allocator snapshot layout in the reference and every target core.
    local CORE_FLAGS=("${CORE_FLAGS[@]}" -d ZERO_SDK)
    check_bflat
    build_core "$CORE"
    # The SDK enforces the lifetime check. Keep bin/BflatLib.dll for
    # direct bflat builds separate, with the unsafe signatures intact.
    local LIB="$dir/ref/BflatLib.dll"
    mkdir -p "$dir/ref"
    build_lib -d ZERO_CHECKED_TEMPORARY -d ZERO_SDK
    cp "$CORE" "$dir/ref/"
    "$BFLAT_DIR/bflat" build-il sdk/ZeroCSharp.Reflection/Reflect.cs -O --stdlib:none \
        -r "$CORE" "${CSHARP_FLAGS[@]}" --target Shared -o "$dir/ref/Zero.Reflection.dll"
    # Windows and UEFI (win-x64, win-arm64, uefi-x64, uefi-arm64): zerocore with -d
    # LLP64, which bflat compiles them against in place of ref/'s.
    build_core "$dir/native/llp64/System.Private.CoreLib.dll" -d LLP64
    # The C64: zerocore's build for bitcode targets (single-threaded, 32-bit:
    # the WebAssembly one), which NativeAOT-LLVM compiles against, and the
    # native half llvm-mos links in.
    build_core "$dir/native/c64/System.Private.CoreLib.dll" -d WASM -d C64 -d MOS6502
    cp c64/runtime.c "$dir/native/c64/"
    # musl's math functions, which the C64 link compiles beside runtime.c
    # (zero-bitcode c64-link's --libm defaults to this folder), with musl's
    # copyright notice.
    mkdir -p "$dir/native/c64/libm/include"
    cp efi/libm/*.c efi/libm/*.h efi/libm/COPYRIGHT "$dir/native/c64/libm/"
    cp efi/libm/include/*.h "$dir/native/c64/libm/include/"
    # WebAssembly (wasm): zerocore as build.sh --wasm builds it, wasm/'s
    # runtime and SIMD kernels, which zero-bitcode wasm-link compiles with
    # the WASI SDK, and, for page modules, web/'s reactor start and
    # zero-dom.js, the page's half, which the build copies next to a module.
    mkdir -p "$dir/native/wasm"
    build_core "$dir/native/wasm/System.Private.CoreLib.dll" -d WASM -d WASI -d WASM_SIMD
    cp wasm/runtime.c wasm/catch.s wasm/simd.c web/reactor.c web/zero-dom.js "$dir/native/wasm/"
    # The Commander X16: the same zerocore, and cx16/'s runtime with the math
    # functions zero-bitcode cx16-link compiles from next to it.
    mkdir -p "$dir/native/cx16"
    cp "$dir/native/c64/System.Private.CoreLib.dll" cx16/runtime.c cx16/math.c "$dir/native/cx16/"
    # The microcontrollers (pico2, r4): zerocore as build_arm_bitcode builds
    # it (INTERRUPTS: Volatile.Read and Write stay volatile), and arm/'s
    # runtime, boot block and board layouts, which zero-bitcode arm-link
    # compiles.
    mkdir -p "$dir/native/arm"
    build_core "$dir/native/arm/System.Private.CoreLib.dll" -d WASM -d INTERRUPTS
    cp arm/runtime.c arm/bare-metal.c arm/semihost.c arm/rp2350.c arm/rp2350.S arm/an505.ld.in arm/an386.ld.in arm/rp2350.ld.in "$dir/native/arm/"
    # GPU kernels (ZeroGpu): compiled against that same zerocore, and Metal
    # behind lib/Gpu.cs's C functions, as source: it needs Apple's headers, so
    # it's compiled on the Mac that builds the program.
    mkdir -p "$dir/native/gpu"
    cp gpu/metal.m "$dir/native/gpu/"
    for arch in x64 arm64; do
        mkdir -p "$dir/native/linux-$arch"
        BFLAT_ARCH=$arch CORE_NATIVE=$dir/native/linux-$arch/zerocore.o \
            LIBRARY_NATIVE=$dir/native/linux-$arch/library.o build_core_native
    done
}

# tests/must-not-compile/*.cs: programs the compiler must refuse, each with
# the error code it must give on its first line (// expect: CS8352). They
# check guarantees that rest on the compiler, such as Arena.Scratch's: that
# nothing allocated from a ScratchScope can outlive the callback. Prints ok or
# FAIL for each; the exit code is the number of failures.
build_must_not_compile() {
    local file name expected out failures=0
    check_bflat
    build_core "$CORE" > /dev/null
    build_lib > /dev/null
    for file in tests/must-not-compile/*.cs; do
        name=$(basename "$file" .cs)
        expected=$(sed -n '1s|^// expect: ||p' "$file")
        if [[ "$expected" == ZERO019 || "$expected" == ZERO035 || "$expected" == ZERO036 ]]; then
            # Refused after the compiler, by zero-bitcode, which runs
            # on the host rather than inside the build
            # container: check_must_not_compile_bitcode, with the assembly
            # kept here.
            mkdir -p bin/must-not-compile
            if ! out=$("$BFLAT_DIR/bflat" build-il "$file" "${LIB_REFS[@]}" -r "$CORE" --stdlib:none "${CSHARP_FLAGS[@]}" \
                    -o "bin/must-not-compile/$name.dll" 2>&1); then
                echo "FAIL must-not-compile $name: the compiler refused it, before zero-bitcode could"
                echo "$out" | grep -m 2 "error" | sed 's/^/       /'
                failures=$((failures + 1))
            fi
        elif out=$("$BFLAT_DIR/bflat" build-il "$file" "${LIB_REFS[@]}" -r "$CORE" --stdlib:none "${CSHARP_FLAGS[@]}"                 -o /tmp/must-not-compile.dll 2>&1); then
            echo "FAIL must-not-compile $name: it compiled"
            failures=$((failures + 1))
        elif [ -z "$expected" ] || [[ "$out" != *"error $expected"* ]]; then
            echo "FAIL must-not-compile $name: not refused with ${expected:-(no // expect: line)}"
            echo "$out" | grep -m 2 "error" | sed 's/^/       /'
            failures=$((failures + 1))
        else
            echo "ok   must-not-compile $name ($expected)"
        fi
    done
    return "$failures"
}

# The programs build_must_not_compile left for zero-bitcode, on the
# host. Same output and exit code.
check_must_not_compile_bitcode() {
    local file name expected out command failures=0
    build_bitcode_tool
    for file in tests/must-not-compile/*.cs; do
        name=$(basename "$file" .cs)
        expected=$(sed -n '1s|^// expect: ||p' "$file")
        case "$expected" in
            ZERO019) command=check-volatile ;;
            ZERO035|ZERO036) command=check-temporary ;;
            *) continue ;;
        esac
        [ -f "bin/must-not-compile/$name.dll" ] || continue    # reported already
        if out=$(zero_bitcode "$command" "bin/must-not-compile/$name.dll" 2>&1); then
            echo "FAIL must-not-compile $name: it compiled"
            failures=$((failures + 1))
        elif [[ "$out" != *"error $expected"* ]]; then
            echo "FAIL must-not-compile $name: not refused with $expected"
            echo "$out" | head -2 | sed 's/^/       /'
            failures=$((failures + 1))
        else
            echo "ok   must-not-compile $name ($expected)"
        fi
    done
    return "$failures"
}

# ---- CUDA -------------------------------------------------------------------
#
# The GPU kernels again, for NVIDIA's GPUs: the same bitcode as --gpu-air,
# rewritten for LLVM's NVPTX backend (zero-bitcode ll2ptx, Ptx.cs), compiled
# to PTX by llc, and checked by NVIDIA's ptxas, which needs no GPU. --cuda then
# links a Linux program with the PTX in it and gpu/cuda.c, which runs it
# through the CUDA driver (libcuda, opened at run time).
#
# CI checks that the PTX assembles and the program links. Run bin/cuda/<name>
# on Linux with an NVIDIA GPU to check the results against the CPU.
#
# llc (with the NVPTX target), ptxas and a C compiler come from the PATH when
# there (CI: apt's llvm-15 and pip's nvidia-cuda-nvcc-cu12), else from the
# zero-cuda-tools image (docker/cuda.Dockerfile), built on first use.
CUDA_OBJ=bin/cuda/obj
CUDA_ARCH=${CUDA_ARCH:-sm_70}

cuda_tools() {
    if command -v ptxas >/dev/null 2>&1 && command -v llc >/dev/null 2>&1 && llc --version | grep -q nvptx64; then
        bash -c "$1"
        return
    fi
    if ! docker image inspect zero-cuda-tools >/dev/null 2>&1; then
        echo "[cuda]  building the zero-cuda-tools image (docker/cuda.Dockerfile)"
        docker build -q --platform "$DOCKER_PLATFORM" -t zero-cuda-tools -f docker/cuda.Dockerfile docker >/dev/null
    fi
    docker run --rm --platform "$DOCKER_PLATFORM" -v "$PWD:/w" -w /w zero-cuda-tools bash -c "$1" 2>&1 \
        | grep -v -e '^$' -e '^==' -e 'NVIDIA' -e 'CUDA Version' -e 'governed' -e 'license' -e 'Container' \
            -e 'WARNING: The NVIDIA Driver' -e 'Use the NVIDIA' -e 'docs.nvidia' -e 'is made available' || true
}

# $@: samples. The kernels as PTX, checked by ptxas: $CUDA_OBJ/<name>/kernels.ptx.
build_cuda_ptx() {
    local name dir
    for name in "$@"; do
        dir="$CUDA_OBJ/$name"
        mkdir -p "$dir"
        zero_bitcode ll2ptx "$dir/kernels.ll" "$name" "$GPU_OBJ/$name"/ll/*.ll
        cuda_tools "llc -march=nvptx64 -mcpu=$CUDA_ARCH -O3 $dir/kernels.ll -o $dir/kernels.ptx \
            && ptxas -arch=$CUDA_ARCH $dir/kernels.ptx -o $dir/kernels.cubin"
        [ -f "$dir/kernels.cubin" ] || { echo "Error: ptxas failed for $name" >&2; exit 1; }
        echo "[cuda]  $name: $(grep -c '^\.visible \.entry' "$dir/kernels.ptx") kernels -> $dir/kernels.ptx ($CUDA_ARCH, checked by ptxas)"
    done
}

# $@: samples. gpu/cuda.c and the PTX (zero-terminated, as cuModuleLoadData
# wants it) as objects for the program.
build_cuda_objects() {
    local name dir
    for name in "$@"; do
        dir="$CUDA_OBJ/$name"
        printf '\t.section .rodata\n\t.globl gpu_ptx\n\t.p2align 4\ngpu_ptx:\n\t.incbin "%s"\n\t.byte 0\n' "$dir/kernels.ptx" > "$dir/kernels.s"
        # arm64 gcc calls libgcc for atomics unless told to inline them; bflat's
        # link has no libgcc.
        local flags=""
        [ "$BFLAT_ARCH" = arm64 ] && flags=-mno-outline-atomics
        cuda_tools "cc -O2 -Wall -Wextra $flags -c gpu/cuda.c -o $dir/cuda.o && as $dir/kernels.s -o $dir/kernels.o"
    done
}

# $@: samples. Each program, linked with its kernels and gpu/cuda.c (in the container).
build_cuda_link() {
    local name
    check_bflat
    build_core "$CORE"
    build_core_native
    build_lib
    mkdir -p bin/cuda
    for name in "$@"; do
        echo "[bflat] $name -> bin/cuda/$name"
        # shellcheck disable=SC2046
        compile_sample "$name" $(sample_sources "$name") "${LIB_REFS[@]}" -r "$CORE" --stdlib:none "${CSHARP_FLAGS[@]}" \
            "${NATIVE_FLAGS[@]}" --arch "$BFLAT_ARCH" $(bflat_flags "$name") "${LINK_FLAGS[@]}" \
            --ldflags "$CUDA_OBJ/$name/cuda.o" --ldflags "$CUDA_OBJ/$name/kernels.o" --ldflags -ldl $(link_map "bin/cuda/$name") -o "bin/cuda/$name"
        if [ -z "${KEEP_SYMBOLS:-}" ]; then trim_elf "bin/cuda/$name"; fi
    done
}

# --il: zerocore as each kind of target compiles it, and lib/, as IL only:
# what scripts/shim-coverage reads the C functions they call from, and what
# scripts/static-stores and scripts/dead-catches read.
#   bin/System.Private.CoreLib.dll       Linux, macOS, iOS, Android
#   bin/llp64/System.Private.CoreLib.dll Windows, UEFI (-d LLP64)
#   bin/wasm/System.Private.CoreLib.dll  WebAssembly (-d WASM -d WASI -d WASM_SIMD)
#   bin/dos/System.Private.CoreLib.dll   DOS, and the microcontrollers' build (-d WASM)
#   bin/c64/System.Private.CoreLib.dll   the C64 (-d WASM -d C64 -d MOS6502)
#   bin/arm/System.Private.CoreLib.dll   the microcontrollers as --pico2/--r4 build them
#                                        (-d WASM -d INTERRUPTS -d NO_MODULE_INITIALIZERS)
#   bin/cx16/System.Private.CoreLib.dll  the Commander X16 (-d WASM -d MOS6502 -d NO_MODULE_INITIALIZERS)
build_il() {
    check_bflat
    build_core "$CORE"
    build_core "$LLP64_CORE" -d LLP64
    build_core "$WASM_CORE" -d WASM -d WASI -d WASM_SIMD
    build_core "$DOS_CORE" -d WASM
    build_core "$C64_CORE" -d WASM -d C64 -d MOS6502
    build_core "$ARM_CORE" -d WASM -d INTERRUPTS -d NO_MODULE_INITIALIZERS
    build_core "$CX16_CORE" -d WASM -d MOS6502 -d NO_MODULE_INITIALIZERS
    build_lib
}

# Internal entry points used inside the container.
if [ "${1:-}" = "--native-il" ]; then
    shift
    build_il
    exit $?
fi
if [ "${1:-}" = "--native-must-not-compile" ]; then
    shift
    build_must_not_compile
    exit $?
fi
if [ "${1:-}" = "--native-dos-bitcode" ]; then
    shift
    build_dos_bitcode "$@"
    exit 0
fi
if [ "${1:-}" = "--native-dos-link" ]; then
    shift
    build_dos_link "$@"
    exit 0
fi
if [ "${1:-}" = "--native-c64-bitcode" ]; then
    shift
    build_c64_bitcode "$@"
    exit 0
fi
if [ "${1:-}" = "--native-c64-must-not-build-bitcode" ]; then
    shift
    build_c64_must_not_build_bitcode
    exit 0
fi
if [ "${1:-}" = "--native-cx16-bitcode" ]; then
    shift
    build_cx16_bitcode "$@"
    exit 0
fi
if [ "${1:-}" = "--native-arm-bitcode" ]; then
    shift
    build_arm_bitcode "$@"
    exit 0
fi
if [ "${1:-}" = "--native-loop-il" ]; then
    shift
    build_loop_il "$@"
    exit 0
fi
if [ "${1:-}" = "--native" ]; then
    shift
    build_native "$@"
    exit 0
fi
if [ "${1:-}" = "--native-gpu-ir" ]; then
    shift
    build_gpu_ir "$@"
    exit 0
fi
if [ "${1:-}" = "--native-gpu-bitcode" ]; then
    shift
    build_gpu_bitcode "$@"
    exit 0
fi
if [ "${1:-}" = "--native-cuda-link" ]; then
    shift
    build_cuda_link "$@"
    exit 0
fi
if [ "${1:-}" = "--native-mac-objects" ]; then
    shift
    build_mac_objects "$@"
    exit 0
fi
if [ "${1:-}" = "--native-win" ]; then
    shift
    build_win "$@"
    exit 0
fi
if [ "${1:-}" = "--native-win-arm64" ]; then
    shift
    build_win_arm64 "$@"
    exit 0
fi
if [ "${1:-}" = "--native-android" ]; then
    shift
    build_android "$@"
    exit 0
fi
if [ "${1:-}" = "--native-uefi" ]; then
    shift
    build_uefi "$@"
    exit 0
fi
if [ "${1:-}" = "--native-uefi-lib" ]; then
    shift
    build_uefi_lib "$@"
    exit 0
fi
if [ "${1:-}" = "--native-dotnet-compat" ]; then
    shift
    link_dotnet_compat "$@"
    exit 0
fi
if [ "${1:-}" = "--native-sdk-payload" ]; then
    shift
    build_sdk_payload "$@"
    exit 0
fi
if [ "${1:-}" = "--native-wasm-ir" ]; then
    shift
    build_wasm_ir "$@"
    exit 0
fi
if [ "${1:-}" = "--native-wasm-link" ]; then
    shift
    build_wasm_link "$@"
    exit 0
fi

# CI builds the macOS objects on Linux after generating their sources.
# Select the target before running the generators even in this split build.
generate_only=
if [ "${1:-}" = --generate ]; then generate_only=1; shift; fi
TARGET=native
case "${1:-}" in
    --wasm) TARGET=wasm; shift ;;
    --dos)  TARGET=dos; shift ;;
    --c64)  TARGET=c64; shift ;;
    --cx16) TARGET=cx16; shift ;;
    --pico2) TARGET=pico2; shift ;;
    --r4)   TARGET=r4; shift ;;
    --riscv) TARGET=riscv; shift ;;
    --win)  TARGET=win; shift ;;
    --win-arm64) TARGET=win-arm64; WIN_ARCH=arm64; win_dirs; shift ;;
    --mac)  TARGET=mac; shift ;;
    --ios)  TARGET=ios; shift ;;
    --android) TARGET=android; shift ;;
    --gpu)  TARGET=gpu; shift ;;
    --gpu-air) TARGET=gpu-air; shift ;;
    --cuda-ptx) TARGET=cuda-ptx; shift ;;
    --cuda) TARGET=cuda; shift ;;
    --uefi) TARGET=uefi; shift ;;
    --must-not-compile) TARGET=must-not-compile; shift ;;
    --c64-must-not-build) TARGET=c64-must-not-build; shift ;;
    --il) TARGET=il; shift ;;
    --dotnet-compat) TARGET=dotnet-compat; shift ;;
    --sdk-payload)
        TARGET=sdk-payload
        PAYLOAD_DIR=${2:?--sdk-payload needs a directory, inside this one}
        # The directory is replaced: only an empty one or an earlier payload.
        if [ -d "$PAYLOAD_DIR" ] && [ -n "$(ls -A "$PAYLOAD_DIR")" ] && [ ! -f "$PAYLOAD_DIR/VERSIONS.txt" ]; then
            echo "Error: $PAYLOAD_DIR isn't an SDK payload (no VERSIONS.txt) and isn't empty; it would be replaced. Pick an empty or new directory." >&2
            exit 1
        fi
        shift 2 ;;
esac

if [ $# -eq 0 ]; then
    if [ "$TARGET" = dos ]; then
        set -- "${DOS_SAMPLES[@]}"
    elif [ "$TARGET" = c64 ]; then
        set -- "${C64_SAMPLES[@]}"
    elif [ "$TARGET" = cx16 ]; then
        set -- "${CX16_SAMPLES[@]}"
    elif [ "$TARGET" = pico2 ]; then
        set -- "${ARM_SAMPLES[@]}"
    elif [ "$TARGET" = r4 ]; then
        set -- "${R4_SAMPLES[@]}"
    elif [ "$TARGET" = riscv ]; then
        set -- "${RISCV_SAMPLES[@]}"
    elif [ "$TARGET" = uefi ]; then
        set -- "${UEFI_SAMPLES[@]}"
    elif [[ " gpu gpu-air cuda cuda-ptx " == *" $TARGET "* ]]; then
        set -- "${GPU_SAMPLES[@]}"
    elif [ "$TARGET" = dotnet-compat ]; then
        set -- # no samples
    elif [ "$TARGET" = wasm ]; then
        set --
        for name in "${ALL_SAMPLES[@]}"; do
            [[ "$NOT_WASM" == *" $name "* ]] || set -- "$@" "$name"
        done
        set -- "$@" Beacon
    else
        set -- "${ALL_SAMPLES[@]}"
    fi
fi
for name in "$@"; do
    if [[ " gpu gpu-air cuda cuda-ptx " == *" $TARGET "* ]]; then
        if [[ " ${GPU_SAMPLES[*]} " != *" $name "* ]]; then
            check_sample "$name"
            echo "$name has no GPU kernels; ./build.sh --gpu builds ${GPU_SAMPLES[*]}" >&2
            exit 1
        fi
    elif [[ " ${GPU_SAMPLES[*]} " == *" $name "* ]]; then
        echo "$name runs kernels on the GPU: ./build.sh --gpu $name" >&2
        exit 1
    elif [ "$TARGET" = wasm ] && [[ "$NOT_WASM" == *" $name "* ]]; then
        echo "$name isn't built for WebAssembly: it switches stacks, which WebAssembly can't do." >&2
        exit 1
    elif [ "$TARGET" = dos ]; then
        if [[ " ${DOS_SAMPLES[*]} " != *" $name "* ]]; then
            check_sample "$name"
            echo "$name isn't built for DOS: it benchmarks SIMD instructions, which a 386 doesn't have." >&2
            exit 1
        fi
    elif [ "$TARGET" = uefi ] && [[ " ${UEFI_SAMPLES[*]} " == *" $name "* ]]; then
        :
    elif [ "$TARGET" = c64 ] && [[ " ${C64_SAMPLES[*]} " == *" $name "* ]]; then
        :
    elif [ "$TARGET" = cx16 ] && [[ " ${CX16_SAMPLES[*]} " == *" $name "* ]]; then
        :
    elif { [ "$TARGET" = pico2 ] || [ "$TARGET" = r4 ] || [ "$TARGET" = riscv ]; } && [[ " ${ARM_SAMPLES[*]} " == *" $name "* ]]; then
        :
    elif [ "$TARGET" = pico2 ] || [ "$TARGET" = r4 ] || [ "$TARGET" = riscv ]; then
        check_sample "$name"
        echo "$name isn't built for a microcontroller: it is a PC program (Vga) or benchmarks SIMD instructions." >&2
        exit 1
    elif [ "$TARGET" != pico2 ] && [ "$TARGET" != r4 ] && [ "$TARGET" != riscv ] && [[ " ${ARM_SAMPLES[*]} " == *" $name "* ]] && [[ " ${ALL_SAMPLES[*]} " != *" $name "* ]]; then
        echo "$name is a microcontroller program: ./build.sh --pico2 $name or ./build.sh --r4 $name" >&2
        exit 1
    elif [[ " ${C64_SAMPLES[*]} " == *" $name "* ]] && [[ " ${ALL_SAMPLES[*]} " != *" $name "* ]]; then
        echo "$name is a Commodore 64 program: ./build.sh --c64 $name" >&2
        exit 1
    elif [[ " ${DOS_SAMPLES[*]} " == *" $name "* ]] && [[ " ${ALL_SAMPLES[*]} " != *" $name "* ]]; then
        echo "$name is a DOS and UEFI program: ./build.sh --dos $name or ./build.sh --uefi $name" >&2
        exit 1
    else
        check_sample "$name"
    fi
done

# TodoMVC needs the SDK's HTTP package and Lit bundler. Run on the host
# before dispatching any other requested modules to the bflat toolchain.
if [ "$TARGET" = wasm ] && [[ " $* " == *" TodoMvc "* ]]; then
    dotnet build web/TodoMvc/Client/TodoMvc.csproj -c Release
    dotnet build web/TodoMvc/FSharp/Client/TodoMvc.fsproj -c Release
    page=bin/wasm/TodoMvc
    mkdir -p "$page" "$page-FSharp"
    cp -R web/TodoMvc/FSharp/Client/bin/Release/zero03/wasm/. "$page-FSharp/"
    cp -R web/TodoMvc/Client/bin/Release/zero03/wasm/. "$page/"
    cp "$page/TodoMvc.wasm" bin/wasm/
    for name in "$@"; do
        shift
        if [ "$name" != TodoMvc ]; then set -- "$@" "$name"; fi
    done
    if [ $# -eq 0 ]; then exit 0; fi
fi

# (Not where the macos job links objects built elsewhere: they were built
# with the generated sources already.)
[ -n "${MAC_OBJECTS_PREBUILT:-}" ] || generate_sources "$@"
if [ -n "$generate_only" ]; then
    # CI compiles the macOS objects in a separate invocation.
    if [ "$TARGET" = mac ]; then prepare_native_handlers MACOS arm64 "$@"; fi
    exit 0
fi

case "$TARGET" in
    wasm)   output() { echo "bin/wasm/$1.wasm"; } ;;
    dos)    output() { echo "bin/dos/$1.exe"; } ;;
    c64)    output() { echo "bin/c64/$1.prg"; } ;;
    cx16)   output() { echo "bin/cx16/$1.prg"; } ;;
    pico2 | r4 | riscv) output() { echo "bin/$TARGET/$1.elf"; } ;;
    win | win-arm64) output() { echo "$WIN_BIN/$1.exe"; } ;;
    mac)    output() { echo "bin/mac/$1"; } ;;
    android) output() { echo "bin/android/$1"; } ;;
    ios)    output() { echo "bin/ios/$1"; } ;;
    gpu)    output() { echo "bin/gpu/$1"; } ;;
    gpu-air) output() { echo "bin/gpu/obj/$1/kernels.ll"; } ;;
    cuda-ptx) output() { echo "bin/cuda/obj/$1/kernels.ptx"; } ;;
    cuda)   output() { echo "bin/cuda/$1"; } ;;
    uefi)   output() { echo "bin/uefi/$1.efi"; } ;;
    native) output() { echo "bin/$1"; } ;;
esac

# Runs ./build.sh with the given arguments in the build container (macOS).
in_container() {
    # WASM_TOOLS must be inside this directory to be visible in the container.
    docker run --rm --platform "$DOCKER_PLATFORM" \
        -v "$PWD:/w" -v "$(cd "$BFLAT_DIR" && pwd):/bflat:ro" -w /w \
        -e BFLAT_DIR=/bflat -e BFLAT_ARCH="$BFLAT_ARCH" -e ARM64_MAX_PAGE_SIZE="$ARM64_MAX_PAGE_SIZE" \
        -e WASM_TOOLS="$WASM_TOOLS" -e BFLAT_EXTRA_FLAGS="${BFLAT_EXTRA_FLAGS:-}" \
        -e KEEP_SYMBOLS="${KEEP_SYMBOLS:-}" -e ZERO_GUARD_PAGES="${ZERO_GUARD_PAGES:-}" -e ZERO_STACK_CHECK="${ZERO_STACK_CHECK:-}" -e ZERO_GUARD_OVERRUNS="${ZERO_GUARD_OVERRUNS:-}" \
        -e ZERO_FIBER_WATCHDOG="${ZERO_FIBER_WATCHDOG:-}" -e ZERO_GUARDS="${ZERO_GUARDS:-}" -e ZERO_LEAK_REPORT="${ZERO_LEAK_REPORT:-}" -e ZERO_ALLOCATION_REPORT="${ZERO_ALLOCATION_REPORT:-}" -e ZERO_TEST_HOOKS="${ZERO_TEST_HOOKS:-}" -e ZERO_PREINIT_LOG="${ZERO_PREINIT_LOG:-}" \
        -e PICO2_CLOCK="${PICO2_CLOCK:-}" -e ARM_DEBUG="${ARM_DEBUG:-}" \
        "$IMAGE" ./build.sh "$@"
}

if { [ "$TARGET" = mac ] || [ "$TARGET" = ios ]; } && [ -n "${MAC_OBJECTS_PREBUILT:-}" ]; then
    run() { :; } # the objects are in bin/mac/obj already
elif [ "$(uname -s)" = Darwin ]; then
    check_bflat
    ensure_image
    run() { in_container "--native-$1" "${@:2}"; }
else
    run() {
        case "$1" in
            dotnet-compat) link_dotnet_compat "${@:2}" ;;
            *) "build_${1//-/_}" "${@:2}" ;;
        esac
    }
fi

case "$TARGET" in
    sdk-payload)
        if ! WIN_CLANG=$(find_dos_clang); then
            echo "Error: no clang that can compile for x86 Windows. Install clang (Xcode's works)." >&2
            exit 1
        fi
        rm -rf "$PAYLOAD_DIR"
        mkdir -p "$PAYLOAD_DIR/native/win-x64" "$PAYLOAD_DIR/native/win-arm64"
        run sdk-payload "$PAYLOAD_DIR"
        sdk/musl.sh "$PAYLOAD_DIR/native" "$WIN_CLANG"
        # F# projects: zerocore as fsc wants it, the BCL types fsc needs, and
        # FSharp.Core. Only the .NET SDK is needed, so it runs on the host.
        ZERO_CHECKED_TEMPORARY=1 fsharp/build-core.sh "$PAYLOAD_DIR/ref/System.Private.CoreLib.dll" "$PAYLOAD_DIR/ref/BflatLib.dll" "$PAYLOAD_DIR/ref/fsharp"
        # What each public method of zerocore (each of its builds above),
        # lib/ and FSharp.Core allocates or waits for, for the warning
        # ZERO027 (scripts/no-alloc/Summary.cs). Also on the host.
        scripts/no-alloc/check.sh --summary "$PAYLOAD_DIR"
        # Windows x64 and arm64: the same win/ files, for each architecture.
        for WIN_ARCH in x64 arm64; do
            win_dirs
            build_win_objects "$WIN_CLANG"
            cp "$WIN_OBJ/start.obj" "$WIN_OBJ/runtime.obj" "$WIN_OBJ/library.obj" "$WIN_OBJ/zerocore.obj" "$PAYLOAD_DIR/native/win-$WIN_ARCH/"
        done
        WIN_ARCH=x64
        win_dirs
        # macOS: Mach-O objects from the same clang (no Apple headers needed),
        # and our libSystem stub, for ld64.lld to link osx-arm64 programs.
        mkdir -p "$PAYLOAD_DIR/native/osx-arm64"
        echo "[clang] mac/{start,runtime,library}.c, zerocore/native/mac-arm64.S -> $PAYLOAD_DIR/native/osx-arm64"
        for name in start runtime library; do
            "$WIN_CLANG" -target arm64-apple-macos12 -O2 -Wall -Wextra -c "mac/$name.c" -o "$PAYLOAD_DIR/native/osx-arm64/$name.o"
        done
        "$WIN_CLANG" -target arm64-apple-macos12 -c zerocore/native/mac-arm64.S -o "$PAYLOAD_DIR/native/osx-arm64/zerocore.o"
        cp mac/libSystem.tbd "$PAYLOAD_DIR/native/osx-arm64/"
        # The iOS simulator: the same C files and stub (which names both
        # platforms) for ld64.lld, and ios/launch.c, which dotnet run starts
        # the program through, as ./run.sh --ios does.
        mkdir -p "$PAYLOAD_DIR/native/iossimulator-arm64"
        echo "[clang] mac/{start,runtime}.c, ios/launch.c, zerocore/native/mac-arm64.S -> $PAYLOAD_DIR/native/iossimulator-arm64"
        for name in start runtime; do
            "$WIN_CLANG" -target "arm64-apple-ios$IOS_MIN-simulator" -O2 -Wall -Wextra -c "mac/$name.c" -o "$PAYLOAD_DIR/native/iossimulator-arm64/$name.o"
        done
        "$WIN_CLANG" -target "arm64-apple-ios$IOS_MIN-simulator" -O2 -Wall -Wextra -c ios/launch.c -o "$PAYLOAD_DIR/native/iossimulator-arm64/launch.o"
        "$WIN_CLANG" -target "arm64-apple-ios$IOS_MIN-simulator" -c zerocore/native/mac-arm64.S -o "$PAYLOAD_DIR/native/iossimulator-arm64/zerocore.o"
        cp mac/libSystem.tbd ios/boot.sh "$PAYLOAD_DIR/native/iossimulator-arm64/"
        # ZeroGpu=Cuda: gpu/cuda.c for each Linux architecture, from the same
        # clang (it declares the few libc functions it calls, so no headers).
        # arm64: atomics inline, as bflat's link has no libgcc for the calls.
        echo "[clang] gpu/cuda.c -> $PAYLOAD_DIR/native/linux-{x64,arm64}/cuda.o"
        "$WIN_CLANG" -target x86_64-linux-gnu -ffreestanding -O2 -Wall -Wextra -c gpu/cuda.c -o "$PAYLOAD_DIR/native/linux-x64/cuda.o"
        "$WIN_CLANG" -target aarch64-linux-gnu -ffreestanding -mno-outline-atomics -O2 -Wall -Wextra -c gpu/cuda.c -o "$PAYLOAD_DIR/native/linux-arm64/cuda.o"
        # ZeroTarget=dotnet: lib/ as source, which the project compiles in
        # (without its hashes, ciphers, certificates and TLS: .NET's own are
        # used), what stands in for zerocore's internals and native code on
        # .NET (dotnet/), and for macOS a library with glibc's names and
        # layouts (mac/runtime.c again, for .NET to load). Linux needs none.
        echo "[cp]    lib/*.cs, dotnet/ -> $PAYLOAD_DIR/dotnet"
        mkdir -p "$PAYLOAD_DIR/dotnet/lib" "$PAYLOAD_DIR/dotnet/compat" "$PAYLOAD_DIR/dotnet/compat-zero" \
            "$PAYLOAD_DIR/dotnet/compat-net" "$PAYLOAD_DIR/dotnet/native/osx"
        cp lib/*.cs zerocore/System/IpLiteral.cs "$PAYLOAD_DIR/dotnet/lib/"
        # (As dotnet/Faithful/Faithful.csproj: lib/'s own cryptography and
        # TLS stay out, all but X25519, which .NET has no type for, and so does
        # WebUtility: lib/ has only HtmlEncode, and would hide .NET's whole class.)
        rm "$PAYLOAD_DIR"/dotnet/lib/Crypto*.cs "$PAYLOAD_DIR/dotnet/lib/SslStream.cs" "$PAYLOAD_DIR"/dotnet/lib/Tls*.cs "$PAYLOAD_DIR/dotnet/lib/WebUtility.cs"
        cp lib/CryptoX25519.cs "$PAYLOAD_DIR/dotnet/lib/"
        # compat/ for programs with lib/ compiled in, and compat-zero/ with
        # lib/'s own types (the default: dotnet/Faithful). With .NET's own
        # (ZeroDotnetTypes=Net) lib/ comes from the ZeroCSharp.Dotnet.Net
        # package, and a C# program compiles only compat-net/'s startup.
        cp dotnet/ZeroCompat/Shims.cs dotnet/ZeroCompat/Fibers.cs dotnet/ZeroCompat/Additions.cs zerocore/Runtime/SignalChain.cs "$PAYLOAD_DIR/dotnet/compat/"
        cp dotnet/Faithful/CryptoBridge.cs dotnet/Faithful/TlsBridge.cs dotnet/Faithful/ZeroStartup.cs "$PAYLOAD_DIR/dotnet/compat-zero/"
        cp dotnet/Sample/ZeroStartup.cs dotnet/ZeroLib/ZeroLib.program.xml dotnet/ZeroLib/ZeroLib.Net.program.xml "$PAYLOAD_DIR/dotnet/compat-net/"
        # The warnings these files give are theirs to answer, not the
        # project's that compiles them in: off for this folder only.
        cp dotnet/payload.editorconfig "$PAYLOAD_DIR/dotnet/zero.editorconfig"
        if [ "$(uname)" = Darwin ]; then
            echo "[clang] dotnet/native/compat-mac.c, mac/runtime.c -> $PAYLOAD_DIR/dotnet/native/osx/libzerocompat.dylib"
            clang -O2 -dynamiclib -arch arm64 -arch x86_64 dotnet/native/compat-mac.c mac/runtime.c \
                -o "$PAYLOAD_DIR/dotnet/native/osx/libzerocompat.dylib"
        else
            # Built on a Mac only. CI's payload is built on Linux: its
            # bflat-macos job builds the library and pack adds it
            # (.github/workflows/sdk.yml). A package without it gives ZERO016
            # for ZeroTarget=dotnet on a Mac.
            echo "Warning: no libzerocompat.dylib in the payload (not on a Mac): ZeroTarget=dotnet won't build on macOS with it." >&2
        fi
        # Windows: win/runtime.c again, as a DLL.
        build_dotnet_compat "$WIN_CLANG" "$PAYLOAD_DIR/dotnet/native"
        # Android (arm64): bflat links as for Linux, against the layout's
        # Bionic (--libc bionic), with the Linux arm64 zerocore and
        # android/runtime.c, the glibc names lib/ uses that Bionic lacks.
        mkdir -p "$PAYLOAD_DIR/native/android-arm64"
        echo "[clang] android/runtime.c -> $PAYLOAD_DIR/native/android-arm64"
        cp "$PAYLOAD_DIR/native/linux-arm64/zerocore.o" "$PAYLOAD_DIR/native/android-arm64/"
        "$WIN_CLANG" -target aarch64-linux-android21 -O2 -ffreestanding -fPIC -Wall -Wextra -c android/runtime.c -o "$PAYLOAD_DIR/native/android-arm64/runtime.o"
        # dotnet run's launcher, which quotes the arguments for adb shell.
        cp android/dotnet-run.sh "$PAYLOAD_DIR/native/android-arm64/"
        # zero-bitcode, which builds C64 programs from the IL (a .NET program,
        # the same on every host).
        echo "[dotnet] sdk/ZeroCSharp.Bitcode -> $PAYLOAD_DIR/tools/zero-bitcode"
        dotnet publish sdk/ZeroCSharp.Bitcode -c Release -o "$PAYLOAD_DIR/tools/zero-bitcode" -v q -nologo
        rm -f "$PAYLOAD_DIR/tools/zero-bitcode/"*.pdb
        dotnet "$PAYLOAD_DIR/tools/zero-bitcode/zero-bitcode.dll" library-enumerators "$PAYLOAD_DIR"
        dotnet "$PAYLOAD_DIR/tools/zero-bitcode/zero-bitcode.dll" temporary-contracts \
            "$PAYLOAD_DIR/ref/BflatLib.dll" "$PAYLOAD_DIR/tools/zero-bitcode/temporary-contracts.txt"
        # The same reflection API on ZeroTarget=dotnet uses .NET's metadata.
        dotnet build sdk/ZeroCSharp.Reflection -c Release -v q -nologo
        cp sdk/ZeroCSharp.Reflection/bin/Release/net10.0/Zero.Reflection.dll "$PAYLOAD_DIR/dotnet/"
        # zero-fsshapes, which writes the shapes of an F# project's [<Shape>]
        # types before fsc compiles it, with its own F# compiler service.
        echo "[dotnet] sdk/ZeroCSharp.FSharpShapes -> $PAYLOAD_DIR/tools/zero-fsshapes"
        dotnet publish sdk/ZeroCSharp.FSharpShapes -c Release -o "$PAYLOAD_DIR/tools/zero-fsshapes" -v q -nologo
        rm -f "$PAYLOAD_DIR/tools/zero-fsshapes/"*.pdb
        # The [LibraryImport] generator, which the C# compiler loads.
        echo "[dotnet] sdk/ZeroCSharp.Layouts -> $PAYLOAD_DIR/tools/zero-layouts"
        dotnet publish sdk/ZeroCSharp.Layouts -c Release -o "$PAYLOAD_DIR/tools/zero-layouts" -v q -nologo
        rm -f "$PAYLOAD_DIR/tools/zero-layouts/"*.pdb
        echo "[dotnet] sdk/ZeroCSharp.LibraryImport -> $PAYLOAD_DIR/analyzers"
        dotnet build sdk/ZeroCSharp.LibraryImport -c Release -o "$PAYLOAD_DIR/analyzers" -v q -nologo
        # The [JsonSerializable] generator, for lib/'s JsonSerializer.
        echo "[dotnet] sdk/ZeroCSharp.Json -> $PAYLOAD_DIR/analyzers"
        dotnet build sdk/ZeroCSharp.Json -c Release -o "$PAYLOAD_DIR/analyzers" -v q -nologo
        # The XmlSerializer generator, for lib/'s XmlSerializer.
        echo "[dotnet] sdk/ZeroCSharp.Xml -> $PAYLOAD_DIR/analyzers"
        dotnet build sdk/ZeroCSharp.Xml -c Release -o "$PAYLOAD_DIR/analyzers" -v q -nologo
        # The [Shape] generator, for lib/Shapes.cs.
        echo "[dotnet] sdk/ZeroCSharp.Shapes -> $PAYLOAD_DIR/analyzers"
        dotnet build sdk/ZeroCSharp.Shapes -c Release -o "$PAYLOAD_DIR/analyzers" -v q -nologo
        # The code that carries [ThreadStatic] fields between fibers' threads
        # on ZeroTarget=dotnet (dotnet/ZeroCompat/Fibers.cs).
        echo "[dotnet] sdk/ZeroCSharp.ThreadStatics -> $PAYLOAD_DIR/analyzers"
        dotnet build sdk/ZeroCSharp.ThreadStatics -c Release -o "$PAYLOAD_DIR/analyzers" -v q -nologo
        rm -f "$PAYLOAD_DIR/analyzers/"*.pdb "$PAYLOAD_DIR/analyzers/"*.deps.json
        # UEFI: efi/'s objects for each architecture, and libm as one library.
        for arch in x64 arm64; do
            BFLAT_ARCH=$arch UEFI_OBJ=$PAYLOAD_DIR/native/uefi-$arch.obj build_uefi_objects "$WIN_CLANG"
            BFLAT_ARCH=$arch run uefi-lib "$PAYLOAD_DIR/native/uefi-$arch.obj"
            mkdir -p "$PAYLOAD_DIR/native/uefi-$arch"
            mv "$PAYLOAD_DIR/native/uefi-$arch.obj"/{start,runtime,machine,stack,zerocore}.obj \
                "$PAYLOAD_DIR/native/uefi-$arch.obj/libm.lib" "$PAYLOAD_DIR/native/uefi-$arch/"
            rm -rf "$PAYLOAD_DIR/native/uefi-$arch.obj"
        done
        # The notices programs built with the payload must pass on: zerocore's,
        # lib/'s and the F# libraries', in one file.
        for notices in zerocore/THIRD-PARTY-NOTICES.txt lib/THIRD-PARTY-NOTICES.txt fsharp/THIRD-PARTY-NOTICES.txt; do
            echo "======== $notices ========"
            echo
            cat "$notices"
            echo
        done > "$PAYLOAD_DIR/THIRD-PARTY-NOTICES.txt"
        {
            echo "zero-csharp $(git rev-parse HEAD)"
            # BFLAT_COMMIT when the layouts came without their checkout (CI's cache).
            echo "bflat ${BFLAT_COMMIT:-$(git -C "${BFLAT_FORK:-../bflat}" rev-parse HEAD 2>/dev/null || echo unknown)}"
        } > "$PAYLOAD_DIR/VERSIONS.txt"
        exit 0
        ;;
    dotnet-compat)
        if ! WIN_CLANG=$(find_dos_clang); then
            echo "Error: no clang that can compile for x86 Windows. Install clang (Xcode's works)." >&2
            exit 1
        fi
        build_dotnet_compat "$WIN_CLANG" dotnet/out
        exit 0 ;;
    il)
        if [ "$(uname -s)" = Darwin ]; then in_container --native-il; else build_il; fi
        exit 0 ;;
    must-not-compile)
        status=0
        rm -rf bin/must-not-compile
        if [ "$(uname -s)" = Darwin ]; then in_container --native-must-not-compile || status=$?; else build_must_not_compile || status=$?; fi
        check_must_not_compile_bitcode || status=$((status + $?))
        exit "$status" ;;
    wasm)
        # On macOS clang and ILC run in Linux. Inspect candidate loops
        # between those steps with the same host tool as the SDK.
        build_bitcode_tool
        run wasm-ir "$@"
        if [[ " $* " == *" Beacon "* ]]; then build_beacon_fsharp; fi
        loops=()
        for name in "$@"; do
            if compgen -G "bin/wasm/obj/$name/*.loops.ll" > /dev/null; then
                loops+=("bin/wasm/obj/$name")
            fi
        done
        if [ ${#loops[@]} -gt 0 ]; then
            zero_bitcode wasm-loops "${loops[@]}"
        fi
        run wasm-link "$@" ;;
    native)
        build_trace_tool
        prepare_native_loops "linux-$BFLAT_ARCH" clang "$@"
        if [ "$(uname -s)" = Darwin ]; then in_container --native "$@"; else build_native "$@"; fi ;;
    mac)
        if [ "$(uname -s)" != Darwin ] || [ "$(uname -m)" != arm64 ]; then
            echo "Error: --mac builds on a Mac with Apple Silicon: it links with Apple's linker." >&2
            exit 1
        fi
        build_trace_tool
        run mac-objects "$@"
        build_mac_link "${MAC_CC:-clang}" "$@"
        ;;
    ios)
        if [ "$(uname -s)" != Darwin ] || [ "$(uname -m)" != arm64 ]; then
            echo "Error: --ios builds on a Mac with Apple Silicon: it links with Apple's linker, for the iOS simulator." >&2
            exit 1
        fi
        if ! xcrun --sdk iphonesimulator --show-sdk-path > /dev/null 2>&1; then
            echo "Error: no iOS simulator SDK. Install Xcode with the iOS platform (Xcode > Settings > Components)." >&2
            exit 1
        fi
        build_bitcode_tool
        run mac-objects "$@"
        build_ios_link "${MAC_CC:-clang}" "$@"
        ;;
    gpu)
        if [ "$(uname -s)" != Darwin ] || [ "$(uname -m)" != arm64 ]; then
            echo "Error: --gpu builds on a Mac with Apple Silicon: the kernels run on its GPU, through Metal." >&2
            exit 1
        fi
        check_metal
        build_bitcode_tool
        mkdir -p bin/gpu
        run gpu-bitcode "$@"
        run mac-objects "$@"
        build_gpu_link "${MAC_CC:-clang}" "$@"
        ;;
    gpu-air)
        # Everything but Metal: what can break when zerocore, lib/ or the
        # compiler change, checked on any machine with ./setup.sh --wasm.
        build_bitcode_tool
        run gpu-ir "$@"
        for name in "$@"; do
            zero_bitcode ll2air "$GPU_OBJ/$name/kernels.ll" "$name" "$GPU_OBJ/$name"/ll/*.ll
            echo "[gpu]   $name: $(grep -c '^define void @' "$GPU_OBJ/$name/kernels.ll") kernels -> $GPU_OBJ/$name/kernels.ll"
        done
        ;;
    cuda-ptx | cuda)
        build_bitcode_tool
        run gpu-ir "$@"
        build_cuda_ptx "$@"
        if [ "$TARGET" = cuda ]; then
            build_cuda_objects "$@"
            run cuda-link "$@"
        fi
        ;;
    win | win-arm64)
        build_trace_tool
        if ! WIN_CLANG=$(find_dos_clang "${WIN_TARGET[1]}"); then
            echo "Error: no clang that can compile for Windows. Install clang (Xcode's works)." >&2
            exit 1
        fi
        build_win_objects "$WIN_CLANG"
        prepare_native_loops "win-$WIN_ARCH" "$WIN_CLANG" "$@"
        run "$TARGET" "$@"
        ;;
    android)
        build_trace_tool
        if ! ANDROID_CLANG=$(find_dos_clang); then
            echo "Error: no clang that can compile for arm64 Android. Install clang (Xcode's works)." >&2
            exit 1
        fi
        build_android_objects "$ANDROID_CLANG"
        # The container (on macOS) builds for arm64 whatever the host is.
        BFLAT_ARCH=arm64 run android "$@"
        ;;
    uefi)
        prepare_native_handlers UEFI "$BFLAT_ARCH" "$@"
        if ! UEFI_CLANG=$(find_dos_clang); then
            echo "Error: no clang that can compile for Windows targets. Install clang (Xcode's works)." >&2
            exit 1
        fi
        mkdir -p bin/uefi
        build_uefi_objects "$UEFI_CLANG"
        run uefi "$@"
        ;;
    dos)
        if ! DOS_CLANG=$(find_dos_clang); then
            echo "Error: no clang that can compile for 32-bit x86. Run ./setup.sh --dos" >&2
            exit 1
        fi
        build_bitcode_tool
        run dos-bitcode "$@"
        build_dos_objects "$DOS_CLANG" "$@"
        run dos-link "$@"
        objdump=$(dirname "$DOS_CLANG")/llvm-objdump
        [ -x "$objdump" ] || objdump=$(command -v llvm-objdump || true)
        # Needed, not only for the check: plain_bsf makes LLVM's code 386 code.
        if [ -z "$objdump" ]; then
            echo "Error: no llvm-objdump next to $DOS_CLANG or on PATH: needed to make the programs 386 code. Run ./setup.sh --dos" >&2
            exit 1
        fi
        plain_bsf "$objdump" "$@"
        check_386 "$objdump" "$@"
        echo "[dos]   checked: no instruction newer than a 386/387"
        ;;
    c64)
        check_c64
        build_bitcode_tool
        run c64-bitcode "$@"
        build_c64_programs "$@"
        ;;
    c64-must-not-build)
        check_c64
        build_bitcode_tool
        run c64-must-not-build-bitcode
        check_c64_must_not_build
        exit $? ;;
    cx16)
        check_cx16
        build_bitcode_tool
        run cx16-bitcode "$@"
        build_cx16_programs "$@"
        ;;
    pico2 | r4)
        check_arm
        build_bitcode_tool
        run arm-bitcode "$TARGET" "$@"
        build_arm_programs "$TARGET" "$@"
        print_arm_sizes "$TARGET" "$@"
        exit 0
        ;;
    riscv)
        build_bitcode_tool
        # No native routines for RISC-V yet: its samples keep their C#.
        run arm-bitcode riscv "$@"
        build_riscv_programs "$@"
        print_riscv_sizes "$@"
        exit 0
        ;;
esac

echo
for name in "$@"; do
    printf '%-12s %8d bytes\n' "$name" "$(wc -c < "$(output "$name")")"
done
