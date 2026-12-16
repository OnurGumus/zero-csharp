---
title: Build for WebAssembly
index: 2
---

# Build for WebAssembly

On .NET, C# reaches WebAssembly through Blazor WebAssembly, or the `wasm-tools` workload for
ahead-of-time compiling: either way the app ships .NET's runtime, compiled to WebAssembly, and the
framework's assemblies, which load before your code runs. A zero program compiles to a module with
no runtime in it: a WASI program of a few tens of kilobytes that wasmtime runs from a terminal, or a
module a web page loads ([Make web components](make-web-components.html)). This guide builds a WASI
program.

## A WASI program

`WordCount` counts the lines, words and characters of its standard input, as `wc` does. It is
written as for .NET, reading a character at a time with `Console.Read`, which allocates nothing, so
any size of input fits ([Read input](../text/read-input.html) shows the other ways to read):

<!-- sample: samples/WordCount.cs count -->
```csharp
public static int Main(string[] args)
{
    int lines = 0, words = 0, chars = 0;
    bool inWord = false;
    int c;
    while ((c = Console.Read()) >= 0)
    {
        chars++;
        if (c == '\n')
            lines++;
        if (char.IsWhiteSpace((char)c))
            inWord = false;
        else if (!inWord)
        {
            inWord = true;
            words++;
        }
    }
    Console.WriteLine($"{lines} lines, {words} words, {chars} chars");
    return chars == 0 ? 1 : 0;
}
```

<div class="fs-alt"></div>

<!-- sample: samples/WordCount.fs count -->
```fsharp no-check reason="the SDK tests run this sample natively and with wasmtime"
open System

[<EntryPoint>]
let main _ =
    let mutable lines = 0
    let mutable words = 0
    let mutable chars = 0
    let mutable inWord = false
    let mutable c = Console.Read()
    while c >= 0 do
        chars <- chars + 1
        if char c = '\n' then lines <- lines + 1
        if Char.IsWhiteSpace(char c) then
            inWord <- false
        elif not inWord then
            inWord <- true
            words <- words + 1
        c <- Console.Read()
    printfn "%d lines, %d words, %d chars" lines words chars
    if chars = 0 then 1 else 0
```

From SDK 0.22.0 on, a project builds for WebAssembly with `ZeroTarget=wasm`.
Use [`samples/WordCount.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/WordCount.cs)
with `WordCount.csproj`, or [`samples/WordCount.fs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/WordCount.fs)
with `WordCount.fsproj`. Copy the source next to the project file. For F#, keep the
`Compile` item so the compiler sees the file.

```xml
<Project Sdk="ZeroCSharp.Sdk/0.25.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <ZeroTarget>wasm</ZeroTarget>
  </PropertyGroup>
  <ItemGroup Condition="'$(MSBuildProjectExtension)' == '.fsproj'">
    <Compile Include="WordCount.fs" />
  </ItemGroup>
</Project>
```

```bash
dotnet build                          # bin/Debug/zero03/wasm/WordCount.wasm
dotnet run < notes.txt                # runs it with wasmtime
```

```text
4 lines, 9 words, 47 chars
```

`dotnet run` runs the module with wasmtime and passes its exit code on. The module is a WASI 0.1
program, so another WASI 0.1 runtime can run it too, though wasmtime is the one the tests use:

```bash
wasmtime run bin/Debug/zero03/wasm/WordCount.wasm < notes.txt
```

In [F#](../fsharp/write-fsharp.html), both top-level code and an `[<EntryPoint>]` function
work. A program run with `dotnet run -p:ZeroTarget=wasm -- one two` receives
`[| "one"; "two" |]` as its argument array.

The first build downloads NativeAOT-LLVM, the WASI SDK and wasmtime; on a Mac it needs Docker
([Targets that download tools](../../get-started/install-with-dotnet.html#targets-that-download-tools)).
The optimized C# module built by `./build.sh --wasm WordCount` is 22 KB.

A WASI module sees only the folders its runtime grants it. `File.ReadAllText("notes.txt")` works
under `wasmtime run --dir=. ...`, and fails with the file not found without it.

## What's different

- **32-bit pointers.** Structs that hold pointers are smaller, so code that prints sizes prints smaller
  numbers: the arena byte counts in Arena and Collections differ, and `test.sh` checks only their exit
  codes on WebAssembly.
- **SIMD.** `Vector128<T>` code works: each operation runs its C# body, element by element, so the
  results are right and the speed is scalar's. NativeAOT-LLVM can't compile vector instructions for
  WebAssembly, so C# gets no simd128 instructions, and the processor-specific sets (`Sse2`,
  `AdvSimd`) report `IsSupported == false`. `TensorPrimitives` and `lib/Kernels.cs` call simd128
  kernels in `wasm/simd.c` instead, behind `PackedSimd.IsSupported`, which is true in this build.
  Every current engine runs simd128 (Chrome 91, Firefox 89, Safari 16.4, Node 16.4, wasmtime).
- **Fixed counts unroll.** LLVM optimizes the code here, and it unrolls a loop whose count it
  knows when the program is built. It knows the length of an `[InlineArray(5)]` struct, but not of
  an array, even one made with `new Body[5]`. In an n-body simulation over five bodies, the
  `InlineArray` version runs about 20% faster in wasmtime (1.9 s against 2.4 s; Rust's takes
  1.75 s). `build.sh` gives LLVM a larger unroll budget than `-O2`'s for this, which grows the
  modules by about 2% in all.
- **One thread.** zerocore's WebAssembly build is its single-threaded 32-bit build.
- **Clocks.** `lib/Clock.cs` and the samples call `clock_gettime` with Linux's clock numbers, 0 for
  the wall clock and 1 for the monotonic one. In WASI's C library a clock ID is a pointer, so
  `wasm/runtime.c` has its own `clock_gettime`, linked before the library's, that takes the numbers.
- **Files.** A module sees only the directories its runtime grants it. `./run.sh --wasm` runs
  wasmtime with `--dir=.`, so [`File`](../system/read-and-write-files.html) works in the current directory.
- **Exit codes.** Modules are linked for WASI 0.1 (`wasm32-wasip1`), which passes exit codes through.
  WASI 0.2 only reports success or failure, and the samples report failed checks in their exit code.
- **Stacks.** The link sets a 1 MB stack, and `wasm/runtime.c` reserves a 1 MB shadow stack, where
  managed code keeps the locals WebAssembly's own stack can't address.
- **No fibers.** An async method can await completed tasks. Waiting on an incomplete task,
  running a fiber, and using the timers and channels that depend on fibers are unsupported.
- **Exceptions.** In builds from this repository after SDK 0.25.0,
  [`Catch.Run`](../errors/recover-from-errors.html) uses standard WebAssembly exception handling
  (`try_table`). On older Node versions you may need `--experimental-wasm-exnref`. The linker
  drops the helper and its private tag when unused. A managed `throw` returns to the nearest
  `Catch.Run`, skipping intermediate `finally` blocks and `using` disposals. Host exceptions
  and WebAssembly traps still escape.
- **Callbacks.** The page can call a C# or F# module's `UnmanagedCallersOnly` exports after
  the entry point returns. A callback into a running module would overwrite the caller's frames
  on the one shadow stack. The page loader queues custom element lifecycle callbacks and
  handlers registered with `Dom.Listen`. With the default loader, [defer direct calls
  from event listeners](make-web-components.html#what-to-watch-out-for) yourself.
- **Network.** Pages can use [HttpClient with Fetch](../libraries/optional-libraries.html#webassembly-pages).
  WASI commands have no Fetch host. Sockets and [starting programs](../system/start-programs.html) are unsupported.
  `build.sh` and `test.sh` list the samples they leave out in `NOT_WASM`.

## Watch out for

- **Treat the versions as a set.** `wasm/runtime.c` and zerocore implement NativeAOT-LLVM's internal
  runtime functions (`RhpNewArray`, `RhpResolveInterfaceDispatch` and others), whose names and
  signatures were read from the compiler's output, not from documentation. A changed signature fails
  the link, because `build.sh` turns `wasm-ld`'s signature warnings into errors. A changed meaning
  only shows when a program runs. After changing any version in `env.sh`, rerun the samples and
  compare their output with the native build.

## In this repository

### Get the toolchain

`build.sh --wasm` compiles zerocore, `lib/` and the sample to IL with the bflat fork first, so the
fork has to be installed as for the native build. The last steps use other tools. Download them
once:

```bash
./setup.sh --wasm
```

This puts three tools into `tools/wasm`, pinned in `env.sh`:

| Tool | Version | Job |
|---|---|---|
| NativeAOT-LLVM | 10.0.0-rc.1.26357.1 | compiles IL to LLVM bitcode |
| WASI SDK | 34.0 | its clang compiles the bitcode and links the module |
| wasmtime | 50.0.1 | runs the module |

They take about 900 MB unpacked, mostly the WASI SDK. They are Linux builds; on macOS they run in the
build container, like bflat. To keep them elsewhere, set `WASM_TOOLS`; on macOS it has to be a
directory inside the repository, or the container can't see it.

### Build

```bash
./build.sh --wasm          # every sample, into bin/wasm/*.wasm
./build.sh --wasm Arena    # just one
```

Each module goes through three compilers:

1. **bflat** compiles the sample to IL against `bin/BflatLib.dll`, exactly as for the native build.
2. **NativeAOT-LLVM** compiles the IL to LLVM bitcode against zerocore's WebAssembly build (zerocore
   compiled with `-d WASM`). `[DllImport("libc")]` and `[DllImport("libm.so.6")]` are bound at link
   time to WASI's C library.
3. **The WASI SDK's clang** compiles the bitcode and links it with `wasm/runtime.c` and WASI's C
   library. `runtime.c` is zerocore's native half on WebAssembly: the entry point, the shadow stack and
   the transitions NativeAOT-LLVM's code calls. Allocation, casts and interface calls are zerocore's
   C#, the same code as on Linux.

The modules are stripped. They range from about 17 KB (Tiny) to about 180 KB (Collections) and 300 KB
(Strings), and about 1 MB for the samples with culture and collation data; `build.sh` prints each
module's size when it finishes.

`build.sh` builds the programs listed in its `ALL_SAMPLES`, except those in `NOT_WASM`.

### Run

```bash
./run.sh --wasm Arena
./run.sh --wasm Quiz < answers.txt
```

`run.sh --wasm` runs `bin/wasm/<Sample>.wasm` with the wasmtime from `tools/wasm`, passing any further
arguments to the program. Standard input reaches the program, so `In.ReadLine` works as it does
natively. The exit code is the program's.

To check every sample against the native output:

```bash
./test.sh --wasm
```

With Node installed, it then runs the samples again through the docs site's browser page
(`docs/content/run-wasm.js`, via `scripts/run-in-page.mjs`), so a module the page can't load fails the
test instead of the site.

### Run without run.sh

A module is linked for WASI 0.1 against WASI's C library, so it needs a runtime with WASI 0.1. The
repository runs modules only with wasmtime 50.0.1 (in `run.sh` and `test.sh`), so that is the one
that is tested. On Linux you can call it without `run.sh`; `<arch>` is `x86_64` or `aarch64`:

```bash
tools/wasm/wasmtime-v50.0.1-<arch>-linux/wasmtime run bin/wasm/Arena.wasm
```

See also: [How the targets work](../../concepts/targets.html), [Build for DOS](../retro/build-for-dos.html),
which starts from the same bitcode, and [Limits](../../concepts/limits.html).
