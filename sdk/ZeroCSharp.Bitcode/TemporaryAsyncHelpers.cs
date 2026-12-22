using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    static bool IntTaskType(TypeReference t, string name) =>
        t is GenericInstanceType g && g.Scope.Name == "BflatLib" && g.ElementType.FullName == name &&
        g.GenericArguments is [{ MetadataType: MetadataType.Int32 }];

    static bool IsAsyncHelper(MethodDefinition m) =>
        m.IsStatic && m.HasBody && !m.HasGenericParameters && !m.DeclaringType.HasGenericParameters &&
        m.Parameters is [] or [{ ParameterType.MetadataType: MetadataType.Int32 }] &&
        IntTaskType(m.ReturnType, "System.Threading.Tasks.Task`1");

    // The task belongs to the current round. A call is safe only if its
    // caller must join it AND the helper itself passes the handler checks.
    // Check every use, even when we have already checked the callee.
    sealed class AsyncHelpers
    {
        readonly HashSet<MethodDefinition> active = [];
        readonly HashSet<MethodDefinition> verified = [];

        public void Check(MethodDefinition step, Op call, MethodDefinition helper, FieldDefinition? builder)
        {
            if (!DirectAwait(step, call, builder))
                throw Unknown(step, call, $"a call to {helper.Name} without a direct await or F# binding");
            if (verified.Contains(helper)) return;
            if (active.Count >= 32 || !active.Add(helper))
                throw Unknown(step, call, "a recursive or deeply nested async helper");
            CheckFactory(helper, false, 0, this);
            active.Remove(helper);
            verified.Add(helper);
        }
    }

    // Buffered HTTP, whole-file operations and helpers borrow the current arena.
    // A later await on another task cannot join this one.
    static bool DirectAwait(MethodDefinition step, Op call, FieldDefinition? builder) =>
        builder == null ? FSharpBind(step, call) : CSharpAwait(step, call, builder);

    static bool StoreLocal(Op op) => op.OpCode.Code is Code.Stloc_S or >= Code.Stloc_0 and <= Code.Stloc_3;

    const string TaskType = "System.Threading.Tasks.Task";
    const string TaskAwaiter = "System.Runtime.CompilerServices.TaskAwaiter";

    // Follow the compiler's entry dispatch for this saved state. Roslyn
    // uses comparisons for one or two waits and a switch for more. Debug
    // machines can add one unconditional branch at each destination.
    static Op? ReadResumeTarget(MethodDefinition step, FieldDefinition state, int value)
    {
        static Op? Target(Op? op) =>
            op?.OpCode.Code is Code.Br or Code.Br_S ? op.Operand as Op : op;

        if (step.Body.Instructions is not
            [{ OpCode.Code: Code.Ldarg_0 }, { OpCode.Code: Code.Ldfld, Operand: var field },
             { OpCode.Code: Code.Stloc_0 }, { OpCode.Code: Code.Ldloc_0 }, var dispatch, ..] ||
            field != state) return null;

        if (dispatch is { OpCode.Code: Code.Switch, Operand: Op[] targets })
        {
            int index = ResumeTarget(value, targets.Length);
            return index < 0 ? null : Target(targets[index]);
        }

        if (dispatch.OpCode.Code is not (Code.Brfalse or Code.Brfalse_S)) return null;
        // The first comparison handles state zero. Only state one can
        // have a second comparison, which must be present if selected.
        int branch = ResumeTarget(value, 2);
        if (branch < 0) return null;
        if (branch == 0) return Target(dispatch.Operand as Op);
        var second = Target(dispatch.Next);
        if (second?.OpCode.Code != Code.Ldloc_0 ||
            second.Next?.OpCode.Code != Code.Ldc_I4_1 ||
            second.Next.Next?.OpCode.Code is not (Code.Beq or Code.Beq_S)) return null;
        return Target(second.Next.Next.Operand as Op);
    }

    // Every C# wait, on a helper, Yield, a gate or a delay, registers the
    // machine with the caller's builder and then returns to the caller.
    // Leave may instead branch to SetResult or run a finally on the way
    // out: the task would complete with the continuation still queued.
    static bool DirectSuspension(MethodDefinition step, Op register, FieldDefinition builder)
    {
        if (register.Operand is not GenericInstanceMethod { Name: "AwaitUnsafeOnCompleted" } m ||
            m.GenericArguments is not [_, var machine] || machine != step.DeclaringType ||
            !IntTaskType(m.DeclaringType, AsyncBuilder) ||
            register.Previous?.Previous?.Previous is not { OpCode.Code: Code.Ldflda } address ||
            address.Operand != builder) return false;
        var exit = register.Next?.OpCode.Code == Code.Nop ? register.Next.Next : register.Next;
        return exit is { OpCode.Code: Code.Leave or Code.Leave_S, Operand: Op { OpCode.Code: Code.Ret } } &&
            !step.Body.ExceptionHandlers.Any(h =>
                h.HandlerType is ExceptionHandlerType.Finally or ExceptionHandlerType.Fault &&
                h.TryStart.Offset <= exit.Offset && (h.TryEnd == null || exit.Offset < h.TryEnd.Offset));
    }

    // GetAwaiter alone does not wait. On the fast path Roslyn reads the
    // result. On the pending path it saves and registers this same awaiter
    // with the current state machine before leaving MoveNext.
    static bool CSharpAwait(MethodDefinition step, Op call, FieldDefinition builder)
    {
        // Writes return Task, reads and helpers return Task<T>. Follow
        // the same awaiter type from GetAwaiter through resumption.
        var task = ((MethodReference)call.Operand).ReturnType;
        bool Matches(TypeReference t, string name) =>
            t.Scope.Name == "BflatLib" && (task.FullName == TaskType
                ? t.FullName == name
                : task is GenericInstanceType { GenericArguments: [var result] } &&
                  t is GenericInstanceType g && g.ElementType.FullName == name + "`1" &&
                  g.GenericArguments is [var arg] && arg.Scope.Name == result.Scope.Name && arg.FullName == result.FullName);

        if (step.Name != "MoveNext" ||
            call.Next is not { OpCode.Code: Code.Callvirt, Operand: MethodReference { Name: "GetAwaiter" } get } ||
            !Matches(get.DeclaringType, TaskType) ||
            call.Next.Next is not { } store || !StoreLocal(store)) return false;
        int slot = Local(store);
        bool Address(Op? op) => op?.OpCode.Code == Code.Ldloca_S && Local(op) == slot;
        bool Read(Op? op, string name) => Address(op) && op!.Next is
            { OpCode.Code: Code.Call, Operand: MethodReference m } && m.Name == name &&
            Matches(m.DeclaringType, TaskAwaiter);

        if (!Read(store.Next, "get_IsCompleted") ||
            store.Next.Next.Next is not { OpCode.Code: Code.Brtrue or Code.Brtrue_S, Operand: Op ready } branch)
            return false;
        // Debug builds can spill the result into a field of this machine.
        if (!Read(ready.OpCode.Code == Code.Ldarg_0 ? ready.Next : ready, "GetResult")) return false;

        // Match the state and awaiter spills. Reject branches, a different
        // awaiter, or user code between starting the helper and joining it.
        var op = branch.Next;
        bool Take(Code code)
        {
            if (op?.OpCode.Code != code) return false;
            op = op.Next;
            return true;
        }
        if (!Take(Code.Ldarg_0) || op?.OpCode.Code is not (>= Code.Ldc_I4_0 and <= Code.Ldc_I4))
            return false;
        int value = op.Operand switch
        {
            int i => i,
            sbyte b => b,
            _ => op.OpCode.Code - Code.Ldc_I4_0
        };
        op = op.Next;
        if (!Take(Code.Dup) || !Take(Code.Stloc_0) || op?.Operand is not FieldDefinition state ||
            !Take(Code.Stfld) || !Take(Code.Ldarg_0) ||
            op?.OpCode.Code is not (Code.Ldloc_S or >= Code.Ldloc_0 and <= Code.Ldloc_3) || Local(op) != slot)
            return false;
        op = op.Next;
        if (op?.Operand is not FieldDefinition saved || !Take(Code.Stfld) || !Take(Code.Ldarg_0))
            return false;

        // A class machine passes a local holding 'this' by reference.
        // A struct machine already has 'this' by reference.
        int self = -1;
        if (!step.DeclaringType.IsValueType)
        {
            if (op == null || !StoreLocal(op) || Local(op) == slot) return false;
            self = Local(op);
            op = op.Next;
            if (!Take(Code.Ldarg_0)) return false;
        }
        // On first suspension a struct machine is copied. Registering
        // through another builder would leave the factory's task pending.
        if (op?.Operand != builder || !Take(Code.Ldflda) || !Address(op)) return false;
        op = op.Next;
        if (self < 0)
        {
            if (!Take(Code.Ldarg_0)) return false;
        }
        else if (op == null || Local(op) != self || !Take(Code.Ldloca_S)) return false;
        if (op is not { OpCode.Code: Code.Call, Operand: GenericInstanceMethod register } ||
            register.GenericArguments is not [var awaiter, _] || !Matches(awaiter, TaskAwaiter) ||
            !DirectSuspension(step, op, builder)) return false;

        // On resumption, restore this awaiter into the original local,
        // clear its field and rejoin the very same GetResult as above.
        op = ReadResumeTarget(step, state, value);
        if (!Take(Code.Ldarg_0) || op?.Operand != saved || !Take(Code.Ldfld) ||
            op == null || !StoreLocal(op) || Local(op) != slot) return false;
        op = op.Next;
        return Take(Code.Ldarg_0) && op?.Operand == saved && Take(Code.Ldflda) &&
            op?.Operand is TypeReference t && Matches(t, TaskAwaiter) && Take(Code.Initobj) &&
            Take(Code.Ldarg_0) && Take(Code.Ldc_I4_M1) && Take(Code.Dup) && Take(Code.Stloc_0) &&
            op?.Operand == state && Take(Code.Stfld) && op == ready;
    }

    static bool BindCall(Op? op, TypeReference expected) =>
        op is { OpCode.Code: Code.Callvirt, Operand: GenericInstanceMethod { Name: "Bind" } bind } &&
        bind.DeclaringType.Scope.Name == "FSharp.Control" && bind.DeclaringType.FullName == TaskBuilder &&
        bind.Parameters is [var task, _] && task.ParameterType.Scope.Name == "BflatLib" &&
        task.ParameterType.GetElementType().FullName == expected.GetElementType().FullName;

    // fsc pushes the task, constructs a continuation and returns Bind's
    // TaskCode to the runner. Dropping either the task or that code would
    // leave work running after the caller returns.
    static bool FSharpBind(MethodDefinition step, Op call)
    {
        if (step.Name != "Invoke" || step.DeclaringType.BaseType?.GetElementType().FullName !=
            "Microsoft.FSharp.Core.FSharpFunc`2") return false;
        // Count the loads above the helper task. The constructor must
        // consume exactly these values, never the task itself as a capture.
        int captures = 0;
        var op = call.Next;
        while (op?.OpCode.Code is Code.Ldarg_0 or Code.Ldarg_1 or Code.Ldloc_0 or Code.Ldloc_1 or
               Code.Ldloc_2 or Code.Ldloc_3 or Code.Ldloc_S)
        {
            if (op.OpCode.Code == Code.Ldarg_0 && op.Next?.OpCode.Code == Code.Ldfld)
                op = op.Next;
            ++captures;
            op = op.Next;
        }
        // Nothing besides copying captures may run between starting the
        // task and binding it, even in a continuation constructor.
        if (op == null || FunctionConstructor(op) is not { HasBody: true } ctor ||
            ctor.Parameters.Count != captures ||
            ctor.DeclaringType.BaseType?.GetElementType().FullName != "Microsoft.FSharp.Core.FSharpFunc`2" ||
            ctor.Body.HasExceptionHandlers || ctor.Body.Instructions.Any(i =>
                i.OpCode.Code is not (Code.Nop or Code.Ret or Code.Stfld or Code.Ldarg or Code.Ldarg_S or
                    >= Code.Ldarg_0 and <= Code.Ldarg_3) &&
                !(i.OpCode.Code == Code.Call && i.Operand is MethodReference { Name: ".ctor" } baseCtor &&
                    baseCtor.DeclaringType.FullName == ctor.DeclaringType.BaseType.FullName)))
            return false;
        var bind = op.Next?.OpCode.Code == Code.Tail ? op.Next.Next : op.Next;
        return BindCall(bind, ((MethodReference)call.Operand).ReturnType) && bind!.Next?.OpCode.Code == Code.Ret;
    }
}
