#nullable enable
using System;
using System.Globalization;

static class Program
{
    // docs:film
    static void ShowFilm()
    {
        var start = new DateTime(2026, 12, 24, 22, 30, 0);
        DateTime end = start.AddHours(3);
        TimeSpan duration = end - start;
        using var scope = Temporary.Open();
        Console.WriteLine(end.ToString("yyyy-MM-dd HH:mm"));
        Console.WriteLine(duration.ToString());
    }
    // docs:end

    // docs:compare
    static void CompareStarts()
    {
        var oslo = new DateTimeOffset(2026, 6, 1, 9, 0, 0,
            TimeSpan.FromHours(2));
        var tokyo = new DateTimeOffset(2026, 6, 1, 9, 0, 0,
            TimeSpan.FromHours(9));
        Console.WriteLine(tokyo < oslo);
        TimeSpan gap = oslo - tokyo;
        using var scope = Temporary.Open();
        Console.WriteLine(gap.ToString());
    }
    // docs:end

    // docs:formats
    static void PrintDate(DateTime day, CultureInfo culture)
    {
        using var scope = Temporary.Open();
        Console.WriteLine(day.ToString("o"));
        Console.WriteLine(day.ToString("D", culture));
    }
    // docs:end

    // docs:times
    static void PrintMeeting(DateTimeOffset meeting, DateOnly due,
        TimeOnly start, TimeSpan length)
    {
        using var scope = Temporary.Open();
        Console.WriteLine(meeting.ToString("o"));
        Console.WriteLine(meeting.ToUniversalTime().ToString("o"));
        Console.WriteLine(due.ToString("o"));
        Console.WriteLine(start.ToString("HH:mm"));
        Console.WriteLine(length.ToString());
    }
    // docs:end

    // docs:custom
    static void PrintCustom(DateTime day, DateTimeFormatInfo rules)
    {
        using var scope = Temporary.Open();
        Console.WriteLine(day.ToString("d", rules));
        Console.WriteLine(day.ToString("dddd, d. MMMM yyyy", rules));
    }
    // docs:end

    // docs:clock
    static void PrintClock(Arena work, CalendarTime now)
    {
        using var scope = Temporary.Open(work);
        var text = StrBuilder.Create(work);
        text.Append($"{now.Year}-{now.Month:D2}-{now.Day:D2} "
            + $"{now.Hour:D2}:{now.Minute:D2}:{now.Second:D2}");
        Console.WriteLine(text.AsSpan());
    }
    // docs:end

    static void Check(string name, bool ok)
    {
        if (!ok) Console.WriteLine(name);
    }

    static void Is(string name, string actual, string expected)
    {
        if (actual != expected) Console.WriteLine(name);
    }

    static void CheckDates(DateTime t)
    {
        using var scope = Temporary.Open();
        // insert: Dates.cs
    }

#if REJECT
    static string? saved;
    static void BadSave(DateOnly due)
    {
        using var scope = Temporary.Open();
        saved = due.ToString("o");
    }

    static string BadReturn(TimeSpan length)
    {
        using var scope = Temporary.Open();
        return length.ToString();
    }

    static void BadProvider(TimeOnly time, IFormatProvider other)
    {
        using var scope = Temporary.Open();
        Console.WriteLine(time.ToString("t", other));
    }

    static void BadDate(DateTimeOffset date, IFormatProvider other)
    {
        using var scope = Temporary.Open();
        Console.WriteLine(date.ToString("D", other));
    }

    static void BadInterval(TimeSpan length, IFormatProvider other)
    {
        using var scope = Temporary.Open();
        Console.WriteLine(length.ToString("g", other));
    }
#endif

    static int Main()
    {
        // docs:setup
        var german = CultureInfo.GetCultureInfo("de-DE");
        var day = new DateTime(2026, 3, 5, 14, 7, 9, 45);
        // docs:end
        // docs:rules
        string[] months = { "Januar", "Februar", "März", "April", "Mai", "Juni",
            "Juli", "August", "September", "Oktober", "November", "Dezember", "" };
        var rules = new DateTimeFormatInfo
        {
            ShortDatePattern = "dd.MM.yyyy",
            LongTimePattern = "HH:mm:ss",
            DayNames = new[] { "Sonntag", "Montag", "Dienstag", "Mittwoch",
                "Donnerstag", "Freitag", "Samstag" },
            MonthNames = months,
            MonthGenitiveNames = months
        };
        // docs:end
        var meeting = new DateTimeOffset(2026, 6, 1, 9, 0, 0, TimeSpan.FromHours(3));
        var due = new DateOnly(2026, 12, 24);
        var start = new TimeOnly(22, 30);
        var length = TimeSpan.FromHours(3);
        var work = Arena.Create(4096);
        var now = CalendarTime.FromUnixMilliseconds(1772719629045);
        long before = 0;
        for (int i = 0; i <= 100; i++)
        {
            ShowFilm();
            CompareStarts();
            CheckDates(day);
            PrintDate(day, german);
            PrintMeeting(meeting, due, start, length);
            PrintCustom(day, rules);
            PrintClock(work, now);
            if (work.Used != 0) return 1;
            if (i == 0) before = GC.GetTotalAllocatedBytes();
        }
        if (GC.GetTotalAllocatedBytes() != before) return 2;
        unsafe { work.Destroy(); } // SAFETY: all clock text is out of scope.
        return 0;
    }
}
