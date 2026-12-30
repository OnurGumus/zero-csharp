// The abstract run over one method's IL that scripts/thread-capture and the
// SDK's ZERO028 share the rules of (Program.cs says what is reported).
//
// Two kinds of run:
//
//   hand-offs  over every method: finds the delegates given to another
//              thread (Task.RunOnThread, Parallel.For/ForEach/Invoke, a query's
//              Where or Select), and after a RunOnThread, the captured
//              arenas and collections the method still uses before it
//              waits for that thread
//   changes    over a body that runs on several threads at once, with the
//              arguments that every thread shares (the closure, the state):
//              whether it adds to, grows, removes from or allocates in
//              something reached from them, here or in what it calls,
//              outside a lock

// (Also compiled into the SDK's zero-bitcode, whose project has nullable on.)
#nullable disable

using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

enum VKind : byte { Plain, Index, Shared, LocalAddress, FieldAddress, ElementAddress, Obj, Fn, Delegate, Task, Unknown }

// What a stack slot or local holds. Shared: reached from what the threads
// share (Key: how, for reports). Obj: an object or struct the method can
// name again (Key: "this", "new@12", "this.<>8__1"). Fn: ldftn's method
// (Token). Delegate: a delegate over Fn's method (Token) and an Obj (Key).
// Task: what a RunOnThread at Id returned, or a snapshot of tasks at Key
// (WhenAll or an array load). Src: the local or argument a
// plain value was loaded from ("loc:2", "arg:1"), for what F# closures copy.
readonly record struct V(VKind Kind, string Key = null, int Local = -1, int Token = 0, int Id = -1, string Src = null,
    ImmutableHashSet<V> PossibleTargets = null)
{
    public static readonly V Plain = new(VKind.Plain);

    // After a merge a write can hit any of these arrays, but a wait
    // through that value cannot be credited to a particular one.
    public ImmutableHashSet<V> Targets => Kind is VKind.Obj or VKind.ElementAddress or VKind.LocalAddress or VKind.FieldAddress
        ? ImmutableHashSet.Create(this) : PossibleTargets ?? ImmutableHashSet<V>.Empty;

    public bool Covers(Hand hand, ImmutableHashSet<TaskSlot> slots) =>
        Kind == VKind.Task && (Key is null ? Id == hand.Id : slots.Contains(new TaskSlot(Key)));

    // Values only go up: Plain (or an object) -> a delegate or task ->
    // Unknown -> Shared, so a loop's states settle. Unknown is two values
    // that differ, and is used as Plain is.
    public static V Join(V a, V b)
    {
        if (a == b)
            return a;
        // An argument and its local alias can have different Src values
        // but still name the same array. A merged ref may name any slot.
        if (a.Kind == VKind.Obj && b.Kind == VKind.Obj && a.Key == b.Key)
            return a with { Src = null };
        if (a.Kind == VKind.ElementAddress && b.Kind == VKind.ElementAddress && a.Key == b.Key)
            return a with { Id = TaskSlot.Any };
        if (a.Kind == VKind.Shared)
            return a;
        if (b.Kind == VKind.Shared)
            return b;
        // C# caches a lambda that captures nothing in a static: the
        // delegate made on one path is the one read on the other.
        if (a.Kind == VKind.Delegate && b.Kind == VKind.Plain)
            return a;
        if (b.Kind == VKind.Delegate && a.Kind == VKind.Plain)
            return b;
        var keys = a.Targets.Union(b.Targets);
        // Record equality compares the set by reference. Reuse it when
        // no new alias arrived so the worklist settles.
        if (a.Kind == VKind.Unknown && a.Targets.SetEquals(keys))
            return a;
        return new V(VKind.Unknown, PossibleTargets: keys.IsEmpty ? null : keys);
    }
}

// One captured value given to a thread that hasn't been waited for: the
// field of an object ("obj:new@12.list") or an F# closure's copy of a local
// or argument ("loc:2"), what to call it, and the RunOnThread (Id).
// Locked: the thread's lambda takes a lock (so a use under a lock here is
// taken to be under the same one).
readonly record struct Hand(string Target, string What, int Id, bool Locked = false, bool ResolvesOnly = false);

// A known array index identifies a slot even across branches. For an
// unknown index, distinguish stores by IL offset.
readonly record struct ActionSlot(string Array, int? Index, int Store, V Action);

// One possible layout of a task in an array. A task may be in several
// slots at once. Keep layouts separate: {0,1} or {0,2} still guarantees
// a copy after a write to 0, whereas {0} or {0,1} does not. A snapshot
// has no positions because later stores cannot change it.
readonly record struct TaskSlot(string Group, ImmutableHashSet<int> Positions = null)
{
    public const int Any = -1;
    public static bool MayOverwrite(int stored, int written) => stored == Any || written == Any || stored == written;

    public bool Equals(TaskSlot other) => Group == other.Group &&
        (Positions == other.Positions || Positions != null && other.Positions != null && Positions.SetEquals(other.Positions));
    public override int GetHashCode() => HashCode.Combine(Group, Positions?.Count);

    public static bool Covers(ImmutableHashSet<TaskSlot> slots, string array, int index)
    {
        bool found = false;
        foreach (var slot in slots)
            if (slot.Group == array)
            {
                if (index != Any && !slot.Positions.Contains(index))
                    return false;
                found = true;
            }
        return found;
    }

    public static ImmutableHashSet<TaskSlot> Join(ImmutableHashSet<TaskSlot> left, ImmutableHashSet<TaskSlot> right)
    {
        var result = ImmutableHashSet<TaskSlot>.Empty;
        foreach (var group in left.Union(right).GroupBy(s => s.Group))
        {
            if (!group.Any(left.Contains) || !group.Any(right.Contains))
                continue;
            // Bound the number of layouts on loops and branch-heavy paths.
            // Widen to a guaranteed member at an unknown position.
            if (group.Count() > 32 || group.Any(s => s.Positions is { Count: 1 } p && p.Contains(Any)))
                result = result.Add(new TaskSlot(group.Key, ImmutableHashSet.Create(Any)));
            else
                result = result.Union(group);
        }
        return result;
    }

    public static ImmutableHashSet<TaskSlot> Write(ImmutableHashSet<TaskSlot> slots, string array, int index, bool storesTask)
    {
        // External arrays (parameters and fields of unknown origin) may
        // alias. Only the actual destination gains a known member.
        static bool External(string key) => key.StartsWith("arg:", StringComparison.Ordinal)
            || key.StartsWith("field:", StringComparison.Ordinal);
        bool external = External(array);
        var result = slots;
        bool seen = false;
        foreach (var slot in slots)
        {
            bool same = slot.Group == array;
            if (!same && !(external && External(slot.Group)))
                continue;
            seen |= same;
            var positions = storesTask && same ? slot.Positions.Add(index)
                : slot.Positions.Except(slot.Positions.Where(i => MayOverwrite(i, index)));
            if (positions.IsEmpty) // this path may no longer contain the task
                result = result.Except(result.Where(s => s.Group == slot.Group));
            else if (result.Contains(slot))
                result = result.Remove(slot).Add(new TaskSlot(slot.Group, positions));
        }
        if (storesTask && !seen)
            result = result.Add(new TaskSlot(array, ImmutableHashSet.Create(index)));
        return result;
    }
}

sealed class FlowState : IFlowState<FlowState>
{
    public V[] Locals;
    public List<V> Stack;
    // A provider built in an object scope may be backed by an arena.
    // Track only paths reaching the hand-off, including loop back edges.
    public bool SawObjectScope, MayHaveScopedProvider;
    public int Held;               // locks held (Monitor, Lock, SpinLock)
    // For each pending hand-off, the slots known to wait for that thread.
    public Dictionary<Hand, ImmutableHashSet<TaskSlot>> Handed;

    // Delegates stored in a params array that Parallel.Invoke may receive.
    public HashSet<ActionSlot> Actions;

    // Arrays, tasks and awaiters stored in fields, including the locals of
    // a Debug async state machine. A store may happen on just one path.
    public ImmutableDictionary<string, V> Fields = ImmutableDictionary<string, V>.Empty;
    public V FieldValue(string key) => Fields.TryGetValue(key, out V v) ? v : new V(VKind.Obj, Key: "field:" + key);

    public FlowState Copy() => new()
    {
        Locals = (V[])Locals.Clone(), Stack = new List<V>(Stack), Held = Held,
        SawObjectScope = SawObjectScope, MayHaveScopedProvider = MayHaveScopedProvider,
        Handed = new(Handed), Fields = Fields, Actions = Actions is null ? null : new(Actions)
    };

    public FlowState EmptyStack(bool withException)
    {
        var s = new FlowState
        {
            Locals = Locals, Stack = new List<V>(), Held = Held, Handed = Handed, Fields = Fields, Actions = Actions,
            SawObjectScope = SawObjectScope, MayHaveScopedProvider = MayHaveScopedProvider
        };
        if (withException)
            s.Stack.Add(V.Plain);
        return s;
    }

    bool HasPending(V task) => Handed.Any(pair => task.Covers(pair.Key, pair.Value));

    public bool Join(FlowState other)
    {
        // Keep an awaiter across the resume path, which starts with no
        // hand-off for that task. If the other path still has one, Plain
        // could be a replacement (CompletedTask), so a wait isn't enough.
        V JoinValue(V a, V b)
        {
            if (a.Kind == VKind.Task && b.Kind is (VKind.Plain or VKind.Obj) && !other.HasPending(a))
                return a;
            if (b.Kind == VKind.Task && a.Kind is (VKind.Plain or VKind.Obj) && !HasPending(b))
                return b;
            return V.Join(a, b);
        }

        bool changed = (other.SawObjectScope && !SawObjectScope) ||
            (other.MayHaveScopedProvider && !MayHaveScopedProvider);
        SawObjectScope |= other.SawObjectScope;
        MayHaveScopedProvider |= other.MayHaveScopedProvider;
        for (int l = 0; l < Locals.Length; l++)
        {
            V v = JoinValue(Locals[l], other.Locals[l]);
            if (v != Locals[l])
            {
                Locals[l] = v;
                changed = true;
            }
        }
        for (int s = 0; s < Math.Min(Stack.Count, other.Stack.Count); s++)
        {
            V v = JoinValue(Stack[s], other.Stack[s]);
            if (v != Stack[s])
            {
                Stack[s] = v;
                changed = true;
            }
        }
        if (Fields != other.Fields)
            foreach (string key in Fields.Keys.Union(other.Fields.Keys))
            {
                V before = FieldValue(key);
                V v = JoinValue(before, other.FieldValue(key));
                if (v != before || !Fields.ContainsKey(key))
                {
                    Fields = Fields.SetItem(key, v);
                    changed = true;
                }
            }
        // Unlocked on one path: unlocked. Handed on one path: handed.
        if (other.Held < Held)
        {
            Held = other.Held;
            changed = true;
        }
        // A wait can clear a hand-off only if it covers it on every path
        // where it is pending. A conditional overwrite can lose a slot.
        foreach (var (hand, slots) in other.Handed)
        {
            if (Handed.TryGetValue(hand, out var known))
            {
                if (known.SetEquals(slots))
                    continue;
                var joined = TaskSlot.Join(known, slots);
                if (known.SetEquals(joined))
                    continue;
                Handed[hand] = joined;
            }
            else
                Handed.Add(hand, slots);
            changed = true;
        }
        if (other.Actions is not null)
            foreach (var action in other.Actions)
                changed |= (Actions ??= new()).Add(action);
        return changed;
    }
}

sealed class Capture
{
    // The types the run-time two-threads check guards (Arena.DebugChecks):
    // not safe to use from two threads at once.
    static readonly HashSet<string> Guarded = new() { "Arena", "ArenaList`1", "Dict`2", "Dict`3" };

    // Their members that add, grow, remove or allocate. Reads, and writes
    // of one item in place (ArenaList.Set, a span's item), are left alone:
    // threads that each write their own index are the usual parallel loop.
    static readonly Dictionary<string, HashSet<string>> Changes = new()
    {
        ["ArenaList`1"] = new() { "Add", "AddRange", "RemoveAt", "RemoveFirst", "Clear", "Sort" },
        ["Dict`2"] = new() { "Set", "TryAdd", "Remove", "RemoveWhere", "Clear" },
        ["Dict`3"] = new() { "Set", "TryAdd", "Remove", "RemoveWhere", "Clear" },
    };
    // Arena: everything but these reads.
    static readonly HashSet<string> ArenaReads = new() { "IsLive", "Dump", "Save", "Equals", "GetHashCode", "ToString" };

    // Only the enters that always take the lock: a TryEnter may not have it,
    // and the check doesn't tell its branches apart. Not SemaphoreSlim:
    // lib/'s is for one thread's fibers, not for threads.
    static readonly HashSet<string> LockEnters = new()
    {
        "Monitor::Enter", "Monitor::ReliableEnter", "Lock::Enter", "Lock::EnterScope", "SpinLock::Enter",
    };
    static readonly HashSet<string> LockExits = new()
    {
        "Monitor::Exit", "Lock::Exit", "Lock/Scope::Dispose", "SpinLock::Exit",
    };

    readonly World _world;
    // Changes: (method, shared arguments) -> the chain that changes one, or "".
    readonly Dictionary<(MethodRef, int), string> _changes = new();
    readonly Dictionary<MethodRef, Dictionary<int, string>> _ctorStores = new();

    public Capture(World world) => _world = world;

    // ---- the hand-offs ----

    // Reports of one method's hand-offs, as "Type::Method: what"; with
    // where, also the IL offset each report was first made at (for the
    // SDK's warning, the line of the use or of the hand-off).
    public void HandOffs(Module m, MethodDefinitionHandle h, SortedSet<string> found, Dictionary<string, int> where = null)
    {
        Instruction[] il = m.Body(h);
        if (il is null || !il.Any(i => i.Op is 0x28 or 0x6F && IsHandOff(m.ResolveCallee(i.Token).Name)))
            return;
        var run = new Run(this, m, h, il, roots: null, found) { Offsets = where };
        run.Go();
    }

    static bool IsHandOff(string name) => name is "Task::RunOnThread" or "Parallel::For" or "Parallel::ForEach" or "Parallel::Invoke"
        or "ParallelQuery`4::Where" or "ParallelQuery`4::Select";

    // ---- the changes ----

    // The chain by which method changes something reached from the
    // arguments in shared (a bit per argument, `this` as 0), outside a
    // lock; null if it doesn't.
    // A result found while a call cycle's method was still being run (its
    // answer then taken as "no change") is kept only if it is a change: a
    // "no change" is worked out again next time.
    readonly HashSet<(MethodRef, int)> _running = new();
    bool _readRunning;

    public string ChangesShared(MethodRef method, int shared)
    {
        if (shared == 0)
            return null;
        if (_running.Contains((method, shared)))
        {
            _readRunning = true;
            return null;
        }
        if (_changes.TryGetValue((method, shared), out string known))
            return known.Length == 0 ? null : known;
        var roots = new Dictionary<int, string>();
        for (int a = 0; a < 32; a++)
            if ((shared & (1 << a)) != 0)
                roots[a] = "";
        bool outer = _readRunning;
        _readRunning = false;
        _running.Add((method, shared));
        string chain = Changes1(method, roots, statics: false);
        _running.Remove((method, shared));
        if (chain is not null || !_readRunning)
            _changes[(method, shared)] = chain ?? "";
        _readRunning |= outer;
        return chain;
    }

    // The same with the roots named, for a body's report: its closure's
    // fields by their own names, its state as "state". With statics, the
    // statics of the body's own assembly that hold a Guarded type count as
    // shared too ([ThreadStatic] ones aren't: each thread has its own);
    // not in what it calls, where lib/'s own statics would be.
    public string Changes1(MethodRef method, Dictionary<int, string> roots, bool statics = true)
    {
        Instruction[] il = method.Module.Body(method.Handle);
        if (il is null)
            return null;
        var reasons = new SortedSet<string>(StringComparer.Ordinal);
        new Run(this, method.Module, method.Handle, il, roots, reasons) { Statics = statics }.Go();
        return reasons.Count > 0 ? reasons.Min : null;
    }

    // Every method a body given to other threads may be: a delegate's
    // target, or a struct predicate's or selector's Invoke.
    sealed class Run
    {
        readonly Capture _c;
        readonly Module _m;
        readonly MethodDefinitionHandle _h;
        readonly Instruction[] _il;
        readonly Dictionary<int, string> _roots; // null: a hand-offs run
        readonly SortedSet<string> _found;
        readonly string _where;
        readonly bool _instance;
        readonly string _ownType;
        // F# closures made here: object -> field -> what was copied into it.
        readonly Dictionary<string, Dictionary<string, string>> _copies = new();
        // A closure stored in another's field (C#'s CS$<>8__locals1, its
        // <>4__this): "new@30.CS$<>8__locals1" -> "new@12".
        readonly Dictionary<string, string> _aliases = new();

        string Resolve(string key) => _aliases.TryGetValue(key, out string alias) ? alias : key;

        public Run(Capture c, Module m, MethodDefinitionHandle h, Instruction[] il, Dictionary<int, string> roots, SortedSet<string> found)
        {
            _c = c;
            _m = m;
            _h = h;
            _il = il;
            _roots = roots;
            _found = found;
            _where = m.MethodName(h);
            MethodDefinition def = m.Reader.GetMethodDefinition(h);
            _instance = def.Attributes.HasFlag(System.Reflection.MethodAttributes.Static) is false;
            _ownType = m.FullName(def.GetDeclaringType());
            _parameters = ParameterTypes(m, def, _instance);
        }

        // The outer type code distinguishes arrays and values that are
        // copied even as a parallel body's state (numbers, strings, ...).
        static SignatureTypeCode[] ParameterTypes(Module m, MethodDefinition def, bool instance)
        {
            BlobReader blob = m.Reader.GetBlobReader(def.Signature);
            SignatureHeader header = blob.ReadSignatureHeader();
            if (header.IsGeneric)
                blob.ReadCompressedInteger();
            int count = blob.ReadCompressedInteger();
            var types = new SignatureTypeCode[count + (instance ? 1 : 0)];
            SkipType(ref blob); // the return type
            for (int p = 0; p < count; p++)
            {
                BlobReader peek = blob;
                types[p + (instance ? 1 : 0)] = peek.ReadSignatureTypeCode();
                SkipType(ref blob);
            }
            return types;
        }

        bool HandOffRun => _roots is null;
        readonly SignatureTypeCode[] _parameters;
        int _argBase; // arguments are kept in Locals from here: starg changes them
        public Dictionary<string, int> Offsets;
        public bool Statics;
        // For Invoke, a path maps to null for a read or the call that mutates it.
        Dictionary<string, string> _accesses;
        int _at; // the offset of the instruction being run

        public void Go()
        {
            _argBase = IlFlow.LocalCount(_m, _h);
            var locals = Enumerable.Repeat(V.Plain, _argBase + _parameters.Length).ToArray();
            for (int k = 0; k < _parameters.Length; k++)
                locals[_argBase + k] = Arg(k);
            var start = new FlowState
            {
                Locals = locals,
                Stack = new List<V>(),
                Handed = new(),
            };
            IlFlow.Run(_m, _h, _il, start, Step);
        }

        void Report(string what)
        {
            string report = HandOffRun ? $"{_where}: {what}" : what;
            _found.Add(report);
            if (Offsets is not null && (!Offsets.TryGetValue(report, out int known) || _at < known))
                Offsets[report] = _at;
        }

        V Pop(FlowState s)
        {
            if (s.Stack.Count == 0)
                return V.Plain;
            V v = s.Stack[^1];
            s.Stack.RemoveAt(s.Stack.Count - 1);
            return v;
        }

        static V Seen(FlowState s, V v) => v.Kind switch
        {
            VKind.LocalAddress when v.Local < s.Locals.Length => s.Locals[v.Local],
            VKind.FieldAddress => s.FieldValue(v.Key),
            _ => v,
        };

        V Arg(int k)
        {
            SignatureTypeCode type = k < _parameters.Length ? _parameters[k] : default;
            if (_roots is not null && _roots.TryGetValue(k, out string name) && !IsData(type))
                return new V(VKind.Shared, Key: name);
            if (k == 0 && _instance)
                return new V(VKind.Obj, Key: "this");
            // Like newarr, give a caller's array an identity that survives
            // copies to locals. Keep the source for F# closure copies.
            string src = "arg:" + k;
            if (HandOffRun && type == SignatureTypeCode.SZArray)
                return new V(VKind.Obj, Key: src, Src: src);
            return new V(VKind.Plain, Src: src);
        }

        V LoadArg(FlowState s, int k)
        {
            V v = _argBase + k < s.Locals.Length ? s.Locals[_argBase + k] : Arg(k);
            return v.Kind == VKind.Plain ? new V(VKind.Plain, Src: "arg:" + k) : v;
        }

        V LoadLocal(FlowState s, int l)
        {
            V v = l < s.Locals.Length ? s.Locals[l] : V.Plain;
            return v.Kind == VKind.Plain ? new V(VKind.Plain, Src: "loc:" + l) : v;
        }

        // A load of a local or argument a thread was given a copy of.
        // Not under a lock when the thread's lambda takes one too: it's
        // taken to be the same lock. (Which lock isn't followed.)
        void Used(FlowState s, string src, int load = -1)
        {
            foreach (Hand hand in s.Handed.Keys)
                if (hand.Target == src && !(s.Held > 0 && hand.Locked) &&
                    !(hand.ResolvesOnly && load >= 0 && IsResolutionCall(_m, _il, load)))
                    Report($"uses {hand.What} after giving it to a thread (Task.RunOnThread), before waiting for that thread");
        }

        void UsedField(FlowState s, V obj, string field, int load = -1)
        {
            if (obj.Kind != VKind.Obj)
                return;
            string target = "obj:" + obj.Key + "." + field;
            foreach (Hand hand in s.Handed.Keys)
                if (hand.Target == target && !(s.Held > 0 && hand.Locked) &&
                    !(hand.ResolvesOnly && load >= 0 && Resolves(_m, _il, load)))
                    Report($"uses {hand.What} after giving it to a thread (Task.RunOnThread), before waiting for that thread");
        }

        static string Path(string key, string field) => key.Length == 0 ? field : key + "." + field;

        bool Step(int n, FlowState s)
        {
            Instruction i = _il[n];
            _at = i.Offset;
            int op = i.Op;
            switch (op)
            {
                case >= 0x02 and <= 0x05: Used(s, "arg:" + (op - 0x02), n); s.Stack.Add(LoadArg(s, op - 0x02)); return true; // ldarg.0-3
                case 0x0E or 0xFE09: Used(s, "arg:" + i.Operand, n); s.Stack.Add(LoadArg(s, i.Operand)); return true;    // ldarg
                case 0x0F or 0xFE0A: // ldarga
                    Used(s, "arg:" + i.Operand);
                    s.Stack.Add(HandOffRun && i.Operand < _parameters.Length && _parameters[i.Operand] == SignatureTypeCode.SZArray
                        ? new V(VKind.LocalAddress, Local: _argBase + i.Operand) : LoadArg(s, i.Operand));
                    return true;
                case 0x10 or 0xFE0B:                                                                                    // starg
                {
                    V v = Pop(s);
                    if (_argBase + i.Operand < s.Locals.Length)
                        s.Locals[_argBase + i.Operand] = v with { Src = null };
                    return true;
                }
                case >= 0x16 and <= 0x20 when HandOffRun: // ldc.i4.0-8, ldc.i4.s, ldc.i4
                    s.Stack.Add(new V(VKind.Index, Id: op <= 0x1E ? op - 0x16 : i.Operand));
                    return true;
                case 0x74 or 0x75 or 0xA5 or 0x79: return true;                                                         // castclass, isinst, unbox.any, unbox: the same object
                case 0x9A or 0xA3 or 0x8F:                                                                              // ldelem.ref, ldelem, ldelema
                {
                    V index = Pop(s);
                    V array = Seen(s, Pop(s));
                    if (HandOffRun && array.Kind == VKind.Obj)
                    {
                        int slot = index.Kind == VKind.Index ? index.Id : TaskSlot.Any;
                        if (op == 0x8F)
                            s.Stack.Add(new V(VKind.ElementAddress, Key: array.Key, Id: slot));
                        else
                            s.Stack.Add(slot == TaskSlot.Any ? V.Plain : Snapshot(s, array.Key, slot));
                        return true;
                    }
                    if (op == 0x8F && array.PossibleTargets is not null)
                    {
                        s.Stack.Add(array);
                        return true;
                    }
                    // An element of a shared array is shared, unless it's data.
                    bool data = op != 0x9A && _c.TypeIsData(_m, i.Token);
                    s.Stack.Add(array.Kind == VKind.Shared && !data ? new V(VKind.Shared, Key: Path(array.Key, "[]")) : V.Plain);
                    return true;
                }
                case >= 0x06 and <= 0x09: Used(s, "loc:" + (op - 0x06), n); s.Stack.Add(LoadLocal(s, op - 0x06)); return true; // ldloc.0-3
                case 0x11 or 0xFE0C: Used(s, "loc:" + i.Operand, n); s.Stack.Add(LoadLocal(s, i.Operand)); return true;  // ldloc
                case 0x12 or 0xFE0D: Used(s, "loc:" + i.Operand); s.Stack.Add(new V(VKind.LocalAddress, Local: i.Operand)); return true; // ldloca
                case >= 0x0A and <= 0x0D: Store(s, op - 0x0A, Pop(s)); return true;                                     // stloc.0-3
                case 0x13 or 0xFE0E: Store(s, i.Operand, Pop(s)); return true;                                          // stloc
                case 0x25: s.Stack.Add(s.Stack.Count > 0 ? s.Stack[^1] : V.Plain); return true;                        // dup
                case 0x26: Pop(s); return true;                                                                         // pop
                case 0x27 or 0x7A or 0xDC or 0xFE1A: s.Stack.Clear(); return false;                                     // jmp, throw, endfinally, rethrow
                case 0xFE11: Pop(s); return false;                                                                      // endfilter
                case 0x2A: s.Stack.Clear(); return false;                                                               // ret
                case 0x2B or 0x38: return false;                                                                        // br
                case 0xDD or 0xDE: s.Stack.Clear(); return false;                                                       // leave
                case 0x2C or 0x2D or 0x39 or 0x3A or 0x45: Pop(s); return true;                                         // brfalse, brtrue, switch
                case (>= 0x2E and <= 0x37) or (>= 0x3B and <= 0x44): Pop(s); Pop(s); return true;                      // compare and branch
                case 0x28 or 0x6F or 0x73: Call(n, s); return true;                                                     // call, callvirt, newobj
                case 0x29:                                                                                              // calli
                {
                    BlobReader sig = _m.Reader.GetBlobReader(_m.Reader.GetStandaloneSignature((StandaloneSignatureHandle)MetadataTokens.EntityHandle(i.Token)).Signature);
                    SignatureHeader header = sig.ReadSignatureHeader();
                    int count = sig.ReadCompressedInteger() + (header.IsInstance ? 1 : 0);
                    bool returns = sig.ReadSignatureTypeCode() != SignatureTypeCode.Void;
                    Pop(s);
                    for (int a = 0; a < count; a++)
                        InvalidateArray(s, Pop(s));
                    if (returns)
                        s.Stack.Add(V.Plain);
                    return true;
                }
                case 0x50 when HandOffRun: // ldind.ref
                case 0x71: // ldobj
                {
                    V address = Seen(s, Pop(s));
                    if (address.Kind == VKind.ElementAddress && address.Id != TaskSlot.Any)
                        s.Stack.Add(Snapshot(s, address.Key, address.Id));
                    else
                        s.Stack.Add(address.Kind is VKind.Shared or VKind.Obj ? address : V.Plain);
                    return true;
                }
                case 0x7B or 0x7C:                                                                                      // ldfld, ldflda
                {
                    V obj = Seen(s, Pop(s));
                    string field = FieldName(i.Token);
                    UsedField(s, obj, field, n);
                    if (HandOffRun && FieldType(_m, i.Token) == SignatureTypeCode.SZArray)
                    {
                        // A merged receiver can denote several fields. A
                        // write through the result may hit any of them.
                        V Load(V owner)
                        {
                            string path = owner.Key + "." + field;
                            V value = s.FieldValue(path);
                            s.Fields = s.Fields.SetItem(path, value);
                            return op == 0x7C ? new V(VKind.FieldAddress, Key: path) : value;
                        }
                        if (obj.Kind == VKind.Obj)
                            s.Stack.Add(Load(obj));
                        else
                        {
                            var targets = obj.Targets.Where(t => t.Kind == VKind.Obj)
                                .SelectMany(t => Load(t).Targets).ToImmutableHashSet();
                            s.Stack.Add(new V(VKind.Unknown, PossibleTargets: targets));
                        }
                        return true;
                    }
                    if (obj.Kind == VKind.Obj && s.Fields.TryGetValue(obj.Key + "." + field, out V task))
                    {
                        s.Stack.Add(task);
                        return true;
                    }
                    s.Stack.Add(obj.Kind switch
                    {
                        // A number or string read from what's shared is a copy:
                        // what's made from it (an arena of that size) isn't shared.
                        VKind.Shared => IsData(FieldType(_m, i.Token)) ? V.Plain : new V(VKind.Shared, Key: Path(obj.Key, field)),
                        VKind.Obj => new V(VKind.Obj, Key: Resolve(obj.Key + "." + field)),
                        _ => V.Plain,
                    });
                    return true;
                }
                case 0x7D:                                                                                              // stfld
                {
                    V v = Pop(s);
                    V obj = Pop(s);
                    V owner = Seen(s, obj);
                    string field = FieldName(i.Token);
                    UsedField(s, owner, field);
                    if (HandOffRun)
                    {
                        bool array = FieldType(_m, i.Token) == SignatureTypeCode.SZArray;
                        if (owner.Kind == VKind.Obj)
                        {
                            string path = owner.Key + "." + field;
                            if (array || v.Kind == VKind.Task || s.Fields.ContainsKey(path))
                                s.Fields = s.Fields.SetItem(path, v);
                            else if (v.Kind == VKind.Obj)
                                _aliases[path] = v.Key;
                        }
                        else if (owner.PossibleTargets is not null)
                        {
                            foreach (V target in owner.PossibleTargets)
                            {
                                if (target.Kind != VKind.Obj)
                                    continue;
                                string path = target.Key + "." + field;
                                if (array || v.Kind == VKind.Task || s.Fields.ContainsKey(path))
                                    s.Fields = s.Fields.SetItem(path, V.Join(s.FieldValue(path), v));
                            }
                        }
                        else
                            Lose(s, v);
                    }
                    // A struct local with a shared value in a field is shared.
                    if (obj.Kind == VKind.LocalAddress && v.Kind == VKind.Shared && obj.Local < s.Locals.Length)
                        s.Locals[obj.Local] = v;
                    return true;
                }
                case 0x81 or (>= 0x51 and <= 0x57) or 0xDF:                                                            // stobj, stind
                {
                    V v = Pop(s);
                    V address = Pop(s);
                    if (address.Kind == VKind.LocalAddress)
                        Store(s, address.Local, v);
                    else if (address.Kind == VKind.FieldAddress)
                        s.Fields = s.Fields.SetItem(address.Key, v);
                    else if (address.Kind == VKind.ElementAddress)
                        StoreTask(s, address.Key, address.Id, v);
                    else if (address.PossibleTargets is not null)
                        InvalidateArray(s, address);
                    else
                        Lose(s, v);
                    return true;
                }
                case 0x8D when HandOffRun: // newarr
                    Pop(s);
                    string key = "array@" + i.Offset;
                    s.Actions?.RemoveWhere(a => a.Array == key);
                    StoreTask(s, key, TaskSlot.Any, V.Plain); // a fresh array on each loop iteration
                    s.Stack.Add(new V(VKind.Obj, Key: key));
                    return true;
                case 0xA2 or 0xA4 or (>= 0x9B and <= 0xA1):                                                            // stelem
                {
                    V v = Pop(s);
                    V index = Pop(s);
                    V array = Pop(s);
                    if (HandOffRun && array.Kind == VKind.Obj)
                    {
                        int? slot = index.Kind == VKind.Index ? index.Id : null;
                        if (slot.HasValue)
                            s.Actions?.RemoveWhere(a => a.Array == array.Key && a.Index == slot);
                        if (v.Kind == VKind.Delegate)
                            (s.Actions ??= new()).Add(new ActionSlot(array.Key, slot, i.Offset, v));
                        StoreTask(s, array.Key, slot ?? TaskSlot.Any, v);
                    }
                    else if (array.PossibleTargets is not null)
                        InvalidateArray(s, array);
                    return true;
                }
                case 0x80:                                                                                              // stsfld
                    Lose(s, Pop(s));
                    return true;
                case 0x7E or 0x7F:                                                                                      // ldsfld, ldsflda
                    s.Stack.Add(Statics && !HandOffRun && _c.SharedStatic(_m, i.Token) is { } staticName
                        ? new V(VKind.Shared, Key: staticName)
                        : V.Plain);
                    return true;
                case 0xFE15:                                                                                            // initobj
                {
                    V address = Pop(s);
                    if (address.Kind == VKind.LocalAddress)
                        Store(s, address.Local, V.Plain);
                    else
                        InvalidateArray(s, address);
                    return true;
                }
                case 0xFE06: s.Stack.Add(new V(VKind.Fn, Token: i.Token)); return true;                                // ldftn
                case 0xFE07: Pop(s); s.Stack.Add(new V(VKind.Fn, Token: i.Token)); return true;                        // ldvirtftn
            }
            var (pops, pushes) = IlFlow.Effect(op);
            for (int p = 0; p < pops; p++)
                Pop(s);
            for (int p = 0; p < pushes; p++)
                s.Stack.Add(V.Plain);
            return true;
        }

        // An unknown callee may overwrite an array or a slot passed by
        // reference. Keep the hand-offs and any earlier WhenAll snapshots.
        static void InvalidateArray(FlowState s, V argument)
        {
            V v = Seen(s, argument);
            // A by-ref helper can also rebind the variable before any
            // worker starts. It may still alias the old array for writes.
            if (argument.PossibleTargets is not null)
            {
                foreach (V target in argument.PossibleTargets)
                    InvalidateArray(s, target);
                return;
            }
            if (argument.Kind == VKind.LocalAddress && v.Kind == VKind.Obj)
                s.Locals[argument.Local] = new V(VKind.Unknown, PossibleTargets: v.Targets);
            else if (argument.Kind == VKind.FieldAddress)
                s.Fields = s.Fields.SetItem(argument.Key, new V(VKind.Unknown, PossibleTargets: v.Targets));
            // A helper receiving a holder may replace its array field
            // or mutate the old array through it. Keep prior snapshots.
            if (v.Kind == VKind.Obj && !s.Fields.IsEmpty)
            {
                string prefix = v.Key + ".";
                foreach (var (path, value) in s.Fields)
                {
                    if (!path.StartsWith(prefix, StringComparison.Ordinal))
                        continue;
                    foreach (V target in value.Targets)
                        if (target.Kind == VKind.Obj)
                            StoreTask(s, target.Key, TaskSlot.Any, V.Plain);
                    s.Fields = s.Fields.SetItem(path, V.Join(value, V.Plain));
                }
            }
            if (s.Handed.Count == 0)
                return;
            if (v.Kind == VKind.Obj)
                StoreTask(s, v.Key, TaskSlot.Any, V.Plain);
            else if (v.Kind == VKind.ElementAddress)
                StoreTask(s, v.Key, v.Id, V.Plain);
            else if (v.PossibleTargets is not null)
                foreach (V target in v.PossibleTargets)
                    if (target.Kind == VKind.Obj)
                        StoreTask(s, target.Key, TaskSlot.Any, V.Plain);
        }

        static void StoreTask(FlowState s, string array, int index, V value)
        {
            foreach (var (hand, slots) in s.Handed)
            {
                s.Handed[hand] = TaskSlot.Write(slots, array, index, value.Covers(hand, slots));
            }
        }

        // WhenAll observes the array at the call. Replacing an element
        // later changes WaitAll(array), but not what this task waits for.
        V Snapshot(FlowState s, string array, int index = TaskSlot.Any)
        {
            if (s.Handed.Count == 0)
                return V.Plain;
            string key = "task@" + _at;
            var snapshot = new TaskSlot(key);
            V result = V.Plain;
            foreach (var (hand, slots) in s.Handed)
            {
                if (TaskSlot.Covers(slots, array, index))
                {
                    s.Handed[hand] = slots.Add(snapshot);
                    result = new V(VKind.Task, Key: key);
                }
                else
                    s.Handed[hand] = slots.Remove(snapshot);
            }
            return result;
        }

        // A task waited for, or put where the check can't follow it
        // (a static, a pointer, an unknown call that may wait for it).
        static void Lose(FlowState s, V v)
        {
            if (v.Kind == VKind.Task)
                foreach (var (hand, slots) in s.Handed)
                    if (v.Covers(hand, slots))
                        s.Handed.Remove(hand);
        }

        static void Store(FlowState s, int local, V v)
        {
            if (local < s.Locals.Length)
                s.Locals[local] = v with { Src = null };
        }

        string FieldName(int token)
        {
            EntityHandle handle = MetadataTokens.EntityHandle(token);
            MetadataReader r = _m.Reader;
            return handle.Kind switch
            {
                HandleKind.FieldDefinition => r.GetString(r.GetFieldDefinition((FieldDefinitionHandle)handle).Name),
                HandleKind.MemberReference => r.GetString(r.GetMemberReference((MemberReferenceHandle)handle).Name),
                _ => "?",
            };
        }

        static string TypeOf(string calleeName) => calleeName[..calleeName.IndexOf("::", StringComparison.Ordinal)];
        static string MemberOf(string calleeName) => calleeName[(calleeName.IndexOf("::", StringComparison.Ordinal) + 2)..];

        void Call(int n, FlowState s)
        {
            Instruction i = _il[n];
            Callee callee = _m.ResolveCallee(i.Token);
            bool newobj = i.Op == 0x73;
            int argCount = callee.ParameterCount + (callee.HasThis && !newobj ? 1 : 0);
            var args = new V[argCount];
            for (int a = argCount - 1; a >= 0; a--)
                args[a] = Pop(s);
            string name = callee.Name;
            string type = name.Contains("::") ? TypeOf(name) : "?";
            string member = name.Contains("::") ? MemberOf(name) : name;

            if (LockEnters.Contains(name))
                s.Held++;
            else if (LockExits.Contains(name) && s.Held > 0)
                s.Held--;

            if (HandOffRun)
            {
                if (name is "Arena::AllocateObjectsHere" or "Arena::OpenObjectScope" or "Temporary::Open")
                    s.SawObjectScope = true;
                if (s.SawObjectScope && name is "ServiceCollectionContainerBuilderExtensions::BuildServiceProvider" or "ServiceProvider::.ctor")
                    s.MayHaveScopedProvider = true;
                HandOff(n, s, callee, args, newobj);
                if (name is not ("Task::WaitAll" or "Task::WhenAll" or "Task::WhenAny") && !(newobj && IsDelegateCtor(callee)))
                    foreach (V arg in args)
                        InvalidateArray(s, arg);
            }
            else
                Change(s, callee, args, newobj, type, member);

            // What comes back.
            // A list or Dict made or cloned into an arena is shared only if
            // the arena is: list.Clone(own) of a shared list is the caller's.
            int fromArg = Guarded.Contains(type) && member is "Create" or "Clone" && callee.HasThis && !newobj ? 1 : 0;
            bool anyShared = args.Skip(fromArg).Any(a => Seen(s, a).Kind == VKind.Shared) && !_c.ReturnsData(_m, i.Token);
            V result = V.Plain;
            if (anyShared)
                result = new V(VKind.Shared, Key: args.Skip(fromArg).Select(a => Seen(s, a)).First(a => a.Kind == VKind.Shared).Key);
            if (newobj)
            {
                if (HandOffRun && IsDelegateCtor(callee) && args.Length == 2 && args[1].Kind == VKind.Fn)
                    result = new V(VKind.Delegate, Key: args[0].Kind == VKind.Obj ? args[0].Key : args[0].Src,
                        Token: args[1].Token);
                else if (HandOffRun && result.Kind == VKind.Plain)
                {
                    result = new V(VKind.Obj, Key: "new@" + i.Offset);
                    // Made again (a loop's next round): a new object, which
                    // no thread has been given yet.
                    foreach (Hand hand in s.Handed.Keys)
                        if (hand.Target.StartsWith("obj:" + result.Key + ".", StringComparison.Ordinal))
                            s.Handed.Remove(hand);
                    NoteCopies(result.Key, callee, args);
                }
                s.Stack.Add(result);
                return;
            }
            V receiver = args.Length > 0 && callee.HasThis ? Seen(s, args[0]) : V.Plain;
            if (HandOffRun && name is ("Task::WaitAll" or "Task::WhenAll") && args is [{ Kind: VKind.Obj } array])
            {
                V all = Snapshot(s, array.Key);
                if (name == "Task::WaitAll")
                    Lose(s, all);
                else
                    result = all;
            }
            else if (HandOffRun && receiver.Kind == VKind.Task && TaskOrAwaiter(type))
            {
                // Waiting: Wait, Result, an awaiter's GetResult. GetAwaiter
                // and ConfigureAwait only get ready to; IsCompleted and the
                // like only look.
                if (member is "Wait" or "get_Result" or "GetResult")
                    Lose(s, receiver);
                else if (member is "GetAwaiter" or "ConfigureAwait")
                    result = receiver;
                foreach (V a in args.Skip(1))
                    Lose(s, a);
            }
            else if (HandOffRun)
            {
                // A task given to anything else (for example, a list).
                foreach (V a in args)
                    Lose(s, Seen(s, a));
            }
            if (callee.ReturnsValue)
            {
                if (HandOffRun && result.Kind == VKind.Plain && name == "Task::RunOnThread")
                    result = new V(VKind.Task, Id: i.Offset);
                s.Stack.Add(result);
            }
        }

        static bool TaskOrAwaiter(string type) => type is "Task" or "Task`1" or "ValueTask" or "ValueTask`1"
            || type.Contains("Awaiter", StringComparison.Ordinal) || type.Contains("Awaitable", StringComparison.Ordinal);

        static bool IsDelegateCtor(Callee callee)
        {
            string type = callee.Name.Split("::")[0];
            return callee.Name.EndsWith("::.ctor") && callee.ParameterCount == 2
                && (type is "Action" or "MulticastDelegate" || type.StartsWith("Action`") || type.StartsWith("Func`"));
        }

        // An F# closure's constructor copies its arguments into fields:
        // which local or argument went into which field.
        void NoteCopies(string obj, Callee ctor, V[] args)
        {
            if (ctor.Targets.Count != 1 || !args.Any(a => a.Src is not null))
                return;
            Dictionary<int, string> stores = _c.CtorStores(ctor.Targets[0]);
            var copies = new Dictionary<string, string>();
            foreach (var (param, field) in stores)
                if (param - 1 < args.Length && args[param - 1].Src is { } src)
                    copies[field] = src;
            if (copies.Count > 0)
                _copies[obj] = copies;
        }

        void HandOff(int n, FlowState s, Callee callee, V[] args, bool newobj)
        {
            if (newobj || !IsHandOff(callee.Name) || args.Length == 0)
                return;
            string api = callee.Name.Replace("`4", "").Replace("::", ".");
            if (callee.Name == "Task::RunOnThread")
            {
                V d = args[0];
                if (d.Kind != VKind.Delegate || d.Key is null || _m.ResolveCallee(d.Token).Targets is not [var body])
                    return;
                // F# can compile (fun () -> provider.Dispose()) directly
                // to a bound delegate, without a closure field to follow.
                if (body.Module.MethodName(body.Handle) == "Microsoft.Extensions.DependencyInjection.ServiceProvider::Dispose")
                {
                    s.Handed[new Hand(d.Key, "provider", _il[n].Offset)] = ImmutableHashSet<TaskSlot>.Empty;
                    return;
                }
                foreach (string[] path in _c.GuardedFieldsUsed(body))
                {
                    string key = d.Key;
                    for (int link = 0; link < path.Length - 1; link++)
                        key = Resolve(key + "." + path[link]);
                    string field = path[^1];
                    var targets = new List<string> { "obj:" + key + "." + field };
                    if (path.Length == 1 && _copies.TryGetValue(d.Key, out var copies) && copies.TryGetValue(field, out string src))
                        targets.Add(src);
                    foreach (string target in targets)
                    {
                        bool resolves = _c._resolutions.Contains((body, field)) && !s.MayHaveScopedProvider;
                        if (s.Handed.Keys.Any(hand => hand.Target == target && !(resolves && hand.ResolvesOnly)))
                            Report($"gives {field} to a second thread (Task.RunOnThread) while the first may still use it");
                        s.Handed[new Hand(target, field, _il[n].Offset, _c.TakesLock(body), resolves)] = ImmutableHashSet<TaskSlot>.Empty;
                    }
                }
                return;
            }

            // Parallel.For(from, to, state, body); Where/Select(body) or
            // (state, body), or a struct with an Invoke.
            V last = args[^1];
            if (callee.Name == "Parallel::Invoke")
            {
                if (last.Kind == VKind.Obj && s.Actions is not null)
                    CheckInvoke(s.Actions.Where(a => a.Array == last.Key));
                return;
            }
            bool withState = callee.Name switch
            {
                "Parallel::For" => callee.ParameterCount == 4,
                "Parallel::ForEach" => false,
                _ => callee.ParameterCount == 2
            };
            if (last.Kind == VKind.Delegate)
                ReportDelegate(api, last.Token, withState);
            else if (!withState && GenericArgument(_il[n].Token) is var (tm, th))
            {
                // A struct predicate or selector: its fields are what each thread shares.
                foreach (MethodDefinitionHandle mh in tm.Reader.GetTypeDefinition(th).GetMethods())
                    if (tm.Reader.GetString(tm.Reader.GetMethodDefinition(mh).Name).EndsWith("Invoke", StringComparison.Ordinal))
                        ReportChanges(api, new MethodRef(tm, mh), new Dictionary<int, string> { [0] = "" });
            }
        }

        // Each action runs once. Only report an unlocked change when an
        // action in another slot also reaches the same captured or static value.
        void CheckInvoke(IEnumerable<ActionSlot> actions)
        {
            var uses = new List<(ActionSlot Slot, string Storage, string Name, string Change)>();
            foreach (ActionSlot slot in actions)
            {
                V action = slot.Action;
                if (_m.ResolveCallee(action.Token).Targets is not [var body] ||
                    body.Module.Body(body.Handle) is not { } il)
                    continue;
                var roots = new Dictionary<int, string> { [0] = "this" };
                var accesses = new Dictionary<string, string>();
                new Run(_c, body.Module, body.Handle, il, roots, new SortedSet<string>())
                    { Statics = true, _accesses = accesses }.Go();
                foreach (var (path, change) in accesses)
                {
                    bool captured = path.StartsWith("this.", StringComparison.Ordinal);
                    string name = captured ? path[5..] : path;
                    string storage = "static:" + path;
                    if (captured)
                    {
                        storage = action.Key ?? "this";
                        foreach (string field in name.Split('.'))
                            storage = Resolve(storage + "." + field);
                        if (action.Key != null && _copies.TryGetValue(action.Key, out var copies)
                            && copies.TryGetValue(name, out string source))
                            storage = source;
                    }
                    uses.Add((slot, storage, name, change));
                }
            }
            foreach (var use in uses)
                if (use.Change != null && uses.Any(other => other.Storage == use.Storage &&
                    (use.Slot.Index.HasValue && other.Slot.Index.HasValue
                        ? use.Slot.Index != other.Slot.Index : use.Slot.Store != other.Slot.Store)))
                    Report($"an action given to Parallel.Invoke changes {Describe(use.Name, use.Change)}, used by another action");
        }

        void ReportDelegate(string api, int token, bool withState)
        {
            if (_m.ResolveCallee(token).Targets is not [var body])
                return;
            MethodDefinition def = body.Module.Reader.GetMethodDefinition(body.Handle);
            bool instance = !def.Attributes.HasFlag(System.Reflection.MethodAttributes.Static);
            var roots = new Dictionary<int, string>();
            if (instance)
                roots[0] = "";
            if (withState)
                roots[instance ? 1 : 0] = "state";
            ReportChanges(api, body, roots);
        }

        void ReportChanges(string api, MethodRef body, Dictionary<int, string> roots)
        {
            if (_c.Changes1(body, roots) is { } chain)
                Report($"the body given to {api} changes {chain}, on every thread at once");
        }

        // A call's first generic method argument, if it is a type of the
        // analyzed modules.
        (Module, TypeDefinitionHandle)? GenericArgument(int token)
        {
            EntityHandle handle = MetadataTokens.EntityHandle(token);
            if (handle.Kind != HandleKind.MethodSpecification)
                return null;
            BlobReader blob = _m.Reader.GetBlobReader(_m.Reader.GetMethodSpecification((MethodSpecificationHandle)handle).Signature);
            blob.ReadByte(); // 0x0A
            if (blob.ReadCompressedInteger() < 1)
                return null;
            SignatureTypeCode code = blob.ReadSignatureTypeCode();
            if (code == SignatureTypeCode.GenericTypeInstance)
                code = blob.ReadSignatureTypeCode();
            if (code != SignatureTypeCode.TypeHandle)
                return null;
            return _m.World.Type(_m.TypeName(blob.ReadTypeHandle()));
        }

        // A changes run: a call that changes what's shared.
        void Change(FlowState s, Callee callee, V[] args, bool newobj, string type, string member)
        {
            if (_accesses != null)
                foreach (V arg in args)
                    if (Seen(s, arg) is { Kind: VKind.Shared } value)
                        _accesses.TryAdd(value.Key, null);
            if (s.Held > 0)
                return;
            V receiver = !newobj && callee.HasThis && args.Length > 0 ? Seen(s, args[0]) : V.Plain;
            if (Guarded.Contains(type))
            {
                bool changes = type == "Arena"
                    ? !ArenaReads.Contains(member) && !member.StartsWith("get_", StringComparison.Ordinal)
                    : Changes.TryGetValue(type, out var set) && set.Contains(member);
                if (changes && receiver.Kind == VKind.Shared && !newobj)
                {
                    Mutation(receiver.Key, callee.Name);
                    return;
                }
                // ArenaList.Create(shared), Dict.Create(shared), list.Clone(shared):
                // allocates in a shared arena given as an argument.
                int first = !newobj && callee.HasThis ? 1 : 0;
                if (member is "Create" or ".ctor" or "Clone")
                    for (int a = first; a < args.Length; a++)
                        if (Seen(s, args[a]) is { Kind: VKind.Shared } arg)
                        {
                            Mutation(arg.Key, callee.Name);
                            return;
                        }
                return;
            }
            int shared = 0;
            for (int a = 0; a < args.Length; a++)
                if (Seen(s, args[a]).Kind == VKind.Shared)
                    shared |= 1 << (newobj ? a + 1 : a);
            if (shared == 0)
                return;
            foreach (MethodRef target in callee.Targets)
                if (_c.ChangesShared(target, shared) is { } chain)
                {
                    string key = args.Select(a => Seen(s, a)).First(a => a.Kind == VKind.Shared).Key;
                    Mutation(key, callee.Name + " -> " + chain[(chain.IndexOf(" (", StringComparison.Ordinal) + 2)..^1]);
                    return;
                }
        }

        void Mutation(string key, string chain)
        {
            if (_accesses != null)
                _accesses[key] = chain;
            else
                Report(Describe(key, chain));
        }

        // "list (ArenaList`1::Add)"; a callee's own report is "x (chain)".
        static string Describe(string key, string chain) => $"{(key.Length == 0 ? "what it was given" : key)} ({chain})";
    }

    // The guarded fields of a closure (or of `this`) that a delegate's
    // body reads or writes, as paths from the body's `this`: a field whose
    // type is, or holds, an arena or collection of Guarded, reached
    // directly or through the closure's links to others
    // (ldarg.0; ldfld CS$<>8__locals1; ldfld list).
    readonly Dictionary<MethodRef, List<string[]>> _fieldsUsed = new();
    // Whether a method takes a lock itself (lock, Monitor.Enter, Lock.Enter,
    // EnterScope, SpinLock.Enter).
    readonly Dictionary<MethodRef, bool> _takesLock = new();
    public bool TakesLock(MethodRef body)
    {
        if (_takesLock.TryGetValue(body, out bool known))
            return known;
        Instruction[] il = body.Module.Body(body.Handle);
        bool takes = il is not null && il.Any(i => i.Op is 0x28 or 0x6F && LockEnters.Contains(body.Module.ResolveCallee(i.Token).Name));
        return _takesLock[body] = takes;
    }

    readonly HashSet<(MethodRef, string)> _resolutions = new();

    // Only a direct call on the actual provider. A ServiceScope contains
    // one too, but sharing or disposing the scope is a different operation.
    static bool Resolves(Module m, Instruction[] il, int n)
    {
        const string di = "Microsoft.Extensions.DependencyInjection.";
        if (il[n].Op != 0x7B || FieldOf(m, il[n].Token) is not { } field) return false;
        var signature = m.Reader.GetBlobReader(field.Signature);
        signature.ReadByte();
        if (signature.ReadSignatureTypeCode() != SignatureTypeCode.TypeHandle ||
            m.TypeName(signature.ReadTypeHandle()) != di + "ServiceProvider") return false;
        return IsResolutionCall(m, il, n);
    }

    // For a closure copy, the field in the worker has already established
    // the provider type. Its original argument or local can resolve too.
    static bool IsResolutionCall(Module m, Instruction[] il, int n)
    {
        const string di = "Microsoft.Extensions.DependencyInjection.";
        // The non-generic overloads put typeof(T) above the receiver.
        int next = n + 1;
        if (next + 1 < il.Length && il[next].Op == 0xD0 && il[next + 1].Op == 0x28 &&
            m.ResolveCallee(il[next + 1].Token).Name == "Type::GetTypeFromHandle")
            next += 2;
        if (next >= il.Length || il[next].Op is not (0x28 or 0x6F)) return false;
        var call = m.ResolveCallee(il[next].Token);
        return call.Targets.Count != 0 && call.Targets.All(t => t.Module.MethodName(t.Handle) is
            di + "ServiceProvider::GetService" or
            di + "ServiceProviderServiceExtensions::GetRequiredService" or
            di + "ServiceProviderServiceExtensions::GetService" or
            di + "ServiceProviderServiceExtensions::GetServices" or
            di + "ServiceProviderServiceExtensions::CreateScope" or
            di + "ServiceProvider::CreateScope");
    }

    public List<string[]> GuardedFieldsUsed(MethodRef body)
    {
        if (_fieldsUsed.TryGetValue(body, out var known))
            return known;
        var paths = new List<string[]>();
        var resolveOnly = new Dictionary<string, bool>();
        Module m = body.Module;
        Instruction[] il = m.Body(body.Handle);
        if (il is not null)
            for (int n = 1; n < il.Length; n++)
            {
                if (il[n].Op is not (0x7B or 0x7C or 0x7D))
                    continue;
                if (FieldOf(m, il[n].Token) is { } access)
                {
                    string field = m.Reader.GetString(access.Name);
                    if (!resolveOnly.TryGetValue(field, out bool previous) || previous)
                        resolveOnly[field] = Resolves(m, il, n);
                }
                // A store into the closure's own field (list = ... in the
                // lambda): the value comes between, so by the field's owner.
                if (il[n].Op == 0x7D)
                {
                    if (FieldOf(m, il[n].Token) is { } stored
                        && stored.GetDeclaringType() == m.Reader.GetMethodDefinition(body.Handle).GetDeclaringType()
                        && HoldsGuarded(m, stored.Signature))
                    {
                        string[] one = { m.Reader.GetString(stored.Name) };
                        if (!paths.Any(p => p.SequenceEqual(one)))
                            paths.Add(one);
                    }
                    continue;
                }
                // A link to the next field, not the end of a path.
                if (n + 1 < il.Length && il[n + 1].Op is 0x7B or 0x7C)
                    continue;
                // Back through ldfld links to ldarg.0.
                var path = new List<string>();
                int k = n - 1;
                while (k >= 0 && il[k].Op == 0x7B)
                    k--;
                if (k < 0 || il[k].Op != 0x02)
                    continue;
                bool whole = true;
                for (int link = k + 1; link <= n; link++)
                {
                    FieldDefinition? f = FieldOf(m, il[link].Token);
                    if (f is null)
                    {
                        whole = false;
                        break;
                    }
                    path.Add(m.Reader.GetString(f.Value.Name));
                    if (link == n && !HoldsGuarded(m, f.Value.Signature))
                        whole = false;
                }
                if (whole && !paths.Any(p => p.SequenceEqual(path)))
                    paths.Add(path.ToArray());
            }
        foreach (var (field, only) in resolveOnly)
            if (only) _resolutions.Add((body, field));
        _fieldsUsed[body] = paths;
        return paths;
    }

    // A field token's definition, in this module (a generic closure's
    // field through its member reference).
    static FieldDefinition? FieldOf(Module m, int token)
    {
        EntityHandle handle = MetadataTokens.EntityHandle(token);
        if (handle.Kind == HandleKind.FieldDefinition)
            return m.Reader.GetFieldDefinition((FieldDefinitionHandle)handle);
        if (handle.Kind != HandleKind.MemberReference)
            return null;
        MemberReference r = m.Reader.GetMemberReference((MemberReferenceHandle)handle);
        string name = m.Reader.GetString(r.Name);
        if (m.World.Type(m.TypeName(r.Parent)) is not var (tm, th) || tm != m)
            return null;
        foreach (FieldDefinitionHandle fh in m.Reader.GetTypeDefinition(th).GetFields())
            if (m.Reader.GetString(m.Reader.GetFieldDefinition(fh).Name) == name)
                return m.Reader.GetFieldDefinition(fh);
        return null;
    }

    // The field type after substituting the generic owner's arguments.
    static SignatureTypeCode FieldType(Module m, int token)
    {
        EntityHandle handle = MetadataTokens.EntityHandle(token);
        MetadataReader r = m.Reader;
        if (handle.Kind == HandleKind.FieldDefinition)
        {
            BlobReader blob = r.GetBlobReader(r.GetFieldDefinition((FieldDefinitionHandle)handle).Signature);
            blob.ReadByte();
            return blob.ReadSignatureTypeCode();
        }
        if (handle.Kind != HandleKind.MemberReference)
            return default;
        MemberReference member = r.GetMemberReference((MemberReferenceHandle)handle);
        BlobReader sig = r.GetBlobReader(member.Signature);
        sig.ReadByte();
        SignatureTypeCode code = sig.ReadSignatureTypeCode();
        if (code != SignatureTypeCode.GenericTypeParameter)
            return code;
        int index = sig.ReadCompressedInteger();
        if (member.Parent.Kind != HandleKind.TypeSpecification)
            return default;
        BlobReader spec = r.GetBlobReader(r.GetTypeSpecification((TypeSpecificationHandle)member.Parent).Signature);
        if (spec.ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance)
            return default;
        spec.ReadSignatureTypeCode();
        spec.ReadTypeHandle();
        int count = spec.ReadCompressedInteger();
        if (index >= count)
            return default;
        for (int a = 0; a < index; a++)
            SkipType(ref spec);
        return spec.ReadSignatureTypeCode();
    }

    // Whether a call returns data (as for fields), from its signature.
    public bool ReturnsData(Module m, int token)
    {
        EntityHandle handle = MetadataTokens.EntityHandle(token);
        MetadataReader r = m.Reader;
        if (handle.Kind == HandleKind.MethodSpecification)
            handle = r.GetMethodSpecification((MethodSpecificationHandle)handle).Method;
        BlobHandle signature = handle.Kind switch
        {
            HandleKind.MethodDefinition => r.GetMethodDefinition((MethodDefinitionHandle)handle).Signature,
            HandleKind.MemberReference => r.GetMemberReference((MemberReferenceHandle)handle).Signature,
            _ => default,
        };
        if (signature.IsNil)
            return false;
        BlobReader blob = r.GetBlobReader(signature);
        SignatureHeader header = blob.ReadSignatureHeader();
        if (header.IsGeneric)
            blob.ReadCompressedInteger();
        blob.ReadCompressedInteger();
        return IsData(blob.ReadSignatureTypeCode());
    }

    // Whether a type token names a number, bool, char or string (an array
    // element's type).
    public bool TypeIsData(Module m, int token)
    {
        EntityHandle handle = MetadataTokens.EntityHandle(token);
        if (handle.Kind is not (HandleKind.TypeReference or HandleKind.TypeDefinition))
            return false;
        return m.TypeName(handle) is "System.Boolean" or "System.Char" or "System.SByte" or "System.Byte"
            or "System.Int16" or "System.UInt16" or "System.Int32" or "System.UInt32" or "System.Int64"
            or "System.UInt64" or "System.Single" or "System.Double" or "System.IntPtr" or "System.UIntPtr"
            or "System.String";
    }

    static bool IsData(SignatureTypeCode code) => code is SignatureTypeCode.Boolean or SignatureTypeCode.Char
        or SignatureTypeCode.SByte or SignatureTypeCode.Byte or SignatureTypeCode.Int16 or SignatureTypeCode.UInt16
        or SignatureTypeCode.Int32 or SignatureTypeCode.UInt32 or SignatureTypeCode.Int64 or SignatureTypeCode.UInt64
        or SignatureTypeCode.Single or SignatureTypeCode.Double or SignatureTypeCode.IntPtr or SignatureTypeCode.UIntPtr
        or SignatureTypeCode.String;

    static void SkipType(ref BlobReader blob)
    {
        SignatureTypeCode code = blob.ReadSignatureTypeCode();
        switch (code)
        {
            case SignatureTypeCode.GenericTypeInstance:
                blob.ReadSignatureTypeCode();
                blob.ReadTypeHandle();
                int count = blob.ReadCompressedInteger();
                for (int a = 0; a < count; a++)
                    SkipType(ref blob);
                break;
            case SignatureTypeCode.TypeHandle:
                blob.ReadTypeHandle();
                break;
            case SignatureTypeCode.SZArray or SignatureTypeCode.Pointer or SignatureTypeCode.ByReference:
                SkipType(ref blob);
                break;
            case SignatureTypeCode.GenericTypeParameter or SignatureTypeCode.GenericMethodParameter:
                blob.ReadCompressedInteger();
                break;
            case SignatureTypeCode.RequiredModifier or SignatureTypeCode.OptionalModifier:
                blob.ReadTypeHandle();
                SkipType(ref blob);
                break;
            case SignatureTypeCode.Pinned or SignatureTypeCode.Sentinel:
                SkipType(ref blob);
                break;
            case SignatureTypeCode.Array:
            {
                // int[,]: the element type, then the shape (ECMA-335 II.23.2.13).
                SkipType(ref blob);
                blob.ReadCompressedInteger(); // rank
                int sizes = blob.ReadCompressedInteger();
                for (int k = 0; k < sizes; k++)
                    blob.ReadCompressedInteger();
                int lowerBounds = blob.ReadCompressedInteger();
                for (int k = 0; k < lowerBounds; k++)
                    blob.ReadCompressedSignedInteger();
                break;
            }
            case SignatureTypeCode.FunctionPointer:
            {
                // delegate*<int, int>: a whole method signature.
                SignatureHeader header = blob.ReadSignatureHeader();
                if (header.IsGeneric)
                    blob.ReadCompressedInteger();
                int parameters = blob.ReadCompressedInteger();
                SkipType(ref blob); // the return type
                for (int k = 0; k < parameters; k++)
                    SkipType(ref blob);
                break;
            }
        }
    }

    // A static of the module's own that holds a Guarded type and isn't
    // [ThreadStatic]: its name, or null.
    readonly Dictionary<(Module, int), string> _sharedStatics = new();
    public string SharedStatic(Module m, int token)
    {
        if (_sharedStatics.TryGetValue((m, token), out string known))
            return known;
        string name = null;
        // A generic type's static is named through a member reference: its
        // definition in this module, if it's there.
        if (FieldOf(m, token) is { } f)
        {
            bool threadStatic = false;
            foreach (CustomAttributeHandle ah in f.GetCustomAttributes())
            {
                CustomAttribute a = m.Reader.GetCustomAttribute(ah);
                EntityHandle type = a.Constructor.Kind switch
                {
                    HandleKind.MethodDefinition => m.Reader.GetMethodDefinition((MethodDefinitionHandle)a.Constructor).GetDeclaringType(),
                    HandleKind.MemberReference => m.Reader.GetMemberReference((MemberReferenceHandle)a.Constructor).Parent,
                    _ => default,
                };
                threadStatic |= !type.IsNil && m.TypeName(type).EndsWith("ThreadStaticAttribute", StringComparison.Ordinal);
            }
            if (!threadStatic && HoldsGuarded(m, f.Signature))
                name = m.Reader.GetString(f.Name);
        }
        _sharedStatics[(m, token)] = name;
        return name;
    }

    // Whether a field's type is, or holds (in a field, a type argument), one of Guarded.
    bool HoldsGuarded(Module m, BlobHandle signature)
    {
        BlobReader blob = m.Reader.GetBlobReader(signature);
        blob.ReadByte(); // FIELD
        return TypeHolds(m, ref blob, new HashSet<string>());
    }

    bool TypeHolds(Module m, ref BlobReader blob, HashSet<string> seen)
    {
        SignatureTypeCode code = blob.ReadSignatureTypeCode();
        while (code is SignatureTypeCode.RequiredModifier or SignatureTypeCode.OptionalModifier)
        {
            blob.ReadTypeHandle();
            code = blob.ReadSignatureTypeCode();
        }
        switch (code)
        {
            case SignatureTypeCode.GenericTypeInstance:
            {
                blob.ReadSignatureTypeCode();
                string name = m.TypeName(blob.ReadTypeHandle());
                bool holds = Guarded.Contains(Short(name)) || DefinitionHolds(name, seen);
                int count = blob.ReadCompressedInteger();
                for (int a = 0; a < count; a++)
                    holds |= TypeHolds(m, ref blob, seen);
                return holds;
            }
            case SignatureTypeCode.TypeHandle:
            {
                string name = m.TypeName(blob.ReadTypeHandle());
                return Guarded.Contains(Short(name)) || DefinitionHolds(name, seen);
            }
            case SignatureTypeCode.SZArray or SignatureTypeCode.Pointer or SignatureTypeCode.ByReference:
                return TypeHolds(m, ref blob, seen);
            case SignatureTypeCode.GenericTypeParameter or SignatureTypeCode.GenericMethodParameter:
                blob.ReadCompressedInteger();
                return false;
            default:
                return false; // a primitive, string, object, an array with bounds (not here)
        }
    }

    // Whether a type of the analyzed modules has a field that holds one.
    bool DefinitionHolds(string typeName, HashSet<string> seen)
    {
        if (!seen.Add(typeName) || _world.Type(typeName) is not var (m, th))
            return false;
        foreach (FieldDefinitionHandle fh in m.Reader.GetTypeDefinition(th).GetFields())
        {
            FieldDefinition f = m.Reader.GetFieldDefinition(fh);
            if (f.Attributes.HasFlag(System.Reflection.FieldAttributes.Static))
                continue;
            BlobReader blob = m.Reader.GetBlobReader(f.Signature);
            blob.ReadByte();
            if (TypeHolds(m, ref blob, seen))
                return true;
        }
        return false;
    }

    static string Short(string typeName)
    {
        int dot = typeName.LastIndexOf('.');
        return dot >= 0 ? typeName[(dot + 1)..] : typeName;
    }

    // An F# closure's constructor: ldarg.0; ldarg k; stfld F, for each k.
    public Dictionary<int, string> CtorStores(MethodRef ctor)
    {
        if (_ctorStores.TryGetValue(ctor, out var known))
            return known;
        var stores = new Dictionary<int, string>();
        Instruction[] il = ctor.Module.Body(ctor.Handle);
        if (il is not null)
            for (int n = 2; n < il.Length; n++)
            {
                if (il[n].Op != 0x7D || il[n - 2].Op != 0x02)
                    continue;
                int k = il[n - 1].Op switch
                {
                    0x03 => 1, 0x04 => 2, 0x05 => 3,
                    0x0E or 0xFE09 => il[n - 1].Operand,
                    _ => -1,
                };
                if (k < 1)
                    continue;
                EntityHandle handle = MetadataTokens.EntityHandle(il[n].Token);
                MetadataReader r = ctor.Module.Reader;
                string field = handle.Kind switch
                {
                    HandleKind.FieldDefinition => r.GetString(r.GetFieldDefinition((FieldDefinitionHandle)handle).Name),
                    HandleKind.MemberReference => r.GetString(r.GetMemberReference((MemberReferenceHandle)handle).Name),
                    _ => null,
                };
                if (field is not null)
                    stores[k] = field;
            }
        _ctorStores[ctor] = stores;
        return stores;
    }
}
