using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    // A nullable number, date or enum: it holds no reference, so it can leave
    // the scope. nint and nuint are left out, because they can be addresses.
    static bool OptionalValue(TypeReference? type) =>
        type is GenericInstanceType { ElementType.FullName: "System.Nullable`1" } maybe && FromCore(type) &&
        maybe.GenericArguments[0] is { MetadataType: not (MetadataType.IntPtr or MetadataType.UIntPtr) } value && LogScalar(value);

    // "int? a = null", "int? b = 5" and "int? c = d" are built in the local
    // itself. Its address goes to the one instruction that fills it, which is
    // the result here. A longer expression in between isn't followed.
    static Op? NewOptional(Op address, HashSet<Op> region, HashSet<Op> targets)
    {
        if (address.Operand is not VariableDefinition { VariableType: var type } || !OptionalValue(type)) return null;
        bool Direct(Op? i) => i != null && region.Contains(i) && !targets.Contains(i);
        var next = address.Next;
        if (!Direct(next)) return null;
        if (next.OpCode.Code == Code.Initobj)
            return next.Operand is TypeReference empty && empty.FullName == type.FullName && FromCore(empty) ? next : null;
        bool load = next.OpCode.Code is >= Code.Ldc_I4_M1 and <= Code.Ldc_R8 or
            >= Code.Ldarg_0 and <= Code.Ldloc_3 or Code.Ldarg or Code.Ldarg_S or Code.Ldloc or Code.Ldloc_S;
        return load && Direct(next.Next) && next.Next is { OpCode.Code: Code.Call, Operand: MethodReference { Name: ".ctor" } ctor } &&
            ctor.DeclaringType.FullName == type.FullName && FromCore(ctor.DeclaringType) ? next.Next : null;
    }
}
