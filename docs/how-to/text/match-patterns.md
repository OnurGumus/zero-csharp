---
title: Match text with regular expressions
index: 3
---

# Match text with regular expressions

You want to find a date in a line of text and take its year, month and day apart. The library
has regular expressions with .NET's pattern syntax for the common cases, and .NET's names:
`IsMatch`, `Match`, `NextMatch`, `Matches`, `Count`, `Groups[n].Value`, `Replace` and `Split`.

## Find a match

The sample creates `Arena arena = Arena.Create(64 * 1024);` once.
`Regex.Create` stores the compiled pattern there, so you can reuse it
for every line in a file. A [temporary scope](../memory/temporary-scopes.html)
can't supply the `Arena` parameter. Keep the arena alive through the
last match. The first line below should yield the year `2026` and day `24`.

<!-- sample: samples/Patterns.cs match -->
```csharp
Regex date = Regex.Create(arena, @"(\d{4})-(\d\d)-(\d\d)");
RegexMatch m = date.Match("released on 2026-11-24, at last");
Check("a match and its groups", m.Success && m.Index == 12
    && Is(m.Value, "2026-11-24") && Is(m.Groups[1].Value, "2026")
    && Is(m.Groups[3].Value, "24"));
```

What the match holds:

```text
"released on 2026-11-24, at last"
             ^ m.Index is 12
             2026-11-24      m.Value
             2026            m.Groups[1].Value
                     24      m.Groups[3].Value
m.Success is true
```

`Check` and `Is` are the sample's own helpers: the condition holds, and the span holds that text.
Two things differ from .NET's `new Regex(pattern)`:

- **The pattern is compiled into an [arena](../../concepts/glossary.html#arena)** that you pass:
  a block of memory that the program frees all at once. Keep the `Regex` and match with it as
  often as you like. There are no static shortcuts such as `Regex.IsMatch(text, pattern)`.
- **Matching allocates nothing.** A `RegexMatch` is a `ref struct`, and `Value` and each group's
  `Value` are spans: slices of the text you searched, not new strings.

Because a match refers to the text, it lives only as long as that span does. To keep a match's
text, copy it, for example with `Str.Format(arena, $"{m.Value}")`.

In the examples below, `R(pattern)` is the sample's shorthand for
`Regex.Create(arena, pattern)`.

## What a pattern can contain

| Supported | Not supported |
|---|---|
| Literals; escapes `\t \n \r \f \v \e \0 \xHH \uHHHH`, and `\` before punctuation | Backreferences (`\1`) |
| `.` (anything but `\n`); classes `[abc]`, `[a-z]`, `[^...]` | Lookahead and lookbehind: `(?=...)`, `(?<=...)` and their negations |
| `\d \w \s` and `\D \W \S`, ASCII only: `\d` is `[0-9]`, `\w` is `[A-Za-z0-9_]` | `\d`, `\w`, `\s` for other scripts |
| Anchors `^`, `$` (also before a final `\n`), `\A`, `\z`, `\Z`, `\b`, `\B` | Atomic groups |
| `(...)` captures, up to 15 groups; `(?:...)` doesn't capture | Groups named by a number: `(?<2>...)` |
| `(?<name>...)` and `(?'name'...)`, names of ASCII letters, digits and `_` | Inline options such as `(?i)` |
| Alternatives, with a vertical bar between them | |
| `*`, `+`, `?`, `{n}`, `{n,}`, `{n,m}`, each lazy with a `?` after it | |
| Options `IgnoreCase` (ASCII letters), `Multiline`, `Singleline` | `IgnoreCase` for letters outside ASCII |

A `{` that doesn't start a count is a literal `{`, as in .NET. A pattern that uses a construct
from the right-hand column is refused when it is created (see
[Invalid patterns](#what-they-cant)). The two ASCII limits are not refused, they just don't
match: `\d` doesn't match a digit of another script, and `IgnoreCase` doesn't pair `é` with `É`.

When several matches start at the same place, you get the one .NET's engine finds first: `a|ab`
matches `a`, a greedy quantifier takes as much as it can and a lazy one as little.

## Every match

`foreach` over `Matches` goes through every match, left to right, without overlaps. Here it adds
up the numbers in a text, and `total` ends as 60:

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

After an empty match the search moves on one character, so the loop always ends. `NextMatch`
goes from one match to the next by hand, and `Count` counts the matches.

## Replace

`Replace` takes .NET's replacement patterns, and writes the result as a new string in the arena
you pass:

<!-- sample: samples/Patterns.cs replace -->
```csharp
string? swapped = date.Replace(arena,
    "on 2026-11-25 and 2025-01-02", "$3/$2/$1");
// "on 25/11/2026 and 02/01/2025"
```

| In the replacement | Stands for |
|---|---|
| `$1`, `${1}` | group 1 (empty if it didn't take part) |
| `${name}` | the group named `name` |
| `$&` | the whole match |
| `` $` ``, `$'` | the input before the match, after it |
| `$+` | the last group |
| `$_` | the whole input |
| `$$` | a `$` |

Anything else after a `$`, such as `$x` or a group the pattern doesn't have, is kept as it is, as
.NET does. A last argument limits how many matches are replaced. Other overloads append to a
`StrBuilder` (the library's string builder) instead, or to a `ScratchText` inside `Arena.Scratch`
(see [scratch memory](../../concepts/glossary.html#scratch-memory)).

For a replacement that depends on the match, pass a function, as with .NET's `MatchEvaluator`.
It appends what replaces each match to the builder it is given, so nothing is allocated per
match:

<!-- sample: samples/Patterns.cs evaluator -->
```csharp
// A MatchEvaluator: appends what replaces each match.
static void Doubled(RegexMatch match, StrBuilder output)
{
    Str.TryParse(match.Value, out long number);
    output.Append(2 * number);
}
```

<!-- sample: samples/Patterns.cs evaluator-use -->
```csharp
string? doubled = R(@"\d+").Replace(arena, "3 apples, 12 pears", &Doubled);
```

`doubled` is `"6 apples, 24 pears"`.

## Split

`Split` gives the pieces of the input between matches. They are slices of the input, so it
allocates nothing:

<!-- sample: samples/Patterns.cs split -->
```csharp
int fields = 0;
foreach (ReadOnlySpan<char> field in R(@"\s*,\s*").Split("a , b,c,,d"))
    fields++;           // "a", "b", "c", "", "d"
```

As in .NET:

- The text of each group that took part in a match comes between the pieces around it:
  splitting `1-2+3` on `(-)|(\+)` gives `1`, `-`, `2`, `+`, `3`.
- A count above 0 limits the number of pieces; the last one is the rest of the input.

## Name the groups

A group can have a name, which `Groups[...]` and `${...}` take in place of its number:

<!-- sample: samples/Patterns.cs named -->
```csharp
Regex stamp = R(@"(?<year>\d{4})-(?<month>\d\d)");
RegexMatch when = stamp.Match("since 2026-11");
ReadOnlySpan<char> year = when.Groups["year"].Value;     // "2026"
string? swappedNamed = stamp.Replace(arena, "2026-11", "${month}/${year}");
```

`swappedNamed` is `"11/2026"`.

- Named groups are numbered as .NET numbers them: after all the unnamed ones, in the order their
  names first appear. In `(?<y>\d)(\d)` the unnamed group is 1 and `y` is 2.
- Two groups with the same name are one group, which holds what the last of them to match
  captured.
- `GroupNumberFromName` and `GroupNameFromNumber` go from one to the other. The second gives
  null for a group without a name, where .NET gives its number as text.

## Options

Options go in a `RegexOptions` argument:

<!-- sample: samples/Patterns.cs options -->
```csharp
var hello = Regex.Create(arena, "hello", RegexOptions.IgnoreCase);
Check("IgnoreCase", hello.Match("Say HeLLo").Index == 4);
```

| Option | Effect |
|---|---|
| `IgnoreCase` | ASCII letters match either case |
| `Multiline` | `^` and `$` match at every line |
| `Singleline` | `.` matches `\n` too |

<a id="what-they-cant"></a>

## Invalid patterns

`Regex.Create` throws when it can't use a pattern:

| Pattern | `Regex.Create` throws |
|---|---|
| a construct it doesn't have: a backreference, lookaround, an atomic group, a group named by a number, an inline option | `ArgumentException` |
| a syntax error, such as `(abc` | `System.Text.RegularExpressions.RegexParseException` |

A throw ends the program unless a [`Catch.Run`](../../concepts/glossary.html#catch.run), this
library's replacement for `try`/`catch`, is waiting for it (see
[Recover from errors](../errors/recover-from-errors.html)). The exception's `Offset` is where the
parser detected the error: for `(abc` that's 4, the end of the pattern.

For a pattern from a user, `TryCreate` returns false and the reason instead. Its position points
back to the problem, here the opening parenthesis at 0:

<!-- sample: samples/Patterns.cs errors -->
```csharp
bool valid = Regex.TryCreate(arena, "(abc", RegexOptions.None,
    out Regex _, out string? error, out int position);
Check("TryCreate gives the reason",
    !valid && error == "missing )" && position == 0);
```

## Why it can't hang

.NET's engine backtracks: when one way of matching fails it tries the next, and some patterns
have exponentially many ways. This one runs every way at once, one character at a time (a Pike
VM). A match takes time proportional to the text's length times the pattern's size, whatever
the pattern, so no `matchTimeout` is needed:

<!-- sample: samples/Patterns.cs linear -->
```csharp
// A backtracking engine tries 2^40 ways to split the a's before it
// gives up; this one looks at each character once per instruction.
string aaa = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
Check("no catastrophic backtracking",
    !Regex.Create(arena, "(a+)+b").IsMatch(aaa));
```

That's also why backreferences and lookaround are missing: they need backtracking.

## Differences from .NET

| .NET | Here |
|---|---|
| `new Regex(pattern)`, `Regex.IsMatch(text, pattern)` | `Regex.Create(arena, pattern)`, kept and reused; there are no static shortcuts |
| `Match`, a class; `m.Value` a new string | `RegexMatch`, a `ref struct`; `m.Value` a span of your text |
| `\d`, `\w`, `\s` and `IgnoreCase` know every script | ASCII only: `\d` is `[0-9]` |
| backreferences, lookaround, atomic groups, `(?i)` | refused with a reason ([above](#what-they-cant)) |
| backtracking, `matchTimeout` | linear time, so no timeout is needed ([why](#why-it-cant-hang)) |
| an invalid pattern throws `RegexParseException` | `Regex.Create` throws it too; `TryCreate` returns the reason |
| `GroupNameFromNumber` of an unnamed group gives its number as text | it gives null |
| a `Regex` used from many threads | one thread at a time: give each thread its own |

## Limits

- **One thread at a time.** The memory a match works in is part of the compiled `Regex`. Give
  each thread its own `Regex`, from its own arena.
- **15 capturing groups** at most.
- **Deep nesting.** The compiler keeps open groups in scratch memory, not on the stack, so deep
  nesting doesn't overflow even a [fiber](../../concepts/glossary.html#fiber)'s small stack, as
  in .NET. Nesting is limited by scratch memory instead (about 56 bytes per three levels of
  `(?:`): a pattern too big for it still ends the program, as running out of scratch memory does
  anywhere.

See also: the [`Regex` reference](../../reference/regex.html).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- The engine is `lib/Regex.cs`.
- `samples/Patterns.cs` runs every example on this page; run it with `./run.sh Patterns`.
