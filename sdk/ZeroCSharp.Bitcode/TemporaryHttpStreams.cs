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
                        (f.DeclaringType != owner || owner.FullName is not (body or stream))) ||
                targets.Length != calls.Length || !targets.Zip(calls, Matches).All(match => match))
                throw new ToolFailure("temporary-contracts", $"Cannot verify HTTP streaming through {signature}.");
            return method;
        }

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
        var read = Check(stream, ReadResponse.Replace(StreamType, stream), "Stream.ValidateBufferArguments",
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
}
