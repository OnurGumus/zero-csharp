using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    const string Serializer = "System.Text.Json.JsonSerializer";
    const string SerializerOptions = "System.Text.Json.JsonSerializerOptions";
    const string Metadata = "System.Text.Json.Serialization.Metadata.";
    const string Info = Metadata + "JsonTypeInfo`1";
    const string State = Metadata + "JsonReadState";
    const string SerializeText = $"System.String {Serializer}::Serialize(T,{Info}<T>)";
    const string DeserializeText = $"T {Serializer}::Deserialize(System.String,{Info}<T>)";
    const string SerializeBuffer = $"{ByteBuffer} {Serializer}::Write(T,{Info}<T>)";
    const string DeserializeChars = $"T {Serializer}::Deserialize({CharSpanName},{Info}<T>)";
    const string DeserializeBytes = $"T {Serializer}::Deserialize({ReadBytes},{Info}<T>)";

    // The generic wrappers have no field reads or stores except for the
    // new reader's path. Check every instruction, including the writer's
    // finally. The two virtual calls into user code are checked at each
    // use, where we know the concrete JsonTypeInfo<T>.
    static void VerifySerializer(ModuleDefinition module, List<string> signatures)
    {
        var serializer = module.GetType(Serializer);
        foreach (string entry in new[] { SerializeText, SerializeBuffer, DeserializeText, DeserializeChars, DeserializeBytes })
        {
            var method = serializer.Methods.Single(m => m.FullName == entry && m.IsStatic && m.GenericParameters.Count == 1);
            if (!method.HasBody || method.Body.ExceptionHandlers.Any(h => h.HandlerType != ExceptionHandlerType.Finally))
                throw new ToolFailure("temporary-contracts", $"Cannot check {entry}");
            foreach (var op in method.Body.Instructions)
            {
                bool allowed = op.OpCode.Code switch
                {
                    Code.Nop or Code.Ldarg_0 or Code.Ldarg_1 or Code.Ldstr or Code.Pop or
                    Code.Stloc_0 or Code.Stloc_1 or Code.Ldloc_0 or Code.Ldloc_1 or
                    Code.Brtrue_S or Code.Brtrue or Code.Brfalse_S or Code.Brfalse or
                    Code.Leave or Code.Leave_S or Code.Endfinally or Code.Ret => true,
                    Code.Throw => op.Previous is { OpCode.Code: Code.Newobj, Operand: MethodReference error } &&
                        LibraryException(error),
                    Code.Newarr => op.Operand is TypeReference { MetadataType: MetadataType.Byte },
                    Code.Ldloca or Code.Ldloca_S => entry == DeserializeBytes &&
                        op.Operand is VariableDefinition { VariableType: TypeDefinition { FullName: JsonReader } },
                    Code.Stfld => entry == DeserializeBytes && op.Operand is FieldDefinition
                        { DeclaringType.FullName: JsonReader, Name: "_path", FieldType.FullName: "System.Text.Json.IJsonPath" },
                    Code.Call or Code.Callvirt or Code.Newobj => SerializerLeaf(module, entry, (MethodReference)op.Operand),
                    _ => false
                };
                if (!allowed)
                    throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {entry} at {op}");
            }
            signatures.Add(entry);
        }
    }

    static bool SerializerLeaf(ModuleDefinition module, string entry, MethodReference m)
    {
        if (FromCore(m.DeclaringType))
            return m.FullName is
                "System.Void System.ArgumentNullException::.ctor(System.String)" or
                "System.Text.Encoding System.Text.Encoding::get_UTF8()" or
                $"System.Int32 System.Text.Encoding::GetByteCount({CharSpanName})" or
                $"System.Int32 System.Text.Encoding::GetBytes({CharSpanName},System.Span`1<System.Byte>)" or
                $"System.String System.Text.Encoding::GetString({ReadBytes})" or
                "System.Span`1<!0> System.Span`1<System.Byte>::op_Implicit(!0[])" or
                $"System.Void {ReadBytes}::.ctor(!0[])" or
                $"System.Void {ByteBuffer}::.ctor()" or
                $"System.ReadOnlySpan`1<!0> {ByteBuffer}::get_WrittenSpan()" or
                "System.Void System.IDisposable::Dispose()";
        if (m.DeclaringType.Scope != module) return false;
        if (m is GenericInstanceMethod generic)
            return generic.ElementMethod is MethodDefinition && (entry, generic.ElementMethod.FullName) is
                (SerializeText, SerializeBuffer) or (DeserializeText, DeserializeChars) or (DeserializeChars, DeserializeBytes);
        if (m.FullName == $"System.Void {Info}<T>::Write({Writer},T)") return entry == SerializeBuffer;
        if (m.FullName == $"T {Info}<T>::Read({JsonReader}&,{State})") return entry == DeserializeBytes;
        return m.FullName is
            $"{CharSpanName} System.MemoryExtensions::AsSpan(System.String)" or
            $"{SerializerOptions} {Metadata}JsonTypeInfo::get_Options()" or
            $"{WriterOptions} {SerializerOptions}::get_WriterOptions()" or
            $"System.Text.Json.JsonReaderOptions {SerializerOptions}::get_ReaderOptions()" or
            WriterCtor or
            $"System.Void {JsonReader}::.ctor({ReadBytes},System.Text.Json.JsonReaderOptions)" or
            $"System.Boolean {JsonReader}::Read()" or $"System.Void {State}::.ctor({SerializerOptions})";
    }

    // A nonvirtual field accessor has no user callback. Analyze the
    // actual load/store so a string inherits the receiver's lifetime
    // and storing into an older object is still rejected.
    static FieldDefinition? AccessorField(MethodDefinition method)
    {
        if (method.IsVirtual || !method.HasThis || !(method.IsGetter || method.IsSetter) ||
            !method.HasBody || method.Body.HasExceptionHandlers || method.DeclaringType.IsExplicitLayout ||
            method.DeclaringType.IsValueType || method.HasGenericParameters)
            return null;
        var body = method.Body.Instructions.Where(i => i.OpCode.Code != Code.Nop).ToArray();
        return body switch
        {
            [{ OpCode.Code: Code.Ldarg_0 }, { OpCode.Code: Code.Ldfld, Operand: FieldDefinition f },
                { OpCode.Code: Code.Ret }] when method.IsGetter => f,
            [{ OpCode.Code: Code.Ldarg_0 }, { OpCode.Code: Code.Ldarg_1 },
                { OpCode.Code: Code.Stfld, Operand: FieldDefinition f }, { OpCode.Code: Code.Ret }]
                when method.IsSetter => f,
            _ => null
        };
    }

    static Value? SerializerCall(Op op, HashSet<Op> region, HashSet<Op> targets, int depth,
        Lazy<HashSet<string>> contracts)
    {
        if (op.Operand is not GenericInstanceMethod { HasThis: false, DeclaringType.Scope.Name: "BflatLib",
            DeclaringType.FullName: Serializer, GenericArguments: [TypeDefinition model] } call ||
            depth >= 12 || model.IsValueType || model.IsExplicitLayout ||
            model.BaseType?.FullName != "System.Object" || model.Methods.Any(m => m.Name is ".cctor" or "Finalize"))
            return null;
        bool write = call.Name == "Serialize";
        if (call.ElementMethod.FullName != (write
                ? $"System.String {Serializer}::Serialize(!!0,{Info}<!!0>)"
                : $"!!0 {Serializer}::Deserialize(System.String,{Info}<!!0>)")) return null;

        // No jump may substitute a different converter after the getter.
        // Its field type, not the property's name or an attribute, fixes
        // the dispatch target. A caller-supplied JsonTypeInfo is unknown.
        if (targets.Contains(op) || !region.Contains(op.Previous) ||
            op.Previous is not { OpCode.Code: Code.Call or Code.Callvirt,
                Operand: MethodDefinition { IsGetter: true } getter } ||
            AccessorField(getter) is not { IsInitOnly: true, FieldType: TypeDefinition { IsSealed: true } codec } ||
            codec.BaseType is not GenericInstanceType { ElementType.FullName: Info, Scope.Name: "BflatLib",
                GenericArguments: [TypeDefinition dto] } || dto != model ||
            codec.Methods.Any(m => m.HasOverrides || m.Name == ".cctor") ||
            !contracts.Value.Contains(write ? SerializeText : DeserializeText)) return null;
        var methods = codec.Methods.Where(m => m.Name == (write ? "Write" : "Read")).ToArray();
        if (methods is not [{ IsPublic: true, IsVirtual: true, IsNewSlot: false, HasBody: true } body] ||
            body.Body.HasExceptionHandlers || body.HasGenericParameters) return null;
        Value data = new(TemporaryOrigin.Alias, model.Name);
        Value writer = new(TemporaryOrigin.Allocation, "writer", TemporaryReceiver.JsonWriter);
        Value state = new(TemporaryOrigin.Allocation, "state", TemporaryReceiver.JsonState);
        Value reader = new(TemporaryOrigin.Alias, "reader", TemporaryReceiver.JsonReader);
        if (write ? !Takes(body, Writer, model.FullName) || body.ReturnType.MetadataType != MetadataType.Void :
            !Takes(body, JsonReader + "&", State) || body.ReturnType != model) return null;
        Analyze(body, body.Body.Instructions.ToArray(), write ? [default, writer, data] : [default, reader, state],
            depth + 1, -1, contracts, codec: true);
        return new Value(TemporaryOrigin.Alias, "JsonSerializer." + call.Name);
    }

    // Only the generated override has these arguments. The reader and
    // path stack belong to this Deserialize call. Push can retain a name
    // in that stack, never in an older JsonReadState.
    static Value? CodecCall(MethodReference call, Value[] args)
    {
        var type = call.DeclaringType;
        if (FromCore(type) && type.FullName is "System.Collections.Generic.EqualityComparer`1<System.Int32>"
            or "System.Collections.Generic.EqualityComparer`1<System.Boolean>")
        {
            if (call.Name == "get_Default" && !call.HasThis && !call.HasParameters)
                return new Value(TemporaryOrigin.Outside, null, TemporaryReceiver.JsonComparer);
            if (call.HasThis && call.Name == "Equals" && args[0].Receiver == TemporaryReceiver.JsonComparer &&
                Takes(call, "!0", "!0")) return default(Value);
        }
        if (!call.HasThis || type.Scope.Name != "BflatLib") return null;
        if (type is GenericInstanceType { ElementType.FullName: Info } &&
            call.Name is "get_SkipDefault" or "get_SkipNull" && !call.HasParameters) return default(Value);
        if (type.FullName == JsonReader && args[0].Receiver == TemporaryReceiver.JsonReader &&
            call.Name is "Read" or "Skip" or "get_TokenType" && !call.HasParameters) return default(Value);
        if (type.FullName != State || args[0].Receiver != TemporaryReceiver.JsonState) return null;
        if (call.FullName is $"System.Void {State}::Push(System.String)" or $"System.Void {State}::Pop()")
            return default(Value);
        if (args.Length < 2 || args[1].Receiver != TemporaryReceiver.JsonReader) return null;
        return call.FullName switch
        {
            $"System.Boolean {State}::StartObject({JsonReader}&,System.String,System.Boolean)" or
            $"System.Int32 {State}::Match({JsonReader}&,System.String[])" or
            $"System.Int32 {State}::ReadInt32({JsonReader}&,System.String)" or
            $"System.Boolean {State}::ReadBoolean({JsonReader}&,System.String)" => default(Value),
            $"System.String {State}::ReadPropertyName({JsonReader}&)" or
            $"System.String {State}::ReadString({JsonReader}&,System.String)" => args[1].Read(),
            _ => null
        };
    }
}
