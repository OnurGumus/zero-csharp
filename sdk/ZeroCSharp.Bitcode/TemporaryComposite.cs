using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;
using R = ZeroBitcode.TemporaryReceiver;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    const string PrintComposite = "System.Void System.Console::WriteLine(System.String,System.Object[])";
    const string FormatComposite = "System.String System.String::Format(System.String,System.Object[])";
    const string FormatInvariant = "System.String System.String::Format(System.IFormatProvider,System.String,System.Object[])";
    const string InvariantGetter = $"{Culture} {Culture}::get_InvariantCulture()";

    // An object[] supplied by the caller can contain an arbitrary
    // IFormattable. Consume only an inline params array, from newarr up
    // to the formatting call, without branches or aliases to the array.
    static Op? CompositeFormat(MethodDefinition method, Op array, Frame frame, HashSet<Op> region,
        HashSet<Op> targets, Lazy<HashSet<string>> contracts)
    {
        if (array.Operand is not TypeReference { MetadataType: MetadataType.Object }) return null;
        bool Direct(Op i) => region.Contains(i) && !targets.Contains(i);
        var next = array.Next;
        while (Direct(next) && next.OpCode.Code == Code.Dup)
        {
            var index = next.Next;
            if (!Direct(index) || index.OpCode.Code is not (>= Code.Ldc_I4_0 and <= Code.Ldc_I4)) return null;
            var value = index.Next;
            if (!Direct(value)) return null;
            next = value.Next;
            if (Direct(next) && next.OpCode.Code == Code.Box &&
                next.Operand is TypeReference box && FromCore(box) && CollectionScalar(box))
            {
                if (value.OpCode.Code is not (>= Code.Ldc_I4_M1 and <= Code.Ldc_R8 or
                    >= Code.Ldarg_0 and <= Code.Ldloc_3 or Code.Ldarg or Code.Ldarg_S or Code.Ldloc or Code.Ldloc_S))
                    return null;
                next = next.Next;
            }
            else if (value.OpCode.Code != Code.Ldstr)
            {
                if (value.OpCode.Code is Code.Ldloc or Code.Ldloc_S or >= Code.Ldloc_0 and <= Code.Ldloc_3)
                {
                    int slot = Local(value);
                    if (method.Body.Variables[slot].VariableType.MetadataType != MetadataType.String &&
                        !frame.Locals[slot].Value.Is(R.BoxedScalar)) return null;
                }
                else if (LoadedParameter(method, value)?.ParameterType.MetadataType != MetadataType.String) return null;
            }
            if (!Direct(next) || next.OpCode.Code != Code.Stelem_Ref &&
                !(next.OpCode.Code == Code.Stelem_Any && next.Operand is TypeReference { MetadataType: MetadataType.Object }))
                return null;
            next = next.Next;
        }
        if (!Direct(next) || next.OpCode.Code != Code.Call ||
            next.Operand is not MethodReference { HasThis: false } call) return null;
        if (call.FullName == PrintComposite && call.DeclaringType.Scope.Name == "BflatLib" &&
            contracts.Value.Contains(PrintComposite)) return next;
        return IsString(call) && call.FullName is FormatComposite or FormatInvariant ? next : null;
    }
}
