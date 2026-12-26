using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    const string Property = "System.Text.Json.JsonProperty";
    const string ObjectCursor = Element + "/ObjectEnumerator";
    const string ArrayCursor = Element + "/ArrayEnumerator";
    const string ValueKind = $"System.Text.Json.JsonValueKind {Element}::get_ValueKind()";
    const string WriteElement = $"System.Void {Element}::WriteTo({Writer})";
    const string WriteRawNumber = $"System.Void {Writer}::WriteNumberValue({ReadBytes})";
    const string NormalizeNumber = $"System.Void {Element}::Normalize({ReadBytes},System.Boolean&,{ReadBytes}&,{ReadBytes}&,System.Int64&)";
    const string CompareElements = $"System.Boolean {Element}::DeepEquals({Element},{Element})";

    static bool JsonViewOperation(MethodReference call) => call.FullName is
        ValueKind or WriteElement or
        $"{ObjectCursor} {Element}::EnumerateObject()" or $"{ArrayCursor} {Element}::EnumerateArray()" or
        $"System.String {Property}::get_Name()" or $"{Element} {Property}::get_Value()" or
        $"{ObjectCursor} {ObjectCursor}::GetEnumerator()" or $"{ArrayCursor} {ArrayCursor}::GetEnumerator()" or
        $"{Property} {ObjectCursor}::get_Current()" or $"{Element} {ArrayCursor}::get_Current()" or
        $"System.Boolean {ObjectCursor}::MoveNext()" or $"System.Boolean {ArrayCursor}::MoveNext()" or
        $"System.Void {ObjectCursor}::Dispose()" or $"System.Void {ArrayCursor}::Dispose()";

    static void VerifyJsonViews(ModuleDefinition module, List<string> signatures,
        Action<MethodDefinition, Value[], TemporaryReceiver?> check)
    {
        // WriteRow also uses an internal overload outside WriterOperation.
        check(module.GetType(Writer).Methods.Single(m => m.FullName == WriteRawNumber),
            [new Value(TemporaryOrigin.Allocation, "writer", TemporaryReceiver.JsonWriter),
             new Value(TemporaryOrigin.Alias, "number bytes")], null);
        var seen = new HashSet<MethodDefinition>();
        foreach (string name in new[] { Element, Property, ObjectCursor, ArrayCursor })
        {
            var type = module.GetType(name);
            if (!type.IsValueType || type.IsExplicitLayout)
                throw new ToolFailure("temporary-contracts", $"Cannot verify layout of {name}.");
            if (name is ObjectCursor or ArrayCursor)
                VerifyDisposable(type, $"System.Void {name}::Dispose()", valueType: true);
            foreach (var m in type.Methods)
            {
                if (!m.IsPublic || !m.HasBody || m.HasGenericParameters ||
                    !(m.IsStatic ? m.FullName == CompareElements : JsonViewOperation(m))) continue;
                CheckViewStores(m, seen);
                signatures.Add(m.FullName);
            }
        }
    }

    // Follow the recursive WriteRow and equality helpers, including the
    // fallback for objects with a different property order. The document
    // row readers, local collections and UTF-8 codec are reviewed leaves.
    // A cursor can advance its index but must not replace the document.
    static void CheckViewStores(MethodDefinition m, HashSet<MethodDefinition> seen)
    {
        if (!seen.Add(m)) return;
        if (!m.HasBody) throw new ToolFailure("temporary-contracts", $"Cannot inspect {m.FullName}.");
        foreach (var op in m.Body.Instructions)
        {
            bool allowed = op.OpCode.Code switch
            {
                // SameNumber supplies four local out variables. The two
                // spans borrow the digits only for the duration of the call.
                Code.Stobj or Code.Initobj when m.FullName == NormalizeNumber =>
                    op.Operand is TypeReference { FullName: ReadBytes },
                Code.Stsfld or Code.Ldsfld or Code.Ldsflda or Code.Stobj or Code.Cpobj or
                    Code.Stind_Ref or Code.Calli => false,
                Code.Initobj => op.Previous.OpCode.Code is Code.Ldloca or Code.Ldloca_S,
                Code.Stfld => op.Operand is FieldDefinition field && field.DeclaringType == m.DeclaringType &&
                    (m.IsConstructor || field.DeclaringType.FullName is ObjectCursor or ArrayCursor &&
                     field.Name == "_current" && field.FieldType.MetadataType == MetadataType.Int32),
                _ => true
            };
            if (!allowed)
                throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {m.FullName} at {op}");
            if (op.Operand is not MethodReference call) continue;
            if (call.GetElementMethod() is MethodDefinition callee &&
                callee.DeclaringType.FullName is Element or Property or ObjectCursor or ArrayCursor)
            {
                if (callee.FullName == NormalizeNumber)
                {
                    var load = op.Previous;
                    for (int i = 0; i < 4; i++, load = load.Previous)
                        if (load.OpCode.Code is not (Code.Ldloca or Code.Ldloca_S))
                            throw new ToolFailure("temporary-contracts", $"Cannot verify local outputs in {m.FullName}.");
                }
                CheckViewStores(callee, seen);
            }
            else if (!ViewLeaf(call))
                throw new ToolFailure("temporary-contracts", $"Cannot verify {m.FullName} at {op}");
        }
    }

    static bool ViewLeaf(MethodReference call)
    {
        // The unordered comparison builds its own dictionary and queues.
        // No arbitrary buffer, collection or callback is passed in.
        if (FromCore(call.DeclaringType))
            return call.DeclaringType.FullName switch
            {
                $"System.Collections.Generic.Dictionary`2<System.String,System.Collections.Generic.Queue`1<{Element}>>"
                    => call.Name is ".ctor" or "TryGetValue" or "set_Item",
                $"System.Collections.Generic.Queue`1<{Element}>"
                    => call.Name is ".ctor" or "Enqueue" or "Dequeue" or "get_Count",
                ReadBytes => call.Name is "Slice" or "get_Length" or "get_Item" or "get_IsEmpty",
                "System.Span`1<System.Char>" => call.Name is ".ctor" or "Slice" or "get_Item" or "op_Implicit",
                "System.ArgumentNullException" or "System.ArgumentOutOfRangeException" or
                "System.InvalidOperationException" => call.Name == ".ctor",
                "System.Globalization.CultureInfo" => call.Name == "get_InvariantCulture",
                "System.Int32" => call.Name == "TryParse",
                "System.String" => call.Name is "op_Inequality" or "Concat",
                "System.MemoryExtensions" => call.Name == "SequenceEqual",
                _ => false
            };
        if (call is not MethodDefinition) return false;
        return call.DeclaringType.FullName switch
        {
            Document => call.Name is "NameReaderAt" or "Next" or "RawText" or "ReaderAt" or "RowAt" or "get_Bytes",
            JsonReader => call.Name is "GetString" or "UnescapedUtf8" or "ValueTextEquals",
            Writer => WriterOperation(call) || call.FullName == WriteRawNumber,
            "System.MemoryExtensions" => call.Name == "SequenceEqual",
            _ => false
        };
    }

    // The compiler emits a constrained interface call in a foreach
    // finally. Consume the whole sequence so the pointer cannot escape.
    static Op? JsonCursorDispose(TypeReference type, Op prefix, HashSet<Op> region,
        HashSet<Op> targets, Lazy<HashSet<string>> contracts)
    {
        var end = prefix.Next;
        return type.FullName is ObjectCursor or ArrayCursor &&
            prefix.Operand is TypeReference { Scope.Name: "BflatLib" } constraint &&
            constraint.FullName == type.FullName && region.Contains(end) && !targets.Contains(end) &&
            end.OpCode.Code == Code.Callvirt &&
            end.Operand is MethodReference { FullName: "System.Void System.IDisposable::Dispose()" } dispose &&
            FromCore(dispose.DeclaringType) && contracts.Value.Contains($"System.Void {type.FullName}::Dispose()")
            ? end : null;
    }
}
