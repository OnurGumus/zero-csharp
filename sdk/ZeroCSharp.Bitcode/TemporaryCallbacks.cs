using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    // The delegate and its receiver need not have the same lifetime. A
    // delegate made inside the scope can point at an older capture object.
    // Printers: the fields of the function that hold a checked printf
    // function, one bit for each.
    sealed record Callback(MethodDefinition Target, TemporaryOrigin Bound, ulong Printers = 0)
    {
        public static Callback? Join(Callback? a, Callback? b) =>
            a != null && a.Target == b?.Target
                ? new Callback(a.Target, TemporaryFlow.Join(a.Bound, b.Bound), a.Printers & b.Printers)
                : null;
    }

    const string CatchAction = "System.Exception Catch::Run(System.Action)";

    // The native Catch.Invoke trampoline calls the invoker synchronously
    // with a pointer into the caller's stack. Only accept the Action overload
    // when it passes that local directly and the sealed invoker calls it.
    static void VerifyCatchAction(ModuleDefinition module, List<string> signatures)
    {
        var run = module.GetType("Catch").Methods.Single(m => m.FullName == CatchAction);
        var invoker = module.GetType("Catch/ActionInvoker");
        var invoke = invoker.Methods.Single(m => m.Name == "Invoke");
        if (!run.IsStatic || run.Body.HasExceptionHandlers ||
            run.Body.Instructions is not [
                { OpCode.Code: Code.Ldarg_0 },
                { OpCode.Code: Code.Brtrue_S or Code.Brtrue, Operand: Op start },
                { OpCode.Code: Code.Ldstr },
                { OpCode.Code: Code.Newobj, Operand: MethodReference
                    { FullName: "System.Void System.ArgumentNullException::.ctor(System.String)" } },
                { OpCode.Code: Code.Throw },
                { OpCode.Code: Code.Ldsfld, Operand: FieldDefinition
                    { IsInitOnly: true, FullName: "Catch/ActionInvoker Catch/ActionInvoker::Instance" } },
                { OpCode.Code: Code.Ldarga_S or Code.Ldarga, Operand: ParameterDefinition { Index: 0 } },
                { OpCode.Code: Code.Call, Operand: MethodReference
                    { FullName: "System.Void* System.Runtime.CompilerServices.Unsafe::AsPointer<System.Action>(!!0&)" } },
                { OpCode.Code: Code.Call, Operand: MethodDefinition
                    { FullName: "System.Exception Catch::Invoke(Catch/Invoker,System.Void*)" } },
                { OpCode.Code: Code.Ret }] || start != run.Body.Instructions[5] ||
            !invoker.IsSealed || !invoke.IsVirtual || invoke.IsNewSlot || invoke.Body.HasExceptionHandlers ||
            invoker.Methods.Any(m => m.HasOverrides) ||
            invoke.Body.Instructions is not [
                { OpCode.Code: Code.Ldarg_1 },
                { OpCode.Code: Code.Call, Operand: MethodReference
                    { FullName: "!!0& System.Runtime.CompilerServices.Unsafe::AsRef<System.Action>(System.Void*)" } },
                { OpCode.Code: Code.Ldind_Ref },
                { OpCode.Code: Code.Callvirt, Operand: MethodReference
                    { FullName: "System.Void System.Action::Invoke()" } },
                { OpCode.Code: Code.Ret }])
            throw new ToolFailure("temporary-contracts", "Cannot verify Catch.Run(Action) dispatch.");
        signatures.Add(run.FullName);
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

    // The code of a function the compiler made. One of several arguments
    // (OptimizedClosures) takes them together: Apply wants exactly these.
    static MethodDefinition? FSharpInvoke(MethodDefinition ctor)
    {
        var type = ctor.DeclaringType;
        if (!type.IsSealed || !IsFSharpFunction(type.BaseType) && !IsOptimizedFunction(type.BaseType) ||
            !ctor.CustomAttributes.Any(a => a.AttributeType.FullName ==
                "System.Runtime.CompilerServices.CompilerGeneratedAttribute")) return null;
        // Refuse ambiguous dispatch, including explicit method overrides.
        MethodDefinition? invoke = null;
        foreach (var m in type.Methods)
        {
            if (m.HasOverrides) return null;
            if (m.Name != "Invoke") continue;
            if (invoke != null || !m.IsVirtual || m.IsNewSlot ||
                m.Parameters.Count != ((GenericInstanceType)type.BaseType).GenericArguments.Count - 1) return null;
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

    // Roslyn caches a noncapturing Action. Both paths pass the same
    // callback. Require the complete initialization and a single writer.
    static MethodDefinition? CachedAction(MethodDefinition method, Op load, HashSet<Op> region, HashSet<Op> targets)
    {
        if (load.Operand is not FieldDefinition { IsStatic: true, FieldType.FullName: "System.Action" } field ||
            !field.DeclaringType.CustomAttributes.Any(a => a.AttributeType.FullName ==
                "System.Runtime.CompilerServices.CompilerGeneratedAttribute") ||
            load.Next is not { OpCode.Code: Code.Dup, Next: { OpCode.Code: Code.Brtrue or Code.Brtrue_S,
                Operand: Op call } } || call.Offset <= load.Next.Next.Offset || !region.Contains(call) ||
            call.OpCode.Code != Code.Call || call.Operand is not MethodReference { FullName: CatchAction })
            return null;

        var initialize = Range(load.Next.Next.Next, call).ToArray();
        if (initialize is not [
                { OpCode.Code: Code.Pop },
                { OpCode.Code: Code.Ldsfld or Code.Ldnull },
                { OpCode.Code: Code.Ldftn, Operand: MethodDefinition target },
                { OpCode.Code: Code.Newobj, Operand: MethodReference ctor },
                { OpCode.Code: Code.Dup },
                { OpCode.Code: Code.Stsfld } store] ||
            store.Operand != field || !BindsDelegate(ctor, target) || ctor.DeclaringType.FullName != "System.Action" ||
            Range(load.Next, call).Any(i => !region.Contains(i) || targets.Contains(i)) ||
            method.Module.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody)
                .Any(m => m.Body.Instructions.Any(i => i != store && i.Operand == field &&
                    i.OpCode.Code is Code.Stsfld or Code.Ldsflda)))
            return null;
        return target;
    }

    static Value Apply(MethodDefinition method, Op op, Value function, Value[] arguments, int depth,
        Lazy<HashSet<string>>? contracts, bool catchAction = false)
    {
        // Array.iter (printfn "%d"): checked where it was made.
        if (function.Receiver == TemporaryReceiver.Printer)
            return new Value(TemporaryOrigin.Alias, "a printf's result");
        if (function.Function is not { } callback || !callback.Target.HasBody ||
            depth >= 12 || callback.Target.Parameters.Count != arguments.Length)
            throw Unknown(method, op, "an unresolved callback");
        var target = callback.Target;
        List<ExceptionHandler>? nested = null;
        if (target.Body.HasExceptionHandlers)
        {
            // Each leave goes through the same cleanup as a scoped using, and
            // so does a throw (native Catch.Run skips the finally then only
            // with ZeroExceptionHandling=false).
            // A catch or filter has another entry path we cannot follow.
            if (!catchAction || target.Body.ExceptionHandlers.Any(h =>
                h.HandlerType != ExceptionHandlerType.Finally || h.HandlerEnd == null))
                throw Unknown(method, op, "an unresolved callback");
            nested = [.. target.Body.ExceptionHandlers];
        }
        var receiver = callback.Bound == TemporaryOrigin.Outside
            ? default : new Value(callback.Bound, function.Source, Function: callback.Printers != 0 ? callback : null);
        Value[] inputs = target.HasThis ? [receiver, .. arguments] : arguments;
        // Catch.Run handles a throw-only Action and ignores its void result.
        return Analyze(target, target.Body.Instructions.ToArray(), inputs, depth + 1, -1, contracts, nested,
            scopedHelper: catchAction) ?? default;
    }
}
