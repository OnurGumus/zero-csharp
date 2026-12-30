// ZERO027: an interrupt handler, or a method marked [NoAlloc] or [NoLock],
// that allocates or may wait for a lock. Each line that must warn says so
// in a comment; every other method must not.
using System;
using System.Runtime.InteropServices;
using System.Threading;
using Hardware;
using System.Device.Gpio;
using Rp2350;

unsafe
{
    // SAFETY: static [UnmanagedCallersOnly] methods.
    Board.StartTicks(1000, &Handlers.Counts);
    Board.StartTicks(1000, &Handlers.Says);
    Board.StartTicks(1000, &Handlers.MakesArray);
    Board.StartTicks(1000, &Handlers.Prints);
    Board.StartTicks(1000, &Handlers.Catches);
    Board.StartTicks(1000, &Handlers.CatchesAllocation);
    Board.StartTicks(1000, &Handlers.Locks);
    Board.StartTicks(1000, &Handlers.CallsHelper);
    Board.StartTicks(1000, &Handlers.CallsDelegate);
    Board.StartTicks(1000, &Handlers.Spins);
    delegate* unmanaged<void> local = &Handlers.ViaLocal;
    Handlers.MarkedFine(1);
    Board.StartTicks(1000, local);
    delegate* unmanaged<void> saved;
    Board.StartTicks(1000, saved = &Handlers.ViaAssignment);
    Board.StartTicks(500, saved);
    Board.StartTicks(1000, Handlers.Callback);
    Board.StartTicks(1000, Callbacks<int>.Handler);
    Board.StartTicks(1000, Callbacks<long>.Get());
    Board.StartTicks(1000, Callbacks<int>.Conflicting); // warns
    Board.StartTicks(1000, Handlers.GetCallback());
    Handlers.Attach(local);
    Interrupts.Attach(Line.First, &Handlers.OnLine);
    Pin pin = default;
    pin.OnChange(PinEventTypes.Rising, &Handlers.OnEdge);
    pin.OnChange(PinEventTypes.None, null);
}
Console.WriteLine(Handlers.Marked(2) + Handlers.MarkedFine(1) + Handlers.MarkedThrows(1) + (int)Handlers.MarkedMalloc()
    + Handlers.CallsWork<Worker>() + Handlers.CallsOverload() + (int)Handlers.ReadsOwnValue());

enum Line { First = 26 }

static class Callbacks<T>
{
    public static unsafe readonly delegate* unmanaged<void> Handler = &Handlers.ViaGenericField;
    public static unsafe delegate* unmanaged<void> Get() => &Handlers.ViaGenericHelper;
    public static unsafe readonly delegate* unmanaged<void> Conflicting;

    static Callbacks()
    {
        // SAFETY: both addresses are static unmanaged entry points.
        unsafe
        {
            Conflicting = &Handlers.Counts;
            Conflicting = &Handlers.Says;
        }
    }
}

static class Handlers
{
    [UnmanagedCallersOnly]
    public static void ViaGenericField() => s_last = new int[6]; // warns

    [UnmanagedCallersOnly]
    public static void ViaGenericHelper() => s_last = new int[7]; // warns

    [UnmanagedCallersOnly]
    public static void OnLine() => s_last = new int[2]; // warns

    public static void OnEdge(Pin pin, PinEventTypes events)
        => s_last = new int[3]; // warns

    static int s_ticks;
    static int[] s_last;
    static readonly Action s_count = () => Count();
    static readonly Action s_make = new Action(Make);
    static void Count() => Interlocked.Increment(ref s_ticks);
    static void Make() => Console.WriteLine(new int[1].Length);
    [UnmanagedCallersOnly] public static void Catches() => Catch.Run(s_count);
    [UnmanagedCallersOnly] public static void CatchesAllocation() => Catch.Run(s_make); // warns
    [NoLock] public static void LockOnce() { lock (s_gate) s_ticks++; } // warns
    static readonly object s_gate = new object();
    static Func<int> s_work = () => 1;

    // Fine: a static field, Interlocked, Volatile, a literal or an
    // interpolated string written out (lib's Console formats into a fixed
    // buffer).
    [UnmanagedCallersOnly] public static void Counts() => Volatile.Write(ref s_ticks, Interlocked.Increment(ref s_ticks));

    [UnmanagedCallersOnly] public static void Says() => Console.WriteLine($"tick {s_ticks}");

    [UnmanagedCallersOnly] public static void MakesArray() => s_last = new int[4]; // warns

    [UnmanagedCallersOnly] public static void Prints() => Console.WriteLine(s_ticks.ToString()); // warns

    [UnmanagedCallersOnly] public static void Locks() { lock (s_gate) s_ticks++; } // warns

    [UnmanagedCallersOnly] public static void CallsHelper() => s_ticks += Helper(3); // warns

    [UnmanagedCallersOnly] public static void CallsDelegate() => s_ticks += s_work(); // warns

    static int Helper(int n) => $"{n}".Length;

    [NoAlloc] public static int Marked(int x) => Helper(x); // warns

    [NoLock] public static int MarkedFine(int x) => x + s_ticks;

    // The program's own P/Invoke of malloc allocates.
    [DllImport("c")] static unsafe extern nint malloc(nuint size);

    [NoAlloc] public static nint MarkedMalloc() { unsafe { return malloc(16); } } // warns

    // An exception is constructed before control reaches the throw.
    [NoAlloc] public static int MarkedThrows(int x) => x >= 0 ? x : throw new ArgumentOutOfRangeException(nameof(x), "bad " + x.ToString()); // warns

    [UnmanagedCallersOnly]
    public static void ViaAssignment()
    {
        s_last = new int[5]; // warns
        lock (s_gate) s_ticks++; // warns
    }

    [UnmanagedCallersOnly, NoAlloc]
    public static void ViaLocal()
    {
        s_ticks++;
        throw new InvalidOperationException(); // warns
    }

    public static unsafe readonly delegate* unmanaged<void> Callback = &ViaField;
    public static unsafe delegate* unmanaged<void> GetCallback() => &ViaHelper;

    [UnmanagedCallersOnly]
    static void ViaField() => Throws(); // warns

    static void Throws() => throw new InvalidOperationException();

    [UnmanagedCallersOnly]
    static void ViaHelper()
    {
        s_ticks++;
        s_last = new int[1]; // warns
    }

    public static unsafe void Attach(delegate* unmanaged<void> callback)
    {
        unsafe { Board.StartTicks(1000, callback); } // warns
    }

    [DllImport("c", EntryPoint = "strdup")]
    static unsafe extern nint Copy(nint text);

    [DllImport("c")]
    static unsafe extern nint mmap(nint p, nuint n, int prot, int flags, int fd, long off);

    [NoAlloc] static unsafe nint Duplicates(nint p) { unsafe { return Copy(p); } } // warns
    [NoAlloc] static unsafe nint Maps() { unsafe { return mmap(0, 1, 0, 0, -1, 0); } } // warns

    // A spin lock: if the code the interrupt stopped holds it, it spins
    // forever.
    static int s_busy;

    [UnmanagedCallersOnly] public static void Spins() { while (Interlocked.CompareExchange(ref s_busy, 1, 0) != 0) { } Volatile.Write(ref s_busy, 0); } // warns

    // A static abstract member through a type parameter (constrained.
    // call): which implementation runs isn't known here.
    [NoAlloc] public static int CallsWork<T>() where T : IWork => T.Work(); // warns

    // An overload of the program's own generic type: found by signature.
    [NoAlloc] public static int CallsOverload() => Pair<int>.Work(1);

    // lib's ReadOnlyRegister<T>.Read calls T.FromRaw: with the program's
    // own value type, its FromRaw, which allocates.
    [NoAlloc] public static uint ReadsOwnValue() => new ReadOnlyRegister<Boxy>(0x2000_0000).Read().Raw; // warns
}

interface IWork { static abstract int Work(); }

struct Worker : IWork { public static int Work() => 1; }

static class Pair<T>
{
    public static int Work(int x) => x;
    public static int Work(long x) => (int)x;
}

struct Boxy : IRegisterValue<Boxy>
{
    static int[] s_kept;
    public uint Raw { get; init; }
    public static Boxy FromRaw(uint raw) { s_kept = new int[1]; return new Boxy { Raw = raw }; }
}
