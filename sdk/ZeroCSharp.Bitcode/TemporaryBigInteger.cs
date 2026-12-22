using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    static bool IsBigInteger(TypeReference type) =>
        type.FullName == "System.Numerics.BigInteger" && type.Scope.Name == "System.Private.CoreLib";

    static bool BigIntegerConstructor(MethodReference ctor) =>
        IsBigInteger(ctor.DeclaringType) && ctor.Parameters.Count == 1 &&
        (CollectionScalar(ctor.Parameters[0].ParameterType) ||
         ctor.Parameters[0].ParameterType.FullName == "System.Byte[]");

    // A BigInteger is a struct, but copies share its digit array. Even
    // arithmetic on two older inputs can allocate digits in this round.
    static bool BigIntegerOperation(MethodReference call, bool nullProvider)
    {
        if (call.HasThis) return false;
        var type = call.DeclaringType;
        if (type.Scope.Name == "FSharp.Core")
        {
            // Without optimization fsc leaves the literal factory in the IL,
            // and FromString (literals beyond 64 bits) is never inlined.
            if (type.FullName == "Microsoft.FSharp.Core.NumericLiterals/NumericLiteralI")
                return IsBigInteger(call.ReturnType) &&
                    call.Name is "FromZero" or "FromOne" or "FromInt32" or "FromInt64" or "FromString";
            return type.FullName == "Microsoft.FSharp.Core.LanguagePrimitives/HashCompare" &&
                call is GenericInstanceMethod g && g.GenericArguments.Count == 1 &&
                IsBigInteger(g.GenericArguments[0]) &&
                call.Name is "GenericComparisonIntrinsic" or "GenericEqualityIntrinsic" or
                    "GenericLessThanIntrinsic" or "GenericGreaterThanIntrinsic" or
                    "GenericLessOrEqualIntrinsic" or "GenericGreaterOrEqualIntrinsic";
        }
        if (!IsBigInteger(type) || call is GenericInstanceMethod) return false;
        // A custom provider can execute arbitrary code: only a literal null.
        if (call.Name == "Parse")
            return nullProvider && call.Parameters.Count == 2 &&
                call.Parameters[0].ParameterType.MetadataType == MetadataType.String &&
                call.Parameters[1].ParameterType.FullName == "System.IFormatProvider";
        return call.Parameters.All(p => CollectionScalar(p.ParameterType) || IsBigInteger(p.ParameterType)) &&
            (call.Name.StartsWith("op_", StringComparison.Ordinal) || call.Name is
                "get_Zero" or "get_One" or "get_MinusOne" or "Abs" or "Negate" or "Compare" or
                "CopySign" or "IsNegative" or "Min" or "Max" or "MinMagnitude" or "MaxMagnitude" or "Clamp" or "Add" or
                "Subtract" or "Multiply" or "Divide" or "Remainder" or "Pow" or "Log2" or
                "PopCount" or "LeadingZeroCount" or "TrailingZeroCount" or "RotateLeft" or
                "RotateRight" or "IsPow2" or "IsPositive" or "IsInteger" or "IsEvenInteger" or "IsOddInteger");
    }

    // Consume the address and its immediate read together. Never let a
    // managed pointer to a local travel through the simulated stack.
    static Op? BigIntegerRead(Op address, HashSet<Op> region, HashSet<Op> targets)
    {
        var type = address.Operand switch
        {
            VariableDefinition local => local.VariableType,
            ParameterDefinition arg => arg.ParameterType,
            _ => null
        };
        if (type == null || !IsBigInteger(type)) return null;
        bool Direct(Op op) => region.Contains(op) && !targets.Contains(op);
        var next = address.Next;
        if (!Direct(next)) return null;
        if (next.OpCode.Code == Code.Constrained && next.Operand is TypeReference t && IsBigInteger(t))
        {
            var invoke = next.Next;
            return Direct(invoke) && invoke.OpCode.Code == Code.Callvirt &&
                invoke.Operand is MethodReference m && m.DeclaringType.Scope.Name == "System.Private.CoreLib" &&
                m.FullName is "System.String System.Object::ToString()" or "System.Int32 System.Object::GetHashCode()"
                ? invoke : null;
        }
        return next.OpCode.Code == Code.Call && next.Operand is MethodReference call &&
            IsBigInteger(call.DeclaringType) && call.HasThis && call.Parameters.Count == 0 &&
            call.Name is "get_Sign" or "get_IsZero" or "get_IsOne" or "get_IsEven" or
                "get_IsPowerOfTwo" or "GetBitLength" or "GetHashCode" or "ToString" or "ToByteArray"
            ? next : null;
    }
}
