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
as above. If all 1,000 lists share one scope, their storage stays live
until the entire loop finishes.

```text
One scope per order    [make list, count, close] [make list, count, close]
One scope              [make list, count,        make list, count, ... close]
```

You don't need a scope for the menu you load once and keep for the whole
day. If the kitchen needs an order after the till has counted it, the
scope above ends too soon. Keep that order in longer-lived storage or
finish using it before closing the scope. Putting its reference in a
queue doesn't copy the dishes.

## Loop over one temporary array

**This needs a newer build than SDK 0.27.0.**

Count the distinct digits in an array. For `[1, 2, 1, 0]` the result
is `3`. An input outside the range 0 through 9 ends the scan with `-1`.
Open one scope around the loop because every iteration needs the same
array of flags. Only the count or error code leaves the scope.

<!-- sample: sdk/test/fixtures/cstemporary/Program.cs temporary-loop -->
```csharp
static int CountDigits(int[] digits)
{
    using var scope = Temporary.Open();
    var seen = new bool[10];
    int count = 0;
    for (int i = 0; i < digits.Length; i++)
    {
        int digit = digits[i];
        if (digit < 0 || digit > 9) return -1;
        if (seen[digit]) continue;
        seen[digit] = true;
        count++;
    }
    return count;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fstemporary/Program.fs temporary-loop -->
```fsharp no-check reason="Built and run by sdk/test/run.sh temporary"
let countDigits (digits: int[]) =
    use scope = Temporary.Open()
    let seen: bool[] = Array.zeroCreate 10
    let mutable count = 0
    let mutable i = 0
    while i < digits.Length && count >= 0 do
        let digit = digits.[i]
        if digit < 0 || digit > 9 then count <- -1
        elif not seen.[digit] then
            seen.[digit] <- true
            count <- count + 1
        i <- i + 1
    count
```

The scope closes even on an early return. If you allocate a new array on every
iteration instead, opening the scope outside the loop keeps **all** of
those arrays until the loop ends. Put the scope inside the loop when
each iteration can release its own work.

## Reuse an arena you own

**This needs a newer build than SDK 0.27.0.**

If a worker already has an arena, pass it to `Temporary.Open(arena)`.
The native SDK checks the same lifetime rules as `Temporary.Open()`.

Suppose each packet needs a table of the byte values it contains.
For the bytes `0, 255, 0, 42`, the count is three. The next packet
needs a fresh table, but the worker can reuse the same arena.

<!-- sample: sdk/test/fixtures/temporarydocs/ArenaRound.cs round -->
```csharp
static int CountDistinct(Arena arena, byte[] input)
{
    using var round = Temporary.Open(arena);
    var seen = new bool[256];
    int count = 0;
    foreach (byte value in input)
    {
        if (seen[value]) continue;
        seen[value] = true;
        count++;
    }
    return count;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/ArenaRound.fs round -->
```fsharp no-check reason="The temporary_arena SDK test runs the C# and F# workers"
let countDistinct (arena: Arena) (input: byte[]) =
    use round = Temporary.Open(arena)
    let seen: bool[] = Array.zeroCreate 256
    let mutable count = 0
    for value in input do
        let index = int value
        if not seen.[index] then
            seen.[index] <- true
            count <- count + 1
    count
```

Opening the scope saves the arena's position. Closing it restores that
position and the previous allocator. The caller still owns the arena.

```text
Before the call    [worker data]|
During the call    [worker data]|[seen table]
After the call     [worker data]|                 count = 3
```

Give each active worker its own arena. Call the helper **inside** the
task or fiber. Close the round before yielding, awaiting, or starting
another worker. While the round is open, leave older collections in
that arena unchanged and let the scope handle reclamation. The owner
can [destroy the arena](../../concepts/glossary.html#reset-and-destroy)
when the worker finishes.

When a native `Catch.Run` catches a failure outside the round, Zero
preserves the exception before reclaiming the round. If the caller was
already allocating in that same arena, the exception copy goes on the
heap so that rewinding the arena leaves it valid.

Use the parameterless overload when Zero should supply the storage.
For operations the SDK cannot verify, [`OpenObjectScope()`](run-dotnet-code-in-an-arena.html)
lets you manage the lifetime yourself. On .NET the GC owns the objects
in both forms of `Temporary.Open`.

## Count the digits of a large number

**This needs a newer build than SDK 0.27.0.**

The factorial of 100 has 158 decimal digits. To count them, multiply the
integers from 2 through 100 and measure the length of the decimal string.
Only the count needs to survive the call.

<!-- sample: sdk/test/fixtures/temporarydocs/ArenaRound.cs factorial -->
```csharp
static int FactorialDigits(Arena arena, int n)
{
    using var round = Temporary.Open(arena);
    BigInteger product = BigInteger.One;
    for (int i = 2; i <= n; i++)
        product *= i;
    return product.ToString().Length;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/ArenaRound.fs factorial -->
```fsharp no-check reason="The temporary_arena SDK test runs both factorial examples"
let factorialDigits (arena: Arena) (n: int) =
    use round = Temporary.Open(arena)
    let mutable product = 1I
    for i = 2 to n do
        product <- product * bigint i
    product.ToString().Length
```

In C#, import `System.Numerics` for `BigInteger`. F# calls the same type
`bigint`. Although it is a value type, copying it can share its digit array.
Returning `product` or saving it in an older array would leave a reference
to reclaimed storage. The native SDK rejects either with `ZERO035`.

The scope surrounds the whole multiplication loop because each step needs
the preceding product. Its intermediate arrays and the final string are
reclaimed together. If you have no arena to reuse, `Temporary.Open()`
works here too.

You can also use comparisons, powers, shifts, decimal string parsing
with the default provider, and parameterless `ToString()` and
`ToByteArray()`. Keep the resulting strings and byte arrays in the scope.
A custom format provider can run user code, so the checker rejects
parsing with one. It also rejects calls with output parameters such as
`TryParse` and `DivRem`.

## Build a query and keep its length

**This needs a newer build than SDK 0.27.0.**

Suppose a request needs a count in its query string. Build the dictionary,
the query and the URI inside the scope. The path and query `/a?n=2` have
six characters. The caller can use that length after the scope closes.

<!-- sample: sdk/test/fixtures/cstemporary/Program.cs temporary-builders -->
```csharp
static int RequestLength()
{
    using var scope = Temporary.Open();
    var counts = new Dictionary<string, int>();
    counts.Add("n", 1);
    counts["n"]++;
    if (!counts.TryGetValue("n", out int n)) return -1;
    var text = new StringBuilder().Append("n=").Append(n);
    var url = new UriBuilder("https", "example.org");
    url.Path = "/a";
    url.Query = text.ToString();
    return url.Uri.PathAndQuery.Length;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fstemporary/Program.fs temporary-builders -->
```fsharp no-check reason="Built and run by sdk/test/run.sh temporary"
let requestLength () =
    use scope = Temporary.Open()
    let counts = Dictionary<string, int>()
    counts.Add("n", 1)
    counts.["n"] <- counts.["n"] + 1
    let mutable n = 0
    if not (counts.TryGetValue("n", &n)) then -1
    else
        let text = StringBuilder().Append("n=").Append(n)
        let url = UriBuilder("https", "example.org")
        url.Path <- "/a"
        url.Query <- text.ToString()
        url.Uri.PathAndQuery.Length
```

The synchronous checker recognizes these operations on objects made in
the scope.

- Use a `Dictionary` with string or primitive numeric, character or Boolean
  keys and the default comparer. You can add, update, look up and remove
  entries. For `TryGetValue`, pass a local as the output. Treat a reference
  read from the dictionary as temporary, even if you think it came from
  outside the scope.
- For a local `Dictionary<string, int>`, get an alternate lookup with
  `GetAlternateLookup<ReadOnlySpan<char>>()`. Pass it and a slice of a
  string to `CollectionsMarshal.GetValueRefOrAddDefault` to update a count
  in place. With `GetValueRefOrNullRef`, check `Unsafe.IsNullRef` before
  using the result. Finish the update before another call and before
  leaving the scope. The checker rejects a saved ref across a call that
  might move the entries, even through another name for the dictionary.
- Chain `StringBuilder` calls with strings, characters and primitive values.
  The object overload of `Append` can run user code through `ToString()`,
  so the checker rejects it.
- Set `UriBuilder` properties and read `Uri` inside the scope. Reading
  `Uri` can cache a new object on the builder. Use a builder created in
  the scope for this step.

The checker rejects a mutation if the receiver might belong to the
caller. For example, putting an older builder in a new dictionary and
reading it back does not make the builder safe to grow in this scope.

## Use a lambda before closing the scope

**This needs a newer build than SDK 0.27.0.**

The C# helper `SumPair` calls its callback twice and returns `16`. The
callback captures `cells`, so keeping it after disposal would also keep
a reference to the freed array. In the F# example the predicate captures
a threshold. `countAbove 4` returns `3` because the readings above four
are 6, 8 and 10.

<!-- sample: sdk/test/fixtures/cstemporary/Program.cs temporary-callback -->
```csharp
static int SumPair(Func<int, int> read) => read(0) + read(1);

static int ReadPair()
{
    using (Temporary.Open())
    {
        var cells = new int[2];
        cells[0] = 7;
        cells[1] = 9;
        return SumPair(i => cells[i]);
    }
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fstemporary/Program.fs temporary-callback -->
```fsharp no-check reason="Built and run by sdk/test/run.sh temporary"
let countAbove (limit: int) =
    use scope = Temporary.Open()
    let readings = Array.init 6 (fun i -> i * 2)
    let high = readings |> Array.filter (fun x -> x > limit)
    high.Length
```

In C#, use an explicit `using` block for this pattern. With a `using var`
declaration, C# can create the object holding the captures before
`Temporary.Open()`. Capturing a method parameter alongside the array can
also put both values in an older object. Assigning the temporary array to
that object can trigger `ZERO035`.

The synchronous checker follows local `Func` and `Action` delegates
and single-argument F# functions. It checks the function body even
when F# keeps it as a separate object. Supported array calls include
`Array.init`, `map`, `filter`, `where`, `iter`, `exists` and `forall`.
A callback can return an array to be used inside the scope. Storing
it in an older array, or saving one of its temporary elements outside
the scope, fails the lifetime check.

If the target comes from an unknown caller or a branch can choose
different functions, the checker reports `ZERO036`. Saving a new delegate
in a static field can trigger `ZERO035`, including when the compiler
caches a noncapturing lambda. Keep callbacks local to the round.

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

In a synchronous scope you can construct a `System.Uri` and return its
`Port`. Use strings such as `uri.Host` or the result of `GetComponents`
inside the scope. Even an older URI can produce a new string when you
read a property.

The checker also follows simple class constructors in the same assembly.
A new object can keep the URI in a field for the rest of the round.
If the constructor saves `this` in a static field, the object could
outlive the round. The same risk applies if it writes the URI into an
older object, even when it reaches that object through its own field.

| Build error | What happened | What to change |
|---|---|---|
| `ZERO035` | A reference could outlive its scope. For example, a helper saved the list in a static field. | Keep the list local and save its count. |
| `ZERO036` | The SDK couldn't verify an operation. For example, printing an object can call its own `ToString()`. | Pass a supported value such as a string or integer directly. Move unsupported calls outside the scope. |

The synchronous checker follows both sides of a branch and checks
loop iterations until the possible lifetimes stop changing. For example,
if a variable starts with an older array and receives a temporary array
at the end of the loop, saving it to a static field on the next iteration
can trigger `ZERO035`. The checker considers both paths even if the inputs
you normally use take only one of them.

`ZERO036` means the lifetime is unresolved. Nested exception handlers and
calls with unknown effects can still cause it. A manual arena makes you
responsible for checking every use, including on the first call when
a helper may populate a cache. [Check for stale references](catch-arena-mistakes.html).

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
