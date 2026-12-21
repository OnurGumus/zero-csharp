using System;

namespace EnumEventsSample;

[Flags]
public enum Access : short { Write = 2, None = 0, Read = 1, All = -1 }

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

    public static int Main()
    {
        var mask = Enum.Parse<Access>("read, Write", true);
        if (!mask.HasFlag(Access.Read) || mask.ToString() != "Read, Write" ||
            mask.ToString("X") != "0003" || Enum.IsDefined(mask)) return 1;
        if (Enum.GetNames<Access>()[1] != "Read" || Enum.GetValues<Access>()[3] != Access.All ||
            Enum.GetName(Access.Write) != "Write") return 2;
        if (Enum.TryParse("32768", out Access _) || Enum.Parse<Access>("-1") != Access.All) return 3;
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
