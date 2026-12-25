using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    const string CharSpanName = "System.ReadOnlySpan`1<System.Char>";

    // Roslyn lowers Trim(' ', '\t') to a span over constant field data.
    // Recognize only this ldtoken / CreateSpan<char> pair.
    static bool IsCharData(Op token) =>
        token.Operand is FieldDefinition { IsStatic: true, IsInitOnly: true, RVA: > 0 } &&
        token.Next is { OpCode.Code: Code.Call, Operand: GenericInstanceMethod
            { HasThis: false, DeclaringType.Scope.Name: "System.Private.CoreLib" or "System.Runtime",
              DeclaringType.FullName: "System.Runtime.CompilerServices.RuntimeHelpers", Name: "CreateSpan",
              GenericArguments: [{ MetadataType: MetadataType.Char }],
              Parameters: [{ ParameterType.FullName: "System.RuntimeFieldHandle" }] } };

    static bool IsTextOutputOrCharData(MethodReference call, Op? previous) =>
        IsConsoleWrite(call) || IsOutputHandler(call.DeclaringType) && IsHandlerAppend(call) ||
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

    const string Culture = "System.Globalization.CultureInfo";

    // Zerocore casing reads CultureInfo.TextInfo directly. Even when no
    // characters change, the returned string can alias a temporary input.
    static bool IsIntParse(MethodReference call) => call is
        { HasThis: false, DeclaringType.Scope: AssemblyNameReference { Name: "System.Private.CoreLib" },
            FullName: "System.Boolean System.Int32::TryParse(System.String,System.Int32&)" };

    static bool CultureCase(MethodReference call) =>
        call.HasThis && call.Name is "ToUpper" or "ToLower" &&
        call.ReturnType.MetadataType == MetadataType.String &&
        call.Parameters is [{ ParameterType: { FullName: Culture } type }] && FromCore(type);

    // Consume the address and the exact ToString call together. NumberFormatInfo
    // and DateTimeFormatInfo.GetInstance read a CultureInfo's nonvirtual
    // properties or use the matching sealed format class. Any other provider
    // could invoke user code through GetFormat, even with no temporary inputs.
    static Op? FormatText(MethodDefinition method, Op address,
        HashSet<Op> region, HashSet<Op> targets)
    {
        var type = address.Operand switch
        {
            VariableDefinition v => v.VariableType,
            ParameterDefinition p => p.ParameterType,
            _ => null
        };
        if (type == null || !FromCore(type)) return null;
        bool date = DateValue(type);
        if (!date && type.FullName is not ("System.Decimal" or "System.Double" or "System.Single" or
            "System.Int32" or "System.UInt32" or "System.Int64" or "System.UInt64")) return null;

        bool Direct(Op op) => region.Contains(op) && !targets.Contains(op);
        TypeReference? LoadType(Op op) => op.OpCode.Code is Code.Ldloc or Code.Ldloc_S or
            >= Code.Ldloc_0 and <= Code.Ldloc_3
            ? method.Body.Variables[Local(op)].VariableType : LoadedParameter(method, op)?.ParameterType;
        bool FormatCall(Op op, params string[] parameters) => Direct(op) && op.OpCode.Code == Code.Call &&
            op.Operand is MethodReference { HasThis: true, Name: "ToString", ReturnType.MetadataType: MetadataType.String } m &&
            FromCore(m.DeclaringType) && m.DeclaringType.FullName == type.FullName && Takes(m, parameters);
        var format = address.Next;
        if (FormatCall(format)) return format;
        // F# emits a constrained virtual call for price.ToString().
        // Require the same concrete built-in value type as the address.
        if (Direct(format) && format.OpCode.Code == Code.Constrained &&
            format.Operand is TypeReference receiver && FromCore(receiver) && receiver.FullName == type.FullName &&
            Direct(format.Next) && format.Next.OpCode.Code == Code.Callvirt &&
            format.Next.Operand is MethodReference { HasThis: true,
                FullName: "System.String System.Object::ToString()" } target && FromCore(target.DeclaringType))
            return format.Next;
        if (!Direct(format) || format.OpCode.Code != Code.Ldstr &&
            LoadType(format)?.MetadataType != MetadataType.String) return null;
        var provider = format.Next;
        if (!Direct(provider)) return null;
        if (FormatCall(provider, "System.String")) return provider;

        var invoke = provider.Next;
        if (!FormatCall(invoke, "System.String", "System.IFormatProvider")) return null;
        if (provider.OpCode.Code == Code.Call && provider.Operand is MethodReference
            { HasThis: false, FullName: $"{Culture} {Culture}::get_InvariantCulture()" } getter &&
            FromCore(getter.DeclaringType)) return invoke;

        var rules = LoadType(provider);
        if (rules == null || !FromCore(rules) || rules.FullName != Culture &&
            rules.FullName != (date ? "System.Globalization.DateTimeFormatInfo" : "System.Globalization.NumberFormatInfo"))
            throw Unknown(method, invoke, "ToString with an unverified format provider");
        return invoke;
    }

    // CompareInfo is sealed. These string overloads return a position,
    // an ordering or a predicate, and never keep either input.
    static bool CollationRead(MethodReference call)
    {
        const string options = "System.Globalization.CompareOptions";
        if (IsString(call))
            return !call.HasThis && call.Name == "Compare" && call.ReturnType.MetadataType == MetadataType.Int32 &&
                Takes(call, "System.String", "System.String", Culture, options);
        if (call.DeclaringType is not
            { FullName: "System.Globalization.CompareInfo", Scope.Name: "System.Private.CoreLib" } ||
            !call.HasThis || !(Takes(call, "System.String", "System.String") ||
                Takes(call, "System.String", "System.String", options))) return false;
        return call.Name switch
        {
            "Compare" or "IndexOf" or "LastIndexOf" => call.ReturnType.MetadataType == MetadataType.Int32,
            "IsPrefix" or "IsSuffix" => call.ReturnType.MetadataType == MetadataType.Boolean,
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

    // Out and StrBuilder use the same primitive holes. Generic formatting
    // calls TryFormat and possibly ToString, so never admit an arbitrary
    // ISpanFormattable implementation or an open type parameter.
    static bool IsHandlerAppend(MethodReference call)
    {
        if (!call.HasThis || call.ReturnType.MetadataType != MetadataType.Void) return false;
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
