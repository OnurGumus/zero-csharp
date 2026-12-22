---
title: Reclaim temporary objects in a loop
index: 1
---

# Reclaim temporary objects in a loop

A café's till has already printed each ticket. At closing time you need
one number, the total dishes sold. The first program uses the same
two-dish order 1,000 times to measure what stays on the heap. For a
till where the cook still needs each ticket, [run the queue example](check-ownership.html#run-the-till).

On .NET the garbage collector eventually finds the unused lists. In a
native Zero program, a list created on the ordinary heap stays allocated
until exit. A **temporary scope** gives new objects a shorter lifetime.
You say where one piece of work ends. Zero reclaims its objects together,
and the native SDK checks that you don't keep using them.

| What do you need? | Start here |
|---|---|
| A number computed from a list | [Open a scope for one order](#count-one-order) |
| Text to print once | [Split and print a row](../../concepts/strings.html#print-an-order-before-the-scope-closes) |
| A string to use later | [Keep a receipt](#keep-a-receipt) |
| Help with a build error | [Follow a reference that escapes](#try-a-mistake) |
| A list that survives an `await` | [Run a temporary async handler](temporary-async.html) |

## Count one order

Use a [Zero project](../../get-started/install-with-dotnet.html) with
Zero SDK 0.27.0 or later. Zero provides `Temporary`. You write the
function that counts one order and the loop that calls it.
Replace `Program.cs` or `Program.fs` with this complete program
and run `dotnet run`.

<!-- sample: sdk/test/fixtures/temporarydocs/Orders.cs file -->
```csharp
using System;
using System.Collections.Generic;

static int CountDishes()
{
    using var scope = Temporary.Open();
    var order = new List<string> { "Soup", "Bread" };
    return order.Count;
}

int total = 0;
for (int i = 0; i < 1000; i++)
    total += CountDishes();

Console.WriteLine(total);
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/Orders.fs file -->
```fsharp no-check reason="The temporary_docs SDK test builds and runs both programs"
open System

let countDishes () =
    use scope = Temporary.Open()
    let order = ResizeArray<string>()
    order.Add("Soup")
    order.Add("Bread")
    order.Count

let mutable total = 0
for i in 1 .. 1000 do
    total <- total + countDishes ()

Console.WriteLine(total)
```

It prints **2000**. Each call makes the same two-dish order so you can
check the total by hand.

1. `Temporary.Open()` starts a scope. From here, ordinary allocations
   such as the list and its backing array use temporary storage.
2. Read `order.Count` while the list is still valid. The result is the
   integer `2`. It has no reference back to the list.
3. On return, `using` in C# or `use` in F# closes the scope. Zero can
   reuse that storage for the next order.
4. The caller adds the integer to `total`. That variable lives outside
   the function and survives every call.

**Why don't we pass `scope` to the list?** Opening the scope changes
where Zero puts new objects on the current thread or fiber. Even the
array that the list creates internally uses that storage. The variable
`scope` gives `using` or `use` something to dispose when the function
returns. Disposal restores the caller's allocation settings. Objects
you created before opening the scope stay where they were.

```text
Call      While the scope is open     After the function returns
   1      [Soup, Bread] -> 2          list gone     total =    2
   2      [Soup, Bread] -> 2          list gone     total =    4
 ...                                  ...
1000      [Soup, Bread] -> 2          list gone     total = 2000
```

## See what changed

Run the program once with the scope. Delete just the line containing
`Temporary.Open()` and run it again. Use this command both times.

```bash
dotnet run -c Release -p:ZeroAllocationReport=true
```

Both runs print `2000`. Now compare the `never freed` lines in the
[allocation report](find-heap-allocations.html).
Here are the ordinary heap bytes still allocated at exit in one run on
macOS arm64 with a local 0.27.0 SDK build.

| 1,000 orders | C# | F# |
|---|---:|---:|
| With `Temporary.Open()` | 24 bytes | 0 bytes |
| Without it | 112,024 bytes | 112,000 bytes |

In both languages the difference is 1,000 lists and 1,000 backing arrays.
The 24 bytes in C# came from startup arguments. Exact sizes vary. Look
for allocations that grow with the number of orders. The scoped version
still allocates the lists, but their storage is reusable after each call.
Put the line back before continuing.

## Where should I open it?

Open it **inside** the loop body or in a helper called once per iteration,
as above. The second line below illustrates what would stay live if
all 1,000 lists shared one scope. The native SDK can reject a loop
inside `Temporary.Open()` with `ZERO036` because it cannot verify the
jump back to the start of the loop. An `if` inside the scope is fine in
builds newer than SDK 0.27.0.

```text
One scope per order    [make list, count, close] [make list, count, close]
One scope (conceptual) [make list, count,        make list, count, ... close]
```

You don't need a scope for the menu you load once and keep for the whole
day. If the kitchen needs an order after the till has counted it, the
scope above ends too soon. Keep that order in longer-lived storage or
finish using it before closing the scope. Putting its reference in a
queue doesn't copy the dishes.

## Decide what can leave

| What you want to keep | How to get it |
|---|---|
| A count, length or other number | Return the number, as above. |
| A string you built inside | Use the string overload of `Temporary.Run` in C# or `temporary { return text }` in F#. These copy a temporary string into the caller's storage. |
| A flat array of supported primitive values in C# | Use the array overload of `Temporary.Run` with a supported callback. |
| A list you still need | Create it outside this short scope. Keep its elements alive for as long as the list needs them. |

`Temporary.Open()` **never copies on return**. A copy made by one of
the other APIs has the caller's lifetime. If you copy a string to the
ordinary heap on every iteration, those copies still accumulate.
See the [Temporary API](../../reference/temporary.html) for the overloads.

## Keep a receipt

The customer wants a receipt they can read after the calculation ends.
Build a line, add the quantity, and keep only the finished text. Replace
the program above with this one and run `dotnet run` again.

<!-- sample: sdk/test/fixtures/temporarydocs/Receipt.cs file -->
```csharp
using System;

static class Program
{
    static readonly string Dish = "Soup";

    static void Main()
    {
        string receipt = Temporary.Run(static () =>
        {
            string line = "Dish: " + Dish;
            return line + " x 2";
        });

        Console.WriteLine(receipt);
    }
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/Receipt.fs file -->
```fsharp no-check reason="The temporary_docs SDK test builds and runs both programs"
open System

let makeReceipt (dish: string) =
    temporary {
        let line = "Dish: " + dish
        return line + " x 2"
    }

let receipt = makeReceipt "Soup"
Console.WriteLine(receipt)
```

It prints `Dish: Soup x 2`. The first string, `Dish: Soup`, is
temporary. Zero copies the final string to the caller before closing
the scope. That's why printing `receipt` afterwards is safe.

```text
Inside the scope                     In the caller
"Dish: Soup" -> "Dish: Soup x 2" --> "Dish: Soup x 2"
close, reclaim both strings          print the copy
```

<div class="lang-text" data-lang="csharp">

`Temporary.Run` opens and closes the scope around the function you
pass it. Returning a string selects the overload that copies out the
result. The `static` lambda uses a field so it captures no local variables.

</div>

<a id="f-with-optimization-off"></a>

<div class="lang-text" data-lang="fsharp">

The F# `temporary { ... }` expression copies a returned string. It also
accepts `unit` and supported primitive results. With optimization off,
the compiler may create a function object before the scope opens. The
SDK rejects that with `ZERO036`. Use the first example's `use` form
in either mode and build any string you need to keep in the caller.

</div>

## Try a mistake

Go back to the first program. Replace the last line of the counting
function with `return order;` in C# or `order` in F#. In C# also
change the function's return type to `List<string>`. In the loop,
read `.Count` on the result before adding it to the total.

The ordinary types line up, but the list would be gone before the
caller reads it. Both native builds report `ZERO035` with the message
`'order' may be used after disposal`. Move the `.Count` read back
inside the function and return the integer again.

## Process text inside a scope

The native SDK gained these synchronous checks after 0.27.0.
[Print an order](../../concepts/strings.html#print-an-order-before-the-scope-closes)
shows the complete program in both languages.

- Use `Trim()` for whitespace or `Trim(' ', '\t')` for just spaces and tabs.
  `TrimStart` and `TrimEnd` work the same way. For a set of characters
  chosen at run time, pass a `char[]` prepared before the scope.
- Change case with parameterless `ToUpper`, `ToLower` or their invariant
  forms.
- Use `Substring` with a start index and optional length. `Replace`
  accepts a pair of characters or strings, including the string overload
  with a `StringComparison`.
- Split on a character or string and read each field by index. The
  checker treats the array and its fields as temporary. Even when a
  method returns the original string unchanged, keep the result in
  the scope.
- Pass strings, characters, Booleans and numbers directly to
  `Console.Write` or `Console.WriteLine`. Decimal literals work too,
  including `1.5m` in C# and `1.5M` in F#.
- In C#, `Console.WriteLine($"Fruit: {name}")` writes the parts directly.
  You can include built-in numbers with formats such as `{price:F2}`.
  In F#, use direct console calls as in the label example.

The checker rejects object overloads, composite formatting such as
`Console.WriteLine("{0}", values)` with an `object[]`, and interpolation
that invokes a custom formatter. These calls can run user code that
keeps a reference after the scope closes.

## When the SDK refuses a scope

The native SDK checks the compiled code during the build. Start with
the smallest part of the work that produces the value you need.

| Work | Where to put it |
|---|---|
| Build a local list, add existing items and read its count | Inside `Temporary.Open()`, as in the first program. |
| Join strings and measure the result | [Build the label inside the scope](../../concepts/strings.html#use-a-string-for-one-iteration). Print the result afterwards. |
| Clean up a row and print it | [Transform and print the text inside the scope](#process-text-inside-a-scope). |
| Read a file or list a directory | [Reuse a buffer or choose storage for the results](../system/read-and-write-files.html#where-the-strings-and-arrays-live). The checker can't follow the whole-file or directory calls. |
| Call an API with an `Arena` argument | Supply an arena that lives as long as its results. `Temporary.Open()` doesn't return an `Arena`. |
| Wait for work to finish | Close the synchronous scope before the wait or use a [temporary async handler](temporary-async.html) for supported work. |

| Build error | What happened | What to change |
|---|---|---|
| `ZERO035` | A reference could outlive its scope. For example, a helper saved the list in a static field. | Keep the list local and save its count. |
| `ZERO036` | The SDK couldn't verify an operation. For example, printing an object can call its own `ToString()`. | Pass a supported value such as a string or integer directly. Move unsupported calls outside the scope. |

A smaller scope only reclaims the work inside it. [Measure the whole loop](test-memory-usage.html)
after you move anything out. In [Your first port](../../from-dotnet/first-port.html#step-2-free-each-round),
the word count runs once and only the personalized copy is temporary.
For control over capacity or several lifetimes, see
[explicit storage](run-dotnet-code-in-an-arena.html).

## Which build runs which check?

- **Native Zero SDK** checks these scopes automatically. The separate
  [ownership checks](check-ownership.html) cover who may use an object.
- **.NET target** uses the GC. Opening and closing a scope has no effect
  on object allocation. Run the native build to check the lifetime.
- **Direct bflat builds** bypass the SDK check and require
  [manual safety guarantees](../../concepts/safety-rules.html).

## What if a task or fiber needs the data?

Finish a synchronous scope on the thread or fiber that opened it.
If the wait can happen first, wait and then call the counting helper.
If a worker needs a count, close the scope and pass it the number.
The SDK refuses `Task.Run` and `Fiber.Spawn` inside the scope with
`ZERO036`. Closing it doesn't wait for work you started.

## Keep an order across a wait

If you need the same list on both sides of an `await`, use the
experimental [temporary async handler](temporary-async.html).
You write the function that counts one order, called `CountAsync` in
the C# example. Zero supplies the handler that calls it and keeps the
list alive until the function finishes.

<a id="wait-for-a-timer"></a>
<a id="wait-for-every-child"></a>
<a id="await-requests-in-an-f-loop"></a>
<a id="measure-reuse-after-warm-up"></a>

The follow-up guide also shows how to [wait for a timer](temporary-async.html#wait-for-a-timer),
[save an order and print the ticket](temporary-async.html#save-an-order-and-print-the-ticket),
[read a buffered HTTP response](temporary-async.html#read-a-buffered-http-response),
[wait for child tasks](temporary-async.html#wait-for-every-child),
[check the caller's loop](temporary-async.html#what-happens-in-the-callers-loop)
and [measure reuse](temporary-async.html#measure-reuse-after-warm-up).
