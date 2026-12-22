---
title: Work with dates and times
index: 9
---

# Work with dates and times

This page shows how to build dates, calculate with them, print them, read them from text and convert
between time zones. The types are .NET's own: `DateTime`, `DateTimeOffset`, `DateOnly`, `TimeOnly`
and `TimeSpan`. Most .NET code for dates works unchanged. Two things are missing: `ParseExact`, and
the database of the world's time zones.

To measure how long some code takes, see [Measure how long something takes](measure-time.html).

## Calculate with a date

A film starts on 24 December at 22:30 and lasts three hours. When does it end?

```csharp no-sample
var start = new DateTime(2026, 12, 24, 22, 30, 0);
DateTime end = start.AddHours(3);
Console.WriteLine($"{end:yyyy-MM-dd HH:mm}");
Console.WriteLine($"{end - start}");
```

```text
2026-12-25 01:30
03:00:00
```

`AddHours` returns a new date and leaves `start` as it was. Subtracting two dates gives a
`TimeSpan`, which is a length of time. There is also `AddDays`, `AddMonths` and so on. If the day
doesn't exist in the new month, `AddMonths` moves it back: 31 January plus one month is 28 February.

These types are small values (structs), not objects, so calculating with them uses no extra memory. `Console.WriteLine($"...")`
prints them without creating a string. `Console.WriteLine(end - start)` would create one, 62 bytes that stay in memory until
the program ends.

## Choose the right type

Each type keeps different information:

```text
  DateOnly        2026-12-24                a day, without a time
  TimeOnly                   22:30          a time of day, without a date
  DateTime        2026-12-24 22:30          a day and a time, but not where
  DateTimeOffset  2026-12-24 22:30 +03:00   a day, a time, and how far the
                                            clock is from UTC
  TimeSpan        1.02:03:04.5              a length of time: 1 day, 2 hours,
                                            3 minutes, 4.5 seconds
```

| You want to store | Use |
|---|---|
| the time a shop opens every day | `TimeOnly` |
| the day a shop is closed | `DateOnly` |
| how long something took | `TimeSpan` |
| the moment an order was placed | `DateTimeOffset` |
| a date and time that you only show, or that is always UTC | `DateTime` |

Why not `DateTime` for the order? 09:00 in Oslo and 09:00 in Tokyo are two different moments. A
`DateTime` stores only the 09:00. A `DateTimeOffset` also stores the distance from UTC, the
world's reference time, so you can compare the two:

```csharp no-sample
var oslo = new DateTimeOffset(2026, 6, 1, 9, 0, 0, TimeSpan.FromHours(2));
var tokyo = new DateTimeOffset(2026, 6, 1, 9, 0, 0, TimeSpan.FromHours(9));
Console.WriteLine(tokyo < oslo);
Console.WriteLine($"{oslo - tokyo}");
```

```text
True
07:00:00
```

For an appointment in the future, save the time zone too. A country can change its distance from
UTC before the day comes.

## Print a date

Put the format after a colon inside `$"..."`, or pass it to `ToString`. Both .NET's one-letter
formats and your own patterns work. In the examples below, `t` is 5 March 2026, 14:07:09 and 45
milliseconds. `Is(name, actual, expected)` is the sample's own check that the second value equals
the third, so the last text on each line is what you get:

<!-- sample: samples/Dates.cs formats -->
```csharp
Is("round trip", t.ToString("o"), "2026-03-05T14:07:09.0450000");
Is("sortable", t.ToString("s"), "2026-03-05T14:07:09");
Is("RFC 1123", t.ToString("R"), "Thu, 05 Mar 2026 14:07:09 GMT");
Is("short date", t.ToString("d"), "03/05/2026");
Is("long date", t.ToString("D"), "Thursday, 05 March 2026");
Is("custom", t.ToString("yyyy-MM-dd HH:mm:ss.fff"), "2026-03-05 14:07:09.045");
Is("names and 12 hours", t.ToString("dddd d MMMM, h:mm tt"),
    "Thursday 5 March, 2:07 PM");
Is("literals", t.ToString("'at' HH\\h"), "at 14h");
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** Each `ToString` makes a new string, 70 to 80 bytes. [Printing many dates](#printing-many-dates) shows how to print without one.

</div>

The program uses the culture in effect. This is the invariant culture, with English names, until the
program sets another one. To print a date in another language, pass one of the
[built-in cultures](../text/use-cultures-and-sort-text.html#built-in-cultures):

```csharp no-sample
var day = new DateTime(2026, 3, 5);
var german = CultureInfo.GetCultureInfo("de-DE");
Console.WriteLine(day.ToString("D", german));
```

```text
Donnerstag, 5. März 2026
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** `GetCultureInfo` leaves 66 bytes behind, although the culture itself is made only once, and `ToString` leaves 70. Get the culture once, and print as in [Printing many dates](#printing-many-dates).

</div>

A letter that isn't a format, such as `"Q"`, throws a `FormatException` with the message
`Input string was not in a correct format.`

### Printing many dates

`ToString` creates a new string. A native Zero program has no garbage collector, so that string
normally stays in memory until the program ends. For a few dates this doesn't matter. In a loop, use
one of these:

- `Console.WriteLine($"{t:yyyy-MM-dd}")` prints the date directly and creates no string.
- `TryFormat` writes the text into a buffer that you reuse.
- `Str.Format(arena, $"{t:o}")` creates the string in an
  [arena](../../concepts/glossary.html#arena), a block of memory that you free yourself when you no
  longer need the text.

This function prints a day in German as often as you like, and creates nothing:

```csharp no-sample
using System;
using System.Globalization;

static class Program
{
    // Looked up once, used by every call.
    static readonly CultureInfo s_german =
        CultureInfo.GetCultureInfo("de-DE");

    static void PrintDay(DateTime day)
    {
        Span<char> text = stackalloc char[64];
        if (day.TryFormat(text, out int length, "D", s_german))
            Console.WriteLine(text[..length]);
    }

    static void Main()
    {
        var day = new DateTime(2026, 3, 5);
        for (int i = 0; i < 3; i++)
            PrintDay(day.AddDays(i));
    }
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
open System
open System.Globalization

// Looked up once, used by every call.
let german = CultureInfo.GetCultureInfo("de-DE")

[<Safety "nothing leaves the block">]
let printDay (work: Arena) (day: DateTime) =
    arena work {
        Console.WriteLine(day.ToString("D", german))
    }   // the string is freed here

let work = Arena.Create(4096un) // made once
let day = DateTime(2026, 3, 5)
for i in 0 .. 2 do
    printDay work (day.AddDays(float i))
```

```text
Donnerstag, 5. März 2026
Freitag, 6. März 2026
Samstag, 7. März 2026
```

100 calls left 0 bytes behind. <span class="lang-text" data-lang="csharp">`stackalloc char[64]` is a small buffer that disappears when
the function returns. If the text is longer than the buffer, `TryFormat` returns `false`.</span><span class="lang-text" data-lang="fsharp">The
string goes into the arena `work`, a block of memory, and is freed at the end of `arena work { }`. Calls that use the same arena
must run one after another. Give each thread, and each task or fiber that can wait in the middle,
[an arena of its own](../concurrency/protect-shared-data.html#give-each-thread-its-own-arena).</span>

## Read a date from text

Text from a user can be wrong, so use `TryParse`. It returns `false` for text that isn't a date:

```csharp no-sample
if (DateOnly.TryParse("24 Dec 2026", out DateOnly due))
    Console.WriteLine($"{due:yyyy-MM-dd}");
if (!DateOnly.TryParse("soon", out _))
    Console.WriteLine("That isn't a date.");
```

```text
2026-12-24
That isn't a date.
```

`Parse` is for text that must be right, for example from a file your own program wrote. It throws
when the text is wrong: `String '2026-02-30' was not recognized as a valid DateOnly.`

<!-- sample: samples/DateParsing.cs parse-date -->
```csharp
DateOnly day = DateOnly.Parse("2024-02-29");
DateTimeOffset instant = DateTimeOffset.Parse("2024-02-29T10:45:00+02:00");
TimeSpan duration = TimeSpan.Parse("1.02:03:04.005");
bool valid = DateTime.TryParse("2024-02-29T08:45:00Z", out var local);
```

These formats are accepted:

- ISO dates such as `2024-02-29` and `2024-02-29T08:45:00Z`. Use these to exchange dates with other
  programs.
- Dates with numbers only, in the order of month and day that the culture uses. Write the year with
  four digits.
- Dates such as `1 Dec 2026`.
- For a `TimeSpan`: a number of days (`90`), `hh:mm`, or `[d.]hh:mm:ss[.fffffff]`.

.NET accepts more than this. `ParseExact`, `TimeOnly.Parse`, the style flags and the full set of
culture patterns aren't available.

**What happens to the time zone in the text?** If the text has none, `DateTime.Parse` gives a date
whose `Kind` is `Unspecified`. If the text ends with `Z` (UTC) or an offset such as `+02:00`,
`DateTime.Parse` converts it to local time. To keep the offset from the text, use
`DateTimeOffset.Parse`. For text without an offset, `DateTimeOffset` uses the local one for that
date.

For dates inside JSON, use [the JSON reader](../text/read-and-write-json.html#dates). It follows
JSON's own rules and keeps a trailing `Z` as UTC.

## More with each type

The following pieces come from the `Dates` sample. `Check(name, condition)` states that the
condition is true, and `Is` compares two texts as before.

**`DateTime`.** `DateTimeKind.Utc` marks the date as UTC:

<!-- sample: samples/Dates.cs build -->
```csharp
DateTime landing = new DateTime(1969, 7, 20, 20, 17, 40, DateTimeKind.Utc);
Check("parts", landing.Year == 1969 && landing.Month == 7
    && landing.Day == 20 && landing.Hour == 20 && landing.Minute == 17);
Check("day of the week", landing.DayOfWeek == DayOfWeek.Sunday);
Check("day of the year", landing.DayOfYear == 201);
Check("Kind", landing.Kind == DateTimeKind.Utc);

DateTime later = landing.AddDays(1.5).AddMonths(6);
Is("AddDays, AddMonths", later.ToString("o"), "1970-01-22T08:17:40.0000000Z");
TimeSpan between = new DateTime(2026, 1, 1) - new DateTime(2000, 1, 1);
Check("subtracting gives a TimeSpan", between.Days == 9497);
```

A result outside the years 1 to 9999 throws `ArgumentOutOfRangeException`.

**`DateTimeOffset`.** Two values are equal when they are the same moment, even if their offsets
differ:

<!-- sample: samples/Dates.cs offsets -->
```csharp
DateTimeOffset meeting =
    new DateTimeOffset(2026, 6, 1, 9, 0, 0, TimeSpan.FromHours(3));
Is("with its offset", meeting.ToString("o"),
    "2026-06-01T09:00:00.0000000+03:00");
Is("the same instant in UTC", meeting.ToUniversalTime().ToString("o"),
    "2026-06-01T06:00:00.0000000+00:00");
Check("equal across offsets",
    meeting == meeting.ToOffset(TimeSpan.FromHours(-5)));
Check("Unix seconds", meeting.ToUnixTimeSeconds() == 1780293600
    && DateTimeOffset.FromUnixTimeSeconds(1780293600) == meeting);
```

**`DateOnly` and `TimeOnly`.** Adding hours to a `TimeOnly` can go past midnight. `wrappedDays`
tells you how many times it did:

<!-- sample: samples/Dates.cs dateonly -->
```csharp
DateOnly due = new DateOnly(2026, 12, 24);
Is("a date", due.ToString("o"), "2026-12-24");
Check("days between",
    due.DayNumber - new DateOnly(2026, 11, 28).DayNumber == 26);
TimeOnly start = new TimeOnly(22, 30);
TimeOnly end = start.Add(TimeSpan.FromHours(3), out int wrappedDays);
Check("wraps past midnight", end == new TimeOnly(1, 30) && wrappedDays == 1);
Check("IsBetween across midnight", new TimeOnly(23, 0).IsBetween(start, end));
```

**`TimeSpan`.** `FromHours(1, 30)` takes whole numbers and is exact. `FromHours(1.5)` takes a
`double` and cuts off anything smaller than 100 nanoseconds. Both are as in .NET:

<!-- sample: samples/Dates.cs timespan -->
```csharp
TimeSpan span = new TimeSpan(1, 2, 3, 4, 500);
Is("constant", span.ToString(), "1.02:03:04.5000000");
Is("general", span.ToString("g"), "1:2:03:04.5");
Is("custom", span.ToString("hh\\:mm\\:ss"), "02:03:04");
Check("exact from integers",
    TimeSpan.FromHours(1, 30) == TimeSpan.FromMinutes(90));
Check("multiply", span * 2 == new TimeSpan(2, 4, 6, 9));
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** Only the `ToString` calls in these four examples do, with a new string each time. The calculations create nothing. To print, see [Printing many dates](#printing-many-dates).

</div>

## Time zones and local time

`DateTime.Now`, `DateTimeOffset.Now` and `ToLocalTime` use the time zone of the computer, with its
daylight saving time. That is the only real time zone the program knows, apart from UTC. There is no
database of the others, so asking for one by name throws `TimeZoneNotFoundException`:

```text
The time zone ID 'Asia/Tokyo' was not found on the local computer.
```

You can make a zone with a fixed distance from UTC yourself. It can't have daylight saving time:

<!-- sample: samples/Dates.cs zones -->
```csharp
TimeZoneInfo india = TimeZoneInfo.CreateCustomTimeZone(
    "India", new TimeSpan(5, 30, 0), "India", "India Standard Time");
DateTime noonUtc = new DateTime(2026, 1, 15, 12, 0, 0, DateTimeKind.Utc);
Is("to a zone", TimeZoneInfo.ConvertTime(noonUtc, india).ToString("o"),
    "2026-01-15T17:30:00.0000000");
DateTime inIndia = new DateTime(2026, 1, 15, 17, 30, 0);
Check("and back",
    TimeZoneInfo.ConvertTimeToUtc(inIndia, india) == noonUtc);

TimeSpan local = TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow);
Check("Now is UtcNow plus the local offset",
    Math.Abs((DateTime.Now - DateTime.UtcNow - local).TotalSeconds) < 2);
```

A time zone is an object of 64 bytes. Create it once and keep it, for example in a `static readonly` field. Converting a date
with it creates nothing.

Where the program gets the local time zone:

| Target | Local time |
|---|---|
| Linux, macOS, iOS, Android | the system's time zone. Its `Id` is the value of `TZ`, or the zone that `/etc/localtime` points to |
| Windows | the system's settings. The `Id` is the value of `TZ`, or `"Local"` |
| WebAssembly, DOS, UEFI, C64, microcontrollers | none: local time is the same as UTC |

DOS and UEFI programs read the PC's clock, which usually shows local time. On those two, `UtcNow` is
therefore really the local time.

When the clocks change, one hour happens twice in autumn and one hour is skipped in spring. A local
time in such an hour counts as standard time, as in .NET. Offsets from the time before standard time
zones are rounded to whole minutes, also as in .NET.

## Use your own names and patterns

If no built-in culture fits, fill in a `DateTimeFormatInfo` and pass it to `ToString`:

<!-- sample: samples/CustomFormats.cs dates -->
```csharp
string[] months = { "Januar", "Februar", "März", "April", "Mai", "Juni",
    "Juli", "August", "September", "Oktober", "November", "Dezember", "" };
var german = new DateTimeFormatInfo
{
    ShortDatePattern = "dd.MM.yyyy",
    LongTimePattern = "HH:mm:ss",
    DayNames = new[] { "Sonntag", "Montag", "Dienstag", "Mittwoch",
        "Donnerstag", "Freitag", "Samstag" },
    // Next to a day number .NET uses the genitive names: set both.
    MonthNames = months,
    MonthGenitiveNames = months,
};
var day = new DateTime(2026, 3, 5, 14, 7, 9);
Is("d", day.ToString("d", german), "05.03.2026");
Is("names", day.ToString("dddd, d. MMMM yyyy", german),
    "Donnerstag, 5. März 2026");
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** Create `german` once and keep it in a `static readonly` field. To print dates with it, use `TryFormat` as in [Printing many dates](#printing-many-dates).

</div>

It changes the names, patterns, separators and AM/PM texts. The formats `"o"`, `"r"`, `"s"` and
`"u"` always stay the same, as in .NET, because programs use them to exchange dates.

<a id="the-date-on-a-small-target-clock-and-calendartime"></a>

## Get the date on a very small machine

`DateTime` brings a lot of code with it. On a Commodore 64 or a microcontroller, where every
kilobyte counts, use the smaller `Clock` class. `Clock.UtcNow` gives a `CalendarTime`, a struct with
the year, month, day, time and day of the week as fields:

<!-- sample: samples/Dice.cs calendar -->
```csharp
CalendarTime now = Clock.UtcNow;
var text = StrBuilder.Create(arena);   // such as 2026-11-22 18:05:09
text.Append($"{now.Year}-{now.Month:D2}-{now.Day:D2} ");
text.Append($"{now.Hour:D2}:{now.Minute:D2}:{now.Second:D2}");
```

(`StrBuilder` builds text inside an [arena](../../concepts/glossary.html#arena).)

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** The text stays in the arena until you empty it with `Reset()`. If you only want to print the date, `Console.WriteLine($"{now.Year}-{now.Month:D2}")` creates nothing.

</div>

`Clock.UnixSeconds` and `Clock.UnixMilliseconds` count from 1 January 1970, 00:00 UTC.
`CalendarTime.FromUnixMilliseconds` and `ToUnixMilliseconds` convert between the two for the years 1
to 9999. `CalendarTime` knows no time zones.

The C64 has no date at all: its clock counts from when the machine was switched on.

On all larger machines use `DateTime`. It can do everything `CalendarTime` does, and more.

<a id="whats-different-from-net"></a>
<a id="whats-different-from.net"></a>

## What's different from .NET

- **No `ParseExact` and no `TimeOnly.Parse`.** `Parse` and `TryParse` read the
  [formats listed above](#read-a-date-from-text).
- **No time zone database.** `FindSystemTimeZoneById` knows `"UTC"` and the local zone's `Id`.
  `CreateCustomTimeZone` makes zones with a fixed offset.
- **On Windows**, the local zone's names are not the names Windows uses. Dates before 1970 or after
  3000 use the offset of the nearest year in that range.
- **Only the Gregorian calendar.** The overloads that take a `Calendar` aren't available, and
  neither are `IConvertible` and serialization.
- **`Stopwatch` ticks** are always nanoseconds. See
  [Measure how long something takes](measure-time.html#stopwatch-ticks).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects. `samples/Dates.cs`
runs most examples on this page and `samples/Dice.cs` the one with `Clock`.
`scripts/datetime-check/check-datetime.sh` compares dates with .NET's over millions of values, in
nine time zones.
