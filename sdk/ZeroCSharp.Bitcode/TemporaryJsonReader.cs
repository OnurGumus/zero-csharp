using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    const string ReaderOptions = "System.Text.Json.JsonReaderOptions";
    const string ReaderCtor = $"System.Void {JsonReader}::.ctor({ReadBytes},{ReaderOptions})";
    const string TokenType = $"System.Text.Json.JsonTokenType {JsonReader}::get_TokenType()";

    static bool ReaderOperation(MethodReference m) => m.FullName is
        TokenType or $"System.Boolean {JsonReader}::Read()" or $"System.Void {JsonReader}::Skip()" or
        $"System.Boolean {JsonReader}::ValueTextEquals(System.String)" or
        $"System.String {JsonReader}::GetString()" or $"System.Int32 {JsonReader}::GetInt32()";

    // Only a fresh reader over bytes, with the default options, can use
    // these summaries. Its path provider is null and it never sees a
    // caller-owned destination or an external out parameter.
    static void VerifyJsonReader(ModuleDefinition module, List<string> signatures)
    {
        var reader = module.GetType(JsonReader);
        if (!reader.IsValueType || reader.IsExplicitLayout || !reader.CustomAttributes.Any(
            a => a.AttributeType.FullName == "System.Runtime.CompilerServices.IsByRefLikeAttribute"))
            throw new ToolFailure("temporary-contracts", "Cannot verify Utf8JsonReader layout.");
        var seen = new HashSet<MethodDefinition>();
        foreach (var entry in reader.Methods.Where(m => m.IsPublic && m.HasThis &&
            (m.FullName == ReaderCtor || ReaderOperation(m))))
        {
            Visit(entry);
            signatures.Add(entry.FullName);
        }

        void Visit(MethodDefinition method)
        {
            if (!seen.Add(method)) return;
            if (!method.HasBody || method.Body.HasExceptionHandlers)
                throw new ToolFailure("temporary-contracts", $"Cannot inspect {method.FullName}.");
            foreach (var op in method.Body.Instructions)
            {
                bool allowed = op.OpCode.Code switch
                {
                    Code.Ldsflda => op.Operand is FieldDefinition { IsInitOnly: true, RVA: > 0,
                        DeclaringType.Name: "<PrivateImplementationDetails>" },
                    Code.Stsfld or Code.Ldsfld or Code.Calli or Code.Ldftn or Code.Ldvirtftn or
                        Code.Stobj or Code.Cpobj or Code.Cpblk or Code.Initblk or Code.Initobj => false,
                    Code.Ldfld => op.Operand is FieldDefinition
                        { DeclaringType.FullName: JsonReader or ReaderOptions },
                    Code.Ldflda => op.Operand is FieldDefinition
                        { DeclaringType.FullName: JsonReader, Name: "_buffer" or "_options" },
                    // The exception owns its message and location. Inspect
                    // the constructor too, since it sees temporary text.
                    Code.Stfld when method.DeclaringType.FullName == JsonError =>
                        method.IsConstructor && op.Operand is FieldDefinition location &&
                        location.DeclaringType == method.DeclaringType && location.IsInitOnly,
                    Code.Stfld => op.Operand is FieldDefinition field && field.DeclaringType == reader &&
                        (field.Name == "_path" ? method.FullName == ReaderCtor &&
                            op.Previous.OpCode.Code == Code.Ldnull :
                            method.FullName == ReaderCtor || CollectionScalar(field.FieldType) ||
                            field.FieldType.FullName == "System.Text.Json.JsonTokenType" || field.Name == "_deepKinds"),
                    // The unescaper writes its error to a local string. All
                    // reference arrays in this graph are new string arrays.
                    Code.Stind_Ref => method.Name is "TryUnescape" or "TryUnescapeUtf8",
                    Code.Newarr => op.Operand is TypeReference
                        { MetadataType: MetadataType.Byte or MetadataType.Char or MetadataType.String },
                    _ => true
                };
                if (!allowed)
                    throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {method.FullName} at {op}");
                if (op.Operand is not MethodReference call) continue;
                if (call is MethodDefinition callee && callee.DeclaringType.FullName is
                    JsonReader or ReaderOptions or "System.Text.Json.JsonHelpers" or JsonError)
                    Visit(callee);
                else if (!ReaderLeaf(call))
                    throw new ToolFailure("temporary-contracts", $"Cannot check {method.FullName} through {call.FullName}.");
            }
        }
    }

    static bool ReaderLeaf(MethodReference m)
    {
        if (FromCore(m.DeclaringType))
            return m.DeclaringType.FullName switch
            {
                ReadBytes or CharSpanName or WriteBytes or "System.Span`1<System.Char>" =>
                    m.Name is ".ctor" or "get_Item" or "get_Length" or "Slice" or "CopyTo" or "op_Implicit",
                "System.String" => m.Name is "Concat" or ".ctor" or "op_Implicit",
                "System.Char" => m.Name is "ToString" or "IsHighSurrogate" or "IsLowSurrogate" or
                    "IsSurrogate" or "ConvertToUtf32",
                "System.Int32" => m.Name is "ToString" or "TryParse",
                "System.Int64" => m.Name == "ToString",
                "System.Text.Encoding" => m.Name is "get_UTF8" or "GetString",
                "System.Globalization.NumberFormatInfo" => m.Name == "get_InvariantInfo",
                OptionalLong or "System.Exception" or "System.InvalidOperationException" or "System.FormatException" => m.Name == ".ctor",
                "System.MemoryExtensions" => m.Name is "SequenceEqual" or "StartsWith" or "IndexOf",
                _ => false
            };
        if (m.GetElementMethod() is not MethodDefinition) return false;
        return m.DeclaringType.FullName switch
        {
            "System.MemoryExtensions" => m.Name is "AsSpan" or "SequenceEqual" or "StartsWith" or "IndexOf",
            "System.Text.Json.IJsonPath" => m.Name == "Path", // unreachable on a fresh reader
            _ => false
        };
    }

    static bool ByteSpanConversion(MethodReference call) =>
        !call.HasThis && FromCore(call.DeclaringType) &&
        call.FullName == $"System.ReadOnlySpan`1<!0> {ReadBytes}::op_Implicit(!0[])";

    // Roslyn initializes a local through its address. Consume the whole
    // sequence so no branch can replace the destination or the options.
    static Op? ReaderInitialization(Op address, HashSet<Op> region, HashSet<Op> targets,
        Lazy<HashSet<string>>? contracts)
    {
        if (contracts == null || !region.Contains(address) || address.Operand is not VariableDefinition
            { VariableType: { FullName: JsonReader, Scope.Name: "BflatLib" } }) return null;
        var bytes = address.Next;
        if (bytes?.OpCode.Code is not (Code.Ldarg or Code.Ldarg_S or >= Code.Ldarg_0 and <= Code.Ldarg_3 or
            Code.Ldloc or Code.Ldloc_S or >= Code.Ldloc_0 and <= Code.Ldloc_3)) return null;
        // A lambda can load the byte array from its capture object.
        var conversion = bytes.Next is { OpCode.Code: Code.Ldfld,
            Operand: FieldDefinition { FieldType.FullName: "System.Byte[]" } } field ? field.Next : bytes.Next;
        if (conversion is not { OpCode.Code: Code.Call, Operand: MethodReference span } ||
            !ByteSpanConversion(span) || conversion.Next is not { OpCode.Code: Code.Ldloca or Code.Ldloca_S,
                Operand: VariableDefinition { VariableType.FullName: ReaderOptions } } options ||
            !DefaultJsonOptions(options, region, targets)) return null;
        var load = options.Next.Next;
        if (load?.OpCode.Code is not (Code.Ldloc or Code.Ldloc_S or >= Code.Ldloc_0 and <= Code.Ldloc_3) ||
            Local(load) != Local(options) || load.Next is not { OpCode.Code: Code.Call, Operand: MethodReference
                { HasThis: true, DeclaringType.Scope.Name: "BflatLib", FullName: ReaderCtor } } ctor) return null;
        for (var i = bytes; i != ctor.Next; i = i.Next)
            if (!region.Contains(i) || targets.Contains(i)) return null;
        return contracts.Value.Contains(ReaderCtor) ? ctor : null;
    }
}
