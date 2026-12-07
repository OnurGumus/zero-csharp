---
title: Build for WebAssembly
index: 5
---

# Build for WebAssembly

`./build.sh --wasm` compiles the same C#, `lib/` and zerocore to WebAssembly modules for WASI. The
source doesn't change: most samples that run natively run under wasmtime and print the same output,
apart from what depends on the platform; [What's different](#whats-different) lists what doesn't
run. This guide covers the setup, the build, running the modules,
and what differs. [Run it on WebAssembly](../get-started/webassembly.html) is the short version.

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

The modules are stripped. They range from about 17 KB (Tiny) to about 180 KB (Collections) and 280 KB
(Strings), and about 1 MB for the samples with culture and collation data; `build.sh` prints each
module's size when it finishes.

`build.sh` builds the programs listed in its `ALL_SAMPLES`. To build a new file in `samples/`, add its
name there.

## LLVM null checks in loops

Taking a `ref` does not itself necessarily generate a check, but accessing memory through it can.
NativeAOT-LLVM can leave a check on each derived address inside a loop, even after checking the base:

```llvm
%element = getelementptr i8, ptr %base, i32 %offset
%isNull = icmp ult ptr %element, inttoptr (i32 1024 to ptr)
br i1 %isNull, label %throwNullReference, label %access
```

These are real loop exits, not just annotations. Besides the compare and branch, they can prevent
vectorization and make a loop exceed LLVM's unroll budget. `wasm/simd.c` describes why the current
SIMD kernels use C instead.

### Where they come from

The check is emitted by **NativeAOT-LLVM**, not by zerocore or our bitcode rewriters. In the upstream
[source snapshot inspected for issue #407](https://github.com/dotnet/runtimelab/blob/527a565752062b20bb9693eea6c884b34ecce7bf/src/coreclr/jit/llvmcodegen.cpp#L2351-L2428):

- `Llvm::consumeAddressAndEmitNullCheck` checks an indirection unless RyuJIT has marked it
  `GTF_IND_NONFAULTING`. For a contained constant offset, it checks the base before forming the
  `inbounds` GEP, deliberately avoiding poison from null-pointer arithmetic.
- `Llvm::emitNullCheckForAddress` emits an equality-to-null check when `isAddressNullOrValid` can
  classify the address (including object references and some incoming byrefs). Otherwise it emits
  the unsigned pointer comparison above, catching both null and a small offset from null.
- The threshold is `compMaxUncheckedOffsetForNullObject + 1`.
  [`CorInfoImpl.getEEInfo`](https://github.com/dotnet/runtimelab/blob/527a565752062b20bb9693eea6c884b34ecce7bf/src/coreclr/tools/Common/JitInterface/CorInfoImpl.cs#L3385-L3395)
  sets that limit to `WasmGlobalBase - 1`. Both `build.sh:compile_bitcode` and
  `sdk/ZeroCSharp.Bitcode/C64.cs:Bitcode` pass `--wasm-global-base:1024`.

Thus the lowering is upstream, while **1024 is our selected memory-layout boundary**. WebAssembly
linear memory has no protected null page: an ordinary load from address zero need not trap.
Reserving the first KB at link time does not make it inaccessible. Replacing just the range
comparisons with equality-to-zero checks, or with false, loses detection of accesses through null
plus a field offset. Changing `--wasm-global-base` also changes the frontend's unchecked-offset
contract; it is not a switch for removing redundant checks.

The C64 inherits the same checks because it starts with the same wasm32 bitcode.
`sdk/ZeroCSharp.Bitcode/C64.cs:Link` uses `-mlto-zp=0` to keep address-taken C# locals out of the
6502's zero page: otherwise a valid local could fail the inherited check. `Ll2Mos.cs` preserves null
checks; it does not introduce them. `Air.cs` and `Ptx.cs` do replace this pattern with false for GPU
kernels, but that target-specific policy is not a general managed-memory optimization.

This source snapshot explains the reported IR; it is not a verified source-commit identification
of the binary package `10.0.0-rc.1.26357.1` pinned in `env.sh`.

### What can safely disappear

A repeated check can disappear when a successful check of the base **dominates** the access and
the derived address is proved to remain at or above 1024. A nonnegative constant or bounded index
is useful only with a proof that the address calculation cannot wrap. For the C64 that proof must
remain true after pointers narrow from 32 to 16 bits.

- **`nonnull` is insufficient.** It excludes zero, not addresses 1 through 1023.
- **`dereferenceable(N)` is not a lower-address bound.** Linear memory below 1024 is accessible;
  moreover, a nullable C# `ref` cannot unconditionally be promised dereferenceable at entry.
- **`inbounds` is a semantic promise, not an optimization switch.** Only add it when object
  provenance and bounds justify it; adding it before the required null check can turn a defined
  null-reference failure into poison. The reported indexed GEP has no such promise.
- **A check on the base alone needs the same proof.** Do not hoist it out of a zero-trip loop or
  past another observable operation if doing so changes whether, or when, the program throws.

The first upstream experiment should improve non-faulting/address-range recognition for a
dominating checked base plus a proven offset, or preserve enough information for LLVM to prove
the comparison false. The existing `GTF_IND_NONFAULTING` path is a starting point, not permission
to mark every byref non-faulting. An `llvm.assume` would likewise need a fact already established
on that control-flow path; asserting the desired result would hide bugs.

This is a compiler change, not a zerocore helper change or a bflat command-line tweak. It requires
rebuilding NativeAOT-LLVM's native backend, publishing host packages, updating the pinned compiler
and SDK download hashes, and checking all targets that consume its bitcode. Regression cases need
checked and unchecked bases, null plus field offsets, bounded and negative indexes, wrapping
arithmetic, zero-trip loops and throw ordering. Keep C64 zero-page placement unchanged during the
first experiment so it measures only check removal.

### Measurement status and procedure

The investigation on Linux x64 on 2026-12-07 could not produce a checked/unchecked comparison:

| Measurement | Result |
|---|---|
| wasmtime five-body n-body, array and inline-array versions | Not run: LLVM toolchain unavailable |
| C64 linked `.prg` sizes, checks on/off | Not built: NativeAOT-LLVM and llvm-mos unavailable |

`./setup.sh --wasm` failed downloading the pinned compiler because its redirected asset host
could not be resolved. With the published bflat layout supplied through `BFLAT_DIR`,
`./build.sh --wasm Minimal` and `./build.sh --c64 Minimal` stopped at their missing-toolchain
checks. No speedup or byte saving is claimed. The timings in
[#406](https://github.com/OnurGumus/zero-csharp/issues/406) compare unroll settings, **not** checks
on/off, and cannot fill this table. Its n-body source is not in this checkout.

To finish the experiment with the toolchains installed:

1. Keep the benchmark source, input, tool versions and flags identical between builds. Use both
   the five-body array and inline-array forms from #406, 50 million steps, and simd128 on both.
   Record the source revision; do not compare different algorithm or data-layout variants as an
   effect of removing checks.
2. Save the original numbered code modules (`bin/wasm/obj/<Name>/<Name>.*.bc`) and disassemble
   them with the WASI SDK's clang (`-S -emit-llvm`). Inspect both that IR and IR optimized with
   the same flags as `build_wasm`; count the checks in `Advance`, not just the whole program.
3. For an **unsafe, measurement-only upper bound**, make disposable copies under `/tmp` and replace
   only the null-check comparisons with constant false. Leave data objects, bounds checks,
   arithmetic, unroll settings, per-module compilation and linker flags unchanged. Recompile
   and relink both versions through the same pipeline. Never run the unchecked copies on
   untrusted inputs or ship them: this is not a proposed fix.
4. Require identical initial/final energies and exit codes. Warm up wasmtime, then alternate
   checked/unchecked runs at least ten times; report median and range, host CPU, wasmtime version,
   flags and whether process startup/compilation is included. Report linked `.wasm` sizes too.
   Test a raised unroll budget separately, not in just one member of a pair.
5. Repeat on C64 bitcode built with `--Os`, first for `Minimal`, `SmallObjects`, `SmallDoubles`
   and `Refs`, then the rest of `C64_SAMPLES`. Apply the experimental edit before `ll2mos` and
   llvm-mos optimization, relink with `zero-bitcode c64-link`, and compare `wc -c` of each final
   `.prg`, not the intermediate IR or ELF. Keep `-mlto-zp=0`, stack and heap settings fixed.
   Use `llvm-nm` on the `.prg.elf` to ensure the routines survived compilation, and run the
   normal-input cases in VICE. The unchecked variant must not replace the null-failure tests.
   `scripts/sizes.sh c64` checks the production build against CI baselines; the experiment also
   needs its own paired sizes because that baseline is not an unchecked build.

The measurement portion of [#407](https://github.com/OnurGumus/zero-csharp/issues/407) remains open.
No null-check removal is enabled by this investigation.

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
- **One thread.** zerocore's WebAssembly build is its single-threaded 32-bit build.
- **Clocks.** `lib/Clock.cs` and the samples call `clock_gettime` with Linux's clock numbers, 0 for
  the wall clock and 1 for the monotonic one. In WASI's C library a clock ID is a pointer, so
  `wasm/runtime.c` has its own `clock_gettime`, linked before the library's, that takes the numbers.
- **Files.** A module sees only the directories its runtime grants it. `./run.sh --wasm` runs
  wasmtime with `--dir=.`, so [`File`](read-and-write-files.html) works in the current directory.
- **Exit codes.** Modules are linked for WASI 0.1 (`wasm32-wasip1`), which passes exit codes through.
  WASI 0.2 only reports success or failure, and the samples report failed checks in their exit code.
- **Stacks.** The link sets a 1 MB stack, and `wasm/runtime.c` reserves a 1 MB shadow stack, where
  managed code keeps the locals WebAssembly's own stack can't address.
- **No fibers.** A WebAssembly program has no way to switch stacks, so [fibers](use-fibers.html),
  and the timers, tasks and channels built on them, don't run.
- **`Catch.Run` can't catch.** Nothing can jump back up the stack, so a `throw` ends the program as
  if there were no [`Catch.Run`](recover-from-errors.html).
- **Not supported:** sockets and the network, [starting programs](start-programs.html), callbacks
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

See also: [How the targets work](../concepts/targets.html), [Build for DOS](build-for-dos.html),
which starts from the same bitcode, and [Limits](../concepts/limits.html).
