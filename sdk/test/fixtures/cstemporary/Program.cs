#nullable enable
using System.Collections.Generic;
using System;
using System.Runtime.CompilerServices;

static class Program
{
#if LEAK || (NATIVE_LEAK && BFLAT) || BRANCH_LEAK || LOOP_LEAK
    static int[]? s_cache;
#endif
    sealed class Config
    {
#if OUTER
        public int[]? Saved;
#endif
#if CTOR_ARGUMENT || CTOR_ALIAS
        public Uri? Address;
#endif
#if CTOR_LIST
        public readonly List<int> Numbers = new List<int>();
#endif
        public int Count = 16;
    }

    sealed class Endpoint
    {
        public readonly Uri Address;
        public readonly int Port;
#if CTOR_THIS
        static Endpoint? s_endpoint;
#elif CTOR_ALIAS || CTOR_LIST
        readonly Config _owner;
#endif

        public Endpoint(Config owner, Uri address)
        {
            Address = address;
            Port = address.Port;
#if CTOR_THIS
            s_endpoint = this;
#elif CTOR_ARGUMENT
            owner.Address = address;
#elif CTOR_ALIAS
            _owner = owner;
            _owner.Address = address;
#elif CTOR_LIST
            _owner = owner;
            _owner.Numbers.Add(1);
#elif CTOR_CALL
            Console.WriteLine(Port);
#endif
        }
    }

#if URI_STRING
    static string? s_host;
#endif
    static int ReadEndpoint(Config owner)
    {
        Endpoint endpoint;
        using (Temporary.Open())
        {
            var root = new Uri("https://example.org/", UriKind.Absolute);
            endpoint = new Endpoint(owner, new Uri(root, "path"));
#if URI_STRING
            s_host = endpoint.Address.Host;
#endif
#if !URI_LATE
            return endpoint.Port + endpoint.Address.Host.Length +
                endpoint.Address.GetComponents(UriComponents.Path, UriFormat.UriEscaped).Length;
#endif
        }
#if URI_LATE
        return endpoint.Port;
#endif
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int[] Receive(int count) => new int[count];

#if LEAK || (NATIVE_LEAK && BFLAT)
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Remember(int[] value) => s_cache = value;

#endif
    [NoEscape]
    // docs:temporary-loop
    static int CountDigits(int[] digits)
    {
        using var scope = Temporary.Open();
        var seen = new bool[10];
        int count = 0;
        for (int i = 0; i < digits.Length; i++)
        {
            int digit = digits[i];
            if (digit < 0 || digit > 9) return -1;
            if (seen[digit]) continue;
            seen[digit] = true;
            count++;
        }
        return count;
    }
    // docs:end

    static int SizeFor(int n)
    {
        using var scope = Temporary.Open();
        int[] cells;
        switch (n % 10)
        {
            case 0: cells = Receive(8); break;
            case 1: cells = Receive(4); break;
            case 2: cells = Receive(2); break;
            case 3: cells = Receive(1); break;
            case 4: cells = Receive(0); break;
            default: return -1;
        }
        return cells.Length;
    }

#if BRANCH_LEAK || LOOP_LEAK || EARLY_LEAK
    static int[] Choose(int[] outside, int n)
    {
        using var scope = Temporary.Open();
#if BRANCH_LEAK
        s_cache = n > 0 ? outside : Receive(2);
#elif LOOP_LEAK
        var current = outside;
        for (int i = 0; i < n; i++)
        {
            // Only the second iteration can publish a temporary.
            s_cache = current;
            current = Receive(2);
        }
#elif EARLY_LEAK
        if (n < 0) return Receive(1);
#endif
        return outside;
    }
#elif MIXED_OWNER
    static List<int> Select(List<int> outside, int n)
    {
        if (n > 0) return new List<int>();
        return outside;
    }

    static void Append(List<int> outside, int n)
    {
        using var scope = Temporary.Open();
        Select(outside, n).Add(1);
    }
#endif

    // docs:temporary
    static int CountDishes()
    {
        using var scope = Temporary.Open();
        var order = new List<string> { "Soup", "Bread" };
        return order.Count;
    }
    // docs:end

    static int CountItems([Borrowed] List<string> order) => order.Count;

    [NoEscape, CheckOwnership]
    static int CountLunch()
    {
#if LATE
        List<string> order;
        {
            using var scope = Temporary.Open();
            order = new List<string> { "Soup", "Bread" };
        }
#else
        using var scope = Temporary.Open();
        var order = new List<string> { "Soup", "Bread" };
#endif
        return CountItems(order);
    }

#if CAPTURE
    static Func<int>? s_read;
#endif

#if START_TASK
    static void StartTask(Action work)
    {
        using var scope = Temporary.Open();
        System.Threading.Tasks.Task.Run(work);
    }
#elif START_FIBER
    static void StartFiber(Action<int> work)
    {
        using var scope = Temporary.Open();
        Fiber.Spawn(42, work);
    }
#endif

    static int Main()
    {
        var config = new Config();
        if (SizeFor(1) != 4 || SizeFor(9) != -1) return 1;
        if (CountDigits([]) != 0 || CountDigits([1, 2, 1, 0]) != 3 ||
            CountDigits([9, 10]) != -1 || CountDigits([-1]) != -1) return 1;
        if (ReadEndpoint(config) != 443 + 11 + 4) return 1;
        if (CountDishes() != 2 || CountLunch() != 2) return 1;
        if (Temporary.Run(static () => Receive(8).Length) != 8) return 1;
        if (Temporary.Run(static () => Receive(4)).Length != 4) return 1;
#if UNPAIRED
        var unpaired = Temporary.Open();
        unpaired.Dispose();
#endif
        int total = 0;
#if CARRY
        var previous = new int[1];
#endif
        for (int i = 0; i < 1000; ++i)
        {
            using var round = Temporary.Open();
            var cells = Receive(config.Count);
#if LEAK || (NATIVE_LEAK && BFLAT)
            Remember(cells);
#elif CARRY
            total += previous.Length;
            previous = cells;
#elif OUTER
            config.Saved = cells;
#elif OPAQUE
            Console.WriteLine(cells.Length);
#elif CAPTURE
            s_read = () => cells.Length;
#endif
            total += cells.Length;
        }
        return total == 1000 * config.Count ? 0 : 1;
    }
}
