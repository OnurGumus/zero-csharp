# Checking Zero proofs

Run `scripts/prove/nullable.sh` with DotNetProve 0.1.33 and the .NET 11 SDK to
check zero's `Option` and `ValueOption` conversions for every nullable `int`,
including a present zero, at both native widths. The prover only recognizes
managed `System.Nullable`. The script compiles `fsharp/core/option.fs` in
a separate namespace against .NET 11 to isolate the conversion logic.
`sdk/test/run.sh fsharp_core_apis` exercises the zerocore representation.

Run these commands from the repository root. The regular proof job uses the
version in `scripts/prove/.config/dotnet-tools.json`. The host job also runs
`MustThrow` and `ConcurrentProve` specs by name and requires a proof at both widths.
CI uses DotNetProve 0.1.29 for these additional proofs. The ArenaList setter
checks need support for retry loops and native-sized atomic operations.
Mutation and ownership tests still use 0.1.8 in CI. Locally the scripts
use the global tool unless you set `DOTNET_PROVE` to another executable.

```sh
scripts/prove/check.sh InboxFairness
PROVE_VARIANTS=host scripts/prove/check.sh ReverseTypedRejectsNull
PROVE_VARIANTS=host scripts/prove/check.sh ParallelSetClaims
PROVE_VARIANTS=host scripts/prove/check.sh SetExcludesGrowth
PROVE_VARIANTS=host scripts/prove/check.sh ImmutableInitializeOnce
PROVE_VARIANTS=host scripts/prove/check.sh ImmutableUpdateRetry
python3 scripts/prove/mutate.py InboxState::CanSpin
python3 scripts/prove/ownership/check.py
```

The immutable update models use integer IDs for snapshot identity. The
prover checks all interleavings of two writers under sequential consistency.
Each writer publishes at most once, so a single retry covers a lost race.
The models leave reference storage, weaker memory ordering and additional
writers to runtime testing.

Omit the method from `mutate.py` to run the same set as the host CI job.
Each selected implementation needs at least one mutation and a direct
specification, with matching edits at 32 and 64 bits. A killed mutation
changes behavior and is detected by a specification. An equivalent edit
has no distinguishing input in the prover's model. Missing results,
uncovered edits, inconclusive results and unexpected survivors fail the run.

One edit to `DictStorage.Grow` lowers the cutoff from 2³⁰ to 2³⁰ − 1.
It changes only the result for capacity 2³⁰ − 1. Initial allocation and
doubling always produce powers of two on success. The runner reports that
specific survivor and checks its witness at each width.

## Explore a suggested contract

```sh
out=$(mktemp -d)
dotnet build scripts/prove/specs/Specs.csproj -c Release -o "$out" \
    -p:DefineConstants=DEBUG%3BTRACE%3BCONTRACTS_FULL
"${DOTNET_PROVE:-$HOME/.dotnet/tools/dotnet-prove}" "$out/Specs.dll" \
    --no-neighbours --corelib "$out/System.Private.CoreLib.dll" \
    --widths 32,64 --suggest --only IsFull
```

Review any proposed preconditions against the callers and original input
domain. Prove accepted contracts again with discovery off.

## Ownership checks

The C# and F# examples use the public attributes from [lib/Ownership.cs](../../lib/Ownership.cs).
See [Check ownership and borrowing](../../docs/errors/prove/check-ownership.md).
The host CI job checks both native integer widths. Each positive case must prove
and each deliberate mistake must produce its specific ownership diagnostic.
These checks cover moves, borrows and scope disposal. Bounds, exceptions
and the allocator implementation require separate checks.

With a development build that supports Zero collection homes and span
loans, include the extra cases against the actual zerocore and BflatLib.

```sh
DOTNET_PROVE=/path/to/DotNetProve Z3=/path/to/z3 \
    python3 scripts/prove/ownership/check.py --collections
```

## Directly awaited helpers

Build the checked native SDK payload and use a DotNetProve build with async
request support. Version 0.1.11 can prove the saved state index but skips
the compiler-generated request bodies.

```sh
PROVE_VARIANTS=host scripts/prove/check.sh ResumeTarget
./build.sh --sdk-payload sdk/ZeroCSharp.Sdk/payload
DOTNET_PROVE=/path/to/DotNetProve Z3=/path/to/z3 \
    python3 scripts/prove/check-async-helpers.py
```

The script adds proof attributes to temporary copies of both SDK fixtures.
It requires a verdict for each method, optimization mode and native width.
It also checks that a static store in a nested helper, dropping a task,
saving a task for later and inspecting only its awaiter all fail.
The lifetime check assumes a checked handler owns the returned task
through cleanup. Run `sdk/test/run.sh temporary_async` for the native
fault, cancellation and allocation failure tests.
