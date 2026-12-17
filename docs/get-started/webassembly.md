---
title: Run it on WebAssembly
index: 4
---

# Run it on WebAssembly

The `Hello` program from [Your first program](first-program.html), unchanged, can run as
WebAssembly: on the command line in [wasmtime](https://wasmtime.dev), or in a browser. The
SDK builds it when you set one property, `ZeroTarget=wasm`.

## Run it in wasmtime

In the C# or F# `Hello` project, build the module and run it:

```bash
dotnet build -p:ZeroTarget=wasm     # bin/Debug/zero03/wasm/Hello.wasm
dotnet run -p:ZeroTarget=wasm
```

`dotnet run` runs the module with wasmtime, and it prints what the native program printed. A
module like this, for the command line, is a
[WASI](../concepts/glossary.html#wasi) program: it reads and writes through WASI's standard
functions, as a native program does through its C library. For F#, the same commands work
with top-level code or an `[<EntryPoint>]` function.

The first build downloads its tools: a second compiler, the WASI SDK and wasmtime. On a Mac
it needs Docker running.
[Targets that download tools](install-with-dotnet.html#targets-that-download-tools) says
how much and where they go.

## Run it in a browser

A browser has no WASI of its own. There are two ways to run a module there:

- **The WASI program as it is**, with JavaScript supplying WASI's functions. The page starts
  the program, it runs from `Main` to its end, and the page shows what it printed. This
  site's [sample runner](browser.html) does that, with the same modules wasmtime runs.
- **A [page module](../concepts/glossary.html#page-module)**: a module that stays loaded
  while the page is open, so the page can call its functions. This is the way to write a
  page's own code in C# or F#.

For a page module, set both properties in the project file and build with `dotnet build`:

```xml
<ZeroTarget>wasm</ZeroTarget>
<ZeroWasmModule>page</ZeroWasmModule>
```

[Make web components](../how-to/web/make-web-components.html) builds a page this way, and
[its F# section](../how-to/web/make-web-components.html#custom-elements-in-c-or-f) shows how
to build the F# counter. To try modules without building anything,
[run the samples in your browser](browser.html), on this site.

## What differs for your code

Most code runs as it does natively. These are the differences you meet first:

- **Pointers are 32 bits,** so structs that hold pointers are smaller.
- **One thread, and no [fibers](../concepts/glossary.html#fiber).** An `async` method can
  await a task that has finished. Waiting on one that hasn't, and the timers and channels
  that need fibers, don't work.
- **A `throw` can't be caught in SDK 0.25.0.** A zero-mode program catches with
  [`Catch.Run`](../concepts/glossary.html#catch.run), and on WebAssembly it can't yet: a
  `throw` ends the program. [Not released yet](#not-released-yet) has the change.
- **`Console`, `In` and `[DllImport("libc")]`** go to WASI's C library, so a sample such as
  `Minimal`, which calls `puts`, works too.

[Build for WebAssembly](../how-to/web/build-for-webassembly.html#whats-different) lists
every difference, and [Targets](../concepts/targets.html#webassembly) explains how the
module is compiled.

Next: the same program [on DOS](dos.html).

## Not released yet

These work in an SDK built from the repository after 0.25.0, and are not in a released SDK
yet.

### Debug a page in VS Code

1. Build a C# page with `dotnet build -p:ZeroWasmDebug=true`.
2. Serve the resulting folder locally.
3. Install Microsoft's WebAssembly DWARF Debugging extension in VS Code.
4. Launch the page with the Chrome debugger (`"type": "chrome"`, `"enableDWARF": true`).
5. Set a breakpoint inside a C# method called from JavaScript. The breakpoint binds when the
   browser loads the module.

`ZeroWasmDebug` turns off optimization of the C# code and embeds DWARF debug information,
including local source paths. Leave it off for deployment. The default build strips symbols,
even in the Debug configuration.

### Catching a throw

`Catch.Run` catches a `throw` on WebAssembly too, with standard WebAssembly exception
handling.
[Build for WebAssembly](../how-to/web/build-for-webassembly.html#whats-different) says what
it still can't catch.

## Details

- `ZeroTarget=wasm` exists from SDK 0.22.0 on. F# browser callbacks are exported from SDK
  0.25.0 on.
- The module is a few tens of KB stripped. Tiny, the smallest sample, is 17 KB.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of the repository
([Install](install.html)). The shell scripts build the C# sample. For `samples/Hello.fs`, use
the SDK commands above.

```bash
./setup.sh --wasm
./build.sh --wasm Hello
./run.sh --wasm Hello
```

`setup.sh --wasm` downloads the same tools into `tools/wasm`, about 900 MB unpacked, once.

```text
Hello from zero-mode!
```

The module is `bin/wasm/Hello.wasm`.
