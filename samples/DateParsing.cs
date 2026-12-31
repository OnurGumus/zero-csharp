// Date and duration parsing in zero mode and against the BCL.
using System;
using System.Globalization;

namespace DateParsingSample;

public static class Program
{
    public static int Main()
    {
        // docs:parse-date
        DateOnly day = DateOnly.Parse("2024-02-29");
        DateTimeOffset instant = DateTimeOffset.Parse("2024-02-29T10:45:00+02:00");
        TimeSpan duration = TimeSpan.Parse("1.02:03:04.005");
        bool valid = DateTime.TryParse("2024-02-29T08:45:00Z", out var local);
        // docs:end
        if (day.Day != 29 || !valid || local.ToUniversalTime() != instant.UtcDateTime)
            return 1;
        if (instant.Offset != TimeSpan.FromHours(2) || duration.Ticks != 937840050000L)
            return 2;
        if (DateOnly.TryParse("2023-02-29", out _) ||
            DateTimeOffset.TryParse("2024-02-29T12:34:56+14:30", out _) ||
            DateTime.TryParse("2024-02-29T12:60", out _) ||
            TimeSpan.TryParse("10675199.02:48:05.4775808", out _))
            return 3;
        if (TimeSpan.Parse("-10675199.02:48:05.4775808") != TimeSpan.MinValue ||
            DateTime.Parse("2024-02-29T12:30:00.1234567").Ticks % TimeSpan.TicksPerSecond != 1234567)
            return 4;
        if (DateOnly.Parse("29 Feb 2024".AsSpan(), CultureInfo.InvariantCulture) != day)
            return 5;
        if (TimeOnly.Parse("9:30 PM") != new TimeOnly(21, 30) || TimeOnly.Parse(" 09:30:15.5 ").Millisecond != 500 ||
            TimeOnly.Parse("24:00") != TimeOnly.MinValue || TimeOnly.TryParse("2024-02-29 09:30", out _) || TimeOnly.TryParse("9", out _))
            return 6;
        return 0;
    }
}
