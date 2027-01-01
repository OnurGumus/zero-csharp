using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    const string ThreadSource = "System.Threading.Tasks.ThreadCompletionSource`1";
    const string IntSource = ThreadSource + "<System.Int32>";
    const string NewThreadSource = $"System.Void {IntSource}::.ctor()";
    const string ThreadAction = $"{TaskType} {TaskType}::RunOnThread(System.Action)";
    const string ThreadFunction = $"{TaskType}`1<!!0> {TaskType}::RunOnThread<System.Int32>(System.Func`1<!!0>)";
    const string ReadThreadResult = $"!0 {TaskType}`1<System.Int32>::get_Result()";

    static bool Reload(Op i, int slot) => slot >= 0 && Local(i) == slot &&
        i.OpCode.Code is Code.Ldloc or Code.Ldloc_S or >= Code.Ldloc_0 and <= Code.Ldloc_3;

    static bool ThreadMember(Op i, string signature) => i.OpCode.Code == Code.Callvirt &&
        i.Operand is MethodReference { HasThis: true, DeclaringType.Scope: AssemblyNameReference
            { Name: "BflatLib" } } m && m.FullName == signature;

    // Require the very task returned by the call. Keep the spill visible
    // to normal local tracking, so a later read after disposal still fails.
    static Op? ThreadJoin(Op start, string signature)
    {
        var next = start.Next;
        if (next != null && StoreLocal(next) && next.Next != null && Reload(next.Next, Local(next)))
            next = next.Next.Next;
        return next != null && ThreadMember(next, signature) ? next : null;
    }

    static bool StraightLine(Op first, Op last, HashSet<Op> region, HashSet<Op> targets)
    {
        for (var i = first; i != last; i = i.Next)
            if (i.Next == null || !region.Contains(i.Next) || targets.Contains(i.Next)) return false;
        return true;
    }

    // The general lifetime check permits operations on shared objects
    // that are safe on a fiber but not on another system thread. Limit the
    // worker to scalar calculations and reads of its own captured numbers.
    static bool ScalarWorker(MethodDefinition m, int depth)
    {
        static bool Number(TypeReference type) => type.MetadataType is MetadataType.Int32 or MetadataType.Boolean;
        if (depth >= 12 || !m.HasBody || m.Body.HasExceptionHandlers || !Number(m.ReturnType) ||
            m.Parameters.Any(p => !Number(p.ParameterType)) || m.Body.Variables.Any(v => !Number(v.VariableType)))
            return false;
        foreach (var i in m.Body.Instructions)
        {
            if (i.Operand is FieldReference f)
            {
                if (i.OpCode.Code != Code.Ldfld || f.DeclaringType != m.DeclaringType || !Number(f.FieldType))
                    return false;
            }
            else if (i.Operand is MemberReference)
            {
                if (i.OpCode.Code != Code.Call || i.Operand is not MethodDefinition { IsStatic: true } helper ||
                    !ScalarWorker(helper, depth + 1)) return false;
            }
        }
        return true;
    }

    // Verify the whole source lifetime at construction. Expect registers
    // an inbox node immediately. Even an unused source must be delivered.
    // C# stores the source in a fresh closure, F# passes it to the closure
    // constructor. Follow the exact field and slot through both waits.
    static bool ThreadSourceSteps(Op create, HashSet<Op> region, HashSet<Op> targets, HashSet<Op> steps)
    {
        var store = create.Next;
        var load = store.Next;
        FieldDefinition field;
        var bind = load.Next;
        bool local = StoreLocal(store);
        if (local)
        {
            if (!Reload(load, Local(store)) || bind is not { OpCode.Code: Code.Newobj,
                Operand: MethodDefinition { HasBody: true, Body.HasExceptionHandlers: false } ctor } ||
                !Takes(ctor, IntSource) || ctor.Body.Instructions is not [
                    { OpCode.Code: Code.Ldarg_0 }, { OpCode.Code: Code.Ldarg_1 },
                    { OpCode.Code: Code.Stfld, Operand: FieldDefinition captured },
                    { OpCode.Code: Code.Ldarg_0 }, { OpCode.Code: Code.Call,
                        Operand: MethodReference { FullName: "System.Void System.Object::.ctor()" } },
                    { OpCode.Code: Code.Ret }] || captured.DeclaringType != ctor.DeclaringType)
                return false;
            field = captured;
            bind = bind.Next;
        }
        else
        {
            if (store is not { OpCode.Code: Code.Stfld, Operand: FieldDefinition saved } ||
                !Reload(load, Local(create.Previous)) || !Reload(create.Previous, Local(load)) ||
                targets.Contains(create)) return false;
            field = saved;
        }
        if (!IntTaskType(field.FieldType, ThreadSource) ||
            bind is not { OpCode.Code: Code.Ldftn, Operand: MethodDefinition { HasThis: true, HasBody: true,
                Parameters.Count: 0, Body.HasExceptionHandlers: false } worker } ||
            worker.DeclaringType != field.DeclaringType ||
            worker.Body.Instructions.Where(i => i.OpCode.Code != Code.Nop).ToArray() is not [
                { OpCode.Code: Code.Ldarg_0 }, { OpCode.Code: Code.Ldfld } read,
                { OpCode.Code: >= Code.Ldc_I4_M1 and <= Code.Ldc_I4 }, var set, { OpCode.Code: Code.Ret }] ||
            read.Operand != field || !ThreadMember(set, $"System.Void {IntSource}::SetResult(!0)") ||
            bind.Next is not { OpCode.Code: Code.Newobj, Operand: MethodReference
                { DeclaringType.FullName: "System.Action" }, Next: { OpCode.Code: Code.Call,
                    Operand: MethodReference { HasThis: false, FullName: ThreadAction,
                        DeclaringType.Scope: AssemblyNameReference { Name: "BflatLib" } } } run } ||
            ThreadJoin(run, $"System.Void {TaskType}::Wait()") is not { } wait) return false;
        var resume = wait.Next;
        while (resume.OpCode.Code == Code.Nop) resume = resume.Next;
        if (!Reload(resume, Local(load))) return false;
        var task = resume.Next;
        if (!local)
        {
            if (task.OpCode.Code != Code.Ldfld || task.Operand != field) return false;
            task = task.Next;
        }
        if (!ThreadMember(task, $"{TaskType}`1<!0> {IntSource}::get_Task()") ||
            !ThreadMember(task.Next, ReadThreadResult) || !StraightLine(create, task.Next, region, targets))
            return false;
        steps.UnionWith([run, wait, task, task.Next]);
        return true;
    }

    // VerifyRequestJoin already checks WaitDone down to RunUntil and Park.
    // Both public waits must enter that path before observing a result.
    static void VerifyThreadJoins(ModuleDefinition module, List<string> signatures)
    {
        const string tasks = "System.Threading.Tasks.";
        const string pool = "WorkerThreads";
        const string inbox = "ThreadInbox";
        const string source = tasks + "ThreadCompletion";
        static ToolFailure Invalid(string member) =>
            new("temporary-contracts", $"Cannot verify thread completion through {member}.");

        Op[] Check(string type, string name, params string[] calls)
        {
            var method = module.GetType(type)?.Methods.SingleOrDefault(m => m.Name == name);
            if (method is not { HasBody: true } || method.Body.HasExceptionHandlers ||
                method.Body.Instructions.Any(i => i.OpCode.Code is Code.Stind_Ref or Code.Stelem_Ref or Code.Calli ||
                    i.OpCode.Code == Code.Stsfld && i.Operand is not FieldDefinition
                        { DeclaringType.FullName: "Arena/QueuedWork", Name: "s_threadCalls" } ||
                    i.OpCode.Code == Code.Stfld && i.Operand is FieldReference f &&
                        f.FieldType.MetadataType is MetadataType.Object or MetadataType.Class or MetadataType.GenericInstance &&
                        f.DeclaringType.GetElementType() != method.DeclaringType &&
                        f is not { DeclaringType.FullName: "ThreadInbox/Node", Name: "Source" } and
                            not { DeclaringType.FullName: "WorkerThreads/Job", Name: "Work" }) ||
                !method.Body.Instructions.Select(i => i.Operand).OfType<MethodReference>()
                    .Select(c => c.Name).SequenceEqual(calls))
                throw Invalid(type + "." + name);
            return method.Body.Instructions.ToArray();
        }

        var wait = Check(TaskType, "Wait", "WaitDone", "ThrowIfFailed");
        var read = Check(TaskType + "`1", "get_Result", "Wait");
        if (wait is not [{ OpCode.Code: Code.Ldarg_0 }, { OpCode.Code: Code.Call,
                Operand: MethodDefinition { FullName: "System.Void System.Threading.Tasks.Task::WaitDone()" } },
                { OpCode.Code: Code.Ldarg_0 }, { OpCode.Code: Code.Call }, { OpCode.Code: Code.Ret }] ||
            read is not [{ OpCode.Code: Code.Ldarg_0 }, { OpCode.Code: Code.Call,
                Operand: MethodDefinition { FullName: "System.Void System.Threading.Tasks.Task::Wait()" } },
                { OpCode.Code: Code.Ldarg_0 }, { OpCode.Code: Code.Ldfld, Operand: FieldReference { Name: "_result" } },
                { OpCode.Code: Code.Ret }]) throw Invalid("Task.Wait");

        // The task handed to the caller must be the job given to the pool.
        var entries = module.GetType(TaskType).Methods.Where(m => m.Name == "RunOnThread").ToArray();
        foreach (var kind in new[] { tasks + "ThreadCall`1", tasks + "ThreadAction" })
        {
            bool generic = kind.EndsWith("`1", StringComparison.Ordinal);
            var start = entries.SingleOrDefault(m => m.HasGenericParameters == generic && m.Parameters.Count == 1);
            var queue = entries.SingleOrDefault(m => m.HasGenericParameters == generic && m.Parameters.Count == 2);
            var job = module.GetType(kind);
            if (job?.IsSealed != true || job.Methods.Any(m => m.HasOverrides) ||
                start?.Body?.Instructions is not [{ OpCode.Code: Code.Ldarg_0 }, { OpCode.Code: Code.Ldloca_S },
                    { OpCode.Code: Code.Initobj }, { OpCode.Code: Code.Ldloc_0 },
                    { OpCode.Code: Code.Call, Operand: MethodReference dispatch }, { OpCode.Code: Code.Ret }] ||
                dispatch.GetElementMethod() != queue || queue?.Body?.Instructions is not [
                    { OpCode.Code: Code.Ldarga_S }, { OpCode.Code: Code.Call },
                    { OpCode.Code: Code.Brfalse_S, Operand: Op run }, { OpCode.Code: Code.Ldarg_1 },
                    { OpCode.Code: Code.Call }, { OpCode.Code: Code.Ret }, { OpCode.Code: Code.Ldarg_0 } load,
                    { OpCode.Code: Code.Newobj, Operand: MethodReference ctor }, { OpCode.Code: Code.Dup },
                    { OpCode.Code: Code.Call, Operand: MethodDefinition { DeclaringType.FullName: pool, Name: "Run" } },
                    { OpCode.Code: Code.Ret }] || run != load || ctor.DeclaringType.GetElementType() != job)
                throw Invalid("Task.RunOnThread");
            Check(kind, ".ctor", ".ctor");
            var invoke = Check(kind, "Run", "Run");
            if (!invoke.Any(i => i.OpCode.Code == Code.Call && i.Operand is MethodReference
                { DeclaringType.FullName: "Catch" })) throw Invalid(kind);
            Check(kind, "Done", "Fail", generic ? "TrySetResult" : "Complete");
        }

        // The synchronous fallback runs before Done. With a pool, publish
        // only after Run, then unlink and free the job before completing it.
        Check(pool, "Run", "Start", "Run", "Done", "Queue");
        Check(pool, "Queue", "Flush", "AddWorker", "calloc", "FailFast", "CallsInto", "Push", "write", "Wait");
        var work = Check(pool, "Work", "Enter", "read", "TakeAll", "Reverse", "Run", "Flush", "Push", "write");
        Check("Fiber", "CheckCompletionPipe", "FailFast");
        var ready = Check(pool, "Ready", "CheckCompletionPipe", "read", "TakeAll", "Reverse", "free", "Done", "Wait");
        static bool Clears(Op[] code, string name) => code.Any(i => i.OpCode.Code == Code.Stfld &&
            i.Operand is FieldDefinition f && f.Name == name && i.Previous.OpCode.Code == Code.Ldnull &&
            i.Next.Next.Operand is MethodDefinition { Name: "free" });
        if (!work.Any(i => i.Operand is MethodDefinition { Name: "Run", DeclaringType.Name: "IThreadWork" } &&
                i.Next.Operand is MethodDefinition { FullName: "System.Void Out::Flush()" } &&
                i.Next.Next.Next.Operand is FieldDefinition { Name: "Done" } &&
                i.Next.Next.Next.Next.Next.Operand is MethodDefinition { Name: "Push" }) || !Clears(ready, "Work"))
            throw Invalid(pool);

        // A source has a second registration independent of the worker.
        // Its own task is completed by delivery after removal from the inbox.
        Check(source, ".ctor", ".ctor", "Expect", "get_Current");
        Check(source, "Claim", "CompareExchange");
        Check(source, "Post", "get_Current", "FailFast", "Read", "Deliver", "Push");
        Check(ThreadSource, ".ctor", ".ctor", ".ctor");
        Check(ThreadSource, "SetResult", "TrySetResult", "FailFast");
        Check(ThreadSource, "TrySetResult", "Claim", "Post");
        Check(ThreadSource, "Deliver", "Complete", "TrySetResult");
        Check(inbox, "Expect", "Start", "calloc", "FailFast", "Arm");
        Check(inbox, "Arm", "Wait");
        Check(inbox, "Push", "Read", "List", "CompareExchange", "NeedsWake", "__errno_location", "FailFast", "write");
        var deliver = Check(inbox, "Deliver", "Deliver", "free", "get_Canceled", "Deliver", "Wait");
        if (!module.GetType(ThreadSource).IsSealed || !Clears(deliver, "Source") ||
            Check(ThreadSource, "get_Task") is not [{ OpCode.Code: Code.Ldarg_0 },
                { OpCode.Code: Code.Ldfld, Operand: FieldReference { Name: "_task" } }, { OpCode.Code: Code.Ret }])
            throw Invalid(inbox);
        signatures.AddRange([ThreadFunction, NewThreadSource]);
    }
}
