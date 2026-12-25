using Mono.Cecil;
using Mono.Cecil.Cil;
using R = ZeroBitcode.TemporaryReceiver;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    const string HmacType = CryptoTypes + "HMACSHA256";
    const string RandomType = CryptoTypes + "RandomNumberGenerator";
    const string Operations = CryptoTypes + "CryptographicOperations";
    const string CipherType = CryptoTypes + "ChaCha20Poly1305";
    const string RsaType = CryptoTypes + "RSA";
    const string Asymmetric = CryptoTypes + "AsymmetricAlgorithm";
    const string HashName = CryptoTypes + "HashAlgorithmName";
    const string PaddingType = CryptoTypes + "RSASignaturePadding";
    const string MacBytes = $"System.Byte[] {HmacType}::HashData(System.Byte[],System.Byte[])";
    const string CompareBytes = $"System.Boolean {Operations}::FixedTimeEquals({ReadBytes},{ReadBytes})";
    const string RandomBytes = $"System.Byte[] {RandomType}::GetBytes(System.Int32)";
    const string NewCipher = $"System.Void {CipherType}::.ctor(System.Byte[])";
    const string MessageArrays = "(System.Byte[],System.Byte[],System.Byte[],System.Byte[],System.Byte[])";
    const string SealMessage = $"System.Void {CipherType}::Encrypt{MessageArrays}";
    const string OpenMessage = $"System.Void {CipherType}::Decrypt{MessageArrays}";
    const string NewRsa = $"{RsaType} {RsaType}::Create()";
    const string ImportPublicKey = $"System.Void {RsaType}::ImportSubjectPublicKeyInfo({ReadBytes},System.Int32&)";
    const string Sha256Name = $"{HashName} {HashName}::get_SHA256()";
    const string Pkcs1Padding = $"{PaddingType} {PaddingType}::get_Pkcs1()";
    const string VerifySignature = $"System.Boolean {RsaType}::VerifyData(System.Byte[],System.Byte[],{HashName},{PaddingType})";

    const string HexBytes = "System.String System.Convert::ToHexString(System.Byte[])";
    static bool IsHexString(MethodReference call) => call is
        { HasThis: false, DeclaringType.Scope: AssemblyNameReference { Name: "System.Private.CoreLib" },
            FullName: HexBytes };

    static Value? CryptoCall(MethodReference call, Value[] args, Lazy<HashSet<string>> contracts, Value fresh)
    {
        if (IsHexString(call) && contracts.Value.Contains(CheckedCore)) return fresh.Read();
        if (call.HasThis && FromCore(call.DeclaringType) && call.FullName == "System.Void System.IDisposable::Dispose()" &&
            (args[0].Is(R.MessageCipher) || args[0].Is(R.Rsa))) return default(Value);
        if (call.DeclaringType.Scope is not AssemblyNameReference { Name: "BflatLib" } ||
            call.FullName is not (MacBytes or RandomBytes or CompareBytes or SealMessage or OpenMessage or
                NewRsa or Sha256Name or Pkcs1Padding or VerifySignature) || !contracts.Value.Contains(call.FullName))
            return null;
        return call.FullName switch
        {
            MacBytes or RandomBytes when !call.HasThis => fresh,
            CompareBytes when !call.HasThis => default(Value),
            NewRsa when !call.HasThis => fresh with { Receiver = R.Rsa },
            Sha256Name or Pkcs1Padding when !call.HasThis => default(Value),
            SealMessage or OpenMessage when call.HasThis && args[0].Is(R.MessageCipher) => default(Value),
            VerifySignature when call.HasThis && args[0].Is(R.Rsa) => default(Value),
            _ => null
        };
    }

    // Check each core layout before recording its fingerprint. The input
    // array is borrowed and only the new string is written to.
    static void VerifyHexBytes(string core)
    {
        using var module = ModuleDefinition.ReadModule(core);
        var convert = module.GetType("System.Convert");
        var seen = new HashSet<MethodDefinition>();
        if (convert?.Methods.SingleOrDefault(m => m.FullName == HexBytes) is not { IsStatic: true } entry)
            throw new ToolFailure("temporary-contracts", $"Cannot verify {HexBytes} in {core}");
        Visit(entry);

        void Visit(MethodDefinition method)
        {
            if (!seen.Add(method)) return;
            if (!method.HasBody) throw new ToolFailure("temporary-contracts", $"Cannot verify {method.FullName}");
            foreach (var op in method.Body.Instructions)
            {
                if (op.Operand is FieldReference || op.OpCode.Code is Code.Calli or Code.Ldftn or Code.Ldvirtftn or
                    Code.Stind_Ref or Code.Stelem_Ref or Code.Stobj or Code.Cpobj or Code.Cpblk)
                    throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {method.FullName} at {op}");
                if (op.Operand is not MethodReference call) continue;
                if (call is MethodDefinition nested && nested.DeclaringType == convert) Visit(nested);
                else if (call.FullName is not ("System.Void System.ArgumentNullException::.ctor(System.String)" or
                    "System.String System.String::Allocate(System.Int32)" or "System.Char& System.String::get_FirstChar()" or
                    "System.Int32 System.String::get_Length()" or "System.Char System.String::get_Chars(System.Int32)" or
                    "System.Span`1<T> System.Runtime.InteropServices.MemoryMarshal::CreateSpan<System.Char>(T&,System.Int32)") &&
                    !(call.DeclaringType.FullName is ReadBytes or "System.Span`1<System.Char>" &&
                        call.Name is ".ctor" or "get_Length" or "get_Item"))
                    throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {method.FullName} through {call.FullName}");
            }
        }
    }

    // Follow the array wrappers into their span overloads. Only the local
    // RSA object can keep imported key material. Caller buffers contain
    // bytes, never references. No user-provided algorithm can dispatch here.
    static void VerifyCrypto(ModuleDefinition module, List<string> signatures)
    {
        var types = new[] { HmacType, RandomType, Operations, CipherType, RsaType, Asymmetric,
            HashName, PaddingType }.Select(module.GetType).ToHashSet();
        if (types.Contains(null)) throw new ToolFailure("temporary-contracts", "Missing cryptography type.");
        var entries = types.SelectMany(t => t.Methods).ToDictionary(m => m.FullName);
        var seen = new HashSet<MethodDefinition>();
        void Visit(MethodDefinition method)
        {
            if (!seen.Add(method)) return;
            if (!method.HasBody) throw new ToolFailure("temporary-contracts", $"Cannot verify {method.FullName}");
            foreach (var op in method.Body.Instructions)
            {
                if (op.OpCode.Code is Code.Stsfld or Code.Calli or Code.Ldftn or Code.Ldvirtftn or
                        Code.Stind_Ref or Code.Stelem_Ref or Code.Stobj or Code.Cpobj or Code.Cpblk ||
                    op.OpCode.Code == Code.Ldsflda && op.Operand is not FieldDefinition
                        { DeclaringType.Name: "<PrivateImplementationDetails>", RVA: > 0 } ||
                    op.OpCode.Code == Code.Ldsfld && !(method.FullName == Pkcs1Padding &&
                        op.Operand is FieldDefinition { IsInitOnly: true, DeclaringType.FullName: PaddingType,
                            FieldType.FullName: PaddingType }) ||
                    op.OpCode.Code == Code.Ldflda && op.Operand is not FieldDefinition
                        { DeclaringType.FullName: CipherType, Name: "_key", FieldType.IsValueType: true } ||
                    op.OpCode.Code == Code.Stfld && (op.Operand is not FieldDefinition field ||
                        field.DeclaringType != method.DeclaringType ||
                        !(method.IsConstructor || method.DeclaringType.FullName == RsaType && method.Name == "TrySetKey" ||
                          method.DeclaringType.FullName == CipherType && field.FieldType.IsPrimitive)))
                    throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {method.FullName} at {op}");
                if (op.Operand is not MethodReference call) continue;
                if (call is MethodDefinition { IsPInvokeImpl: true, PInvokeInfo.EntryPoint: "getentropy",
                    FullName: $"System.Int32 {RandomType}::getentropy(System.Byte*,System.UIntPtr)" }) continue;
                if (call is MethodDefinition nested && types.Contains(nested.DeclaringType)) Visit(nested);
                else if (!CryptoLeaf(call))
                    throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {method.FullName} through {call.FullName}");
            }
        }

        const string rsaDispose = $"System.Void {Asymmetric}::Dispose()";
        const string cipherDispose = $"System.Void {CipherType}::Dispose()";
        var rsa = module.GetType(RsaType);
        if (!rsa.IsSealed || rsa.BaseType != module.GetType(Asymmetric) || !module.GetType(CipherType).IsSealed ||
            rsa.Interfaces.Any(i => i.InterfaceType.FullName == "System.IDisposable") ||
            rsa.Methods.Any(m => m.Name == "Dispose") || types.SelectMany(t => t.Methods)
                .Any(m => m.Overrides.Any(o => o.DeclaringType.FullName == "System.IDisposable")) ||
            !entries.TryGetValue(NewRsa, out var factory) || !factory.HasBody || factory.Body.HasExceptionHandlers ||
            factory.Body.Instructions is not [ { OpCode.Code: Code.Newobj, Operand: MethodDefinition
                { FullName: $"System.Void {RsaType}::.ctor()" } }, { OpCode.Code: Code.Ret } ])
            throw new ToolFailure("temporary-contracts", "ZERO035: Cannot verify algorithm creation or disposal.");

        // These two results are classified as independent of the scope.
        // One holds a literal, the other is a static singleton.
        if (!entries.TryGetValue(Sha256Name, out var hash) || hash.Body.Instructions is not [
                { OpCode.Code: Code.Ldstr }, { OpCode.Code: Code.Newobj, Operand: MethodDefinition
                    { FullName: $"System.Void {HashName}::.ctor(System.String)" } }, { OpCode.Code: Code.Ret }] ||
            !entries.TryGetValue(Pkcs1Padding, out var padding) || padding.Body.Instructions is not [
                { OpCode.Code: Code.Ldsfld, Operand: FieldDefinition { IsInitOnly: true, FieldType.FullName: PaddingType } },
                { OpCode.Code: Code.Ret }])
            throw new ToolFailure("temporary-contracts", "ZERO035: Cannot verify signature settings.");

        foreach (var name in new[] { MacBytes, CompareBytes, RandomBytes, NewCipher, SealMessage, OpenMessage,
            NewRsa, ImportPublicKey, VerifySignature, Sha256Name, Pkcs1Padding, rsaDispose, cipherDispose })
        {
            bool isStatic = name is MacBytes or CompareBytes or RandomBytes or NewRsa or Sha256Name or Pkcs1Padding;
            if (!entries.TryGetValue(name, out var method) || method.IsStatic != isStatic || !method.IsPublic ||
                (name is rsaDispose or cipherDispose ? !method.IsVirtual || !method.IsFinal : method.IsVirtual))
                throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify dispatch of {name}");
            Visit(method);
            signatures.Add(name);
        }
    }

    // Audited synchronous primitives operating on numeric values and spans.
    static bool CryptoLeaf(MethodReference call)
    {
        if (FromCore(call.DeclaringType) && call.DeclaringType.Name is "ReadOnlySpan`1" or "Span`1")
            return call.Name is ".ctor" or "get_Item" or "get_Length" or "get_IsEmpty" or "GetPinnableReference" or
                "Slice" or "ToArray" or "CopyTo" or "Clear" or "Fill" or "op_Implicit";
        return call.DeclaringType.FullName switch
        {
            "<PrivateImplementationDetails>" => call.Name is "InlineArrayAsSpan" or "InlineArrayAsReadOnlySpan",
            "System.Object" or "System.ArgumentException" or "System.ArgumentNullException" or
            "System.ArgumentOutOfRangeException" or "System.ObjectDisposedException" or
            CryptoTypes + "CryptographicException" or CryptoTypes + "AuthenticationTagMismatchException" => call.Name == ".ctor",
            "System.String" => call.Name is "op_Equality" or "op_Inequality" or "Concat",
            "System.Math" => call.Name == "Min",
            "System.MemoryExtensions" => call.Name == "AsSpan",
            "System.Buffers.Binary.BinaryPrimitives" => call.Name is "WriteUInt32BigEndian" or "WriteUInt64LittleEndian",
            CryptoTypes + "ChaCha20" => call.Name is "Initialize" or "Clear" or "NextBlock" or "Xor",
            CryptoTypes + "Poly1305" => call.Name is "Initialize" or "Append" or "Finish" or "PadTo16",
            CryptoTypes + "HmacState" => call.Name == "Mac",
            CryptoTypes + "HashState" => call.Name is "Initialize" or "Append" or "Hash" or "Finish" or "SizeOf",
            CryptoTypes + "Modulus" => call.Name is "Create" or "TrimZeros" or "FromBytes" or "ToBytes" or
                "ToMontgomery" or "FromMontgomery" or "Power" or "IsReduced",
            CryptoTypes + "Oids" => call.Name == "get_RsaEncryption",
            CryptoTypes + "DerReader" => call.Name is ".ctor" or "Read" or "ReadSequence" or "ReadBitStringBytes" or
                "ReadOid" or "ReadUnsignedInteger" or "Same" or "End" or "get_Failed" or "get_HasData",
            _ => false
        };
    }
}
