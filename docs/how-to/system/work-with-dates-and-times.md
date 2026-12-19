---
title: Work with dates and times
index: 6
---

# Work with dates and times

A shop opens at 09:00. A customer placed an order at 09:00 in Oslo.
The cook took nine minutes. Each statement involves time, but they answer
different questions.

- **When does the shop open each day?** `TimeOnly` stores the clock reading.
- **On which day is the shop closed?** `DateOnly` stores a calendar date.
- **Which order came first, even across cities?** Record a date and time
  with its offset from UTC using `DateTimeOffset`. For a future local
  appointment, keep the time zone as well. Its offset can change.
- **How long did preparation take?** `TimeSpan` represents a duration.

The table uses the same date and clock reading so you can see what
information each .NET type keeps in zero mode.

```text
  DateOnly  2026-12-24            a day, no time            (days since 0001-01-01)
  TimeOnly             22:30      a time of day, no date    (ticks since midnight)
  DateTime  2026-12-24 22:30      both, and a Kind:         (ticks of 100 ns)
                                  Utc, Local or Unspecified
  DateTimeOffset
            2026-12-24 22:30 +03:00
                                  both, and its offset from UTC: one instant
  TimeSpan  1.02:03:04.5          a length of time          (ticks of 100 ns)
```

Coming from .NET, two things differ:

- **Parsing covers common formats.** Use [Parse and TryParse](#read-a-date-from-text) for numeric
  dates, ISO timestamps and durations. `ParseExact` and `TimeOnly.Parse` are unavailable.
- **No time zone database.** `FindSystemTimeZoneById` knows only UTC and the local zone (see
  [What's different from .NET](#whats-different-from.net)).

`samples/Dates.cs` runs most examples on this page, `samples/Dice.cs` the ones with `Clock`.

## Build dates and do arithmetic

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

`AddMonths` keeps the day where it can and moves it back where it can't (January 31 plus a month is
February 28), and a date out of range throws `ArgumentOutOfRangeException` with .NET's message.
`DateTime`, `DateOnly` and `TimeOnly` are values of 8 bytes or less, so nothing here allocates.

## Format them

`ToString` and `TryFormat` take .NET's standard formats (`"o"`, `"s"`, `"R"`, `"d"`, ...) and custom
patterns (`"yyyy-MM-dd HH:mm"`), in the current culture, which is the invariant one unless the
program sets another:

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

`ToString` allocates a new string, as `new` does: it is never freed, unless an
[object scope](../../concepts/memory.html#ordinary-objects-in-an-arena) is open, which puts it in
that arena. In a loop, use `TryFormat` into a span, or a hole, which formats straight into the
output: `Console.WriteLine($"{t:yyyy-MM-dd}")` or `Str.Format(arena, $"{t:o}")`. A format .NET
refuses throws the same `FormatException`.

A `DateTimeFormatInfo` of your own changes the names, patterns, separators and AM/PM designators
that `ToString` uses ("o", "r", "s" and "u" stay the same everywhere, as in .NET):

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

A built-in culture brings its own: `day.ToString("D", CultureInfo.GetCultureInfo("de-DE"))` gives
the same `Donnerstag, 5. März 2026` (see
[Built-in cultures](../text/use-cultures-and-sort-text.html#built-in-cultures)).

## Offsets: one instant, anywhere

A `DateTime` is a clock reading; a `DateTimeOffset` is a reading and how far it is from UTC, so it
names one instant. Two are equal when they are the same instant, whatever their offsets:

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

## Dates without times, times without dates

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

## Lengths of time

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

The `From*` overloads that take integers (.NET 9's) are exact; the ones that take a `double` truncate
to a tick, as in .NET.

## Read a date from text

Use `TryParse` for user input. It returns false and sets the result to its default value
when the input is invalid. Use `Parse` when invalid text should throw.

<!-- sample: samples/DateParsing.cs parse-date -->
```csharp
DateOnly day = DateOnly.Parse("2024-02-29");
DateTimeOffset instant = DateTimeOffset.Parse("2024-02-29T10:45:00+02:00");
TimeSpan duration = TimeSpan.Parse("1.02:03:04.005");
bool valid = DateTime.TryParse("2024-02-29T08:45:00Z", out var local);
```

A timestamp without a zone gives a `DateTime` with `Kind` set to `Unspecified`. A trailing
`Z` or numeric offset converts the instant to local time. Use `DateTimeOffset` to keep the
supplied offset. Without one, it uses the local offset on that date.

The parsers accept ISO dates, numeric dates in the provider's month/day order and dates
such as `1 Dec 2026`. Use a four-digit year for interchange. Durations accept days alone,
`hh:mm` and `[d.]hh:mm:ss[.fffffff]`. These are a subset of .NET's formats. The full range
of culture-specific patterns and the style flags are unavailable.

For dates inside JSON, [the JSON reader](../text/read-and-write-json.html#dates) applies
the JSON date rules directly, including preserving UTC for a trailing `Z`.

## Measure how long something takes

`Stopwatch` works as in .NET:

<!-- sample: samples/Dates.cs stopwatch -->
```csharp
Stopwatch watch = Stopwatch.StartNew();
long sum = 0;
for (int i = 0; i < 100_000; i++)
    sum += i;
watch.Stop();
TimeSpan took = watch.Elapsed;
```

Its ticks are nanoseconds on every target (`Stopwatch.Frequency` is 1,000,000,000), so code that
divides by `Frequency` gives the right answer, and code that takes them for `TimeSpan` ticks
(100 ns) doesn't: use `Elapsed` or `GetElapsedTime` for a `TimeSpan`. It reads the monotonic clock, which
only moves forward: changing the time of day doesn't affect it.

Underneath is `Clock.Monotonic` (`lib/Clock.cs`), a `long` count of nanoseconds that you can read
yourself, with no object at all:

<!-- sample: samples/Dice.cs time -->
```csharp
long start = Clock.Monotonic;
long sum = 0;
for (int i = 0; i < 1_000_000; i++)
    sum += Opaque(i);
long elapsed = Clock.Monotonic - start; // nanoseconds
```

The resolution depends on the target: well under a microsecond on Linux, macOS, Windows and UEFI,
about a millisecond on DOS, and a sixtieth of a second on the C64. Measure something that takes long
enough, or repeat it.

`TimeProvider.System` is here too, with `GetUtcNow`, `GetTimestamp` and `CreateTimer`, and a
`TimeProvider` of your own can stand in for the clock in tests: see
[Use another clock](../concurrency/use-async-and-await.html#use-another-clock).

## The date on a small target: Clock and CalendarTime

`DateTime` brings .NET's calendar code and, once you format it, .NET's formatting. On a target where
every kilobyte counts, such as the C64 or a microcontroller, `lib/Clock.cs` has a smaller way to the
date: `Clock.UnixSeconds` and `Clock.UnixMilliseconds` count from 1970-01-01 00:00 UTC, and
`Clock.UtcNow` turns the time into a `CalendarTime`, a struct with the year, month, day, time of day
and day of the week as fields:

<!-- sample: samples/Dice.cs calendar -->
```csharp
CalendarTime now = Clock.UtcNow;
var text = StrBuilder.Create(arena);   // such as 2026-11-22 18:05:09
text.Append($"{now.Year}-{now.Month:D2}-{now.Day:D2} ");
text.Append($"{now.Hour:D2}:{now.Minute:D2}:{now.Second:D2}");
```

`CalendarTime.FromUnixMilliseconds` and `ToUnixMilliseconds` convert in both directions, for any time
from year 1 to 9999. There are no time zones: the time is UTC, except on DOS and UEFI, where it is
whatever the PC's clock says, which is usually local time. The C64 has no date: both its clocks
count sixtieths of a second from when the machine was switched on. Anywhere else, `DateTime` is the
one to use: it does the same and much more, with .NET's names.

## Time zones and local time

`DateTime.Now`, `ToLocalTime` and `DateTimeOffset.Now` use the system's time zone, through the C
library's `localtime_r`, which knows the zone and its daylight saving rules for any year. A custom
zone with a fixed offset converts like any other:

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

```text
  target                             local time comes from
  ---------------------------------  ------------------------------------------
  Linux, macOS, iOS, Android         the tz database, through localtime_r
                                     (Id: TZ, or where /etc/localtime points)
  Windows                            the system's settings (Id: TZ or "Local")
  WebAssembly, DOS, UEFI, C64,       nothing: local time is UTC
  microcontrollers
```

Ambiguous and skipped local times (when the clocks go back or forward) count as standard time, and
old local mean times are rounded to whole minutes, both as .NET does. On DOS and UEFI the clock is the
PC's, which usually keeps local time, so there `UtcNow` is really local time.

## What's different from .NET

- **No time zone database.** `FindSystemTimeZoneById` knows `"UTC"` and the local zone's Id; any
  other Id throws `TimeZoneNotFoundException`. `CreateCustomTimeZone` makes zones with a fixed
  offset, without adjustment rules.
- **On Windows** the local zone's Id and names are `TZ` or `"Local"`, not Windows' zone names, and
  dates before 1970 or after 3000 take the offset at that end.
- **No `Calendar` overloads** (the calendar is always the Gregorian one), no `IConvertible`, and no
  serialization.
- **No `ParseExact`, and no `TimeOnly.Parse`.** `Parse` and `TryParse` read the common formats:
  see [Read a date from text](#read-a-date-from-text).
- **`Stopwatch` ticks are nanoseconds** on every target, as .NET's are on Linux (on Windows .NET's
  are 100 ns): read `Stopwatch.Frequency` rather than assume either.

`scripts/datetime-check/check-datetime.sh` compares all of this with .NET's over millions of values,
in nine time zones.
