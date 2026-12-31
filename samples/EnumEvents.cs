using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace EnumEventsSample;

[Flags]
public enum Access : short { Write = 2, None = 0, Read = 1, All = -1 }

[Flags]
public enum Keys { None = 0, Empty = 0, Shift = 1, LeftShift = 1, Alt = 2 }

public enum Twin { First = 1, Second = 1, Other = 2 }

file class Local { }

public static class Program
{
    static int s_value;
    static event Action<int>? Changed;
    static void A(int n) => s_value = s_value * 10 + n;
    static void B(int n) => s_value = s_value * 10 + n + 1;

    public delegate int Update<T>(ref T value, out T previous, in T step);

    static int Add(ref int value, out int previous, in int step)
    {
        previous = value;
        value += step;
        return -1;
    }

    static int Scale(ref int value, out int previous, in int step)
    {
        previous = value;
        value *= step;
        return value + 1;
    }

    static bool ByReference()
    {
        Update<int> add = Add, scale = Scale;
        var both = (Update<int>)Delegate.Combine(add, scale)!;
        int value = 4, step = 3;
        int result = both(ref value, out int previous, in step);
        if (result != 22 || value != 21 || previous != 7 || step != 3) return false;

        // The first handler changes the storage read by the second handler.
        value = 3;
        result = both(ref value, out previous, in value);
        return result == 37 && previous == 6 && value == 36 &&
            object.ReferenceEquals(Delegate.Remove(both, scale), add);
    }

    public delegate void Edit(scoped ref string text, ref readonly string suffix);

    sealed class Editor
    {
        event Edit? Editing;

        static void Append(scoped ref string text, ref readonly string suffix) =>
            text += suffix;

        public bool Check()
        {
            Editing += Append;
            Editing += Append;
            string text = "a";
            Editing!(ref text, in text);
            Editing -= Append;
            string suffix = "b";
            Editing!(ref text, in suffix);
            Editing -= Append;
            return text == "aaaab" && Editing == null;
        }
    }

    public enum Suit : byte { Clubs = 1, Hearts }
    public record Card(Suit Suit, int Rank);

    static string Name<T>(T value) where T : struct, Enum => value.ToString();
    static T Join<T>(T a, T b) where T : Delegate => (T)Delegate.Combine(a, b)!;

    // One enum for each way to make text. Sharing one would hide a way
    // that registers no names.
    public enum Hole { Value = 1 }
    public enum Sum { Value = 1 }
    public enum Box { Value = 1 }
    public enum Format { Value = 1 }
    public enum Maybe { Value = 1 }
    public enum Generic { Value = 1 }
    public enum Pair { Value = 1 }
    public enum Printed { Value = 1 }
    public enum Boxed { Value = 1 }
    public enum Nested { Value = 1 }
    public enum Item { Value = 1 }
    public enum Side { Left = 1 }
    public record struct Move(Side? Side);
    public delegate void Note(string text);

    static string Show<T>(T value) => "" + value;
    static string Outer<T>(T value) => Show((value, 1));
    class Holder<T>(T value) { public override string ToString() => $"<{value}>"; }

    public enum Lambda { Value = 1 }
    public enum Yielded { Value = 1 }
    public enum Arm { Value = 1 }
    public enum Chosen { Value = 1 }
    public enum Coalesced { Value = 1 }
    public enum Inherited { Value = 1 }
    public enum As { Value = 1 }
    public enum Matched { Value = 1 }
    public enum Looped { Value = 1 }
    public enum Case { Value = 1 }
    public enum Inner { Value = 1 }
    public enum Asked { Value = 1 }
    public enum Taken { Value = 1 }
    public enum Shown { Value = 1 }
    public enum Logged { Value = 1 }
    union Either(Case, int);
    union Own(Inner, int) { public string Show() => Value!.ToString()!; }
    union Perhaps(Asked, int);
    union Pattern(Taken, int);
    union Any<T>(T, bool);
    union Log(Logged, int);
    union Nest<T>(T, Nest<(T, T)>);
    public enum Made { Value = 1 }
    public enum Deep { Value = 1 }
    public enum Within { Value = 1 }
    union Shows<T>(T, bool) { public string Show() => Value!.ToString()!; }
    union Low(Deep, int);
    union High(Low, bool);
    class Outside<T>
    {
        public union Item(T, bool);
        public string Show(Item item) => item.Value!.ToString()!;
    }

    public enum ByCast { Value = 1 }
    public enum ByNull { Value = 1 }
    public enum ByTuple { Value = 1 }
    public enum ByLoop { Value = 1 }
    public enum BySpread { Value = 1 }
    public enum Inside { Value = 1 }
    public enum Late { Value = 1 }
    public enum Spread { Value = 1 }
    static class Enclosing<T>
    {
        public union Item(T, bool) { public string Show() => Value!.ToString()!; }
    }
    union Target(Late, int);
    union Third(Target, int);
    union Second(Third, int);
    union First(Second, Target);

    public enum ByArgument { Value = 1 }
    public enum Missing { Value = 1 }
    public enum Counted { Value = 1 }
    union Rope<T>(T, Rope<T[]>);
    union Result<T>(T, Missing);
    struct Printer<T> { public string Print(Shows<T> shows) => shows.Show(); }
    // Enough for foreach and a spread, with no interface.
    class Once { public Turn GetEnumerator() => new(); }
    struct Turn
    {
        bool _done;
        public Counted Current => Counted.Value;
        public bool MoveNext() => _done = !_done;
    }

    public enum Plain { Value = 1 }
    public enum Grown { Value = 1 }
    union Grows<A, B>(A, B, Grows<(A, int), B>, Grows<(int, A), B>, Grows<List<A>, B>, Grown);
    class Hand : IEnumerable<Plain>
    {
        readonly List<Plain> _cards = [Plain.Value];
        public System.Collections.IEnumerator GetEnumerator() => _cards.GetEnumerator();
        IEnumerator<Plain> IEnumerable<Plain>.GetEnumerator() => _cards.GetEnumerator();
    }

    public enum Held { Value = 1 }
    union Holds<T>(T, Held);
    union Row(Holds<List<List<int[][][]>>>, int);

    // Text is parsed the same way in every culture.
    static bool Cultures()
    {
        var before = CultureInfo.CurrentCulture;
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        culture.NumberFormat.NegativeSign = "~";
        CultureInfo.CurrentCulture = culture;
        bool same = Enum.TryParse("-1", out DayOfWeek day) &&
            day == (DayOfWeek)(-1) && day.ToString() == "~1" &&
            !Enum.TryParse("~1", out DayOfWeek _);
        CultureInfo.CurrentCulture = before;
        return same;
    }

    static bool Deeper()
    {
        if (Unwrap(new Row(new Holds<List<List<int[][][]>>>(Held.Value))) != "Value") return false;
        object?[] hand = [.. new Hand()];
        var grown = new Grows<int, List<List<List<List<List<List<List<int>>>>>>>>(Grown.Value);
        if (hand[0]!.ToString() != "Value" || grown.Value!.ToString() != "Value") return false;
        Printer<ByArgument> printer = default;
        var result = new Result<List<List<List<List<List<List<int>>>>>>>(Missing.Value);
        object[] counted = [.. new Once()];
        return new Rope<int>(1).Value!.ToString() == "1" && printer.Print(ByArgument.Value) == "Value" &&
            result.Value!.ToString() == "Value" && counted[0].ToString() == "Value";
    }

    // The ways to make a union that no `new` shows.
    static bool Converted()
    {
        Shows<ByNull>? maybe = ByNull.Value;
        (ByTuple, int) pair = (ByTuple.Value, 1);
        (Shows<ByTuple>, int) made = pair;
        foreach (Shows<ByLoop> item in new[] { ByLoop.Value }) if (item.Show() != "Value") return false;
        var values = new[] { BySpread.Value };
        Shows<BySpread>[] spread = [.. values];
        var boxes = new[] { Spread.Value };
        object[] objects = [.. boxes];
        Enclosing<Inside>.Item inside = Inside.Value;
        return ((Shows<ByCast>)ByCast.Value).Show() == "Value" && maybe?.Show() == "Value" &&
            made.Item1.Show() == "Value" && spread[0].Show() == "Value" && objects[0].ToString() == "Value" &&
            inside.Show() == "Value" && Unwrap(new First(new Target(Late.Value))) == "Value";
    }

    static string Unwrap(object? o) => o is IUnion union ? Unwrap(union.Value) : $"{o}";

    static string Read<T>(Any<T> any) => any.Value!.ToString()!;
    static string Written<T>(T union) where T : IUnion => $"{union.Value}";

    static bool Unions()
    {
        Shows<Made> made = Made.Value;
        Perhaps? asked = new Perhaps(Asked.Value);
        return new Either(Case.Value).Value!.ToString() == "Value" && new Own(Inner.Value).Show() == "Value" &&
            asked?.Value!.ToString() == "Value" &&
            new Pattern(Taken.Value) is { Value: var taken } && taken!.ToString() == "Value" &&
            Read(new Any<Shown>(Shown.Value)) == "Value" && Written(new Log(Logged.Value)) == "Value" &&
            new Nest<int>(1).Value!.ToString() == "1" && made.Show() == "Value" &&
            Unwrap(new High(new Low(Deep.Value))) == "Value" && new Outside<Within>().Show(Within.Value) == "Value";
    }

    // Delegates the generated code can't name still convert to Delegate.
    static bool Unnamed()
    {
        var byReference = (ref int x) => { x++; };
        Action<Local> local = x => { };
        Delegate a = byReference, b = local;
        return !object.ReferenceEquals(a, b);
    }
    class Red() : Holder<Inherited>(Inherited.Value);

    static IEnumerable<object> Yields() { yield return Yielded.Value; }

    static string Match<T>(T value) => value is IFormattable f ? f.ToString(null, null) : "";

    // Places where a value becomes an object without a cast to see.
    static bool Objects(bool yes)
    {
        Func<object> lambda = () => Lambda.Value;
        object arm = yes switch { true => Arm.Value, false => "none" };
        object chosen = yes ? Chosen.Value : "none";
        Coalesced? some = yes ? Coalesced.Value : null;
        object coalesced = some ?? (object)"none";
        foreach (object item in Yields()) if (item.ToString() != "Value") return false;
        object? converted = Coalesced.Value == some ? As.Value as object : null;
        foreach (object item in new[] { Looped.Value }) if (item.ToString() != "Value") return false;
        return converted?.ToString() == "Value" && Match(Matched.Value) == "Value" &&
            lambda().ToString() == "Value" && arm.ToString() == "Value" && chosen.ToString() == "Value" &&
            coalesced.ToString() == "Value" && new Red().ToString() == "<Value>";
    }

    static bool Text()
    {
        Maybe? some = Maybe.Value, none = null;
        object box = Box.Value;
        string hole = $"{Hole.Value}{Hole.Value,6}{(Hole)7:D}";
        return hole == "Value Value7" && "+" + Sum.Value == "+Value" &&
            box.ToString() == "Value" && string.Format("{0}", Format.Value) == "Value" &&
            some?.ToString() == "Value" && some.ToString() == "Value" &&
            none?.ToString() == null && Name(Generic.Value) == "Value" &&
            Show(Boxed.Value) == "Value" && Outer(Nested.Value) == "(Value, 1)" &&
            new Holder<Item>(Item.Value).ToString() == "<Value>" &&
            new Move(Side.Left).ToString() == "Move { Side = Left }" &&
            (Pair.Value, 2).ToString() == "(Value, 2)" &&
            new Card(Suit.Hearts, 3).ToString() == "Card { Suit = Hearts, Rank = 3 }";
    }

    static bool Fails<T>(string text, string message, bool overflow = false) where T : struct, Enum
    {
        var error = Catch.Run(() => Enum.Parse<T>(text));
        return !Enum.TryParse(text, out T _) && error != null &&
            error is OverflowException == overflow && error.Message == message;
    }

    static bool ParseErrors() =>
        Fails<Suit>("256", "Value was either too large or too small for an unsigned byte.", true) &&
        Fails<Suit>(" -1 ", "Value was either too large or too small for an unsigned byte.", true) &&
        Fails<Access>("99999999999999999999", "Value was either too large or too small for an Int16.", true) &&
        Fails<Suit>("Spades", "Requested value 'Spades' was not found.") &&
        Fails<Suit>("1,2", "Requested value '1,2' was not found.") &&
        Fails<Suit>(" ", "Must specify valid information for parsing in the string. (Parameter 'value')");

    public delegate void Casts(string text);
    public delegate void Locals(string text);
    public delegate void Items(string text);
    public delegate void Arrays(string text);

    static T JoinCasts<T>(T a, T b) where T : Delegate => (T)Delegate.Combine((Delegate)a, (Delegate)b)!;
    static T JoinItems<T>(T a, T b) where T : Delegate => (T)Delegate.Combine(new Delegate[] { a, b })!;
    static T JoinLocals<T>(T a, T b) where T : Delegate
    {
        Delegate all = a, next = b;
        return (T)Delegate.Combine(all, next)!;
    }

    static bool GenericCombine()
    {
        string log = "";
        Join<Note>(s => log += s, s => log += "-" + s)("a");
        JoinCasts<Casts>(s => log += s, s => log += "-" + s)("b");
        JoinItems<Items>(s => log += s, s => log += "-" + s)("c");
        JoinLocals<Locals>(s => log += s, s => log += "-" + s)("d");
        var handlers = new Arrays[] { s => log += s, s => log += "-" + s };
        ((Arrays)Delegate.Combine(handlers)!)("e");
        return log == "a-ab-bc-cd-de-e";
    }

    // As many as .NET has.
    static bool ManyParameters()
    {
        int sum = 0;
        Action<int, long, string> three = (a, b, c) => sum = a + (int)b + c.Length;
        three += (a, b, c) => sum *= 2;
        three(1, 2, "abc");
        Func<int, int, int, int, int, int, int, int, int, int, int, int, int, int, int, ReadOnlySpan<char>, int> most =
            (a, b, c, d, e, f, g, h, i, j, k, l, m, n, o, p) =>
                a + b + c + d + e + f + g + h + i + j + k + l + m + n + o + p.Length;
        return sum == 12 && most(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, "sixteen's characters".AsSpan(0, 16)) == 136;
    }

    public static int Main()
    {
        if (!Text()) return 9;
        if (!Objects(true)) return 12;
        if (!Unions()) return 13;
        if (!Converted()) return 15;
        if (!Deeper()) return 16;
        if (!Unnamed()) return 14;
        if (!ParseErrors()) return 10;
        if (!Cultures()) return 17;
        if (!GenericCombine()) return 11;
        if (!ManyParameters()) return 20;
        Console.WriteLine($"{Printed.Value}");
        var mask = Enum.Parse<Access>("read, Write", true);
        if (!mask.HasFlag(Access.Read) || mask.ToString() != "Read, Write" ||
            mask.ToString("X") != "0003" || Enum.IsDefined(mask)) return 1;
        if (Enum.GetNames<Access>()[1] != "Read" || Enum.GetValues<Access>()[3] != Access.All ||
            Enum.GetName(Access.Write) != "Write") return 2;
        if (Enum.TryParse("32768", out Access _) || Enum.Parse<Access>("-1") != Access.All) return 3;
        // Flags, and the "F" format, take the last name of a value.
        if (Keys.Shift.ToString() != "LeftShift" || Keys.Empty.ToString() != "None" ||
            Enum.GetName(Keys.LeftShift) != "Shift" || Twin.Second.ToString() != "First" ||
            Twin.First.ToString("F") != "Second") return 18;
        if (!Enum.TryParse("\u00a01", out Twin twin) || twin != Twin.First ||
            Catch.Run(() => Enum.Parse<Twin>("99999999999\0")) is not OverflowException ||
            Catch.Run(() => Enum.Parse<Twin>("99999999999\u00a0")) is not ArgumentException)
            return 19;
        Changed += A;
        Changed += B;
        Changed += A;
        Changed -= A;
        Changed?.Invoke(1);
        if (s_value != 12 || Changed!.GetInvocationList().Length != 2) return 4;
        Changed -= A;
        Changed -= B;
        if (Changed != null) return 5;
        Func<int, int> a = x => x + 1, b = x => x * 2;
        var both = (Func<int, int>)Delegate.Combine(a, b)!;
        if (both(3) != 6 || !object.ReferenceEquals(Delegate.Remove(both, b), a)) return 6;
        if (!ByReference()) return 7;
        if (!new Editor().Check()) return 8;
        Console.WriteLine("PASS enums and events");
        return 0;
    }
}
