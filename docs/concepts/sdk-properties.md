---
title: SDK properties
index: 10
---

# SDK properties

The MSBuild properties a `ZeroCSharp.Sdk` project can set. Set them on the command line with `-p:`,
or in the project file. `dotnet build -v:n` shows bflat's arguments on a `bflat arguments:` line.
[How a project builds](how-a-project-builds.html) explains Debug and Release and what the build does.

## Target

| Property | Values | Default |
|---|---|---|
| `ZeroTarget` | `linux-x64`, `linux-arm64`, `win-x64`, `win-arm64`, `osx-arm64`, `iossimulator-arm64`, `android-arm64`, `uefi-x64`, `uefi-arm64`, `wasm` (from SDK 0.22.0 on), `c64`, `cx16`, `pico2`, `r4`, `dotnet` ([Targets](targets.html)) | the build machine's |
| `ZeroTargets` | several of those, built by one `dotnet build` ([Build for several targets](../how-to/platforms/build-for-several-targets.html)) | none |
| `ZeroWasmModule` | `page`: a `wasm` module that stays loaded in a web page ([Make web components](../how-to/web/make-web-components.html)); from SDK 0.22.0 on | a WASI program |
| `ZeroWasmDebug` | `true` keeps DWARF source locations in the module for [browser debugging](../how-to/web/build-for-webassembly.html#debug-a-page-in-vs-code) (SDK 0.26.0 or later) | `false` |
| `ZeroGpu` | `Metal` (with `osx-arm64`) or `Cuda` (with `linux-x64` or `linux-arm64`, experimental): the program's `[RuntimeExport]` kernels are compiled for the GPU too ([Run code on the GPU](../how-to/speed/run-code-on-the-gpu.html)) | none |
| `ZeroIosMinimum` | the oldest iOS an `iossimulator-arm64` program starts on | `17.0` |
| `ZeroIosSimulator` | the simulator `dotnet run` runs an `iossimulator-arm64` program in, by name (`iPhone 16`) or UDID | the booted one, else the first iPhone |
| `ZeroAdb` | the adb `dotnet run` runs an `android-arm64` program through | `ANDROID_HOME`'s, else Android Studio's, else `adb` on `PATH` |
| `ZeroRun` | `board`: `dotnet run` runs a `pico2` program on a real Pico 2 ([Build for microcontrollers](../how-to/platforms/build-for-microcontrollers.html#with-dotnet-build)) | `qemu` |
| `NativeLib` | `Shared`, with `OutputType` `Library`: a native library in `native/` instead of a zero library ([Build a native library](../how-to/libraries/build-a-native-library.html)) | none |

The C64's and the X16's own properties (`ZeroC64ShadowStack`, `ZeroC64StackReserve`,
`ZeroC64FastMultiply`, `ZeroCx16Heap`) are in [Fit in 50 KB](../how-to/retro/fit-in-50-kb.html) and
[Build for the Commander X16](../how-to/retro/build-for-cx16.html).

## Code and size

| Property | Values | Default |
|---|---|---|
| `ZeroOptimizeFor` | `None` (bflat's `-O0`), `Speed`, or `Size` (bflat's `-Os`) | `None` in Debug, `Speed` otherwise; `wasm`, `c64`, `cx16`, `pico2` and `r4` are optimized either way |
| `ZeroReflection` | `None`, `Automatic` or `Full` for C# and F# executables. [Use reflection in zero mode](../how-to/libraries/use-reflection.html) explains type selection and size costs. Experimental, added after SDK 0.26.0. | `None` |
| `ZeroInstructionSet` | passed to bflat as `-m`, e.g. `x86-64-v3` or `dotprod` ([Use SIMD](../how-to/speed/use-simd.html)) | none |
| `ZeroStripSymbols` | `true`: no debug information and no symbol table, about half of a Linux or macOS program; a Linux program also leaves out its section headers (about 2.5 KB), which tools that change a program after it's built (patchelf, objcopy, strip) need, and its unwind tables (see `ZeroUnwindTables`); `false` keeps them all, for a debugger or those tools | `false` in Debug, `true` otherwise |
| `ZeroUnwindTables` | Linux programs with `ZeroStripSymbols`: `false` leaves out the unwind tables (15 to 20% of a program), which only the crash trace reads; `true` keeps them. Unset, they're left out unless `StackTraceSupport` is `true` or the program links a C library (`ZeroLinkLibrary`), whose C++ code may need its own to throw | unset |
| `ZeroIdeographOrders` | `false`: leave out Chinese's, Japanese's and Korean's own orders of ideographs (pinyin, strokes, Japan's, hanja by their reading), about 300 KB of a program that compares with those cultures; they then sort ideographs by radical and strokes, as other cultures do ([Strings](strings.html)) | `true` |

## C libraries

| Property | Values | Default |
|---|---|---|
| `ZeroDllImports` | more libraries whose `[DllImport]`s are bound when linking, besides `libc` and `libm.so.6`, which always are | none |
| `ZeroLibraryPath` | folders, separated by `;`, searched first for the C libraries `ZeroLinkLibrary` names | none |

`ZeroLinkLibrary`, `ZeroNativeInput` and `ZeroNativeSource` are items, not properties:
[Call C libraries](../how-to/platforms/call-c-libraries.html) and
[Write C and assembly](../how-to/libraries/write-c-and-assembly.html).

## Checks and reports

A Debug build (what `dotnet build` and `dotnet run` make) turns on more checks than a Release one, on
the targets where they're cheap enough.

| Property | Values | Default |
|---|---|---|
| `ZeroDebugChecks` | `true`: `Arena.DebugChecks` on from the program's first arena ([Catch arena mistakes](../how-to/memory/catch-arena-mistakes.html)) | `true` in Debug for Linux, macOS, Windows, the iOS simulator, Android and .NET, `false` otherwise |
| `ZeroGuardPages` | `true`: `Arena.PageProtection` set to `UseAfterFree` from the program's first arena | `true` in Debug for Linux, macOS, Windows and the iOS simulator, except native libraries; `false` otherwise |
| `ZeroLeakReport` | `true`: when `Main` returns, standard error lists arenas never destroyed, object scopes never disposed and `NativeMemory` blocks never freed, made more than once from the same place ([Find leaks](../how-to/memory/find-memory-leaks.html#read-the-exit-report)) | `true` in Debug for arm64 Linux, macOS, the iOS simulator and Android; `false` otherwise |
| `ZeroAllocationReport` | `true`: when the program ends, standard error ranks the places whose `new` was never freed ([Find where scopes belong](../how-to/memory/find-memory-leaks.html#objects-that-pile-up-on-the-heap)) | `false` |
| `StackTraceSupport` | `true`: a program that stops on a mistake prints, under why, a line of addresses saying where it was, and the build writes the linker's map next to it, which `dotnet run` and the `ZeroNameTrace` target name them from ([Debug a program](../how-to/errors/debug-a-program.html)); about 1.4 KB on Linux, 600 bytes on macOS | `true` in Debug, `false` otherwise |
| `ZeroTraceNames` | `false`: `dotnet run` starts the program directly, without naming the methods of its trace | `true` |
| `ZeroHandlersCheck` | `false`: no warning ZERO027 for an interrupt handler, or a `[NoAlloc]` or `[NoLock]` method, that allocates or waits ([Check that a method never allocates or waits](../how-to/memory/check-a-method-never-allocates.html)); from SDK 0.22.0 on | `true` |
