---
title: SDK properties
index: 2
---

# SDK properties

This page lists the settings that a project made with `ZeroCSharp.Sdk` can have, with their
defaults. Look up the one you need. You don't have to set any of them to build a program.

You can set a property in two places. In the project file, it holds for every build:

```xml
<PropertyGroup>
  <ZeroTarget>win-x64</ZeroTarget>
</PropertyGroup>
```

On the command line, after `-p:`, it holds for that build only, and it wins over the project
file:

```bash
dotnet build -p:ZeroTarget=win-x64
```

Some defaults depend on whether the build is **Debug**, which `dotnet build` and `dotnet run`
make, or **Release**, which `dotnet publish` and `-c Release` make. [How a project
builds](how-a-project-builds.html#debug-and-release) explains the two.

To see what a property changed, run `dotnet build -v:n`. The line that starts with
`bflat arguments:` shows what the SDK told [bflat](glossary.html#bflat), the compiler.

## Choose what to build

| Property | What it does | Values | Default |
|---|---|---|---|
| `ZeroTarget` | Chooses the kind of machine the program is for ([Build for another target](../platforms/build-for-another-target.html)) | `linux-x64`, `linux-arm64`, `linux-musl-x64`, `linux-musl-arm64`, `win-x64`, `win-arm64`, `osx-arm64`, `iossimulator-arm64`, `android-arm64`, `uefi-x64`, `uefi-arm64`, `wasm` (SDK 0.22.0 or later), `c64`, `cx16`, `pico2`, `r4`, `dotnet` | the machine you build on |
| `ZeroTargets` | Builds for several of these with one command ([Build for several targets](../platforms/build-for-another-target.html#build-for-several-targets)) | target names, separated by `;` | none |
| `NativeLib` | With `OutputType` set to `Library`, makes a native library that C and other languages can call, in the folder `native/` ([Build a native library](../guides/libraries/build-a-native-library.html)) | `Shared` | none: a library for other zero projects |
| `ZeroDotnetTypes` | With `ZeroTarget=dotnet`, chooses whose `Task`, streams and sockets the program uses ([Build for .NET](../platforms/build-for-dotnet.html)) | `Zero` (this library's) or `Net` (.NET's own) | `Zero` |
| `ZeroGpu` | Also compiles the methods marked `[RuntimeExport]` for the graphics processor ([Run code on the GPU](../guides/speed/run-code-on-the-gpu.html)) | `Metal` with `osx-arm64`, or `Cuda` with `linux-x64` or `linux-arm64` (experimental) | none |

## Settings for one target

| Property | What it does | Values | Default |
|---|---|---|---|
| `ZeroMuslDir` | For `linux-musl-x64` and `linux-musl-arm64`: links with your own build of the C library musl ([Build a static Linux program](../platforms/build-for-another-target.html#use-your-own-build-of-musl)) | a folder | the musl in the SDK |
| `ZeroIosMinimum` | For `iossimulator-arm64`: the oldest iOS the program starts on | a version | `17.0` |
| `ZeroIosSimulator` | For `iossimulator-arm64`: the simulator that `dotnet run` uses | a name such as `iPhone 16`, or a UDID | the one that is running, or else the first iPhone |
| `ZeroAdb` | For `android-arm64`: the `adb` tool that `dotnet run` uses to reach the phone | a path | the one in `ANDROID_HOME`, or else Android Studio's, or else `adb` on `PATH` |
| `ZeroWasmModule` | For `wasm`: makes a module that a web page loads and keeps, instead of a program that runs once ([Make web components](../platforms/web/make-web-components.html)). SDK 0.22.0 or later | `page` | a program for a WebAssembly runtime such as wasmtime |
| `ZeroWasmDebug` | For `wasm`: keeps the source locations in the module, so that a [browser's debugger](../platforms/web/build-for-webassembly.html#debug-a-page-in-vs-code) can show your code. SDK 0.26.0 or later | `true`, `false` | `false` |
| `ZeroRun` | For `pico2`: whether `dotnet run` uses a real board or an emulator ([Run on a real Pico 2](../platforms/microcontrollers/run-on-a-real-pico-2.html)) | `board`, `qemu` | `qemu` |

The Commodore 64 and the Commander X16 have properties of their own: `ZeroC64ShadowStack`
and `ZeroC64StackReserve` are in [Fit in 50 KB](../platforms/c64/fit-in-50-kb.html),
`ZeroC64FastMultiply` is in [Make a C64 program
faster](../platforms/c64/use-more-c64-memory.html#faster-multiplication), and `ZeroCx16Heap` is in
[Fit a large program on the X16](../platforms/x16/use-banked-ram-on-the-x16.html#more-heap).

<a id="code-and-size"></a>

## Make the program faster or smaller

| Property | What it does | Values | Default |
|---|---|---|---|
| `ZeroOptimizeFor` | Chooses between fast code, small code, and code that a debugger can follow line by line. No effect on `wasm`, `c64`, `cx16`, `pico2` and `r4`, which are always optimized | `Speed`, `Size`, `None` | `None` in Debug, `Speed` otherwise |
| `ZeroInstructionSet` | Lets the program use newer processor instructions. It then doesn't run on a processor without them ([Use SIMD](../guides/speed/use-simd.html#use-simd)) | for example `x86-64-v3` or `dotprod` | none |
| `ZeroStripSymbols` | Leaves out the information that a debugger needs, which is about half of a Linux or macOS program. See [below](#what-zerostripsymbols-leaves-out) | `true`, `false` | `false` in Debug, `true` otherwise |
| `ZeroUnwindTables` | For Linux programs that `ZeroStripSymbols` makes smaller: whether to keep the unwind tables. See [below](#when-the-unwind-tables-are-kept) | `true`, `false` | decided by the build |
| `ZeroReflection` | Lets the program look up properties and methods by name, for types chosen when you build ([Use reflection](../guides/generated-code/use-reflection.html)). For programs only, not libraries. Experimental, SDK 0.27.0 or later | `None`, `Automatic`, `Full` | `None` |
| `ZeroVariantDispatch` | Lets a `List<string>` be used as an `IEnumerable<object>` ([Casts and variance](../from-dotnet/what-works.html#casts-and-variance)) | `true`, `false` | `false` for `c64`, `cx16` and `r4`, `true` otherwise |
| `ZeroIdeographOrders` | Set it to `false` to leave out the special sort orders for Chinese, Japanese and Korean, about 300 KB in a program that sorts text for those cultures. It then sorts their characters by radical and strokes, as other cultures do ([Sort text](../guides/text/use-cultures-and-sort-text.html#leave-out-the-chinese-japanese-and-korean-orders)) | `true`, `false` | `true` |

### What ZeroStripSymbols leaves out

With `true`, the program has no debug information and no symbol table, which is the list of its
functions' names. A Linux program also loses its section headers, about 2.5 KB. Tools that change
a finished program, such as `patchelf`, `objcopy` and `strip`, need those. Set the property to
`false` to use a debugger or one of these tools on a Release build.

### When the unwind tables are kept

Unwind tables describe how to go from a function back to the one that called it. They are 15 to
20% of a Linux program. The library itself reads them only to say where a program crashed. C++
code needs its own to throw an exception.

So the build leaves them out, except in two cases: when `StackTraceSupport` or
`ZeroAllocationReport` is `true` on x64, and when the program links a C library with
`ZeroLinkLibrary`, which may contain C++. On arm64 the crash report works without them. Set
`ZeroUnwindTables` to `true` or `false` to decide yourself.

## C libraries

| Property | What it does | Values | Default |
|---|---|---|---|
| `ZeroLibraryPath` | Says where to look first for the C libraries that `ZeroLinkLibrary` names | folders, separated by `;` | none |
| `ZeroDllImports` | Lets `[DllImport]` name more libraries besides `libc` and `libm.so.6`, which always work. It doesn't add the library to the program, so use it only when something else already does | library names, separated by `;` | none |
| `ZeroClang` | Chooses the C compiler for your own C and assembly files ([Add C or assembly to a project](../guides/libraries/write-c-and-assembly.html)) | a path | the `clang` that the build finds |
| `ZeroNativeIncludePath` | Says where else those files' `#include` lines look | folders, separated by `;` | none |

`ZeroLinkLibrary`, `ZeroNativeInput` and `ZeroNativeSource` aren't properties. They are items, so
they go in an `ItemGroup`:

```xml
<ItemGroup>
  <ZeroLinkLibrary Include="sqlite3" />
</ItemGroup>
```

[Call C libraries](../guides/libraries/call-c-libraries.html#call-c-libraries) explains the first two, and [Add C or assembly to a project](../guides/libraries/write-c-and-assembly.html) the third.

<a id="checks-and-reports"></a>

## Checks and reports while the program runs

These find mistakes with memory. An [arena](glossary.html#arena) is a block of memory that you
free all at once. All of these properties are `true` or `false`.

| Property | What `true` does | Default |
|---|---|---|
| `ZeroDebugChecks` | Stops the program when it uses an arena or a collection in a wrong way, such as after it was freed ([Choose which arena checks run](../memory/checks/arena-check-settings.html)). It sets `Arena.DebugChecks` before the first arena is made. It also makes the library check its own lists of waiting [fibers](glossary.html#fiber) | `true` in Debug for Linux, macOS, Windows, the iOS simulator, Android and .NET |
| `ZeroGuardPages` | Stops the program when it reads arena memory that was freed. It sets `Arena.PageProtection` to `UseAfterFree` before the first arena is made | `true` in Debug for Linux, macOS, Windows and the iOS simulator, but not in a native library |
| `ZeroLeakReport` | When `Main` returns, lists the arenas, object scopes and `NativeMemory` blocks that weren't freed, if the same place made more than one ([Find leaks](../memory/checks/find-memory-leaks.html#read-the-exit-report)) | `true` in Debug for arm64 Linux, macOS, the iOS simulator and Android |
| `ZeroAllocationReport` | When the program ends, lists the places whose objects were never freed, the largest first ([Objects that pile up](../memory/checks/find-memory-leaks.html#find-what-fills-the-heap)) | `false` |
| `StackTraceSupport` | When the program stops on a mistake, prints where it was, as a line of addresses. The build keeps a map next to the program that turns them into method names ([Find where a program stopped](../errors/debug-a-program.html#find-where-a-program-stopped)). It adds about 1.4 KB on Linux and 600 bytes on macOS | `true` in Debug |
| `ZeroTraceNames` | `dotnet run` turns those addresses into method names. With `false`, it starts the program directly | `true` |

Where the table names only Debug or some targets, the default is `false` everywhere else. The
reports go to standard error.

## Prove contracts during a build

Set [`ZeroProve`](../errors/prove/prove-with-contracts.html#prove-on-every-build)
to `true` to check contracts for each native target with DotNetProve. The default
is `false`. The SDK in this checkout includes this option.

## Warnings while you build

The build also looks for some mistakes in the code. Set the property to `false` to skip a check.
[Let the build check your code](../errors/check-at-build-time.html) shows each warning and
how to fix it.

| Property | Warning | What it looks for | Default |
|---|---|---|---|
| `ZeroStaticsCheck` | `ZERO025` | A static field that is filled the first time it is used, which can end up pointing at freed memory | `true` |
| `ZeroHandlersCheck` | `ZERO027` | An interrupt handler, or a method marked `[NoAlloc]` or `[NoLock]`, that allocates memory or waits ([Check that a method never allocates](../memory/checks/check-a-method-never-allocates.html)). SDK 0.22.0 or later | `true` |
| `ZeroThreadCaptureCheck` | `ZERO028` | An arena or a collection that two threads use at once | `true` |

## Properties explained with their feature

These are needed only with one feature, and its page explains them:

| Property | Feature |
|---|---|
| `ZeroBoardSerial`, `ZeroBoardTimeout` | [Run on a real Pico 2](../platforms/microcontrollers/run-on-a-real-pico-2.html) |
| `ZeroCudaClang`, `ZeroCudaArch` | [Run on NVIDIA GPUs](../guides/speed/run-code-on-the-gpu.html#run-on-nvidia-gpus) |
| `ZeroInterop`, `ZeroInteropClass` | [Build a native library](../guides/libraries/build-a-native-library.html) that .NET programs call |
| `ZeroCheckReferencedTables` | [Build tables at compile time](../guides/generated-code/build-tables-at-compile-time.html) |
