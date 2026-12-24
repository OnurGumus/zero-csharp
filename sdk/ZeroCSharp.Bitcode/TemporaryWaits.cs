using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    const string StopToken = "System.Threading.CancellationToken";
    const string StopRegistration = StopToken + "Registration";
    const string Periodic = "System.Threading.PeriodicTimer";
    const string NewPeriodic = $"System.Void {Periodic}::.ctor(System.TimeSpan)";
    const string Tick = $"System.Boolean {Periodic}::WaitForNextTick()";
    const string PollStop = $"System.Boolean {StopToken}::get_IsCancellationRequested()";
    const string FiberYield = "System.Void Fiber::Yield()";
    const string Sleep = "System.Void Fiber::Sleep(System.Int64)";
    const string SleepUntilCanceled = $"System.Boolean Fiber::Sleep(System.Int64,{StopToken})";

    static bool MillisecondClock(MethodReference call) => !call.HasThis && FromCore(call.DeclaringType) &&
        call.FullName == "System.Int64 System.Environment::get_TickCount64()";

    // Only consume the address together with the poll. Do not grant
    // arbitrary byref access to the token or to its source.
    static bool PollCancellation(Op address, HashSet<Op> region, HashSet<Op> targets,
        Lazy<HashSet<string>> contracts) =>
        address.Operand is ParameterDefinition { ParameterType: { FullName: StopToken, Scope.Name: "BflatLib" } } &&
        address.Next is { OpCode.Code: Code.Call, Operand: MethodReference
            { FullName: PollStop, DeclaringType.Scope.Name: "BflatLib" } } poll &&
        region.Contains(poll) && !targets.Contains(poll) && contracts.Value.Contains(PollStop);

    static bool SynchronousWait(MethodReference call, Value[] args, Lazy<HashSet<string>> contracts)
    {
        if (call.HasThis && args[0].Is(TemporaryReceiver.PeriodicTimer))
        {
            if (FromCore(call.DeclaringType) && call.FullName == "System.Void System.IDisposable::Dispose()")
                return true;
            return call.DeclaringType.Scope.Name == "BflatLib" && call.FullName == Tick && contracts.Value.Contains(Tick);
        }
        return !call.HasThis && call.DeclaringType.Scope is AssemblyNameReference { Name: "BflatLib" } &&
            call.FullName is FiberYield or Sleep or SleepUntilCanceled && contracts.Value.Contains(call.FullName);
    }

    // Sleep parks the current fiber, whose allocator is restored on
    // resumption. Its only temporary reference on the caller's source
    // is the wake registration. Verify the protected sleep and removal.
    static void VerifySynchronousWaits(ModuleDefinition module, List<string> signatures)
    {
        MethodDefinition Method(string type, string signature) =>
            module.GetType(type).Methods.Single(m => m.FullName == signature);
        var sleep = Method("Fiber", SleepUntilCanceled);
        var register = sleep.Body.Instructions.Single(i => i.Operand is MethodDefinition
            { FullName: $"{StopRegistration} {StopToken}::Register(System.Action`1<System.Object>,System.Object)" });
        var store = register.Next;
        if (sleep.Body.ExceptionHandlers is not [{ HandlerType: ExceptionHandlerType.Finally } h] ||
            !store.OpCode.Name.StartsWith("stloc") || h.TryStart != store.Next ||
            h.TryEnd != h.HandlerStart ||
            Range(h.TryStart, h.TryEnd).ToArray() is not [
                { OpCode.Code: Code.Ldarg_0 },
                { OpCode.Code: Code.Call, Operand: MethodDefinition { FullName: Sleep } },
                { OpCode.Code: Code.Leave or Code.Leave_S }] ||
            Range(h.HandlerStart, h.HandlerEnd).ToArray() is not [
                { OpCode.Code: Code.Ldloca or Code.Ldloca_S } load,
                { OpCode.Code: Code.Constrained, Operand: TypeDefinition { FullName: StopRegistration } },
                { OpCode.Code: Code.Callvirt, Operand: MethodReference { FullName: "System.Void System.IDisposable::Dispose()" } },
                { OpCode.Code: Code.Endfinally }] || Local(load) != Local(store))
            throw new ToolFailure("temporary-contracts", "Cannot verify disposal of the fiber wake registration.");

        var dispose = Method(StopRegistration, $"System.Void {StopRegistration}::Dispose()");
        var unregister = Method(StopRegistration, $"System.Boolean {StopRegistration}::Unregister()");
        var unlink = Method(StopToken + "Source", $"System.Void {StopToken}Source::Unlink(System.Threading.Registration)");
        var tokenRegister = (MethodDefinition)register.Operand;
        var sourceRegister = Method(StopToken + "Source",
            "System.Threading.Registration System.Threading.CancellationTokenSource::Register(System.Action,System.Action`1<System.Object>,System.Object)");
        var link = Method(StopToken + "Source", $"System.Void {StopToken}Source::Link(System.Threading.Registration)");
        if (!tokenRegister.Body.Instructions.Any(i => i.Operand == sourceRegister) ||
            !sourceRegister.Body.Instructions.Any(i => i.Operand == link) ||
            tokenRegister.Body.Instructions.Concat(sourceRegister.Body.Instructions).Any(i => i.OpCode.Code == Code.Stfld) ||
            !Stores(link, "Removed", "Previous", "Next", "Previous", "_callbacks"))
            throw new ToolFailure("temporary-contracts", "Cannot verify cancellation callback registration.");

        static bool Stores(MethodDefinition method, params string[] fields) =>
            method.Body.Instructions.Where(i => i.OpCode.Code == Code.Stfld)
                .Select(i => ((FieldReference)i.Operand).Name).SequenceEqual(fields);

        // Either Unregister exits because this node is absent or removed,
        // or it calls Unlink. Check the two branches around the list head
        // and the branch that skips the update of a missing successor.
        var u = unregister.Body.Instructions;
        var list = unlink.Body.Instructions;
        if (dispose.Body.Instructions is not [{ OpCode.Code: Code.Ldarg_0 },
            { OpCode.Code: Code.Call } remove, { OpCode.Code: Code.Pop }, { OpCode.Code: Code.Ret }] ||
            remove.Operand != unregister ||
            u.Count != 17 || u[2].OpCode.Code != Code.Brfalse_S || u[2].Operand != u[7] ||
            u[5].Operand is not FieldDefinition { Name: "Removed" } ||
            u[6].OpCode.Code != Code.Brfalse_S || u[6].Operand != u[9] ||
            u[14].OpCode.Code != Code.Callvirt || u[14].Operand != unlink ||
            list.Count != 33 || list[2].OpCode.Code != Code.Brfalse_S || list[2].Operand != list[9] ||
            list[8].OpCode.Code != Code.Br_S || list[8].Operand != list[13] ||
            list[15].OpCode.Code != Code.Brfalse_S || list[15].Operand != list[21] ||
            !list.Where(i => i.OpCode.Code == Code.Ldfld).Select(i => ((FieldReference)i.Operand).Name)
                .SequenceEqual(["Previous", "Previous", "Next", "Next", "Next", "Next", "Previous"]) ||
            !Stores(unlink, "Next", "_callbacks", "Previous", "Previous", "Next", "Removed"))
            throw new ToolFailure("temporary-contracts", "Cannot verify cancellation callback removal.");

        // Only the default clock and the synchronous tick are admitted.
        // A custom provider can retain a timer. A pending async tick can
        // outlive the scope even when its ValueTask is discarded.
        var timer = module.GetType(Periodic);
        var create = Method(Periodic, NewPeriodic);
        if (!timer.IsSealed || create.Body.Instructions is not [
            { OpCode.Code: Code.Ldarg_0 }, { Operand: MethodReference { FullName: "System.Void System.Object::.ctor()" } },
            { OpCode.Code: Code.Ldarg_0 }, { OpCode.Code: Code.Ldarg_1 },
            { Operand: MethodDefinition { Name: "set_Period" } }, { OpCode.Code: Code.Ret }])
            throw new ToolFailure("temporary-contracts", "Cannot verify the default periodic timer.");

        foreach (var method in new[] { sleep, Method("Fiber", Sleep), tokenRegister, sourceRegister, link,
            module.GetType("System.Threading.Registration").Methods.Single(m => m.IsConstructor && !m.IsStatic),
            Method(StopRegistration, $"System.Void {StopRegistration}::.ctor(System.Threading.Registration)"),
            dispose, unregister, unlink, Method(StopToken, PollStop), create, Method(Periodic, Tick),
            Method(Periodic, $"System.Void {Periodic}::Dispose()"), timer.Methods.Single(m => m.Name == "set_Period") })
        foreach (var op in method.Body.Instructions)
            if (op.OpCode.Code is Code.Stsfld or Code.Stelem_Ref or Code.Stind_Ref or Code.Ldftn or Code.Ldvirtftn ||
                op.OpCode.Code == Code.Stfld && op.Operand is FieldReference { Name: "_provider" })
                throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {method.FullName} at {op}");
        signatures.AddRange([Sleep, SleepUntilCanceled, PollStop, NewPeriodic, Tick]);
    }
}
