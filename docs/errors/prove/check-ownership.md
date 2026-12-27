---
title: Check ownership and borrowing
index: 4
---

# Check ownership and borrowing

One part of a program puts a list into a queue. Another part takes it out later and finds it empty, because the first
part went on using the list and cleared it. This mistake is easy to make in any .NET program, because both parts
hold a reference to the same list. No compiler error and no exception tells you about it.

In this guide you first make the mistake on purpose, in a small program. Then you add **ownership attributes** to
three functions. They say who may use a list after it was passed on. A tool called DotNetProve reads them and finds
the mistake without running the program.

<a id="run-the-till"></a>
<a id="spot-the-two-mistakes"></a>

## A program that works

The program is for a café. At the **till**, orders are taken and put into a queue. The **cook** takes them out of the
queue, prints each one, and counts the dishes. An order is a list of dish names.

In a [Zero project](../../get-started/install-with-dotnet.html) named `Tickets`, with SDK 0.27.0 or later, replace
`Program.cs` or `Program.fs` with this program. You can ignore the words in square brackets for now. They don't change
what the program does:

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

Run it with `dotnet run`:

```text
Ticket [Soup, Bread]
Ticket [Tea]
Dishes served: 3
```

<a id="where-did-the-soup-go"></a>

## Make the mistake

Suppose someone wants to use the list again for the next customer, and clears it after sending it. In `TakeOrders`
(`takeOrders` in F#), add one line after the first order was sent:

```csharp no-sample
Send(kitchen, first);
first.Clear();         // new
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="one line added to the program above"
send kitchen first
first.Clear()          // new
```

Run the program again:

```text
Ticket []
Ticket [Tea]
Dishes served: 1
```

There are still two tickets, but the first one is empty. `Enqueue` didn't copy the list. It put a reference into the
queue, so the till and the queue both refer to the same list. When the till clears it, the cook finds nothing in it:

```text
after Send                           after first.Clear()

first ---------+                     first ---------+
               +--> [Soup, Bread]                   +--> []
queue ---------+                     queue ---------+
```

<a id="give-the-next-customer-a-fresh-list"></a>

The fix is simple: **remove the line again.** The next customer gets a new list anyway, `second`. But the program did
build and run without any complaint. How can we make sure that nobody adds such a line in a year?

<a id="make-the-rule-checkable"></a>

## Say who may use the list

When you pass an object to a method, one of two things is meant. Either the method only uses the object for a moment
and you go on using it. Or the method keeps the object, and you should leave it alone from then on. C# and F# have no
way to say which. The ownership attributes do:

| Attribute on a parameter | What the method may do | What the caller may do afterwards |
|---|---|---|
| `[Borrowed]` | read the object during the call | everything, as before |
| `[BorrowedMut]` | read and change it during the call, while nobody else uses it | everything, as before |
| `[Owned]` | keep it | nothing. The object now belongs to someone else. |

To "own" an object means to be the only one who may use it, and to decide what happens to it. When you pass it to an
`[Owned]` parameter, you give that right away. This is called a **move**. Nothing is copied, and the object stays where
it is in memory. Only the right to use it changes hands.

Now look at the program again:

- `CountItems` only reads the list, so its parameter is `[Borrowed]`. The caller prints the same list afterwards.
- `Send` changes the queue, so `kitchen` is `[BorrowedMut]`. The caller can send another order with it.
- `Send` puts the order into the queue, where it stays. So `order` is `[Owned]`, and the caller must not touch the list
  again. `first.Clear()` breaks that rule.

It makes no difference which variable you use. If you write `var onScreen = first;` before the call, and clear
`onScreen` after it, you still use the list that you gave away. The tool notices that too.

<div class="lang-text" data-lang="fsharp">

The F# functions also have `[<MethodImpl(MethodImplOptions.NoInlining)>]`. Without it, the F# compiler may copy the
body of a small function to the place where it is called. The call would be gone, and the attributes with it, so there
would be nothing to check.

</div>

<a id="run-the-checks"></a>
<a id="check-your-own-library"></a>

## Check it with DotNetProve

The attributes alone do nothing. The normal build doesn't check them. [DotNetProve](../../reference/glossary.html#dotnetprove)
does. It is a separate tool that reads the built program and tries to prove that every method keeps to its attributes.
Install it once:

```bash
dotnet tool install --global DotNetProve --version 0.1.11
```

Then run these commands in the folder of the project. The first ones build the program and ask the SDK where Zero's
libraries are, because DotNetProve needs to read them too. (The commands are for Bash, on Linux, macOS or WSL.)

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

`--widths 32,64` checks the program for 32-bit and for 64-bit machines. With the line `first.Clear()` in the program,
you get this (in F#, the names begin with a small letter, and the numbers can differ):

```text
ok   CountItems (nint 32): proved [76 ms]
ok   CountItems (nint 64): proved [76 ms]
ok   Send (nint 32): proved [76 ms]
ok   Send (nint 64): proved [76 ms]
FAIL TakeOrders (nint 32): [Ownership] possible use after move at Program::TakeOrders IL_0023 [5 ms]
FAIL TakeOrders (nint 64): [Ownership] possible use after move at Program::TakeOrders IL_0023 [5 ms]
```

**Possible use after move** means that `TakeOrders` uses the list after giving it away. Remove the line and run the
commands again:

```text
ok   CountItems (nint 32): proved [69 ms]
ok   CountItems (nint 64): proved [69 ms]
ok   Send (nint 32): proved [69 ms]
ok   Send (nint 64): proved [69 ms]
ok   TakeOrders (nint 32): proved [2 ms]
ok   TakeOrders (nint 64): proved [2 ms]
```

If one check fails, the command ends with exit code 1, so you can use it in a build script.

### What is checked, and what isn't

- **Only methods with an ownership attribute** on a parameter or on the result are checked. `Main` has none, so nothing
  is said about its loop. To check such a method, put `[CheckOwnership]` on it.
- **Each method is checked on its own.** For `Send`, the tool assumes that the caller really owned the list. That is
  checked where `Send` is called, if that method is checked too.
- **Only ownership is checked.** The proof doesn't say that the total is right, that no index is out of range, or that two
  threads don't use the list at once.
- **A method that is missing, skipped or timed out isn't proved.** Look for its name in the output.

<a id="choose-the-contract"></a>
<a id="hand-a-buffer-to-a-queue"></a>
<a id="find-a-use-after-a-move"></a>

## All the attributes

| What the method does | Attribute |
|---|---|
| Takes an object and keeps it | `[Owned]` on the parameter |
| Returns an object that then belongs to the caller | `[return: Owned]` on the method |
| Only reads an object | `[Borrowed]` on the parameter. Changing the object is reported. |
| Changes an object, but doesn't keep it | `[BorrowedMut]` on the parameter |
| Returns a view of a part of its input, such as a span | `[return: BorrowedFrom(nameof(data))]`, or `[return: BorrowedMutFrom(nameof(data))]` if the caller may write through it. Name every parameter that the view may come from. |
| Has no such parameter, but should be checked | `[CheckOwnership]` on the method |
| Holds objects in a queue or stack that share nothing with each other | `[OwnedElements]` on the queue. A method may then take an object out and return it with `[return: Owned]`. |
| Makes objects that must not leave it | `[NoEscape]` on the method. This checks how long objects live, and not who uses them. |

In F#, write the same names in `[<...>]`, for example `[<return: BorrowedFrom("data")>]`, and keep
`MethodImplOptions.NoInlining` on each function that has them, in other libraries as well. The
[ownership reference](../../reference/library/ownership.html) describes each attribute.

<a id="when-can-we-free-the-orders"></a>
<a id="follow-one-buffer-through-a-scope"></a>
<a id="keep-the-count-for-the-evening-report"></a>
<a id="keep-the-storage-alive"></a>
<a id="what-if-the-cook-still-needs-the-whole-order"></a>

## How long must the list stay in memory?

Ownership says who may use a list. It doesn't say when the memory of the list is freed. In a native Zero program,
nothing frees the lists of this program before it ends. For a program that runs once, that is fine.

If the café's program runs all week, you want to free them. Then ask when each list is used for the last time. It isn't
when the till sends the order, because the cook hasn't read it yet:

```text
till                 cook                          afterwards
send soup, bread --> print and count, last use --> only the number 2 is needed
send tea ----------> print and count, last use --> only the number 1 is needed
```

What to do depends on how long the order waits:

- **The cook handles each order at once.** Put the whole work for one order into a
  [temporary scope](../../memory/temporary/temporary-scopes.html#count-one-order), and let only the count leave it. The SDK checks during the
  build that the list doesn't leave.
- **Orders wait in the queue, as here.** The list has to stay until the cook is done, so a scope around `Send` would free
  it too early. Put the queue and all its orders into an [arena for the whole shift](../../memory/arenas/run-dotnet-code-in-an-arena.html),
  a block of memory that you free when the queue is empty.
- **One order has to wait longer than the others,** for example until the next day. Copy it with
  [`CopyOut`](../../memory/arenas/run-dotnet-code-in-an-arena.html#keep-a-result-with-copyout) to memory that lives longer. It isn't enough to
  put it into another queue, because that copies only the reference.

## See also

- [Pass structs by reference](../../memory/collections/pass-structs-by-ref.html): the same question for structs, which are copied when you pass
  them.
- [State and prove contracts](prove-with-contracts.html): other things that DotNetProve can prove.
- [Catch arena mistakes](../../memory/checks/catch-arena-mistakes.html): checks for freed memory while the program runs.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

`sdk/test/run.sh temporary_docs` builds both programs and checks the tickets and the final total. To run the separate
regression cases in `scripts/prove/ownership`, use Python 3, the .NET 11 SDK and the .NET 10 runtime. The host CI job
pins DotNetProve 0.1.8 for those cases.

```bash
dotnet tool install DotNetProve --version 0.1.8 --tool-path ./tools/ownership
DOTNET_PROVE="$PWD/tools/ownership/dotnet-prove" \
    python3 scripts/prove/ownership/check.py
```

The runner requires the expected verdict at both widths. For example, `ClearAfterSend` must detect a write through a
saved reference. `LateCount` and `CountBeforeClosing` test explicit arena lifetimes with the older prover. Its
`NoEscape` checks predate support for temporary scopes. Keep the [run-time arena checks](../../memory/checks/catch-arena-mistakes.html)
enabled when testing manual lifetimes.
