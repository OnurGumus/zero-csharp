---
title: Check ownership and borrowing
index: 10
---

# Check ownership and borrowing

A customer orders soup and bread. You tap **Send to kitchen**. The till clears
the screen for the next customer. The cook opens the ticket and sees **zero items**.

We'll fix the till so the cook gets the right order, then make sure the program
can free a whole lunch service's orders without losing the figures for the
evening report.

<a id="spot-the-two-mistakes"></a>

## Where did the soup go?

The till keeps the names of the dishes in a list. The kitchen has a queue, a
line of orders waiting to be cooked. `Enqueue` adds an order at the back.
`Dequeue` takes the oldest one off the front. Each entry in the queue
is an entire order, so read `Queue<List<string>>` from the inside out.
Each dish has a name, a list of names makes an order and a queue holds
those orders. F# calls the same growable list `ResizeArray`. Both examples
use `System.Collections.Generic`.

The till calls `Clear()` to prepare for the next customer. The last line
plays the cook's part and counts the dishes on the first ticket.

<!-- sample: scripts/prove/ownership/Ownership.cs empty -->
```csharp no-check reason="Checked by scripts/prove/ownership/check.py against zerocore"
var kitchen = new Queue<List<string>>();
var order = new List<string> { "Soup", "Bread" };
kitchen.Enqueue(order);
order.Clear();
return kitchen.Dequeue().Count;
```

<div class="fs-alt"></div>

<!-- sample: scripts/prove/ownership/Ownership.fs empty -->
```fsharp no-check reason="Checked by scripts/prove/ownership/check.py against zerocore"
let kitchen = Queue<ResizeArray<string>>()
let order = ResizeArray<string>()
order.Add("Soup")
order.Add("Bread")
kitchen.Enqueue(order)
order.Clear()
kitchen.Dequeue().Count
```

Why does the last line return `0`? `Enqueue` copies a **reference** to the list.
Think of the reference as directions to where the list is stored. Follow either
set of directions and you arrive at the same list.

```text
After Enqueue                       After Clear

till's order ----+                  till's order ----+
                 +--> [Soup, Bread]                  +--> []
kitchen queue ---+                  kitchen queue ---+
```

`Clear()` removes the dishes from that list. The queue still has one ticket,
but the ticket is now empty. This happens even on ordinary .NET, on a single
thread, with plenty of memory.

## Give the next customer a fresh list

Once you send the order, leave it with the kitchen. Start a new list for the
next customer, who wants tea. Now there are two lists.

```text
front of queue --> [Soup, Bread]    first customer
back of queue  --> [Tea]            second customer
```

Giving the kitchen the original list saves a copy of every entry on every order.
That works as long as everyone follows one rule. **After sending an order,
the till must stop using it.** We call that transfer of responsibility
a *move*. The list stays where it was in memory.

## Make the rule checkable

How would you catch someone adding `Clear()` back six months from now?
[DotNetProve](../../concepts/glossary.html#dotnetprove) is a tool you run
on the compiled program. You tell it what each helper may do with its arguments.
It checks the helper and the callers you select, without having to operate the till.
The words in square brackets below are *attributes*. They describe the rules
the checker should enforce.

Start with a smaller job. The till displays “2 items” before you send the order.
Counting needs permission to read the list. The till still needs the list
afterwards. That's a **borrow**.

<!-- sample: scripts/prove/ownership/Ownership.cs count -->
```csharp no-check reason="Checked by scripts/prove/ownership/check.py against zerocore"
static int CountItems([Borrowed] List<string> order) => order.Count;
```

<div class="fs-alt"></div>

<!-- sample: scripts/prove/ownership/Ownership.fs count -->
```fsharp no-check reason="Checked by scripts/prove/ownership/check.py against zerocore"
[<MethodImpl(MethodImplOptions.NoInlining)>]
let countItems ([<Borrowed>] order: ResizeArray<string>) = order.Count
```

<div class="lang-text" data-lang="fsharp">

Open `System.Runtime.CompilerServices` for `NoInlining`. It keeps the helper
as a separate call so the checker can see which rule applies.

</div>

`Borrowed` means the helper can read the list during the call. If someone
changes the helper to clear the list after counting, it will still display
“2 items”. A test of the displayed number would pass. The checker flags
the write with **list mutation requires exclusive access**. In plain language,
the helper changed a list it only had permission to read.

Sending has two different requirements. The till will use the **queue** again
for the next customer, so the helper borrows it with permission to change it
(`BorrowedMut`). During that call the helper alone may use the queue.
The kitchen keeps the **order**, so the helper takes ownership of it (`Owned`).

<!-- sample: scripts/prove/ownership/Ownership.cs send -->
```csharp no-check reason="Checked by scripts/prove/ownership/check.py against zerocore"
static void Send([BorrowedMut] Queue<List<string>> kitchen,
                 [Owned] List<string> order)
{
    kitchen.Enqueue(order);
}
```

<div class="fs-alt"></div>

<!-- sample: scripts/prove/ownership/Ownership.fs send -->
```fsharp no-check reason="Checked by scripts/prove/ownership/check.py against zerocore"
[<MethodImpl(MethodImplOptions.NoInlining)>]
let send ([<BorrowedMut>] kitchen: Queue<ResizeArray<string>>)
         ([<Owned>] order: ResizeArray<string>) =
    kitchen.Enqueue(order)
```

Here is the corrected till. `CheckOwnership` asks the tool to check this
caller too. What will the cook see when both customers have ordered?

<!-- sample: scripts/prove/ownership/Ownership.cs two-orders -->
```csharp no-check reason="Checked by scripts/prove/ownership/check.py against zerocore"
[CheckOwnership]
static int FirstOrderSize()
{
    var kitchen = new Queue<List<string>>();
    var first = new List<string> { "Soup", "Bread" };
    Send(kitchen, first);

    var second = new List<string> { "Tea" };
    Send(kitchen, second);
    return kitchen.Dequeue().Count;
}
```

<div class="fs-alt"></div>

<!-- sample: scripts/prove/ownership/Ownership.fs two-orders -->
```fsharp no-check reason="Checked by scripts/prove/ownership/check.py against zerocore"
[<CheckOwnership>]
let firstOrderSize () =
    let kitchen = Queue<ResizeArray<string>>()
    let first = ResizeArray<string>()
    first.Add("Soup")
    first.Add("Bread")
    send kitchen first

    let second = ResizeArray<string>()
    second.Add("Tea")
    send kitchen second
    kitchen.Dequeue().Count
```

The result is **2**. The first list still holds soup and bread. The tea is
waiting in the second list. We can send another order through the same queue
because we only lent the queue to the first call. Sending `first` again
would break the rule. The kitchen already owns that list.

<details class="lesson">
<summary>Would saving the first list under another name let the till clear it?</summary>

Suppose the screen saved a reference called `onScreen` before sending the
order. Calling `onScreen.Clear()` afterwards would empty the cook's ticket
just as before. Two names for the same object are called *aliases*.
DotNetProve follows the saved reference and reports **possible use after move**
at the call to `Clear()`. The test called `ClearAfterSend` checks this case.

</details>

The attributes leave the running program unchanged. You can still compile
and run the broken till. [Run the checks](#run-the-checks) to catch it
before you ship.

<a id="follow-one-buffer-through-a-scope"></a>

## When can we free the orders?

A fresh list per customer fixes the empty ticket. It creates another problem
for a till running in [zero mode](../../concepts/glossary.html#zero-mode).
There is no garbage collector to reclaim those lists. If 500 customers come
in each day and we keep allocating on the ordinary heap, a week of lunches
leaves 3,500 lists allocated.

If the list only needs to live until you count it, start with
[a checked temporary scope](temporary-scopes.html#count-one-order).
The native SDK checks that scope even without attributes. A queue that
keeps the list until the cook is ready needs a longer lifetime.

Suppose every order is served by the end of lunch. We can give all the lists
one place to live, an **arena**. Opening an **object scope** sends ordinary
allocations on this thread into the arena. Closing it lets the arena reuse
that space all at once. Tomorrow's lunch can use the same space.

```text
Take orders      Serve the last dish     Close the lunch scope
[order 1][...]   [order 1][...]          [space available again]
|<---- lists are safe to read ---->|     |<--- old lists are gone
```

Closing the scope after each tap on **Send** would be too early. Even if the
kitchen owns the order, it still needs the list until the cook has read it.
A queue can keep a reference to a list after the arena has reclaimed its
memory. Following that reference can read somebody else's data or crash.

## Keep the count for the evening report

Let's isolate the report from the queue. Suppose we had just one customer
at lunch. The report needs the number of dishes. This version saves the
list and waits until after lunch to count them.

The examples below use the explicit API so you can reproduce the lifetime
verdicts with the pinned prover. With a checked SDK you can instead put
`using var scope = Temporary.Open();` or `use scope = Temporary.Open()`
around the work. The same late read then fails the native build with
[ZERO035](../errors/check-at-build-time.html#checked-temporary-scopes).

The caller supplies an [arena called `lunch`](run-dotnet-code-in-an-arena.html#wrap-the-code-in-an-object-scope).
`OpenObjectScope()` starts allocating objects there. The `using` in C# or
`use` in F# closes the scope at the end of its block. `NoEscape` asks the
checker to find any reference that could outlive the scope. Find the closing
point below. Is the list still available when we count the dishes?

<!-- sample: scripts/prove/ownership/Ownership.cs late -->
```csharp no-check reason="Checked by scripts/prove/ownership/check.py against zerocore"
[NoEscape, CheckOwnership]
static int LateCount(Arena lunch)
{
    List<string> order;
    unsafe
    {
        using var scope = lunch.OpenObjectScope();
        order = new List<string> { "Soup", "Bread" };
    }
    return CountItems(order);
}
```

<div class="fs-alt"></div>

<!-- sample: scripts/prove/ownership/Ownership.fs late -->
```fsharp no-check reason="Checked by scripts/prove/ownership/check.py against zerocore"
[<NoEscape; CheckOwnership; Safety "Deliberate use after disposal">]
let lateCount (lunch: Arena) =
    let order =
        use scope = lunch.OpenObjectScope()
        let items = ResizeArray<string>()
        items.Add("Soup")
        items.Add("Bread")
        items
    countItems order
```

In C#, leaving the `unsafe` block ends the `using` declaration. In F#, finishing
the inner `let order` expression ends the `use` binding. Both close the scope
**before** the count. The variable still exists, but the list's memory is
available for reuse. Even a read-only borrow is too late.

DotNetProve reports **possible use after object scope disposal**. The
compiler accepts the code because it relies on a promise from you. When
you open a scope in an `unsafe` block or mark a function with `Safety`,
you take responsibility for keeping every use of the list inside the scope.

Count the dishes while the list is still there. Return the number.

<!-- sample: scripts/prove/ownership/Ownership.cs early -->
```csharp no-check reason="Checked by scripts/prove/ownership/check.py against zerocore"
[NoEscape, CheckOwnership]
static int CountBeforeClosing(Arena lunch)
{
    unsafe
    {
        // SAFETY: only the integer leaves the scope.
        using var scope = lunch.OpenObjectScope();
        var order = new List<string> { "Soup", "Bread" };
        return CountItems(order);
    }
}
```

<div class="fs-alt"></div>

<!-- sample: scripts/prove/ownership/Ownership.fs early -->
```fsharp no-check reason="Checked by scripts/prove/ownership/check.py against zerocore"
[<NoEscape; CheckOwnership; Safety "Only the integer leaves the scope">]
let countBeforeClosing (lunch: Arena) =
    use scope = lunch.OpenObjectScope()
    let order = ResizeArray<string>()
    order.Add("Soup")
    order.Add("Bread")
    countItems order
```

The count is evaluated **before** the scope closes. The integer `2` contains
no reference to the list. You can reuse every byte of the lunch arena and
the report will still say `2`.

<a id="keep-the-storage-alive"></a>

## What if the cook still needs the whole order?

If takeaway orders can run past lunch, closing time is the wrong boundary for
those orders. Allocate them in a separate arena that lasts until pickup, or
[copy the orders still waiting](run-dotnet-code-in-an-arena.html#keep-a-result-with-copyout)
into that arena with `CopyOut` before closing lunch. Copying the reference
by putting it into a longer-lived queue would leave the list behind.

| What happened? | What to change |
|---|---|
| The list is alive, but the till emptied the cook's ticket. | Give the kitchen ownership. Start the next order with a fresh list. |
| The till left the ticket alone, but the arena freed it before the cook read it. | Keep the order's storage alive through the last read. |
| The report only needs the count. | Borrow the list while it is live and save the number. |

If your code creates, uses and discards everything inside one function,
you can start with [an object scope](run-dotnet-code-in-an-arena.html).
Ownership checks become useful when a change in one function could spoil
data another function still needs.

<a id="hand-a-buffer-to-a-queue"></a>
<a id="find-a-use-after-a-move"></a>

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

For a queue of independent orders, `[OwnedElements]` promises that no two
entries share mutable objects. It lets a helper return a removed entry with
`[return: Owned]`. See the
[ownership attributes](../../reference/ownership.html) for the full set.

**A limitation in DotNetProve 0.1.8.** It can flag a possible escape when a
queue and its contents are both created in the same scope, even if both die
together. The queue examples above check ownership separately from the examples
that check closing time.

## Run the checks

These instructions cover the explicit arena examples. To prove
`Temporary.Open()` or F# `temporary { }` separately, use a DotNetProve
build with temporary-scope support and matching Zero assemblies. The
pinned version below predates that support. A skipped proof is unresolved.

The [ownership attributes](../../reference/ownership.html) ship in `BflatLib.dll` in
SDK builds after 0.26.0. From a checkout of zero-csharp, use Python 3 and the .NET 11
SDK with the .NET 10 runtime. The host CI job uses DotNetProve 0.1.8 for ownership.
The older tool pinned for [contract proofs](../errors/prove-with-contracts.html) lacks these checks.

```bash
dotnet tool install DotNetProve --version 0.1.8 --tool-path ./tools/ownership
DOTNET_PROVE="$PWD/tools/ownership/dotnet-prove" \
    python3 scripts/prove/ownership/check.py
```

If you already have 0.1.8 at `~/.dotnet/tools/dotnet-prove`, run the Python command
alone. The runner builds the C# and F# examples against the host zerocore. It requires
a proof for every valid example and the expected diagnostic for every deliberate
mistake, each with 32-bit and 64-bit native integers. Look for these lines at both widths.

```text
ok   ClearAfterSend (32 bits) possible use after move
ok   FirstOrderSize (32 bits) proved
ok   LateCount (32 bits) possible use after object scope disposal
ok   CountBeforeClosing (32 bits) proved
```

Here `ok` means the test got the expected result. For each broken version the
tool found the mistake. For each repair it proved the ownership or lifetime rule.
The actual number of dishes is a separate question.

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
