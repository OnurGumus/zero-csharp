# <img src="docs/img/mark.svg" width="36" alt=""> Zero C#

**Compile C# and F# to small native programs without the .NET runtime or a garbage collector.**

[Hello World](samples/Hello.cs) fits in **12 KB** on Linux x64. The same SDK can build
a web server, a game for a Commodore 64 or firmware for a Raspberry Pi Pico 2.

**[Run samples in your browser](https://onurgumus.github.io/zero-csharp/get-started/browser.html)** ·
[Quickstart](#try-it) ·
[Compare features](#compare-features) ·
[Port a .NET app](https://onurgumus.github.io/zero-csharp/from-dotnet/index.html) ·
[Documentation](https://onurgumus.github.io/zero-csharp/)

## Beacon in under 2 KB of WebAssembly

<a href="https://onurgumus.github.io/zero-csharp/beacon/"><img align="right" width="27%" src="docs/img/beacon.png" alt="Play Beacon, a first-person maze at sunset"></a>

Both versions generate the maze, check for collisions and draw every pixel of the
640 × 480 view. Use the arrow keys or hold an edge of the view to reach the amber gate.

| Play | Source | WebAssembly | With JS and HTML, uncompressed |
|---|---|---:|---:|
| [C#](https://onurgumus.github.io/zero-csharp/beacon/) | [Beacon.cs](web/Beacon/Beacon.cs) | 1,579 bytes | 3,366 bytes |
| [F#](https://onurgumus.github.io/zero-csharp/beacon/fsharp/) | [Beacon.fs](web/Beacon/Beacon.fs) | 1,758 bytes | 3,544 bytes |

Measured with the .NET 10.0.402 SDK. Each page shows its own build size.
The [F# proofs](scripts/prove/beacon/Proofs.fs) compare the two versions'
maze walls, collision checks and colours.

<br clear="right">

## N-body benchmark

C# and F# both finished **within 0.5% of Rust** over 50 million steps on an Apple M2 Max.

| [Zero C#](samples/NBody.cs) | [Zero F#](scripts/nbody-autovec/Kernel.fs) | [Rust](scripts/nbody-autovec/bench.rs) |
|:---:|:---:|:---:|
| **1.2798 s** | **1.2771 s** | **1.2745 s** |

Median wall time across five runs. LLVM auto-vectorized the C# and F# loops.
All 30 position and velocity values matched bit for bit in every run.
[Reproduce the benchmark](scripts/nbody-autovec/README.md)

<p align="center">
  <a href="https://onurgumus.github.io/zero-csharp/#c64-title"><img width="49%" src="docs/img/c64-paddles.jpg" alt="Watch a C# game running on a Commodore 64 in VICE"></a>
  <a href="pico-thoth.png"><img width="49%" src="pico-thoth.png" alt="F# and Thoth.Json on a Raspberry Pi Pico 2 match all 102 lines of desktop .NET output"></a>
</p>

<p align="center">
  <a href="samples/Paddles.cs">C# game on the C64</a> ·
  <a href="sdk/test/fixtures/fsthoth/Program.fs">F# and JSON on a Pico 2</a>
</p>

## Try it

Use **.NET SDK 10.0.400 or newer** on Linux x64 or arm64, Windows x64 or an Apple Silicon Mac.

For [F#](https://onurgumus.github.io/zero-csharp/fsharp/write-fsharp.html),
replace the second line with `dotnet new zero -lang F# -o Hello`.

```sh
dotnet new install ZeroCSharp.Templates
dotnet new zero -o Hello
cd Hello
dotnet run
```

```text
What's your name? Ada
Hello, Ada!
```

Run the executable in `bin/Debug/zero03/` on its own. The destination machine
doesn't need .NET. [Build and publish your first program →](https://onurgumus.github.io/zero-csharp/get-started/install-with-dotnet.html)

## Memory without a GC

Ordinary heap objects live until exit. To count dishes in 1,000 café orders,
open **one temporary scope per order**. Keep the count and let Zero reclaim
the list and its backing array when the function returns.

**C#** · [Full program](sdk/test/fixtures/temporarydocs/Orders.cs)

<!-- sample: sdk/test/fixtures/temporarydocs/Orders.cs count -->
```csharp
static int CountDishes()
{
    using var scope = Temporary.Open();
    var order = new List<string> { "Soup", "Bread" };
    return order.Count;
}
```

**F#** · [Full program](sdk/test/fixtures/temporarydocs/Orders.fs)

<!-- sample: sdk/test/fixtures/temporarydocs/Orders.fs count -->
```fsharp
let countDishes () =
    use scope = Temporary.Open()
    let order = ResizeArray<string>()
    order.Add("Soup")
    order.Add("Bread")
    order.Count
```

Both programs print **2000**. Remove the `Temporary.Open()` line and the
answer stays the same, but the lists accumulate on the heap.

| Heap bytes still allocated at exit | C# | F# |
|---|---:|---:|
| Ordinary heap | 112,024 | 112,000 |
| With `Temporary.Open()` | **24** | **0** |

Measured on macOS arm64 with a local Zero SDK 0.27.0 build. The 24 bytes
in C# are startup arguments. [Run the experiment →](https://onurgumus.github.io/zero-csharp/memory/temporary/temporary-scopes.html#see-what-changed)

[Keep a string](https://onurgumus.github.io/zero-csharp/memory/temporary/temporary-scopes.html#keep-a-receipt) ·
[Keep data across an await](https://onurgumus.github.io/zero-csharp/memory/temporary/temporary-async.html) (experimental) ·
[Choose an arena explicitly](https://onurgumus.github.io/zero-csharp/memory/arenas/run-dotnet-code-in-an-arena.html)

## Catch mistakes before you run

**The native SDK checks temporary scopes automatically.** Change the function
to return the list and read its count in the caller. Both builds reject it.

```text
ZERO035: 'order' may be used after disposal. Use it before closing the scope.
```

**[`[NoEscape]`](https://onurgumus.github.io/zero-csharp/errors/prove/prove-more.html#prove-that-nothing-outlives-its-scope)**
lets you check an explicit object scope separately with DotNetProve. In the
[database example](scripts/prove/rows/Rows.cs), a helper saves a row's string
in a static field. The prover names the helper that kept it.

```text
[NoEscape] possible arena escape through a static field at Rows::Retain
```

- [Check ownership](https://onurgumus.github.io/zero-csharp/errors/prove/check-ownership.html)
  with `[Owned]`, `[Borrowed]` and `[BorrowedMut]`. DotNetProve can catch the till
  clearing an order after handing it to the kitchen.
- [Check a game loop](https://onurgumus.github.io/zero-csharp/memory/checks/check-a-method-never-allocates.html)
  with `[NoAlloc]` and `[NoLock]`. The SDK warns if a helper might allocate or wait.

## Compare features

| Feature | **Zero (C# / F#)** | .NET (JIT) | [.NET Native AOT][aot] | Rust |
|---|---|---|---|---|
| Deployment | Native binary with [zerocore](zerocore/README.md) | IL with CoreCLR | Native binary with .NET runtime | Native binary |
| Garbage collector | **No** | Yes | Yes | No |
| Memory control | [Temporary scopes](#memory-without-a-gc) and arenas | GC and native buffers | GC and native buffers | Ownership and `Drop` |
| Example [targets](#targets) | Desktop, Wasm, UEFI, Pico 2, C64 | Windows, Linux, macOS | Windows, Linux, macOS | [Desktop, Wasm, UEFI, bare metal][rust-targets] |
| GPU kernels | [Metal (experimental) and CUDA][zero-gpu] | [ComputeSharp][gpu-net] | [ComputeSharp][gpu-net] | [Rust GPU][gpu-rust] (experimental) |
| SIMD in loops | [LLVM auto-vectorization](#n-body-benchmark) | [Explicit vectors][simd] | [Explicit vectors][simd] | [LLVM auto-vectorization][rust-simd] |
| Allocation checks | `[NoAlloc]` on methods | [C# analyzer][alloc-net] | [C# analyzer][alloc-net] | [Test allocator][alloc-rust] |
| Escape checks | Temporary scopes and `[NoEscape]` | C# [`scoped` refs][scoped] | C# [`scoped` refs][scoped] | Lifetimes |
| Ownership | `[Owned]`, `[Borrowed]`, `[BorrowedMut]` | Shared by default | Shared by default | [Moves and borrows][rust-borrow] |
| Theorem proving | [DotNetProve][zero-proofs] | [DotNetProve][prove] | [DotNetProve][prove] before AOT | [Verus][verus] |

**Zero checks temporary scopes at build time.** The SDK also warns if a helper
can allocate under `[NoAlloc]` or wait under `[NoLock]`. Ownership and `[NoEscape]`
checks are experimental and require a separate DotNetProve run.

[aot]: https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/
[rust-targets]: https://doc.rust-lang.org/rustc/platform-support.html
[zero-gpu]: https://onurgumus.github.io/zero-csharp/guides/speed/run-code-on-the-gpu.html
[gpu-net]: https://github.com/Sergio0694/ComputeSharp
[gpu-rust]: https://github.com/Rust-GPU/rust-gpu
[simd]: https://learn.microsoft.com/en-us/dotnet/standard/numerics/
[rust-simd]: https://doc.rust-lang.org/rustc/codegen-options/index.html#no-vectorize-loops
[alloc-net]: https://github.com/microsoft/RoslynClrHeapAllocationAnalyzer
[alloc-rust]: https://docs.rs/assert_no_alloc/latest/assert_no_alloc/
[scoped]: https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/statements/declarations#scoped-ref
[rust-borrow]: https://doc.rust-lang.org/book/ch04-02-references-and-borrowing.html
[zero-proofs]: https://onurgumus.github.io/zero-csharp/errors/prove/prove-with-contracts.html
[prove]: https://github.com/OnurGumus/DotNetProve
[verus]: https://verus-lang.github.io/verus/guide/

### Coming from .NET

You can use generics, records, spans, LINQ, F# unions and pattern matching.
On targets with fibers, you also get `async` and `task`.

`try`, `catch`, `finally` and `using` [work as on .NET](https://onurgumus.github.io/zero-csharp/errors/recover-from-errors.html)
in programs built with an SDK newer than 0.27.0. This is experimental, and the build refuses
[a few forms](https://onurgumus.github.io/zero-csharp/errors/recover-from-errors.html#what-the-build-refuses).
[Reflection](https://onurgumus.github.io/zero-csharp/guides/generated-code/use-reflection.html)
is experimental and limited to types you select at build time.

[Check compatibility](https://onurgumus.github.io/zero-csharp/from-dotnet/check-compatibility.html) ·
[See all limits](https://onurgumus.github.io/zero-csharp/from-dotnet/limits.html)

## Targets

Build the same project for another machine with `dotnet build -p:ZeroTarget=win-x64`.

| Platform | `ZeroTarget` |
|---|---|
| Linux | `linux-x64`, `linux-arm64`, `linux-musl-x64`, `linux-musl-arm64` |
| Windows and macOS | `win-x64`, `win-arm64`, `osx-arm64` |
| [Apple GPU (Metal)](https://onurgumus.github.io/zero-csharp/guides/speed/run-code-on-the-gpu.html) | `osx-arm64` with `ZeroGpu=Metal` |
| [NVIDIA GPU (CUDA)](https://onurgumus.github.io/zero-csharp/guides/speed/run-code-on-the-gpu.html#run-on-nvidia-gpus) | `linux-x64` or `linux-arm64` with `ZeroGpu=Cuda` |
| Android and iOS simulator (command line) | `android-arm64`, `iossimulator-arm64` |
| WebAssembly (WASI or browser) | `wasm` |
| UEFI firmware | `uefi-x64`, `uefi-arm64` |
| Raspberry Pi Pico 2 and Arduino Uno R4 | `pico2`, `r4` |
| Commodore 64 and Commander X16 | `c64`, `cx16` |
| .NET 11 on Linux, macOS or Windows | `dotnet` |

[Platform requirements and test coverage](https://onurgumus.github.io/zero-csharp/platforms/targets.html) ·
[Build for several targets](https://onurgumus.github.io/zero-csharp/platforms/build-for-another-target.html#build-for-several-targets) ·
[DOS and RISC-V builds](https://onurgumus.github.io/zero-csharp/platforms/build-from-the-repository.html)

## Samples

- **[LeetCode 75](samples/LeetCode75/)** runs 75 C# solutions, each in its own temporary scope, with tests and separate proofs.
- **[TodoMVC](web/TodoMvc/README.md)** pairs a WebAssembly page with a native HTTP server and SQLite in C# or F#.
- **[C64Llm](samples/C64Llm/README.md)** tells stories in F# on a Commodore 64 with 512 KB of expansion RAM.
- **[Quiz](https://onurgumus.github.io/zero-csharp/get-started/tutorial/index.html)** builds a command-line game one step at a time.
- **[GPU kernels](samples/Gpu.cs)** run matrix multiplication on Metal and CUDA. We checked the results against the CPU on an Apple M2 Max and an NVIDIA A40.

[Browse all samples](samples/) ·
[Run a ZeroScript rule](https://onurgumus.github.io/zero-csharp/guides/zeroscript/command-line.html) ·
[API reference](https://onurgumus.github.io/zero-csharp/reference/library/index.html) ·
[Build and contribute](CONTRIBUTING.md)

## License

Zero C#, zerocore and the SDK are [MIT licensed](LICENSE).
The [bflat compiler fork](https://github.com/OnurGumus/bflat) is AGPL-3.0.
See [licensing and third-party notices](LICENSING.md) for what ships with a program.
