using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    sealed record LocalExit(Op From, Op? Target, int Started, LocalExit? Outer);

    // A read outside the scope of a local that holds a temporary value: the
    // first one that can still see the value. An optimized build gives two
    // foreach loops one local, so a loop before or after the scope reads the
    // same local, but only after storing its own value there. reopens: the
    // value can still be there when the scope opens again. stores: also
    // follow what these put there.
    static Op? ReadAfterScope(MethodDefinition method, Op[] body, HashSet<Op> region, int slot, Op? opening,
        out bool reopens, List<Op>? stores = null)
    {
        reopens = true;
        var code = method.Body.Instructions;
        // An address can be kept and read later, wherever it was taken. Only
        // a foreach over a list uses it at once.
        if (code.FirstOrDefault(i => Local(i) == slot && i.OpCode.Code is Code.Ldloca or Code.Ldloca_S &&
            !region.Contains(i) && !IsOuterListStep(method, i, region)) is { } address)
            return address;

        // Follow the method from every way out of the scope, up to a store
        // outside it. A finally block is followed once for each leave that
        // runs it, so what it stores counts at the place where that leave goes.
        var handlers = method.Body.ExceptionHandlers;
        var finals = handlers.Where(h => h.HandlerType == ExceptionHandlerType.Finally).ToList();
        var seen = new HashSet<(Op, LocalExit?)>();
        var work = new Stack<(Op, LocalExit?)>();
        var reads = new List<Op>();
        void Go(Op? op, LocalExit? exit)
        {
            if (op != null && seen.Add((op, exit))) work.Push((op, exit));
        }
        void Leave(LocalExit way)
        {
            var run = Unwind(way);
            if (way.Started < run.Length)
                Go(run[way.Started].HandlerStart, way with { Started = way.Started + 1 });
            else Go(way.Target, way.Outer);
        }
        ExceptionHandler[] Unwind(LocalExit way) => finals.Where(h =>
            Within(way.From, h.TryStart, h.TryEnd) &&
            (way.Target == null || !Within(way.Target, h.TryStart, h.TryEnd)))
            .OrderBy(h => h.TryEnd.Offset - h.TryStart.Offset).ToArray();

        // Filters run before unwind. Each possible handler sees the stores
        // of the intervening finally blocks. A throw inside one starts a
        // fresh search from that instruction, before any later stores.
        void Throws(Op op, LocalExit? exit)
        {
            if (!MayThrow(op)) return;
            // An uncaught exception also runs the finally blocks, in
            // order. Jumping directly to an outer one would skip stores.
            Leave(new LocalExit(op, null, 0, null));
            foreach (var h in handlers)
            {
                if (!Within(op, h.TryStart, h.TryEnd)) continue;
                var way = exit;
                while (way != null && !InHandler(h.HandlerStart, Unwind(way)[way.Started - 1]))
                    way = way.Outer;
                Go(h.FilterStart, way);
                if (h.HandlerType == ExceptionHandlerType.Fault) Go(h.HandlerStart, null);
                else if (h.HandlerType != ExceptionHandlerType.Finally)
                    Leave(new LocalExit(op, h.HandlerStart, 0, way));
            }
        }
        // From where the scope puts a value there. A handler in the scope can
        // have been reached in several ways, and a filter goes on in one:
        // start at every way out instead.
        var puts = body.Where(i => Local(i) == slot && !IsLoad(i) && !StoresNull(method, i)).ToList();
        bool direct = !puts.Any(i => handlers.Any(h => InHandlerOrFilter(i, h)));
        if (direct)
            foreach (var op in puts) Go(op.Next, null);
        else
            foreach (var op in body)
            {
                Throws(op, null);
                if (op.OpCode.Code is Code.Leave or Code.Leave_S && !region.Contains((Op)op.Operand))
                    Leave(new LocalExit(op, (Op)op.Operand, 0, null));
            }
        foreach (var op in stores ?? []) Go(op.Next, null);
        while (work.TryPop(out var next))
        {
            var (op, exit) = next;
            Throws(op, exit);
            if (Local(op) == slot)
            {
                // A store in the scope, as in a finally on the way out, can
                // put another temporary value there. A null ends the value,
                // but from a way out the walk can meet it before the store.
                if (op.OpCode.Name.StartsWith("stloc") &&
                    (!region.Contains(op) || direct && StoresNull(method, op))) continue;
                if (op.OpCode.Name.StartsWith("ldloc") && !region.Contains(op)) reads.Add(op);
            }
            if (op.OpCode.Code is Code.Leave or Code.Leave_S)
            {
                Leave(new LocalExit(op, (Op)op.Operand, 0, exit));
                continue;
            }
            if (op.OpCode.Code == Code.Endfinally)
            {
                if (exit != null) Leave(exit);
                continue;
            }
            if (op.Operand is Op target) Go(target, exit);
            if (op.Operand is Op[] cases)
                foreach (var arm in cases) Go(arm, exit);
            if (op.OpCode.FlowControl is not (FlowControl.Branch or FlowControl.Return or FlowControl.Throw))
                Go(op.Next, exit);
        }
        reopens = opening == null || seen.Any(s => s.Item1 == opening);
        return reads.MinBy(i => i.Offset);
    }

    // A local that is null each time the scope opens: no other value stored
    // outside the scope or in it can still be there at Open. fsc leaves out
    // the store of a first null.
    static bool StartsNull(MethodDefinition method, Op[] body, HashSet<Op> region, int slot, bool canReopen, Op? opening)
    {
        var type = method.Body.Variables[slot].VariableType;
        if (type.IsValueType || type.IsGenericParameter || type.IsByReference || type.IsPointer || !method.Body.InitLocals)
            return false;
        var code = method.Body.Instructions;
        var stores = code.Where(i => Local(i) == slot && i.OpCode.Name.StartsWith("stloc")).ToList();
        var others = stores.Where(i => !region.Contains(i) && !StoresNull(method, i)).ToList();
        // Where a finally, a catch or its filter goes on depends on what ran it.
        if (others.Any(i => method.Body.ExceptionHandlers.Any(h => InHandlerOrFilter(i, h)))) return false;
        // An out argument in the scope is a store as well.
        bool comesBack = canReopen && body.Any(i => Local(i) == slot && !IsLoad(i));
        if (others.Count == 0 && !comesBack) return true;
        ReadAfterScope(method, comesBack ? body : [], region, slot, opening, out bool reopens, others);
        return !reopens;
    }

    static bool IsLoad(Op op) => op.OpCode.Name == "ldloc" || op.OpCode.Name.StartsWith("ldloc.");

    // The null can also be an argument in front of an out one.
    static bool StoresNull(MethodDefinition method, Op store) =>
        store.OpCode.Name.StartsWith("stloc") && store.Previous?.OpCode.Code == Code.Ldnull &&
        !method.Body.Instructions.Any(i => i.Operand == store || i.Operand is Op[] arms && arms.Contains(store));

    static bool InHandler(Op op, ExceptionHandler h) =>
        op.Offset >= h.HandlerStart.Offset && (h.HandlerEnd == null || op.Offset < h.HandlerEnd.Offset);

    static bool InHandlerOrFilter(Op op, ExceptionHandler h) => InHandler(op, h) ||
        h.FilterStart != null && Within(op, h.FilterStart, h.HandlerStart);

    // A step of a foreach over a list that is outside the scope.
    static bool IsOuterListStep(MethodDefinition method, Op address, HashSet<Op> region)
    {
        if (region.Contains(address) || address.Next == null) return false;
        var targets = new HashSet<Op>();
        foreach (var i in method.Body.Instructions)
        {
            if (i.Operand is Op target) targets.Add(target);
            if (i.Operand is Op[] cases) targets.UnionWith(cases);
        }
        return ListStep(address, method.Body.Instructions.ToHashSet(), targets) != null;
    }
}
