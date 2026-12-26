using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    const string Writer = "System.Text.Json.Utf8JsonWriter";
    const string WriterOptions = "System.Text.Json.JsonWriterOptions";
    const string ByteBuffer = "System.Buffers.ArrayBufferWriter`1<System.Byte>";
    const string BufferInterface = "System.Buffers.IBufferWriter`1<System.Byte>";
    const string WriterCtor = $"System.Void {Writer}::.ctor({BufferInterface},{WriterOptions})";
    const string WriterDispose = $"System.Void {Writer}::Dispose()";
    const string WriterFlush = $"System.Void {Writer}::Flush()";

    // Only export methods for the buffer constructor. In particular,
    // Reset could redirect a later Flush to an arbitrary implementation.
    static bool WriterOperation(MethodReference m)
    {
        if (!m.HasThis || m.ReturnType.MetadataType != MetadataType.Void) return false;
        return m.Name switch
        {
            "WriteStartObject" or "WriteStartArray" => Takes(m) || Takes(m, "System.String"),
            "WriteEndObject" or "WriteEndArray" or "WriteNullValue" => Takes(m),
            "WritePropertyName" or "WriteNull" or "WriteStringValue" => Takes(m, "System.String"),
            "WriteString" => m.Parameters is [{ ParameterType.MetadataType: MetadataType.String }, var value] &&
                value.ParameterType.FullName is "System.String" or "System.DateTime" or "System.DateTimeOffset" or "System.Guid",
            "WriteNumber" => Takes(m, "System.String", "System.Int32") || Takes(m, "System.String", "System.Double"),
            "WriteNumberValue" => Takes(m, "System.Int32") || Takes(m, "System.Double"),
            "WriteBoolean" => Takes(m, "System.String", "System.Boolean"),
            "WriteBooleanValue" => Takes(m, "System.Boolean"),
            _ => false
        };
    }

    static void VerifyWriter(ModuleDefinition module, Action<MethodDefinition, Value[]> verify)
    {
        var type = module.GetType(Writer);
        VerifyDisposable(type, WriterDispose);
        var seen = new HashSet<MethodDefinition>();
        foreach (var helper in type.Methods.Where(WriterHelper))
            CheckWriterStores(helper, seen);
        verify(module.GetType(Encoder).Methods.Single(m => m.FullName == Relaxed && m.IsStatic), []);
        foreach (var m in module.GetType(WriterOptions).Methods.Where(m =>
                     m.HasThis && m.FullName is SetEncoder or NewLine or Indented))
            verify(m, [new Value(TemporaryOrigin.Alias, "options"), default]);
        Value writer = new(TemporaryOrigin.Allocation, "writer", TemporaryReceiver.JsonWriter);
        Value output = new(TemporaryOrigin.Allocation, "output", TemporaryReceiver.ByteBuffer);
        verify(type.Methods.Single(m => m.FullName == WriterCtor && m.IsConstructor), [writer, output, default]);
        verify(type.Methods.Single(m => m.FullName == WriterFlush && m.HasThis), [writer]);
        verify(type.Methods.Single(m => m.FullName == WriterDispose), [writer]);
        foreach (var m in type.Methods.Where(m => m.IsPublic && WriterOperation(m)))
            verify(m, [writer, .. m.Parameters.Select(p => p.ParameterType.MetadataType == MetadataType.String
                ? new Value(TemporaryOrigin.Alias, p.Name) : default)]);
    }

    const string Encoder = "System.Text.Encodings.Web.JavaScriptEncoder";
    const string Relaxed = $"{Encoder} {Encoder}::get_UnsafeRelaxedJsonEscaping()";
    const string SetEncoder = $"System.Void {WriterOptions}::set_Encoder({Encoder})";
    const string Indented = $"System.Void {WriterOptions}::set_Indented(System.Boolean)";
    const string NewLine = $"System.Void {WriterOptions}::set_NewLine(System.String)";

    // Consume the address, literal (or built-in encoder) and setter as
    // one operation. A branch into this sequence could substitute a value.
    static Op? WriterSetting(Op address, HashSet<Op> region, HashSet<Op> targets,
        Lazy<HashSet<string>> contracts)
    {
        if (address.Operand is not VariableDefinition
                { VariableType.FullName: WriterOptions, VariableType.Scope.Name: "BflatLib" } ||
            address.Next is not { Next: { OpCode.Code: Code.Call,
                Operand: MethodReference { HasThis: true, DeclaringType.Scope.Name: "BflatLib" } setter } call } value ||
            !region.Contains(address) || !region.Contains(call) || targets.Contains(value) || targets.Contains(call))
            return null;
        bool known = setter.FullName switch
        {
            Indented => value.OpCode.Code is Code.Ldc_I4_0 or Code.Ldc_I4_1,
            NewLine => value.OpCode.Code == Code.Ldstr,
            SetEncoder => value.OpCode.Code == Code.Call &&
                value.Operand is MethodReference { HasThis: false, FullName: Relaxed, DeclaringType.Scope.Name: "BflatLib" } &&
                contracts.Value.Contains(Relaxed),
            _ => false
        };
        return known && contracts.Value.Contains(setter.FullName) ? call : null;
    }

    // A custom encoder could run user code. Require a zero-initialized
    // local whose only writes set known options inside this scope. F#
    // can simply load an untouched local for the default argument.
    static bool LocalJsonOptions(string type, MethodDefinition method, Op create, HashSet<Op> region,
        HashSet<Op> targets, Lazy<HashSet<string>> contracts)
    {
        static bool Load(Op op) => op.OpCode.Code is Code.Ldloc or Code.Ldloc_S or >= Code.Ldloc_0 and <= Code.Ldloc_3;
        var load = create.Previous;
        int slot = Local(load);
        return slot >= 0 && method.Body.InitLocals && region.Contains(load) && !targets.Contains(create) && Load(load) &&
            method.Body.Variables[slot].VariableType is { Scope.Name: "BflatLib" } options && options.FullName == type &&
            method.Body.Instructions.All(i => Local(i) != slot || Load(i) ||
                (i.OpCode.Code is Code.Ldloca or Code.Ldloca_S &&
                 (DefaultJsonOptions(i, region, targets) ||
                  type == WriterOptions && WriterSetting(i, region, targets, contracts) != null)));
    }

    static Value? WriterConstructor(MethodDefinition method, Op op, MethodReference ctor, Value[] init,
        HashSet<Op> region, HashSet<Op> targets, Lazy<HashSet<string>> contracts)
    {
        if (ctor.DeclaringType is { FullName: ByteBuffer, Scope.Name: "System.Private.CoreLib" } &&
            (Takes(ctor) || Takes(ctor, "System.Int32")))
            return init[0] with { Receiver = TemporaryReceiver.ByteBuffer };
        if (ctor.DeclaringType.Scope.Name != "BflatLib" || ctor.FullName != WriterCtor) return null;
        if (!init[1].Is(TemporaryReceiver.ByteBuffer) || !LocalJsonOptions(WriterOptions, method, op, region, targets, contracts) ||
            !contracts.Value.Contains(WriterCtor)) return null;
        return init[0] with { Receiver = TemporaryReceiver.JsonWriter };
    }

    static Value? WriterCall(MethodReference call, Value[] inputs, Lazy<HashSet<string>> contracts)
    {
        if (!call.HasThis) return null;
        var receiver = inputs[0];
        var type = call.DeclaringType;
        if (type is { FullName: ByteBuffer, Scope.Name: "System.Private.CoreLib" } &&
            receiver.Is(TemporaryReceiver.ByteBuffer))
        {
            if (call.FullName == $"System.ReadOnlySpan`1<!0> {ByteBuffer}::get_WrittenSpan()") return receiver.Read();
            if (call.FullName == $"System.Int32 {ByteBuffer}::get_WrittenCount()") return default(Value);
        }
        if (receiver.Receiver == TemporaryReceiver.Constant && FromCore(type) &&
            call.FullName is $"System.String System.Text.Encoding::GetString({ReadBytes})" or
                "System.String System.Text.Encoding::GetString(System.Byte[])")
            return new Value(TemporaryOrigin.Alias, "Encoding.UTF8.GetString");
        if (!receiver.Is(TemporaryReceiver.JsonWriter)) return null;
        if (FromCore(type) && call.FullName == "System.Void System.IDisposable::Dispose()")
            return contracts.Value.Contains(WriterDispose) ? default(Value) : null;
        if (type is { FullName: Writer, Scope.Name: "BflatLib" } && contracts.Value.Contains(call.FullName) &&
            (call.FullName is WriterDispose or WriterFlush || WriterOperation(call))) return default(Value);
        return null;
    }

    // Reviewed leaves for the package pass. The writer owns its scratch
    // arrays. Formatting and escaping copy into them synchronously. The
    // only output allowed here is a local ArrayBufferWriter<byte>.
    static Value? WriterLeaf(MethodReference call, Value[] inputs)
    {
        if (call is MethodDefinition helper && WriterHelper(helper) &&
            (!call.HasThis || inputs[0].Is(TemporaryReceiver.JsonWriter)))
            return default(Value);
        if (FromCore(call.DeclaringType) && call.FullName == "System.Boolean System.Double::IsFinite(System.Double)")
            return default(Value);
        if (call.HasThis && inputs[0].Is(TemporaryReceiver.ByteBuffer) && FromCore(call.DeclaringType))
        {
            if (call.FullName == $"System.Span`1<!0> {BufferInterface}::GetSpan(System.Int32)") return inputs[0].Read();
            if (call.FullName == $"System.Void {BufferInterface}::Advance(System.Int32)") return default(Value);
        }
        return null;
    }

    static bool WriterHelper(MethodDefinition method) =>
        method.IsStatic ? method.FullName == $"System.Void {Writer}::CheckFinite(System.Boolean)" :
        method.FullName is
            $"System.Void {Writer}::WriteByte(System.Byte)" or
            $"System.Void {Writer}::WriteIndent(System.Int32)" or
            $"System.Void {Writer}::Push(System.Boolean)" or
            $"System.Void {Writer}::WriteEnd(System.Byte,System.Boolean)" or
            $"System.Void {Writer}::CheckDepth()" or
            $"System.Void {Writer}::WriteQuoted({CharSpanName})" or
            $"System.Void {Writer}::WriteBytes({ReadBytes})" or
            $"System.Void {Writer}::WriteFormatted(System.Int32)" or
            $"System.Void {Writer}::WriteFormatted(System.Double)" or
            $"System.Void {Writer}::WriteStringValue(System.DateTime)" or
            $"System.Void {Writer}::WriteStringValue(System.DateTimeOffset)" or
            $"System.Void {Writer}::WriteStringValue(System.Guid)";

    // The flow pass treats these helpers as leaves because formatting
    // uses stack buffers. Check the entire helper graph at package time.
    static void CheckWriterStores(MethodDefinition method, HashSet<MethodDefinition> seen)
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
                    Code.Stobj or Code.Cpobj or Code.Cpblk or Code.Initblk or Code.Stind_Ref => false,
                Code.Initobj => op.Previous.OpCode.Code is Code.Ldloca or Code.Ldloca_S,
                Code.Stfld => op.Operand is FieldDefinition field && field.DeclaringType == method.DeclaringType &&
                    (field.FieldType.FullName is "System.Int32" or "System.Boolean" or "System.UInt64" or
                        "System.Text.Json.JsonTokenType" ||
                     field.FieldType.FullName == "System.Byte[]" && field.Name is "_buffer" or "_deepKinds"),
                _ => true
            };
            if (!allowed)
                throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {method.FullName} at {op}");
            if (op.Operand is not MethodReference call) continue;
            if (call is MethodDefinition callee && callee.DeclaringType == method.DeclaringType)
                CheckWriterStores(callee, seen);
            else if (!WriterFormattingCall(call))
                throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {method.FullName} at {op}");
        }
    }

    static bool WriterFormattingCall(MethodReference call)
    {
        if (FromCore(call.DeclaringType))
            return call.DeclaringType.FullName switch
            {
                ReadBytes or CharSpanName or WriteBytes or "System.Span`1<System.Char>" =>
                    call.Name is ".ctor" or "get_Item" or "get_Length" or "Slice" or "CopyTo" or "Fill" or "op_Implicit",
                "System.String" => call.Name is "Concat" or "op_Implicit",
                "System.Char" => call.Name is "IsHighSurrogate" or "IsLowSurrogate" or "IsSurrogate" or "ConvertToUtf32",
                "System.Int32" => call.Name is "ToString" or "TryFormat",
                "System.Guid" or "System.DateTime" or "System.DateTimeOffset" or "System.Double" => call.Name == "TryFormat",
                "System.Globalization.CultureInfo" => call.Name == "get_InvariantCulture",
                "System.Globalization.NumberFormatInfo" => call.Name == "get_InvariantInfo",
                "System.InvalidOperationException" or "System.ObjectDisposedException" or "System.ArgumentException" =>
                    call.Name == ".ctor",
                _ => false
            };
        return call.GetElementMethod() is MethodDefinition && call.DeclaringType.FullName switch
        {
            "System.MemoryExtensions" => call.Name == "AsSpan",
            "System.Text.Json.JsonHelpers" => call.Name is "TokenName" or "HexDigit",
            Encoder => call.Name is "MustEscape" or "get_Relaxed",
            _ => false
        };
    }
}
