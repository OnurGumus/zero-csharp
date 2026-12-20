using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    // Only the SDK's sealed client, with its fully buffered overloads.
    // HttpConnection owns the socket, TLS and pipe storage. CookieContainer
    // copies retained bytes into its own slots. A response or body, however,
    // belongs to the current request. Never treat a stream lease this way.
    const string HttpAssembly = "ZeroCSharp.Http";
    const string Client = "System.Net.Http.HttpClient";
    const string Response = "System.Net.Http.HttpResponseMessage";

    static bool HttpStatus(MethodReference call) =>
        call is { HasThis: true, HasParameters: false, DeclaringType.Scope.Name: HttpAssembly,
            DeclaringType.FullName: Response } &&
        (call.Name == "get_StatusCode" && call.ReturnType is
            { Scope.Name: HttpAssembly, FullName: "System.Net.HttpStatusCode" } ||
         call.Name == "get_IsSuccessStatusCode" && call.ReturnType.MetadataType == MetadataType.Boolean);

    static bool BufferedGet(MethodReference call, bool asynchronous)
    {
        if (!call.HasThis || call.DeclaringType.Scope.Name != HttpAssembly ||
            call.DeclaringType.FullName != Client || call.Parameters.Count != (asynchronous ? 2 : 1) ||
            call.Parameters[0].ParameterType.MetadataType != MetadataType.String) return false;
        var result = call.ReturnType;
        if (asynchronous)
        {
            if (call.Parameters[1].ParameterType is not
                    { FullName: "System.Threading.CancellationToken", Scope.Name: "BflatLib" } ||
                result is not GenericInstanceType { Scope.Name: "BflatLib",
                    ElementType.FullName: "System.Threading.Tasks.Task`1" } task) return false;
            result = task.GenericArguments[0];
        }
        return (call.Name, asynchronous) switch
        {
            ("Get", false) or ("GetAsync", true) =>
                result is { Scope.Name: HttpAssembly, FullName: Response },
            ("GetString", false) or ("GetStringAsync", true) =>
                result.MetadataType == MetadataType.String,
            ("GetByteArray", false) or ("GetByteArrayAsync", true) =>
                result.FullName == "System.Byte[]",
            _ => false
        };
    }

    static bool HttpInput(Op load) => load.OpCode.Code == Code.Ldsfld &&
        load.Operand is FieldDefinition { IsStatic: true, IsInitOnly: true } field &&
        (field.FieldType is { Scope.Name: HttpAssembly, FullName: Client } ||
            field.FieldType.MetadataType == MetadataType.String);

    // Starting a request creates a fiber that borrows the current arena.
    // Recognize the join at the call itself. A later, unrelated await does
    // not establish that this request finished before the handler returned.
    static bool AwaitsHttp(MethodDefinition step, Op send, bool machine)
    {
        var op = send.Next;
        if (!machine)
        {
            // fsc: return task.Bind(client.GetAsync(...), continuation).
            // CheckStep also walks the continuation's constructor and Invoke.
            if (step.Name != "Invoke") return false;
            while (op.OpCode.Code == Code.Ldarg_0 && op.Next.OpCode.Code == Code.Ldfld)
                op = op.Next.Next;
            // Nothing besides copying captures may run between starting
            // the request and binding it, even in a continuation constructor.
            if (LoopConstructor(op) is not { HasBody: true } ctor ||
                ctor.DeclaringType.BaseType?.GetElementType().FullName != "Microsoft.FSharp.Core.FSharpFunc`2" ||
                ctor.Body.HasExceptionHandlers || ctor.Body.Instructions.Any(i =>
                    i.OpCode.Code is not (Code.Nop or Code.Ret or Code.Stfld or Code.Ldarg or Code.Ldarg_S or
                        >= Code.Ldarg_0 and <= Code.Ldarg_3) &&
                    !(i.OpCode.Code == Code.Call && i.Operand is MethodReference { Name: ".ctor" } baseCtor &&
                        baseCtor.DeclaringType.FullName == ctor.DeclaringType.BaseType.FullName)))
                return false;
            op = op.Next;
            if (op.OpCode.Code == Code.Tail) op = op.Next;
            return op.OpCode.Code == Code.Callvirt && op.Operand is GenericInstanceMethod
                { Name: "Bind", DeclaringType.Scope.Name: "FSharp.Control",
                  DeclaringType.FullName: TaskBuilder } && op.Next.OpCode.Code == Code.Ret;
        }

        // Roslyn: store the awaiter, test IsCompleted, then either consume
        // it immediately or register this machine on that same awaiter.
        if (op.OpCode.Code != Code.Callvirt || op.Operand is not MethodReference
            { Name: "GetAwaiter", DeclaringType.Scope.Name: "BflatLib" }) return false;
        var store = op.Next;
        int slot = Local(store);
        bool Address(Op i) => i.OpCode.Code is Code.Ldloca or Code.Ldloca_S && Local(i) == slot;
        if (slot < 0 || !store.OpCode.Name.StartsWith("stloc") || !Address(store.Next) ||
            store.Next.Next.Operand is not MethodReference { Name: "get_IsCompleted" }) return false;
        var branch = store.Next.Next.Next;
        if (branch.OpCode.Code is not (Code.Brtrue or Code.Brtrue_S) ||
            branch.Operand is not Op ready) return false;
        if (ready.OpCode.Code == Code.Ldarg_0) ready = ready.Next;
        if (!Address(ready) || ready.Next.Operand is not MethodReference { Name: "GetResult" }) return false;

        // Only state/awaiter spills are permitted before suspension. In
        // debug builds Roslyn also stores the class receiver in a local.
        for (op = branch.Next; op != null && op.Offset < ready.Offset; op = op.Next)
        {
            if (Address(op))
            {
                var register = op.Next.Next;
                if (op.Next.OpCode.Code is not (Code.Ldarg_0 or Code.Ldloca or Code.Ldloca_S) ||
                    register.OpCode.Code != Code.Call || register.Operand is not GenericInstanceMethod
                    { Name: "AwaitUnsafeOnCompleted", DeclaringType.Scope.Name: "BflatLib",
                      DeclaringType: GenericInstanceType { ElementType.FullName: "System.Runtime.CompilerServices.AsyncTaskMethodBuilder`1" } } builder ||
                    builder.GenericArguments.Count != 2 || builder.GenericArguments[1] != step.DeclaringType ||
                    builder.GenericArguments[0].FullName != step.Body.Variables[slot].VariableType.FullName) return false;
                var exit = register.Next;
                if (exit.OpCode.Code == Code.Nop) exit = exit.Next;
                return exit.OpCode.Code is Code.Leave or Code.Leave_S;
            }
            if (op.OpCode.Code is Code.Ldarg_0 or Code.Dup or Code.Stfld or Code.Ldflda or
                >= Code.Ldc_I4_0 and <= Code.Ldc_I4 or >= Code.Ldloc_0 and <= Code.Ldloc_3 or Code.Ldloc_S)
                continue;
            if (op.OpCode.Name.StartsWith("stloc") && Local(op) != slot) continue;
            return false;
        }
        return false;
    }
}
