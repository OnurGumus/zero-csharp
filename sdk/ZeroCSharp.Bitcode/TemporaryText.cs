using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    const string CharSpanName = "System.ReadOnlySpan`1<System.Char>";

    // Roslyn lowers Trim(' ', '\t') to a span over constant field data.
    // Recognize only this ldtoken / CreateSpan<char> pair.
    static bool IsCharData(Mono.Cecil.Cil.Instruction token) =>
        token.Operand is FieldDefinition { IsStatic: true, IsInitOnly: true, RVA: > 0 } &&
        token.Next is { OpCode.Code: Code.Call, Operand: GenericInstanceMethod
            { HasThis: false, DeclaringType.Scope.Name: "System.Private.CoreLib" or "System.Runtime",
              DeclaringType.FullName: "System.Runtime.CompilerServices.RuntimeHelpers", Name: "CreateSpan",
              GenericArguments: [{ MetadataType: MetadataType.Char }],
              Parameters: [{ ParameterType.FullName: "System.RuntimeFieldHandle" }] } };

    static bool IsTextOutputOrCharData(MethodReference call, Mono.Cecil.Cil.Instruction? previous) =>
        IsConsoleWrite(call) || IsOutputAppend(call) ||
        (previous?.OpCode.Code == Code.Ldtoken && IsCharData(previous));

    static bool IsStringView(MethodReference call) =>
        call is { HasThis: false, DeclaringType.Scope.Name: "BflatLib",
            DeclaringType.FullName: "System.MemoryExtensions", Name: "AsSpan",
            Parameters: [{ ParameterType.MetadataType: MetadataType.String }], ReturnType.FullName: CharSpanName };

    // These zerocore overloads only read their inputs. Match signatures so
    // adding a new overload doesn't silently grant it the same contract.
    static bool IsTextTransform(MethodReference call)
    {
        if (!call.HasThis || call is GenericInstanceMethod) return false;
        var args = call.Parameters.Select(p => p.ParameterType.FullName).ToArray();
        if (call.Name == "Split")
            return call.ReturnType.FullName == "System.String[]" &&
                (args is ["System.Char[]"] or ["System.Char[]", "System.Int32"] ||
                 args is ["System.Char" or "System.String" or "System.Char[]" or "System.String[]", ..] &&
                 args is [_, "System.StringSplitOptions"] or [_, "System.Int32", "System.StringSplitOptions"]);
        if (call.ReturnType.MetadataType != MetadataType.String) return false;
        return call.Name switch
        {
            "Trim" or "TrimStart" or "TrimEnd" => args is [] or ["System.Char" or "System.Char[]" or CharSpanName],
            "ToUpper" or "ToLower" or "ToUpperInvariant" or "ToLowerInvariant" => args.Length == 0,
            "Substring" => args is ["System.Int32"] or ["System.Int32", "System.Int32"],
            "Replace" => args is ["System.Char", "System.Char"] or ["System.String", "System.String"] or
                ["System.String", "System.String", "System.StringComparison"],
            _ => false
        };
    }

    // Ordinal comparisons that read two strings and return a bool.
    static bool IsTextComparison(MethodReference call) =>
        !call.HasThis && call.ReturnType.MetadataType == MetadataType.Boolean &&
        call.Parameters.All(p => p.ParameterType.MetadataType == MetadataType.String) &&
        (call.Name is "op_Equality" or "op_Inequality" or "Equals" && call.Parameters.Count == 2 ||
         call.Name is "IsNullOrEmpty" or "IsNullOrWhiteSpace" && call.Parameters.Count == 1);

    // Both newobj instructions construct reference-free values. Decimal
    // literals use the integral constructors or the five-part constructor.
    static bool IsTextValueConstructor(MethodReference ctor)
    {
        if (!ctor.HasThis || ctor.Name != ".ctor") return false;
        if (IsOutputHandler(ctor.DeclaringType))
            return ctor.Parameters is [{ ParameterType.MetadataType: MetadataType.Int32 },
                { ParameterType.MetadataType: MetadataType.Int32 }];
        return IsDecimal(ctor.DeclaringType) && ctor.Parameters is
            [{ ParameterType.MetadataType: MetadataType.Int32 or MetadataType.UInt32 or
                MetadataType.Int64 or MetadataType.UInt64 }] or
            [{ ParameterType.MetadataType: MetadataType.Int32 }, { ParameterType.MetadataType: MetadataType.Int32 },
             { ParameterType.MetadataType: MetadataType.Int32 }, { ParameterType.MetadataType: MetadataType.Boolean },
             { ParameterType.MetadataType: MetadataType.Byte }];
    }

    static bool IsDecimal(TypeReference type) => type is
        { FullName: "System.Decimal", Scope.Name: "System.Private.CoreLib" or "System.Runtime" };

    static bool IsOutputHandler(TypeReference type) => type is
        { FullName: "Out/InterpolatedHandler", Scope.Name: "BflatLib" };

    // Out's handler is empty and writes each part immediately. Generic
    // formatting calls TryFormat and possibly ToString, so never admit an
    // arbitrary ISpanFormattable implementation or an open type parameter.
    static bool IsOutputAppend(MethodReference call)
    {
        if (!IsOutputHandler(call.DeclaringType) || !call.HasThis ||
            call.ReturnType.MetadataType != MetadataType.Void) return false;
        var args = call.Parameters;
        if (call.Name == "AppendLiteral")
            return args is [{ ParameterType.MetadataType: MetadataType.String }];
        if (call.Name != "AppendFormatted") return false;
        if (call is GenericInstanceMethod generic)
            return generic.GenericArguments is [var value] &&
                (value.MetadataType is >= MetadataType.SByte and <= MetadataType.Double || IsDecimal(value)) &&
                args is [{ ParameterType.MetadataType: MetadataType.MVar }] or
                    [{ ParameterType.MetadataType: MetadataType.MVar },
                     { ParameterType.MetadataType: MetadataType.Int32 or MetadataType.String }] or
                    [{ ParameterType.MetadataType: MetadataType.MVar },
                     { ParameterType.MetadataType: MetadataType.Int32 }, { ParameterType.MetadataType: MetadataType.String }];
        return args is
            [{ ParameterType.FullName: CharSpanName }, { ParameterType.MetadataType: MetadataType.Int32 },
             { ParameterType.MetadataType: MetadataType.String }] or
            [{ ParameterType.MetadataType: >= MetadataType.SByte and <= MetadataType.UInt64 }] or
            [{ ParameterType.MetadataType: >= MetadataType.Boolean and <= MetadataType.UInt64 },
             { ParameterType.MetadataType: MetadataType.Int32 }];
    }

    // Native Console copies bytes into Out's buffer synchronously. The object
    // and composite format overloads can instead call arbitrary user code.
    static bool IsConsoleWrite(MethodReference call) =>
        call.DeclaringType.FullName == "System.Console" &&
        call.DeclaringType.Scope is AssemblyNameReference { Name: "BflatLib" } &&
        !call.HasThis && call is not GenericInstanceMethod && call.ReturnType.MetadataType == MetadataType.Void &&
        call.Name is "Write" or "WriteLine" &&
        (call.Name == "WriteLine" && call.Parameters.Count == 0 ||
         call.Parameters is [{ ParameterType: ByReferenceType byRef }] && IsOutputHandler(byRef.ElementType) ||
         call.Parameters is [{ ParameterType: var value }] &&
             (value.MetadataType is MetadataType.String or MetadataType.Char or MetadataType.Boolean or
              >= MetadataType.Int32 and <= MetadataType.Double || IsDecimal(value)));
}
