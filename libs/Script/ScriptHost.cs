#nullable enable
using System;

namespace ZeroScript;

/// <summary>Trusted functions visible to a script. Attaching to an engine
/// freezes the table so verified calls keep their original bindings.</summary>
public sealed class ScriptHost
{
    public const int MaxFunctions = 16;
    readonly Entry[] _entries = new Entry[MaxFunctions];
    internal int Count { get; private set; }
    internal Entry this[int id] => _entries[id];
    internal void Freeze() => _frozen = true;
    bool _frozen;

    internal abstract class Entry(string name, uint required, int cost, int arity, bool predicate)
    {
        internal readonly string Name = name;
        internal readonly uint Required = required;
        internal readonly int Cost = cost;
        internal readonly int Arity = arity;
        internal readonly bool Predicate = predicate;
        internal abstract int Invoke(int a, int b);
    }

    sealed class Source(string name, uint required, int cost, Func<int> call)
        : Entry(name, required, cost, 0, false)
    {
        internal override int Invoke(int a, int b) => call();
    }

    sealed class Unary(string name, uint required, int cost, Func<int, int> call)
        : Entry(name, required, cost, 1, false)
    {
        internal override int Invoke(int a, int b) => call(a);
    }

    sealed class Binary(string name, uint required, int cost, Func<int, int, int> call)
        : Entry(name, required, cost, 2, false)
    {
        internal override int Invoke(int a, int b) => call(a, b);
    }

    sealed class Predicate(string name, uint required, int cost, Func<int, bool> call)
        : Entry(name, required, cost, 1, true)
    {
        internal override int Invoke(int a, int b) => call(a) ? 1 : 0;
    }

    bool CanAdd(string name, uint required, int cost)
    {
        if (_frozen || Count == MaxFunctions || required == 0 || cost <= 0 ||
            name is null || !ScriptEngine.ValidHostName(name)) return false;
        for (int i = 0; i < Count; i++)
            if (_entries[i].Name == name) return false;
        return true;
    }

    public bool TryAdd(string name, uint required, int cost, Func<int> call)
    {
        if (call is null || !CanAdd(name, required, cost)) return false;
        _entries[Count++] = new Source(name, required, cost, call);
        return true;
    }

    public bool TryAdd(string name, uint required, int cost, Func<int, int> call)
    {
        if (call is null || !CanAdd(name, required, cost)) return false;
        _entries[Count++] = new Unary(name, required, cost, call);
        return true;
    }

    public bool TryAdd(string name, uint required, int cost, Func<int, int, int> call)
    {
        if (call is null || !CanAdd(name, required, cost)) return false;
        _entries[Count++] = new Binary(name, required, cost, call);
        return true;
    }

    public bool TryAddPredicate(string name, uint required, int cost, Func<int, bool> call)
    {
        if (call is null || !CanAdd(name, required, cost)) return false;
        _entries[Count++] = new Predicate(name, required, cost, call);
        return true;
    }
}

public sealed partial class ScriptEngine
{
    // The formula-only build never constructs a BoundHost. Virtual dispatch
    // keeps the callback machinery out of the small-machine binary.
    abstract class HostState(ScriptHost table)
    {
        internal readonly ScriptHost Table = table;
        internal uint Required;
        internal abstract bool Start(uint permissions);
        internal abstract void Step(ScriptEngine vm, ref int slice);
    }

    sealed class BoundHost(ScriptHost host) : HostState(host)
    {
        int _debt;

        internal override bool Start(uint permissions)
        {
            _debt = 0;
            return Bounds.Permitted(Required, permissions);
        }

        // Keep the instruction pointer and arguments fixed across partial
        // charges. No host side effect until the full cost has been paid.
        internal override void Step(ScriptEngine vm, ref int slice)
        {
            ScriptHost.Entry fn = Table[vm._code[vm._ip].Arg];
            if (_debt == 0) _debt = fn.Cost;
            int paid = Bounds.Slice(_debt, slice);
            _debt -= paid;
            slice -= paid;
            vm.FuelRemaining -= paid;
            if (_debt != 0) return;

            int first = vm._sp - fn.Arity;
            if (first >= vm._stackLimit)
            {
                vm.Status = ScriptStatus.StackLimitExceeded;
                return;
            }
            vm.Status = ScriptStatus.InHostCall;
            try
            {
                int result = fn.Invoke(fn.Arity > 0 ? vm._stack[first] : 0,
                                       fn.Arity > 1 ? vm._stack[first + 1] : 0);
                vm._stack[first] = result;
                vm._sp = first + 1;
                vm._ip++;
                vm.Status = ScriptStatus.Running;
            }
            finally
            {
                // On .NET propagate the exception and prevent a second call.
                if (vm.Status == ScriptStatus.InHostCall) vm.Status = ScriptStatus.HostError;
            }
        }
    }
}
