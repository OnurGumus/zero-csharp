---
title: Check ownership and borrowing
index: 10
---

# Check ownership and borrowing

Two customers place orders before the cook looks at the screen. The first
orders soup and bread. The second orders tea. At the end of the shift,
the till reports **one dish served**. Where did the other two go?

<a id="spot-the-two-mistakes"></a>
<a id="give-the-next-customer-a-fresh-list"></a>

## Run the till

Start with a working till, then reproduce the bug by changing one line.
In a [Zero SDK project](../../get-started/install-with-dotnet.html)
named `Tickets` (SDK 0.27.0 or later), replace `Program.cs` or
`Program.fs` with this program and run `dotnet run`.

The till fills a queue with two orders. The cook takes the oldest ticket
first, adds its dish count to the total and prints the names. Each
ticket is a list of strings (`List<string>` in C# or `ResizeArray<string>`
in F#). We'll come back to the words in square brackets.

<!-- sample: sdk/test/fixtures/temporarydocs/Tickets.cs file -->
```csharp
using System;
using System.Collections.Generic;

static class Program
{
    static int CountItems([Borrowed] List<string> order) => order.Count;

    static void Send([BorrowedMut] Queue<List<string>> kitchen,
                     [Owned] List<string> order)
    {
        kitchen.Enqueue(order);
    }

    static void TakeOrders([BorrowedMut] Queue<List<string>> kitchen)
    {
        var first = new List<string> { "Soup", "Bread" };
        Send(kitchen, first);

        var second = new List<string> { "Tea" };
        Send(kitchen, second);
    }

    static void Main()
    {
        var kitchen = new Queue<List<string>>();
        TakeOrders(kitchen);
        int total = 0;
        while (kitchen.Count > 0)
        {
            var ticket = kitchen.Dequeue();
            total += CountItems(ticket);
            Console.WriteLine("Ticket [" + string.Join(", ", ticket) + "]");
        }
        Console.WriteLine($"Dishes served: {total}");
    }
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/Tickets.fs file -->
```fsharp no-check reason="The temporary_docs SDK test builds and runs both programs"
open System
open System.Collections.Generic
open System.Runtime.CompilerServices

[<MethodImpl(MethodImplOptions.NoInlining)>]
let countItems ([<Borrowed>] order: ResizeArray<string>) = order.Count

[<MethodImpl(MethodImplOptions.NoInlining)>]
let send ([<BorrowedMut>] kitchen: Queue<ResizeArray<string>>)
         ([<Owned>] order: ResizeArray<string>) =
    kitchen.Enqueue(order)

[<MethodImpl(MethodImplOptions.NoInlining)>]
let takeOrders ([<BorrowedMut>] kitchen: Queue<ResizeArray<string>>) =
    let first = ResizeArray<string>()
    first.Add("Soup")
    first.Add("Bread")
    send kitchen first

    let second = ResizeArray<string>()
    second.Add("Tea")
    send kitchen second

let kitchen = Queue<ResizeArray<string>>()
takeOrders kitchen
let mutable total = 0
while kitchen.Count > 0 do
    let ticket = kitchen.Dequeue()
    total <- total + countItems ticket
    Console.WriteLine("Ticket [" + String.Join(", ", ticket) + "]")
printfn "Dishes served: %d" total
```

```text
Ticket [Soup, Bread]
Ticket [Tea]
Dishes served: 3
```

## Where did the soup go?

Suppose the till clears the current order to get ready for the next
customer. Make one edit and run `dotnet run` again.

| Language | Find this line | Insert directly below it |
|---|---|---|
| C# | `Send(kitchen, first);` | `first.Clear();` |
| F# | `send kitchen first` | `first.Clear()` |

```text
Ticket []
Ticket [Tea]
Dishes served: 1
```

There are still **two tickets**. `Enqueue` stored a reference to the
first list. Both the till and the kitchen can reach that same list.

```text
After Send                           After first.Clear()

first ---------+                     first ---------+
               +--> [Soup, Bread]                   +--> []
queue front ---+                     queue front ---+
```

The cook reads the first list only after the till has cleared it.
The running total goes from 0 to 0 to 1. This can happen on .NET too,
even with a single thread.

Remove the `Clear` call. The next customer already gets a fresh list
named `second`. The first ticket now keeps its contents until the cook
reads them. The total goes from 0 to 2 to 3.

## Make the rule checkable

How can we catch that one-line change before anyone runs the till?
The attributes in the program tell [DotNetProve](../../concepts/glossary.html#dotnetprove)
which uses of a reference are allowed. Look at what the caller does
after each call.

| Argument | What the helper may do | What the caller does next |
|---|---|---|
| `kitchen` in `Send` | `BorrowedMut` gives the helper exclusive access to add a ticket during the call. | The till can send the tea order through the same queue. |
| `first` in `Send` | `Owned` transfers the list to the helper, which puts it in the queue. | The till must leave that list alone. Even `first.Clear()` is a use after the move. |
| `ticket` in `CountItems` | `Borrowed` lets the helper read the list during the call. | The cook can still print the dishes. Clearing the list inside the helper would break the borrow. |

A **move** changes who may use a value. It doesn't copy the dishes.
Saving another reference named `onScreen` before the call and clearing
`onScreen` afterwards has the same effect. The two names refer to the
same object. The checker follows both names.

<div class="lang-text" data-lang="fsharp">

The F# helpers use `MethodImplOptions.NoInlining` so their calls and
ownership attributes remain visible to the checker.

</div>

The attributes leave the running program unchanged. That's why the
broken program still built. [Run the ownership checks](#run-the-checks)
with the extra line in place. DotNetProve reports **possible use after
move** in `TakeOrders` (`takeOrders` in F#). Remove the line and check
again. The ownership check passes. Running the program separately
confirms the dishes and the total.

<a id="follow-one-buffer-through-a-scope"></a>
<a id="keep-the-count-for-the-evening-report"></a>
<a id="keep-the-storage-alive"></a>
<a id="what-if-the-cook-still-needs-the-whole-order"></a>

## When can we free the orders?

The till stops using the first ticket at `Send`. **The cook hasn't
even seen it yet.** Closing a temporary scope around each send would
reclaim the list while the queue still needs it. Ownership tells us
who may use the list. Its lifetime must cover the last use.

```text
Till                       Kitchen                      Report
Send soup and bread -----> read and print first  ----+
Send tea ----------------> read and print second ----+--> 3 dishes
                           last use of the lists          only an integer
```

The example runs once and exits. The ordinary heap is enough. If the
till runs all week, choose storage based on how long the cook needs
the tickets.

- **Serve an order immediately.** If only the number leaves the call,
  start with [`Temporary.Open()`](temporary-scopes.html#count-one-order).
  Count the dishes inside the scope. [Try returning the list](temporary-scopes.html#try-a-mistake)
  and the native SDK reports `ZERO035` before the program runs.
- **Queue orders for later, as in this program.** Keep the queue and
  all its tickets alive through the last print. The current temporary
  checker can't verify these queue operations. If the kitchen drains
  the queue by closing time, an [explicit arena for the shift](run-dotnet-code-in-an-arena.html)
  gives you a point to release everything together. Save the integer
  total for the evening report.
- **Leave an order waiting overnight.** A shift would end too early.
  [Copy the outstanding order](run-dotnet-code-in-an-arena.html#keep-a-result-with-copyout)
  into storage that lasts until pickup. Moving a reference to a new
  queue leaves the list in its original storage.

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
| Check a scope for references that outlive it | The native SDK checks `Temporary.Open()` automatically. For a separate DotNetProve lifetime check, mark the method with `[NoEscape]`. |

In F#, use the same names inside `[<...>]`, for example
`[<return: BorrowedFrom("data")>]`. Keep `MethodImplOptions.NoInlining` on functions with
ownership contracts, including helpers in other assemblies.

For a queue of independent orders, `[OwnedElements]` promises that no two
entries share mutable objects. It lets a helper return a removed entry with
`[return: Owned]`. See the
[ownership attributes](../../reference/ownership.html) for the full set.

<a id="check-your-own-library"></a>

## Run the checks

The example uses the ownership attributes in the Zero SDK. To check
them separately, install DotNetProve with the .NET SDK. The commands
below use Bash and DotNetProve 0.1.11.

```bash
dotnet tool install --global DotNetProve --version 0.1.11
```

In the `Tickets` project directory, build the program and ask the SDK
where it found Zero's libraries. Pass those same files to the prover.

```bash
prover="$HOME/.dotnet/tools/dotnet-prove"
ref=$(dotnet build Tickets.csproj -c Release -t:Build \
    -v:q -getProperty:ZeroRefDir)
"$prover" bin/Release/zero03/Tickets.dll \
    --no-neighbours --corelib "$ref/System.Private.CoreLib.dll" \
    --ref "$ref/BflatLib.dll" --widths 32,64
```

<div class="fs-alt" data-format="bash"></div>

```bash
prover="$HOME/.dotnet/tools/dotnet-prove"
ref=$(dotnet build Tickets.fsproj -c Release -t:Build \
    -v:q -getProperty:ZeroRefDir)
"$prover" bin/Release/zero03/Tickets.dll \
    --no-neighbours --corelib "$ref/fsharp/System.Runtime.dll" \
    --ref "$ref/fsharp/System.Runtime.Extensions.dll" \
    --ref "$ref/fsharp/FSharp.Core.dll" --ref "$ref/BflatLib.dll" \
    --ref "$ref/FSharp.Printf.dll" --ref "$ref/FSharp.Control.dll" \
    --ref "$ref/Thoth.Json.dll" --widths 32,64
```

Look for `CountItems`, `Send` and `TakeOrders` at both 32 and 64 bits
(the F# names start with lowercase letters). Each helper has at least
one marked parameter, so DotNetProve checks it. The output loop has no
ownership marker and isn't checked. To check a caller with no marked
parameters, add `[CheckOwnership]` or `[<CheckOwnership>]`.

| Change in the till | Expected verdict |
|---|---|
| Check the program as printed | All three helpers are proved at both widths. |
| Add `first.Clear()` just after the first send | The helper that takes orders reports `possible use after move`. |
| Remove that line | All three helpers are proved again. |

A missing, skipped or timed-out check leaves the question open. A proof
assumes the stated ownership on entry. It doesn't establish the running
total, bounds, exception behavior or synchronization.

## In the zero-csharp repository

`sdk/test/run.sh temporary_docs` builds both programs and checks the
tickets and final total. To run the separate regression cases in
`scripts/prove/ownership`, use Python 3, the .NET 11 SDK and the .NET 10
runtime. The host CI job pins DotNetProve 0.1.8 for those cases.

```bash
dotnet tool install DotNetProve --version 0.1.8 --tool-path ./tools/ownership
DOTNET_PROVE="$PWD/tools/ownership/dotnet-prove" \
    python3 scripts/prove/ownership/check.py
```

The runner requires the expected verdict at both widths. For example,
`ClearAfterSend` must detect a write through a saved reference.
`LateCount` and `CountBeforeClosing` test explicit arena lifetimes with
the older prover. Its `NoEscape` checks predate support for temporary
scopes. Keep the [run-time arena checks](catch-arena-mistakes.html)
enabled when testing manual lifetimes.
