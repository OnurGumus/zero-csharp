#nullable enable
using System;

namespace ZeroScript;

/// <summary>Trusted functions visible to a script. Attaching to an engine
/// freezes the table so verified calls keep their original bindings.</summary>
public sealed partial class ScriptHost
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
    }

    internal abstract class SyncEntry(string name, uint required, int cost, int arity, bool predicate)
        : Entry(name, required, cost, arity, predicate)
    {
        internal abstract int Invoke(int a, int b);
    }

    sealed class Source(string name, uint required, int cost, Func<int> call)
        : SyncEntry(name, required, cost, 0, false)
    {
        internal override int Invoke(int a, int b) => call();
    }

    sealed class Unary(string name, uint required, int cost, Func<int, int> call)
        : SyncEntry(name, required, cost, 1, false)
    {
        internal override int Invoke(int a, int b) => call(a);
    }

    sealed class Binary(string name, uint required, int cost, Func<int, int, int> call)
        : SyncEntry(name, required, cost, 2, false)
    {
        internal override int Invoke(int a, int b) => call(a, b);
    }

    sealed class Predicate(string name, uint required, int cost, Func<int, bool> call)
        : SyncEntry(name, required, cost, 1, true)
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
    abstract class HostState(ScriptHost? table, ScriptInput? input)
    {
        internal readonly ScriptHost? Table = table;
        internal readonly ScriptInput? Input = input;
        internal readonly int[]? Values = input == null ? null : new int[input.Count];
        internal uint UsedFields;
        internal uint Required;
        internal abstract void Reset();
        internal abstract ScriptStatus Start(uint permissions, bool supplied);
        internal abstract void Step(ScriptEngine vm, ref int slice);
    }

    sealed class BoundHost(ScriptHost? host, ScriptInput? input = null) : HostState(host, input)
    {
        int _debt;

        internal override void Reset() => Required = UsedFields = 0;

        internal override ScriptStatus Start(uint permissions, bool supplied)
        {
            _debt = 0;
            if (!Bounds.Permitted(Required, permissions)) return ScriptStatus.PermissionDenied;
            if (!supplied && UsedFields != 0) return ScriptStatus.InvalidInput;
            return ScriptStatus.Running;
        }

        // Keep the instruction pointer and arguments fixed across partial
        // charges. No host side effect until the full cost has been paid.
        internal override void Step(ScriptEngine vm, ref int slice)
        {
            var instruction = vm._code[vm._ip];
            if (instruction.Op == Op.InputField)
            {
                // The reader was paid at StartWith. Loading its saved value
                // has the same cost as a local and never calls host code.
                vm.FuelRemaining--;
                slice--;
                vm.Push(Values![instruction.Arg]);
                vm._ip++;
                return;
            }
            ScriptHost.Entry fn = Table![instruction.Arg];
            if (_debt == 0) _debt = fn.Cost;
            int paid = Bounds.Slice(_debt, slice);
            _debt -= paid;
            slice -= paid;
            vm.FuelRemaining -= paid;
            if (_debt != 0) return;

            int first = Bounds.CallResultSlot(vm._sp, fn.Arity, vm._stackLimit);
            if (first < 0)
            {
                vm.Status = ScriptStatus.StackLimitExceeded;
                return;
            }
            if (instruction.Op == Op.Await)
            {
                // Paid exactly once. Keep the arguments and instruction in
                // place until RunAsync supplies the result.
                vm.Status = ScriptStatus.AwaitingHost;
                return;
            }
            vm.Status = ScriptStatus.InHostCall;
            try
            {
                var sync = (ScriptHost.SyncEntry)fn;
                int result = sync.Invoke(fn.Arity > 0 ? vm._stack[first] : 0,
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
