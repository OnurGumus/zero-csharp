using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    // Fsc constructs the Bind continuation *before* calling the builder.
    // Only enclose the entire iteration when we can account for all its
    // effects. Leave other task loops, and the user's original IL, alone.
    static bool IsRequest(MethodReference call) => call.DeclaringType.Scope.Name == "BflatLib" &&
        call.DeclaringType.FullName == "Temporary/AsyncHandler" && call.Name == "RunAsync";

    static bool IsLoop(MethodReference call) => call.DeclaringType.Scope.Name == "FSharp.Control" &&
        call.DeclaringType.FullName == TaskBuilder && call.Name is "For" or "While" or "ForTemporary" or "WhileTemporary";

    static bool Scalar(TypeReference t) => t.MetadataType is MetadataType.Int32 or MetadataType.Int64
        or MetadataType.UIntPtr or MetadataType.Boolean;

    static bool ScalarCell(TypeReference t) => t is GenericInstanceType g &&
        g.Scope.Name == "FSharp.Core" && g.ElementType.FullName == "Microsoft.FSharp.Core.FSharpRef`1" &&
        Scalar(g.GenericArguments[0]);

    static bool LoopCapture(TypeReference t) => Scalar(t) || ScalarCell(t) ||
        (t.Scope.Name, t.FullName) is ("BflatLib", "Temporary/AsyncHandler" or "System.Threading.CancellationToken")
            or ("FSharp.Control", TaskBuilder);

    static bool LoopCall(MethodReference call)
    {
        var type = call.DeclaringType;
        return (type.Scope.Name, type.FullName, call.Name) is
            ("BflatLib", "Temporary/AsyncHandler", "RunAsync" or "get_Completed" or "get_ChildrenCompleted"
                or "get_Outstanding" or "get_LiveCapacity" or "get_PeakCapacity" or "get_PeakUsed" or "get_RetainedCapacity"
                or "get_ArenasCreated")
            or ("System.Private.CoreLib", "System.GC", "GetTotalAllocatedBytes")
            or ("System.Private.CoreLib", "System.Exception", ".ctor")
            or ("FSharp.Core", "Microsoft.FSharp.Core.Operators", "Failure") ||
            ScalarCell(type) && call.Name is "get_contents" or "set_contents";
    }

    // Optimized fsc shares noncapturing functions. Resolve only an
    // immutable singleton initialized by the function's own constructor.
    static MethodDefinition? FunctionConstructor(Op value)
    {
        if (value.OpCode.Code == Code.Newobj) return value.Operand as MethodDefinition;
        if (value.OpCode.Code == Code.Ldsfld &&
            value.Operand is FieldDefinition { IsInitOnly: true, IsStatic: true } singleton &&
            singleton.FieldType == singleton.DeclaringType &&
            singleton.DeclaringType.Methods.FirstOrDefault(m => m.IsConstructor && m.IsStatic && m.HasBody)
                ?.Body.Instructions is [var create, var store, var ret] &&
            create.OpCode.Code == Code.Newobj && create.Operand is MethodDefinition ctor &&
            ctor.DeclaringType == singleton.DeclaringType && ctor.Parameters.Count == 0 &&
            store.OpCode.Code == Code.Stsfld && store.Operand == singleton && ret.OpCode.Code == Code.Ret)
            return ctor;
        return null;
    }

    static void CheckFunction(MethodDefinition method, Op value, bool group, HashSet<MethodDefinition> seen,
        bool loop, AsyncHelpers? helpers)
    {
        if (FunctionConstructor(value) is not { } ctor ||
            ctor.DeclaringType.BaseType?.GetElementType().FullName != "Microsoft.FSharp.Core.FSharpFunc`2" ||
            ctor.DeclaringType.Methods.FirstOrDefault(m => m.Name == "Invoke" && m.HasBody) is not { } body)
            throw Unknown(method, value, "an indirect task function");
        CheckStep(ctor, group, false, seen, loop, helpers);
        CheckStep(body, group, false, seen, loop, helpers);
    }

    static bool StaticHandler(Op load) => load.OpCode.Code == Code.Ldsfld &&
        load.Operand is FieldDefinition { IsInitOnly: true, IsStatic: true } field &&
        field.FieldType.Scope.Name == "BflatLib" && field.FieldType.FullName == "Temporary/AsyncHandler";

    // Verification can fail on the first capture, before we even see
    // RunAsync. Look for request calls independently, for diagnostics
    // only. Never use this wider search to authorize a transformation.
    static void WarnLoop(string file, Op site, MethodReference call, string reason)
    {
        var value = call.Name == "While" ? site.Previous?.Previous : site.Previous;
        if (value == null || FunctionConstructor(value) is not { } ctor) return;
        var pending = new Stack<MethodDefinition>();
        var visited = new HashSet<MethodDefinition>();
        void VisitFunction(MethodDefinition constructor)
        {
            foreach (var m in constructor.DeclaringType.Methods)
                if (m.Name == "Invoke" && m.HasBody) pending.Push(m);
        }
        VisitFunction(ctor);
        while (pending.TryPop(out var step))
        {
            if (!visited.Add(step)) continue;
            foreach (var op in step.Body.Instructions)
            {
                if (op.Operand is MethodReference target && IsRequest(target))
                {
                    Console.WriteLine($"{Location(file, step, op)}: warning ZERO037: " +
                        $"F# request loop {step.DeclaringType.Name} uses ordinary caller storage. " +
                        $"Continuations may accumulate on each iteration. {char.ToUpperInvariant(reason[0])}{reason[1..]}");
                    return;
                }
                if (FunctionConstructor(op) is { } nested) VisitFunction(nested);
                else if (op.Operand is MethodReference local &&
                         local.GetElementMethod() is MethodDefinition { HasBody: true } direct)
                    pending.Push(direct);
            }
        }
    }

    static void CheckLoop(MethodDefinition method, Op site, MethodReference call)
    {
        var value = site.Previous;
        if (call.Name is "While" or "WhileTemporary")
        {
            if (value.Operand is not MethodReference { Name: "Delay", DeclaringType.FullName: TaskBuilder } delay ||
                delay.DeclaringType.Scope.Name != "FSharp.Control")
                throw Unknown(method, site, "an indirect task loop");
            value = value.Previous;
        }
        else if (call is not GenericInstanceMethod loop || loop.GenericArguments[0].MetadataType != MetadataType.Int32)
            throw Unknown(method, site, "a non-integer loop");

        if (site.OpCode.Code != Code.Callvirt ||
            method.Body.Instructions.Any(i => i.Operand == site || i.Operand == site.Previous ||
                i.Operand is Op[] targets && (targets.Contains(site) || targets.Contains(site.Previous))))
            throw Unknown(method, site, "an indirect task loop");

        HashSet<MethodDefinition> seen = [];
        CheckFunction(method, value, false, seen, true, null);
        if (!seen.Any(m => m.Body.Instructions.Any(i => i.Operand is MethodReference c && IsRequest(c))))
            throw Unknown(method, site, "a loop without a temporary request");
    }

    static void LowerLoop(ModuleDefinition module, Op site, MethodReference call, ModuleDefinition control)
    {
        var replacement = control.GetType(TaskBuilder).Methods.Single(m => m.Name == call.Name + "Temporary");
        var target = module.ImportReference(replacement);
        if (call is GenericInstanceMethod generic)
        {
            var instance = new GenericInstanceMethod(target);
            instance.GenericArguments.Add(generic.GenericArguments[0]);
            target = instance;
        }
        site.Operand = target;
    }
}
