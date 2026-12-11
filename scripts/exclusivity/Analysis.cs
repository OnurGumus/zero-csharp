// Follows the views of collection storage through one method's IL: an
// abstract run over every path, where each stack slot and local is plain,
// a view (fresh, or stale once caller code may have run since it was
// taken), or the address of a local.

using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

enum Kind : byte { Plain, View, LocalAddress, Argument }

readonly record struct Value(Kind Kind, bool Stale = false, string Origin = null, string Sink = null, int Local = -1)
{
    public static readonly Value Plain = new(Kind.Plain);
    public bool IsView => Kind == Kind.View;

    // The worse of two: a view over plain, stale over fresh.
    public static Value Join(Value a, Value b)
    {
        if (a == b)
            return a;
        if (a.IsView && b.IsView)
            return a.Stale || !b.Stale ? a : b;
        if (a.IsView)
            return a;
        if (b.IsView)
            return b;
        return a.Kind == b.Kind && a.Local == b.Local ? a : Plain;
    }
}

sealed class State : IFlowState<State>
{
    public Value[] Locals;
    public List<Value> Stack;
    // A view this member has set through a ref or out parameter.
    public Value Out = Value.Plain;

    public State Copy() => new() { Locals = (Value[])Locals.Clone(), Stack = new List<Value>(Stack), Out = Out };

    public State EmptyStack(bool withException)
    {
        var s = new State { Locals = Locals, Stack = new List<Value>(), Out = Out };
        if (withException)
            s.Stack.Add(Value.Plain);
        return s;
    }

    public bool Join(State other) => Join(other, true, true);

    // Caller code may change the collection: every view held now is stale.
    public void MakeStale(string sink)
    {
        for (int l = 0; l < Locals.Length; l++)
            if (Locals[l].IsView && !Locals[l].Stale)
                Locals[l] = Locals[l] with { Stale = true, Sink = sink };
        for (int k = 0; k < Stack.Count; k++)
            if (Stack[k].IsView && !Stack[k].Stale)
                Stack[k] = Stack[k] with { Stale = true, Sink = sink };
        if (Out.IsView && !Out.Stale)
            Out = Out with { Stale = true, Sink = sink };
    }

    // Joins other into this; whether this changed.
    public bool Join(State other, bool locals = true, bool stack = true)
    {
        bool changed = false;
        if (locals)
        {
            Value o = Value.Join(Out, other.Out);
            changed = o != Out;
            Out = o;
        }
        if (locals)
            for (int l = 0; l < Locals.Length; l++)
            {
                Value v = Value.Join(Locals[l], other.Locals[l]);
                if (v != Locals[l])
                {
                    Locals[l] = v;
                    changed = true;
                }
            }
        if (stack)
            for (int s = 0; s < Math.Min(Stack.Count, other.Stack.Count); s++)
            {
                Value v = Value.Join(Stack[s], other.Stack[s]);
                if (v != Stack[s])
                {
                    Stack[s] = v;
                    changed = true;
                }
            }
        return changed;
    }
}

sealed class Analysis
{
    readonly World _world;
    readonly Module _module;
    readonly MethodDefinitionHandle _handle;
    readonly SortedSet<string> _found;
    readonly string _where;
    readonly bool _markedView;
    Instruction[] _il;
    readonly Dictionary<int, Callee> _callees = new();

    public Analysis(World world, Module module, MethodDefinitionHandle handle, SortedSet<string> found)
    {
        _world = world;
        _module = module;
        _handle = handle;
        _found = found;
        _where = module.MethodName(handle);
        _markedView = module.HasAttribute(handle, "StorageViewAttribute");
    }

    bool IsViewSource(Callee callee)
    {
        foreach (MethodRef target in callee.Targets)
            if (target.Module.HasAttribute(target.Handle, "StorageViewAttribute"))
                return true;
        return false;
    }

    Callee CalleeAt(int n)
    {
        if (!_callees.TryGetValue(n, out var callee))
            _callees[n] = callee = _module.ResolveCallee(_il[n].Token);
        return callee;
    }

    void Report(string what) => _found.Add($"{_where}: {what}");

    public void Run()
    {
        _il = _module.Body(_handle);
        if (_il is null)
            return;
        // Only methods that take a view.
        bool takesView = false;
        for (int n = 0; n < _il.Length && !takesView; n++)
            if (_il[n].Op is 0x28 or 0x6F or 0x73 && IsViewSource(CalleeAt(n)))
                takesView = true;
        if (!takesView)
            return;

        var start = new State { Locals = Enumerable.Repeat(Value.Plain, IlFlow.LocalCount(_module, _handle)).ToArray(), Stack = new List<Value>() };
        IlFlow.Run(_module, _handle, _il, start, (n, state) =>
        {
            Step(n, state, out bool fallsThrough);
            return fallsThrough;
        });
    }

    // A value as read: the address of a local stands for what it holds.
    static Value Seen(State s, Value v) => v.Kind == Kind.LocalAddress && v.Local < s.Locals.Length ? s.Locals[v.Local] : v;

    Value Pop(State s)
    {
        if (s.Stack.Count == 0)
            return Value.Plain; // unreachable in valid IL
        Value v = s.Stack[^1];
        s.Stack.RemoveAt(s.Stack.Count - 1);
        return v;
    }

    void Pop(State s, int count)
    {
        for (int c = 0; c < count; c++)
            Pop(s);
    }

    void Step(int n, State s, out bool fallsThrough)
    {
        Instruction i = _il[n];
        fallsThrough = true;
        int op = i.Op;
        switch (op)
        {
            case >= 0x02 and <= 0x05: s.Stack.Add(new Value(Kind.Argument)); return;                 // ldarg.0-3
            case >= 0x06 and <= 0x09: s.Stack.Add(Local(s, op - 0x06)); return;                        // ldloc.0-3
            case >= 0x0A and <= 0x0D: Store(s, op - 0x0A, Pop(s)); return;                             // stloc.0-3
            case 0x0E or 0xFE09: s.Stack.Add(new Value(Kind.Argument)); return;                        // ldarg
            case 0x0F or 0xFE0A: s.Stack.Add(new Value(Kind.Argument)); return;                        // ldarga
            case 0x10 or 0xFE0B: Pop(s); return;                                                       // starg
            case 0x11 or 0xFE0C: s.Stack.Add(Local(s, i.Operand)); return;                             // ldloc
            case 0x12 or 0xFE0D: s.Stack.Add(new Value(Kind.LocalAddress, Local: i.Operand)); return;  // ldloca
            case 0x13 or 0xFE0E: Store(s, i.Operand, Pop(s)); return;                                  // stloc
            case 0x25: s.Stack.Add(s.Stack.Count > 0 ? s.Stack[^1] : Value.Plain); return;            // dup
            case 0x26: Pop(s); return;                                                                 // pop
            case 0x27 or 0x7A or 0xDC or 0xFE1A: s.Stack.Clear(); fallsThrough = false; return;       // jmp, throw, endfinally, rethrow
            case 0xFE11: Pop(s); fallsThrough = false; return;                                         // endfilter
            case 0x2A:                                                                                 // ret
            {
                if (s.Stack.Count > 0)
                {
                    Value v = Pop(s);
                    if (v.IsView && !_markedView)
                        Report($"{v.Origin} returned by a member not marked [StorageView]");
                    else if (v.IsView && v.Stale)
                        Report($"{v.Origin} returned after {v.Sink}");
                }
                if (s.Out.IsView && s.Out.Stale)
                    Report($"{s.Out.Origin} set through a ref or out, then {s.Out.Sink} ran before the return");
                fallsThrough = false;
                return;
            }
            case 0x2B or 0x38: fallsThrough = false; return;                                           // br
            case 0xDD or 0xDE: s.Stack.Clear(); fallsThrough = false; return;                         // leave
            case 0x2C or 0x2D or 0x39 or 0x3A or 0x45: Pop(s); return;                                 // brfalse, brtrue, switch
            case (>= 0x2E and <= 0x37) or (>= 0x3B and <= 0x44): Pop(s, 2); return;                   // compare and branch
            case 0x28 or 0x6F or 0x73: Call(n, s); return;                                             // call, callvirt, newobj
            case 0x29: Calli(n, s); return;
            case 0x71:                                                                                 // ldobj
            {
                Value address = Through(Pop(s), "read");
                s.Stack.Add(address.Kind == Kind.LocalAddress ? Local(s, address.Local) : Value.Plain);
                return;
            }
            case >= 0x46 and <= 0x50:                                                                  // ldind
                Through(Pop(s), "read");
                s.Stack.Add(Value.Plain);
                return;
            case 0x81:                                                                                 // stobj
            {
                Value v = Pop(s);
                Value address = Through(Pop(s), "written");
                StoreThrough(s, address, v);
                return;
            }
            case (>= 0x51 and <= 0x57) or 0xDF:                                                        // stind
            {
                Value v = Pop(s);
                Value address = Through(Pop(s), "written");
                StoreThrough(s, address, v);
                return;
            }
            case 0xFE15:                                                                               // initobj
            {
                Value address = Through(Pop(s), "written");
                if (address.Kind == Kind.LocalAddress)
                    Store(s, address.Local, Value.Plain);
                return;
            }
            case 0x7B:                                                                                 // ldfld
                Through(Pop(s), "read");
                s.Stack.Add(Value.Plain);
                return;
            case 0x7C:                                                                                 // ldflda
            {
                // A field of the item: the same view.
                Value v = Seen(s, Pop(s));
                s.Stack.Add(v.IsView ? v : Value.Plain);
                return;
            }
            case 0x7D:                                                                                 // stfld
            {
                Value v = Pop(s);
                Through(Pop(s), "written");
                if (v.IsView)
                    Report($"{v.Origin} kept in field {FieldName(i.Token)}");
                return;
            }
            case 0x80:                                                                                 // stsfld
            {
                Value v = Pop(s);
                if (v.IsView)
                    Report($"{v.Origin} kept in static {FieldName(i.Token)}");
                return;
            }
        }

        var (pops, pushes) = IlFlow.Effect(op);
        Pop(s, pops);
        for (int p = 0; p < pushes; p++)
            s.Stack.Add(Value.Plain);
    }

    // An address read or written through: a ref into a collection's
    // storage (a [StorageView] member's ref, or one into a view's span)
    // that went stale is reported. Returns the address as it was.
    Value Through(Value address, string how)
    {
        if (address.IsView && address.Stale)
            Report($"{address.Origin} {how} through after {address.Sink}");
        return address;
    }

    Value Local(State s, int local) => local < s.Locals.Length ? s.Locals[local] : Value.Plain;

    static void Store(State s, int local, Value v)
    {
        if (local < s.Locals.Length)
            s.Locals[local] = v.Kind is Kind.LocalAddress or Kind.Argument ? Value.Plain : v;
    }

    void StoreThrough(State s, Value address, Value v)
    {
        if (address.Kind == Kind.LocalAddress)
            Store(s, address.Local, v);
        else if (v.IsView)
        {
            if (address.Kind == Kind.Argument)
            {
                if (!_markedView)
                    Report($"{v.Origin} set through a ref or out by a member not marked [StorageView]");
                else if (v.Stale)
                    Report($"{v.Origin} set through a ref or out after {v.Sink}");
                else
                    s.Out = v;
            }
            else
                Report($"{v.Origin} kept through a pointer or ref");
        }
    }

    string FieldName(int token)
    {
        EntityHandle handle = MetadataTokens.EntityHandle(token);
        MetadataReader r = _module.Reader;
        return handle.Kind switch
        {
            HandleKind.FieldDefinition => r.GetString(r.GetFieldDefinition((FieldDefinitionHandle)handle).Name),
            HandleKind.MemberReference => r.GetString(r.GetMemberReference((MemberReferenceHandle)handle).Name),
            _ => "?",
        };
    }

    void Call(int n, State s)
    {
        Instruction i = _il[n];
        Callee callee = CalleeAt(n);
        int constrained = n > 0 && _il[n - 1].Op == 0xFE16 ? _il[n - 1].Token : 0;
        bool neverReturns = callee.Targets.Count > 0 && callee.Targets.All(t => t.Module.NeverReturns(t.Handle));
        bool throws = n + 1 < _il.Length && _il[n + 1].Op == 0x7A;
        string sink = neverReturns || throws ? null : _world.RunsCaller(callee, _module.DirectReason(i.Op, callee, constrained));
        bool newobj = i.Op == 0x73;
        int argCount = callee.ParameterCount + (callee.HasThis && !newobj ? 1 : 0);
        var args = new Value[argCount];
        for (int a = argCount - 1; a >= 0; a--)
            args[a] = Pop(s);

        string calleeName = callee.Name;
        bool lengthOnly = callee.DeclaredOnSpan && (calleeName.EndsWith("::get_Length") || calleeName.EndsWith("::get_IsEmpty"));
        Value derived = Value.Plain;
        foreach (Value arg in args)
        {
            Value v = Seen(s, arg);
            if (!v.IsView)
                continue;
            if (derived.Kind == Kind.Plain || (v.Stale && !derived.Stale))
                derived = v;
            if (lengthOnly)
                continue;
            if (v.Stale)
                Report($"{v.Origin} read after {v.Sink}");
            else if (sink is not null)
                Report($"{v.Origin} passed into {calleeName}, which may run caller code ({sink})");
            else if (newobj && !callee.DeclaredOnSpan)
                Report($"{v.Origin} kept in a new {calleeName.Split("::")[0]}");
        }

        if (sink is not null)
            s.MakeStale(sink);

        bool source = IsViewSource(callee);
        var fresh = new Value(Kind.View, Origin: calleeName);
        // Out parameters: a source's spans are views; anything else's are not.
        int first = callee.HasThis && !newobj ? 1 : 0;
        for (int p = 0; p < callee.SpanByRef.Length; p++)
            if (callee.SpanByRef[p] && args[first + p].Kind == Kind.LocalAddress)
                Store(s, args[first + p].Local, source ? fresh : Value.Plain);

        if (newobj)
            s.Stack.Add(Value.Plain);
        else if (callee.ReturnsValue)
            s.Stack.Add(source && (callee.ReturnsSpan || callee.ReturnsRef) ? fresh
                // (One from a stale view was reported at this call already.)
                : (callee.ReturnsSpan || callee.ReturnsRef) && derived.IsView && !derived.Stale ? derived
                : Value.Plain);
    }

    void Calli(int n, State s)
    {
        Instruction i = _il[n];
        EntityHandle handle = MetadataTokens.EntityHandle(i.Token);
        BlobReader sig = _module.Reader.GetBlobReader(_module.Reader.GetStandaloneSignature((StandaloneSignatureHandle)handle).Signature);
        SignatureHeader header = sig.ReadSignatureHeader();
        int count = sig.ReadCompressedInteger();
        bool returns = sig.ReadSignatureTypeCode() != SignatureTypeCode.Void;
        Pop(s); // the function pointer
        // A hook of the library's own runs caller code only if what it
        // points at does.
        Callee hook = _module.HookCallee(_il, n);
        string sink = hook is null ? "a function pointer" : _world.RunsCaller(hook, null);
        for (int a = 0; a < count + (header.IsInstance ? 1 : 0); a++)
        {
            Value v = Seen(s, Pop(s));
            if (v.IsView && (v.Stale || sink is not null))
                Report(v.Stale ? $"{v.Origin} read after {v.Sink}" : $"{v.Origin} passed into {sink}");
        }
        if (sink is not null)
            s.MakeStale(sink);
        if (returns)
            s.Stack.Add(Value.Plain);
    }
}
