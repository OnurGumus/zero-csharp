---
title: Use loops, dictionaries and lambdas in a temporary scope
index: 2
---

# Use loops, dictionaries and lambdas in a temporary scope

**Everything on this page needs a newer build than SDK 0.27.0.** With 0.27.0, the build stops at this code with error `ZERO036`.
[What the build accepts inside a scope](temporary-scopes.html#when-the-sdk-refuses-a-scope) says what to write there.

A [temporary scope](temporary-scopes.html) frees all the objects that you make in it, as soon as it closes. The build checks that nothing
uses them later. To do that, it must understand the code in the scope. SDK 0.27.0 understands only simple steps, one after the
other. A newer build understands much more: conditions, loops, dictionaries, text that you build in pieces, simple lambdas and
large numbers. This page has an example for each, and says where the limits are.

The examples return a number or a Boolean. The objects they use are gone when the function returns.

<a id="loop-over-one-temporary-array"></a>

## Use a loop and a condition

This function counts how many different digits an array has. For `[1, 2, 1, 0]` the answer is 3. If a number isn't between 0 and 9,
the answer is -1. The array `seen` is temporary. It remembers which digits have already appeared:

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

The scope is **around** the loop here, because every round needs the same array. It also closes when the function returns
early, as it does for -1.

If each round makes objects of its own, open the scope [inside the loop](temporary-scopes.html#open-the-scope-inside-the-loop).
Otherwise all of them stay in memory until the loop is over.

These work inside a scope:

- loops with `for` and `while`, and a loop over an array;
- `if`, F#'s `match` on a number, and comparing numbers with `<` and `>`;
- comparing two strings with `==` or `!=` in C#, or `=` or `<>` in F#;
- calculating with `%`.

You can also [sort a temporary list of strings](../../guides/text/use-cultures-and-sort-text.html#the-same-words-in-several-languages)
with a comparison the SDK can check. Use an index to read the items of a list. You can return a number, a
`bool` or a `char` that you read with `list[i]`, because it is a copy. You can print a string from the list inside the
scope, but you can't return it.
A loop that uses a list or dictionary enumerator is still refused.
[The table at the end](#what-is-still-refused) lists the most common cases.

<a id="build-a-query-and-keep-its-length"></a>

## Use a dictionary and build a text

This function counts something in a dictionary, builds a web address from it, and returns the length of the part `/a?n=2`, which is 6:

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

The build accepts these calls on objects that were made in the scope:

**`Dictionary`.** The key must be a string, a number, a character or a `bool`, and you can't give a comparer of your own. You can add,
change, look up and remove entries. The result of `TryGetValue` must go into a local variable. The build treats every object that
you read from the dictionary as temporary, even if you made it before the scope.

**`StringBuilder`.** You can append strings, characters, numbers and `bool` values. Appending any other object is refused, because that
calls its `ToString()`, and the build doesn't know what that code does.

**`UriBuilder`.** You can set its properties and read `Uri`.

**These objects must be made in the scope.** You can't change one that comes from outside, because it could keep a temporary object, or
grow with memory that is about to be freed. You can't look something up in an outer dictionary either, or call `ToString()` on an
outer `StringBuilder`. Only `Count` and `Length` work. If you need a value from an outer dictionary, read it before the scope opens.

### Look up a part of a string

To count words in a long text, you'd normally make a string for each word, only to look it up. An *alternate lookup* avoids that. It
finds a key with a *span*, which is a view of a part of a string and not a new string.

In a scope this works for a local `Dictionary<string, int>`. Call `GetAlternateLookup<ReadOnlySpan<char>>()` on it, and give the
result to `CollectionsMarshal.GetValueRefOrAddDefault`, together with the part of the string. You get a reference to the number, and can
change the number in place. Use the reference at once: the build refuses it after another call that could move the
entries. [Choose a collection](../collections/choose-a-collection.html) says more about these lookups.

<a id="use-a-lambda-before-closing-the-scope"></a>

## Use a lambda

A lambda that uses a variable from outside itself keeps that variable in an object. If somebody stored the lambda, it would still point to
the temporary objects after the scope. So the build follows a lambda to the place where it is called.

In C#, `SumPair` calls the lambda twice, and `ReadPair` returns 16. In F#, `countAbove 4` returns 3, because three of the numbers 0, 2,
4, 6, 8 and 10 are larger than 4:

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

<div class="lang-text" data-lang="csharp">

**Write `using (Temporary.Open())` with braces when you use a lambda.** With `using var`, C# may create the object for the lambda's
variables *before* the scope opens. Storing a temporary array in it is then error `ZERO035`. The same can happen if the lambda uses a
parameter of the method.

</div>

These work:

- `Func` and `Action` in C#, and F# functions with one argument, if they are local variables or go directly to a function;
- `Array.init`, `map`, `filter`, `where`, `iter`, `exists`, `forall` and `sum` in F#.

<div class="lang-text" data-lang="csharp">

**A lambda that uses nothing from outside is refused**, for example `SumPair(i => i * 2)`. C# keeps such a lambda in a hidden static
field to use it again, and the build doesn't accept that here. The name of a method, `SumPair(Twice)`, is refused for the same reason.
Write `SumPair(new Func<int, int>(Twice))`, which makes a new object each time:

```csharp no-sample
static int Twice(int i) => i * 2;

static int ReadTwice()
{
    using (Temporary.Open())
        return SumPair(new Func<int, int>(Twice));
}
```

</div>

LINQ is still refused, and so are the functions for F# lists. If the build can't find out which function is called, for example because
a caller passed it in, you get `ZERO036`. If you store a new lambda in a static field, you can get `ZERO035`.

<a id="count-the-digits-of-a-large-number"></a>

## Calculate with large numbers

`BigInteger` holds whole numbers of any size. Each calculation makes a new array for the digits, so a long calculation leaves many arrays
behind. This function multiplies the numbers from 1 to `n`, and returns how many digits the result has. For 100 that is 158:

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

`Temporary.Open(arena)` takes the memory from an arena that you already have. [The next section](#reuse-an-arena-you-own) explains it.
`Temporary.Open()` works here as well.

In C#, `BigInteger` is in the namespace `System.Numerics`. In F# the same type is called `bigint`.

**You can't return the `BigInteger` itself.** It looks like a number, but its digits are in an array in the scope. The build
refuses it with `ZERO035`. Return a plain number, or work with the large number inside the scope.

You can also compare, shift and raise to a power, make a `BigInteger` from decimal text, and call `ToString()` and `ToByteArray()` without
arguments. `TryParse`, `DivRem` and reading text with a format provider of your own are refused.

## Pass the scope's arena to a helper

**`scope.Arena` and `Temporary.Run(arena, body)` need a build newer than SDK 0.28.0.**

Suppose a helper needs an arena for a string builder. Open one scope in the caller and pass
`scope.Arena` to the helper. The builder uses the same memory as the rest of the round.

<!-- sample: sdk/test/fixtures/temporarydocs/ArenaRound.cs helper -->
```csharp
static bool WriteNumber(Arena arena, int number)
{
    var text = StrBuilder.Create(arena);
    return text.Append(number);
}

static bool WriteRow(int number)
{
    using var scope = Temporary.Open();
    return WriteNumber(scope.Arena, number);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/ArenaRound.fs helper -->
```fsharp no-check reason="The temporary_arena SDK test runs both helpers"
let writeNumber (arena: Arena) (number: int) =
    let mutable text = StrBuilder.Create(arena)
    text.Append(number)

let writeRow number =
    use scope = Temporary.Open()
    writeNumber scope.Arena number
```

The helper may use the arena until the scope closes. Don't save the handle, return it, reset it
or destroy it. The native SDK checks the helper too. On .NET the GC still owns managed objects,
and closing the scope reclaims memory allocated explicitly in the arena. Using a saved
handle to allocate after disposal throws `ObjectDisposedException` on .NET, even if a new
scope has already reused the same memory. Allocating with it on another thread or fiber than
the one that opened the scope throws `InvalidOperationException`.

**A build for .NET doesn't check what you keep from the arena.** A span, a pointer, or a builder or
collection made with `scope.Arena` compiles there even if you use it after the scope closes. It can
then read or overwrite memory that something else uses now, without an error. Build shared code for a
native target too: the SDK's check runs there and refuses such code.

<a id="reuse-an-arena-you-own"></a>

## Use the memory of an arena that you have

An [arena](../../reference/glossary.html#arena) is a piece of memory that you fill and then empty in one step. If your program has one
already, a temporary scope can use it, with `Temporary.Open(arena)`. The build checks the same things as before.
`scope.Arena` then gives you the arena you supplied.

For a callback, pass the arena first. For example, `Temporary.Run(arena, static () => new int[] { 42 })`
copies the array out before rewinding the arena. The same overloads work for strings and numbers.
If the callback returns a string or array that existed before the call, you get that same
object back, even if it lives in the supplied arena.
On native targets the copy goes to the caller's allocator. If that allocator uses the very arena
about to be rewound, the copy goes to the heap.
On .NET, a string that `Str.ToArenaString`, `Regex.Replace` and the like build in an open scope's
arena is an ordinary GC string. It stays valid after the scope closes, also in the message of an
exception that leaves the scope.

This function counts how many different byte values a packet has. For `0, 255, 0, 42` the answer is 3:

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

When the scope closes, the arena is as full as it was before:

```text
 before the call    [your data]|
 during the call    [your data]|[seen]
 after the call     [your data]|            the result is 3
```

The arena still belongs to you, and you free it when you don't need it any more. While the scope is open:

- **Don't change collections that were in the arena before.**
- **Don't use `await`.** Close the scope before an `await`. In C#, put the scope in a function that isn't
  `async`. A [synchronous wait](temporary-scopes.html#if-the-work-waits-or-uses-other-threads)
  can let other fibers run while the calling fiber keeps its own arena.
- **Use one arena for each worker.** If several threads or fibers do such work, each needs its own.

## Catch an error inside or outside the scope

**Putting the handler and `Temporary.Open()` in the same function needs SDK 0.29.0 or later.**
In 0.28.0, put the scope in a helper and catch in the caller.

- **Catch outside** when you need the exception after the scope closes. Open the scope inside the
  `try`. The runtime copies the exception out before freeing the memory. Other temporary objects
  stay behind. The handler can't read a temporary array through a local you assigned in the `try`.
- **Catch inside** when you need to read that array or just return a status. Open the scope before
  the `try`. The handler still allocates in the scope, and the build checks it too. Saving the
  exception in a field for later gives `ZERO035`. A `catch` inside a `finally` is still refused.

Code in the scope can throw a new `Exception`, `InvalidOperationException`, `ArgumentException`,
`FormatException` or `IOException`, with a message or without. Any other `throw new`, such as one of your
own exception classes, is refused with `ZERO036`: return a status from the scope, and throw after it
closes. In a function that the scope gives to `Catch.Run`, only `new IOException(message)` is accepted.

In F#, use `use scope = Temporary.Open()` and `try ... with`. The same placement rules apply.

A `catch` or `finally` runs with the variables as they were where the exception was thrown, so a
variable the `try` sets may still hold its old value. The build checks that too. **SDK 0.28.0 doesn't:**
it accepts a `finally` that stores temporary text in an older object this way. Start such a variable as
`null` and test it, or use `using`:

```text
Stream? file = null;
try { file = File.OpenRead(path); ... }     may throw before file is set
finally { file?.Dispose(); }                file is null then: nothing to do
```

<a id="read-a-line-and-print-the-answer"></a>

## Read a line, fill a list and print

**This needs SDK 0.29.0 or later.** A program that asks a question can read the answer, take it apart and print the
result in one scope. Nothing stays in memory, however many lines it reads:

```csharp no-sample
static bool CountLetters()
{
    using var scope = Temporary.Open();
    string? line = Console.ReadLine();
    if (line == null) return false;
    var words = new List<string>();
    var options = StringSplitOptions.RemoveEmptyEntries
                | StringSplitOptions.TrimEntries;
    foreach (string word in line.Split(' ', options))
        words.Add(word);
    int letters = 0;
    foreach (string word in words)
        letters += word.Length;
    Console.WriteLine($"{words.Count} words, {letters} letters");
    return true;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a fragment, built and run by hand with the SDK 0.29.0 sources"
let countLetters () =
    use scope = Temporary.Open()
    let line = Console.ReadLine()
    if isNull line then false
    else
        let words = ResizeArray<string>()
        let options =
            StringSplitOptions.RemoveEmptyEntries
            ||| StringSplitOptions.TrimEntries
        for word in line.Split(' ', options) do
            words.Add(word)
        let mutable letters = 0
        for word in words do
            letters <- letters + word.Length
        printfn "%d words, %d letters" words.Count letters
        true
```

- **The line is a string of the scope.** Returning or keeping it, or a piece of it, is `ZERO035`.
- **A list may hold new strings** if you made it in the same scope, and you can go through it with
  `foreach`, or `for` in F#. Adding such a string to an older list is `ZERO035`.

<div class="lang-text" data-lang="fsharp">

- **`printf`, `printfn` and `sprintf`** take numbers, `bool`, `char`, `decimal` and strings, up to 12 in one call. The text
  from `sprintf` belongs to the scope. A record, an option or any other type is refused, because printing it can
  run its own `ToString`. `eprintfn`, `failwithf`, `ksprintf`, `%a` and `%t` are refused too.

</div>

## Use other objects

A [buffered HTTP request](../../guides/network/use-httpclient.html#handle-a-server-that-cant-be-reached)
can use a client created before the scope opens. Make the request inside the scope.
To [handle malformed JSON](../../guides/network/use-httpclient.html#read-json), you can call
`Catch.Run` with a synchronous `Action` whose body the SDK can check. Keep the
returned exception in the scope. The callback can now
[open and copy files](../../errors/recover-from-errors.html#free-the-memory-of-each-try)
with `using` or `use`. The checker follows the `finally` blocks of the callback too.
For native exceptions, see [cleanup after an error](../../errors/clean-up-after-an-error.html). An unknown callback or one with a
`catch` or filter is still refused.

For a `JsonException`, you can read the [line and byte position](../../guides/formats/read-and-write-json.html#when-the-text-isnt-json)
or print the [property path](../../guides/formats/serialize-json.html#when-the-json-doesnt-fit)
inside the scope. Check `HasValue` before reading either position. The checker
refuses `Exception.Message` because a subclass can override it.

- **Text** can be [formatted and printed](../../guides/text/format-text.html#get-the-text-as-a-string)
  with numeric `ToString` and numbered holes for strings, integers and floating-point values.
  To [build and edit text](../../guides/text/build-strings.html#free-each-line-after-printing),
  pass the same arena parameter to `Temporary.Open`, `StrBuilder.Create` and `Str.Format`.
  Use the builder, its spans and its strings before the scope closes.
- **Dates and times** can be [formatted inside a scope](../../guides/system/work-with-dates-and-times.html#print-dates-in-a-loop).
  This includes `DateTime`, `DateTimeOffset`, `DateOnly`, `TimeOnly` and `TimeSpan`.
  Look up the culture or create the `DateTimeFormatInfo` before the loop. Keep the
  formatted strings in the scope. A custom `IFormatProvider` can run arbitrary code,
  so the checker refuses it.
- **Regular expressions** can [replace text one line at a time](../../guides/text/match-patterns.html#free-the-new-text).
  Compile the pattern before the loop. Pass `scope.Arena` or the arena parameter you gave
  `Temporary.Open` to `Regex.Replace`, then use the string before the scope closes.
- **JSON readers** can [read one message per scope](../../guides/formats/read-and-write-json.html#read).
  Create the `Utf8JsonReader` inside the scope with the default options. You can pass in
  a byte array or make one with `Encoding.UTF8.GetBytes` inside the scope. Use the string
  from `GetString` there too. You can return a number from `GetInt32`.
- **JSON documents** can be [read in a temporary scope](../../guides/formats/use-json-documents.html#free-the-document).
  You can [enumerate properties and arrays](../../guides/formats/use-json-documents.html#go-through-all-properties-or-elements),
  [write one value](../../guides/formats/use-json-documents.html#write-a-value-out-again) or
  [compare documents](../../guides/formats/use-json-documents.html#compare-two-values).
  Keep the document, enumerators, elements and strings in the scope. A number or Boolean can leave it.
  To [change or build a document](../../guides/formats/use-json-documents.html#change-a-document-jsonnode),
  create the `JsonNode` tree and its children in the same scope.
- **JSON writers** can [write one message per scope](../../guides/formats/read-and-write-json.html#free-what-the-writer-made).
  Create the `ArrayBufferWriter<byte>` and the `Utf8JsonWriter` in that order inside the scope.
  Flush the writer before reading the bytes, and use the text before the scope closes.
- **JSON serialization** can use [a generated C# context](../../guides/formats/serialize-json.html#free-the-objects).
  Pass the context property directly. In F#, you can [read and write a record](../../fsharp/fsharp-json.html#process-one-point-at-a-time)
  with a document and a writer.
- **XML documents** can [count books, edit a tree or build an Atom feed](../../guides/formats/use-xml-documents.html#free-the-document)
  with `XDocument` and `XElement`. Keep the tree and its text inside the scope.
  LINQ to XML keeps a copy of each distinct XML name and namespace URI.
  You can also [read, edit and save an `XmlDocument`](../../guides/formats/use-xml-documents.html#use-xmldocument).
  Create the document and any `StringWriter` in the same scope.
- **XML readers and writers** can [process one message per scope](../../guides/formats/read-and-write-xml.html#free-what-the-writer-made).
  Create the `StringReader` or `StringBuilder` and settings inside the scope. You can
  [count the items in an XML order](../../guides/formats/serialize-xml.html#free-the-objects) and return the number.
- **XML serialization** can [read a whole order](../../guides/formats/serialize-xml.html#deserialize-the-whole-order)
  in a native C# executable with only the core library and BflatLib. Construct the
  serializer inside the scope with `new XmlSerializer(typeof(Order))`. Keep the
  order and its lines there. The SDK checks the generated serializer and its registration.
- **Failed requests** can [return a success flag](../../errors/catch-errors-in-async-code.html#free-what-a-failed-task-leaves).
  Construct the handler in the scope, read `RunAsync(id).Result` immediately and catch the
  error there. A pending task must never leave the scope.
- **Fibers** can [keep objects across a sleep](../../guides/concurrency/use-fibers.html#free-what-a-fiber-makes).
  Pass a token to `Fiber.Sleep` to [stop early](../../guides/concurrency/cancel-work-and-set-timeouts.html#cancel-a-fibers-wait)
  or [wait for ticks on a local timer](../../guides/concurrency/use-timers.html#repeat-short-timers).
- **Channels and pipes** can [pass integers between fibers](../../guides/concurrency/use-channels.html#free-the-pipeline)
  and [copy bytes through a pipe](../../guides/concurrency/use-channels.html#stream-bytes-through-a-pipe).
  You can also [pass a running total](../../guides/concurrency/protect-shared-data.html#pass-the-total)
  between two workers. Follow the `Fiber.Spawn` calls with `Fiber.Run()` so every worker finishes before disposal.
- **Reflection** can [read a property by name](../../guides/generated-code/use-reflection.html#read-properties-many-times)
  or call a constructor on a simple record with `int` and `string` fields. Get the descriptions
  inside the scope and return only the number you need.
- **Compression** can [pack and unpack files](../../guides/packages/compress-data.html#compress-many-files)
  and read ZIP entries. Open both ends of a copy inside the scope. To keep unpacked bytes,
  pass in a buffer and return the count.
- **SQLite and PostgreSQL** can [run a statement per scope](../../guides/packages/databases.html#free-what-a-statement-creates).
  Keep the connection open, create the command inside the scope and return a number.
  Bind readers and transactions with `using` or `use` and keep async calls outside.
- **Arrays** can [hold a sieve for one count](../../guides/formats/bits-and-bytes.html#count-primes-for-a-different-limit-each-time)
  or [copy a range of integers](../../from-dotnet/what-works.html#indices-and-ranges).
  With `TensorPrimitives`, you can [calculate probabilities](../../guides/speed/vectors-and-tensors.html#handle-a-different-number-of-scores-each-time)
  in a temporary array of floats and return the largest one.
- **Tensors** can [add a row and return a total](../../guides/speed/use-tensors.html#free-the-temporaries).
  Keep the input tables across calls. Make the intermediate `float` tensors and views inside the
  scope and return a number. Writing through a view changes the caller's array.
- **Child programs** can [run once per scope](../../guides/system/start-programs.html#run-a-program-again-and-again).
  Pass a string array to `Process.Run` or `Process.RunAndCaptureText`. Read the output and wait
  for the child inside the scope, then return the exit code. Keep `RunAsync` outside it.
- **Files** can be [copied, moved and deleted](../../guides/system/read-and-write-files.html#build-the-paths)
  using paths built inside the scope. Create a [`FileInfo`](../../guides/system/read-and-write-files.html#free-the-details)
  there to print its name and last write time. You can return the length.
- **Streams** can live in a temporary scope. Create a `FileStream` or `MemoryStream` inside it,
  then use a `StreamReader` to [count lines](../../guides/system/use-streams.html#free-each-stream).
  You can also [write lines](../../guides/system/use-streams.html#read-and-write-text) with a `StreamWriter`
  or [copy between two streams](../../guides/system/use-streams.html#copy-from-one-stream-to-another)
  created in the same scope. Keep the streams, readers, writers and text inside it. To keep the bytes,
  [pass in your own array](../../guides/system/use-streams.html#keep-data-in-memory).
- **`System.Uri`:** you can make one in the scope and return a number from it, such as `Port`. Its strings, such as `Host`, are temporary. That is
  true even for a `Uri` from outside the scope, because reading a property can make a new string.
- **Your own classes** can use fields and simple, nonvirtual properties backed by a field.
  The SDK checks constructors and property accesses in the same project. You can return a
  number such as `person.Age`. Storing a temporary string in a property of an older object
  stops the build.

## What is still refused

| Code | Use instead |
|---|---|
| Enumerating a `Dictionary`; in SDK 0.28.0 also a `List` or a `ResizeArray` | loop over an array, or use an index for a list of numbers or strings |
| Returning a string that you read from a temporary list, `list[0]` | use it inside the scope. You can return a number, a `bool` or a `char` |
| `a[i]++` and `a[i] += n` in C# | `a[i] = a[i] + 1` and `a[i] = a[i] + n` |
| `new[] { 1, 2, 3 }` in C#, an array written out with three or more fixed numbers | make the array before the scope, or make it empty and set each element |
| `-n`, and conversions such as `(byte)n` and `(double)n`, or `byte n` and `float n` in F# | `0 - n`; do the conversions before or after the scope |
| `text.Equals(other)`, and comparing strings with a `StringComparison` | `==` or `!=` in C#, `=` or `<>` in F# |
| Reading one character of a string, `text[0]` | do it before or after the scope |
| A lookup in a dictionary from outside the scope | read the value before the scope opens |
| An instance method or a virtual property of your own object | a field, or a static function that takes the object |
| LINQ; F# lists and their functions; `list.Sort()`; `HashSet` | an [object scope](temporary-scopes.html#use-an-object-scope-instead). In C#, first read what that section says about lambdas |
| `arena.Sprintf` in F#; in SDK 0.28.0 also `sprintf` | [`String.Format` with numbered holes](../../guides/text/format-text.html#get-the-text-as-a-string) |
| `eprintfn` in F#; in SDK 0.28.0 also `printfn` | [`Console.Write`](temporary-scopes.html#process-text-inside-a-scope) with one value at a time |
| A `catch` inside a `finally` in the scope | [Catch outside the scope](#catch-an-error-inside-or-outside-the-scope) or move the handler out of the cleanup |
| `await` | a [temporary async handler](temporary-async.html) |
| `Task.Run`, an unpaired `Fiber.Spawn` | pass the task a number after closing the scope, or [wait for the fibers](../../guides/concurrency/use-channels.html#free-the-pipeline) |

So the C# version of `CountFood` from [the first page](temporary-scopes.html#when-the-sdk-refuses-a-scope) works in a newer build as it
is. The F# version still needs an object scope, because it uses `List.filter`. A `for` loop over an array that adds to a `ResizeArray` works
in F#, too.

The build looks at every way through your code, also at those that your input never takes. If a variable holds a temporary array in one
branch and you store it in a static field later, you get `ZERO035`, even if that branch never runs in practice.

[Fix errors ZERO035 and ZERO036](fix-temporary-scope-errors.html) explains both messages.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The check is in `sdk/ZeroCSharp.Bitcode/TemporaryCheck.cs`. The programs on this page are in `sdk/test/fixtures/cstemporary/`,
`sdk/test/fixtures/fstemporary/` and `sdk/test/fixtures/temporarydocs/`. `sdk/test/run.sh temporary temporary_arena` builds and runs
them.
