---
title: Reclaim temporary objects in a loop
index: 1
---

# Reclaim temporary objects in a loop

Your program makes a list or a few strings, reads one number from them, and doesn't need them again.
Then it does the same for the next order, and the next. On .NET, the garbage collector removes the old
lists. A native Zero program has no garbage collector, so every list stays in memory until the program
ends, and a long loop uses more and more memory.

A **temporary scope** solves this. It is a part of your program that you mark as temporary: when that part
ends, the memory of all objects made in it can be used again. The SDK checks during the build that
nothing uses those objects later.

This page shows how to put a scope in a loop, what code the build accepts inside it, how to get a string
out of it, and how to fix the two errors you may meet. It needs SDK 0.27.0 or later.

## Count one order

A café wants to know how many dishes it sold. This program makes a list for each order, counts the dishes
in it, and adds the count to a total. To keep it short, all 1,000 orders are the same two dishes. Put it
in `Program.cs` or `Program.fs` of a [Zero SDK project](../../get-started/install-with-dotnet.html) and
run `dotnet run`:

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

```text
2000
```

Only one line is special:

- **`Temporary.Open()`** opens the scope. From here on, every new object goes into memory that belongs to
  the scope. That includes objects you don't see, such as the array that a list makes for its items. You
  don't pass `scope` to the list, because the scope changes where *all* new objects go.
- **`using var`** in C#, or **`use`** in F#, closes the scope when the function returns. The list is gone
  then, and the next call uses the same memory again.

The function returns `order.Count`, which is a plain number. The caller gets its own copy of the number,
so it doesn't matter that the list is gone:

```text
 call    while the scope is open      after the function returns
    1    [Soup, Bread] -> 2           list gone     total =    2
    2    [Soup, Bread] -> 2           list gone     total =    4
  ...    ...
 1000    [Soup, Bread] -> 2           list gone     total = 2000
```

Objects that you made before the scope opened are not affected. They stay where they were.

<a id="where-should-i-open-it"></a>

### Open the scope inside the loop

Each round of the loop needs a scope of its own. Here the loop calls a function that opens one. You can
also open it directly in the body of the loop, because it then closes at the end of every round:

```csharp no-sample
foreach (string name in names)
{
    using var scope = Temporary.Open();
    string label = name + "!";
    total += label.Length;
}   // the scope closes here, in every round
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a fragment, built and run by hand with SDK 0.27.0"
for name in names do
    let length =
        use scope = Temporary.Open()
        let label = name + "!"
        label.Length   // the scope closes after this line, in every round
    total <- total + length
```

This works for a loop over an array, a range of numbers or an F# list. **If you loop over a `List` with
`foreach`** (in F#, over a `ResizeArray` with `for`), you need SDK 0.29.0 or later. Earlier versions refuse a scope
directly in such a loop, because the compiler adds a hidden `try` to it. There, call a function that opens the
scope, as in the first program.

If you open one scope *around* the loop, all 1,000 lists stay in memory until the loop is over, which is
the problem you wanted to solve. SDK 0.27.0 refuses it in any case
([What the build accepts](#when-the-sdk-refuses-a-scope)).

Something you load once and use all day, such as the menu, needs no scope.

<a id="see-what-changed"></a>

## See the difference in memory

The build can add a report that says how much memory was never given back. Run the program with it:

```bash
dotnet run -c Release -p:ZeroAllocationReport=true
```

Then delete the line with `Temporary.Open()` and run the same command again. Both runs print `2000`, but
the line `never freed` is different. This is from macOS on an Arm processor:

| 1,000 orders | C# | F# |
|---|---:|---:|
| With `Temporary.Open()` | 24 bytes | 0 bytes |
| Without it | 112,024 bytes | 112,000 bytes |

The 112,000 bytes are the 1,000 lists and their 1,000 arrays, and with more orders there would be more. The
24 bytes in C# are the program's startup arguments, and they stay 24 however long the loop is. The
exact sizes can be different on your machine. Put the line back before you go on.
[Find what fills the heap](../checks/find-memory-leaks.html#find-what-fills-the-heap) explains the rest of the report.

<a id="when-the-sdk-refuses-a-scope"></a>

## What the build accepts inside a scope

The build has to understand everything that happens while the scope is open. Only then can it promise that
no object is used after its memory is given back. SDK 0.27.0 understands only **simple code whose steps run
one after the other**. It refuses a loop, an `if` or a lambda inside the scope, even if your code is
correct. You will probably meet this in your first real function, so here is what it looks like.

A build newer than 0.27.0 accepts conditions, most loops, dictionaries and simple lambdas. [Use loops,
dictionaries and lambdas in a temporary scope](temporary-scopes-newer.html) shows them, and what is still
refused. The rest of this section is for 0.27.0.

Suppose the count should leave out the tea:

```csharp no-sample
static int CountFood(string[] order)
{
    using var scope = Temporary.Open();
    var food = new List<string>();
    foreach (string item in order)
        if (item != "Tea")
            food.Add(item);
    return food.Count;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="the build refuses it: ZERO036"
let countFood (order: string list) =
    use scope = Temporary.Open()
    let food = order |> List.filter (fun item -> item <> "Tea")
    food.Length
```

The build stops:

<div class="lang-text" data-lang="csharp">

```text
error ZERO036: Program.CountFood IL_0010: cannot verify temporary scope
through br.s. Move it outside the scope or use an explicit arena.
```

The message first names the method. The word after `through` is the first thing that the build couldn't
follow. `br.s` is a **jump** in the compiled program: the compiler turns every loop and every `if` into
jumps, and the names of most of them start with `b`. So a name such as `br.s`, `ble.s` or `brfalse.s` means
"there is a loop or a condition here". The line number at the start of the message leads you to it.

</div>

<div class="lang-text" data-lang="fsharp">

```text
error ZERO036: Program.countFood IL_000d: cannot verify temporary scope
through ListModule.Filter. Move it outside the scope or use an explicit
arena.
```

The message first names the function. The word after `through` is the first thing that the build couldn't
follow. Here that is `List.filter`. For a loop or an `if` you see a name such as `blt.s` or `brfalse.s`
instead. These are **jumps** in the compiled program: the compiler turns every loop and every `if` into
jumps, and the names of most of them start with `b`.

</div>

Moving the loop or the `if` into a function that you call from the scope doesn't help, because the build
follows the call and finds the same thing there. There are three ways to change the program. The last one is
what the message means by an "explicit arena".

### A loop: open the scope inside it

If every round of the loop is a piece of work of its own, put the scope into the loop, as in the first
program. For a loop over a `List` or a `ResizeArray`, call a function that opens the scope, unless you have SDK 0.29.0
or later. Outside the scope you can write any code you like.

### An `if`: take the number out first, then decide

Close the scope with a number, and use the `if` after that. This program looks for labels that are too long
for a printer with room for ten characters. The function with the scope returns only the length, and a
second function decides:

<!-- sample: sdk/test/fixtures/temporarydocs/Labels.cs file -->
```csharp
using System;

static int LabelLength(string fruit, string quantity)
{
    using var scope = Temporary.Open();
    string label = fruit + ", " + quantity;
    return label.Length;
}

static void CheckLabel(string fruit, string quantity)
{
    int width = LabelLength(fruit, quantity);
    if (width > 10)
        Console.WriteLine($"{fruit} needs {width} columns");
}

CheckLabel("apple", "3");
CheckLabel("pineapple", "12");
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/Labels.fs file -->
```fsharp no-check reason="The temporary_docs SDK test builds and runs both programs"
open System

let labelLength (fruit: string) (quantity: string) =
    use scope = Temporary.Open()
    let label = fruit + ", " + quantity
    label.Length

let checkLabel fruit quantity =
    let width = labelLength fruit quantity
    if width > 10 then
        printfn "%s needs %d columns" fruit width

checkLabel "apple" "3"
checkLabel "pineapple" "12"
```

```text
pineapple needs 13 columns
```

An `if` *before* the line that opens the scope is fine too.

<a id="use-an-object-scope-instead"></a>

### Everything else: use an object scope

`CountFood` needs its loop and its condition while the list exists. For such code, use an **object scope**.
It frees the objects in the same way, but the build doesn't check the code inside, so loops, conditions,
lambdas and all library calls are allowed. In return, *you* promise that nothing uses the objects later.
This is `CountFood` with an object scope, as a complete program:

```csharp no-sample
using System;
using System.Collections.Generic;

static class Program
{
    static int CountFood(Arena round, string[] order)
    {
        Arena.ObjectScope scope;
        // SAFETY: only a number leaves the block.
        unsafe { scope = round.OpenObjectScope(); }
        using (scope)
        {
            var food = new List<string>();
            foreach (string item in order)
                if (item != "Tea")
                    food.Add(item);
            return food.Count;
        }   // food is freed here
    }

    static void Main()
    {
        Arena round = Arena.Create(4096);
        string[] order = { "Soup", "Tea", "Bread" };
        int total = 0;
        for (int i = 0; i < 1000; i++)
            total += CountFood(round, order);
        Console.WriteLine(total);
    }
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
open System

[<Safety "only a number leaves the block">]
let countFood (round: Arena) (order: string list) =
    arena round {
        let food = order |> List.filter (fun item -> item <> "Tea")
        return food.Length
    }   // food is freed here

let round = Arena.Create(4096un)
let order = [ "Soup"; "Tea"; "Bread" ]
let mutable total = 0
for i in 1 .. 1000 do
    total <- total + countFood round order

Console.WriteLine(total)
```

```text
2000
```

`Arena.Create(4096)` makes an **arena**, a piece of memory that you fill and then empty in one step. A
temporary scope gets its memory by itself, but an object scope needs one from you. Make it once, before the
loop.

<div class="lang-text" data-lang="csharp">

`OpenObjectScope()` must be in an `unsafe` block. That is where you make your promise, and the `SAFETY`
comment says why it is true: here, because the function returns only a number.

**Be careful with lambdas, also in LINQ calls.** C# keeps some lambdas to use them again, and that breaks your
promise although you did nothing wrong. A lambda that uses nothing from outside, such as `x => x != "Tea"`, is made
the first time it runs, and C# stores it in a hidden static field. If that happens inside the scope, the lambda is
freed with everything else, and the next round uses freed memory. A Debug build stops with a message about a static
field. A Release build can crash without a message.

To avoid this, put such code into a method, and call that method once before you open the first scope. The lambda
then stays in memory for good, and the calls inside the scope use it again:

```csharp no-sample
static int WithoutTea(string[] order)
    => order.Where(x => x != "Tea").Count();

WithoutTea(order);   // once, before the first scope opens
```

A lambda that uses a local variable has a similar problem if the variable is declared outside the scope. [Fix objects
that outlive their scope](../arenas/fix-objects-that-outlive-a-scope.html) explains both.

</div>

<div class="lang-text" data-lang="fsharp">

`arena round { ... }` opens the object scope and closes it after the last line. The text in
`[<Safety "...">]` is your promise, and says why it is true: here, because the function returns only a
number. Most F# code uses lists, options and lambdas, so in F# you will often need `arena` and not a
temporary scope.

</div>

[Run ordinary .NET code in an arena](../arenas/run-dotnet-code-in-an-arena.html) explains object scopes from the
beginning.

### What works and what doesn't

This is what SDK 0.27.0 accepts inside a temporary scope:

- make a `List` or an array, add existing items, and read `Count` or `Length`;
- read an element of an array of numbers, `n = a[i]`, and write one, `a[i] = n`. In C#, `a[i]++` and `a[i] += n` are
  refused, so write `a[i] = a[i] + 1` or `a[i] = a[i] + n`;
- join strings with `+` and read their `Length`. One expression can have up to four parts. For more, join the
  first ones in a line of their own, and add the rest in the next line;
- calculate with `+`, `-`, `*` and `/`, and compare two numbers for equality;
- call your own static functions in the same project (in F#, functions in a module), if they follow the same
  rules. A method or a property of an object is refused.

A newer build also accepts [calls that change and print text](#process-text-inside-a-scope), and [loops,
dictionaries and lambdas](temporary-scopes-newer.html).

With 0.27.0 everything else is refused, also common things such as a `Dictionary`, an object of your own class, or a
number turned into text. [Fix errors ZERO035 and ZERO036](fix-temporary-scope-errors.html) has a table with
the names you see in the message, and what to write instead.

<a id="keep-a-receipt"></a>

## Return a string

`Temporary.Open()` never copies anything out for you. A number leaves the scope without help, but a string
made inside is gone when the scope closes. If you need the finished text, use the form that copies it to the
caller: `Temporary.Run` in C#, or `temporary { ... }` in F#. This program builds one line of a receipt:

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

```text
Dish: Soup x 2
```

Two strings are made here. The first one, `Dish: Soup`, is only a step on the way. The second one is the
result, so it is copied before the scope closes:

```text
 inside the scope                         outside
 "Dish: Soup"
 "Dish: Soup x 2"  ---- copy ---->        "Dish: Soup x 2"
 both are gone when the scope closes      printed by Console.WriteLine
```

The same rules hold inside. With SDK 0.27.0 that means no loops, no `if` and no lambdas.

<div class="lang-text" data-lang="csharp">

You give `Temporary.Run` a lambda with the work. Mark the lambda `static`, as here. Then it can't use local
variables of the method around it, which is why `Dish` is a static field. A lambda that does use local
variables also works, but C# makes a small object to hold them. It makes that object *before* the scope
opens, so one more stays in memory after every call.

`Temporary.Run` can also return a number, or an array of numbers, which it copies too.

</div>

<a id="f-with-optimization-off"></a>

<div class="lang-text" data-lang="fsharp">

`temporary { ... }` can also return a number or nothing. A loop inside it is already an error for the F#
compiler: `This control construct may only be used if the computation expression builder defines a 'For'
method`.

It needs an optimized build, which is the default. If you set `Optimize` to false, the compiler makes an
object for the code in the braces before the scope opens. The build then reports `ZERO036`, and says
`the F# temporary body was not inlined`. `use scope = Temporary.Open()` works with both settings, so use
that and return a number.

</div>

The copy lives where the caller's own objects live. Outside any other scope that is the heap, where it stays
until the program ends. If you copy out one string in every round of a long loop, memory grows again, only
more slowly. [Keep a string](../../guides/text/keep-a-string.html) shows how to store many strings and free them together.

<a id="decide-what-can-leave"></a>

### Return a list

A temporary scope can't return a list. If the kitchen still needs an order after you have counted it, make
that list without a scope. Putting it in a queue doesn't help, because a queue holds only a reference to the
list, and the list itself would be freed.

If the work makes many temporary objects and one list that you want to keep, use an
[object scope](../arenas/run-dotnet-code-in-an-arena.html#keep-a-result-with-copyout). It can copy a list with all its
items.

<a id="try-a-mistake"></a>

## See the check find a mistake

What happens if the function returns the list itself, and the caller counts? In the first program, change
the function to this (the loop then needs `CountDishes().Count`, or `(countDishes ()).Count` in F#):

```csharp no-sample
static List<string> CountDishes()
{
    using var scope = Temporary.Open();
    var order = new List<string> { "Soup", "Bread" };
    return order;   // the list is freed here
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="the build refuses it: ZERO035"
let countDishes () =
    use scope = Temporary.Open()
    let order = ResizeArray<string>()
    order.Add("Soup")
    order.Add("Bread")
    order   // the list is freed here
```

The caller would read a list whose memory is already used for something else. The build stops:

```text
error ZERO035: ... 'order' may be used after disposal. Use it before
closing the scope.
```

`disposal` is the moment when the scope closes. The fix is what the program did at first: read `order.Count`
inside the function, and return the number. You get the same error when you store the list, or put a string
that you made in the scope into a list. [Fix errors ZERO035 and
ZERO036](fix-temporary-scope-errors.html#fix-zero035-an-object-is-used-too-late) shows these cases.

<a id="loop-over-one-temporary-array"></a>
<a id="build-a-query-and-keep-its-length"></a>
<a id="use-a-lambda-before-closing-the-scope"></a>
<a id="count-the-digits-of-a-large-number"></a>
<a id="reuse-an-arena-you-own"></a>

## Use loops, dictionaries, lambdas and large numbers

**This needs a newer build than SDK 0.27.0.** It has [a page of its own](temporary-scopes-newer.html), which also
shows how to use the memory of an arena that you already have.

<a id="process-text-inside-a-scope"></a>

## Change and print text inside a scope

**This needs a newer build than SDK 0.27.0.** Version 0.27.0 reports `ZERO036` for these calls.

With such a build, a scope can take a line of text apart, change it and print it. [Print an
order](../../guides/text/strings.html#print-an-order-before-the-scope-closes) is a complete program that does
this. These are the calls that the build accepts:

| What you want | Call |
|---|---|
| Remove spaces at the ends | `Trim()`, `TrimStart()`, `TrimEnd()`, also with the characters to remove: `Trim(' ', '\t')` |
| Change upper and lower case | `ToUpper()`, `ToLower()`, `ToUpperInvariant()`, `ToLowerInvariant()`, [`ToUpper(culture)` and `ToLower(culture)`](../../guides/text/use-cultures-and-sort-text.html#upper-and-lower-case) |
| Format a number or date | [`ToString(format, culture)`](../../guides/text/use-cultures-and-sort-text.html#print-without-leaving-strings-behind) with a `CultureInfo` or matching format settings |
| Take a part | `Substring(start)`, `Substring(start, length)` |
| Replace | `Replace` with two characters or two strings, also with a `StringComparison` |
| Split | `Split` with a character or a string. Read each field by its index: `fields[0]` |
| Print | `Console.Write` and `Console.WriteLine` with one string, character, `bool` or number |
| Read | `Console.ReadLine()` and `Console.Read()`, [with SDK 0.29.0 or later](temporary-scopes-newer.html#read-a-line-and-print-the-answer) |

The results are temporary, like every other new object. `Trim` returns the same string when there is nothing
to remove, but the build can't know that in advance, so you can't keep that result either. If you find out
only while the program runs which characters to trim, make the `char[]` before the scope opens.

<div class="lang-text" data-lang="csharp">

You can also print with `Console.WriteLine($"Fruit: {name}")`. The console writes the parts one after the
other, so no string is made. The parts can be strings and the built-in number types, also with a format such
as `{price:F2}`.

</div>

<div class="lang-text" data-lang="fsharp">

With SDK 0.29.0 or later you can also print with
[`printfn` and `sprintf`](temporary-scopes-newer.html#read-a-line-and-print-the-answer). In earlier versions, print each part
with its own call: `Console.Write("Fruit: ")` and then `Console.WriteLine(name)`.
F#'s `$"..."` makes a string first. Newer SDK builds can check
[interpolation with simple values](../../guides/text/format-text.html#print-a-line-with-values-in-it).

</div>

The same build also accepts simple web requests in a scope ([Read a web page without
`await`](temporary-async.html#web-requests-without-await)). It still refuses to print an object of
another type, and `Console.WriteLine("{0}", values)` with a caller-supplied `object[]`.
Both can call a `ToString()` that somebody wrote, and that code could store an object which is about to be freed.

<a id="wait-for-a-timer"></a>
<a id="wait-for-every-child"></a>
<a id="await-requests-in-an-f-loop"></a>
<a id="measure-reuse-after-warm-up"></a>
<a id="keep-an-order-across-a-wait"></a>

## If the work waits or uses other threads

A temporary scope belongs to the thread (or [fiber](../../reference/glossary.html#fiber)) that opened it. You
can't have an `await` inside it, because other code could run while the function waits. A call that waits
without `await`, and returns only when it has finished, is fine if the build accepts it. In a newer build,
[simple web requests](temporary-async.html#web-requests-without-await) are such calls.

The SDK refuses `Task.Run` and a lone `Fiber.Spawn` with `ZERO036`. Closing a scope doesn't wait for
that work to finish. A newer build accepts [a group of fibers](../../guides/concurrency/use-channels.html#free-the-pipeline)
with local state and checked workers when `Fiber.Run()` immediately follows the `Spawn` calls.

For a calculation on another system thread, a newer build also accepts
[`Task.RunOnThread` with an immediate integer result](../../guides/concurrency/use-threads.html#free-what-a-call-leaves-behind).
If the worker completes a `ThreadCompletionSource<int>`, [wait for both
tasks](../../guides/concurrency/use-threads.html#free-the-source-and-the-worker-together)
inside the scope.

- If you can wait first, do that, and then call the function with the scope. In C#, the scope must be in a function
  that isn't `async`. If your program uses `await` in its top-level code, that code counts as `async` too.
- If another task needs the count, close the scope and pass on the number.
- If the same list must exist before and after an `await`, use a [temporary async
  handler](temporary-async.html). It keeps the objects until your async function has finished.

## If the scope is part of a larger loop

A scope frees only what is made inside it. Whatever you had to move out, because the build refused it, still
stays in memory. So [measure the whole loop](../checks/test-memory-usage.html) after a change like that. [Your first
port](../../from-dotnet/first-port.html#step-2-free-each-round) does this with a word counter.

If a synchronous helper takes an `Arena`, builds newer than SDK 0.28.0 let you
[pass it `scope.Arena`](temporary-scopes-newer.html#pass-the-scopes-arena-to-a-helper).
Use the handle only while the scope is open. If the result needs an arena that lasts longer,
[create one of your own](../arenas/work-with-an-arena.html).

<a id="which-build-runs-which-check"></a>

## Which builds check the scope

- **Every native build with the SDK** checks temporary scopes. You don't have to turn anything on.
- **A build for .NET** (`ZeroTarget=dotnet`) doesn't check them. The garbage collector frees managed
  objects. Explicit allocations in `scope.Arena` are reclaimed when the scope closes.
  Make a native build as well to find mistakes.

The [ownership checks](../../errors/prove/check-ownership.html) are something else. They are about which part of a program may
use or change an object, and you run them yourself with a separate tool.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

A program that you build directly with bflat, without the SDK, isn't checked. There, `Temporary.Open()` is
`unsafe`, and [you promise yourself](../safety-rules.html) that nothing leaves the scope.

The check is in `sdk/ZeroCSharp.Bitcode/TemporaryCheck.cs`, and the text calls it accepts are in
`TemporaryText.cs`. The programs on this page are in `sdk/test/fixtures/temporarydocs/`, except `CountFood`,
which is only on this page. `sdk/test/run.sh temporary temporary_docs` builds and runs the fixtures. The
[Temporary API](../../reference/library/temporary.html) lists every overload.
