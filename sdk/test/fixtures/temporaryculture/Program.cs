using System;
using System.Globalization;

static class Program
{
    // docs:price
    static void PrintPrice(CultureInfo culture, DateTime day, decimal price)
    {
        using var scope = Temporary.Open();
        Console.WriteLine(day.ToString("D", culture));
        Console.WriteLine(price.ToString("N2", culture));
    }
    // docs:end

    // docs:numbers
    static void PrintNumbers(CultureInfo german, CultureInfo hindi)
    {
        using var scope = Temporary.Open();
        Console.WriteLine(1234567.891.ToString("N2", german));
        Console.WriteLine(1234.5m.ToString("C", german));
        Console.WriteLine(12345678.ToString("N0", hindi));
    }
    // docs:end

    // docs:date
    static void PrintDate(DateTime day, string format, CultureInfo culture)
    {
        using var scope = Temporary.Open();
        Console.WriteLine(day.ToString(format, culture));
    }
    // docs:end

    // docs:current
    static void PrintCurrent(string word, double number)
    {
        using var scope = Temporary.Open();
        Console.WriteLine(word.ToUpper());
        Console.WriteLine(number.ToString("G"));
    }
    // docs:end

    // docs:invariant
    static void PrintInvariant(double number)
    {
        using var scope = Temporary.Open();
        Console.WriteLine(number.ToString("N1", CultureInfo.InvariantCulture));
    }
    // docs:end

    // docs:casing
    static void PrintCase(CultureInfo turkish)
    {
        using var scope = Temporary.Open();
        Console.WriteLine("istanbul".ToUpper(turkish));
        Console.WriteLine("ISPARTA".ToLower(turkish));
        Console.WriteLine("istanbul".ToUpperInvariant());
    }
    // docs:end

    // docs:money
    static void PrintMoney(NumberFormatInfo rules, decimal amount)
    {
        using var scope = Temporary.Open();
        Console.WriteLine(amount.ToString("C", rules));
    }
    // docs:end

    static bool ShortDate(DateTime day, DateTimeFormatInfo rules)
    {
        using var scope = Temporary.Open();
        return day.ToString("d", rules) == "05.03.2026";
    }

    static bool LocalRules(DateTime day, CultureInfo culture)
    {
        DateTimeFormatInfo rules = culture.DateTimeFormat;
        using var scope = Temporary.Open();
        return day.ToString("d", rules) == "05.03.2026";
    }

#if REJECT
    static string saved;
    static void BadSave(DateTime day, CultureInfo culture)
    {
        using var scope = Temporary.Open();
        saved = day.ToString("D", culture);
    }

    static string BadReturn(decimal amount, NumberFormatInfo rules)
    {
        using var scope = Temporary.Open();
        return amount.ToString("C", rules);
    }

    static string BadCase(string input, CultureInfo culture)
    {
        using var scope = Temporary.Open();
        return input.Trim().ToUpper(culture);
    }

    static void BadProvider(double number, IFormatProvider provider)
    {
        using var scope = Temporary.Open();
        Console.WriteLine(number.ToString("N1", provider));
    }

    static void BadDate(DateTime day, IFormatProvider provider)
    {
        using var scope = Temporary.Open();
        Console.WriteLine(day.ToString("D", provider));
    }

    static void BadMixed(double number, CultureInfo culture, IFormatProvider other, bool useOther)
    {
        IFormatProvider rules = useOther ? other : culture;
        using var scope = Temporary.Open();
        Console.WriteLine(number.ToString("N2", rules));
    }

    static void BadSet(CultureInfo culture)
    {
        using var scope = Temporary.Open();
        CultureInfo.CurrentCulture = culture;
    }
#endif

    static int Main()
    {
        // docs:setup
        var german = CultureInfo.GetCultureInfo("de-DE");
        var day = new DateTime(2026, 3, 5, 14, 7, 9);
        // docs:end
        // docs:others
        var hindi = CultureInfo.GetCultureInfo("hi-IN");
        var japanese = CultureInfo.GetCultureInfo("ja-JP");
        var french = CultureInfo.GetCultureInfo("fr-FR");
        var american = CultureInfo.GetCultureInfo("en-US");
        // docs:end
        // docs:rules
        var rules = new NumberFormatInfo
        {
            NumberDecimalSeparator = ",",
            NumberGroupSeparator = ".",
            CurrencySymbol = "₺",
            CurrencyDecimalSeparator = ",",
            CurrencyGroupSeparator = ".",
            CurrencyPositivePattern = 2,
            CurrencyNegativePattern = 1
        };
        // docs:end
        // docs:clone
        var mine = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        mine.NumberFormat.NumberDecimalSeparator = ",";
        mine.DateTimeFormat.ShortDatePattern = "dd.MM.yyyy";
        // docs:end
        // docs:set
        var previous = CultureInfo.CurrentCulture;
        var turkish = CultureInfo.GetCultureInfo("tr-TR");
        CultureInfo.CurrentCulture = turkish;
        // docs:end
        long before = 0;
        for (int i = 0; i <= 100; i++)
        {
            // docs:prices
            PrintPrice(german, day, 1234.5m);
            PrintPrice(german, day.AddDays(1), 1250m);
            // docs:end
            // docs:locales
            PrintNumbers(german, hindi);
            PrintDate(day, "D", japanese);
            PrintDate(day, "d", french);
            PrintDate(day, "g", american);
            // docs:end
            // docs:parse
            double value = double.Parse("1.234,5", german);
            // docs:end
            if (value != 1234.5) return 1;
            PrintCurrent("i", 1.5);
            PrintInvariant(value);
            PrintCase(turkish);
            PrintMoney(rules, 1234.5m);
            PrintMoney(rules, -5m);
            PrintPrice(mine, day, 3.25m);
            PrintDate(day, "d", mine);
            if (!ShortDate(day, mine.DateTimeFormat) || !LocalRules(day, mine)) return 2;
            if (i == 0) before = GC.GetTotalAllocatedBytes();
        }
        CultureInfo.CurrentCulture = previous;
        return GC.GetTotalAllocatedBytes() == before ? 0 : 3;
    }
}
