---
title: Build for WebAssembly
index: 2
---

# Build for WebAssembly

You have a word counter. You want to feed it a file in the terminal today
and run the same counting logic on a web page later. A WebAssembly module
is a compiled file that a host can load. The host provides ways to get
input and display the result.

We'll start with wasmtime, a host that runs the module from your terminal.
Then we'll see [what changes in a browser](#in-a-browser). The zero-mode
module runs without loading the .NET runtime.

In any project, such as the `Hello` from [Your first program](../../get-started/install-with-dotnet.html),
two commands build the module and run it with [wasmtime](https://wasmtime.dev):

```bash
dotnet build -p:ZeroTarget=wasm     # bin/Debug/zero03/wasm/Hello.wasm
dotnet run -p:ZeroTarget=wasm
```

This page goes further: a program that reads its input, the project file, files and
arguments, the ways to run a module in a browser, and everything that differs from a native
build.

## A program that reads its input

`WordCount` counts the lines, words and characters of its standard input, as `wc` does. It
is written as for .NET, reading a character at a time with `Console.Read`, which allocates
nothing, so any size of input fits ([Read input](../text/read-input.html) shows the other
ways to read):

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

<details class="lesson">
<summary>How many lines, words and characters are in <code>hi  all</code> with two spaces and no final newline?</summary>

The result is `0 lines, 2 words, 7 chars`. The counter increases `lines`
only when it reads a newline. It increases `words` when it enters a word,
so the second space adds a character but no extra word. Add a final
newline and you get `1 lines, 2 words, 8 chars`.

</details>

From SDK 0.22.0 on, a project builds for WebAssembly with `ZeroTarget=wasm`.
Use [`samples/WordCount.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/WordCount.cs)
with `WordCount.csproj`, or [`samples/WordCount.fs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/WordCount.fs)
with `WordCount.fsproj`. Copy the source next to the project file. For F#, keep the
`Compile` item so the compiler sees the file.

```xml
<Project Sdk="ZeroCSharp.Sdk/0.26.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <ZeroTarget>wasm</ZeroTarget>
  </PropertyGroup>
  <ItemGroup Condition="'$(MSBuildProjectExtension)' == '.fsproj'">
    <Compile Include="WordCount.fs" />
  </ItemGroup>
</Project>
```

With this `notes.txt` next to the project:

```text
the quick brown fox
  jumps over

the lazy dog
```

build and run it:

```bash
dotnet build                          # bin/Debug/zero03/wasm/WordCount.wasm
dotnet run < notes.txt                # runs it with wasmtime
```

```text
4 lines, 9 words, 47 chars
```

`dotnet run` runs the module with wasmtime and passes its exit code on. In
[F#](../fsharp/write-fsharp.html), both top-level code and an `[<EntryPoint>]` function work.

The first build downloads NativeAOT-LLVM and the WASI SDK, and the first `dotnet run` wasmtime;
on a Mac it needs Docker
([Targets that download tools](../platforms/build-for-another-target.html#targets-that-download-tools)).

## Arguments, files and other runtimes

**Arguments.** A program run with `dotnet run -p:ZeroTarget=wasm -- one two` receives `one`
and `two` as its arguments.

**Files.** A [WASI](../../concepts/glossary.html#wasi) module sees only the folders its
runtime grants it. `dotnet run` runs it in the project's folder and grants that folder, so
the program may read and write files there. Run by hand, `File.ReadAllText("notes.txt")`
works under `wasmtime run --dir=. ...`, and fails with the file not found without it.

**Other runtimes.** The module is a WASI 0.1 program, so another WASI 0.1 runtime can run it
too, though wasmtime is the one the tests use:

```bash
wasmtime run bin/Debug/zero03/wasm/WordCount.wasm < notes.txt
```

## In a browser

A browser has no WASI of its own, so there are two ways to run a module there:

| | The WASI program as it is | A page module |
|---|---|---|
| Build | `ZeroTarget=wasm` | `ZeroTarget=wasm` and `ZeroWasmModule=page` |
| What runs it | JavaScript that supplies WASI's functions | `zero-dom.js`, which loads the module |
| Lifetime | runs from `Main` to its end | stays loaded while the page is open |
| The page calls its functions | no | yes |
| Example | this site's [sample runner](../../get-started/browser.html) | [Make web components](make-web-components.html) |

A [page module](../../concepts/glossary.html#page-module) is the way to write a page's own
code in C# or F#. [Make web components](make-web-components.html) builds one with Lit, and
in C# or F# alone. [Build a full-stack todo list](todomvc.html) adds a native server and a
database.

`dotnet run` of a page module stops with an error that says to serve its folder
(`bin/Debug/zero03/wasm/` in a Debug build) from a web server and open the page in a browser.

## What's different

Most code runs as it does natively. The differences:

| | On WebAssembly |
|---|---|
| Pointers | 32 bits |
| Threads | one; no fibers |
| SIMD | `Vector128<T>` works at scalar speed; `TensorPrimitives` and the kernels use simd128 |
| Catching a `throw` | SDK 0.26.0 or later, see [Exceptions](#exceptions) |
| Files | only the folders the runtime grants |
| Network | HTTP with Fetch on pages; no sockets |
| Starting programs | no |
| Exit codes | passed through |
| Stack | 1 MB, plus a 1 MB shadow stack |

**32-bit pointers.** Structs that hold pointers are smaller, so code that prints sizes prints
smaller numbers. The arena byte counts printed by the Arena and Collections samples differ
from a native build, for example.

**One thread.** The library's WebAssembly build is its single-threaded 32-bit build.

**No fibers.** An async method can await completed tasks. Waiting on an incomplete task,
running a [fiber](../../concepts/glossary.html#fiber), and using the timers and channels that
depend on fibers are unsupported.

**SIMD.** `Vector128<T>` code works: each operation runs its C# body, element by element, so
the results are right and the speed is scalar's. NativeAOT-LLVM can't compile vector
instructions for WebAssembly, so C# gets no simd128 instructions, and the processor-specific
sets (`Sse2`, `AdvSimd`) report `IsSupported == false`. `TensorPrimitives` and the library's
[kernels](../speed/use-simd.html#use-the-ready-made-kernels) call simd128 kernels written in
C instead, behind `PackedSimd.IsSupported`, which is true in this build. Every current engine
runs simd128 (Chrome 91, Firefox 89, Safari 16.4, Node 16.4, wasmtime).

**Fixed counts unroll.** LLVM optimizes the code here, and it unrolls a loop whose count it
knows when the program is built. It knows the length of an `[InlineArray(5)]` struct, but not
of an array, even one made with `new Body[5]`. In an n-body simulation over five bodies, the
`InlineArray` version runs about 20% faster in wasmtime (1.9 s against 2.4 s; Rust's takes
1.75 s). The build gives LLVM a larger unroll budget than `-O2`'s for this, which grows the
modules by about 2% in all.

<a id="exceptions"></a>

**Exceptions.** From SDK 0.26.0,
[`Catch.Run`](../errors/recover-from-errors.html) uses standard WebAssembly exception handling
(`try_table`). On older Node versions you may need `--experimental-wasm-exnref`. The linker
drops the helper and its private tag when unused. A managed `throw` returns to the nearest
`Catch.Run`, skipping intermediate `finally` blocks and `using` disposals. Host exceptions
and WebAssembly traps still escape. In SDK 0.25.0 a `throw` ends the program.

**Callbacks.** The page can call a C# or F# module's `UnmanagedCallersOnly` exports after
the entry point returns. A callback into a running module would overwrite the caller's frames
on the one [shadow stack](../../concepts/glossary.html#shadow-stack). The page loader queues
custom element lifecycle callbacks and handlers registered with `Dom.Listen`. With the
default loader, [defer direct calls from event
listeners](make-web-components.html#what-to-watch-out-for) yourself.

**Files.** A module sees only the directories its runtime grants it.
[`File`](../system/read-and-write-files.html) works in the folders granted with `--dir`, and
under `dotnet run` in the project's folder. The browser sample runner grants none, so
opening a file fails there.

**Network.** Pages can use [HttpClient with Fetch](../libraries/optional-libraries.html#webassembly-pages).
WASI commands have no Fetch host. Sockets and [starting programs](../system/start-programs.html)
are unsupported.

**Exit codes.** Modules are linked for WASI 0.1 (`wasm32-wasip1`), which passes exit codes
through. WASI 0.2 only reports success or failure, and the samples report failed checks in
their exit code.

**Stacks.** The link sets a 1 MB stack, and the runtime reserves a 1 MB shadow stack, where
managed code keeps the locals WebAssembly's own stack can't address.

## Debug a page in VS Code

1. Build a C# page with `dotnet build -p:ZeroWasmDebug=true`.
2. Serve the resulting folder locally.
3. Install Microsoft's WebAssembly DWARF Debugging extension in VS Code.
4. Launch the page with the Chrome debugger (`"type": "chrome"`, `"enableDWARF": true`).
5. Set a breakpoint inside a C# method called from JavaScript. The breakpoint binds when the
   browser loads the module.

`ZeroWasmDebug` turns off optimization of the C# code and embeds DWARF debug information,
including local source paths. Leave it off for deployment. The default build strips symbols,
even in the Debug configuration.

## How it works

Each module goes through three compilers:

```text
 your C# or F#
      |  the C# or F# compiler
      v
 IL (.NET bytecode)
      |  NativeAOT-LLVM, against the library's WebAssembly build
      v
 LLVM bitcode
      |  the WASI SDK's clang: compiles, links the small C runtime
      v  and WASI's C library
 module.wasm
```

`[DllImport("libc")]` and `[DllImport("libm.so.6")]` are bound at link time to WASI's C
library, so `Console`, `In` and C functions such as `puts` work. The small C runtime has the
entry point, the shadow stack and the transitions NativeAOT-LLVM's code calls. Allocation,
casts and interface calls are the library's C#, the same code as on Linux.

The library calls `clock_gettime` with Linux's clock numbers, 0 for the wall clock and 1 for
the monotonic one. In WASI's C library a clock ID is a pointer, so the runtime has its own
`clock_gettime`, linked before the library's, that takes the numbers.

[How the targets work](../../concepts/targets.html#webassembly) has more, and
[Build for DOS](../retro/build-for-dos.html) starts from the same bitcode. See also
[Limits](../../concepts/limits.html).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of the repository.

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

1. **bflat** compiles the sample to IL against `bin/BflatLib.dll`, exactly as for the native build.
2. **NativeAOT-LLVM** compiles the IL to LLVM bitcode against zerocore's WebAssembly build (zerocore
   compiled with `-d WASM`).
3. **The WASI SDK's clang** compiles the bitcode and links it with `wasm/runtime.c` and WASI's C
   library. `runtime.c` is zerocore's native half on WebAssembly, including its own
   `clock_gettime`. The simd128 kernels are in `wasm/simd.c`.

The modules are stripped. They range from about 17 KB (Tiny) to about 180 KB (Collections) and 300 KB
(Strings), and about 1 MB for the samples with culture and collation data; `build.sh` prints each
module's size when it finishes. The optimized C# module built by `./build.sh --wasm WordCount`
is 22 KB.

`build.sh` builds the programs listed in its `ALL_SAMPLES`, except those in `NOT_WASM`; `test.sh`
leaves out the same list. `build.sh` gives LLVM the larger unroll budget, as the SDK does.

### Run

```bash
./run.sh --wasm Arena
./run.sh --wasm Quiz < answers.txt
```

`run.sh --wasm` runs `bin/wasm/<Sample>.wasm` with the wasmtime from `tools/wasm`, with `--dir=.`,
passing any further arguments to the program. Standard input reaches the program, so `In.ReadLine`
works as it does natively. The exit code is the program's.

To check every sample against the native output:

```bash
./test.sh --wasm
```

The arena byte counts in Arena and Collections differ on WebAssembly, so `test.sh` checks only
their exit codes there. With Node installed, it then runs the samples again through the docs
site's browser page (`docs/content/run-wasm.js`, via `scripts/run-in-page.mjs`), so a module the
page can't load fails the test instead of the site.

### Run without run.sh

A module is linked for WASI 0.1 against WASI's C library, so it needs a runtime with WASI 0.1. The
repository runs modules only with wasmtime 50.0.1 (in `run.sh` and `test.sh`), so that is the one
that is tested. On Linux you can call it without `run.sh`; `<arch>` is `x86_64` or `aarch64`:

```bash
tools/wasm/wasmtime-v50.0.1-<arch>-linux/wasmtime run bin/wasm/Arena.wasm
```

### Treat the versions as a set

`wasm/runtime.c` and zerocore implement NativeAOT-LLVM's internal runtime functions
(`RhpNewArray`, `RhpResolveInterfaceDispatch` and others), whose names and signatures were read
from the compiler's output, not from documentation. A changed signature fails the link, because
`build.sh` turns `wasm-ld`'s signature warnings into errors. A changed meaning only shows when a
program runs. After changing any version in `env.sh`, rerun the samples and compare their output
with the native build.
