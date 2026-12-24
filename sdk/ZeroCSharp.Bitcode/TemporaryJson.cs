using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    const string Document = "System.Text.Json.JsonDocument";
    const string Element = "System.Text.Json.JsonElement";
    const string Options = "System.Text.Json.JsonDocumentOptions";
    const string JsonReader = "System.Text.Json.Utf8JsonReader";
    const string JsonError = "System.Text.Json.JsonException";
    const string OptionalLong = "System.Nullable`1<System.Int64>";
    const string ErrorPath = $"System.String {JsonError}::get_Path()";
    const string ErrorLine = $"{OptionalLong} {JsonError}::get_LineNumber()";
    const string ErrorByte = $"{OptionalLong} {JsonError}::get_BytePositionInLine()";
    const string ParseText = $"{Document} {Document}::Parse(System.String,{Options})";
    const string DocumentDispose = $"System.Void {Document}::Dispose()";
    const string ElementCtor = $"System.Void {Element}::.ctor({Document},System.Int32)";
    const string WrongKind = $"System.InvalidOperationException {Element}::WrongKind(System.String,System.Text.Json.JsonTokenType)";

    static void VerifyDisposable(TypeDefinition type, string signature, bool valueType = false)
    {
        var dispose = type.Methods.Single(m => m.FullName == signature);
        if (!type.IsSealed || type.BaseType.FullName != (valueType ? "System.ValueType" : "System.Object") ||
            !type.Interfaces.Any(i => i.InterfaceType.FullName == "System.IDisposable" && FromCore(i.InterfaceType)) ||
            // Enumerators implement the boxed Current and GetEnumerator
            // explicitly. Neither may redirect the IDisposable entry.
            type.Methods.Any(m => m.HasOverrides && (!valueType ||
                m.Overrides.Any(o => o.DeclaringType.FullName == "System.IDisposable"))) ||
            !dispose.IsPublic || !dispose.IsVirtual || !dispose.IsFinal || !dispose.IsNewSlot)
            throw new ToolFailure("temporary-contracts", $"Cannot verify disposal of {type.FullName}.");
    }

    // The document is sealed. Check that using/use really invokes the
    // public body we analyze, including through IDisposable.
    static void VerifyJson(ModuleDefinition module, Action<MethodDefinition, Value[]> verify)
    {
        var document = module.GetType(Document);
        var element = module.GetType(Element);
        var dispose = document.Methods.Single(m => m.FullName == DocumentDispose);
        VerifyDisposable(document, DocumentDispose);
        if (!element.IsValueType || element.IsExplicitLayout)
            throw new ToolFailure("temporary-contracts", "Cannot verify JsonElement layout.");

        Value borrowed = new(TemporaryOrigin.Alias, "JSON input");
        // JsonException is open to subclasses. Verify nonvirtual accessors
        // only. Exception.Message can dispatch to arbitrary user code.
        var error = module.GetType(JsonError);
        foreach (var name in new[] { ErrorPath, ErrorLine, ErrorByte })
        {
            var getter = error.Methods.Single(m => m.FullName == name);
            if (!getter.HasThis || !getter.IsPublic || getter.IsVirtual)
                throw new ToolFailure("temporary-contracts", $"Cannot verify dispatch of {name}.");
            verify(getter, [borrowed]);
        }
        verify(dispose, [borrowed]);
        verify(element.Methods.Single(m => m.FullName == ElementCtor),
            [new Value(TemporaryOrigin.Allocation, "element"), borrowed, default]);
        verify(document.Methods.Single(m => m.FullName == ParseText && m.IsStatic), [borrowed, default]);
        verify(document.Methods.Single(m => m.HasThis && m.FullName == $"{Element} {Document}::get_RootElement()"), [borrowed]);
        foreach (var m in element.Methods.Where(m => m.IsPublic && m.HasThis && ElementRead(m)))
            verify(m, m.HasParameters ? [borrowed, borrowed] : [borrowed]);
    }

    static bool ElementRead(MethodReference call) => call.FullName is
        $"{Element} {Element}::GetProperty(System.String)" or
        $"{Element} {Element}::get_Item(System.Int32)" or
        $"System.String {Element}::GetString()" or $"System.String {Element}::GetRawText()" or
        $"System.Int32 {Element}::GetInt32()" or $"System.Boolean {Element}::GetBoolean()" or
        $"System.Int32 {Element}::GetArrayLength()" or $"System.Int32 {Element}::GetPropertyCount()";

    // Reviewed library leaves. The memory parser copies the text and
    // builds rows in the new document. The span lookup reads the key
    // synchronously. Row and reader helpers only borrow the document.
    static Value? JsonLeaf(MethodReference call, Value fresh)
    {
        if (call is not MethodDefinition) return null;
        return call.FullName switch
        {
            $"{CharSpanName} System.MemoryExtensions::AsSpan(System.String)" or
            "System.ReadOnlyMemory`1<System.Char> System.MemoryExtensions::AsMemory(System.String)" or
            $"{Document} {Document}::Parse(System.ReadOnlyMemory`1<System.Char>,{Options})" or
            $"{Element} {Element}::GetProperty({CharSpanName})" or
            $"{Document}/Row& {Document}::RowAt(System.Int32)" or
            $"{JsonReader} {Document}::ReaderAt(System.Int32)" or
            $"{ReadBytes} {Document}::RawText(System.Int32)" or
            $"System.String {Document}::Transcode({ReadBytes})" or WrongKind => fresh.Read(),
            $"System.Int32 {Document}::Next(System.Int32)" => default(Value),
            _ => null
        };
    }

    // In the two accessors the only address taken is a local reader
    // or the integer output. Consume it and its call in one step.
    static MethodDefinition? JsonLibraryRead(Op address, HashSet<Op> region, HashSet<Op> targets)
    {
        if (address.Next is not { OpCode.Code: Code.Call, Operand: MethodDefinition call } next ||
            !region.Contains(next) || targets.Contains(next) || !call.HasThis) return null;
        // SetOptions reads these fields from its by-value argument.
        if (address.Operand is ParameterDefinition { ParameterType.FullName: WriterOptions } &&
            call.DeclaringType.FullName == WriterOptions && call.IsGetter && !call.HasParameters &&
            call.Name is "get_Encoder" or "get_MaxDepth" or "get_Indented" or "get_SkipValidation" or
                "get_NewLine" or "get_IndentCharacter" or "get_IndentSize") return call;
        return (address.Operand, call.FullName) switch
        {
            (VariableDefinition { VariableType.FullName: JsonReader }, $"System.String {JsonReader}::GetString()") => call,
            (VariableDefinition { VariableType.MetadataType: MetadataType.Int32 },
                $"System.Boolean {Element}::TryGetInt32(System.Int32&)") => call,
            _ => null
        };
    }

    // C# emits ldloca/initobj for the optional JSON options argument.
    // Accept only the pair, with no jump into the initialization.
    static bool DefaultJsonOptions(Op op, HashSet<Op> region, HashSet<Op> targets) =>
        op.Operand is VariableDefinition { VariableType: { FullName: Options or WriterOptions or ReaderOptions, Scope.Name: "BflatLib" } type } &&
        op.Next is { OpCode.Code: Code.Initobj, Operand: TypeReference { Scope.Name: "BflatLib" } init } &&
        init.FullName == type.FullName &&
        region.Contains(op.Next) && !targets.Contains(op.Next);

    static Value? JsonCall(MethodReference call, Value[] inputs, Lazy<HashSet<string>> contracts)
    {
        var type = call.DeclaringType;
        if (ByteSpanConversion(call)) return inputs[0].Read();
        if (call.HasThis && FromCore(type) && inputs[0].Receiver == TemporaryReceiver.Constant &&
            call.FullName == "System.Byte[] System.Text.Encoding::GetBytes(System.String)")
            return new Value(TemporaryOrigin.Allocation, "Encoding.UTF8.GetBytes");
        if (type.Scope.Name == "BflatLib" && !call.HasThis && call.FullName == CompareElements &&
            contracts.Value.Contains(CompareElements)) return default(Value);
        if (type.Scope.Name == "BflatLib" && call.HasThis &&
            call.FullName is ErrorPath or ErrorLine or ErrorByte && contracts.Value.Contains(call.FullName))
            return call.FullName == ErrorPath ? new Value(TemporaryOrigin.Alias, "JsonException.Path") : default(Value);
        if (type.Scope.Name == "BflatLib" && type.FullName == Document)
        {
            if (!call.HasThis && call.FullName == ParseText && contracts.Value.Contains(ParseText))
                return new Value(TemporaryOrigin.Alias, "JsonDocument.Parse", TemporaryReceiver.JsonDocument);
            if (call.HasThis && call.FullName == $"{Element} {Document}::get_RootElement()" &&
                contracts.Value.Contains(call.FullName)) return new Value(TemporaryOrigin.Alias, "JsonDocument.RootElement");
        }
        if (call.HasThis && inputs[0].Receiver == TemporaryReceiver.JsonDocument &&
            (FromCore(type) && call.FullName == "System.Void System.IDisposable::Dispose()" ||
             type.Scope.Name == "BflatLib" && call.FullName == DocumentDispose) &&
            contracts.Value.Contains(DocumentDispose)) return default(Value);
        return null;
    }

    // Read a nullable line or byte position without passing its address on.
    static bool IsPositionRead(Op address, HashSet<Op> region, HashSet<Op> targets) =>
        address.Operand is VariableDefinition
            { VariableType: { Scope.Name: "System.Private.CoreLib", FullName: OptionalLong } } &&
        address.Next is { OpCode.Code: Code.Call, Operand: MethodReference
            { HasThis: true, HasParameters: false, DeclaringType.Scope.Name: "System.Private.CoreLib",
              DeclaringType.FullName: OptionalLong } call } next &&
        region.Contains(next) && !targets.Contains(next) &&
        (call.Name == "get_HasValue" && call.ReturnType.MetadataType == MetadataType.Boolean ||
         call.Name == "get_Value" && call.ReturnType.FullName == "!0");

    // Never push a managed pointer to a JSON value. Consume the address
    // with the operation. Only a simple key, index or writer load can
    // intervene, so nothing can replace the receiver before the call.
    static Op? JsonRead(Op address, HashSet<Op> region, HashSet<Op> targets, Lazy<HashSet<string>>? contracts)
    {
        if (contracts == null || !region.Contains(address)) return null;
        var type = address.Operand switch
        {
            VariableDefinition local => local.VariableType,
            ParameterDefinition arg => arg.ParameterType,
            _ => null
        };
        if (type is not { FullName: Element or Property or ObjectCursor or ArrayCursor or JsonReader, Scope.Name: "BflatLib" })
            return null;
        var next = address.Next;
        if (!region.Contains(next) || targets.Contains(next)) return null;
        if (next.OpCode.Code == Code.Constrained)
            return JsonCursorDispose(type, next, region, targets, contracts);
        bool argument = next.OpCode.Code is Code.Ldstr or >= Code.Ldc_I4_M1 and <= Code.Ldc_I4 or
            Code.Ldarg or Code.Ldarg_S or >= Code.Ldarg_0 and <= Code.Ldarg_3 or
            Code.Ldloc or Code.Ldloc_S or >= Code.Ldloc_0 and <= Code.Ldloc_3;
        if (argument) next = next.Next;
        return region.Contains(next) && !targets.Contains(next) && next.OpCode.Code == Code.Call &&
            next.Operand is MethodReference { HasThis: true, DeclaringType.Scope.Name: "BflatLib" } call &&
            call.DeclaringType.FullName == type.FullName &&
            (ElementRead(call) || JsonViewOperation(call) || ReaderOperation(call)) &&
            call.HasParameters == argument && contracts.Value.Contains(call.FullName) ? next : null;
    }
}
