using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    // The transport owns its connection. Check the wrappers between the
    // caller and Send, the two possible body openers (WASI buffers), and
    // the release path from either IDisposable entry down to the handler.
    static void VerifyHttpStreams(ModuleDefinition library, ModuleDefinition http)
    {
        const string body = "System.Net.Http.StreamingContent";
        const string stream = "System.Net.Http.ResponseStream";
        const string lease = "System.Net.Http.StreamLease";
        const string handler = "System.Net.Http.SocketsHttpHandler";
        const string connection = "System.Net.Http.HttpConnection";
        const string parser = "System.Net.Http.ResponseReader";
        const string token = "System.Threading.CancellationToken";
        const string option = "System.Net.Http.HttpCompletionOption";
        const string send = $"{Response} {Client}::Send({Request},{option},{token})";
        const string makeLease = $"{lease} {Client}::Lease({option})";
        const string openStream = $"{StreamType} {Client}::OpenStream({Response})";
        const string newStream = $"System.Void {stream}::.ctor({handler},{connection},{parser})";
        const string newBody = $"System.Void {body}::.ctor({handler},System.Int32)";
        var source = http.GetType(stream);
        var content = http.GetType(body);
        var slot = http.GetType(lease);
        if (http.GetType(Client)?.IsSealed != true || http.GetType(Response)?.IsSealed != true ||
            source?.IsSealed != true || source.BaseType is not { FullName: StreamType, Scope.Name: "BflatLib" } ||
            source.Methods.Any(m => m.Name is "Close" or "ReadByte" || m.Name == "Dispose" && Takes(m)) ||
            content?.IsSealed != true || slot == null || content.BaseType != slot || slot.BaseType != http.GetType(Content) ||
            slot.Methods.Any(m => m.Name is "ReadAsStream" or "Dispose") ||
            new[] { source, content, slot }.Any(t =>
                t.Interfaces.Any(i => i.InterfaceType.FullName == "System.IDisposable") ||
                t.Methods.Any(m => m.HasOverrides)))
            throw new ToolFailure("temporary-contracts", "Cannot verify HTTP streaming dispatch.");

        // Reject new retention sites or unreviewed callees. The leaf calls
        // into the transport, parser and Catch are synchronous here.
        static bool Matches(MethodReference call, string expected) =>
            expected.Contains("::") ? call.FullName == expected :
            call.DeclaringType.Name + "." + call.Name == expected;

        MethodDefinition Check(string type, string signature, params string[] calls)
        {
            var owner = (type == StreamType ? library : http).GetType(type);
            var method = owner?.Methods.SingleOrDefault(m => m.FullName == signature);
            var targets = method?.Body?.Instructions.Select(i => i.Operand).OfType<MethodReference>().ToArray();
            if (method is not { HasBody: true } || targets == null || method.Body.HasExceptionHandlers ||
                method.Body.Instructions.Any(i =>
                    i.OpCode.Code is Code.Stsfld or Code.Ldsflda or Code.Stind_Ref or Code.Stelem_Ref or
                        Code.Calli or Code.Ldftn or Code.Ldvirtftn or Code.Cpblk or Code.Cpobj or Code.Stobj ||
                    i.OpCode.Code == Code.Ldsfld && i.Operand is not FieldDefinition
                        { DeclaringType.FullName: stream, Name: "s_read", IsInitOnly: true } ||
                    i.OpCode.Code == Code.Stfld && i.Operand is FieldReference f &&
                        (f.DeclaringType != owner || owner.FullName is not (body or stream) &&
                            !(signature == NewEvents && f.Name == "_events"))) ||
                targets.Length != calls.Length || !targets.Zip(calls, Matches).All(match => match))
                throw new ToolFailure("temporary-contracts", $"Cannot verify HTTP streaming through {signature}.");
            return method;
        }

        Check(EventReader, NewEvents, "Object..ctor", "ArgumentNullException.ThrowIfNull",
            "HttpResponseMessage.EnsureSuccessStatusCode", "HttpResponseMessage.get_Content",
            OpenContent, "SseParser.Create", "Cursor..ctor");
        const string events = "System.Net.ServerSentEvents.SseParser`1/Cursor<System.String>";
        Check(EventReader, ReadEvent, $"System.Boolean {events}::MoveNext()",
            $"System.Net.ServerSentEvents.SseItem`1<T> {events}::TakeCurrent()");
        const string item = "System.Net.ServerSentEvents.SseItem`1";
        Check(item, $"T {item}::get_Data()");
        Check(item, $"System.String {item}::get_EventType()");
        Check(item, $"System.String {item}::get_EventId()");
        VerifyEventCursor(http);

        Check(Client, GetStream, GetHeaders, openStream);
        Check(Client, GetHeaders, "HttpMethod.get_Get", "HttpRequestMessage..ctor", send);
        Check(Client, send, makeLease, $"{Response} {Client}::Send({Request},{lease},{token})");
        Check(Client, openStream, "HttpResponseMessage.get_IsSuccessStatusCode",
            "HttpResponseMessage.Dispose", "HttpResponseMessage.EnsureSuccessStatusCode",
            "HttpResponseMessage.get_Content", OpenContent);
        Check(Client, makeLease, "ArgumentOutOfRangeException..ctor", "OperatingSystem.IsWasi", newBody);
        Check(body, newBody, "CollectionHome.Here", "StreamLease..ctor");
        Check(stream, newStream, "Stream..ctor");
        Check(Response, $"{Content} {Response}::get_Content()");
        var replyDispose = Check(Response, $"System.Void {Response}::Dispose()", "HttpResponseMessage.get_Content",
            "HttpContent.Dispose");
        Check(Content, OpenContent, "HttpContent.get_Bytes", "MemoryStream..ctor");
        Check(body, $"System.Void {body}::Attach({connection},{parser})", newStream);
        var open = Check(body, $"{StreamType} {body}::ReadAsStream()", "ObjectDisposedException..ctor",
            "HttpContent.ReadAsStream");
        var bodyDispose = Check(body, $"System.Void {body}::Dispose()", $"System.Void {StreamType}::Dispose()");
        var dispose = Check(StreamType, $"System.Void {StreamType}::Dispose()", $"System.Void {StreamType}::Close()");
        Check(StreamType, $"System.Void {StreamType}::Close()", $"System.Void {StreamType}::Dispose(System.Boolean)");
        var release = Check(stream, $"System.Void {stream}::Dispose(System.Boolean)", "HttpConnection.Abort",
            "ResponseStream.Release");
        Check(stream, $"System.Void {stream}::Release(System.Boolean)", "ResponseReader.get_CanReuse",
            $"System.Void {handler}::Release({connection},System.Boolean)");
        Check(StreamType, ReadOne, "Span`1..ctor", $"System.Int32 {StreamType}::Read({WriteBytes})", "Span`1.get_Item");
        var read = Check(stream, StreamReadArray.Replace(StreamType, stream), "Stream.ValidateBufferArguments",
            "MemoryExtensions.AsSpan", $"System.Int32 {StreamType}::Read({WriteBytes})");
        var span = Check(stream, $"System.Int32 {stream}::Read({WriteBytes})", "Span`1.get_Length",
            "ResponseStream.Begin", "ResponseStream.Receive");
        Check(stream, $"System.Boolean {stream}::Begin(System.Int32)", "ObjectDisposedException..ctor",
            "InvalidOperationException..ctor");
        Check(stream, $"System.Int32 {stream}::Receive({WriteBytes},System.Threading.CancellationToken)",
            "ReadState..ctor", "ResponseStream.RunRead");
        Check(stream, $"System.Void {stream}::RunRead({stream}/ReadState&)", "Catch.Run",
            "CancellationTokenRegistration.Dispose", "ResponseStream.Release", "HttpConnection.get_Healthy",
            "CancellationToken.get_IsCancellationRequested", "Exception.get_Message", "MemoryExtensions.AsSpan",
            "String..ctor", "ResponseStream.Release", "CancellationToken.ThrowIfCancellationRequested",
            "ObjectDisposedException..ctor", "IOException..ctor", "ResponseReader.get_Complete",
            "ResponseStream.Release", "Stream.Dispose", "HttpRequestException..ctor");
        if (!dispose.IsFinal || !dispose.IsVirtual || !replyDispose.IsFinal || !replyDispose.IsVirtual ||
            new[] { dispose, bodyDispose, replyDispose }.Any(m =>
                !m.Body.Instructions.Any(i => i.OpCode.Code == Code.Callvirt)) ||
            new[] { open, bodyDispose, release, read, span }.Any(m => !m.IsVirtual || m.IsNewSlot))
            throw new ToolFailure("temporary-contracts", "Cannot verify HTTP stream overrides.");
    }

    // An ordinary enumerator keeps Current. Only the sealed HTTP text
    // reader takes the item and clears the slot before returning it.
    static void VerifyEventCursor(ModuleDefinition http)
    {
        const string parser = "System.Net.ServerSentEvents.SseParser`1";
        const string item = "System.Net.ServerSentEvents.SseItem`1<T>";
        var cursor = http.GetType(parser + "/Cursor");
        var field = http.GetType(parser + "/Field");
        var take = cursor?.Methods.SingleOrDefault(m => m.Name == "TakeCurrent");
        if (http.GetType(EventReader)?.IsSealed != true || cursor?.IsSealed != true ||
            take is not { HasBody: true } || take.Body.HasExceptionHandlers ||
            take.Body.Instructions is not [
                { OpCode.Code: Code.Ldarg_0 },
                { OpCode.Code: Code.Call, Operand: MethodReference { FullName: $"{item} {parser}/Cursor<T>::get_Current()" } },
                { OpCode.Code: Code.Ldarg_0 }, { OpCode.Code: Code.Ldloca_S } clear,
                { OpCode.Code: Code.Initobj, Operand: TypeReference { FullName: item } },
                { OpCode.Code: Code.Ldloc_0 },
                { OpCode.Code: Code.Call, Operand: MethodReference { FullName: $"System.Void {parser}/Cursor<T>::set_Current({item})" } },
                { OpCode.Code: Code.Ret }] || Local(clear) != 0 ||
            cursor.Methods.SingleOrDefault(m => m.Name == "get_Current")?.Body.Instructions is not [
                { OpCode.Code: Code.Ldarg_0 }, { OpCode.Code: Code.Ldfld, Operand: FieldReference current },
                { OpCode.Code: Code.Ret }] ||
            cursor.Methods.SingleOrDefault(m => m.Name == "set_Current")?.Body.Instructions is not [
                { OpCode.Code: Code.Ldarg_0 }, { OpCode.Code: Code.Ldarg_1 },
                { OpCode.Code: Code.Stfld, Operand: FieldReference stored },
                { OpCode.Code: Code.Ret }] || stored.FullName != current.FullName)
            throw new ToolFailure("temporary-contracts", "Cannot verify SseReader clearing Current.");

        // The parser may retain growing byte arrays only in the cursor's
        // home allocator. Strings must never become parser fields.
        var append = field?.Methods.SingleOrDefault(m => m.Name == "Append");
        if (field == null || append is not { HasBody: true } ||
            append.Body.Instructions.Where(i => i.OpCode.Code is Code.Newarr or Code.Stfld ||
                i.Operand is MethodReference { Name: "Enter" or "Dispose" }).ToArray() is not [
                { Operand: MethodReference { FullName: "System.Collections.Generic.CollectionHome/Scope System.Collections.Generic.CollectionHome::Enter()" } },
                { OpCode.Code: Code.Newarr, Operand: TypeReference { MetadataType: MetadataType.Byte } },
                { OpCode.Code: Code.Stfld, Operand: FieldReference { Name: "_bytes" } },
                { Operand: MethodReference { Name: "Dispose" } },
                { OpCode.Code: Code.Stfld, Operand: FieldReference { Name: "_used" } }])
            throw new ToolFailure("temporary-contracts", "Cannot verify SSE buffer ownership.");

        // Value types can contain references. In particular, a copy of
        // SseItem<T> would survive the clearing of Current in TakeCurrent.
        bool SafeStore(MethodDefinition method, FieldReference target) =>
            target.FieldType.MetadataType is MetadataType.Boolean or MetadataType.Int32 ||
            method == append && target.Name == "_bytes" && target.FieldType.FullName == "System.Byte[]" ||
            target.Name == "_retry" && target.FieldType is GenericInstanceType
            {
                ElementType.FullName: "System.Nullable`1",
                GenericArguments: [{ FullName: "System.TimeSpan" } duration]
            } nullable && FromCore(nullable.ElementType) && FromCore(duration);

        foreach (var method in cursor.Methods.Where(m => m.Name is "MoveNext" or "Scan" or "Process")
            .Concat(field.Methods.Where(m => m.Name is "Append" or "Clear" or "Text" or "get_Bytes")))
            if (!method.HasBody || method.Body.Instructions.Any(i =>
                i.OpCode.Code is Code.Stsfld or Code.Calli or Code.Ldftn or Code.Ldvirtftn or Code.Stind_Ref or Code.Stelem_Ref ||
                i.OpCode.Code is Code.Cpobj or Code.Cpblk or Code.Stobj ||
                i.OpCode.Code == Code.Stfld && i.Operand is FieldReference f && !SafeStore(method, f)))
                throw new ToolFailure("temporary-contracts", $"Cannot verify SSE storage in {method.FullName}.");
    }
}
