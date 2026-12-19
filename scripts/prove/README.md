# Checking Zero proofs

Run these commands from the repository root. The regular proof job uses the
version in `scripts/prove/.config/dotnet-tools.json`. The host job also runs
the array `MustThrow` specs by name and requires a proof at both widths.
These exception checks, mutation tests and ownership checks use the global
DotNetProve 0.1.8 executable. Set `DOTNET_PROVE` to select a different executable.

```sh
scripts/prove/check.sh InboxFairness
PROVE_VARIANTS=host scripts/prove/check.sh ReverseTypedRejectsNull
python3 scripts/prove/mutate.py InboxState::CanSpin
python3 scripts/prove/ownership/check.py
```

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

## Ownership trial

The test assembly declares the ownership markers locally. The library and
its consumers need no additional dependency. Each positive case must prove
and each deliberate mistake must produce its specific ownership diagnostic.
These checks cover moves, borrows and scope disposal. Bounds, exceptions
and the allocator implementation require separate checks.

With a development build that supports Zero collection homes and span
loans, include the extra cases against the actual zerocore and BflatLib.

```sh
DOTNET_PROVE=/path/to/DotNetProve Z3=/path/to/z3 \
    python3 scripts/prove/ownership/check.py --collections
```
