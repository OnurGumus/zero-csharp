using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    const string TakeString = "System.String StrBuilder::TakeString()";
    const string ReplaceText = $"System.String Regex::Replace(Arena,{CharSpanName},{CharSpanName},System.Int32)";
    const string AppendText = $"System.Boolean Regex::Replace(StrBuilder,{CharSpanName},{CharSpanName},System.Int32)";
    const string ExpandText = $"System.Boolean Regex::AppendReplacement(StrBuilder,{CharSpanName},RegexMatch&,{CharSpanName})";

    // The compiled pattern predates the round. Check the path from making
    // a private builder to turning its buffer into the result string.
    // The matcher reads spans, and StrBuilder.Append copies their chars.
    // No evaluator or caller-supplied builder is part of this contract.
    static void VerifyRegex(ModuleDefinition module, List<string> signatures)
    {
        foreach (string name in new[] { ReplaceText, AppendText, ExpandText, TakeString })
        {
            var type = module.GetType(name == TakeString ? "StrBuilder" : "Regex");
            var m = type?.Methods.SingleOrDefault(x => x.FullName == name);
            if (m is not { HasBody: true } || m.Body.HasExceptionHandlers || m.IsStatic != (name == ExpandText))
                throw new ToolFailure("temporary-contracts", $"Cannot inspect {name}.");
            foreach (var op in m.Body.Instructions)
            {
                bool allowed = op.OpCode.Code switch
                {
                    Code.Call => RegexLeaf((MethodReference)op.Operand),
                    Code.Initobj => op.Previous.OpCode.Code is Code.Ldloca or Code.Ldloca_S,
                    Code.Ldfld => name == TakeString,
                    Code.Starg or Code.Starg_S => op.Operand is ParameterDefinition
                        { ParameterType.MetadataType: MetadataType.Int32 },
                    Code.Nop or Code.Ret or Code.Dup or Code.Pop or Code.Ldnull or Code.Ldstr or
                    >= Code.Ldarg_0 and <= Code.Stloc_3 or Code.Ldarg or Code.Ldarg_S or
                    Code.Ldarga or Code.Ldarga_S or Code.Ldloc or Code.Ldloc_S or Code.Ldloca or
                    Code.Ldloca_S or Code.Stloc or Code.Stloc_S or >= Code.Ldc_I4_M1 and <= Code.Ldc_I4 or
                    >= Code.Br_S and <= Code.Switch or Code.Ldind_U2 or Code.Add or Code.Sub or
                    Code.Mul or Code.And or Code.Ceq or Code.Cgt or Code.Clt or Code.Conv_U => true,
                    _ => false
                };
                if (!allowed)
                    throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {name} at {op}");
            }
        }
        signatures.Add(ReplaceText);
    }

    static bool RegexLeaf(MethodReference call) =>
        CharSpan(call.DeclaringType) &&
            call.Name is "Slice" or "get_Item" or "get_Length" ||
        call is MethodDefinition && call.FullName is
            AppendText or ExpandText or TakeString or
            "StrBuilder StrBuilder::Create(Arena,System.Int32)" or "System.Boolean StrBuilder::get_IsCreated()" or
            $"System.Boolean StrBuilder::Append({CharSpanName})" or "System.String Str::MakeString(System.Byte*,System.Int32)" or
            $"RegexMatches Regex::Matches({CharSpanName})" or "RegexMatches/Enumerator RegexMatches::GetEnumerator()" or
            "System.Boolean RegexMatches/Enumerator::MoveNext()" or "RegexMatch RegexMatches/Enumerator::get_Current()" or
            "System.Int32 RegexMatch::get_Index()" or "System.Int32 RegexMatch::get_Length()" or
            "System.Int32 RegexMatch::get_GroupsInMatch()" or "Regex RegexMatch::get_Regex()" or
            $"System.Int32 Regex::GroupNumberFromName({CharSpanName})" or "RegexGroups RegexMatch::get_Groups()" or
            "RegexGroup RegexGroups::get_Item(System.Int32)" or $"{CharSpanName} RegexGroup::get_Value()" or
            $"{CharSpanName} System.MemoryExtensions::AsSpan(System.String)" or
            $"System.Int32 System.MemoryExtensions::IndexOf({CharSpanName},System.Char)";

    // Consume the receiver address and the entire call together. Both
    // compilers load the pattern by address and pass two strings as spans.
    // Only a direct reload of the parameter passed to Open owns the output.
    static Op? RegexReplacement(MethodDefinition method, Op open, Op address,
        HashSet<Op> region, HashSet<Op> targets, Lazy<HashSet<string>> contracts)
    {
        if (open.Operand is not MethodReference { FullName: "Temporary/Scope Temporary::Open(Arena)" })
            return null;

        ParameterDefinition? Argument(Op load)
        {
            if (load.OpCode.Code is Code.Ldarg or Code.Ldarg_S) return (ParameterDefinition)load.Operand;
            if (load.OpCode.Code is not (>= Code.Ldarg_0 and <= Code.Ldarg_3)) return null;
            int index = load.OpCode.Code - Code.Ldarg_0 - (method.HasThis ? 1 : 0);
            return index < 0 ? null : method.Parameters[index];
        }

        bool Direct(Op op) => region.Contains(op) && !targets.Contains(op);
        bool Text(Op load) => Direct(load) && (load.OpCode.Code == Code.Ldstr ||
            Argument(load)?.ParameterType.MetadataType == MetadataType.String) && Direct(load.Next) &&
            load.Next.OpCode.Code == Code.Call && load.Next.Operand is MethodReference view &&
            StringSlice(view) && view.Parameters.Count == 1;
        var arena = address.Next;
        if (!Direct(arena) || Argument(arena) is not { ParameterType: { FullName: "Arena", Scope.Name: "BflatLib" } } work ||
            open.Previous == null || Argument(open.Previous) != work ||
            method.Body.Instructions.Any(i => i.Operand == open || i.Operand is Op[] jumps && jumps.Contains(open) ||
                i.Operand == work && i.OpCode.Code is Code.Starg or Code.Starg_S or Code.Ldarga or Code.Ldarga_S))
            return null;
        var input = arena.Next;
        if (!Text(input)) return null;
        var replacement = input.Next.Next;
        if (!Text(replacement)) return null;
        var count = replacement.Next.Next;
        if (!Direct(count) || count.OpCode.Code is not (>= Code.Ldc_I4_M1 and <= Code.Ldc_I4)) return null;
        var invoke = count.Next;
        return Direct(invoke) && invoke.OpCode.Code == Code.Call && invoke.Operand is MethodReference
            { HasThis: true, DeclaringType.Scope.Name: "BflatLib", FullName: ReplaceText } &&
            contracts.Value.Contains(ReplaceText) ? invoke : null;
    }
}
