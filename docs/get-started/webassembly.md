---
title: Run it on WebAssembly
index: 4
---

# Run it on WebAssembly

The same program, unchanged, builds as a WebAssembly module for WASI, which wasmtime runs. bflat
itself can't target WebAssembly, so this build takes a different compiler for the last step:
NativeAOT-LLVM turns the IL into LLVM bitcode, and the WASI SDK's clang links it with WASI's C
library.

## With dotnet

From SDK 0.22.0 on, `ZeroTarget=wasm` builds a WASI program. In the C# or F# `Hello` project
from [Your first program](first-program.html), run these commands to build the module and
run it with wasmtime.

```bash
dotnet build -p:ZeroTarget=wasm     # bin/Debug/zero03/wasm/Hello.wasm
dotnet run -p:ZeroTarget=wasm
```

For F#, the same commands work with top-level code or an `[<EntryPoint>]` function.
For a browser, add `<ZeroWasmModule>page</ZeroWasmModule>` alongside
`<ZeroTarget>wasm</ZeroTarget>` in the project and use `dotnet build`.
SDK 0.25.0 and later export F# browser callbacks.
[Make web components](../how-to/web/make-web-components.html#custom-elements-in-c-or-f)
shows how to build the F# counter.

The first build downloads NativeAOT-LLVM, the WASI SDK and wasmtime, and on a Mac it needs Docker
([Targets that download tools](install-with-dotnet.html#targets-that-download-tools)).

## Debug a page in VS Code

With the SDK built from this repository (after 0.25.0), build a C# page with
`dotnet build -p:ZeroWasmDebug=true`. Serve the resulting folder locally.
Install Microsoft's WebAssembly DWARF Debugging extension in VS Code and
launch the page with the Chrome debugger (`"type": "chrome"`,
`"enableDWARF": true`). Set a breakpoint inside a C# method called from
JavaScript. The breakpoint binds when the browser loads the module.

This option disables optimization of the C# code and embeds DWARF, including
local source paths. Leave it off for deployment. The default build strips
symbols even in the Debug configuration.

## With the repository

The shell scripts build the C# sample. For `samples/Hello.fs`, use the SDK commands above.

```bash
./setup.sh --wasm
./build.sh --wasm Hello
./run.sh --wasm Hello
```

`setup.sh --wasm` downloads the same tools into `tools/wasm`, about 900 MB unpacked, once.

```text
Hello from zero-mode!
```

The module is `bin/wasm/Hello.wasm`, a few tens of KB stripped (Tiny, the smallest sample, is 17 KB).
`Console` and `In` write and read through WASI's C library, and `[DllImport("libc")]` binds to it, so
`Minimal`, which calls `puts`, works too.

Pointers are 32 bits, there is one thread and no fibers, and a `throw` can't be caught:
[Build for WebAssembly](../how-to/web/build-for-webassembly.html#whats-different) lists what differs.
The same modules also run [in your browser](browser.html), on this site, and a module can be part of
a web page: [Make web components](../how-to/web/make-web-components.html).

Next: the same program [on DOS](dos.html).
