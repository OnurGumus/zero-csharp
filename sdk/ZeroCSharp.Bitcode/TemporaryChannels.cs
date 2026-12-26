using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    const string FiberRun = "System.Void Fiber::Run()";
    const string FiberSpawn = "System.Int32 Fiber::Spawn(TState,System.Action`1<TState>,System.Int32)";
    const string NewChannel = "System.Void FiberChannel`1<System.Int32>::.ctor(System.Int32)";
    const string ReceiveInt = "System.Boolean FiberChannel`1<System.Int32>::Receive(!0&)";
    const string SendInt = "System.Void FiberChannel`1<System.Int32>::Send(!0)";
    const string CloseChannel = "System.Void FiberChannel`1<System.Int32>::Close()";
    const string NewPipe = "System.Void Pipe::.ctor(Arena,System.Int32)";
    const string AsPipeStream = "System.IO.Stream Pipe::AsStream()";
    const string ReadPipe = $"System.Int32 Pipe::Read({WriteBytes})";
    const string WritePipe = "System.Boolean Pipe::Write(System.String)";
    const string ClosePipe = "System.Void Pipe::Close()";

    static bool ChannelConstructor(MethodReference ctor, Value[] init, Lazy<HashSet<string>> contracts) =>
        ctor.DeclaringType.Scope.Name == "BflatLib" &&
        (ctor.FullName == NewChannel || ctor.FullName == NewPipe && init[1].Receiver == TemporaryReceiver.WorkArena) &&
        contracts.Value.Contains(ctor.FullName);

    // These sealed types can be borrowed. They transfer only integers or
    // copied bytes. In particular, never grant Send for a reference type.
    static Value? ChannelCall(MethodReference call, Lazy<HashSet<string>> contracts, Value fresh)
    {
        if (!call.HasThis || call.DeclaringType.Scope.Name != "BflatLib" ||
            call.FullName is not (SendInt or CloseChannel or AsPipeStream or ReadPipe or WritePipe or ClosePipe) ||
            !contracts.Value.Contains(call.FullName)) return null;
        return call.FullName == AsPipeStream ? fresh with { Receiver = TemporaryReceiver.Stream } : default(Value);
    }

    static bool ChannelReceive(Op address, HashSet<Op> region, HashSet<Op> targets, Lazy<HashSet<string>> contracts) =>
        address.Operand is VariableDefinition { VariableType.MetadataType: MetadataType.Int32 } &&
        address.Next is { OpCode.Code: Code.Callvirt or Code.Call,
            Operand: MethodReference { HasThis: true, FullName: ReceiveInt, DeclaringType.Scope.Name: "BflatLib" } } call &&
        region.Contains(call) && !targets.Contains(call) && contracts.Value.Contains(ReceiveInt);

    static bool SpawnSite(Op op) => op.OpCode.Code == Code.Call &&
        op.Operand is GenericInstanceMethod { HasThis: false, DeclaringType.Scope.Name: "BflatLib",
            DeclaringType.FullName: "Fiber", Name: "Spawn", GenericArguments.Count: 1,
            ReturnType.MetadataType: MetadataType.Int32 } spawn &&
        Takes(spawn, "!!0", "System.Action`1<!!0>", "System.Int32");

    // Cecil can read separate TypeSpec instances for the same closed
    // channel in the Spawn argument and the worker signature.
    static bool SameFiberState(TypeReference state, TypeReference parameter)
    {
        static bool IntChannel(TypeReference t) => t is GenericInstanceType
            { ElementType: { Scope.Name: "BflatLib", FullName: "FiberChannel`1" },
              GenericArguments: [{ MetadataType: MetadataType.Int32 } n] } && FromCore(n);
        return state == parameter || IntChannel(state) && IntChannel(parameter);
    }

    // Between a spawn and its join, allow only discarding the id (F#
    // spills it), loading the next pair of locals and spawning again.
    // No branch, arbitrary call, allocation or exit can skip the join.
    static bool JoinedFibers(MethodDefinition method, Op op, Value[] inputs, HashSet<Op> region,
        HashSet<Op> targets, Lazy<HashSet<string>> contracts)
    {
        bool Run(Op i) => i.OpCode.Code == Code.Call && i.Operand is MethodReference
            { HasThis: false, FullName: FiberRun, DeclaringType.Scope.Name: "BflatLib" };
        bool Setup(Op i) => StoreLocal(i) || i.OpCode.Code is Code.Nop or Code.Pop or Code.Ldc_I4_0 or
            Code.Ldloc or Code.Ldloc_S or >= Code.Ldloc_0 and <= Code.Ldloc_3;
        if (Run(op))
        {
            var previous = op.Previous;
            while (region.Contains(previous) && Setup(previous) && !targets.Contains(previous))
                previous = previous.Previous;
            return !targets.Contains(op) && region.Contains(previous) && SpawnSite(previous) && contracts.Value.Contains(FiberRun);
        }
        if (!SpawnSite(op)) return false;
        if (!contracts.Value.Contains(FiberSpawn) || !contracts.Value.Contains(FiberRun) ||
            !inputs[0].IsAllocation || !inputs[1].IsAllocation ||
            inputs[1].Function is not { Target: { IsStatic: true, HasBody: true, Parameters.Count: 1,
                ReturnType.MetadataType: MetadataType.Void } target } ||
            !SameFiberState(((GenericInstanceMethod)op.Operand).GenericArguments[0], target.Parameters[0].ParameterType))
            throw Unknown(method, op, "Fiber.Spawn without local state and a known static worker");

        for (var i = op.Next; ; i = i.Next)
        {
            if (!region.Contains(i) || targets.Contains(i)) throw Unknown(method, op, "an unjoined Fiber.Spawn");
            if (Run(i) || SpawnSite(i)) break; // each subsequent spawn is checked in turn
            if (!Setup(i))
                throw Unknown(method, op, "Fiber.Spawn without an immediate Fiber.Run");
        }

        // A worker borrows the parent state. It may neither publish that
        // state nor put objects from its own shorter scope into the parent.
        var state = inputs[0].Read();
        // F# can emit a static Invoke stub for Action<T>(worker). Follow
        // only an unchanged argument with no additional work on either end.
        if (!target.Body.HasExceptionHandlers && target.Body.Instructions
            .Where(i => i.OpCode.Code != Code.Nop).ToArray() is [
                { OpCode.Code: Code.Ldarg_0 },
                { OpCode.Code: Code.Call, Operand: MethodDefinition { IsStatic: true,
                    HasBody: true, Body.HasExceptionHandlers: true, Parameters.Count: 1,
                    ReturnType.MetadataType: MetadataType.Void } forwarded },
                { OpCode.Code: Code.Ret }] && SameFiberState(forwarded.Parameters[0].ParameterType, target.Parameters[0].ParameterType))
            target = forwarded;
        if (!target.Body.HasExceptionHandlers)
            Apply(method, op, inputs[1], [state], 0, contracts);
        else if (target.Body.Instructions.FirstOrDefault(i => i.OpCode.Code != Code.Nop) is
            { OpCode.Code: Code.Call, Operand: MethodReference { FullName: "Temporary/Scope Temporary::Open()",
                DeclaringType.Scope.Name: "BflatLib" } } open)
            CheckUsing(target, open, contracts, [state]);
        else throw Unknown(method, op, "a worker with code outside its temporary scope");
        return true;
    }

    static void VerifyFiberGroup(ModuleDefinition module, List<string> signatures)
    {
        var fiber = module.GetType("Fiber");
        MethodDefinition Method(string name) => fiber.Methods.Single(m => m.Name == name);
        var spawn = Method("Spawn");
        var start = Method("StartFiber");
        var entry = Method("Entry");
        var run = Method("Run");
        var until = Method("RunUntil");
        var invoke = module.GetType("Fiber/Runner`1").Methods.Single(m => m.Name == "Run");
        bool Counts(MethodDefinition method, Code change) => method.Body.Instructions.Any(i =>
            i.OpCode.Code == Code.Ldflda && i.Operand is FieldDefinition { FullName: "System.Int32 Fiber/Scheduler::Live" } &&
            i.Next is { OpCode.Code: Code.Dup, Next: { OpCode.Code: Code.Ldind_I4,
                Next: { OpCode.Code: Code.Ldc_I4_1, Next: { OpCode.Code: var code, Next.OpCode.Code: Code.Stind_I4 } } } }
                && code == change);
        if (spawn.FullName != FiberSpawn || spawn.Body.Instructions is not [
                { OpCode.Code: Code.Ldarg_0 }, { OpCode.Code: Code.Ldarg_1 }, { OpCode.Code: Code.Ldarg_2 },
                { OpCode.Code: Code.Ldc_I4_1 }, { OpCode.Code: Code.Call, Operand: GenericInstanceMethod dispatch },
                { OpCode.Code: Code.Ret }] || dispatch.ElementMethod != start ||
            !Counts(start, Code.Add) || !Counts(entry, Code.Sub) ||
            start.Body.Instructions.Count(i => i.OpCode.Code is Code.Ldarg_0 or Code.Ldarg_1) != 2 ||
            !start.Body.Instructions.Any(i => i.OpCode.Code == Code.Stobj &&
                i.Previous.OpCode.Code == Code.Ldarg_0 &&
                i.Previous.Previous.Operand is FieldDefinition { FullName: "System.Void* Fiber/Record::State" }) ||
            !start.Body.Instructions.Any(i => i.Operand is FieldDefinition { FullName: "System.Object Fiber/Record::Body" }
                && i.OpCode.Code == Code.Stfld && i.Previous.OpCode.Code == Code.Ldarg_1) ||
            !start.Body.Instructions.Any(i => i.Operand == Method("Enqueue")) ||
            !entry.Body.Instructions.Any(i => i.OpCode.Code == Code.Callvirt &&
                i.Operand is MethodReference { FullName: "System.Void Fiber/Runner::Run(Fiber/Record*)" }) ||
            !invoke.Body.Instructions.Any(i => i.Operand is MethodReference
                { FullName: "System.Void System.Action`1<TState>::Invoke(!0)" }) ||
            run.FullName != FiberRun || run.Body.Instructions is not [
                { OpCode.Code: Code.Ldnull }, { OpCode.Code: Code.Call } call, { OpCode.Code: Code.Ret }] ||
            call.Operand != until)
            throw new ToolFailure("temporary-contracts", "Cannot verify Fiber.Spawn and Fiber.Run dispatch.");

        // Run passes null. In that case Live > 0 must go back to the
        // scheduler and cannot take the early return used by task waits.
        var loop = until.Body.Instructions;
        var live = loop.SingleOrDefault(i => i.Operand is FieldDefinition { FullName: "System.Int32 Fiber/Scheduler::Live" });
        if (live == null || loop.Count(i => i.OpCode.Code == Code.Ret) != 1 ||
            live.Next is not { OpCode.Code: Code.Ldc_I4_0, Next: { OpCode.Code: Code.Ble_S or Code.Ble,
                Next: { OpCode.Code: Code.Ldarg_0, Next: { OpCode.Code: Code.Brfalse or Code.Brfalse_S, Operand: Op again } } } } ||
            again.Next.Operand != Method("Dequeue") || again.Offset >= live.Offset ||
            loop.Any(i => i.Offset < live.Offset && (i.Operand is Op jump && jump.Offset > live.Offset ||
                i.Operand is Op[] jumps && jumps.Any(j => j.Offset > live.Offset))) ||
            !entry.Body.Instructions.Any(i => i.OpCode.Code == Code.Stfld &&
                i.Operand is FieldDefinition { FullName: "System.Object Fiber/Record::Body" } && i.Previous.OpCode.Code == Code.Ldnull))
            throw new ToolFailure("temporary-contracts", "Cannot verify that Fiber.Run waits for every fiber.");

        // Yield requeues the current record and switches back to the
        // scheduler. It must not register a callback or start another task.
        var giveTurn = Method("Yield");
        if (giveTurn.FullName != FiberYield || !giveTurn.IsStatic || giveTurn.Body.HasExceptionHandlers ||
            giveTurn.Body.Instructions is not [
                { OpCode.Code: Code.Call } scheduler, { OpCode.Code: Code.Stloc_0 },
                { OpCode.Code: Code.Ldloc_0 }, { OpCode.Code: Code.Ldfld,
                    Operand: FieldDefinition { FullName: "Fiber/Record* Fiber/Scheduler::Current" } },
                { OpCode.Code: Code.Stloc_1 }, { OpCode.Code: Code.Ldloc_1 },
                { OpCode.Code: Code.Ldc_I4_0 }, { OpCode.Code: Code.Conv_U },
                { OpCode.Code: Code.Bne_Un_S or Code.Bne_Un } active, { OpCode.Code: Code.Ret },
                { OpCode.Code: Code.Ldloc_0 } resume, { OpCode.Code: Code.Ldloc_1 }, { OpCode.Code: Code.Call } enqueue,
                { OpCode.Code: Code.Ldloc_0 }, { OpCode.Code: Code.Ldloc_1 }, { OpCode.Code: Code.Call } suspend,
                { OpCode.Code: Code.Ret }] || scheduler.Operand != Method("get_This") || active.Operand != resume ||
            enqueue.Operand != Method("Enqueue") || suspend.Operand != Method("SwitchToScheduler"))
            throw new ToolFailure("temporary-contracts", "Cannot verify Fiber.Yield.");

        var pipe = module.GetType("Pipe");
        var stream = module.GetType("PipeStream");
        var channel = module.GetType("FiberChannel`1");
        if (!pipe.IsSealed || !stream.IsSealed || !channel.IsSealed || stream.BaseType.FullName != StreamType ||
            stream.Methods.Any(m => m.HasOverrides || m.Name == "CopyTo") ||
            pipe.Methods.Single(m => m.FullName == AsPipeStream).Body.Instructions is not [
                { OpCode.Code: Code.Ldarg_0 }, { OpCode.Code: Code.Newobj, Operand: MethodDefinition
                    { FullName: "System.Void PipeStream::.ctor(Pipe)" } }, { OpCode.Code: Code.Ret }])
            throw new ToolFailure("temporary-contracts", "Cannot verify channel and pipe dispatch.");

        foreach (var method in pipe.Methods.Concat(stream.Methods).Concat(channel.Methods)
            .Where(m => !m.IsConstructor || !m.IsStatic).Concat([start, entry, invoke, until]))
        foreach (var i in method.Body.Instructions)
            if (i.OpCode.Code == Code.Stfld && i.Operand is FieldReference field &&
                (method.DeclaringType == pipe || method.DeclaringType == stream || method.DeclaringType == channel) &&
                !field.FieldType.IsValueType && !field.FieldType.IsPointer &&
                !(method.IsConstructor && field.Name is "_pipe" or "_async" or "_items") ||
                i.OpCode.Code is Code.Stind_Ref or Code.Stelem_Ref or Code.Ldvirtftn ||
                i.OpCode.Code == Code.Stsfld && !(method == start && i.Operand is FieldDefinition { Name: "s_yield" } &&
                    i.Previous.OpCode.Code == Code.Ldftn && i.Previous.Operand == Method("Yield")))
                throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {method.FullName} at {i}");
        signatures.AddRange([FiberSpawn, FiberRun, FiberYield, NewChannel, ReceiveInt, SendInt, CloseChannel,
            NewPipe, AsPipeStream, ReadPipe, WritePipe, ClosePipe]);
    }
}
