---
title: What behaves differently
index: 6
---

# What behaves differently

Your code compiles in [zero mode](../concepts/zero-mode.html), but it doesn't do what it did on .NET. This page
lists the places where that can happen, with what you see and what to do. Code that doesn't compile at all is
in [What to use instead](what-to-use-instead.html).

The first two sections affect almost every program. Read those, and use the rest as a list to look things up.

| What you see | Section |
|---|---|
| The program stops at an exception that you catch | [Exceptions](#exceptions) |
| `finally` or `Dispose` didn't run | [Exceptions](#exceptions) |
| Memory grows while the program runs | [Memory](#memory) |
| `leak:` or `growth:` lines appear | [Memory](#memory) |
| A list is sorted in another order | [Sorting text](#sorting-text) |
| The program prints `object` or `type` instead of a name | [Names of types](#names-of-types) |
| `Casts that need generic variance aren't supported` | [Casts](#casts) |
| `Boxing a nullable struct isn't supported` | [Casts](#casts) |
| A hash code is the same in every run | [Hash codes](#hash-codes) |
| An exception in `Parallel.For` stops the program | [Threads](#threads) |
| `Avx2.IsSupported` is `false` on a computer that has AVX2 | [Things decided during the build](#things-decided-during-the-build) |

## Exceptions

**A `catch` block never runs.** The program prints the message of the exception and stops:

```csharp no-sample
try
{
    int.Parse("abc");
}
catch (FormatException)
{
    Console.WriteLine("caught");      // never printed
}
finally
{
    Console.WriteLine("finally");     // never printed
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
try
    failwith "the queue is empty"
with _ -> printfn "caught"            // never printed
```

<div class="lang-text" data-lang="csharp">

```text
Unhandled exception: The input string 'abc' was not in a correct format.
```

</div>

<div class="lang-text" data-lang="fsharp">

```text
Unhandled exception: the queue is empty
```

</div>

Use `Catch.Run` where the program should go on after an error. It runs a function and returns the exception that
was thrown in it, or `null`. [Your first port](first-port.html#step-3-recover-with-catch.run) changes a
`try`/`catch` into it.

**A throw skips `finally` and `Dispose`.** This is also true inside `Catch.Run`. The `finally` blocks and the
`using` statements (`use` in F#) between the throw and `Catch.Run` don't run. Without an exception they run as on
.NET. Put cleanup that must always happen after the call to `Catch.Run`.
[Put cleanup after Catch.Run](../how-to/errors/recover-from-errors.html#nothing-runs-on-the-way-back) shows how.

F#'s `async { }` and `task { }` are an exception to both rules: `try/with` directly inside them works.

## Memory

**Objects stay in memory until the program ends.** There is no garbage collector. A loop that makes an object in
every pass uses more memory in every pass. Put the temporary work in a
[temporary scope](first-port.html#step-2-free-each-round). This function makes a string, uses it, and frees it:

```csharp no-sample
static int LabelLength(string first, string last)
{
    using var scope = Temporary.Open();
    string label = first + " " + last;   // a new string
    return label.Length;
}   // label is freed here
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let labelLength (first: string) (last: string) =
    use scope = Temporary.Open()
    let label = first + " " + last   // a new string
    label.Length   // label is freed at the end
```

Without the first line, each call with `"Ada"` and `"Byron"` leaves 40 bytes in memory. With it, nothing is left. The
result may leave the function because it is a number. The build refuses code that it can't check. Use an
[object scope](first-port.html#free-a-whole-report) for that.

**A Debug build may print lines that start with `leak:` or `growth:`.** They go to standard error. They mean that the
program made something again and again and never freed it.
[Find memory leaks](../how-to/memory/find-memory-leaks.html#read-the-exit-report) shows how to read them.

**Comparing structs can use memory.** This happens when a struct overrides `Equals(object)` but doesn't implement
`IEquatable<T>`. For each comparison, the struct is copied into a new object, and that object stays in memory.
Implement `IEquatable<T>` as well:

```csharp no-sample
struct Point : IEquatable<Point>
{
    public int X, Y;
    public bool Equals(Point other) => X == other.X && Y == other.Y;
    public override bool Equals(object? o) => o is Point p && Equals(p);
    public override int GetHashCode() => HashCode.Combine(X, Y);
}
```

## Sorting text

**Strings are sorted by character code, until you choose a culture.** A culture holds the rules of a language and
country, for example that `a` and `B` are sorted by the alphabet and not by case. In character codes, all capital
letters come before all small letters:

```csharp no-sample
var fruit = new List<string> { "cherry", "apple", "Banana" };
fruit.Sort();
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let fruit = [| "cherry"; "apple"; "Banana" |]
Array.sortInPlace fruit
```

<div class="lang-text" data-lang="csharp">

| | Order |
|---|---|
| .NET, with a culture such as `en-US` | `apple`, `Banana`, `cherry` |
| Zero mode, and .NET with `InvariantGlobalization` | `Banana`, `apple`, `cherry` |

To get the first order, set `CultureInfo.CurrentCulture = new CultureInfo("en-US");` when the program starts. If you
only want to ignore case, use `fruit.Sort(StringComparer.OrdinalIgnoreCase)`.

</div>

<div class="lang-text" data-lang="fsharp">

Zero mode gives `Banana`, `apple`, `cherry`. F#'s own sorting functions compare strings by character code on .NET
too, so for them nothing changes. A `List<string>` that you sort with `.Sort()` does change: .NET uses the current
culture there.

</div>

[Format numbers and dates for a culture](../how-to/text/use-cultures-and-sort-text.html) shows what a culture
changes and which ones there are.

**`Environment.NewLine` is `"\n"` on every target,** also on Windows, where .NET gives `"\r\n"`. If a file needs
Windows line endings, write `"\r\n"` yourself.

## Names of types

**A type doesn't know its own name.** You can still compare two types with `typeof` and `GetType()`. But printing a
type gives `type`, and printing an object whose class has no `ToString` of its own gives `object`:

```csharp no-sample
Console.WriteLine(new Dog());          // object
Console.WriteLine(typeof(Dog));        // type

class Dog { }
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
type Dog() = class end

Console.WriteLine(Dog())               // object
Console.WriteLine(typeof<Dog>)         // type
```

Give the class its own `ToString`. Records already have one.

## Casts

**Some casts between generic interfaces stop the program.** A `List<string>` can be used as an
`IEnumerable<object>`, because every string is an object. This is called **variance**. It works when the compiler can
see it, as in the second line below. It doesn't work when the check happens while the program runs, as in the last
line:

```csharp no-sample
var names = new List<string> { "Ann" };
IEnumerable<object> all = names;             // works
object something = names;
var again = (IEnumerable<object>)something;  // stops the program
```

```text
Casts that need generic variance aren't supported
```

<div class="lang-text" data-lang="fsharp">

In F#, the same thing happens with `box names :?> seq<obj>`.

</div>

Cast to the exact type, `IEnumerable<string>`, or make a new sequence with `names.Cast<object>()`. On the Commodore 64,
the Commander X16 and the Arduino Uno R4, the form that works elsewhere is off by default too.
[Casts and variance](../concepts/what-works.html#casts-and-variance) says how to turn it on.

**A nullable value can't be stored in an `object`.** `object o = (int?)5` stops the program with
`Boxing a nullable struct isn't supported`. Use the value itself: check `HasValue`, then store `Value`.

## Hash codes

**`HashCode.Combine` gives the same result in every run.** On .NET it is different each time the program starts. The hash
code of a `string` does change between runs on desktop systems, as on .NET, but not on the Commodore 64, the
Commander X16 or the microcontrollers. In both worlds, don't save a hash code in a file or send it to another program.

## Threads

**An exception in the body of `Parallel.For` stops the program,** even if the whole loop is inside a `Catch.Run`. Catch it
inside the body instead:

```csharp no-sample
int failed = 0;
Parallel.For(0, items.Length, i =>
{
    Exception? error = Catch.Run(() => Work(items[i]));
    if (error != null)
        Interlocked.Increment(ref failed);
});
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let failed = [| 0 |]
Parallel.For(0, items.Length, fun i ->
    match Catch.Run(fun () -> work items[i]) with
    | null -> ()
    | _ -> Interlocked.Increment(&failed[0]) |> ignore)
|> ignore
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** The function that you give to `Catch.Run` uses `i`, so it is a new object
for each item, of about 80 bytes. In C#, `Catch.Run(ref item, static (ref int n) => Work(n))` makes none, where `item`
is a local copy of `items[i]`.

</div>

[Run a loop on every processor](../how-to/concurrency/run-in-parallel.html) has more about parallel loops.

## Things decided during the build

**`Avx2.IsSupported` and similar checks don't look at the computer.** Their value is fixed when you build. It is `true`
only if the build was told to use these instructions. [Use SIMD](../how-to/speed/use-simd.html) shows the setting.

**A method marked `[ModuleInitializer]` doesn't run everywhere.** On .NET it runs before `Main`. In zero mode it does too,
except on the Commodore 64, the Commander X16 and the microcontrollers, and in a native library. Call the method
yourself there.

## Next

- [What to use instead](what-to-use-instead.html) lists the .NET types and what replaces them.
- [Limits](../concepts/limits.html) has the complete list, with the limits of each target.
