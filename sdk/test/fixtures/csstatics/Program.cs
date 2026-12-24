// ZERO025: a static filled outside a static constructor. Each line that
// must warn says so in a comment; every other store must not.
using System;
using System.Runtime;

Console.WriteLine(Caches.Unit(1) + " " + Caches.Kept(0) + " " + Caches.Twice(21) + " " + Caches.Get().Name);
Caches.SetNames(new[] { "n" });
Console.WriteLine(Caches.AddAll(new[] { "a", "b" }));
Caches.Clear();
Console.WriteLine(Caches.Shared().Name + " " + Pool2<int>.Items().Length + " " + Pool2<int>.Remember(3) + " " + Caches.Pair() + " " + new Grower().Grow());

static class Caches
{
    static string[] s_units;
    static string[] s_kept;
    static readonly string[] s_fromStaticConstructor = new[] { "a" };
    [ScopeSafe("the program's own names, passed in", nameof(SetNames))]
    static string[] s_names;
    static string s_text;
    static Cache Instance { get; set; }

    public static string Unit(int i)
    {
        if (s_units == null)
            s_units = new[] { "B", "KB" }; // warns
        return s_units[i];
    }

    public static string Kept(int i)
    {
        if (s_kept == null)
            using (ObjectAllocator.Lasting())
                s_kept = new[] { "x" };
        return s_kept[i] + s_fromStaticConstructor[0];
    }

    public static void SetNames(string[] names) => s_names = names;

    public static void Clear()
    {
        s_units = null;
        s_text = "text";
        s_kept = s_names;
    }

    public static Cache Get() => Instance ??= new Cache(); // warns

    // In a lambda: the store is the method's around it.
    static string s_trail = "";
    public static string AddAll(string[] items)
    {
        Action<string> add = x => s_trail += x; // warns
        foreach (string item in items)
            add(item);
        return s_trail;
    }

    // A lambda that captures nothing: the compiler caches it in a static,
    // which the user can't change. The build keeps it out of arenas.
    public static int Twice(int x)
    {
        Func<int, int> twice = y => y * 2;
        return twice(x);
    }

    // Through the static's address: a helper given it by ref fills it.
    static Cache s_shared;
    public static Cache Shared()
    {
        Fill(ref s_shared); // warns
        return s_shared;
    }

    static void Fill(ref Cache slot) => slot ??= new Cache();

    // A struct that holds an array.
    static (string[] Items, int Count) s_pair;
    public static int Pair()
    {
        s_pair = (new string[1], 1); // warns
        s_pair.Count = 2;
        return s_pair.Count + s_holder.Size() + s_holder.Length;
    }

    // Through the address too, but only reading: a readonly member, a getter.
    static Holder s_holder = new Holder(new string[3]);
}

struct Holder(string[] items)
{
    string[] _items = items;
    public readonly int Size() => _items.Length;
    public int Length => _items.Length;
}

// A generic type's statics: the stores name them through MemberRefs.
static class Pool2<T>
{
    static T[] s_items;
    static T[] Last { get; set; }

    public static T[] Items() => s_items ??= new T[1]; // warns

    public static int Remember(int n)
    {
        Last = new T[n]; // warns
        return Last.Length;
    }
}

// [ScopeSafe] on an instance field: scripts/static-stores' business, not
// ZERO025's, which doesn't warn about it.
sealed class Grower
{
    [ScopeSafe("the grower's own, made where it is", nameof(Grow))]
    string[] _items;

    public int Grow()
    {
        _items = new string[2];
        return _items.Length;
    }
}

sealed class Cache
{
    public string Name = "cache";
}
