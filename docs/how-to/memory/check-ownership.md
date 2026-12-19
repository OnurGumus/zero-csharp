---
title: Check ownership and borrowing
index: 10
---

# Check ownership and borrowing

A request builds a line of text in an [arena](../../concepts/memory.html) and hands
the buffer to a writer. Two mistakes are easy to make. The request might reuse the
buffer while the writer still needs it. Or the writer might wait until the request
ends, when the next request can overwrite those bytes.

* **Who may use the buffer now?** `[Owned]` marks a handoff. After the call, the
  sender must stop using its old reference and any copies of it. A borrow lets a
  helper read or edit the buffer temporarily.
* **How long are the bytes valid?** In zero mode, closing an
  [object scope](run-dotnet-code-in-an-arena.html) frees the objects allocated
  in it, whoever owns them. `[NoEscape]` asks the prover to look for references
  that escape the scope or are used after disposal on normal paths.

If all your temporary data stays local, start with the scope. Add ownership
contracts where two parts of the program could both think they can use the same
buffer. [DotNetProve](../../concepts/glossary.html#dotnetprove) checks these
contracts on compiled code. An ordinary build accepts even the deliberate mistakes
below. The attributes add no run-time checks, move no bytes and free no memory.

## Follow one buffer through a scope

Reserve the last byte for a newline. Finishing the line ends the draft stage.
The next stage gets the **same array** with that byte filled in. For an input of
`A` (65), here's what each step leaves in the arena.

```text
Step                       Bytes in the scope     Who may use the array?
Create draft               [65][ 0]               draft
Call FinishLine            [65][10]               FinishLine, then ready
Call HasNewline            [65][10]               helper borrows, then ready
Close the scope            space can be reused    nobody
```

<!-- sample: scripts/prove/ownership/Ownership.cs line -->
```csharp no-check reason="Checked by scripts/prove/ownership/check.py against zerocore"
[return: Owned]
static byte[] FinishLine([Owned] byte[] line)
{
    if (line.Length > 0) line[line.Length - 1] = 10;
    return line;
}

static bool HasNewline([Borrowed] byte[] line)
    => line.Length > 0 && line[line.Length - 1] == 10;

[NoEscape, CheckOwnership]
static bool CheckLine(Arena arena, byte ch)
{
    unsafe
    {
        // SAFETY: only a bool leaves the scope.
        using var scope = arena.OpenObjectScope();
        var draft = new byte[] { ch, 0 };
        var ready = FinishLine(draft);
        return HasNewline(ready);
    }
}
```

<div class="fs-alt"></div>

<!-- sample: scripts/prove/ownership/Ownership.fs line -->
```fsharp no-check reason="Checked by scripts/prove/ownership/check.py against zerocore"
[<MethodImpl(MethodImplOptions.NoInlining)>]
[<return: Owned>]
let finishLine ([<Owned>] line: byte[]) =
    if line.Length > 0 then line.[line.Length - 1] <- 10uy
    line

[<MethodImpl(MethodImplOptions.NoInlining)>]
let hasNewline ([<Borrowed>] line: byte[]) =
    line.Length > 0 && line.[line.Length - 1] = 10uy

[<NoEscape; CheckOwnership; Safety "Only a bool leaves the scope">]
let checkLine (arena: Arena) (ch: byte) =
    use scope = arena.OpenObjectScope()
    let draft = [| ch; 0uy |]
    let ready = finishLine draft
    hasNewline ready
```

The two `Owned` markers apply to the array. The caller still manages the arena.
The parameter takes the draft and the return value gives ownership back under
the name `ready`. A **move** changes which reference you may use.
The newline check only reads the array, so it takes a shared borrow. Its Boolean
result is independent of the array and survives the end of the scope.

The caller has no ownership markers on its parameters or result. `CheckOwnership`
selects it for checking, and `NoEscape` adds the scope check. In F#, open
`System.Runtime.CompilerServices` for `NoInlining` so the prover can see each call.

## Spot the two mistakes

**Use the draft again.** Change the last call to pass `draft` instead of `ready`.
The test named `OldDraft` does this. Both names still point at the same live bytes,
so a run can give the right answer and page protection has nothing to catch.
DotNetProve reports **possible use after move**. Use `ready` from the handoff
onward. If the helper should only edit the caller's draft, give it a
`[BorrowedMut]` parameter, return no value and keep using the draft after the call.

**Use the new owner too late.** Move just the read outside the scope.

<!-- sample: scripts/prove/ownership/Ownership.cs expired-line -->
```csharp no-check reason="Deliberate lifetime error checked by scripts/prove/ownership/check.py"
[NoEscape, CheckOwnership]
static bool ExpiredLine(Arena arena, byte ch)
{
    byte[] ready;
    unsafe
    {
        using var scope = arena.OpenObjectScope();
        var draft = new byte[] { ch, 0 };
        ready = FinishLine(draft);
    }   // The arena can reuse the bytes here.
    return HasNewline(ready);
}
```

<div class="fs-alt"></div>

<!-- sample: scripts/prove/ownership/Ownership.fs expired-line -->
```fsharp no-check reason="Deliberate lifetime error checked by scripts/prove/ownership/check.py"
[<NoEscape; CheckOwnership; Safety "Deliberate use after disposal">]
let expiredLine (arena: Arena) (ch: byte) =
    let ready =
        use scope = arena.OpenObjectScope()
        let draft = [| ch; 0uy |]
        finishLine draft
    hasNewline ready
```

This time the writer uses the right reference. The scope has already freed its
array, so DotNetProve reports **possible use after object scope disposal**.
Declaring `ready` outside the block only gives the variable a longer life.

## Keep the storage alive

Choose what the writer needs after the request ends.

* **Just the answer.** Do the read inside the scope and return the Boolean, as
  above. A length or count works the same way.
* **The bytes, with no copy.** Allocate the buffer in a separate, longer-lived
  arena from the start. Let the request borrow it to fill it. Keep that arena
  alive until the writer finishes.
* **Bytes already in the request arena.** Before closing the scope, direct
  allocations to a second arena with `keep.AllocateObjectsHere()` and call
  `requests.CopyOut(ready)` on the source arena. Give the writer the copy.
  [Keep a result with CopyOut](run-dotnet-code-in-an-arena.html#keep-a-result-with-copyout)
  shows the two arenas together. For a string, a scope can also
  [copy it to the previous allocator](../errors/prove-with-contracts.html#check-row-lifetimes).

A queue that lives longer than the request still stores a reference to the
original array if you enqueue it directly. Moving ownership into the queue
leaves the array in the request arena.

## Hand a buffer to a queue

In this example, `Transfer` takes ownership of the caller's array. Enqueuing it moves
ownership into the queue. The helper borrows the queue to remove the item, then returns
ownership of the array. Both languages use `System.Collections.Generic`. This
example checks the handoff alone. DotNetProve 0.1.8 can report a possible escape
when a scope-local queue holds a scope-local buffer, even if both die together.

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
| Check the lifetime of objects made under `OpenObjectScope()` | `[NoEscape]` on the method that opens the scope. Combine it with `[CheckOwnership]` as above. |

In F#, use the same names inside `[<...>]`, for example
`[<return: BorrowedFrom("data")>]`. Keep `MethodImplOptions.NoInlining` on functions with
ownership contracts, including helpers in other assemblies.

A mutable slice borrows its parent. Finish using the slice before resuming work through
the parent. In the tests, `ResumeParent` writes through the child and then reads the
parent. `ExpiredChild` writes through the parent and then reads the child. The second
order produces **possible use of an ended mutable loan**.

## Run the checks

The [ownership attributes](../../reference/ownership.html) ship in `BflatLib.dll` in
SDK builds after 0.26.0. From a checkout of zero-csharp, use Python 3 and the .NET 11
SDK with the .NET 10 runtime. The host CI job uses DotNetProve 0.1.8 for ownership.
The older tool pinned for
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
callers too. These examples check objects made under `OpenObjectScope()`. They
give no guarantee about raw pointers across a manual `Reset()` or `Destroy()`.
Bounds, exceptions, synchronization and the allocator itself need separate checks.
Keep the [run-time arena checks](catch-arena-mistakes.html) enabled while testing.
