// Numeric dates, ISO timestamps and durations. Read the input directly so a
// failed TryParse neither allocates substrings nor needs an exception frame.
#nullable enable annotations
using System.Globalization;

namespace System
{
    internal ref struct DateReader
    {
        readonly ReadOnlySpan<char> _text;
        int _at;

        internal DateReader(ReadOnlySpan<char> text)
        {
            _text = text;
            _at = 0;
            Spaces();
        }

        char Peek => _at < _text.Length ? _text[_at] : '\0';
        static bool Digit(char c) => (uint)(c - '0') < 10;
        bool Take(char c)
        {
            if (Peek != c) return false;
            _at++;
            return true;
        }

        bool Spaces()
        {
            int start = _at;
            while (char.IsWhiteSpace(Peek)) _at++;
            return _at != start;
        }

        bool End()
        {
            int start = _at;
            Spaces();
            if (_at == _text.Length) return true;
            _at = start;
            return false;
        }

        // Saturate instead of wrapping an oversized component.
        int ReadNumber(int limit = 10)
        {
            int start = _at, n = 0;
            while (_at - start < limit && Digit(Peek))
            {
                n = n >= 100000000 ? int.MaxValue : n * 10 + Peek - '0';
                _at++;
            }
            return start == _at ? -1 : n;
        }

        bool Word(string word)
        {
            if (word.Length == 0 || word.Length > _text.Length - _at) return false;
            for (int i = 0; i < word.Length; i++)
                if (char.ToUpperInvariant(_text[_at + i]) != char.ToUpperInvariant(word[i]))
                    return false;
            _at += word.Length;
            return true;
        }

        int Month(DateTimeFormatInfo info)
        {
            for (int i = 1; i <= 12; i++)
                if (Word(info.GetMonthName(i)) || Word(info.GetAbbreviatedMonthName(i)))
                    return i;
            return 0;
        }

        bool Calendar(IFormatProvider? provider, out DateTime date)
        {
            date = default;
            int begin = _at;
            int first = ReadNumber(4), second, third;
            int width = _at - begin;
            int year, month, day;
            if (first < 0)
            {
                month = Month(DateTimeFormatInfo.GetInstance(provider));
                if (month == 0 || !Spaces()) return false;
                day = ReadNumber(2);
                Take(',');
                if (!Spaces()) return false;
                width = _at;
                year = ReadNumber(4);
                width = _at - width;
            }
            else
            {
                char sep = Peek;
                if (sep == '-' || sep == '/' || sep == '.')
                {
                    _at++;
                    second = ReadNumber(2);
                    if (!Take(sep)) return false;
                    int start = _at;
                    third = ReadNumber(4);
                    int lastWidth = _at - start;
                    if (width == 4)
                    {
                        year = first;
                        month = second;
                        day = third;
                        if (lastWidth > 2) return false;
                    }
                    else
                    {
                        string pattern = DateTimeFormatInfo.GetInstance(provider).ShortDatePattern;
                        int y = pattern.IndexOf('y'), m = pattern.IndexOf('M'), d = pattern.IndexOf('d');
                        if (lastWidth <= 2 && y < m && y < d)
                        {
                            year = first;
                            month = m < d ? second : third;
                            day = m < d ? third : second;
                        }
                        else
                        {
                            year = third;
                            width = lastWidth;
                            month = d < m ? second : first;
                            day = d < m ? first : second;
                        }
                    }
                }
                else
                {
                    if (!Spaces()) return false;
                    day = first;
                    month = Month(DateTimeFormatInfo.GetInstance(provider));
                    if (month == 0 || !Spaces()) return false;
                    width = _at;
                    year = ReadNumber(4);
                    width = _at - width;
                }
            }
            if (year < 0) return false;
            if (width <= 2) year += year < 50 ? 2000 : 1900;
            if (year < 1 || year > 9999 || month < 1 || month > 12 ||
                day < 1 || day > DateTime.DaysInMonth(year, month)) return false;
            date = new DateTime(year, month, day);
            return true;
        }

        // At least so many digits, and at most two. If not, -1.
        int ReadDigits(int least)
        {
            int start = _at, n = ReadNumber(2);
            return _at - start < least ? -1 : n;
        }

        // iso: after a T, which wants 09:30 and not 9:30, 9 PM or 09:30 AM.
        bool Clock(bool iso, out long ticks, DateTimeFormatInfo? format = null)
        {
            ticks = 0;
            int digits = iso ? 2 : 1, h = ReadDigits(digits);
            if (h < 0 || h > 24) return false;
            int m = 0, s = 0;
            bool minutes = Colon(format);
            if (iso && !minutes) return false;
            if (minutes)
            {
                m = ReadDigits(digits);
                if (m < 0 || m >= 60) return false;
            }
            if (minutes && Colon(format))
            {
                s = ReadDigits(digits);
                if (s < 0 || s >= 60) return false;
                if (Take('.') || Take(','))
                {
                    if (!Digit(Peek)) return false;
                    for (int i = 0; i < 7; i++)
                        ticks = ticks * 10 + (Digit(Peek) ? _text[_at++] - '0' : 0);
                    if (Digit(Peek) && Peek >= '5') ticks++;
                    while (Digit(Peek))
                    {
                        // Midnight at the end of a day requires an exactly
                        // zero fraction, even beyond the precision of a tick.
                        if (h == 24 && Peek != '0') return false;
                        _at++;
                    }
                }
            }
            Spaces();
            bool pm = format != null && Word(format.PMDesignator) || Word("PM");
            if (pm || format != null && Word(format.AMDesignator) || Word("AM"))
            {
                if (iso) return false;
                // 13:00 PM is one o'clock, but there's no 13:00 AM.
                if (h > (pm ? 23 : 12)) return false;
                h = h % 12 + (pm ? 12 : 0);
            }
            else if (!minutes) return false; // 9 PM, but not 9
            if (h == 24 && (m != 0 || s != 0 || ticks != 0)) return false;
            ticks += (h * 3600L + m * 60 + s) * TimeSpan.TicksPerSecond;
            return true;
        }

        // White space may be on both sides of it.
        bool Colon(DateTimeFormatInfo? format)
        {
            int start = _at;
            Spaces();
            if (format != null && Word(format.TimeSeparator) || Take(':'))
            {
                Spaces();
                return true;
            }
            _at = start;
            return false;
        }

        // A time alone: 24:00 is midnight.
        internal bool ReadTime(IFormatProvider? provider, out long ticks)
        {
            if (!Digit(Peek) || !Clock(false, out ticks, DateTimeFormatInfo.GetInstance(provider)) || !End())
            {
                ticks = 0;
                return false;
            }
            ticks %= TimeSpan.TicksPerDay;
            return true;
        }

        internal enum Target { Date, Timestamp, Offset }

        internal bool ReadDate(IFormatProvider? provider, Target target, out DateTime date, out TimeSpan offset, out bool zone)
        {
            date = default;
            offset = default;
            zone = false;
            bool timeOnly = Digit(Peek) && ((_at + 1 < _text.Length && _text[_at + 1] == ':')
                || (_at + 2 < _text.Length && Digit(_text[_at + 1]) && _text[_at + 2] == ':'));
            bool dateOnly = target == Target.Date;
            if (timeOnly && dateOnly) return false;
            DateTime day = default;
            if (!timeOnly && !Calendar(provider, out day)) return false;
            long ticks = day.Ticks;
            // DateOnly accepts an ISO time introduced by T, but no zone.
            bool isoTime = Take('T') || Take('t');
            if (timeOnly || isoTime || (!dateOnly && Spaces() && Digit(Peek)))
            {
                Spaces();
                if (!Clock(isoTime, out long clock)) return false;
                ticks += clock;
                if (ticks > DateTime.MaxValue.Ticks) return false;
            }
            Spaces();
            if (dateOnly)
            {
                if (!End()) return false;
                date = new DateTime(ticks);
                return true;
            }
            if (Take('Z') || Take('z') || Word("GMT"))
                zone = true;
            else if (Peek == '+' || Peek == '-')
            {
                int sign = _text[_at++] == '-' ? -1 : 1;
                int h = ReadNumber(2);
                int m = Take(':') || Digit(Peek) ? ReadNumber(2) : 0;
                if (h < 0 || h > 14 || m < 0 || m > 59 || (h == 14 && m != 0)) return false;
                offset = new TimeSpan(sign * (h * 60L + m) * TimeSpan.TicksPerMinute);
                zone = true;
            }
            if (!End()) return false;
            // For a time without a date, DateTimeOffset uses today's date
            // in the supplied offset. DateTime uses the host's date.
            if (timeOnly)
                ticks += target == Target.Offset && zone
                    ? DateTime.UtcNow.AddTicks(offset.Ticks).Date.Ticks
                    : DateTime.Today.Ticks;
            date = new DateTime(ticks);
            return true;
        }

        internal bool Duration(IFormatProvider? provider, out TimeSpan value, out bool overflow)
        {
            value = default;
            overflow = false;
            bool negative = Take('-');
            int days = 0, hours = 0, minutes = 0, seconds = 0, fraction = 0;
            int first = ReadNumber(int.MaxValue);
            if (first < 0) return false;
            if (End())
                days = first;
            else
            {
                bool hasDays = Take('.');
                if (hasDays) days = first;
                hours = hasDays ? ReadNumber() : first;
                if (!Take(':')) return false;
                minutes = ReadNumber();
                if (Take(':'))
                {
                    seconds = ReadNumber();
                    // A third colon denotes d:hh:mm:ss. Three fields can
                    // also be d:hh:mm when h:mm:ss would be out of range.
                    if (!hasDays && (Peek == ':' || (hours > 23 && End())))
                    {
                        days = hours;
                        hours = minutes;
                        minutes = seconds;
                        seconds = Take(':') ? ReadNumber() : 0;
                    }
                    if (Take('.') || (Peek != '\0' && Word(DateTimeFormatInfo.GetInstance(provider)._timeSpanDecimalSeparator)))
                    {
                        if (!Digit(Peek)) return false;
                        int start = _at;
                        fraction = ReadNumber(int.MaxValue);
                        int digits = _at - start;
                        // .NET allows extra digits when the fraction has
                        // leading zeroes. Round once, at the eighth digit.
                        // The TimeSpan tokenizer limits each component to 28 bits.
                        if (fraction > 0x0FFFFFFF || (digits > 7 && _text[start] != '0'))
                        {
                            overflow = true;
                            return false;
                        }
                        while (digits < 7) { fraction *= 10; digits++; }
                        while (digits > 8 && fraction != 0) { fraction /= 10; digits--; }
                        if (digits == 8) fraction = (fraction + 5) / 10;
                    }
                }
                if (!End() || hours < 0 || minutes < 0 || seconds < 0) return false;
            }
            if (days > 10675199 || hours > 23 || minutes > 59 || seconds > 59)
            {
                overflow = true;
                return false;
            }
            ulong ticks = (ulong)days * TimeSpan.TicksPerDay +
                (ulong)((hours * 3600L + minutes * 60 + seconds) * TimeSpan.TicksPerSecond + fraction);
            if (ticks > (negative ? 1UL << 63 : long.MaxValue))
            {
                overflow = true;
                return false;
            }
            value = new TimeSpan(negative ? unchecked(-(long)ticks) : (long)ticks);
            return true;
        }
    }

    public readonly partial struct TimeOnly
    {
        public static TimeOnly Parse(string s) => Parse(s, null);

        public static TimeOnly Parse(string s, IFormatProvider? provider)
        {
            ArgumentNullException.ThrowIfNull(s);
            return Parse(Number.AsSpan(s), provider);
        }

        public static TimeOnly Parse(ReadOnlySpan<char> s, IFormatProvider? provider = null)
        {
            if (TryParse(s, provider, out TimeOnly result)) return result;
            throw new FormatException("String '" + s.ToString() + "' was not recognized as a valid TimeOnly.");
        }

        public static bool TryParse(string? s, out TimeOnly result) =>
            TryParse(Number.AsSpan(s), null, out result);

        public static bool TryParse(string? s, IFormatProvider? provider, out TimeOnly result) =>
            TryParse(Number.AsSpan(s), provider, out result);

        public static bool TryParse(ReadOnlySpan<char> s, out TimeOnly result) =>
            TryParse(s, null, out result);

        public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, out TimeOnly result)
        {
            bool ok = new DateReader(s).ReadTime(provider, out long ticks);
            result = new TimeOnly(ticks);
            return ok;
        }
    }

    public readonly partial struct DateOnly
    {
        public static DateOnly Parse(string s) => Parse(s, null);

        public static DateOnly Parse(string s, IFormatProvider? provider)
        {
            ArgumentNullException.ThrowIfNull(s);
            return Parse(Number.AsSpan(s), provider);
        }

        public static DateOnly Parse(ReadOnlySpan<char> s, IFormatProvider? provider = null)
        {
            if (TryParse(s, provider, out DateOnly result)) return result;
            throw new FormatException("String '" + s.ToString() + "' was not recognized as a valid DateOnly.");
        }

        public static bool TryParse(string? s, out DateOnly result) =>
            TryParse(Number.AsSpan(s), null, out result);

        public static bool TryParse(string? s, IFormatProvider? provider, out DateOnly result) =>
            TryParse(Number.AsSpan(s), provider, out result);

        public static bool TryParse(ReadOnlySpan<char> s, out DateOnly result) =>
            TryParse(s, null, out result);

        public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, out DateOnly result)
        {
            result = default;
            if (!new DateReader(s).ReadDate(provider, DateReader.Target.Date, out DateTime date, out _, out _)) return false;
            result = FromDateTime(date);
            return true;
        }
    }

    public readonly partial struct DateTime
    {
        public static DateTime Parse(string s) => Parse(s, null);

        public static DateTime Parse(string s, IFormatProvider? provider)
        {
            ArgumentNullException.ThrowIfNull(s);
            return Parse(Number.AsSpan(s), provider);
        }

        public static DateTime Parse(ReadOnlySpan<char> s, IFormatProvider? provider = null)
        {
            if (TryParse(s, provider, out DateTime result)) return result;
            throw new FormatException("String '" + s.ToString() + "' was not recognized as a valid DateTime.");
        }

        public static bool TryParse(string? s, out DateTime result) =>
            TryParse(Number.AsSpan(s), null, out result);

        public static bool TryParse(string? s, IFormatProvider? provider, out DateTime result) =>
            TryParse(Number.AsSpan(s), provider, out result);

        public static bool TryParse(ReadOnlySpan<char> s, out DateTime result) =>
            TryParse(s, null, out result);

        public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, out DateTime result)
        {
            result = default;
            if (!new DateReader(s).ReadDate(provider, DateReader.Target.Timestamp, out DateTime date, out TimeSpan offset, out bool zone))
                return false;
            if (!zone)
            {
                result = date;
                return true;
            }
            long utc = date.Ticks - offset.Ticks;
            // Parsing checks the local result instead of clamping it as
            // ToLocalTime does. A first-day underflow wraps within day one.
            long local = utc + TimeZoneInfo.LocalOffsetFromUtc(utc, out bool ambiguous);
            if (date.Ticks < TicksPerDay && local < 0) local += TicksPerDay;
            if ((ulong)local > (ulong)MaxValue.Ticks) return false;
            result = new DateTime(local, DateTimeKind.Local, ambiguous);
            return true;
        }
    }

    public readonly partial struct DateTimeOffset
    {
        public static DateTimeOffset Parse(string s) => Parse(s, null);

        public static DateTimeOffset Parse(string s, IFormatProvider? provider)
        {
            ArgumentNullException.ThrowIfNull(s);
            return Parse(Number.AsSpan(s), provider);
        }

        public static DateTimeOffset Parse(ReadOnlySpan<char> s, IFormatProvider? provider = null)
        {
            if (TryParse(s, provider, out DateTimeOffset result)) return result;
            throw new FormatException("String '" + s.ToString() + "' was not recognized as a valid DateTime.");
        }

        public static bool TryParse(string? s, out DateTimeOffset result) =>
            TryParse(Number.AsSpan(s), null, out result);

        public static bool TryParse(string? s, IFormatProvider? provider, out DateTimeOffset result) =>
            TryParse(Number.AsSpan(s), provider, out result);

        public static bool TryParse(ReadOnlySpan<char> s, out DateTimeOffset result) =>
            TryParse(s, null, out result);

        public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, out DateTimeOffset result)
        {
            result = default;
            if (!new DateReader(s).ReadDate(provider, DateReader.Target.Offset, out DateTime date, out TimeSpan offset, out bool zone))
                return false;
            if (!zone) offset = TimeZoneInfo.Local.GetUtcOffset(date);
            if ((ulong)(date.Ticks - offset.Ticks) > (ulong)DateTime.MaxValue.Ticks) return false;
            result = new DateTimeOffset(date.Ticks, offset);
            return true;
        }
    }

    public readonly partial struct TimeSpan
    {
        public static TimeSpan Parse(string s) => Parse(s, null);

        public static TimeSpan Parse(string s, IFormatProvider? provider)
        {
            ArgumentNullException.ThrowIfNull(s);
            return Parse(Number.AsSpan(s), provider);
        }

        public static TimeSpan Parse(ReadOnlySpan<char> s, IFormatProvider? provider = null)
        {
            if (new DateReader(s).Duration(provider, out TimeSpan result, out bool overflow)) return result;
            if (overflow)
                throw new OverflowException("The TimeSpan string '" + s.ToString() + "' could not be parsed because at least one of the numeric components is out of range or contains too many digits.");
            throw new FormatException("String '" + s.ToString() + "' was not recognized as a valid TimeSpan.");
        }

        public static bool TryParse(string? s, out TimeSpan result) =>
            TryParse(Number.AsSpan(s), null, out result);

        public static bool TryParse(string? s, IFormatProvider? provider, out TimeSpan result) =>
            TryParse(Number.AsSpan(s), provider, out result);

        public static bool TryParse(ReadOnlySpan<char> s, out TimeSpan result) =>
            TryParse(s, null, out result);

        public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, out TimeSpan result)
        {
            return new DateReader(s).Duration(provider, out result, out _);
        }
    }
}
