---
title: Build for WebAssembly
index: 1
---

# Build for WebAssembly

WebAssembly is a format for compiled programs that every current web browser can run. The same
compiled file also runs outside a browser, in a small program called a **runtime**. The file is
called a **module** and ends in `.wasm`.

This page compiles a C# or F# program to a module and runs it in your terminal. The module
contains your whole program and needs no .NET runtime, so it is small and starts at once. At
the end, the page says which of the two ways into a browser fits your program.

If you came here to put a button or a list on a web page, you can go straight to [Make web
components](make-web-components.html).

## Compile and run a project

You can compile any SDK project, such as the `Hello` from [Your first
program](../../get-started/install-with-dotnet.html). Name the target on the command line:

```bash
dotnet build -p:ZeroTarget=wasm     # makes bin/Debug/zero03/wasm/Hello.wasm
dotnet run -p:ZeroTarget=wasm
```

`dotnet run` starts the module with [wasmtime](https://wasmtime.dev), a WebAssembly runtime for
the terminal. You don't have to install it.

This works from SDK 0.22.0 on. The first build takes longer, because it downloads two
compilers: NativeAOT-LLVM and the WASI SDK. The first run downloads wasmtime. On a Mac, Docker
has to be running, because one of the compilers has no version for Apple Silicon and runs in a
Linux container ([Targets that download
tools](../build-for-another-target.html#targets-that-download-tools)).

<a id="a-program-that-reads-its-input"></a>

## Example: count the words in a file

This program counts the lines, words and characters that it is given. It is ordinary .NET code,
and nothing in it is special to WebAssembly. Put it in a file `WordCount.cs`, inside
`public static class Program { ... }` and with `using System;` at the top, or in
`WordCount.fs`:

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

`Console.Read` returns one character at a time, and -1 at the end of the input. The program
never holds more than one character, so a file of any size works. The variable `inWord`
remembers whether the last character belonged to a word, so that each word is counted once, at
its first letter.

You can also download the whole file:
[`WordCount.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/WordCount.cs) or
[`WordCount.fs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/WordCount.fs).

Next to it, make the project file, `WordCount.csproj` or `WordCount.fsproj`. With `ZeroTarget`
in the project, you don't have to repeat it on the command line:

<div class="lang-text" data-lang="csharp">

```xml
<Project Sdk="ZeroCSharp.Sdk/0.30.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <ZeroTarget>wasm</ZeroTarget>
  </PropertyGroup>
</Project>
```

</div>

<div class="lang-text" data-lang="fsharp">

```xml
<Project Sdk="ZeroCSharp.Sdk/0.30.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <ZeroTarget>wasm</ZeroTarget>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="WordCount.fs" />
  </ItemGroup>
</Project>
```

F# projects list their files, because the order matters in F#. You can use top-level code
instead of the `[<EntryPoint>]` function if you like.

</div>

Last, make a file `notes.txt` with this text in the same folder:

```text
the quick brown fox
  jumps over

the lazy dog
```

Build the module, and run it with the file as its input:

```bash
dotnet build                          # bin/Debug/zero03/wasm/WordCount.wasm
dotnet run < notes.txt
```

```text
4 lines, 9 words, 47 chars
```

The program's exit code becomes the exit code of `dotnet run`. Here it is 0, or 1 if there was
no input at all.

<details class="lesson">
<summary>Question: what does it print for <code>hi  all</code>, with two spaces and no newline at the end?</summary>

It prints `0 lines, 2 words, 7 chars`. A line is counted when its newline is read, and there is
none. The second space is one more character, but no new word starts there. With a newline at
the end, it prints `1 lines, 2 words, 8 chars`.

</details>

<a id="arguments-files-and-other-runtimes"></a>

## Pass arguments and use files

**Arguments** go after two dashes. This program receives `one` and `two`:

```bash
dotnet run -- one two
```

**Files** need permission. A module can't open any file on your computer unless the runtime
allows it. It is allowed folder by folder. `dotnet run` allows the project's folder and runs
the program there, so `File.ReadAllText("notes.txt")` works.

You can also run the module without `dotnet run`, if you install wasmtime yourself. Then you
allow the folder with `--dir`. Without it, opening a file fails as if the file didn't exist:

```bash
wasmtime run --dir=. bin/Debug/zero03/wasm/WordCount.wasm < notes.txt
```

The rules for files, arguments and output come from [WASI](../../reference/glossary.html#wasi),
a standard set of functions for WebAssembly programs outside a browser. The module uses version
0.1 of it. Other runtimes that support this version should run it too, but only wasmtime is
tested.

## In a browser

A browser runs the same kind of module, but it has no WASI: no arguments, no input and no
terminal to print to. JavaScript in the page has to supply what the program needs. There are
two ways to do that:

| | Your program, unchanged | A page module |
|---|---|---|
| Good for | showing a console program on a page | buttons, lists and other parts of a page |
| Setting | `ZeroTarget=wasm` | also `ZeroWasmModule=page` |
| What the page needs | JavaScript that plays the part of WASI | `zero-dom.js`, which the SDK puts next to the module |
| How long it runs | from `Main` to its end | as long as the page is open |
| Can the page call its functions? | no | yes |
| Example | [Try the samples in your browser](../../get-started/browser.html) | [Make web components](make-web-components.html) |

For a page of your own you almost always want the second one, a [page
module](../../reference/glossary.html#page-module). [Make web
components](make-web-components.html) builds one from nothing. [Build a full-stack todo
list](todomvc.html) adds a server and a database.

A page module can't run in the terminal. `dotnet run` stops with an error that tells you to
serve the folder `bin/Debug/zero03/wasm/` from a web server and to open the page.

### A canvas game under 2 KB of WebAssembly

Play Beacon in [C#](https://onurgumus.github.io/zero-csharp/beacon/) or
[F#](https://onurgumus.github.io/zero-csharp/beacon/fsharp/). Use the arrow keys or
hold the edges of the canvas to reach the amber gate. Reload for a different maze.

Both versions draw all 640 × 480 pixels, including the map. Compare the
[C# source](https://github.com/OnurGumus/zero-csharp/blob/master/web/Beacon/Beacon.cs)
with the [F# source](https://github.com/OnurGumus/zero-csharp/blob/master/web/Beacon/Beacon.fs).
In F#, the `MapTile` active pattern matches a coordinate inside the map and
returns its tile number. Matching both the column and row gives the renderer
the maze cell to draw.

Both pages use the same JavaScript. It reserves 19 pages of memory, passes the
keys, elapsed time, buffer address and maze seed to `render`, and displays the
pixels. The camera stays in the spare bytes after the image.

The repository's link step exports only `render` and memory, skips startup and
uses link-time optimization to drop unused runtime code. Neither module has
imports. Follow the [repository setup](#in-the-zero-csharp-repository) and run
these commands to compare the two games frame by frame and measure their sizes
before compression.

```bash
./test.sh --wasm Beacon
wc -c bin/wasm/Beacon/*.{wasm,js,html}
wc -c bin/wasm/Beacon/fsharp/*
python3 -m http.server -d bin/wasm/Beacon
```

Open [C#](http://localhost:8000/) or [F#](http://localhost:8000/fsharp/) on the local server.

The [F# proofs](https://github.com/OnurGumus/zero-csharp/blob/master/scripts/prove/beacon/Proofs.fs)
compare the two versions' walls, collision checks and colours. They also check
that every open tile except the start has a neighbour to the north or west.
Each such step brings you closer to the start, so every maze has a way out.
With the .NET 11 SDK and DotNetProve 0.1.30 installed as a global tool, run
`scripts/prove/beacon/check.sh` from the repository root.

<a id="whats-different"></a>

## What works differently

Most code behaves as it does in a native program. This table lists the differences, and the
sections below it explain the ones that can surprise you:

| | On WebAssembly |
|---|---|
| Threads | one |
| Waiting in async code | only for tasks that are already finished; no fibers, timers or channels |
| Catching an exception | works, except for errors from JavaScript and WebAssembly traps |
| Files | only in the folders that the runtime allows; none in a page |
| Network | `HttpClient` on pages; no sockets |
| Starting other programs | no |
| Pointers | 32 bits, so structs with pointers are smaller |
| Vector instructions (SIMD) | through the library's ready-made functions |
| Stack | 1 MB, plus 1 MB for the [shadow stack](../../reference/glossary.html#shadow-stack) |

### Async code and threads

The module has one thread. An async method can `await` a task that has already finished.
Waiting for one that has not finished doesn't work, because that needs
[fibers](../../reference/glossary.html#fiber), functions that take turns, and WebAssembly has no
way to switch between them. Timers and channels need fibers as well.

<a id="exceptions"></a>

### Exceptions

`try`, `catch`, `finally` and `using` work as in a native program. [Recover from
errors](../../errors/recover-from-errors.html) explains them. They also handle an index outside an
array and the use of a null reference.

This needs SDK 0.28.0 or later. The project files above have it. In older versions, [`catch` and `finally` never
run](../../errors/without-catch-blocks.html), so use `Catch.Run` there instead.

They can't catch an error that comes from the JavaScript side, or a WebAssembly **trap**, which
is an error such as an illegal memory access that stops the module.

This uses WebAssembly's own exception handling (`try_table`). Current browsers have that, but an
older version of Node may need the option `--experimental-wasm-exnref`. A program that only
prints a text doesn't contain any of it.

### Network and other programs

In a web page, [HttpClient](use-httpclient-on-a-web-page.html) works,
because it uses the browser's `fetch`. A module in the terminal has no `fetch`, so it can't
make requests. Sockets and [starting other programs](../../guides/system/start-programs.html) work in
neither.

### Calls from the page

A page can call the functions that a module marks with `UnmanagedCallersOnly`, also after
`Main` has returned. But it must not call into the module while the module is already running,
because the second call would overwrite the local variables of the first. [Make web
components](make-web-components.html#what-to-watch-out-for) shows how that can happen and how
to avoid it.

### Speed of vector code

`Vector128<T>` gives the right results, but not more speed: each operation works on one element
after another. The compiler can't make vector instructions for WebAssembly from C#, and
`Sse2.IsSupported` and `AdvSimd.IsSupported` are false.

`TensorPrimitives` and the library's [ready-made
kernels](../../guides/speed/use-simd.html#use-the-math-kernels) do use the vector instructions
(simd128), because they call code written in C. In this build, `PackedSimd.IsSupported` is
true. Every current engine has these instructions: Chrome 91, Firefox 89, Safari 16.4, Node
16.4, and wasmtime.

A loop also gets faster when the compiler knows how often it runs, because it can then write
the steps one after another. It knows the length of an `[InlineArray(5)]` struct, but not that
of an array, even one made with `new Body[5]`. In a simulation of five moving bodies, the
`InlineArray` version takes 1.9 seconds in wasmtime, and the array version 2.4. The same
program in Rust takes 1.75.

## Debug a page in VS Code

You can set breakpoints in the C# code of a page module:

1. Build with debug information: `dotnet build -p:ZeroWasmDebug=true`.
2. Serve the resulting folder with a local web server.
3. Install Microsoft's extension **WebAssembly DWARF Debugging** in VS Code.
4. Start the page with VS Code's Chrome debugger. In `launch.json`, that is `"type": "chrome"`
   with `"enableDWARF": true`.
5. Set a breakpoint in a C# method that JavaScript calls. It becomes active when the browser
   loads the module.

Don't publish a module that was built this way. `ZeroWasmDebug` turns off optimization of the
C# code, and the module then contains the paths of the source files on your computer. A normal
build has no debug information, even in the Debug configuration.

## How it works

Three compilers work one after the other:

```text
 your C# or F#
      |  the C# or F# compiler
      v
 IL (.NET bytecode)
      |  NativeAOT-LLVM, with the library's WebAssembly build
      v
 LLVM bitcode
      |  the WASI SDK's clang: compiles, links the small C runtime
      v  and WASI's C library
 module.wasm
```

Bitcode is a form of the program that isn't tied to one processor. [Build for
DOS](../build-for-dos.html) starts from the same bitcode.

The small C runtime contains the entry point, the shadow stack and a few functions that the
compiled code calls. Everything else, such as allocating objects and calling interface methods,
is the library's C#, the same as on Linux. A `[DllImport("libc")]` or
`[DllImport("libm.so.6")]` function is connected to WASI's C library when the module is built,
so C functions such as `puts` work.

Compared with the compiler's usual settings, the build lets loops with a known length grow
more. That is what makes the `InlineArray` loop above faster, and it makes modules about 2%
larger.

The module is built for WASI 0.1 (`wasm32-wasip1`) and not for 0.2, because 0.2 reports only
success or failure and not the exit code.

[How the targets work](../targets.html#webassembly) has more, and
[Limits](../../from-dotnet/limits.html) lists what no target can do.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of the repository.

### Get the toolchain

`build.sh --wasm` compiles zerocore, `lib/` and the sample to IL with the bflat fork first, so
the fork has to be installed as for the native build. The last steps use other tools. Download
them once:

```bash
./setup.sh --wasm
```

This puts three tools into `tools/wasm`, pinned in `env.sh`:

| Tool | Version | Job |
|---|---|---|
| NativeAOT-LLVM | 10.0.0-rc.1.26357.1 | compiles IL to LLVM bitcode |
| WASI SDK | 34.0 | its clang compiles the bitcode and links the module |
| wasmtime | 50.0.1 | runs the module |

They take about 900 MB unpacked, mostly the WASI SDK. They are Linux builds; on macOS they run
in the build container, like bflat. To keep them elsewhere, set `WASM_TOOLS`; on macOS it has
to be a directory inside the repository, or the container can't see it.

### Build

```bash
./build.sh --wasm          # every sample, into bin/wasm/*.wasm
./build.sh --wasm Arena    # just one
```

1. **bflat** compiles the sample to IL against `bin/BflatLib.dll`, exactly as for the native
   build.
2. **NativeAOT-LLVM** compiles the IL to LLVM bitcode against zerocore's WebAssembly build
   (zerocore compiled with `-d WASM`).
3. **The WASI SDK's clang** compiles the bitcode and links it with `wasm/runtime.c` and WASI's
   C library. `runtime.c` is zerocore's native half on WebAssembly. It has its own
   `clock_gettime`, linked before the C library's, because the library calls it with Linux's
   clock numbers (0 for the wall clock, 1 for the monotonic one) and in WASI's C library a
   clock ID is a pointer. The simd128 kernels are in `wasm/simd.c`.

The modules are stripped. They range from about 17 KB (Tiny) to about 180 KB (Collections) and
300 KB (Strings), and about 1 MB for the samples with culture and collation data; `build.sh`
prints each module's size when it finishes. The optimized C# module built by
`./build.sh --wasm WordCount` is 22 KB.

`build.sh` builds the programs listed in its `ALL_SAMPLES`, except those in `NOT_WASM`;
`test.sh` leaves out the same list. `build.sh` gives LLVM the larger unroll budget, as the SDK
does.

### Run

```bash
./run.sh --wasm Arena
./run.sh --wasm Quiz < answers.txt
```

`run.sh --wasm` runs `bin/wasm/<Sample>.wasm` with the wasmtime from `tools/wasm`, with
`--dir=.`, passing any further arguments to the program. Standard input reaches the program, so
`In.ReadLine` works as it does natively. The exit code is the program's.

To check every sample against the native output:

```bash
./test.sh --wasm
```

The arena byte counts in Arena and Collections differ on WebAssembly, so `test.sh` checks only
their exit codes there. With Node installed, it then runs the samples again through the docs
site's browser page (`docs/content/run-wasm.js`, via `scripts/run-in-page.mjs`), so a module
the page can't load fails the test instead of the site.

### Run without run.sh

A module is linked for WASI 0.1 against WASI's C library, so it needs a runtime with WASI 0.1.
The repository runs modules only with wasmtime 50.0.1 (in `run.sh` and `test.sh`), so that is
the one that is tested. On Linux you can call it without `run.sh`; `<arch>` is `x86_64` or
`aarch64`:

```bash
tools/wasm/wasmtime-v50.0.1-<arch>-linux/wasmtime run bin/wasm/Arena.wasm
```

### Treat the versions as a set

`wasm/runtime.c` and zerocore implement NativeAOT-LLVM's internal runtime functions
(`RhpNewArray`, `RhpResolveInterfaceDispatch` and others), whose names and signatures were read
from the compiler's output, not from documentation. A changed signature fails the link, because
`build.sh` turns `wasm-ld`'s signature warnings into errors. A changed meaning only shows when
a program runs. After changing any version in `env.sh`, rerun the samples and compare their
output with the native build.
