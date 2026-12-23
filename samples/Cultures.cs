// Test: CultureInfo and NumberFormatInfo: the invariant culture, as .NET
// has it, and the cultures in zerocore's table (CultureData), as .NET with
// ICU gives them; a name outside the table throws CultureNotFoundException
// with .NET's message. Every expected value here is .NET 10's, except that
// CurrentCulture starts as the invariant culture, not the system's.
// Exit code = number of failed checks.
// Build: ./build.sh Cultures

using System;
using System.Globalization;

namespace CulturesSample;

public static class Program
{
    static int s_failures;
    static int s_sectionChecks;
    static int s_sectionFailures;

    static void Section(string section)
    {
        Console.WriteLine($"{(s_sectionFailures == 0 ? "PASS" : "FAIL")} {section} ({s_sectionChecks} checks)");
        s_sectionChecks = 0;
        s_sectionFailures = 0;
    }

    static void Check(string name, bool ok)
    {
        s_sectionChecks++;
        if (!ok)
        {
            s_failures++;
            s_sectionFailures++;
            Console.WriteLine($"  FAIL: {name}");
        }
    }

    // Runs body and returns the message of what it threw, or null.
    static string? Thrown(Action body)
    {
        Exception? e = Catch.Run(body);
        return e?.Message.Replace(Environment.NewLine, "\n"); // "\r\n" on .NET on Windows
    }


    // A provider of the program's own: formatting and parsing ask it nothing
    // and use the invariant culture.
    sealed class MyProvider : IFormatProvider
    {
        public object? GetFormat(Type? formatType) => null;
    }

    // There is no garbage collector, and an object scope (lib/Arena.cs) frees
    // what is made inside it. zerocore's culture caches (the invariant
    // culture, GetCultureInfo's cultures, collation tables, time zones) are
    // kept for the rest of the program, so they must not land in one, even when
    // they are first made inside it. With Arena.DebugChecks on, a static left
    // pointing into the scope would stop the program; the cultures are then used
    // again after the scope, where freed memory would show as wrong answers.
    static void Memory()
    {
        Arena.DebugChecks = true;
        Arena scope = Arena.Create(64 * 1024, "culture scope");
        Arena.DebugChecks = false;
        long inside; // a hash: the text itself is made in the scope and freed with it
        Arena.ObjectScope objects;
        unsafe { objects = scope.OpenObjectScope(); } // SAFETY: nothing made inside is kept, but zerocore's caches
        using (objects)
            inside = Hash(CultureWork());
        unsafe { scope.Destroy(); } // SAFETY: as above
        string after = CultureWork();
        Check("the same answers after the scope", inside == Hash(after));
        Check("and the right ones", after.StartsWith("1.234,5|", StringComparison.Ordinal));
        Section("culture caches made inside an object scope");
    }

    static long Hash(string text)
    {
        long h = unchecked((long)14695981039346656037);
        foreach (char c in text)
            h = unchecked((h ^ c) * 1099511628211);
        return h;
    }

    // Touches every lazily made culture cache; returns what it found, as text.
    static string CultureWork()
    {
        CultureInfo german = CultureInfo.GetCultureInfo("de-DE");
        CultureInfo turkish = CultureInfo.GetCultureInfo("tr-TR");
        CultureInfo japanese = CultureInfo.GetCultureInfo("ja-JP");
        DateTime moment = new DateTime(2026, 11, 28, 14, 30, 0, DateTimeKind.Utc);
        CultureInfo before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = turkish;
        string upper = "istanbul".ToUpper();
        CultureInfo.CurrentCulture = before;
        return string.Concat(
            1234.5.ToString("N1", german), "|",
            moment.ToString("F", german), "|",
            moment.ToString("D", japanese), "|",
            upper, "|",
            japanese.CompareInfo.Compare("\u4e00", "\u4e8c").ToString(), "|",
            CultureInfo.InvariantCulture.TextInfo.ToUpper("a"), "|",
            NumberFormatInfo.InvariantInfo.NumberDecimalSeparator,
            DateTimeFormatInfo.InvariantInfo.FullDateTimePattern, "|",
            TimeZoneInfo.Utc.DisplayName, TimeZoneInfo.Utc.DaylightName, "|",
            TimeZoneInfo.Local.StandardName.Length > 0 ? "named" : "unnamed");
    }

    public static int Main()
    {
        Memory(); // first: zerocore's caches are made for the first time in it
        // docs:invariant
        CultureInfo invariant = CultureInfo.InvariantCulture;
        Check("format", 1234.5.ToString("N1", invariant) == "1,234.5");
        Check("parse", double.Parse("1,234.5", invariant) == 1234.5);
        Check("string.Format",
            string.Format(invariant, "{0:F2}", 2.5) == "2.50");
        Check("the current culture is the invariant one",
            CultureInfo.CurrentCulture.Name == ""
            && CultureInfo.CurrentCulture.Equals(invariant));
        Check("its numbers",
            NumberFormatInfo.CurrentInfo.NumberDecimalSeparator == "."
            && invariant.NumberFormat.NumberGroupSeparator == ",");
        // docs:end

        Span<char> text = stackalloc char[16];
        Check("TryFormat", 42.TryFormat(text, out int written, "D5", invariant)
            && text.Slice(0, written).SequenceEqual("00042"));
        Check("TryParse", int.TryParse("-7", NumberStyles.Integer, invariant, out int seven) && seven == -7);
        Check("a provider of your own", 0.5.ToString(new MyProvider()) == "0.5"
            && float.Parse("0.25", new MyProvider()) == 0.25f);
        Check("a NumberFormatInfo as provider", 3.ToString("N0", NumberFormatInfo.InvariantInfo) == "3");
        Section("formatting and parsing");

        Check("Name", invariant.Name == "" && invariant.ToString() == "" && invariant.IetfLanguageTag == "");
        Check("names", invariant.DisplayName == "Invariant Language (Invariant Country)"
            && invariant.EnglishName == "Invariant Language (Invariant Country)"
            && invariant.NativeName == "Invariant Language (Invariant Country)");
        Check("ISO names", invariant.TwoLetterISOLanguageName == "iv"
            && invariant.ThreeLetterISOLanguageName == "ivl"
            && invariant.ThreeLetterWindowsLanguageName == "IVL");
        Check("LCID", invariant.LCID == 127 && invariant.KeyboardLayoutId == 127);
        Check("not neutral", !invariant.IsNeutralCulture);
        Check("read-only", invariant.IsReadOnly && !invariant.UseUserOverride);
        Check("its own parent", ReferenceEquals(invariant.Parent, invariant));
        Check("the same object each time", ReferenceEquals(CultureInfo.InvariantCulture, invariant));
        Check("current UI and installed", ReferenceEquals(CultureInfo.CurrentUICulture, invariant)
            && ReferenceEquals(CultureInfo.InstalledUICulture, invariant));
        Check("no default for threads", CultureInfo.DefaultThreadCurrentCulture == null
            && CultureInfo.DefaultThreadCurrentUICulture == null);
        Section("the invariant culture");

        CultureInfo made = new CultureInfo("");
        Check("new CultureInfo(\"\") is writable", !made.IsReadOnly && !made.UseUserOverride);
        Check("and equal", made.Equals(invariant) && made.GetHashCode() == invariant.GetHashCode());
        Check("by number", new CultureInfo(127).Name == "" && CultureInfo.GetCultureInfo(127).IsReadOnly);
        Check("GetCultureInfo(\"\")", CultureInfo.GetCultureInfo("").IsReadOnly
            && CultureInfo.GetCultureInfo("").Name == "");
        Check("ReadOnly", CultureInfo.ReadOnly(made).IsReadOnly && ReferenceEquals(CultureInfo.ReadOnly(invariant), invariant));
        Check("Clone is writable", !((CultureInfo)invariant.Clone()).IsReadOnly);
        Check("not equal to null", !invariant.Equals(null));
        Check("GetFormat", ReferenceEquals(invariant!.GetFormat(typeof(NumberFormatInfo)), invariant.NumberFormat)
            && invariant.GetFormat(typeof(string)) == null);

        CultureInfo.CurrentCulture = made;
        Check("set CurrentCulture", ReferenceEquals(CultureInfo.CurrentCulture, made));
        CultureInfo.CurrentCulture = invariant;
        Check("set it to null", Thrown(() => CultureInfo.CurrentCulture = null!) != null);

        // StringComparer by a culture: Turkish pairs İ with i and I with ı.
        CultureInfo tr = CultureInfo.GetCultureInfo("tr-TR");
        StringComparer turkishCase = StringComparer.Create(tr, ignoreCase: true);
        Check("StringComparer.Create in Turkish", turkishCase.Equals("İSTANBUL", "istanbul")
            && !StringComparer.InvariantCultureIgnoreCase.Equals("İSTANBUL", "istanbul"));
        CultureInfo.CurrentCulture = tr;
        StringComparer bound = StringComparer.CurrentCultureIgnoreCase;
        CultureInfo.CurrentCulture = invariant;
        Check("CurrentCultureIgnoreCase keeps its culture", bound.Equals("ı", "I") && bound.Equals(turkishCase)
            && !StringComparer.CurrentCultureIgnoreCase.Equals(turkishCase));
        Section("making cultures");

        // docs:other
        CultureInfo german = new CultureInfo("de-DE");
        Check("a culture from the table", german.EnglishName == "German (Germany)"
            && 1234.5.ToString("N1", german) == "1.234,5");
        string? message = Thrown(() => new CultureInfo("@@"));
        Check("a name it doesn't know throws", message == "Culture is not supported."
            + " (Parameter 'name')\n@@ is an invalid culture identifier.");
        // docs:end
        Check("GetCultureInfo lowercases the name", Thrown(() => CultureInfo.GetCultureInfo("A@@"))
            == "Culture is not supported. (Parameter 'name')\na@@ is an invalid culture identifier.");
        Check("by number", new CultureInfo(1055).Name == "tr-TR" && Thrown(() => new CultureInfo(9999))
            == "Culture is not supported. (Parameter 'culture')\n9999 (0x270f) is an invalid culture identifier.");
        Check("never a culture", Thrown(() => new CultureInfo(0x0400))
            == "Culture is not supported. (Parameter 'culture')\n1024 (0x0400) is an invalid culture identifier.");
        Check("negative", Thrown(() => new CultureInfo(-1)) != null && Thrown(() => CultureInfo.GetCultureInfo(0)) != null);
        Check("null", Thrown(() => new CultureInfo((string)null!)) != null);
        Exception? caught = Catch.Run(() => new CultureInfo("@@"));
        Check("its type", caught is CultureNotFoundException notFound && notFound.InvalidCultureName == "@@"
            && notFound.InvalidCultureId == null && caught is ArgumentException);
        Check("its own constructors", new CultureNotFoundException().Message == "Culture is not supported."
            && new CultureNotFoundException("p", "nm", "msg").Message
                == "msg (Parameter 'p')" + Environment.NewLine + "nm is an invalid culture identifier.");
        Check("one object for a name", ReferenceEquals(CultureInfo.GetCultureInfo("tr-TR"), CultureInfo.GetCultureInfo("TR-tr"))
            && CultureInfo.GetCultureInfo("tr-TR").IsReadOnly && !new CultureInfo("tr-TR").IsReadOnly);
        Check("parents", CultureInfo.GetCultureInfo("zh-CN").Parent.Name == "zh-Hans"
            && CultureInfo.GetCultureInfo("zh-Hans").Parent.Parent.Equals(invariant)
            && CultureInfo.GetCultureInfo("de").IsNeutralCulture);
        Check("one invariant culture for \"\", another for 127", ReferenceEquals(CultureInfo.GetCultureInfo(""), CultureInfo.GetCultureInfo(""))
            && ReferenceEquals(CultureInfo.GetCultureInfo(127), CultureInfo.GetCultureInfo(127))
            && !ReferenceEquals(CultureInfo.GetCultureInfo(""), CultureInfo.GetCultureInfo(127))
            && !ReferenceEquals(CultureInfo.GetCultureInfo(""), invariant));
        _ = CultureInfo.GetCultureInfo("tr-TR").Parent;
        long before = GC.GetTotalAllocatedBytes();
        bool found = true;
        for (int i = 0; i < 100; i++)
        {
            found &= CultureInfo.GetCultureInfo("TR-tr").LCID == 1055 && CultureInfo.GetCultureInfo(1055).LCID == 1055
                && CultureInfo.GetCultureInfo("tr-TR").Parent.LCID == 31
                && CultureInfo.GetCultureInfo("").LCID == 127 && CultureInfo.GetCultureInfo(127).LCID == 127;
        }
        Check("a culture made before leaves nothing", found && GC.GetTotalAllocatedBytes() == before);
        Section("other cultures");

        NumberFormatInfo nfi = NumberFormatInfo.InvariantInfo;
        Check("one NumberFormatInfo", ReferenceEquals(nfi, invariant.NumberFormat)
            && ReferenceEquals(NumberFormatInfo.CurrentInfo, nfi) && nfi.IsReadOnly);
        Check("GetInstance", ReferenceEquals(NumberFormatInfo.GetInstance(null), nfi)
            && ReferenceEquals(NumberFormatInfo.GetInstance(invariant), nfi)
            && ReferenceEquals(NumberFormatInfo.GetInstance(new MyProvider()), nfi)
            && ReferenceEquals(NumberFormatInfo.ReadOnly(nfi), nfi));
        Check("signs", nfi.NegativeSign == "-" && nfi.PositiveSign == "+");
        Check("symbols", nfi.NaNSymbol == "NaN" && nfi.PositiveInfinitySymbol == "Infinity"
            && nfi.NegativeInfinitySymbol == "-Infinity");
        Check("numbers", nfi.NumberDecimalSeparator == "." && nfi.NumberGroupSeparator == ","
            && nfi.NumberDecimalDigits == 2 && nfi.NumberNegativePattern == 1);
        Check("currency", nfi.CurrencySymbol == "\u00A4" && nfi.CurrencyDecimalSeparator == "."
            && nfi.CurrencyGroupSeparator == "," && nfi.CurrencyDecimalDigits == 2
            && nfi.CurrencyPositivePattern == 0 && nfi.CurrencyNegativePattern == 0);
        Check("percent", nfi.PercentSymbol == "%" && nfi.PerMilleSymbol == "\u2030"
            && nfi.PercentDecimalSeparator == "." && nfi.PercentGroupSeparator == ","
            && nfi.PercentDecimalDigits == 2 && nfi.PercentPositivePattern == 0 && nfi.PercentNegativePattern == 0);
        Check("groups of 3", nfi.NumberGroupSizes.Length == 1 && nfi.NumberGroupSizes[0] == 3
            && nfi.CurrencyGroupSizes[0] == 3 && nfi.PercentGroupSizes[0] == 3);
        Check("digits", nfi.NativeDigits.Length == 10 && nfi.NativeDigits[7] == "7"
            && nfi.DigitSubstitution == DigitShapes.None);
        Section("NumberFormatInfo");

        Console.WriteLine(s_failures == 0 ? "\nAll checks passed." : $"\n{s_failures} checks failed.");
        return s_failures;
    }
}
