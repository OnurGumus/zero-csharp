---
title: Match text with regular expressions
index: 4
---

# Match text with regular expressions

You want to find a date in a line of text and take out its year, month and day. A **regular
expression** describes what the date looks like, and the library's `Regex` finds it. The patterns are
written as in .NET, and most of the names are .NET's too: `IsMatch`, `Match`, `Matches`, `Groups`,
`Replace` and `Split`. You create the `Regex` in a different way, which this page shows first.

If the text is always laid out the same way, such as `name,quantity`, `Split` on a span is simpler
([Read text without copying it](../../concepts/read-text-with-spans.html)).

## Find a match

```csharp no-sample
using System;

Arena arena = Arena.Create(64 * 1024);
Regex date = Regex.Create(arena, @"(\d{4})-(\d\d)-(\d\d)");

RegexMatch m = date.Match("released on 2026-11-24, at last");
if (m.Success)
{
    Console.WriteLine($"found {m.Value} at {m.Index}");
    Console.WriteLine($"year {m.Groups[1].Value}");
    Console.WriteLine($"day {m.Groups[3].Value}");
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
open System

let arena = Arena.Create(64un * 1024un)
let date = Regex.Create(arena, @"(\d{4})-(\d\d)-(\d\d)")

let findDate (line: string) =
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

findDate "released on 2026-11-24, at last"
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
into an [arena](../../concepts/glossary.html#arena), a block of memory that you create and whose
contents you free all at once.

Create the `Regex` once, before the loop, and use it for every line. That is also why there is no
`Regex.IsMatch(text, pattern)`, which would have to prepare the pattern at each call. Keep the arena
until you no longer need the `Regex`. A [temporary scope](../memory/temporary-scopes.html) can't take
the arena's place here.

### A match is a view of your text

Matching creates no strings. `m.Value` and each group's `Value` are
[spans](../../concepts/glossary.html#span), which means they show a part of the text you searched
without copying it. So they are good only as long as that text is. To keep a value, copy it into a
string, for example with `Str.Format(arena, $"{m.Value}")`.

<div class="lang-text" data-lang="fsharp">

F# allows such a view only inside a function, not as a value of a module. That is why the example has
a `findDate` function. `Console.WriteLine` takes a span, and `printfn` doesn't.

</div>

### Use a pattern in a function

A `Regex` takes memory from its arena when you create it, about 3,000 bytes for the date pattern. It gives
nothing back until you empty the arena. So don't create it in the function that matches. Create it once, and pass
it in:

```csharp no-sample
using System;

Arena patterns = Arena.Create(64 * 1024);
Regex date = Regex.Create(patterns, @"(\d{4})-(\d\d)-(\d\d)");

Console.WriteLine(YearOf(date, "released on 2026-11-24, at last"));
Console.WriteLine(YearOf(date, "not released yet"));

static int YearOf(Regex date, string line)
{
    RegexMatch m = date.Match(line);
    if (m.Success && int.TryParse(m.Groups[1].Value, out int year))
        return year;
    return 0;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
open System

let patterns = Arena.Create(64un * 1024un)
let date = Regex.Create(patterns, @"(\d{4})-(\d\d)-(\d\d)")

let yearOf (date: Regex) (line: string) =
    let m = date.Match(line)
    if m.Success then
        match Int32.TryParse(m.Groups[1].Value) with
        | true, year -> year
        | _ -> 0
    else
        0

Console.WriteLine(yearOf date "released on 2026-11-24, at last")
Console.WriteLine(yearOf date "not released yet")
```

```text
2026
0
```

The function reads the number directly from the view of the text, so it creates nothing. You can call it for
every line of a file. Only one thread at a time may use a `Regex`, so each thread needs
[its own](#one-thread-at-a-time).

The remaining examples come from a test program. There, `Check("name", condition)` reports a condition
that is false, and every condition is true. `Is(a, b)` compares two texts, and `R(pattern)` is short
for `Regex.Create(arena, pattern)`.

## Find every match

`Matches` gives all matches from left to right. Here the program adds up the numbers in a text, and
`total` becomes 60:

<!-- sample: samples/Patterns.cs matches -->
```csharp
int total = 0;
foreach (RegexMatch number in Regex.Create(arena, @"\d+").Matches("10 20 30"))
{
    Str.TryParse(number.Value, out int value);
    total += value;
}
Check("foreach over the matches", total == 60);
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** `Regex.Create` puts a new pattern into the arena each time. Create it once, outside the function, and [pass it in](#use-a-pattern-in-a-function).

</div>

`Count` tells you only how many there are. `m.NextMatch()` goes from one match to the next when you
don't want a loop.

A pattern such as `a*` can match an empty text. After such a match, the search moves on by one
character, so the loop always ends.

## Give the groups names

In a long pattern, names are easier to read than numbers. Write `(?<year>...)`, and then use the name
where you would use the number:

<!-- sample: samples/Patterns.cs named -->
```csharp
Regex stamp = R(@"(?<year>\d{4})-(?<month>\d\d)");
RegexMatch when = stamp.Match("since 2026-11");
ReadOnlySpan<char> year = when.Groups["year"].Value;     // "2026"
string? swappedNamed = stamp.Replace(arena, "2026-11", "${month}/${year}");
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** `R` creates a new pattern, and `Replace` a new string, and both stay in the arena. Create the pattern once, and empty the arena of the strings [after each use](#free-the-new-text).

</div>

`swappedNamed` is `"11/2026"`.

Named groups have numbers too, as in .NET. They come after all groups without a name. In
`(?<y>\d)(\d)` the second group, which has no name, is number 1, and `y` is number 2. If two groups
have the same name, they count as one group, which holds what was matched last.
`GroupNumberFromName` and `GroupNameFromNumber` translate between names and numbers.

## Replace what was found

`Replace` creates a new string in the arena you pass, with every match replaced. In the replacement
text, `$1` stands for the first group, so this turns the dates around. `date` is the pattern from the
first example:

<!-- sample: samples/Patterns.cs replace -->
```csharp
string? swapped = date.Replace(arena,
    "on 2026-11-25 and 2025-01-02", "$3/$2/$1");
// "on 25/11/2026 and 02/01/2025"
```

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

The new string is in the arena that you passed. If you replace something in every line, use an arena only for
that, and empty it when you have used the string:

```csharp no-sample
using System;

Arena patterns = Arena.Create(64 * 1024);
Regex date = Regex.Create(patterns, @"(\d{4})-(\d\d)-(\d\d)");
Arena work = Arena.Create(4096); // once, not in the function

PrintTurned(work, date, "on 2026-11-25");
PrintTurned(work, date, "and 2025-01-02");

static void PrintTurned(Arena work, Regex date, string line)
{
    string turned = date.Replace(work, line, "$3/$2/$1")!;
    Console.WriteLine(turned);
    unsafe { work.Reset(); } // SAFETY: turned isn't used after this.
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
open System

let patterns = Arena.Create(64un * 1024un)
let date = Regex.Create(patterns, @"(\d{4})-(\d\d)-(\d\d)")
let work = Arena.Create(4096un) // once, not in the function

[<Safety "turned isn't used after Reset">]
let printTurned (work: Arena) (date: Regex) (line: string) =
    let turned = date.Replace(work, line, "$3/$2/$1")
    Console.WriteLine(turned)
    work.Reset()

printTurned work date "on 2026-11-25"
printTurned work date "and 2025-01-02"
```

```text
on 25/11/2026
and 02/01/2025
```

After 100 calls, neither the arena nor the rest of the memory has grown. Without `Reset`, all the new strings
would stay in the arena. Don't use the arena of the pattern for them, because `Reset` would free the pattern
too. Calls that use the same arena must run one after another. Give each thread, and each task or fiber that
can wait in the middle, [an arena of its own](../concurrency/protect-shared-data.html#give-each-thread-its-own-arena).
### Calculate the replacement

Sometimes the new text depends on the match, for example when you want to double every number. Then
write a function that takes the match and adds the new text to a builder:

<!-- sample: samples/Patterns.cs evaluator -->
```csharp
// A MatchEvaluator: appends what replaces each match.
static void Doubled(RegexMatch match, StrBuilder output)
{
    Str.TryParse(match.Value, out long number);
    output.Append(2 * number);
}
```

Pass it with `&` in front of its name:

<!-- sample: samples/Patterns.cs evaluator-use -->
```csharp
string? doubled = R(@"\d+").Replace(arena, "3 apples, 12 pears", &Doubled);
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** `R` creates a new pattern, and `Replace` a new string. Create the pattern once, and empty the arena of the strings [after each use](#free-the-new-text).

</div>

`doubled` is `"6 apples, 24 pears"`. In .NET this function is a `MatchEvaluator` and returns a string
for each match. Here it writes directly into the result, so no string is created for each match.

## Split a text

`Split` gives you the pieces between the matches. This pattern matches a comma and any spaces around
it:

<!-- sample: samples/Patterns.cs split -->
```csharp
int fields = 0;
foreach (ReadOnlySpan<char> field in R(@"\s*,\s*").Split("a , b,c,,d"))
    fields++;           // "a", "b", "c", "", "d"
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** `R` puts a new pattern into the arena each time. Create it once, outside the function, and [pass it in](#use-a-pattern-in-a-function).

</div>

The pieces are views of the input, so this creates no strings either. Two details are the same as in
.NET:

- If the pattern has groups, their text appears between the pieces. Splitting `1-2+3` with `(-)|(\+)`
  gives `1`, `-`, `2`, `+`, `3`.
- A count above 0 limits the number of pieces. The last piece is then the rest of the input.

## Ignore case, and other options

Pass a `RegexOptions` value after the pattern:

<!-- sample: samples/Patterns.cs options -->
```csharp
var hello = Regex.Create(arena, "hello", RegexOptions.IgnoreCase);
Check("IgnoreCase", hello.Match("Say HeLLo").Index == 4);
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** `Regex.Create` puts a new pattern into the arena each time. Create it once, outside the function, and [pass it in](#use-a-pattern-in-a-function).

</div>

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

`Regex.Create` throws an exception when it can't use the pattern. If you don't catch it with
[`Catch.Run`](../../concepts/glossary.html#catch.run), the program ends with the message.

| Problem | Exception | Message, for example |
|---|---|---|
| a mistake in the pattern, such as `(abc` | `System.Text.RegularExpressions.RegexParseException` | `Invalid pattern '(abc' at offset 4. Not enough )'s.` |
| a form that isn't supported, such as `(a)\1` | `ArgumentException` | `Regex: backreferences aren't supported at 3 in the pattern` |

If the pattern comes from a user, use `TryCreate`. It throws nothing, returns false, and tells you what
is wrong and where:

<!-- sample: samples/Patterns.cs errors -->
```csharp
bool valid = Regex.TryCreate(arena, "(abc", RegexOptions.None,
    out Regex _, out string? error, out int position);
Check("TryCreate gives the reason",
    !valid && error == "missing )" && position == 0);
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** Each user's pattern takes memory from the arena. Use an arena only for these patterns, and call `Reset` on it when you no longer need the pattern, as [`PrintTurned`](#free-the-new-text) does for its string.

</div>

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
[scratch memory](../../concepts/glossary.html#scratch-memory), which is a limited area for short-lived
data. Three levels of `(?:` need about 56 bytes. When scratch memory runs out, the program ends.

<a id="why-it-cant-hang"></a>

## Why a match never takes forever

.NET tries one way to match, and if it fails, it goes back and tries the next. For some patterns, the
number of ways doubles with every character. This one has 40 letters `a` and no `b`, and a method like
.NET's would try about 2^40 ways before it gives up:

<!-- sample: samples/Patterns.cs linear -->
```csharp
// A backtracking engine tries 2^40 ways to split the a's before it
// gives up; this one looks at each character once per instruction.
string aaa = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
Check("no catastrophic backtracking",
    !Regex.Create(arena, "(a+)+b").IsMatch(aaa));
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** `Regex.Create` puts a new pattern into the arena each time. Create it once, outside the function, and [pass it in](#use-a-pattern-in-a-function).

</div>

Here `Regex` follows all possible ways at the same time, one character after another. The time
depends on the length of the text times the size of the pattern, whatever the pattern is. So a pattern
or a text from a stranger can't make your program hang. (This method is known as a Pike VM.)

It is also the reason why backreferences and lookaround are missing: they need the other method.

See also: the [`Regex` reference](../../reference/regex.html).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- The code is `lib/Regex.cs`.
- `samples/Patterns.cs` runs the examples on this page, except the first program. Run it with
  `./run.sh Patterns`.
