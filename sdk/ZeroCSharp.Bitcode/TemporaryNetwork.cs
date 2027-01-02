using Mono.Cecil;
using Mono.Cecil.Cil;
using R = ZeroBitcode.TemporaryReceiver;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    const string Sockets = "System.Net.Sockets.";
    const string Socket = Sockets + "Socket";
    const string ClientSocket = Sockets + "TcpClient";
    const string Listener = Sockets + "TcpListener";
    const string TryAccept = $"System.Boolean {Socket}::TryAccept({Socket}&,{Sockets}SocketError&)";
    const string AcceptClient = $"{ClientSocket} {Listener}::AcceptTcpClient()";
    const string NetworkStream = Sockets + "NetworkStream";
    const string Address = "System.Net.IPAddress";
    const string Endpoint = "System.Net.IPEndPoint";
    const string DnsLookup = "System.Net.IPAddress[] System.Net.Dns::GetHostAddresses(System.String)";
    const string NewEndpoint = $"System.Void {Endpoint}::.ctor({Address},System.Int32)";
    const string NewSocket = $"System.Void {Socket}::.ctor({Sockets}AddressFamily,{Sockets}SocketType,{Sockets}ProtocolType)";
    const string NewClient = $"System.Void {ClientSocket}::.ctor()";
    const string ConnectSocket = $"System.Void {Socket}::Connect(System.Net.EndPoint)";
    const string TryConnect = $"System.Boolean {Socket}::TryConnect(System.Net.EndPoint,{Sockets}SocketError&)";
    const string TimedConnect = $"System.Boolean {Socket}::TryConnect(System.Net.EndPoint,System.Int32,{Sockets}SocketError&)";
    const string AddressFamily = $"{Sockets}AddressFamily {Address}::get_AddressFamily()";
    const string ConnectPair = $"System.Tuple`2<System.Boolean,{Sockets}SocketError>";
    const string ClientHandle = $"{Socket} {ClientSocket}::get_Client()";
    const string ClientStream = $"{NetworkStream} {ClientSocket}::GetStream()";
    const string ClientTimeout = $"System.Void {ClientSocket}::set_ReceiveTimeout(System.Int32)";
    const string NetworkWrite = $"System.Void {StreamType}::Write({ReadBytes})";
    const string NetworkRead = $"System.Void {StreamType}::ReadExactly({WriteBytes})";

    static bool SocketOutput(MethodReference call) => call.HasThis && call.FullName is TryConnect or TimedConnect &&
        call.DeclaringType.Scope is AssemblyNameReference { Name: "BflatLib" };

    static bool SocketPair(TypeReference type) => type is GenericInstanceType
        { FullName: ConnectPair, GenericArguments: [_, { Scope.Name: "BflatLib" }] } && FromCore(type);

    static R NetworkConstructor(MethodReference ctor, Value[] args, Lazy<HashSet<string>> contracts)
    {
        // With optimizations off, F# pairs the boolean and the out enum.
        if (SocketPair(ctor.DeclaringType) && Takes(ctor, "!0", "!1")) return R.ConnectResult;
        if (ctor.DeclaringType.Scope is not AssemblyNameReference { Name: "BflatLib" } ||
            ctor.FullName is not (NewClient or NewSocket or NewEndpoint or NewTls or NewTlsOptions) ||
            !contracts.Value.Contains(ctor.FullName)) return R.Unknown;
        return ctor.FullName switch
        {
            NewTls when args[1] is { IsAllocation: true, Receiver: R.NetworkStream } => R.Tls,
            NewTlsOptions => R.TlsOptions,
            NewClient => R.TcpClient,
            NewSocket => R.Socket,
            // The endpoint is exact even if its address is borrowed.
            // Only nonvirtual address members are used to connect.
            NewEndpoint => R.Endpoint,
            _ => R.Unknown
        };
    }

    static Value? NetworkCall(MethodReference call, Code code, Value[] args,
        Lazy<HashSet<string>> contracts, Value fresh)
    {
        if (!call.HasThis)
        {
            if (FromCore(call.DeclaringType) &&
                call.FullName == $"System.ReadOnlySpan`1<!0> {WriteBytes}::op_Implicit(System.Span`1<!0>)")
                return args[0].Read();
            return null;
        }
        var self = args[0];
        var type = call.DeclaringType;
        if (FromCore(type))
        {
            if (self.Receiver == R.ConnectResult && SocketPair(type) && Takes(call) &&
                call.Name is "get_Item1" or "get_Item2") return default(Value);
            if ((self.Receiver is R.TcpClient or R.Socket || self.Is(R.Tls)) &&
                call.FullName == "System.Void System.IDisposable::Dispose()") return default(Value);
            if (self.Receiver == R.IPAddress && call.FullName == "System.String System.Object::ToString()" &&
                contracts.Value.Contains(DnsLookup)) return fresh;
            return null;
        }
        if (type.Scope is not AssemblyNameReference { Name: "BflatLib" } ||
            call.FullName is not (ClientHandle or ClientStream or ClientTimeout or ConnectSocket or NetworkRead or NetworkWrite
                or AcceptClient or AddressFamily or SetTlsHost or StreamReadArray or StreamWriteArray) ||
            !contracts.Value.Contains(call.FullName)) return null;
        return (self.Receiver, call.FullName) switch
        {
            // Accept is nonvirtual and always constructs a new client,
            // even when the listener predates the scope.
            (_, AcceptClient) => fresh with { Receiver = R.TcpClient },
            (_, AddressFamily) => default(Value),
            (R.TcpClient, ClientHandle) => fresh with { Receiver = R.Socket },
            (R.TcpClient, ClientStream) => fresh with { Receiver = R.NetworkStream },
            (R.TcpClient, ClientTimeout) => default(Value),
            (R.Socket, ConnectSocket) when args[1].Receiver == R.Endpoint => default(Value),
            (R.NetworkStream, NetworkRead) => default(Value),
            (R.TlsOptions, SetTlsHost) when self.Is(R.TlsOptions) => default(Value),
            (R.Tls, StreamWriteArray) when self.Is(R.Tls) && code == Code.Callvirt => default(Value),
            // A direct call would bypass the checked NetworkStream override.
            (R.NetworkStream, NetworkWrite or StreamReadArray or StreamWriteArray) when code == Code.Callvirt => default(Value),
            _ => null
        };
    }

    // Follow the synchronous entry points and their concrete dispatch.
    // SocketNative owns the native waits. Catch records the descriptor
    // number, never a managed Socket. No async operation is admitted.
    static void VerifyNetwork(ModuleDefinition module, List<string> signatures)
    {
        var seen = new HashSet<MethodDefinition>();
        var types = new[] { Socket, ClientSocket, Listener, NetworkStream, Address, Endpoint,
            Sockets + "SocketProgress", "System.Net.Dns", StreamType }
            .Select(module.GetType).ToHashSet();
        if (types.Contains(null))
            throw new ToolFailure("temporary-contracts", "Missing network type.");
        var entries = types.SelectMany(t => t.Methods).ToDictionary(m => m.FullName);
        if (!entries.TryGetValue(AcceptClient, out var accept))
            throw new ToolFailure("temporary-contracts", $"Cannot verify {AcceptClient}");
        Visit(accept);
        // The listener outlives the scope. Verify the fresh client and
        // the nonvirtual calls that reach the accepting socket.
        if (accept.IsStatic || accept.IsVirtual || accept.Body.HasExceptionHandlers || accept.Body.Instructions is not [
                { OpCode.Code: Code.Ldarg_0 },
                { OpCode.Code: Code.Call, Operand: MethodDefinition { IsVirtual: false, FullName: $"{Socket} {Listener}::get_Started()" } },
                { OpCode.Code: Code.Callvirt, Operand: MethodDefinition { IsVirtual: false, FullName: $"{Socket} {Socket}::Accept()" } },
                { OpCode.Code: Code.Newobj, Operand: MethodDefinition { FullName: $"System.Void {ClientSocket}::.ctor({Socket})" } },
                { OpCode.Code: Code.Ret }])
            throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {AcceptClient}");

        void Visit(MethodDefinition method)
        {
            if (!seen.Add(method)) return;
            if (!method.HasBody) throw new ToolFailure("temporary-contracts", $"Cannot verify {method.FullName}");
            foreach (var op in method.Body.Instructions)
            {
                if (op.OpCode.Code is Code.Stsfld or Code.Ldsfld or Code.Ldsflda or Code.Calli or Code.Ldvirtftn or
                        Code.Cpobj or Code.Cpblk ||
                    op.OpCode.Code == Code.Stobj && op.Operand is not TypeReference { FullName: "Catch/Ticket" } ||
                    // TryAccept writes the socket through an out parameter.
                    // Never allow the address of a reference field as its destination.
                    op.OpCode.Code == Code.Ldflda && op.Operand is FieldReference address && !address.FieldType.IsValueType ||
                    op.OpCode.Code == Code.Ldelema && method.FullName == TryAccept ||
                    op.OpCode.Code == Code.Stind_Ref && method.FullName != TryAccept && method.Name is not
                        ("TryParse" or "TryGetHostAddresses" or "TryToIP" or "Resolve" or "EndLookup") ||
                    op.OpCode.Code == Code.Stelem_Ref && method.Name is not ("TryGetHostAddresses" or "Addresses") ||
                    op.OpCode.Code == Code.Stfld && op.Operand is FieldReference field &&
                        (field.DeclaringType != method.DeclaringType || field.DeclaringType.FullName == Listener ||
                         // A caller-supplied address can outlive the attempt.
                         field.DeclaringType.FullName == Address && !method.IsConstructor && !field.FieldType.IsPrimitive ||
                         field.DeclaringType.FullName == Socket && !field.FieldType.IsValueType))
                    throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {method.FullName} at {op}");
                if (op.Operand is not MethodReference call) continue;
                // An IPAddress argument can be a subclass. No virtual
                // dispatch on that borrowed address may see the scope.
                if (call.DeclaringType.FullName == Address && op.OpCode.Code == Code.Callvirt &&
                    call is not MethodDefinition { IsVirtual: false })
                    throw new ToolFailure("temporary-contracts", $"Cannot verify dispatch of {call.FullName}");
                if (call.FullName == TryAccept &&
                    (method.FullName != $"{Socket} {Socket}::Accept()" ||
                     op.Previous?.Previous?.OpCode.Code is not (Code.Ldloca or Code.Ldloca_S)))
                    throw new ToolFailure("temporary-contracts", $"Cannot verify output of {TryAccept}");
                if (call is MethodDefinition nested && types.Contains(nested.DeclaringType))
                {
                    // ReadAtLeast and the array overloads dispatch to the
                    // checked span overrides on this exact NetworkStream.
                    if (nested.FullName is NetworkWrite or $"System.Int32 {StreamType}::Read({WriteBytes})")
                    {
                        if (op.OpCode.Code != Code.Callvirt || !nested.IsVirtual)
                            throw new ToolFailure("temporary-contracts", $"Cannot verify dispatch of {nested.FullName}");
                    }
                    else Visit(nested);
                }
                else if (call.DeclaringType.FullName == Sockets + "SocketNative" &&
                         call is MethodDefinition native && call.Name is "Resolve" or "BeginLookup" or "EndLookup" or
                             "Addresses" or "Read" or "Accept" or "AcceptOnce" or "Connect" or "ConnectStart" or "Write" or
                             "Send" or "SendSome" or "Receive" or "ReceiveOnce")
                    Visit(native);
                else if (!NetworkLeaf(call))
                    throw new ToolFailure("temporary-contracts", $"Cannot verify {method.FullName} through {call.FullName}");
            }
        }

        foreach (string entry in new[] { DnsLookup, NewClient, NewSocket, NewEndpoint, ClientHandle, ClientStream,
            ClientTimeout, ConnectSocket, TryConnect, TimedConnect, AddressFamily, AcceptClient,
            NetworkRead, NetworkWrite, StreamReadArray, StreamWriteArray,
            $"System.Void {NetworkStream}::Flush()", $"{Sockets}SocketError {NetworkStream}::get_LastWriteError()",
            StreamReadArray.Replace(StreamType, NetworkStream), StreamWriteArray.Replace(StreamType, NetworkStream),
            $"System.String {Address}::ToString()", $"System.Void {Socket}::Dispose()",
            $"System.Void {ClientSocket}::Dispose()", $"System.Void {NetworkStream}::Dispose(System.Boolean)",
            $"System.Int32 {NetworkStream}::Read({WriteBytes})", $"System.Void {NetworkStream}::Write({ReadBytes})" })
        {
            if (!entries.TryGetValue(entry, out var method) ||
                method.DeclaringType.FullName == NetworkStream && method.Name != "get_LastWriteError" && (!method.IsVirtual || method.IsNewSlot) ||
                entry is TryConnect or TimedConnect or AddressFamily && (method.IsVirtual || method.IsStatic) ||
                entry is NetworkWrite or StreamReadArray or StreamWriteArray && !method.IsVirtual ||
                entry == $"System.String {Address}::ToString()" && (!method.IsVirtual || method.IsNewSlot) ||
                entry.EndsWith("::Dispose()") && (!method.IsVirtual || !method.IsFinal))
                throw new ToolFailure("temporary-contracts", $"Cannot verify dispatch of {entry}");
            // These calls dispatch to the NetworkStream overrides in this list.
            if (entry is not (NetworkWrite or StreamReadArray or StreamWriteArray)) Visit(method);
            signatures.Add(entry);
        }
    }

    static bool NetworkLeaf(MethodReference call)
    {
        var type = call.DeclaringType;
        if (FromCore(type) && type.Name is "ReadOnlySpan`1" or "Span`1")
            return call.Name is ".ctor" or "get_Length" or "get_IsEmpty" or "get_Item" or "Slice" or "CopyTo" or
                "Clear" or "op_Implicit" or "GetPinnableReference";
        if (FromCore(type) && call.FullName is "System.Void System.Object::.ctor()" or
            "System.Boolean System.Char::IsAsciiDigit(System.Char)" or
            "System.Boolean System.Char::IsAsciiHexDigit(System.Char)" or
            "System.String System.String::FromChars(System.ReadOnlySpan`1<System.Char>)") return true;
        return type.FullName switch
        {
            Sockets + "SocketNative" => call.Name is "Create" or "CloseHandle" or "Abandon" or "accept" or "Prepare" or
                "Wait" or "ConnectResult" or "connect" or "get_Errno" or "InProgress" or "WouldBlock" or
                "Interrupted" or "LastError" or
                "TrySetOption" or "WakeAll" or "Deadline" or "get_MSG_NOSIGNAL" or "sendto" or "recvfrom" or "Failed" or
                "calloc" or "free" or "pthread_create" or "LookUp" or "RunLookup" or "LookupDone" or
                "JoinLookup" or "LookupError" or "freeaddrinfo" or "get_BsdLookup" or "get_Mac" or "get_AF_INET6",
            "FileSystem" => call.FullName == $"System.Int32 FileSystem::ToC({CharSpanName},{WriteBytes})",
            Sockets + "ObjectHome" => call.Name is "Here" or "Enter",
            "Catch" => call.Name is "Reserve" or "NoMemory" or "Release" or "Opened" or "Closing" or "Using" or "DoneUsing" or "ClosedByThrow",
            "System.IpLiteral" => call.Name is "TryParseAnyV4" or "TryParseV6" or "WriteV4" or "WriteV6" or "WriteDecimal",
            Sockets + "ObjectHome/Scope" => call.Name == "Dispose",
            "Fiber/Closing" => call.Name == "Add",
            "System.Threading.Interlocked" when FromCore(type) && call.FullName ==
                "System.Int32 System.Threading.Interlocked::CompareExchange(System.Int32&,System.Int32,System.Int32)" => true,
            // A socket's number and its count of calls, in one field.
            "System.Threading.Interlocked" when FromCore(type) && call.FullName is
                "System.Int64 System.Threading.Interlocked::CompareExchange(System.Int64&,System.Int64,System.Int64)" or
                "System.Int64 System.Threading.Interlocked::Add(System.Int64&,System.Int64)" => true,
            "System.Threading.Interlocked" or "System.Threading.Volatile" => call.Name is "Increment" or "Decrement" or "Read" or "Exchange",
            "Fiber" => call.Name is "CancelIO" or "get_Id" or "Sleep",
            "System.Net.EndPoint" => call.Name is ".ctor" or "get_AddressFamily",
            "System.MemoryExtensions" => call.Name is "AsSpan" or "IndexOf",
            "System.ArgumentException" or "System.ArgumentNullException" or "System.ArgumentOutOfRangeException" or
                "System.IO.EndOfStreamException" or "System.IO.IOException" or "System.InvalidOperationException" or
                "System.NotSupportedException" or "System.NullReferenceException" or "System.ObjectDisposedException" or
                Sockets + "SocketException" => call.Name == ".ctor" && call.Parameters.All(p =>
                    p.ParameterType.MetadataType is MetadataType.String or MetadataType.Int32),
            _ => false
        };
    }
}
