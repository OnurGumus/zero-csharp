using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    // A read outside the scope of a local that holds a temporary value: the
    // first one that can still see the value. An optimized build gives two
    // foreach loops one local, so a loop before or after the scope reads the
    // same local, but only after storing its own value there.
    static Op? ReadAfterScope(MethodDefinition method, Op[] body, HashSet<Op> region, int slot)
    {
        var code = method.Body.Instructions;
        // An address can be kept and read later, wherever it was taken. Only
        // a foreach over a list uses it at once.
        if (code.FirstOrDefault(i => Local(i) == slot && i.OpCode.Code is Code.Ldloca or Code.Ldloca_S &&
            !region.Contains(i) && !IsOuterListStep(method, i, region)) is { } address)
            return address;

        // Follow the method from every way out of the scope, up to a store.
        var seen = new HashSet<Op>();
        var work = new Stack<Op>();
        var reads = new List<Op>();
        void Go(Op? op)
        {
            if (op != null && seen.Add(op)) work.Push(op);
        }
        // An exception can leave any instruction before it stores.
        void Throws(Op op)
        {
            foreach (var h in method.Body.ExceptionHandlers)
            {
                if (!Within(op, h.TryStart, h.TryEnd)) continue;
                Go(h.HandlerStart);
                Go(h.FilterStart);
            }
        }
        foreach (var op in body)
        {
            Throws(op);
            if (op.OpCode.Code is Code.Leave or Code.Leave_S && !region.Contains((Op)op.Operand))
                Go((Op)op.Operand);
        }
        while (work.TryPop(out var op))
        {
            Throws(op);
            if (Local(op) == slot)
            {
                if (op.OpCode.Name.StartsWith("stloc")) continue;
                if (op.OpCode.Name.StartsWith("ldloc") && !region.Contains(op)) reads.Add(op);
            }
            if (op.Operand is Op target) Go(target);
            if (op.Operand is Op[] cases)
                foreach (var arm in cases) Go(arm);
            if (op.OpCode.FlowControl is not (FlowControl.Branch or FlowControl.Return or FlowControl.Throw))
                Go(op.Next);
        }
        return reads.MinBy(i => i.Offset);
    }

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
