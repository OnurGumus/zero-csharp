using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;
using R = ZeroBitcode.TemporaryReceiver;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    const string StrHandler = "StrBuilder/InterpolatedHandler";
    const string CreateText = "StrBuilder StrBuilder::Create(Arena,System.Int32)";
    const string BuildText = $"System.String Str::Format(Arena,{StrHandler}&)";
    const string AppendHandler = $"System.Boolean StrBuilder::Append({StrHandler}&)";
    const string PrintSpan = $"System.Void System.Console::WriteLine({CharSpanName})";
    const string TextSpan = $"{CharSpanName} StrBuilder::AsSpan()";
    const string CopyText = "System.String StrBuilder::ToArenaString(Arena)";
    const string LowerHex = "Hex Hex::get_Lower()";

    // Accept just the getter on the scope whose disposal we checked.
    // No jump may substitute a different receiver at the call.
    static bool ScopeArena(Op op, int scope, HashSet<Op> region, HashSet<Op> targets) =>
        scope >= 0 && op.OpCode.Code is Code.Ldloca or Code.Ldloca_S && Local(op) == scope &&
        region.Contains(op.Next) && !targets.Contains(op.Next) &&
        op.Next is { OpCode.Code: Code.Call, Operand: MethodReference
            { FullName: "Arena Temporary/Scope::get_Arena()", DeclaringType.Scope.Name: "BflatLib" } };

    // Only reload the unchanged parameter used for this Open. In
    // particular a second Arena, even of the same size, is not restored.
    static ParameterDefinition? WorkArena(MethodDefinition method, Op? open)
    {
        if (open?.Operand is not MethodReference { FullName: "Temporary/Scope Temporary::Open(Arena)" } ||
            open.Previous == null || LoadedParameter(method, open.Previous) is not
                { ParameterType: { FullName: "Arena", Scope.Name: "BflatLib" } } work ||
            method.Body.Instructions.Any(i => i.Operand == open || i.Operand is Op[] jumps && jumps.Contains(open) ||
                i.Operand == work && i.OpCode.Code is Code.Starg or Code.Starg_S or Code.Ldarga or Code.Ldarga_S))
            return null;
        return work;
    }

    // A byref to a builder must not become a reference to a different
    // builder later. Roslyn also spills that address for Append($"...").
    static bool TextLocal(MethodDefinition method, Op address, HashSet<Op> region)
    {
        if (!region.Contains(address) || address.Operand is not VariableDefinition
            { VariableType: { Scope.Name: "BflatLib", FullName: "StrBuilder" or StrHandler } } slot)
            return false;
        return method.Body.Instructions.Count(i => Local(i) == slot.Index &&
            i.OpCode.Code is Code.Stloc or Code.Stloc_S or >= Code.Stloc_0 and <= Code.Stloc_3) == 1;
    }

    // TakeString turns a handler's backing storage into a string. Accept
    // only the compiler's straight-line initialization, appends and final
    // consumption, with no handler copies or access after that call.
    static bool HandlerLifetime(MethodDefinition method, Op create, HashSet<Op> region,
        HashSet<Op> targets, string finish)
    {
        var store = create.Next;
        int slot = Local(store);
        if (slot < 0 || store.OpCode.Code is not (Code.Stloc or Code.Stloc_S or >= Code.Stloc_0 and <= Code.Stloc_3))
            return false;
        for (var i = store; region.Contains(i) && !targets.Contains(i); i = i.Next)
        {
            if (i.Operand is Op or Op[]) return false;
            if (i == store || Local(i) != slot) continue;
            if (i.OpCode.Code is not (Code.Ldloca or Code.Ldloca_S)) return false;
            if (i.Next is { OpCode.Code: Code.Call, Operand: MethodReference end } && end.FullName == finish)
                return region.Contains(i.Next) && !targets.Contains(i.Next) &&
                    method.Body.Instructions.All(x => Local(x) != slot || x.Offset >= store.Offset && x.Offset <= i.Offset);
            if (i.Next.OpCode.Code is Code.Stloc or Code.Stloc_S or >= Code.Stloc_0 and <= Code.Stloc_3)
                return false;
        }
        return false;
    }

    static bool BuilderEntry(MethodReference m) => m.FullName is
        CreateText or BuildText or AppendHandler or PrintSpan or PrintComposite or TextSpan or CopyText or LowerHex or
        $"System.Void {StrHandler}::.ctor(System.Int32,System.Int32,Arena)" or
        $"System.Void {StrHandler}::.ctor(System.Int32,System.Int32,StrBuilder)" or
        $"System.Boolean StrBuilder::Append({CharSpanName})" or
        "System.Boolean StrBuilder::Append(System.Char)" or "System.Boolean StrBuilder::Append(System.Int32)" or
        $"System.Boolean StrBuilder::Replace({CharSpanName},{CharSpanName})" or
        $"System.Boolean StrBuilder::Insert(System.Int32,{CharSpanName})" or
        "System.Void StrBuilder::Remove(System.Int32,System.Int32)" or
        "System.Void StrBuilder::set_Item(System.Int32,System.Char)" ||
        m.DeclaringType.FullName == "Hex" && m.Name == "Of" &&
            m.Parameters is [{ ParameterType.MetadataType: >= MetadataType.SByte and <= MetadataType.UInt64 },
                { ParameterType.MetadataType: MetadataType.Int32 }] ||
        m.DeclaringType.FullName == StrHandler && m.Name is "AppendLiteral" or "AppendFormatted";

    // Verify the code shipped in this SDK, including the forwarding
    // methods and growth paths. Formatting generic holes is restricted
    // to built-in numeric types at the use site.
    static void VerifyTextBuilders(ModuleDefinition module, List<string> signatures)
    {
        var seen = new HashSet<MethodDefinition>();
        foreach (string name in new[] { "StrBuilder", StrHandler, "Str", "Hex", "System.Console" })
        foreach (var m in module.GetType(name).Methods.Where(m => m.IsPublic && BuilderEntry(m)))
        {
            Visit(m);
            signatures.Add(m.FullName);
        }

        void Visit(MethodDefinition m)
        {
            if (!seen.Add(m)) return;
            if (!m.HasBody) throw new ToolFailure("temporary-contracts", $"Cannot inspect {m.FullName}");
            foreach (var op in m.Body.Instructions)
            {
                if (op.OpCode.Code is Code.Stsfld or Code.Ldsfld or Code.Ldsflda or Code.Stind_Ref or
                    Code.Stelem_Ref or Code.Calli or Code.Ldftn or Code.Ldvirtftn ||
                    op.Operand is FieldReference { DeclaringType.FullName: not
                        ("StrBuilder" or "StrBuilder/Header" or StrHandler or "Hex") })
                    throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {m.FullName} at {op}");
                if (op.Operand is not MethodReference call) continue;
                if (call.GetElementMethod() is MethodDefinition target &&
                    (target.DeclaringType.FullName is "StrBuilder" or StrHandler or "Hex" ||
                     target.DeclaringType.FullName == "Str" && target.Name is "ToArenaString" or "Concat"))
                    Visit(target);
                else if (!BuilderLeaf(call))
                    throw new ToolFailure("temporary-contracts", $"Cannot verify {m.FullName} through {call.FullName}");
            }
        }
    }

    static bool BuilderLeaf(MethodReference call)
    {
        if (FromCore(call.DeclaringType))
            return call.DeclaringType.FullName is CharSpanName or "System.Span`1<System.Char>" ||
                call.FullName is FormatComposite or "System.Void System.Environment::FailFast(System.String)" or
                    "System.String System.IFormattable::ToString(System.String,System.IFormatProvider)" ||
                call.DeclaringType.FullName == "System.Runtime.CompilerServices.RuntimeHelpers" &&
                    call.Name is "IsReferenceOrContainsReferences" or "get_OffsetToStringData";
        if (call.GetElementMethod() is not MethodDefinition) return false;
        return call.DeclaringType.FullName switch
        {
            "Arena" => call.Name is "Alloc" or "TryExtend" or "CheckLive" or "get_DebugChecks",
            "Str" => call.Name is "AllocStringObject" or "MakeString",
            "StrBounds" => call.Name is "AppendCapacity" or "EditCapacity" or "EditLength" or "HasRoom" or
                "InitialCapacity" or "ObjectSize" or "ValidRange",
            "Fmt" => call.Name is "Bool" or "Format" or "Int" or "Long" or "UInt" or "WritesLong",
            "HeldRoom" => call.Name == "Free",
            "System.MemoryExtensions" => call.Name is "AsSpan" or "IndexOf",
            "Out" => call.Name == "Line",
            _ => false
        };
    }

    static Value? BuilderCall(MethodReference call, Value[] args, Lazy<HashSet<string>> contracts, Value fresh)
    {
        if (call.DeclaringType.Scope.Name != "BflatLib" ||
            call.DeclaringType.FullName is not ("StrBuilder" or StrHandler or "Str" or "Hex" or "System.Console") ||
            !BuilderEntry(call)) return null;
        // Cecil spells the generic parameter T in the definition and
        // !!0 in the application's reference to that same overload.
        string signature = call is GenericInstanceMethod generic ?
            generic.ElementMethod.FullName.Replace("!!0", "T") : call.FullName;
        if (!contracts.Value.Contains(signature)) return null;
        if (call.FullName == PrintSpan || call.DeclaringType.FullName == "Hex") return default(Value);
        if (call.FullName == CreateText)
            return args[0].Receiver == R.WorkArena ? fresh with { Receiver = R.StrBuilder } : null;
        if (call.FullName == BuildText)
            return args[0].Receiver == R.WorkArena && args[1].Is(R.FormatHandler) ? fresh.Read() : null;
        if (!call.HasThis) return null;
        if (args[0].Is(R.StrBuilder))
        {
            if (call.FullName == AppendHandler && !args[1].Is(R.AppendHandler) ||
                call.FullName == CopyText && args[1].Receiver != R.WorkArena) return null;
            return call.FullName is TextSpan or CopyText ? fresh.Read() : default(Value);
        }
        if (call.DeclaringType.FullName == StrHandler &&
            (args[0].Is(R.FormatHandler) || args[0].Is(R.AppendHandler)) &&
            (IsHandlerAppend(call) || call.Name == "AppendFormatted" &&
                (Takes(call, "Hex") || Takes(call, "Hex", "System.Int32")))) return default(Value);
        return null;
    }
}
