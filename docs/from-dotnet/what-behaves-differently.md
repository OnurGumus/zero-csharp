---
title: What behaves differently
index: 7
---

# What behaves differently

Your code compiles in [zero mode](../get-started/zero-mode.html), but it doesn't do what it did on .NET. This page
lists the places where that can happen, with what you see and what to do. Code that doesn't compile at all is
in [What to use instead](what-to-use-instead.html).

The first two sections affect almost every program. Read those, and use the rest as a list to look things up.

| What you see | Section |
|---|---|
| The build stops with ZERO039, or the program stops at an exception that you catch | [Exceptions](#exceptions) |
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

`try`, `catch`, `finally` and `using` [work as on .NET](../errors/recover-from-errors.html). These are the
differences:

- **A few forms are refused** with ZERO039, such as a `when` condition on a C# `catch`
  ([the list](../errors/recover-from-errors.html#what-the-build-refuses)).
- **Some exceptions still end the program**, for example one that leaves a static constructor
  ([What can't be caught](../errors/recover-from-errors.html#what-cant-be-caught)).
- **Many messages are shorter.** Test the type of an exception, not its text.
- **In some builds, `catch` and `finally` don't run:** native libraries, and SDK 0.27.0 and earlier
  ([When catch blocks don't run](../errors/without-catch-blocks.html)).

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
[Find memory leaks](../memory/checks/find-memory-leaks.html#read-the-exit-report) shows how to read them.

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

[Format numbers and dates for a culture](../guides/text/use-cultures-and-sort-text.html#format-numbers-and-dates-for-a-culture) shows what a culture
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
[Casts and variance](what-works.html#casts-and-variance) says how to turn it on.

**A nullable value can't be stored in an `object`.** `object o = (int?)5` stops the program with
`Boxing a nullable struct isn't supported`. Use the value itself: check `HasValue`, then store `Value`.

## Hash codes

**`HashCode.Combine` gives the same result in every run.** On .NET it is different each time the program starts. The hash
code of a `string` does change between runs on desktop systems, as on .NET, but not on the Commodore 64, the
Commander X16 or the microcontrollers. In both worlds, don't save a hash code in a file or send it to another program.

## Threads

**An exception that escapes a `Parallel.For` iteration stops the program.** Neither a `try` around the loop
nor an outer `Catch.Run` can catch it. Call `Catch.Run` inside the iteration so the worker can
handle the error before it returns.

For example, you can count how many files won't open. Give each attempt its own
temporary scope. Once you know whether the file opened, close the scope and count
any failure with `Interlocked.Increment` so concurrent updates are safe.

This example needs a build newer than SDK 0.27.0. Import `System`, `System.IO`,
`System.Threading` and `System.Threading.Tasks`.

<!-- sample: sdk/test/fixtures/temporaryrecovery/Program.cs parallel -->
```csharp
sealed class FileChecks
{
    readonly string[] paths;
    readonly Action<int> check;
    int failed;

    public FileChecks(string[] paths)
    {
        this.paths = paths;
        check = Check;
    }

    static Exception? TryOpen(string path) => Catch.Run(() =>
    {
        using var file = File.OpenRead(path);
    });

    static bool CanOpen(string path)
    {
        using var scope = Temporary.Open();
        return TryOpen(path) == null;
    }

    void Check(int i)
    {
        if (!CanOpen(paths[i]))
            Interlocked.Increment(ref failed);
    }

    public int CountFailures()
    {
        failed = 0;
        Parallel.For(0, paths.Length, check);
        return failed;
    }
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryrecovery/Program.fs parallel -->
```fsharp no-check reason="the temporary_recovery SDK test builds and runs it"
let canOpen (path: string) =
    use scope = Temporary.Open()
    let error = Catch.Run(Action(fun () ->
        use file = File.OpenRead(path)
        ()))
    match error with null -> true | _ -> false

type FileChecks(paths: string[]) =
    let mutable failed = 0

    let check = Action<int>(fun i ->
        if not (canOpen paths[i]) then
            Interlocked.Increment(&failed) |> ignore)

    member _.CountFailures() =
        failed <- 0
        Parallel.For(0, paths.Length, check) |> ignore
        failed
```

Create `FileChecks` once with an array of paths. Call `CountFailures()` for each batch.
If two of the files won't open, the result is 2. The next call starts at zero.
Wait for the call to finish before changing the array or starting another batch on the
same instance.

The workers share the array and the counter. Each worker reuses the same loop callback,
and its temporary scope reclaims the callback passed to `Catch.Run` and any exception.

[Run a loop on every processor](../guides/concurrency/use-threads.html#run-a-loop-on-every-processor) has more about parallel loops.

## Things decided during the build

**`Avx2.IsSupported` and similar checks don't look at the computer.** Their value is fixed when you build. It is `true`
only if the build was told to use these instructions. [Use SIMD](../guides/speed/use-simd.html#use-simd) shows the setting.

**A method marked `[ModuleInitializer]` doesn't run everywhere.** On .NET it runs before `Main`. In zero mode it does too,
except on the Commodore 64, the Commander X16 and the microcontrollers, and in a native library. Call the method
yourself there.

## Next

- [What to use instead](what-to-use-instead.html) lists the .NET types and what replaces them.
- [Limits](limits.html) has the complete list, with the limits of each target.
