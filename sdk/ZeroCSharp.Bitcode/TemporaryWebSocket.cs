using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    // Only the synchronous exchange owns all of these operations. Never
    // extend this contract to a caller's socket or an individual async call.
    static void VerifyWebSocket(ModuleDefinition http)
    {
        const string socket = "System.Net.WebSockets.WebSocket";
        const string join = $"System.Void {socket}::Join(System.Threading.Tasks.Task)";
        var client = http.GetType(SocketClient);
        var parent = http.GetType(socket);
        static ToolFailure Invalid(string name) =>
            new("temporary-contracts", $"Cannot verify WebSocket exchange through {name}.");

        if (client?.IsSealed != true || parent == null || client.BaseType != parent ||
            client.Methods.Any(m => m.HasOverrides))
            throw Invalid(SocketClient);

        static Op[] Check(MethodDefinition? method, params string[] calls)
        {
            if (method is not { HasBody: true } || method.Body.HasExceptionHandlers)
                throw Invalid(method?.FullName ?? SocketClient);
            var code = method.Body.Instructions;
            if (code.Any(i => i.OpCode.Code is Code.Stsfld or Code.Ldsfld or Code.Ldsflda or Code.Stind_Ref
                    or Code.Stelem_Ref or Code.Calli or Code.Ldvirtftn or Code.Cpblk or Code.Cpobj or Code.Stobj ||
                    i.OpCode.Code == Code.Stfld && (i.Operand is not FieldDefinition field ||
                        field.DeclaringType != method.DeclaringType && method.FullName != ExchangeText)) ||
                !code.Select(i => i.Operand).OfType<MethodReference>()
                    .Select(m => m.DeclaringType.Name + "." + m.Name).SequenceEqual(calls))
                throw Invalid(method.FullName);
            return code.ToArray();
        }

        var exchange = client.Methods.SingleOrDefault(m => m.IsStatic && m.FullName == ExchangeText);
        var work = exchange?.Body?.Instructions.FirstOrDefault(i => i.OpCode.Code == Code.Ldftn)?.Operand
            as MethodDefinition;
        if (work == null || work.DeclaringType.DeclaringType != client || !work.DeclaringType.IsSealed)
            throw Invalid(ExchangeText);
        var capture = work.DeclaringType.Name;
        var wrapper = Check(exchange, capture + "..ctor", "ArgumentOutOfRangeException..ctor",
            "ArgumentOutOfRangeException..ctor", "CancellationTokenSource..ctor", "ClientWebSocket..ctor",
            capture + "." + work.Name, "Action..ctor", "Catch.Run", "WebSocket.Dispose", "CancellationTokenSource.Dispose");
        // Neither normal completion nor a captured throw may bypass cleanup.
        if (wrapper is not [.., { OpCode.Code: Code.Call, Operand: MethodReference { FullName: CatchAction } },
            { OpCode.Code: Code.Stloc_1 }, { OpCode.Code: Code.Ldloc_0 },
            { OpCode.Code: Code.Ldfld, Operand: FieldDefinition { Name: "socket" } }, { OpCode.Code: Code.Callvirt },
            { OpCode.Code: Code.Ldloc_0 }, { OpCode.Code: Code.Ldfld, Operand: FieldDefinition { Name: "limit" } },
            { OpCode.Code: Code.Callvirt }, { OpCode.Code: Code.Ldloc_1 }, { OpCode.Code: Code.Brfalse_S },
            { OpCode.Code: Code.Ldloc_1 }, { OpCode.Code: Code.Throw }, { OpCode.Code: Code.Ldloc_0 },
            { OpCode.Code: Code.Ldfld, Operand: FieldDefinition { Name: "reply" } }, { OpCode.Code: Code.Ret }] ||
            wrapper.Any(i => i.OpCode.Code == Code.Stfld &&
                (i.Operand is not FieldDefinition f || f.DeclaringType != work.DeclaringType)))
            throw Invalid(ExchangeText);
        var body = Check(work, "CancellationTokenSource.get_Token", "ClientWebSocket.ConnectAsync", "Task.Wait",
            "Encoding.get_UTF8", "Encoding.GetBytes", "ReadOnlyMemory`1.op_Implicit", "WebSocket.SendAsync",
            "ValueTask.GetAwaiter", "ValueTaskAwaiter.GetResult", "MemoryExtensions.AsMemory", "WebSocket.ReceiveAsync",
            "ValueTask`1.get_Result", "ValueWebSocketReceiveResult.get_MessageType", "WebSocket.CloseOutputAsync",
            "Task.Wait", "WebSocketException..ctor", "ValueWebSocketReceiveResult.get_MessageType",
            "WebSocketException..ctor", "ValueWebSocketReceiveResult.get_Count", "WebSocketException..ctor",
            "ValueWebSocketReceiveResult.get_EndOfMessage", "Encoding.get_UTF8", "Encoding.GetString",
            "WebSocket.CloseAsync", "Task.Wait");
        if (body.Any(i => i.OpCode.Code == Code.Stfld && i.Operand is not FieldDefinition { Name: "reply" }))
            throw Invalid(work.FullName);

        // Dispose must abort before waiting and join each distinct task,
        // even when the preceding operation failed or was cancelled.
        var dispose = client.Methods.SingleOrDefault(m => m.Name == "Dispose" && Takes(m));
        if (dispose is not { IsVirtual: true, IsNewSlot: false }) throw Invalid("ClientWebSocket.Dispose");
        var derived = Check(dispose, "WebSocket.Dispose", "WebSocket.Join", "ClientWebSocket.Release");
        var release = Check(parent.Methods.SingleOrDefault(m => m.Name == "Dispose" && Takes(m)),
            "CancellationTokenSource.Dispose", "WebSocket.Abort", "WebSocket.Join", "WebSocket.Join",
            "WebSocket.Join", "WebSocket.Join");
        static bool Joins(Op[] code, int tail, params string[] fields)
        {
            int n = code.Length - tail - fields.Length * 3;
            // The only early exit is the already-disposed guard. Both
            // branches around _stop?.Dispose() must rejoin before Abort.
            if (code is not [{ OpCode.Code: Code.Ldarg_0 },
                { OpCode.Code: Code.Ldfld, Operand: FieldDefinition { Name: "_disposed" } },
                { OpCode.Code: Code.Brfalse_S, Operand: Op start }, { OpCode.Code: Code.Ret },
                { OpCode.Code: Code.Ldarg_0 }, { OpCode.Code: Code.Ldc_I4_1 },
                { OpCode.Code: Code.Stfld, Operand: FieldDefinition { Name: "_disposed" } }, ..] ||
                start != code[4] || code[^1].OpCode.Code != Code.Ret) return false;
            if (tail == 3)
            {
                if (n != 9 || code[7].OpCode.Code != Code.Ldarg_0 || code[8].OpCode.Code != Code.Call)
                    return false;
            }
            else if (n != 16 || code[10].OpCode.Code != Code.Brtrue_S || code[10].Operand != code[13] ||
                code[12].OpCode.Code != Code.Br_S || code[12].Operand != code[14] ||
                code[14].OpCode.Code != Code.Ldarg_0 || code[15].OpCode.Code != Code.Callvirt)
                return false;
            foreach (var field in fields)
                if (code[n++].OpCode.Code != Code.Ldarg_0 ||
                    code[n++] is not { OpCode.Code: Code.Ldfld, Operand: FieldDefinition f } || f.Name != field ||
                    code[n++] is not { OpCode.Code: Code.Call, Operand: MethodDefinition { FullName: join } })
                    return false;
            return true;
        }
        if (!Joins(derived, 3, "_connecting") || !Joins(release, 1, "_reader", "_heartbeat", "_sending", "_closing"))
            throw Invalid("Dispose");
        Check(client.Methods.SingleOrDefault(m => m.Name == "Release"), "PipeReader.Complete",
            "Stream.Dispose", "TcpClient.Dispose");
        var wait = Check(parent.Methods.SingleOrDefault(m => m.FullName == join), "Task.ConfigureAwait",
            "ConfiguredTaskAwaitable.GetAwaiter", "ConfiguredTaskAwaiter.GetResult");
        if (wait is not [{ OpCode.Code: Code.Ldarg_0 }, { OpCode.Code: Code.Brfalse_S, Operand: Op done },
            { OpCode.Code: Code.Ldarg_0 }, { OpCode.Code: Code.Ldc_I4_2 }, .., { OpCode.Code: Code.Ret }] ||
            done != wait[^1] || wait.Length != 12)
            throw Invalid(join);
    }
}
