using Mono.Cecil;
using Mono.Cecil.Cil;
using R = ZeroBitcode.TemporaryReceiver;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    const string CryptoTypes = "System.Security.Cryptography.";
    const string X509 = CryptoTypes + "X509Certificates.";
    const string CertificateType = X509 + "X509Certificate2";
    const string ChainType = X509 + "X509Chain";
    const string PolicyType = ChainType + "Policy";
    const string OidType = CryptoTypes + "Oid";
    const string NewCertificate = $"System.Void {CertificateType}::.ctor(System.Byte[])";
    const string NewChain = $"System.Void {ChainType}::.ctor()";
    const string NewOid = $"System.Void {OidType}::.ctor(System.String)";
    const string ReadPem = $"{CertificateType} {CertificateType}::CreateFromPem({CharSpanName})";
    const string MatchHost = $"System.Boolean {CertificateType}::MatchesHostname(System.String,System.Boolean,System.Boolean)";
    const string GetPolicy = $"{PolicyType} {ChainType}::get_ChainPolicy()";
    const string GetIssuers = $"{CertificateType}Collection {PolicyType}::get_ExtraStore()";
    const string GetPurposes = $"{OidType}Collection {PolicyType}::get_ApplicationPolicy()";
    const string AddIssuer = $"System.Int32 {CertificateType}Collection::Add({CertificateType})";
    const string AddPurpose = $"System.Int32 {OidType}Collection::Add({OidType})";
    const string Revocation = $"System.Void {PolicyType}::set_RevocationMode({X509}X509RevocationMode)";
    const string BuildChain = $"System.Boolean {ChainType}::Build({CertificateType})";

    static R CertificateConstructor(MethodReference ctor, Lazy<HashSet<string>> contracts)
    {
        if (ctor.DeclaringType.Scope is not AssemblyNameReference { Name: "BflatLib" } ||
            ctor.FullName is not (NewCertificate or NewChain or NewOid) || !contracts.Value.Contains(ctor.FullName))
            return R.Unknown;
        return ctor.FullName switch
        {
            NewCertificate => R.Certificate,
            NewChain => R.Chain,
            _ => R.Oid
        };
    }

    static Value? CertificateCall(MethodReference call, Value[] args, Lazy<HashSet<string>> contracts, Value fresh)
    {
        if (call.HasThis && FromCore(call.DeclaringType) && call.FullName == "System.Void System.IDisposable::Dispose()" &&
            (args[0].Is(R.Certificate) || args[0].Is(R.Chain))) return default(Value);
        if (call.DeclaringType.Scope is not AssemblyNameReference { Name: "BflatLib" } ||
            call.FullName is not (ReadPem or MatchHost or GetPolicy or GetIssuers or GetPurposes or AddIssuer or
                AddPurpose or Revocation or BuildChain) || !contracts.Value.Contains(call.FullName)) return null;
        if (!call.HasThis) return call.FullName == ReadPem ? fresh with { Receiver = R.Certificate } : null;
        var self = args[0];
        return call.FullName switch
        {
            GetPolicy when self.Is(R.Chain) => self with { Receiver = R.ChainPolicy },
            GetIssuers when self.Is(R.ChainPolicy) => self with { Receiver = R.ExtraStore },
            GetPurposes when self.Is(R.ChainPolicy) => self with { Receiver = R.ApplicationPolicy },
            AddIssuer when self.Is(R.ExtraStore) && args[1].Is(R.Certificate) => default(Value),
            AddPurpose when self.Is(R.ApplicationPolicy) && args[1].Is(R.Oid) => default(Value),
            Revocation when self.Is(R.ChainPolicy) => default(Value),
            BuildChain when self.Is(R.Chain) && args[1].Is(R.Certificate) => default(Value),
            MatchHost when self.Is(R.Certificate) => default(Value),
            _ => null
        };
    }

    static void VerifyCertificates(ModuleDefinition module, List<string> signatures)
    {
        var types = new[] { CertificateType, CertificateType + "Collection", ChainType, PolicyType,
            ChainType + "Element", ChainType + "ElementCollection", ChainType + "Status",
            OidType, OidType + "Collection", X509 + "Pem", X509 + "X509Certificate" }
            .Select(module.GetType).ToHashSet();
        if (types.Contains(null)) throw new ToolFailure("temporary-contracts", "Missing certificate type.");
        var entries = types.SelectMany(t => t.Methods).ToDictionary(m => m.FullName);
        var seen = new HashSet<MethodDefinition>();
        var owned = new HashSet<FieldDefinition>();
        // Only a policy and stores made by the chain itself can receive a
        // temporary issuer or purpose. None of their setters are exposed.
        foreach (string name in new[] { GetPolicy, GetIssuers, GetPurposes })
        {
            if (!entries.TryGetValue(name, out var getter) || !getter.HasBody || getter.Body.HasExceptionHandlers ||
                getter.Body.Instructions is not [ { OpCode.Code: Code.Ldarg_0 },
                    { OpCode.Code: Code.Ldfld, Operand: FieldDefinition field }, { OpCode.Code: Code.Ret } ] ||
                field.DeclaringType != getter.DeclaringType || field.FieldType != getter.ReturnType ||
                !entries.TryGetValue($"System.Void {field.DeclaringType.FullName}::.ctor()", out var ctor) ||
                !ctor.Body.Instructions.Any(i => i.OpCode.Code == Code.Stfld && i.Operand == field))
                throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot establish ownership for {name}");
            owned.Add(field);
        }
        // A chain may examine a long-lived root from SystemRoots. Its only
        // reference writes are the lazy key cache, populated under that
        // certificate's home allocator. Reject a new cache or a write
        // outside the protected block.
        static bool CertificateWrite(MethodDefinition method, Mono.Cecil.Cil.Instruction store, FieldDefinition field)
        {
            if (method.IsConstructor || field.FieldType.IsValueType) return true;
            if (method.Name != "LoadKey" || field.Name is not ("_rsa" or "_ecdsa")) return false;
            return method.Body.ExceptionHandlers.Any(h => h.HandlerType == ExceptionHandlerType.Finally &&
                h.TryStart.Offset <= store.Offset && store.Offset < h.TryEnd.Offset &&
                h.TryStart.Previous is { OpCode.Code: Code.Stloc_0, Previous: {
                    OpCode.Code: Code.Call, Operand: MethodDefinition { Name: "Enter", DeclaringType.FullName: Sockets + "ObjectHome" },
                    Previous: { OpCode.Code: Code.Ldflda, Operand: FieldDefinition { Name: "_home" },
                        Previous.OpCode.Code: Code.Ldarg_0 } } } &&
                h.TryStart is { OpCode.Code: Code.Ldarg_0, Next: { OpCode.Code: Code.Ldarg_1, Next: {
                    OpCode.Code: Code.Ldarg_2, Next: { OpCode.Code: Code.Call, Operand: MethodDefinition
                        { Name: "MakeKey", DeclaringType.FullName: CertificateType } } } } });
        }

        void Visit(MethodDefinition method)
        {
            if (!seen.Add(method)) return;
            if (!method.HasBody) throw new ToolFailure("temporary-contracts", $"Cannot verify {method.FullName}");
            foreach (var op in method.Body.Instructions)
            {
                if (op.OpCode.Code is Code.Stsfld or Code.Ldsfld or Code.Calli or Code.Ldftn or Code.Ldvirtftn or
                        Code.Stobj or Code.Cpobj or Code.Cpblk ||
                    op.OpCode.Code == Code.Ldsflda && op.Operand is not FieldDefinition
                        { DeclaringType.Name: "<PrivateImplementationDetails>", RVA: > 0 } ||
                    op.OpCode.Code == Code.Ldflda && op.Operand is FieldReference address && !address.FieldType.IsValueType ||
                    op.OpCode.Code == Code.Stind_Ref && method.Name is not ("TryLoad" or "LoadKey" or "MakeKey") ||
                    op.OpCode.Code == Code.Stelem_Ref && method.FullName is not (AddIssuer or AddPurpose) &&
                        !(method.DeclaringType.FullName == ChainType && method.Name == "Run") ||
                    op.OpCode.Code == Code.Stfld && (op.Operand is not FieldDefinition field ||
                        field.DeclaringType != method.DeclaringType ||
                        field.DeclaringType.FullName == CertificateType && !CertificateWrite(method, op, field) ||
                        owned.Contains(field) &&
                            (!method.IsConstructor || op.Previous is not { OpCode.Code: Code.Newobj, Operand: MethodDefinition make } ||
                             make.DeclaringType != field.FieldType)))
                    throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {method.FullName} at {op}");
                if (op.Operand is not MethodReference call) continue;
                // Only the caller may add to the verified policy stores.
                // Build receives the shared roots and must only read them.
                if (call.FullName is AddIssuer or AddPurpose || call.DeclaringType.FullName == X509 + "SystemRoots" &&
                    method.FullName != BuildChain)
                    throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify store access through {call.FullName}");
                if (call.FullName == "System.String System.Object::ToString()" &&
                    op.Previous is { OpCode.Code: Code.Constrained, Operand: TypeReference
                        { FullName: ChainType + "StatusFlags" } }) continue;
                if (call is MethodDefinition nested && types.Contains(nested.DeclaringType)) Visit(nested);
                else if (!CertificateLeaf(call))
                    throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {method.FullName} through {call.FullName}");
            }
        }

        const string certDispose = $"System.Void {CertificateType}::Dispose()";
        const string chainDispose = $"System.Void {ChainType}::Dispose()";
        var cert = module.GetType(CertificateType);
        if (!cert.IsSealed || cert.BaseType.FullName != X509 + "X509Certificate" ||
            cert.Interfaces.Any(i => i.InterfaceType.FullName == "System.IDisposable") ||
            !entries.TryGetValue($"System.Void {cert.BaseType.FullName}::Dispose()", out var slot) ||
            !slot.IsVirtual || !slot.IsNewSlot || types.SelectMany(t => t.Methods).Any(m => m.HasOverrides &&
                m.Overrides.Any(o => o.DeclaringType.FullName == "System.IDisposable")))
            throw new ToolFailure("temporary-contracts", "ZERO035: Cannot verify certificate disposal.");
        foreach (string name in new[] { NewCertificate, NewChain, NewOid, ReadPem, MatchHost, GetPolicy, GetIssuers, GetPurposes,
            AddIssuer, AddPurpose, Revocation, BuildChain, certDispose, chainDispose })
        {
            if (!entries.TryGetValue(name, out var method) || method.IsStatic != (name == ReadPem) ||
                (name switch {
                    certDispose => !method.IsVirtual || method.IsNewSlot,
                    chainDispose => !method.IsVirtual || !method.IsFinal,
                    _ => method.IsVirtual
                }))
                throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify dispatch of {name}");
            Visit(method);
            signatures.Add(name);
        }
    }

    static bool CertificateLeaf(MethodReference call) => call.DeclaringType.FullName switch
    {
        X509 + "NameConstraints" => call.Name == "Check",
        X509 + "DistinguishedName" => call.Name is "Find" or "FindOnly" or "Format" or "get_CommonName",
        X509 + "SystemRoots" => call.FullName == $"{CertificateType}Collection {X509}SystemRoots::Get()",
        CryptoTypes + "Oids" => call.Name.StartsWith("get_") && call.ReturnType.FullName == ReadBytes,
        CryptoTypes + "DerReader" => call.Name is ".ctor" or "Chars" or "Context" or "ContextPrimitive" or
            "End" or "Fail" or "OidToString" or "PeekTag" or "Read" or "ReadAny" or "ReadBitStringBytes" or
            "ReadBoolean" or "ReadFlags" or "ReadOid" or "ReadSequence" or "ReadSmallInteger" or "Same" or
            "TryRead" or "get_Failed" or "get_HasData",
        CryptoTypes + "CryptographicException" or "System.ArgumentException" or "System.ArgumentOutOfRangeException" => call.Name == ".ctor",
        CryptoTypes + "RSA" or CryptoTypes + "ECDsa" => call.Name is "Create" or "TryImportSubjectPublicKeyInfo" or "VerifyData",
        CryptoTypes + "HashAlgorithmName" => call.Name is "get_Kind" or "get_SHA256" or "get_SHA384" or "get_SHA512",
        CryptoTypes + "HashState" => call.Name is "Hash" or "SizeOf",
        CryptoTypes + "RSASignaturePadding" => call.Name == "get_Pkcs1",
        "Clock" => call.Name == "get_UnixMilliseconds",
        "System.DateTime" => call.Name is "ToUniversalTime" or "get_Now",
        "System.DateTimeOffset" => call.Name is ".ctor" or "FromUnixTimeSeconds" or "ToUnixTimeSeconds" or "get_LocalDateTime",
        "System.Convert" => call.Name == "TryFromBase64Chars",
        "System.String" => call.Name is "Concat" or "get_Length" or "op_Equality" or "Equals" or "get_Chars",
        "System.Object" or "System.ArgumentNullException" => call.Name == ".ctor",
        "System.Math" => call.Name == "Max",
        "System.Threading.Volatile" => call.FullName is "System.Boolean System.Threading.Volatile::Read(System.Boolean&)" or
            "System.Void System.Threading.Volatile::Write(System.Boolean&,System.Boolean)",
        "System.MemoryExtensions" => call.Name is "AsSpan" or "IndexOf",
        Address => call.Name is "TryParse" or "GetAddressBytes",
        Sockets + "ObjectHome" => call.Name is "Here" or "Enter" or "get_IsHeap",
        Sockets + "ObjectHome/Scope" => call.Name == "Dispose",
        _ => FromCore(call.DeclaringType) && call.DeclaringType.Name is "ReadOnlySpan`1" or "Span`1" &&
            call.Name is ".ctor" or "GetPinnableReference" or "Slice" or "ToArray" or "get_IsEmpty" or "get_Item" or
                "get_Length" or "op_Implicit" or "Clear" or "CopyTo"
    };
}
