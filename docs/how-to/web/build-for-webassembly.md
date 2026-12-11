---
title: Build for WebAssembly
index: 2
---

# Build for WebAssembly

`./build.sh --wasm` compiles the same C#, `lib/` and zerocore to WebAssembly modules for WASI. The
source doesn't change: most samples that run natively run under wasmtime and print the same output,
apart from what depends on the platform; [What's different](#whats-different) lists what doesn't
run. This guide covers the setup, the build, running the modules,
and what differs. [Run it on WebAssembly](../../get-started/webassembly.html) is the short version.

## With the SDK

A `ZeroCSharp.Sdk` project builds for WebAssembly with `ZeroTarget` set to `wasm`, and `dotnet run`
runs the module with wasmtime:

```xml
<Project Sdk="ZeroCSharp.Sdk/0.21.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <ZeroTarget>wasm</ZeroTarget>
  </PropertyGroup>
</Project>
```

The first build downloads NativeAOT-LLVM, the WASI SDK and wasmtime into the SDK's tool cache. It
builds on Linux, Windows x64 and Apple Silicon Macs, where Docker has to be running: NativeAOT-LLVM
has no macOS build. `ZeroWasmModule=page` makes a module for a web page instead:
[Make web components](make-web-components.html).

The rest of this page is about the repository's scripts.

## Get the toolchain

bflat can't target WebAssembly, so the last steps use other tools. Download them once:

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

## Build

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

`build.sh` builds the programs listed in its `ALL_SAMPLES`. To build a new file in `samples/`, add its
name there.

## Run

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

## What's different

- **32-bit pointers.** Structs that hold pointers are smaller, so code that prints sizes prints smaller
  numbers: the arena byte counts in Arena and Collections differ, and `test.sh` checks only their exit
  codes on WebAssembly.
- **SIMD only from C.** Instruction sets report `IsSupported == false`, so Simd takes its scalar
  path: NativeAOT-LLVM can't compile vector operations for WebAssembly. `TensorPrimitives` and
  `lib/Kernels.cs` call simd128 kernels in `wasm/simd.c` instead, which `build.sh` compiles with
  `-msimd128` and links into every module. Every current engine runs simd128 (Chrome 91,
  Firefox 89, Safari 16.4, Node 16.4, wasmtime).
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
- **No fibers.** A WebAssembly program has no way to switch stacks, so [fibers](../concurrency/use-fibers.html),
  and the timers, tasks and channels built on them, don't run.
- **`Catch.Run` can't catch.** Nothing can jump back up the stack, so a `throw` ends the program as
  if there were no [`Catch.Run`](../errors/recover-from-errors.html).
- **Not supported:** sockets and the network, [starting programs](../system/start-programs.html), callbacks
  from native code into C# (`[UnmanagedCallersOnly]` reverse P/Invoke inside a running program), and
  `build.ps1` on Windows. `build.sh` and `test.sh` list the samples they leave out in `NOT_WASM`.

## Running elsewhere

A module is linked for WASI 0.1 against WASI's C library, so it needs a runtime with WASI 0.1. The
repository runs modules only with wasmtime 50.0.1 (in `run.sh` and `test.sh`), so that is the one
that is tested. On Linux you can call it without `run.sh`; `<arch>` is `x86_64` or `aarch64`:

```bash
tools/wasm/wasmtime-v50.0.1-<arch>-linux/wasmtime run bin/wasm/Arena.wasm
```

## Watch out for

- **Treat the versions as a set.** `wasm/runtime.c` and zerocore implement NativeAOT-LLVM's internal
  runtime functions (`RhpNewArray`, `RhpResolveInterfaceDispatch` and others), whose names and
  signatures were read from the compiler's output, not from documentation. A changed signature fails
  the link, because `build.sh` turns `wasm-ld`'s signature warnings into errors. A changed meaning
  only shows when a program runs. After changing any version in `env.sh`, rerun the samples and
  compare their output with the native build.
- **It still needs bflat.** `build.sh --wasm` compiles zerocore, `lib/` and the sample to IL with the
  bflat fork first, so the fork has to be installed as for the native build.

See also: [How the targets work](../../concepts/targets.html), [Build for DOS](../retro/build-for-dos.html),
which starts from the same bitcode, and [Limits](../../concepts/limits.html).
