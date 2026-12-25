using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    const string TlsStream = "System.Net.Security.SslStream";
    const string TlsOptions = "System.Net.Security.SslClientAuthenticationOptions";
    const string NewTls = $"System.Void {TlsStream}::.ctor({StreamType})";
    const string NewTlsOptions = $"System.Void {TlsOptions}::.ctor()";
    const string SetTlsHost = $"System.Void {TlsOptions}::set_TargetHost(System.String)";
    const string TlsAuthenticate = $"System.Boolean {TlsStream}::TryAuthenticateAsClient({TlsOptions},System.String&)";

    static bool TlsOutput(MethodReference call) => call.HasThis && call.FullName == TlsAuthenticate &&
        call.DeclaringType.Scope is AssemblyNameReference { Name: "BflatLib" };

    // Only the callback-free constructor over our exact NetworkStream.
    // The options are fresh and the caller can set only TargetHost. Follow
    // the synchronous handshake, record layer and static output actions.
    static void VerifyTls(ModuleDefinition module, List<string> signatures)
    {
        var stream = module.GetType(StreamType);
        var tls = module.GetType(TlsStream);
        var network = module.GetType(NetworkStream);
        var types = new[] { tls, module.GetType(TlsOptions), module.GetType("System.Net.Security.TlsClientHandshake"),
            module.GetType("System.Net.Security.TlsRecordLayer"), module.GetType("System.Net.Security.TlsWriter") };
        if (types.Contains(null) || new[] { tls, network }.Any(t => t.BaseType != stream ||
            t.Interfaces.Any(i => i.InterfaceType.FullName == "System.IDisposable") ||
            t.Methods.Any(m => m.HasOverrides || m.Name is "Dispose" or "Close" && Takes(m))))
            throw new ToolFailure("temporary-contracts", "ZERO035: Cannot verify TLS stream dispatch.");
        var local = types.Concat(tls.NestedTypes).ToHashSet();
        var entries = local.Append(stream).SelectMany(t => t.Methods).ToDictionary(m => m.FullName);
        var seen = new HashSet<MethodDefinition>();
        void Visit(MethodDefinition method)
        {
            if (!seen.Add(method)) return;
            if (!method.HasBody) throw new ToolFailure("temporary-contracts", $"Cannot verify {method.FullName}");
            foreach (var op in method.Body.Instructions)
            {
                if (op.OpCode.Code is Code.Stsfld or Code.Calli or Code.Ldvirtftn or Code.Ldftn or Code.Cpobj or Code.Cpblk ||
                    op.OpCode.Code == Code.Stind_Ref && method.FullName is not (TlsAuthenticate or
                        $"System.Byte[] {TlsStream}::NextHandshakeMessage(System.String&,System.Byte&)") ||
                    op.OpCode.Code == Code.Stelem_Ref && method.FullName !=
                        "System.String System.Net.Security.TlsClientHandshake::ReadCertificate(System.Byte[])" ||
                    op.OpCode.Code == Code.Ldflda && op.Operand is FieldReference address && !address.FieldType.IsValueType ||
                    op.OpCode.Code == Code.Stobj && op.Operand is not TypeReference { FullName: ReadBytes or WriteBytes } ||
                    op.OpCode.Code == Code.Ldsflda && op.Operand is not FieldDefinition
                        { DeclaringType.Name: "<PrivateImplementationDetails>", RVA: > 0 } ||
                    op.OpCode.Code == Code.Ldsfld && op.Operand is not FieldDefinition
                        { DeclaringType.FullName: TlsStream, IsInitOnly: true, FieldType.FullName: $"CatchAction`1<{TlsStream}/Output>" } ||
                    op.OpCode.Code == Code.Stfld && op.Operand is FieldReference field &&
                        field.DeclaringType != method.DeclaringType && !field.FieldType.IsPrimitive)
                    throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {method.FullName} at {op}");
                if (op.Operand is not MethodReference call) continue;
                if (call is MethodDefinition nested && local.Contains(nested.DeclaringType)) Visit(nested);
                else if (!TlsLeaf(call))
                    throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {method.FullName} through {call.FullName}");
            }
        }

        const string dispose = $"System.Void {StreamType}::Dispose()";
        const string close = $"System.Void {StreamType}::Close()";
        const string slot = $"System.Void {StreamType}::Dispose(System.Boolean)";
        foreach (string name in new[] { NewTls, dispose, close })
        {
            if (!entries.TryGetValue(name, out var method) || !method.HasBody || method.Body.HasExceptionHandlers)
                throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {name}");
            Visit(method);
        }
        if (entries[NewTls].Body.Instructions is not [
                { OpCode.Code: Code.Ldarg_0 }, { OpCode.Code: Code.Ldarg_1 }, { OpCode.Code: Code.Ldc_I4_0 },
                { OpCode.Code: Code.Ldnull }, { OpCode.Code: Code.Call, Operand: MethodDefinition
                    { FullName: $"System.Void {TlsStream}::.ctor({StreamType},System.Boolean,System.Net.Security.RemoteCertificateValidationCallback)" } },
                { OpCode.Code: Code.Ret }] ||
            entries[dispose] is not { IsPublic: true, IsVirtual: true, IsFinal: true } ||
            entries[dispose].Body.Instructions is not [ { OpCode.Code: Code.Ldarg_0 },
                { OpCode.Code: Code.Callvirt, Operand: MethodDefinition { FullName: close, IsVirtual: true } }, { OpCode.Code: Code.Ret }] ||
            entries[close].Body.Instructions is not [
                { OpCode.Code: Code.Ldarg_0 }, { OpCode.Code: Code.Ldc_I4_1 },
                { OpCode.Code: Code.Callvirt, Operand: MethodDefinition { FullName: slot, IsVirtual: true } }, { OpCode.Code: Code.Ret }])
            throw new ToolFailure("temporary-contracts", "ZERO035: Cannot verify TLS construction or disposal.");

        foreach (var signature in new[] { NewTls, NewTlsOptions, SetTlsHost, TlsAuthenticate,
            StreamReadArray.Replace(StreamType, TlsStream), StreamWriteArray.Replace(StreamType, TlsStream),
            $"System.Int32 {TlsStream}::Read({WriteBytes})", $"System.Void {TlsStream}::Write({ReadBytes})",
            $"System.Void {TlsStream}::Dispose(System.Boolean)" })
        {
            if (!entries.TryGetValue(signature, out var method) || method.IsStatic ||
                (method.Name is "Read" or "Write" or "Dispose" ? !method.IsVirtual || method.IsNewSlot : method.IsVirtual))
                throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify dispatch of {signature}");
            Visit(method);
            signatures.Add(signature);
        }
        // A static output action runs under Catch.Run with a temporary stream.
        // Check the target of each delegate stored by the type initializer.
        foreach (var op in tls.Methods.Single(m => m.Name == ".cctor").Body.Instructions)
        {
            if (op.OpCode.Code != Code.Stsfld) continue;
            if (op.Previous.OpCode.Code != Code.Newobj ||
                op.Previous.Previous is not { OpCode.Code: Code.Ldftn, Operand: MethodDefinition action } ||
                action.DeclaringType.DeclaringType != tls)
                throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify TLS action at {op}");
            Visit(action);
        }
    }

    // Audited synchronous leaves. VerifyNetwork covers the inner stream.
    static bool TlsLeaf(MethodReference call)
    {
        var type = call.DeclaringType;
        if (FromCore(type) && type.Name is "Object" or "String" or "Span`1" or "ReadOnlySpan`1")
            return call.Name is ".ctor" or "Concat" or "IsNullOrEmpty" or "Substring" or "get_Chars" or
                "get_Length" or "CopyTo" or "Slice" or "ToArray" or "get_Empty" or "get_IsEmpty" or
                "op_Implicit" or "Clear" or "Fill" or "get_Item";
        const string crypto = "System.Security.Cryptography.";
        const string cert = crypto + "X509Certificates.";
        return type.FullName switch
        {
            "<PrivateImplementationDetails>" => call.Name is "InlineArrayAsSpan" or "InlineArrayAsReadOnlySpan",
            StreamType => call.Name is ".ctor" or "ValidateBufferArguments" or "ReadAtLeast" or "Dispose" or "Close" or "Read" or "Write" or "Flush",
            "System.Net.Sockets.ISocketWriteStatus" => call.Name == "get_LastWriteError",
            "System.Net.Security.RemoteCertificateValidationCallback" => call.Name == "Invoke",
            "System.Threading.SemaphoreSlim" => call.Name is ".ctor" or "Wait" or "Release",
            "Catch" => call.Name == "Run",
            "System.Net.Security.SslApplicationProtocol" => call.Name == "get_Bytes",
            "System.Net.Security.TlsAlert" => call.Name == "Name",
            "System.Net.Security.TlsCipher" => call.Name is ".ctor" or "Dispose" or "Open" or "Rekey" or "Seal" or "get_Exhausted",
            "System.Net.Security.TlsKeys" => call.Name is "DeriveSecret" or "ExpandLabel" or "Finished" or "Next",
            "System.Net.Security.TlsReader" => call.Name is ".ctor" or "Bytes" or "End" or "U16" or "U8" or "Vector" or "get_Failed" or "get_HasData",
            "System.Net.Security.TlsSuite" => call.Name is ".ctor" or "IsKnown" or "get_Hash" or "get_HashName" or "get_HashSize",
            Address => call.Name == "TryParse",
            "System.Math" => call.Name is "Min" or "Max",
            "System.MemoryExtensions" => call.Name == "AsSpan",
            "System.Buffers.Binary.BinaryPrimitives" => call.Name is "ReadUInt16BigEndian" or "WriteUInt16BigEndian",
            "System.Exception" => call.Name == "get_Message",
            "System.ArgumentNullException" or "System.IO.IOException" or "System.InvalidOperationException" or
            "System.ObjectDisposedException" or "System.Net.Sockets.SocketException" or "System.NotSupportedException"
                => call.Name == ".ctor",
            crypto + "AsymmetricAlgorithm" => call.Name == "get_KeySize",
            crypto + "CryptographicOperations" => call.Name is "FixedTimeEquals" or "ZeroMemory",
            crypto + "DerReader" => call.Name == "Same",
            crypto + "ECDsa" or crypto + "RSA" => call.Name == "VerifyData",
            crypto + "HKDF" => call.Name == "Extract",
            crypto + "HashAlgorithmName" => call.Name is "get_SHA256" or "get_SHA384" or "get_SHA512",
            crypto + "HashState" => call.Name == "Hash",
            crypto + "IncrementalHash" => call.Name is "AppendData" or "CreateHash" or "Dispose" or "GetCurrentHash",
            crypto + "P256Ecdh" => call.Name is "GenerateKey" or "TryGetSharedSecret",
            crypto + "RSASignaturePadding" => call.Name == "get_Pss",
            crypto + "RandomNumberGenerator" => call.Name == "Fill",
            crypto + "X25519" => call.Name is "GeneratePrivateKey" or "GetPublicKey" or "TryGetSharedSecret",
            crypto + "Oid" => call.Name == ".ctor",
            crypto + "OidCollection" or cert + "X509Certificate2Collection" => call.Name is "Add" or "get_Count",
            cert + "SystemRoots" => call.Name == "Get",
            cert + "X509Certificate2" => call.Name is "GetECDsaPublicKey" or "GetRSAPublicKey" or "MatchesHostname" or "TryLoad",
            cert + "X509Chain" => call.Name is ".ctor" or "Build" or "get_ChainPolicy" or "get_ChainStatus" or "set_ChainPolicy",
            cert + "X509ChainPolicy" => call.Name is "Clone" or "get_ApplicationPolicy" or "get_ExtraStore" or "get_TrustMode" or "set_RevocationMode",
            cert + "X509ChainStatus" => call.Name is "get_Status" or "get_StatusInformation",
            _ => false
        };
    }
}
