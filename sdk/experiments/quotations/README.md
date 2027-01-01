# F# quotations at build time

Can a Zero program specialize a function without carrying an expression tree
onto the C64? This experiment composes three copies of `fun x -> 3 * x + 1`
and emits a straight-line function. The C64 program was byte-for-byte
identical to the handwritten version (11,193 bytes with ZeroCSharp.Sdk 0.30.0).

[Kernel.fsx](Kernel.fsx) runs on the build machine with the .NET SDK's
FSharp.Core. F# type-checks the quotations and handles the splices.

```fsharp
<@ fun x -> (%step) ((%previous) x) @>
```

[Emit.fs](Emit.fs) walks the resulting tree. It gives each binding a fresh
name and evaluates a spliced argument once. [Quotations.targets](Quotations.targets)
runs FSI before F# orders its sources and adds the generated `Kernel.g.fs`
to the project's inputs. Look under `obj/Release/zero03/` after a native build.

This is an opt-in project import that runs a trusted script during the build.
No changes to the shipped SDK, zerocore or Zero's FSharp.Core are needed.
Ordinary zero-mode `.fs` files still cannot construct or inspect quotations.
The emitter accepts closed `int -> int` lambdas, integer values, local bindings,
direct lambda applications and unchecked integer addition, subtraction and
multiplication. Other expressions fail generation. A production feature for
quotations embedded in target source would need a different front end.

## Run the experiment

From this directory with .NET SDK 11 and the usual native build tools, run
`./check.sh` for the host and .NET. Use `./check.sh --c64` to also compare
both C64 images, check the linked symbol and run in VICE. This needs the
repository's C64 setup. In a worktree set `C64_TOOLS` to the absolute path
of the main checkout's `tools/c64` if the tools are already installed there.

To check the generated function for every signed 32-bit input, including
wraparound, run the following after the native build.

```sh
dotnet build proof -c Release
cmp obj/Release/zero03/Kernel.g.fs proof/obj/Release/net11.0/Kernel.g.fs
dotnet prove proof/bin/Release/net11.0/Proof.dll --widths 32,64 --require-unconditional
```

The proof checks this kernel against `27 * x + 13`. It covers the generated
F# compiled for .NET. It does not establish correctness of the emitter for
all quotations or of the native compiler.
