using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;

namespace ZeroBitcode;

// The async checks catch mistakes in source code, so they match what the
// C# and F# compilers emit for it. Code the compilers never emit is
// refused when it does not match; code edited by hand after compiling is
// out of scope and is not something these checks try to defend against.
static partial class TemporaryCheck
{
    static bool NeedsCheck(MethodReference call) =>
        (IsTemporary(call) && call.Name is "Open" or "Run") ||
        (IsLoop(call) && call.Name is "ForTemporary" or "WhileTemporary") ||
        (call.Name == ".ctor" && call.DeclaringType.Scope.Name == "BflatLib" &&
            call.DeclaringType.FullName == "Temporary/AsyncHandler");

    // Check at preparation, before the delegate can be hidden in a field.
    // Only direct static handlers with scalar inputs. No user object can
    // enter the round and receive a reference through a field or collection.
    static void CheckAsync(MethodDefinition method, Op at, MethodReference call)
    {
        if (at.OpCode.Code != Code.Newobj)
            throw Unknown(method, at, "an indirect async handler");
        var end = at;
        for (int i = call.Parameters.Count - 1; i >= 0; --i)
        {
            var ctor = UnwrapCache(method, end, end.Previous ?? throw Unknown(method, at, "a missing handler"));
            if (ctor.OpCode.Code != Code.Newobj || ctor.Previous?.OpCode.Code != Code.Ldftn ||
                ctor.Previous.Operand is not MethodDefinition { HasBody: true, IsStatic: true } body ||
                ctor.Previous.Previous?.OpCode.Code != Code.Ldnull)
                throw Unknown(method, at, "an unresolved async handler. Use a static method");
            CheckFactory(body, i == 0 && call.Parameters.Count == 2, 0, new AsyncHelpers());
            var start = ctor.Previous.Previous;
            if (ctor != end.Previous)
            {
                if (start.Previous?.OpCode.Code != Code.Pop ||
                    start.Previous.Previous?.Operand != end)
                    throw Unknown(method, at, "a nonstandard handler cache");
                start = start.Previous.Previous.Previous.Previous;
            }
            end = start;
        }
    }

    // Roslyn emits a sealed class with a trivial constructor in debug
    // builds and a struct without a constructor in optimized builds.
    // CompilerGenerated alone says nothing about the constructor's effects.
    static bool TrivialMachineConstructor(MethodDefinition ctor) =>
        !ctor.IsStatic && !ctor.HasParameters && ctor.HasBody && !ctor.Body.HasExceptionHandlers &&
        ctor.Body.Instructions.Where(i => i.OpCode.Code != Code.Nop).ToArray() is
            [{ OpCode.Code: Code.Ldarg_0 }, { OpCode.Code: Code.Call, Operand: MethodReference
                { Name: ".ctor", HasThis: true, HasParameters: false, DeclaringType.FullName: "System.Object",
                  DeclaringType.Scope.Name: "System.Private.CoreLib" } }, { OpCode.Code: Code.Ret }];

    static MethodDefinition MachineStep(MethodDefinition body, Op at, TypeDefinition type)
    {
        const string machine = "System.Runtime.CompilerServices.IAsyncStateMachine";
        if (!type.IsSealed || type.BaseType?.Scope.Name != "System.Private.CoreLib" ||
            type.BaseType.FullName is not ("System.Object" or "System.ValueType") ||
            !type.CustomAttributes.Any(a => a.AttributeType.FullName == "System.Runtime.CompilerServices.CompilerGeneratedAttribute") ||
            type.Interfaces is not [{ InterfaceType.FullName: machine, InterfaceType.Scope.Name: "BflatLib" }])
            throw Unknown(body, at, "a nonstandard async state machine");
        if (type.Methods.Any(m => m.IsConstructor && !TrivialMachineConstructor(m)))
            throw Unknown(body, at, "a nontrivial state machine constructor");

        // Start and subsequent resumes dispatch through the interface.
        // Require the one explicit mapping emitted by the compiler.
        var steps = type.Methods.Where(m => m.Overrides.Any(o =>
            o.Name == "MoveNext" && o.DeclaringType.FullName == machine &&
            o.DeclaringType.Scope.Name == "BflatLib")).ToArray();
        if (steps is not [{ Name: "MoveNext", IsVirtual: true, IsFinal: true,
                HasBody: true, HasParameters: false, ReturnType.MetadataType: MetadataType.Void } step])
            throw Unknown(body, at, "a nonstandard IAsyncStateMachine.MoveNext implementation");
        return step;
    }

    const string AsyncBuilder = "System.Runtime.CompilerServices.AsyncTaskMethodBuilder`1";

    static void CheckFactory(MethodDefinition body, bool group, int depth, AsyncHelpers helpers)
    {
        var il = body.Body.Instructions.Where(i => i.OpCode.Code is not (Code.Nop or Code.Tail)).ToArray();
        var machine = body.CustomAttributes.FirstOrDefault(a =>
            a.AttributeType.FullName == "System.Runtime.CompilerServices.AsyncStateMachineAttribute");
        if (machine?.ConstructorArguments[0].Value is TypeDefinition type &&
            type.DeclaringType == body.DeclaringType)
        {
            var step = MachineStep(body, il[0], type);
            // The attribute alone need not describe the code that runs.
            // Match the builder and the exact machine passed to Start.
            FieldDefinition? builder = null;
            bool started = false, returned = false;
            bool UsesBuilder(Op? op) => builder != null && op?.OpCode.Code == Code.Ldflda &&
                op.Operand == builder;
            foreach (var op in il)
            {
                if (op.OpCode.Code is Code.Ldloc_0 or Code.Stloc_0 or Code.Ldloca_S or
                    Code.Ldarg_0 or Code.Ldarg_1 or Code.Ldc_I4_M1 or Code.Ret) continue;
                if (op.OpCode.Code is Code.Stfld or Code.Ldflda &&
                    op.Operand is FieldDefinition field && field.DeclaringType == type) continue;
                if (op.OpCode.Code == Code.Newobj && op.Operand is MethodDefinition ctor &&
                    ctor.DeclaringType == type && ctor.IsConstructor)
                    continue;
                if (op.OpCode.Code == Code.Call && op.Operand is MethodReference call &&
                    IntTaskType(call.DeclaringType, AsyncBuilder))
                {
                    if (builder == null && call.Name == "Create" && op.Next is
                        { OpCode.Code: Code.Stfld, Operand: FieldDefinition { IsStatic: false } created } &&
                        created.DeclaringType == type && IntTaskType(created.FieldType, AsyncBuilder))
                    {
                        builder = created;
                        continue;
                    }
                    if (started && call.Name == "get_Task" && UsesBuilder(op.Previous) &&
                        op == il[^2] && il[^1].OpCode.Code == Code.Ret)
                    {
                        returned = true;
                        continue;
                    }
                    if (!started && call is GenericInstanceMethod { Name: "Start" } start &&
                        start.GenericArguments is [var targetType] && targetType == type &&
                        op.Previous?.OpCode.Code == Code.Ldloca_S && UsesBuilder(op.Previous.Previous))
                    {
                        started = true;
                        continue;
                    }
                }
                throw Unknown(body, op, "a nonstandard async method builder");
            }
            if (!returned) throw Unknown(body, il[0], "a nonstandard async method builder");
            CheckStep(step, group, false, [], helpers: helpers, builder: builder);
            return;
        }
        // Unoptimized fsc can emit a static forwarding Invoke.
        if (depth < 4 && il.Length >= 2 && il[^1].OpCode.Code == Code.Ret &&
            il[^2].OpCode.Code == Code.Call && il[^2].Operand is MethodDefinition { IsStatic: true, HasBody: true } target &&
            il[..^2].All(i => i.OpCode.Code is >= Code.Ldarg_0 and <= Code.Ldarg_3))
        {
            CheckFactory(target, group, depth + 1, helpers);
            return;
        }
        if (il.Length < 2 || il[^1].OpCode.Code != Code.Ret ||
            il[^2].Operand is not MethodReference { Name: "Run", DeclaringType.FullName: TaskBuilder })
            throw Unknown(body, il[0], "an unrecognized task factory");
        CheckStep(body, group, true, [], helpers: helpers);
    }

    // The worker releases the buffer before the task completes. Only the
    // whole-file overloads below own and close their stream. Exclude
    // ReadOnlyMemory<byte> and arbitrary stream implementations.
    static bool WholeFileAsync(MethodReference call)
    {
        if (call is not { HasThis: false, DeclaringType.FullName: "File",
                DeclaringType.Scope: AssemblyNameReference { Name: "BflatLib" },
                ReturnType.Scope.Name: "BflatLib" } || call is GenericInstanceMethod ||
            call.Parameters is not [{ ParameterType.MetadataType: MetadataType.String }, ..,
                { ParameterType: { FullName: "System.Threading.CancellationToken", Scope.Name: "BflatLib" } }])
            return false;
        if (call.Parameters.Count == 2 && call.ReturnType is GenericInstanceType
                { ElementType.FullName: "System.Threading.Tasks.Task`1", GenericArguments: [var result] })
            return call.Name switch
            {
                "ReadAllTextAsync" => result.MetadataType == MetadataType.String,
                "ReadAllBytesAsync" => result.FullName == "System.Byte[]",
                _ => false
            };
        if (call.Parameters.Count != 3 || call.ReturnType.FullName != TaskType)
            return false;
        var data = call.Parameters[1].ParameterType;
        return call.Name switch
        {
            "WriteAllTextAsync" or "AppendAllTextAsync" => data.MetadataType == MetadataType.String,
            "WriteAllBytesAsync" => data.FullName == "System.Byte[]",
            _ => false
        };
    }

    static bool Clock(Op op) =>
        op.OpCode.Code == Code.Ldsfld &&
        op.Operand is FieldDefinition { IsInitOnly: true, FieldType: { Scope.Name: "BflatLib", FullName: "ITimeProvider" } };

    static bool Gate(Op op) =>
        op.OpCode.Code == Code.Ldsfld &&
        op.Operand is FieldDefinition { IsInitOnly: true, FieldType: GenericInstanceType t } &&
        t.Scope.Name == "BflatLib" && t.ElementType.FullName == "System.Threading.Tasks.TaskCompletionSource`1" &&
        t.GenericArguments[0].MetadataType == MetadataType.Int32;

    const string TaskBuilder = "Microsoft.FSharp.Control.TaskBuilder";

    // Visit every instruction, including all branches following a wait.
    // Handlers can write their own state and local integer lists.
    // Caller loops can update scalar cells but cannot publish references.
    // An additional task expression could be ignored and outlive either.
    static void CheckStep(MethodDefinition step, bool group, bool factory, HashSet<MethodDefinition> seen,
        bool loop = false, AsyncHelpers? helpers = null, FieldDefinition? builder = null)
    {
        if (!seen.Add(step)) return;
        if (loop && (!step.DeclaringType.IsSealed || step.DeclaringType.Fields.Any(f => !f.IsStatic && !LoopCapture(f.FieldType))))
            throw Unknown(step, step.Body.Instructions[0], "a captured reference in a request loop");
        foreach (var op in step.Body.Instructions)
        {
            switch (op.OpCode.Code)
            {
                // A split array stays in the round. F# builds char[] for
                // Trim, while Roslyn loads a span over static data.
                case Code.Ldtoken when !loop && IsCharData(op):
                case Code.Newarr when !loop && op.Operand is TypeReference
                    { MetadataType: MetadataType.Char or MetadataType.Byte }:
                case Code.Stelem_I2 or Code.Ldelem_Ref when !loop:
                case Code.Ldelem_Any when !loop && op.Operand is TypeReference { MetadataType: MetadataType.String }:
                // Both compilers can load 42L as ldc.i4 followed by conv.i8.
                case Code.Ldc_I8 or Code.Conv_I8 or Code.Conv_U8:
                case Code.Ldc_R4 or Code.Ldc_R8 when !loop:
                case Code.Ldlen or Code.Conv_I4 when !loop:
                case Code.Nop or Code.Tail or Code.Ret or Code.Leave or Code.Leave_S or Code.Throw:
                case Code.Dup or Code.Pop or Code.Ldstr or Code.Ldnull or Code.Switch:
                case >= Code.Ldarg_0 and <= Code.Stloc_S:
                case >= Code.Ldc_I4_M1 and <= Code.Ldc_I4:
                case >= Code.Br_S and <= Code.Blt_Un:
                case Code.Ceq or Code.Clt or Code.Cgt or Code.Add or Code.Sub or Code.Mul:
                    continue;
                // Scalar arithmetic cannot publish a reference. Preserve
                // the actual IL, including exceptions from checked math.
                case Code.Div or Code.Div_Un or Code.Rem or Code.Rem_Un or Code.Neg when loop:
                case Code.Add_Ovf or Code.Add_Ovf_Un or Code.Sub_Ovf or Code.Sub_Ovf_Un or
                     Code.Mul_Ovf or Code.Mul_Ovf_Un when loop:
                case Code.And or Code.Or or Code.Xor or Code.Not or Code.Shl or Code.Shr or Code.Shr_Un when loop:
                case Code.Clt_Un or Code.Cgt_Un or Code.Conv_U or Code.Conv_I4 or Code.Conv_U4 when loop:
                    continue;
                case Code.Unbox_Any when op.Operand is TypeReference { FullName: "Microsoft.FSharp.Core.Unit" }:
                    continue;
                case Code.Initobj when op.Operand is TypeReference t && t.Scope.Name == "BflatLib":
                    continue;
                case Code.Ldsfld when Gate(op) || (loop ? StaticHandler(op) : Clock(op) || HttpInput(op)):
                    continue;
                // Optimized fsc shares noncapturing continuations. Inspect
                // the singleton's constructor and Invoke just like newobj.
                case Code.Ldsfld when loop || op.Next?.Operand is MethodReference
                    { DeclaringType.Scope.Name: "FSharp.Control", DeclaringType.FullName: TaskBuilder,
                      Name: "Bind" or "Delay" }:
                    CheckFunction(step, op, group, seen, loop, helpers);
                    continue;
                case Code.Stsfld:
                    throw new Refusal(step, op, "ZERO035", "a static store can outlive the async temporary scope.");
                case Code.Stfld or Code.Ldfld or Code.Ldflda when op.Operand is FieldDefinition field &&
                     field.DeclaringType == step.DeclaringType && (step.Name == "MoveNext" ||
                     step.IsConstructor || op.OpCode.Code == Code.Ldfld ||
                     field.FieldType.FullName == "System.Threading.CancellationToken" && op.OpCode.Code == Code.Ldflda):
                    continue;
                case Code.Newobj or Code.Call or Code.Callvirt:
                    var call = (MethodReference)op.Operand;
                    var type = call.DeclaringType.GetElementType();
                    // fsc reads module-level gates and handlers through getters.
                    if (call is MethodDefinition { IsGetter: true, IsStatic: true, HasBody: true } getter &&
                        getter.Body.Instructions is [var load, var ret] &&
                        (Gate(load) || (loop ? StaticHandler(load) : Clock(load) || HttpInput(load))) && ret.OpCode.Code == Code.Ret)
                        continue;
                    // A mutable F# counter captured by the guard and body is
                    // a reference cell. Only scalar values cross its boundary.
                    if (!loop && ScalarCell(call.DeclaringType) && call.HasThis &&
                        (op.OpCode.Code == Code.Newobj && call.Name == ".ctor" && Takes(call, "!0") ||
                         call.Name == "get_contents" && !call.HasParameters && call.ReturnType.FullName == "!0" ||
                         call.Name == "set_contents" && Takes(call, "!0"))) continue;
                    // CheckStep visits both the guard and the delayed body
                    // through CheckFunction. Keep the loop in the same request.
                    if (!loop && op.OpCode.Code == Code.Callvirt && IsLoop(call) &&
                        call.Name == "While" && call.Parameters.Count == 2 &&
                        op.Previous is { OpCode.Code: Code.Callvirt, Operand: MethodReference
                            { DeclaringType: { Scope.Name: "FSharp.Control", FullName: TaskBuilder }, Name: "Delay" } } &&
                        op.Previous.Previous is { } body && FunctionConstructor(body) != null) continue;
                    if (loop && LoopCall(call)) continue;
                    if (!loop && (HttpStatus(call) || MillisecondClock(call))) continue;
                    if (!loop && BufferedGet(call, true))
                    {
                        if (!DirectAwait(step, op, builder))
                            throw Unknown(step, op, "an HTTP request without a direct await or let!");
                        continue;
                    }
                    // F# emits Array.zeroCreate<byte> for the local write buffer.
                    if (!loop && op.OpCode.Code == Code.Call && call is GenericInstanceMethod
                        {
                            HasThis: false, Name: "ZeroCreate",
                            DeclaringType: { FullName: "Microsoft.FSharp.Collections.ArrayModule",
                                Scope: AssemblyNameReference { Name: "FSharp.Core" } },
                            GenericArguments: [{ MetadataType: MetadataType.Byte }],
                            ReturnType.FullName: "!!0[]"
                        } && Takes(call, "System.Int32")) continue;
                    if (!loop && WholeFileAsync(call))
                    {
                        if (!DirectAwait(step, op, builder))
                            throw Unknown(step, op, "a file operation without a direct await, let! or do!");
                        continue;
                    }
                    if (!loop && (IsString(call) && (call.Name == "get_Length" || IsTextTransform(call)) ||
                        IsStringView(call) || IsTextOutputOrCharData(call, op.Previous) ||
                        op.OpCode.Code == Code.Newobj && IsTextValueConstructor(call))) continue;
                    if (helpers != null && op.OpCode.Code == Code.Call && call is MethodDefinition local &&
                        IsAsyncHelper(local))
                    {
                        helpers.Check(step, op, local, builder);
                        continue;
                    }
                    if (!loop && IsList(call) && ((GenericInstanceType)call.DeclaringType).GenericArguments[0].MetadataType == MetadataType.Int32 &&
                        call.Name is ".ctor" or "get_Item" or "Add" or "get_Count") continue;
                    if (type.Scope.Name == "System.Private.CoreLib" &&
                        type.FullName is "System.InvalidOperationException" or "System.OperationCanceledException" &&
                        call.Name == ".ctor") continue;
                    if (!loop && op.OpCode.Code == Code.Newobj && type.Scope.Name == "System.Private.CoreLib" &&
                        call.FullName == "System.Void System.IO.IOException::.ctor(System.String)") continue;
                    if (IsString(call) && call.Name == "Concat" &&
                        call.Parameters.All(p => p.ParameterType.MetadataType == MetadataType.String)) continue;
                    // A wait in a leaf helper suspends the same way as a
                    // helper call, so check its exit too.
                    if (type.Scope.Name == "BflatLib" && type.FullName == AsyncBuilder &&
                        call.Name == "AwaitUnsafeOnCompleted")
                    {
                        if (builder == null || !DirectSuspension(step, op, builder))
                            throw Unknown(step, op, "a wait that does not return straight to the caller");
                        continue;
                    }
                    if (type.Scope.Name == "BflatLib" && (type.FullName, call.Name) is
                        ("System.Threading.Tasks.Task", "Yield") or
                        ("System.Runtime.CompilerServices.YieldAwaitable", "GetAwaiter") or
                        ("System.Runtime.CompilerServices.YieldAwaitable/YieldAwaiter", "get_IsCompleted" or "GetResult") or
                        (AsyncBuilder, "SetException" or "SetResult"))
                        continue;
                    if (type.Scope.Name == "BflatLib" && (type.FullName, call.Name) is
                        ("System.Threading.CancellationToken", "ThrowIfCancellationRequested" or "get_IsCancellationRequested") or
                        ("System.Threading.Tasks.TaskCompletionSource`1", "get_Task") or
                        ("System.Threading.Tasks.Task`1", "GetAwaiter") or
                        ("System.Runtime.CompilerServices.TaskAwaiter`1", "get_IsCompleted" or "GetResult"))
                        continue;
                    if (!loop && type.Scope.Name == "BflatLib" && (type.FullName, call.Name) is
                        (TaskType, "GetAwaiter") or (TaskAwaiter, "get_IsCompleted" or "GetResult"))
                        continue;
                    // Only the builder may register a timer. Reading or
                    // discarding an awaiter cannot enqueue anything.
                    if (!loop && type.Scope.Name == "BflatLib" && (type.FullName, call.Name) is
                        ("Temporary", "Delay") or
                        ("Temporary/DelayAwaitable" or "Temporary/ProviderDelayAwaitable", "GetAwaiter" or "get_IsCompleted" or "GetResult"))
                        continue;
                    if (group && type.Scope.Name == "BflatLib" && type.FullName == "Temporary/Group" && call.Name == "Run")
                        continue;
                    if (type.Scope.Name == "FSharp.Control" &&
                        (type.FullName == "Microsoft.FSharp.Control.Builders" && call.Name == "get_task" ||
                         type.FullName == TaskBuilder && (call.Name is "Delay" or "Zero" or "Return" or "Combine" or "Bind" ||
                         factory && call.Name == "Run" && op.Next?.OpCode.Code == Code.Ret)))
                        continue;
                    if (step.IsConstructor && type.Scope.Name == "FSharp.Core" &&
                        type.FullName == "Microsoft.FSharp.Core.FSharpFunc`2" && call.Name == ".ctor") continue;
                    if (op.OpCode.Code == Code.Newobj && call is MethodDefinition ctor &&
                        ctor.DeclaringType.BaseType?.GetElementType().FullName == "Microsoft.FSharp.Core.FSharpFunc`2")
                    {
                        CheckFunction(step, op, group, seen, loop, helpers);
                        continue;
                    }
                    throw Unknown(step, op, call.DeclaringType.Name + "." + call.Name);
                default:
                    throw Unknown(step, op, op.OpCode.Name);
            }
        }
    }
}
