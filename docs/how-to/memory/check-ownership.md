---
title: Check ownership and borrowing
index: 10
---

# Check ownership and borrowing

A worker hands a buffer to a queue. Another variable still points at the same bytes.
Can the worker keep using that variable? If the queue now owns the buffer, even a read
through the old variable can race with the next owner.

Use `[Owned]` in C# or `[<Owned>]` in F# to say which call takes ownership.
[DotNetProve](../../concepts/glossary.html#dotnetprove) checks the compiled code for
uses of the old reference, including through aliases.

The [ownership attributes](../../reference/ownership.html) ship in `BflatLib.dll` in
SDK builds after 0.26.0. Checking is a separate step. An ordinary build accepts the
examples below, including the deliberate mistake. The attributes add no run-time checks,
move no bytes and free no memory.

## Hand a buffer to a queue

In this example, `Transfer` takes ownership of the caller's array. Enqueuing it moves
ownership into the queue. The helper borrows the queue to remove the item, then returns
ownership of the array. Both languages use `System.Collections.Generic`. The F# examples
also open `System.Runtime.CompilerServices` so that `NoInlining` keeps the calls visible
to the prover.

<!-- sample: scripts/prove/ownership/Ownership.cs transfer -->
```csharp no-check reason="Checked by scripts/prove/ownership/check.py against zerocore"
// Only a queue of independent buffers can give back exclusive ownership.
[return: Owned]
static byte[] Take([BorrowedMut, OwnedElements] Queue<byte[]> pending)
    => pending.Dequeue();

[return: Owned]
static byte[] Transfer([Owned] byte[] buffer)
{
    var pending = new Queue<byte[]>();
    pending.Enqueue(buffer);
    return Take(pending);
}
```

<div class="fs-alt"></div>

<!-- sample: scripts/prove/ownership/Ownership.fs transfer -->
```fsharp no-check reason="Checked by scripts/prove/ownership/check.py against zerocore"
[<MethodImpl(MethodImplOptions.NoInlining)>]
[<return: Owned>]
let take ([<BorrowedMut; OwnedElements>] pending: Queue<byte[]>) =
    pending.Dequeue()

[<MethodImpl(MethodImplOptions.NoInlining)>]
[<return: Owned>]
let transfer ([<Owned>] buffer: byte[]) =
    let pending = Queue<byte[]>()
    pending.Enqueue(buffer)
    take pending
```

`OwnedElements` requires each entry to own its mutable data independently. Putting the
same array into two entries would break that promise. A caller that wants to keep using
the array must use the returned reference.

## Find a use after a move

This caller saves an alias before the handoff and ignores the returned owner.

<!-- sample: scripts/prove/ownership/Ownership.cs alias -->
```csharp no-check reason="Deliberate ownership error checked by scripts/prove/ownership/check.py"
static int OldAlias([Owned] byte[] buffer, bool send)
{
    var saved = buffer;
    if (send)
        Transfer(buffer);
    return saved.Length;
}
```

<div class="fs-alt"></div>

<!-- sample: scripts/prove/ownership/Ownership.fs alias -->
```fsharp no-check reason="Deliberate ownership error checked by scripts/prove/ownership/check.py"
[<MethodImpl(MethodImplOptions.NoInlining)>]
let oldAlias ([<Owned>] buffer: byte[]) send =
    let saved = buffer
    if send then transfer buffer |> ignore
    saved.Length
```

When `send` is false, the read is valid. When it is true, the handoff consumes the
original reference and all its aliases. DotNetProve reports **possible use after move**
at the read of `saved.Length`. If all you need is the length, save that integer before
the call. If you need the buffer, use the new owner returned by the call.

## Choose the contract

| What the method needs | What to mark |
|---|---|
| Take a reference and keep it | `[Owned]` on the parameter. It assumes exclusive ownership on entry. |
| Give ownership to the caller | `[return: Owned]` on the method. |
| Read without taking ownership | `[Borrowed]` on the parameter. A write through this reference is an error. |
| Write without taking ownership | `[BorrowedMut]` on the parameter. Access is exclusive while the borrow is in use. |
| Return a view into an input | `[return: BorrowedFrom(nameof(data))]` for a shared view or `[return: BorrowedMutFrom(nameof(data))]` for an exclusive one. Name every possible source. |
| Check a caller whose signature has no markers | `[CheckOwnership]` on the method. Mark each caller you want checked. |

In F#, use the same names inside `[<...>]`, for example
`[<return: BorrowedFrom("data")>]`. Keep `MethodImplOptions.NoInlining` on functions with
ownership contracts, including helpers in other assemblies.

A mutable slice borrows its parent. Finish using the slice before resuming work through
the parent. In the tests, `ResumeParent` writes through the child and then reads the
parent. `ExpiredChild` writes through the parent and then reads the child. The second
order produces **possible use of an ended mutable loan**.

## Keep the storage alive

Ownership answers who may use a value. An [object scope](run-dotnet-code-in-an-arena.html)
determines when the storage is freed. Handing a reference to a new owner does nothing
to extend that lifetime.

Combine `[NoEscape, CheckOwnership]` on a method that opens a scope. The `KeepValue`
test reads a list's count inside the scope and returns the integer. `ExpiredList` reads
the count after disposal and the check rejects it. To keep a string beyond the scope,
[copy it out](../errors/prove-with-contracts.html#check-row-lifetimes) while it is live.

## Run the checks

From a checkout of zero-csharp, use Python 3 and the .NET 11 SDK with the .NET 10
runtime. The host CI job uses DotNetProve 0.1.8 for ownership. The older tool pinned for
[contract proofs](../errors/prove-with-contracts.html) lacks these checks.

```bash
dotnet tool install DotNetProve --version 0.1.8 --tool-path ./tools/ownership
DOTNET_PROVE="$PWD/tools/ownership/dotnet-prove" \
    python3 scripts/prove/ownership/check.py
```

If you already have 0.1.8 at `~/.dotnet/tools/dotnet-prove`, run the Python command
alone. The runner builds the C# and F# examples against the host zerocore. It requires
a proof for every valid example and the expected diagnostic for every deliberate
mistake, each with 32-bit and 64-bit native integers. An `ok` line for `OldAlias`
means the runner caught the mistake.

## Check your own library

For a zero library named `MyApp`, run the following from its project directory.
Use the path to the tool you installed above or set `prover` to the global executable.
Build the implementation assembly with optimization and ask the SDK for the path
to the reference libraries it used.

```bash
prover="$HOME/.dotnet/tools/dotnet-prove"
ref=$(dotnet build MyApp.csproj -c Proof -t:Build -p:Optimize=true \
    -v:q -getProperty:ZeroRefDir)
"$prover" bin/Proof/zero03/MyApp.dll \
    --no-neighbours --corelib "$ref/System.Private.CoreLib.dll" \
    --ref "$ref/BflatLib.dll" --widths 32,64
```

For F#, pass the SDK's F# references too. The prover needs them to check for
inlined calls. In either language, include the assemblies that implement your
own helpers with additional `--ref` arguments.

```bash
prover="$HOME/.dotnet/tools/dotnet-prove"
ref=$(dotnet build MyApp.fsproj -c Proof -t:Build -p:Optimize=true \
    -v:q -getProperty:ZeroRefDir)
"$prover" bin/Proof/zero03/MyApp.dll \
    --no-neighbours --corelib "$ref/fsharp/System.Runtime.dll" \
    --ref "$ref/fsharp/System.Runtime.Extensions.dll" \
    --ref "$ref/fsharp/FSharp.Core.dll" --ref "$ref/BflatLib.dll" \
    --ref "$ref/FSharp.Printf.dll" --ref "$ref/FSharp.Control.dll" \
    --ref "$ref/Thoth.Json.dll" --widths 32,64
```

Look for each intended method at both widths. Missing, skipped or timed-out checks
leave the question open. A proof assumes the declared ownership on entry. Check the
callers too. Bounds, exceptions, synchronization and the allocator itself need
separate checks. Keep the [run-time arena checks](catch-arena-mistakes.html) enabled
while testing.
