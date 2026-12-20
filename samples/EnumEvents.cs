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
        Console.WriteLine("PASS enums and events");
        return 0;
    }
}
