using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    // Cecil's FullName omits assembly identities, including the element
    // type of a generic method. Check all closed arguments as well.
    static bool CoreType(TypeReference type) =>
        type.Scope is AssemblyNameReference { Name: "System.Private.CoreLib" } &&
        (type is not GenericInstanceType generic || generic.GenericArguments.All(CoreType));

    static bool CoreSignature(MethodReference call) =>
        CoreType(call.DeclaringType) &&
        (call is not GenericInstanceMethod generic || generic.GenericArguments.All(CoreType));

    static bool PrimitiveArrayData(Op op, HashSet<Op> region, HashSet<Op> targets,
        Lazy<HashSet<string>>? contracts) =>
        op.Operand is FieldDefinition { IsStatic: true, RVA: > 0 } &&
        op.Previous is { OpCode.Code: Code.Dup, Previous: { OpCode.Code: Code.Newarr,
            Operand: TypeReference element } } &&
        region.Contains(op.Previous.Previous) && !targets.Contains(op.Previous) && !targets.Contains(op) &&
        op.Next is { OpCode.Code: Code.Call, Operand: MethodReference method } &&
        region.Contains(op.Next) && !targets.Contains(op.Next) && FromCore(method.DeclaringType) &&
        method.FullName == "System.Void System.Runtime.CompilerServices.RuntimeHelpers::InitializeArray(System.Array,System.RuntimeFieldHandle)" &&
        (element.MetadataType == MetadataType.Byte ||
            element.MetadataType == MetadataType.Single && CoreSignature(method) &&
            contracts != null && contracts.Value.Contains(CheckedCore));

    // These operations are bound to the checked core. BitArray is sealed
    // and its indexer can write only a bit, even on a caller's array.
    static Value? ArrayConstructor(MethodReference ctor, Value fresh)
    {
        if (ctor.DeclaringType.Name is not ("BitArray" or "Range") || !CoreSignature(ctor)) return null;
        return ctor.FullName switch
        {
            "System.Void System.Collections.BitArray::.ctor(System.Int32)" or
            "System.Void System.Collections.BitArray::.ctor(System.Int32,System.Boolean)" => fresh,
            "System.Void System.Range::.ctor(System.Index,System.Index)" => default(Value),
            _ => null
        };
    }

    static Value? ArrayCall(MethodReference call, Value fresh)
    {
        if (call.DeclaringType.Name is not ("BitArray" or "Index" or "RuntimeHelpers") ||
            !CoreSignature(call)) return null;
        return call.FullName switch
        {
            "System.Int32 System.Collections.BitArray::get_Length()" or
            "System.Void System.Collections.BitArray::SetAll(System.Boolean)" or
            "System.Boolean System.Collections.BitArray::get_Item(System.Int32)" or
            "System.Void System.Collections.BitArray::set_Item(System.Int32,System.Boolean)" or
            "System.Index System.Index::FromStart(System.Int32)" or
            "System.Index System.Index::op_Implicit(System.Int32)" => default(Value),
            // A range creates a new array even when the input outlives the round.
            "!!0[] System.Runtime.CompilerServices.RuntimeHelpers::GetSubArray<System.Int32>(!!0[],System.Range)" => fresh,
            _ => null
        };
    }
}
