using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    // foreach keeps the list's enumerator, a struct, in a local and calls it
    // through the local's address. MoveNext, Current and Dispose only read the
    // list and change the enumerator's own fields. Consume the address and the
    // call as one operation, so no address of the enumerator is copied or
    // passed on. Returns the call.
    static Op? ListStep(Op address, HashSet<Op> region, HashSet<Op> targets)
    {
        if (address.OpCode.Code is not (Code.Ldloca or Code.Ldloca_S) ||
            address.Operand is not VariableDefinition { VariableType: GenericInstanceType walker } ||
            !IsListEnumerator(walker)) return null;
        bool Follows(Op? op) => op != null && region.Contains(op) && !targets.Contains(op);
        var next = address.Next;
        if (!region.Contains(address) || !Follows(next)) return null;
        if (next.OpCode.Code == Code.Call)
            return next.Operand is MethodReference { HasThis: true, Parameters.Count: 0,
                Name: "MoveNext" or "get_Current" or "Dispose" } step && step is not GenericInstanceMethod &&
                Same(step.DeclaringType, walker) ? next : null;
        return next.OpCode.Code == Code.Constrained && next.Operand is TypeReference target && Same(target, walker) &&
            Follows(next.Next) && next.Next is { OpCode.Code: Code.Callvirt, Operand: MethodReference
                { FullName: "System.Void System.IDisposable::Dispose()" } dispose } &&
            CoreLibrary(dispose.DeclaringType) ? next.Next : null;

        static bool Same(TypeReference type, GenericInstanceType walker) =>
            type is GenericInstanceType t && IsListEnumerator(t) && t.FullName == walker.FullName;
    }

    // The finally blocks of a helper whose only protected regions are foreach
    // loops over lists: each disposes the loop's enumerator and does nothing
    // else. Null for a helper with any other handler.
    static List<ExceptionHandler>? ListLoops(MethodDefinition helper)
    {
        foreach (var h in helper.Body.ExceptionHandlers)
        {
            if (h.HandlerType != ExceptionHandlerType.Finally || h.HandlerStart != h.TryEnd || h.HandlerEnd == null)
                return null;
            var cleanup = Range(h.HandlerStart, h.HandlerEnd).Where(i => i.OpCode.Code != Code.Nop).ToArray();
            if (cleanup.Length is not (3 or 4) || cleanup[^1].OpCode.Code != Code.Endfinally ||
                ListStep(cleanup[0], cleanup.ToHashSet(), []) is not { Operand: MethodReference { Name: "Dispose" } } dispose ||
                dispose != cleanup[^2])
                return null;
        }
        return [.. helper.Body.ExceptionHandlers];
    }

    static bool IsListEnumerator(GenericInstanceType type) => CoreLibrary(type) &&
        type.ElementType.FullName == "System.Collections.Generic.List`1/Enumerator";

    static bool CoreLibrary(TypeReference type) => type.Scope.Name is "System.Private.CoreLib" or "System.Runtime";
}
