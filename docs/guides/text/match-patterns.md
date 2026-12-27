---
title: Match text with regular expressions
index: 8
---

# Match text with regular expressions

You want to find a date in a line of text and take out its year, month and day. A **regular
expression** describes what the date looks like, and the library's `Regex` finds it. The patterns are
written as in .NET, and most of the names are .NET's too: `IsMatch`, `Match`, `Matches`, `Groups`,
`Replace` and `Split`. You create the `Regex` in a different way, which this page shows first.

If the text is always laid out the same way, such as `name,quantity`, `Split` on a span is simpler
([Read text without copying it](read-text-with-spans.html)).

## Find a match

Create the pattern once, before you start reading lines. These examples use the native Zero SDK.
In C#, add `using System;` at the top of the file. In F#, start with `open System`.

<!-- sample: sdk/test/fixtures/temporaryregex/Program.cs date -->
```csharp
Arena work = Arena.Create(64 * 1024);
Regex date = Regex.Create(work, @"(\d{4})-(\d\d)-(\d\d)");
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryregex/Program.fs date -->
```fsharp no-check reason="the temporary_regex SDK test builds and runs it"
let work = Arena.Create(64un * 1024un)
let date = Regex.Create(work, @"(\d{4})-(\d\d)-(\d\d)")
```

Pass the pattern to a function for each line.

<!-- sample: sdk/test/fixtures/temporaryregex/Program.cs find -->
```csharp
static void FindDate(Regex date, string line)
{
    RegexMatch m = date.Match(line);
    if (!m.Success) return;
    Console.Write("found ");
    Console.Write(m.Value);
    Console.Write(" at ");
    Console.WriteLine(m.Index);
    Console.Write("year ");
    Console.WriteLine(m.Groups[1].Value);
    Console.Write("day ");
    Console.WriteLine(m.Groups[3].Value);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryregex/Program.fs find -->
```fsharp no-check reason="the temporary_regex SDK test builds and runs it"
let findDate (date: Regex) (line: string) =
    let m = date.Match(line)
    if m.Success then
        Console.Write("found ")
        Console.Write(m.Value)
        Console.Write(" at ")
        Console.WriteLine(m.Index)
        Console.Write("year ")
        Console.WriteLine(m.Groups[1].Value)
        Console.Write("day ")
        Console.WriteLine(m.Groups[3].Value)
```

Call the function with a line that contains a date.

<!-- sample: sdk/test/fixtures/temporaryregex/Program.cs run -->
```csharp
const string line = "released on 2026-11-24, at last";
FindDate(date, line);
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryregex/Program.fs run -->
```fsharp no-check reason="the temporary_regex SDK test builds and runs it"
let line = "released on 2026-11-24, at last"
findDate date line
```

```text
found 2026-11-24 at 12
year 2026
day 24
```

In the pattern, `\d` means a digit and `{4}` means four of them. Each part in parentheses is a
**group**, which you can read on its own afterwards. Groups are numbered from 1, in the order of their
opening parentheses:

```text
"released on 2026-11-24, at last"
             ^ m.Index is 12
             2026-11-24      m.Value
             2026            m.Groups[1].Value
                  11         m.Groups[2].Value
                     24      m.Groups[3].Value
```

Always check `m.Success` before you use the rest, because it is false when nothing was found.

### Why you pass an arena

`Regex.Create` turns the pattern into a form that is quick to match, and has to keep that form
somewhere. In .NET it would be an object that the garbage collector frees. Here you say where it goes:
into an [arena](../../reference/glossary.html#arena), a block of memory that you create and whose
contents you free all at once.

Create the `Regex` once, before the loop, and use it for every line. That is also why there is no
`Regex.IsMatch(text, pattern)`, which would have to prepare the pattern at each call. Keep the arena
until you no longer need the `Regex`. Later you can [open a temporary scope in that same arena](#free-the-new-text)
for a replacement string. The pattern you made before opening the scope survives.

### Prepare the other patterns

Here are the patterns for the rest of the page. Put the ones you need next to `date`, outside
the loop. Pass them to the functions below. When all the calls have finished,
[destroy the arena](../../memory/arenas/work-with-an-arena.html) to free the patterns together.

<!-- sample: sdk/test/fixtures/temporaryregex/Program.cs setup -->
```csharp
Regex numbers = Regex.Create(work, @"\d+");
Regex stamp = Regex.Create(work, @"(?<year>\d{4})-(?<month>\d\d)");
Regex comma = Regex.Create(work, @"\s*,\s*");
Regex hello = Regex.Create(work, "hello", RegexOptions.IgnoreCase);
Regex nested = Regex.Create(work, "(a+)+b");
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryregex/Program.fs setup -->
```fsharp no-check reason="the temporary_regex SDK test builds and runs it"
let numbers = Regex.Create(work, @"\d+")
let stamp = Regex.Create(work, @"(?<year>\d{4})-(?<month>\d\d)")
let comma = Regex.Create(work, @"\s*,\s*")
let hello = Regex.Create(work, "hello", RegexOptions.IgnoreCase)
let nested = Regex.Create(work, "(a+)+b")
```

### A match is a view of your text

Matching creates no strings. `m.Value` and each group's `Value` are
[spans](../../reference/glossary.html#span), which means they show a part of the text you searched
without copying it. So they are good only as long as that text is. To keep a value, copy it into a
string, for example with `Str.Format(arena, $"{m.Value}")`.

<div class="lang-text" data-lang="fsharp">

F# allows such a view only inside a function, not as a value of a module. That is why the example has
a `findDate` function. `Console.WriteLine` takes a span, and `printfn` doesn't.

</div>

### Use a pattern in a function

The date pattern takes about 3,000 bytes in `work`. The same pattern can read the year from any
number of lines. This function returns 2026 for the release date above and 0 for `"not released yet"`.

<!-- sample: sdk/test/fixtures/temporaryregex/Program.cs year -->
```csharp
static int YearOf(Regex date, string line)
{
    RegexMatch m = date.Match(line);
    if (m.Success && int.TryParse(m.Groups[1].Value, out int year))
        return year;
    return 0;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryregex/Program.fs year -->
```fsharp no-check reason="the temporary_regex SDK test builds and runs it"
let yearOf (date: Regex) (line: string) =
    let m = date.Match(line)
    let mutable year = 0
    if m.Success && Int32.TryParse(m.Groups[1].Value, &year) then year
    else 0
```

<div class="lang-text" data-lang="fsharp">

Pass `&year` explicitly. If you match on the pair returned by `TryParse`, the F# compiler can
allocate a tuple on every successful match when optimization is off.

</div>

The function reads the number directly from the view of the text, so it creates nothing. You can call it for
every line of a file. Only one thread at a time may use a `Regex`, so each thread needs
[its own](#one-thread-at-a-time).

## Find every match

`Matches` gives all matches from left to right. With the `numbers` pattern and the line
`"10 20 30"`, this function returns 60.

<!-- sample: sdk/test/fixtures/temporaryregex/Program.cs sum -->
```csharp
static int Sum(Regex numbers, string line)
{
    int total = 0;
    foreach (RegexMatch number in numbers.Matches(line))
    {
        Str.TryParse(number.Value, out int value);
        total += value;
    }
    return total;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryregex/Program.fs sum -->
```fsharp no-check reason="the temporary_regex SDK test builds and runs it"
let sum (numbers: Regex) (line: string) =
    let mutable total = 0
    for number in numbers.Matches(line) do
        let mutable value = 0
        Str.TryParse(number.Value, &value) |> ignore
        total <- total + value
    total
```

`Count` tells you only how many there are. `m.NextMatch()` goes from one match to the next when you
don't want a loop.

A pattern such as `a*` can match an empty text. After such a match, the search moves on by one
character, so the loop always ends.

## Give the groups names

In a long pattern, names are easier to read than numbers. Write `(?<year>...)`, and then use the name
where you would use the number. The `stamp` pattern has two names, `year` and `month`. This prints `2026`.

<!-- sample: sdk/test/fixtures/temporaryregex/Program.cs group -->
```csharp
RegexMatch m = stamp.Match("since 2026-11");
if (m.Success) Console.WriteLine(m.Groups["year"].Value);
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryregex/Program.fs group -->
```fsharp no-check reason="the temporary_regex SDK test builds and runs it"
let m = stamp.Match("since 2026-11")
if m.Success then Console.WriteLine(m.Groups["year"].Value)
```

Named groups have numbers too, as in .NET. They come after all groups without a name. In
`(?<y>\d)(\d)` the second group, which has no name, is number 1, and `y` is number 2. If two groups
have the same name, they count as one group, which holds what was matched last.
`GroupNumberFromName` and `GroupNameFromNumber` translate between names and numbers.

## Replace what was found

A replacement can put the groups in a different order. For the `date` pattern, `$1` is the year,
`$2` the month and `$3` the day. With `stamp`, you can use `${month}/${year}` to turn
`2026-11` into `11/2026`.

These are all the special forms, which are .NET's:

| In the replacement | Stands for |
|---|---|
| `$1`, `${1}` | group 1; empty if the group wasn't part of the match |
| `${name}` | the group with that name |
| `$&` | the whole match |
| `` $` `` | the text before the match |
| `$'` | the text after the match |
| `$+` | the last group |
| `$_` | the whole input |
| `$$` | a single `$` |

Anything else after a `$`, such as `$x` or a group that doesn't exist, stays in the text as it is.

You can limit the number of replacements with a last argument. `Replace` can also add its result to a
builder instead of making a string: a [`StrBuilder`](build-strings.html#append-to-a-builder-strbuilder.append),
or a `ScratchText` for text you need only briefly
([Build a draft](build-strings.html#build-a-draft-and-keep-only-the-result)).

### Free the new text

Each call to `Replace(work, ...)` makes a new string in the arena you pass it. If you only need the string
while processing one line, open a [temporary scope](../../memory/temporary/temporary-scopes-newer.html#reuse-an-arena-you-own)
in that arena. Pass the same `work` parameter to `Temporary.Open` and `Replace`.

**These two functions need a newer native SDK build than 0.27.0.** With 0.27.0, use a
[separate arena](../../memory/arenas/work-with-an-arena.html) for the strings and reset it after
you finish with each string. Resetting `work` would also free the patterns.

<!-- sample: sdk/test/fixtures/temporaryregex/Program.cs replace -->
```csharp
static void PrintTurned(Arena work, Regex date, string line)
{
    using var scope = Temporary.Open(work);
    string? turned = date.Replace(work, line, "$3/$2/$1");
    if (turned != null) Console.WriteLine(turned);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryregex/Program.fs replace -->
```fsharp no-check reason="the temporary_regex SDK test builds and runs it"
let printTurned (work: Arena) (date: Regex) (line: string) =
    use scope = Temporary.Open(work)
    let turned = date.Replace(work, line, "$3/$2/$1")
    if not (isNull turned) then Console.WriteLine(turned)
```

Call the function once per line. A line without a date comes through unchanged.

<!-- sample: sdk/test/fixtures/temporaryregex/Program.cs lines -->
```csharp
PrintTurned(work, date, "on 2026-11-25 and 2025-01-02");
PrintTurned(work, date, "no date");
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryregex/Program.fs lines -->
```fsharp no-check reason="the temporary_regex SDK test builds and runs it"
printTurned work date "on 2026-11-25 and 2025-01-02"
printTurned work date "no date"
```

```text
on 25/11/2026 and 02/01/2025
no date
```

The same approach works for named groups. Pass `stamp` and `"2026-11"` to print `11/2026`.

<!-- sample: sdk/test/fixtures/temporaryregex/Program.cs named -->
```csharp
static void PrintMonth(Arena work, Regex stamp, string line)
{
    using var scope = Temporary.Open(work);
    string? text = stamp.Replace(work, line, "${month}/${year}");
    if (text != null) Console.WriteLine(text);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryregex/Program.fs named -->
```fsharp no-check reason="the temporary_regex SDK test builds and runs it"
let printMonth (work: Arena) (stamp: Regex) (line: string) =
    use scope = Temporary.Open(work)
    let text = stamp.Replace(work, line, "${month}/${year}")
    if not (isNull text) then Console.WriteLine(text)
```

```text
before the call    [patterns]|
during Replace     [patterns]|[builder and text]
after the call     [patterns]|
```

Closing the scope frees everything added since it opened. Print the string inside the scope.
The SDK rejects saving it in a field or returning it. If the arena runs out of memory, `Replace`
returns null and these functions print nothing.

Use the pattern and arena on one thread at a time. Keep the call synchronous. The checker
recognizes a pattern passed by value, strings supplied as parameters or literals, and an
optional constant count. A parameterless `Temporary.Open()` cannot reclaim text in `work`.

### Calculate the replacement

In C# you can supply a function to calculate the replacement for each match. To double every
number in a line, make one builder before the loop.

<!-- sample: sdk/test/fixtures/temporaryregex/Program.cs builder -->
```csharp
StrBuilder output = StrBuilder.Create(work);
```

Clear it before each line and print its contents before the next call. With `numbers` and
`"3 apples, 12 pears"` this prints `6 apples, 24 pears`.

<!-- sample: sdk/test/fixtures/temporaryregex/Program.cs evaluator -->
```csharp
static void Doubled(RegexMatch match, StrBuilder output)
{
    Str.TryParse(match.Value, out long number);
    output.Append(2 * number);
}

static void PrintDoubled(StrBuilder output, Regex numbers, string line)
{
    output.Clear();
    // SAFETY: Doubled uses the match and builder only during the call.
    unsafe
    {
        if (numbers.Replace(output, line, &Doubled))
            Console.WriteLine(output.AsSpan());
    }
}
```

This is the equivalent of a .NET `MatchEvaluator`. The callback appends directly to the builder.
The SDK can't check a function pointer inside a temporary scope. Here the builder keeps its
buffer between lines and can grow for longer output. `Clear` reuses that space.

## Split a text

With the `comma` pattern, `Split` gives you the pieces between commas and trims the spaces
around each comma. For `"a , b,c,,d"` this function counts five fields, including the empty one.

<!-- sample: sdk/test/fixtures/temporaryregex/Program.cs split -->
```csharp
static int Fields(Regex comma, string line)
{
    int fields = 0;
    foreach (ReadOnlySpan<char> field in comma.Split(line))
        fields++;
    return fields;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryregex/Program.fs split -->
```fsharp no-check reason="the temporary_regex SDK test builds and runs it"
let fields (comma: Regex) (line: string) =
    let mutable count = 0
    for field in comma.Split(line) do
        count <- count + 1
    count
```

The pieces are views of the input, so this creates no strings either. Two details are the same as in
.NET:

- If the pattern has groups, their text appears between the pieces. Splitting `1-2+3` with `(-)|(\+)`
  gives `1`, `-`, `2`, `+`, `3`.
- A count above 0 limits the number of pieces. The last piece is then the rest of the input.

## Ignore case, and other options

Pass a `RegexOptions` value when you create the pattern. The `hello` pattern above uses
`RegexOptions.IgnoreCase`, so it finds `HeLLo` at position 4.

<!-- sample: sdk/test/fixtures/temporaryregex/Program.cs options -->
```csharp
Console.WriteLine(hello.Match("Say HeLLo").Index); // 4
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryregex/Program.fs options -->
```fsharp no-check reason="the temporary_regex SDK test builds and runs it"
Console.WriteLine(hello.Match("Say HeLLo").Index) // 4
```

| Option | Effect |
|---|---|
| `IgnoreCase` | the letters a to z match in upper and lower case |
| `Multiline` | `^` and `$` match at the start and end of every line |
| `Singleline` | `.` also matches the line ending `\n` |

## What a pattern can contain

| Supported | Not supported |
|---|---|
| Characters that stand for themselves; escapes `\t \n \r \f \v \e \0 \xHH \uHHHH`, and `\` before punctuation | Backreferences (`\1`) |
| `.` (anything but `\n`); classes `[abc]`, `[a-z]`, `[^...]` | Lookahead and lookbehind: `(?=...)`, `(?<=...)`, and their negations |
| `\d \w \s` and `\D \W \S`, for ASCII only: `\d` is `[0-9]`, `\w` is `[A-Za-z0-9_]` | `\d`, `\w`, `\s` for other scripts |
| Positions: `^`, `$` (also before a final `\n`), `\A`, `\z`, `\Z`, `\b`, `\B` | Atomic groups `(?>...)` |
| Groups `(...)`, at most 15; `(?:...)` for a part you don't want to read | Groups named by a number: `(?<2>...)` |
| `(?<name>...)` and `(?'name'...)`, with names of ASCII letters, digits and `_` | Options inside the pattern, such as `(?i)` |
| Alternatives, with a vertical bar between them | |
| `*`, `+`, `?`, `{n}`, `{n,}`, `{n,m}`, each with a `?` after it to match as little as possible | |
| Options `IgnoreCase` (for ASCII letters), `Multiline`, `Singleline` | `IgnoreCase` for letters outside ASCII |

A `{` that doesn't start a count means the character `{`, as in .NET. When several matches could
start at the same place, you get the one .NET would find: `a|ab` matches `a`.

Take care with the ASCII limits, because they give no error. `\d` simply doesn't match an Arabic
digit, and with `IgnoreCase`, `é` doesn't match `É`. Everything else in the right-hand column is
refused when you create the `Regex`.

<a id="what-they-cant"></a>

## When a pattern is wrong

`Regex.Create` throws an exception when it can't use the pattern. If you don't
[catch it](../../errors/recover-from-errors.html), the program ends with the message.

| Problem | Exception | Message, for example |
|---|---|---|
| a mistake in the pattern, such as `(abc` | `System.Text.RegularExpressions.RegexParseException` | `Invalid pattern '(abc' at offset 4. Not enough )'s.` |
| a form that isn't supported, such as `(a)\1` | `ArgumentException` | `Regex: backreferences aren't supported at 3 in the pattern` |

If the pattern comes from a user, it can change on every call. Use `TryCreate` to report a
mistake without throwing. The SDK cannot yet check pattern creation in a temporary scope.
Here an [arena scope](../../memory/arenas/work-with-an-arena.html) frees the new pattern on either
return. You are responsible for keeping the pattern and all its matches inside the scope.

<!-- sample: sdk/test/fixtures/temporaryregex/Program.cs try -->
```csharp
static bool TestPattern(Arena work, string pattern, string line)
{
    Arena.Scope scope;
    // SAFETY: only a bool leaves the scope.
    unsafe { scope = work.OpenScope(); }
    using (scope)
    {
        if (Regex.TryCreate(work, pattern, RegexOptions.None,
                out Regex re, out string? error, out int position))
            return re.IsMatch(line);
        Console.Write(error);
        Console.Write(" at ");
        Console.WriteLine(position);
        return false;
    }
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryregex/Program.fs try -->
```fsharp no-check reason="the temporary_regex SDK test builds and runs it"
[<Safety "Only a bool leaves the scope.">]
let testPattern (work: Arena) (pattern: string) (line: string) =
    use scope = work.OpenScope()
    let mutable re = Unchecked.defaultof<Regex>
    let mutable error: string = null
    let mutable position = 0
    if Regex.TryCreate(work, pattern, RegexOptions.None,
                       &re, &error, &position) then
        re.IsMatch(line)
    else
        Console.Write(error)
        Console.Write(" at ")
        Console.WriteLine(position)
        false
```

With `"abc"` as both the pattern and the input, the function returns true. With `"(abc"` as the
pattern, it prints `missing ) at 0` and returns false.

The two positions differ on purpose. The exception's `Offset`, 4, is where the pattern ended without
the missing `)`. `TryCreate`'s position, 0, points to the `(` that was never closed, which is more
useful to show to a user.

## Differences from .NET

| .NET | Here |
|---|---|
| `new Regex(pattern)`, `Regex.IsMatch(text, pattern)` | `Regex.Create(arena, pattern)`, which you keep and use again |
| `Match` is a class, and `m.Value` is a new string | `RegexMatch` is a `ref struct`, and `m.Value` is a view of your text |
| `\d`, `\w`, `\s` and `IgnoreCase` know every script | ASCII only |
| backreferences, lookaround, atomic groups, `(?i)` | not supported ([messages](#what-they-cant)) |
| `matchTimeout` stops a match that takes too long | not needed ([why](#why-it-cant-hang)) |
| `GroupNameFromNumber` of a group without a name gives its number as text | gives null |
| many threads can share a `Regex` | each thread needs its own |

<a id="one-thread-at-a-time"></a>

**One thread at a time.** A match works in memory that belongs to the `Regex`. Give each thread its own
`Regex`, from its own arena.

**Very deep nesting.** A pattern with very many parentheses inside each other can use up the
[scratch memory](../../reference/glossary.html#scratch-memory), which is a limited area for short-lived
data. Three levels of `(?:` need about 56 bytes. When scratch memory runs out, the program ends.

<a id="why-it-cant-hang"></a>

## Why a match never takes forever

.NET tries one way to match, and if it fails, it goes back and tries the next. For some patterns, the
number of ways doubles with every character. This one has 40 letters `a` and no `b`, and a method like
.NET's would try about 2^40 ways before it gives up:

The `nested` pattern from the setup is `(a+)+b`.

<!-- sample: sdk/test/fixtures/temporaryregex/Program.cs linear -->
```csharp
string aaa = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
Console.WriteLine(nested.IsMatch(aaa)); // False
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryregex/Program.fs linear -->
```fsharp no-check reason="the temporary_regex SDK test builds and runs it"
let aaa = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"
Console.WriteLine(nested.IsMatch(aaa)) // False
```

Here `Regex` follows all possible ways at the same time, one character after another. The time
depends on the length of the text times the size of the pattern, whatever the pattern is. So a pattern
or a text from a stranger can't make your program hang. (This method is known as a Pike VM.)

It is also the reason why backreferences and lookaround are missing: they need the other method.

See also: the [`Regex` reference](../../reference/library/regex.html).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- The code is `lib/Regex.cs`.
- `sdk/test/run.sh temporary_regex` runs the C# and F# examples with optimization on and off.
  It checks the output, arena use and object allocations across repeated calls.
- `./run.sh Patterns` runs the library's wider set of pattern tests.
