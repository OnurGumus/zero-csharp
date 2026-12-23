namespace System;

public abstract partial class Delegate
{
    // The generator emits an ordinary instance method with exactly the
    // delegate's signature. bflat can invoke it like any other method group.
    public abstract class Invocation
    {
        protected internal readonly Delegate[] Items;
        protected Invocation(Delegate[] items) => Items = items;
    }

    private sealed class Factory(Type type, Func<Delegate[], Delegate> create, Factory? next)
    {
        internal readonly Type Type = type;
        internal readonly Func<Delegate[], Delegate> Create = create;
        internal readonly Factory? Next = next;
    }
    private static Factory? s_factories;
    public static void RegisterInvocation<T>(Func<Delegate[], Delegate> create) where T : Delegate
    {
        using var scope = Runtime.ObjectAllocator.Lasting();
        s_factories = new Factory(typeof(T), create, s_factories);
    }

    private int Count => _firstParameter is Invocation list ? list.Items.Length : 1;
    private Delegate At(int index) => _firstParameter is Invocation list ? list.Items[index] : this;
    private Delegate Wrap(Delegate[] items)
    {
        for (Factory? f = s_factories; f != null; f = f.Next)
            if (f.Type == GetType()) return f.Create(items);
        throw new NotSupportedException("No multicast invoker was generated for this delegate type.");
    }

    public Delegate[] GetInvocationList()
    {
        var items = new Delegate[Count];
        for (int i = 0; i < items.Length; i++) items[i] = At(i);
        return items;
    }

    public static Delegate? Combine(Delegate? a, Delegate? b)
    {
        if (a is null) return b;
        if (b is null) return a;
        if (a.GetType() != b.GetType()) throw new ArgumentException("Delegate types must match.");
        int left = a.Count;
        var items = new Delegate[checked(left + b.Count)];
        for (int i = 0; i < left; i++) items[i] = a.At(i);
        for (int i = left; i < items.Length; i++) items[i] = b.At(i - left);
        return a.Wrap(items);
    }
    public static Delegate? Combine(params Delegate?[]? delegates)
    {
        Delegate? result = null;
        if (delegates != null)
            foreach (Delegate? d in delegates) result = Combine(result, d);
        return result;
    }

    private bool Matches(int start, Delegate other)
    {
        for (int i = 0; i < other.Count; i++)
        {
            Delegate a = At(start + i), b = other.At(i);
            if (a._functionPointer != b._functionPointer ||
                a._extraFunctionPointerOrData != b._extraFunctionPointerOrData ||
                !ReferenceEquals(a.Target, b.Target)) return false;
        }
        return true;
    }

    public static Delegate? Remove(Delegate? source, Delegate? value)
    {
        if (source is null || value is null) return source;
        if (source.GetType() != value.GetType()) throw new ArgumentException("Delegate types must match.");
        int remaining = source.Count - value.Count;
        for (int start = remaining; start >= 0; start--)
        {
            if (!source.Matches(start, value)) continue;
            if (remaining == 0) return null;
            if (remaining == 1) return source.At(start == 0 ? value.Count : 0);
            var items = new Delegate[remaining];
            for (int i = 0; i < remaining; i++)
                items[i] = source.At(i < start ? i : i + value.Count);
            return source.Wrap(items);
        }
        return source;
    }

    public static Delegate? RemoveAll(Delegate? source, Delegate? value)
    {
        while (true)
        {
            Delegate? next = Remove(source, value);
            if (ReferenceEquals(next, source)) return source;
            source = next;
        }
    }
    public override bool Equals(object? obj) => obj is Delegate d && d.GetType() == GetType() &&
        d.Count == Count && Matches(0, d);
    public override int GetHashCode()
    {
        int hash = 0;
        for (int i = 0; i < Count; i++) hash = unchecked(hash * 33 + At(i)._functionPointer.GetHashCode());
        return hash;
    }
    public static bool operator ==(Delegate? d1, Delegate? d2) =>
        ReferenceEquals(d1, d2) || (d1 is not null && d1.Equals(d2));
    public static bool operator !=(Delegate? d1, Delegate? d2) => !(d1 == d2);
}
