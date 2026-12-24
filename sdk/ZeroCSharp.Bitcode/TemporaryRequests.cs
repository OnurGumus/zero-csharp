using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    const string LocalHandler = "Temporary/AsyncHandler";
    const string NewHandler = "System.Void Temporary/AsyncHandler::.ctor(System.Func`2<System.Int32,System.Threading.Tasks.Task`1<System.Int32>>)";
    const string StartRequest = "System.Threading.Tasks.ValueTask`1<System.Int32> Temporary/AsyncHandler::RunAsync(System.Int32,System.Threading.CancellationToken)";
    const string RequestResult = "!0 System.Threading.Tasks.ValueTask`1<System.Int32>::get_Result()";

    // Roslyn materializes the optional token in a zeroed local. Fsc can
    // read an initialized local without emitting initobj.
    static bool DefaultRequestToken(Op address, HashSet<Op> region, HashSet<Op> targets) =>
        address.Operand is VariableDefinition { VariableType: { Scope.Name: "BflatLib", FullName: StopToken } } &&
        address.Next is { OpCode.Code: Code.Initobj, Operand: TypeReference
            { FullName: StopToken, Scope.Name: "BflatLib" }, Next: { } load } zero &&
        region.Contains(zero) && !targets.Contains(zero) && region.Contains(load) && !targets.Contains(load) &&
        load.OpCode.Code is Code.Ldloc or Code.Ldloc_S or >= Code.Ldloc_0 and <= Code.Ldloc_3 &&
        Local(load) == Local(address) && load.Next?.Operand is MethodReference { FullName: StartRequest };

    // The handler's signal and any error copied out of its private arena
    // belong to the enclosing scope. Treat start and Result as one operation.
    // No exit, branch, extra use of the spill or call may intervene.
    static Op? JoinedRequest(MethodDefinition method, Op start, Value handler, HashSet<Op> region,
        HashSet<Op> targets, Lazy<HashSet<string>> contracts)
    {
        if (!handler.Is(TemporaryReceiver.AsyncHandler) || !contracts.Value.Contains(StartRequest) ||
            start.Next is not { } store || !StoreLocal(store))
            return null;

        // Roslyn reuses the same spill for consecutive requests. Each store
        // must have its own immediate read, with no other use of that slot.
        int slot = Local(store);
        Op? address = null;
        foreach (var i in method.Body.Instructions)
        {
            if (Local(i) != slot || i == address) continue;
            if (!StoreLocal(i) || i.Previous is not { OpCode.Code: Code.Call or Code.Callvirt,
                    Operand: MethodReference { HasThis: true, DeclaringType.Scope.Name: "BflatLib",
                        FullName: StartRequest } } call ||
                !region.Contains(call) || !region.Contains(i) || targets.Contains(i) ||
                i.Next is not { OpCode.Code: Code.Ldloca or Code.Ldloca_S, Next: { OpCode.Code: Code.Call,
                    Operand: MethodReference { HasThis: true, DeclaringType.Scope.Name: "BflatLib",
                        FullName: RequestResult } } read } load || Local(load) != slot ||
                !region.Contains(load) || targets.Contains(load) || !region.Contains(read) || targets.Contains(read))
                return null;
            address = load;
        }
        return store.Next.Next;
    }

    // Check the library behind the contract too. A signal returned before
    // the work finishes would leave a continuation pointing into the scope.
    static void VerifyRequestJoin(ModuleDefinition module, List<string> signatures)
    {
        var handler = module.GetType(LocalHandler);
        var round = module.GetType(LocalHandler + "/Round");
        var ctor = handler.Methods.Single(m => m.FullName == NewHandler);
        var roundCtor = round.Methods.Single(m => m.IsConstructor && !m.IsStatic);
        var signal = round.Fields.Single(f => f.Name == "_signal");
        var run = handler.Methods.Single(m => m.FullName == StartRequest);
        var start = round.Methods.Single(m => m.Name == "Start");
        var resume = round.Methods.Single(m => m.Name == "Resume");
        var finish = round.Methods.Single(m => m.Name == "Finish");
        var valueTask = module.GetType("System.Threading.Tasks.ValueTask`1");
        var wrap = valueTask.Methods.Single(m => m.IsConstructor &&
            m.Parameters is [{ ParameterType.FullName: "System.Threading.Tasks.Task`1<TResult>" }]);
        var result = valueTask.Methods.Single(m => m.Name == "get_Result");
        var wait = module.GetType(TaskType).Methods.Single(m => m.Name == "WaitDone");
        static string[] Calls(MethodDefinition m) => m.Body.Instructions
            .Where(i => i.OpCode.Code is Code.Call or Code.Callvirt)
            .Select(i => ((MethodReference)i.Operand).Name).ToArray();
        // Wait on the round's reusable signal. The body task can finish
        // before helper tasks and before Finish has reclaimed the arena.
        if (Calls(ctor) is not [".ctor", "get_CheckedBuild", "FailFast", "ThrowIfNull"] ||
            ctor.Body.Instructions is not [{ OpCode.Code: Code.Ldarg_0 }, { OpCode.Code: Code.Ldnull },
                { OpCode.Code: Code.Newobj } create, { OpCode.Code: Code.Stfld, Operand: FieldDefinition { Name: "_round" } }, ..] ||
            create.Operand != roundCtor ||
            roundCtor.Body.Instructions is not [.., { OpCode.Code: Code.Newobj }, { OpCode.Code: Code.Dup },
                { OpCode.Code: Code.Ldarg_1 }, { OpCode.Code: Code.Ldnull }, { OpCode.Code: Code.Ceq },
                { OpCode.Code: Code.Stfld, Operand: FieldDefinition { Name: "Reusable" } },
                { OpCode.Code: Code.Stfld } save, { OpCode.Code: Code.Ret }] || save.Operand != signal ||
            start.Body.Instructions.Where(i => i.OpCode.Code == Code.Ret).Any(i =>
                i.Previous is not { OpCode.Code: Code.Ldfld, Previous.OpCode.Code: Code.Ldarg_0 } ||
                i.Previous.Operand != signal) ||
            wrap.Body.Instructions is not [
                { OpCode.Code: Code.Ldarg_0 }, { OpCode.Code: Code.Ldarg_1 },
                { OpCode.Code: Code.Stfld, Operand: FieldReference { Name: "_task" } },
                { OpCode.Code: Code.Ldarg_0 }, { OpCode.Code: Code.Ldflda, Operand: FieldReference { Name: "_result" } },
                { OpCode.Code: Code.Initobj }, { OpCode.Code: Code.Ldarg_0 }, { OpCode.Code: Code.Ldarg_1 },
                { OpCode.Code: Code.Ldfld, Operand: FieldReference { Name: "Version" } },
                { OpCode.Code: Code.Stfld, Operand: FieldReference { Name: "_version" } }, { OpCode.Code: Code.Ret }])
            throw new ToolFailure("temporary-contracts", "Cannot verify async handler signal.");

        var poll = resume.Body.Instructions;
        if (!handler.IsSealed || !round.IsSealed || !resume.IsVirtual || resume.IsNewSlot ||
            run.Body.Instructions is not [
                { OpCode.Code: Code.Ldarg_0 }, { OpCode.Code: Code.Ldfld, Operand: FieldDefinition { Name: "_round" } },
                { OpCode.Code: Code.Ldarg_1 }, { OpCode.Code: Code.Ldarg_0 },
                { OpCode.Code: Code.Ldfld, Operand: FieldDefinition { Name: "_body" } },
                { OpCode.Code: Code.Ldarg_2 }, { OpCode.Code: Code.Callvirt } dispatch,
                { OpCode.Code: Code.Newobj, Operand: MethodReference { FullName:
                    "System.Void System.Threading.Tasks.ValueTask`1<System.Int32>::.ctor(System.Threading.Tasks.Task`1<TResult>)" } }, { OpCode.Code: Code.Ret }] ||
            dispatch.Operand != start ||
            Calls(start) is not ["get_Current", "get_IsCancellationRequested", "Reset", "Complete",
                "TakeAsync", "Reset", "AllocateObjectsHere", "BeginRequest", "Run", "Dispose", "Resume"] ||
            Calls(resume) is not ["get_IsCompleted", "AddObserver", "PendingRequestTask", "AddObserver",
                "Finish", "Finish", "get_Failure", "Finish"] ||
            poll.Count < 23 || poll[4].OpCode.Code is not (Code.Brfalse or Code.Brfalse_S) ||
            poll[4].Operand != poll[12] || poll[7].OpCode.Code is not (Code.Brtrue or Code.Brtrue_S) ||
            poll[7].Operand != poll[12] || poll[11].OpCode.Code != Code.Ret ||
            poll[17].OpCode.Code is not (Code.Brfalse or Code.Brfalse_S) ||
            poll[17].Operand != poll[22] || poll[21].OpCode.Code != Code.Ret ||
            Calls(finish) is not [_, "CurrentAllocator", "SetAllocator", "PromoteTemporary", "SetAllocator",
                .., "ReturnAsync", "Fail", "Complete", "TrySetResult"])
            throw new ToolFailure("temporary-contracts", "Cannot verify async handler completion.");

        // The reusable signal waits before observing failure or releasing
        // its storage. WaitDone runs the scheduler or parks the calling fiber.
        var get = result.Body.Instructions;
        var block = wait.Body.Instructions;
        if (Calls(result) is not ["get_Result", "CheckVersion", "WaitDone", "get_Failure", "Release"] ||
            get.Count < 22 || get[2].OpCode.Code is not (Code.Brtrue or Code.Brtrue_S) ||
            get[2].Operand != get[6] || get[8].Operand is not FieldDefinition { Name: "Reusable" } ||
            get[9].OpCode.Code is not (Code.Brtrue or Code.Brtrue_S) ||
            get[9].Operand != get[14] || get[21].Operand != wait ||
            get.Skip(14).Take(7).Any(i => i.OpCode.FlowControl is FlowControl.Return or FlowControl.Branch or FlowControl.Cond_Branch) ||
            Calls(wait) is not ["IsWasi", "get_CurrentRecord", "RunUntil", "Joins", "Park"] ||
            block.Count < 21 || block[1].Operand is not FieldDefinition { Name: "_completed" } ||
            block[2].OpCode.Code is not (Code.Brfalse or Code.Brfalse_S) || block[2].Operand != block[4] ||
            block[5].OpCode.Code is not (Code.Brfalse or Code.Brfalse_S) || block[5].Operand != block[9] ||
            block[14].OpCode.Code is not (Code.Bne_Un or Code.Bne_Un_S) || block[14].Operand != block[18] ||
            block[16].Operand is not MethodDefinition { FullName: "System.Void Fiber::RunUntil(System.Threading.Tasks.Task)" } ||
            block[^3].Operand is not MethodDefinition { FullName: "System.Boolean Fiber::Park(System.String)" } ||
            !block.Where(i => i.OpCode.Code == Code.Ret).SequenceEqual([block[3], block[17], block[^1]]) ||
            block.Any(i => i.Operand is Op target && target.OpCode.Code == Code.Ret))
            throw new ToolFailure("temporary-contracts", "Cannot verify synchronous wait for a handler result.");
        foreach (var m in new[] { ctor, roundCtor, run, start, resume, finish, wrap, result, wait })
        foreach (var i in m.Body.Instructions)
            if (i.OpCode.Code is Code.Stsfld or Code.Stind_Ref or Code.Stelem_Ref or Code.Calli)
                throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {m.FullName} at {i}");
        signatures.AddRange([NewHandler, StartRequest]);
    }
}
