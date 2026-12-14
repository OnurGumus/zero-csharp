#nullable enable
using System;

namespace ZeroScript;

/// <summary>The named, read-only input record visible to a script.</summary>
public abstract class ScriptInput
{
    public const int MaxFields = 16;
    internal readonly string Name;
    internal int Count { get; private set; }
    readonly Field[] _fields = new Field[MaxFields];
    bool _frozen;

    internal ScriptInput(string name) => Name = name;

    internal abstract class Field(string name, uint required, int cost, ScriptEngine.Kind type)
    {
        internal readonly string Name = name;
        internal readonly uint Required = required;
        internal readonly int Cost = cost;
        internal readonly ScriptEngine.Kind Type = type;
    }

    internal Field this[int index] => _fields[index];
    internal void Freeze() => _frozen = true;

    internal bool CanAdd(string name, uint required, int cost)
    {
        if (_frozen || Count == MaxFields || required == 0 || cost <= 0 ||
            !ScriptEngine.ValidHostName(Name) || !ScriptEngine.ValidHostName(name))
            return false;
        for (int i = 0; i < Count; i++)
            if (_fields[i].Name == name) return false;
        return true;
    }

    internal void Add(Field field) => _fields[Count++] = field;
}

/// <summary>Declare trusted field readers before attaching the schema to an engine.</summary>
public sealed class ScriptInput<T>(string name) : ScriptInput(name)
{
    internal sealed class Reader(string field, uint required, int cost, ScriptEngine.Kind type)
        : Field(field, required, cost, type)
    {
        internal Func<T, int>? Integer;
        internal Func<T, bool>? Boolean;
        internal Func<T, string>? Text;
    }

    public bool TryAddInt(string field, uint required, Func<T, int> read, int cost = 1)
    {
        if (read is null || !CanAdd(field, required, cost)) return false;
        Add(new Reader(field, required, cost, ScriptEngine.Kind.Int) { Integer = read });
        return true;
    }

    public bool TryAddBool(string field, uint required, Func<T, bool> read, int cost = 1)
    {
        if (read is null || !CanAdd(field, required, cost)) return false;
        Add(new Reader(field, required, cost, ScriptEngine.Kind.Bool) { Boolean = read });
        return true;
    }

    public bool TryAddString(string field, uint required, Func<T, string> read, int cost = 1)
    {
        if (read is null || !CanAdd(field, required, cost)) return false;
        Add(new Reader(field, required, cost, ScriptEngine.Kind.String) { Text = read });
        return true;
    }
}

public sealed partial class ScriptEngine
{
    /// <summary>Freeze the input schema and optional callback table.</summary>
    public ScriptEngine(ScriptInput fields, ScriptHost? host = null, bool compact = false)
        : this(compact)
    {
        fields.Freeze();
        host?.Freeze();
        _calls = new BoundHost(host, fields);
    }

    /// <summary>Snapshot referenced fields in registration order. No reference
    /// to the supplied value is retained by the engine.</summary>
    public ScriptStatus StartWith<T>(T source, int input = 0, int fuel = 100000,
                                     int heapWords = MaxHeapWords, int stackSlots = MaxStackSlots,
                                     int callDepth = MaxCallDepth, uint permissions = 0,
                                     string text = "")
    {
        if (BeginStart(input, fuel, heapWords, stackSlots, callDepth, permissions, text, true)
            != ScriptStatus.Running) return Status;
        if (_calls?.Input is not ScriptInput<T> schema || source is null)
            return Status = ScriptStatus.InvalidInput;

        for (int i = 0; i < schema.Count; i++)
        {
            if ((_calls.UsedFields & (1u << i)) == 0) continue;
            var reader = (ScriptInput<T>.Reader)schema[i];
            if (!ChargeInput(reader.Cost)) return Status;
            Status = ScriptStatus.InHostCall;
            try
            {
                int value;
                if (reader.Type == Kind.String)
                {
                    string field = reader.Text!(source);
                    if (field is null) return Status = ScriptStatus.InvalidInput;
                    value = SnapshotString(field);
                    if (value < 0) return Status;
                }
                else if (reader.Type == Kind.Bool)
                    value = reader.Boolean!(source) ? 1 : 0;
                else
                    value = reader.Integer!(source);
                _calls.Values![i] = value;
                Status = ScriptStatus.Running;
            }
            finally
            {
                if (Status == ScriptStatus.InHostCall) Status = ScriptStatus.HostError;
            }
        }
        return Status = FuelRemaining == 0 ? ScriptStatus.FuelExhausted : ScriptStatus.Running;
    }

    bool ChargeInput(int cost)
    {
        int next = Bounds.AfterCharge(FuelRemaining, cost);
        if (next < 0)
        {
            FuelRemaining = 0;
            Status = ScriptStatus.FuelExhausted;
            return false;
        }
        FuelRemaining = next;
        return true;
    }
}
