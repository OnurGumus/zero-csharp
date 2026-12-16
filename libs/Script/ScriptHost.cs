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

    // Entries live inline in the table allocated with the host. Registering
    // a callback must not retain a wrapper made in the caller's object scope.
    internal readonly struct Entry(string name, uint required, int cost, int arity,
                                   Delegate callback, bool predicate, bool isAsync, IReceiver? receiver)
    {
        internal readonly string Name = name;
        internal readonly uint Required = required;
        internal readonly int Cost = cost;
        internal readonly int Arity = arity;
        internal readonly Delegate Callback = callback;
        internal readonly bool Predicate = predicate;
        internal readonly bool IsAsync = isAsync;
        internal readonly IReceiver? Receiver = receiver;
        internal string Root => Receiver?.Name ?? Name;

        internal int Invoke(int a, int b)
        {
            if (Receiver != null) return Receiver.Invoke(this, a, b);
            if (Predicate) return ((Func<int, bool>)Callback)(a) ? 1 : 0;
            if (Arity == 0) return ((Func<int>)Callback)();
            if (Arity == 1) return ((Func<int, int>)Callback)(a);
            return ((Func<int, int, int>)Callback)(a, b);
        }
    }

    bool Register(string name, uint required, int cost, int arity, Delegate callback,
                  bool predicate = false, bool isAsync = false, IReceiver? receiver = null)
    {
        if (_frozen || Count == MaxFunctions || required == 0 || cost <= 0 ||
            callback is null || name is null || !ScriptEngine.ValidHostName(name)) return false;
        if (receiver != null && (receiver.Name is null || !ScriptEngine.ValidHostName(receiver.Name)))
            return false;
        for (int i = 0; i < Count; i++)
        {
            var other = _entries[i];
            if (other.Root != (receiver?.Name ?? name)) continue;
            if (receiver != other.Receiver || other.Name == name) return false;
        }
        _entries[Count++] = new Entry(name, required, cost, arity, callback, predicate, isAsync, receiver);
        return true;
    }

    public bool TryAdd(string name, uint required, int cost, Func<int> call)
        => Register(name, required, cost, 0, call);

    public bool TryAdd(string name, uint required, int cost, Func<int, int> call)
        => Register(name, required, cost, 1, call);

    public bool TryAdd(string name, uint required, int cost, Func<int, int, int> call)
        => Register(name, required, cost, 2, call);

    public bool TryAddPredicate(string name, uint required, int cost, Func<int, bool> call)
        => Register(name, required, cost, 1, call, predicate: true);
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
