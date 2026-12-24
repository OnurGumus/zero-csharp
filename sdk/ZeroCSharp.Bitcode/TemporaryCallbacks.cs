using Mono.Cecil;
using Op = Mono.Cecil.Cil.Instruction;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    // The delegate and its receiver need not have the same lifetime. A
    // delegate made inside the scope can point at an older capture object.
    sealed record Callback(MethodDefinition Target, TemporaryOrigin Bound)
    {
        public static Callback? Join(Callback? a, Callback? b) =>
            a != null && a.Target == b?.Target
                ? new Callback(a.Target, TemporaryFlow.Join(a.Bound, b.Bound))
                : null;
    }

    static bool IsDelegate(TypeReference type) =>
        type.Scope.Name == "System.Private.CoreLib" && type.GetElementType().FullName is
            "System.Func`1" or "System.Func`2" or "System.Func`3" or
            "System.Action" or "System.Action`1" or "System.Action`2";

    static bool BindsDelegate(MethodReference ctor, MethodDefinition target) =>
        (IsDelegate(ctor.DeclaringType) || ctor.DeclaringType is
            { Scope.Name: "System.Private.CoreLib", FullName: "System.Comparison`1<System.String>" } &&
            target.ReturnType.MetadataType == MetadataType.Int32 && Takes(target, "System.String", "System.String")) &&
        ctor.Name == ".ctor" && ctor.HasThis &&
        ctor.Parameters.Count == 2 && ctor.Parameters[0].ParameterType.MetadataType == MetadataType.Object &&
        ctor.Parameters[1].ParameterType.MetadataType == MetadataType.IntPtr &&
        !target.IsConstructor && !target.DeclaringType.IsValueType && !target.HasGenericParameters;

    static bool IsFSharpFunction(TypeReference? type) =>
        type is GenericInstanceType g && g.Scope.Name == "FSharp.Core" &&
        g.ElementType.FullName == "Microsoft.FSharp.Core.FSharpFunc`2";

    static MethodDefinition? FSharpInvoke(MethodDefinition ctor)
    {
        var type = ctor.DeclaringType;
        if (!type.IsSealed || !IsFSharpFunction(type.BaseType) ||
            !ctor.CustomAttributes.Any(a => a.AttributeType.FullName ==
                "System.Runtime.CompilerServices.CompilerGeneratedAttribute")) return null;
        // Refuse ambiguous dispatch, including explicit method overrides.
        MethodDefinition? invoke = null;
        foreach (var m in type.Methods)
        {
            if (m.HasOverrides) return null;
            if (m.Name != "Invoke") continue;
            if (invoke != null || !m.IsVirtual || m.IsNewSlot || m.Parameters.Count != 1) return null;
            invoke = m;
        }
        return invoke;
    }

    // These FSharp.Core functions call their argument synchronously.
    // They never publish it, and their array results belong to the round.
    static bool IsArrayCallback(GenericInstanceMethod call) =>
        !call.HasThis && call.Parameters.Count == 2 && call.DeclaringType.Scope.Name == "FSharp.Core" &&
        call.DeclaringType.FullName == "Microsoft.FSharp.Collections.ArrayModule" &&
        call.Name is "Initialize" or "Map" or "Filter" or "Where" or "Iterate" or "Exists" or "ForAll";

    static Value Apply(MethodDefinition method, Op op, Value function, Value[] arguments, int depth,
        Lazy<HashSet<string>>? contracts)
    {
        if (function.Function is not { } callback || !callback.Target.HasBody ||
            callback.Target.Body.HasExceptionHandlers || depth >= 12 ||
            callback.Target.Parameters.Count != arguments.Length)
            throw Unknown(method, op, "an unresolved callback");
        var target = callback.Target;
        var receiver = callback.Bound == TemporaryOrigin.Outside
            ? default : new Value(callback.Bound, function.Source);
        Value[] inputs = target.HasThis ? [receiver, .. arguments] : arguments;
        return Analyze(target, target.Body.Instructions.ToArray(), inputs, depth + 1, -1, contracts);
    }
}
