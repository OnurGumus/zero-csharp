using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;
using R = ZeroBitcode.TemporaryReceiver;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    const string CachePackage = "ZeroCSharp.MemoryCache";
    const string Caching = "Microsoft.Extensions.Caching.Memory.";
    const string Cache = Caching + "MemoryCache";
    const string CacheApi = Caching + "IMemoryCache";
    const string CacheMethods = Caching + "CacheExtensions";

    // Only a fresh default options object. A supplied clock could publish
    // temporary objects from its GetUtcNow implementation.
    static bool LocalCache(Op op, HashSet<Op> region, HashSet<Op> targets, Lazy<HashSet<string>> contracts) =>
        op.Operand is MethodReference { HasThis: true, FullName: $"System.Void {Cache}Options::.ctor()",
            DeclaringType.Scope: AssemblyNameReference { Name: CachePackage } } &&
        op.Next is { OpCode.Code: Code.Newobj, Operand: MethodReference { HasThis: true,
            FullName: $"System.Void {Cache}::.ctor({Cache}Options)",
            DeclaringType.Scope: AssemblyNameReference { Name: CachePackage } } } next &&
        region.Contains(next) && !targets.Contains(next) && contracts.Value.Contains(CachePackage);

    static bool CacheLookup(MethodReference call) =>
        call is GenericInstanceMethod { DeclaringType.Scope: AssemblyNameReference { Name: CachePackage } } &&
        (call.HasThis
            ? call.FullName == $"System.Boolean {Cache}::TryGetValue<System.Int32>(System.String,!!0&)"
            : call.FullName == $"System.Boolean {CacheMethods}::TryGetValue<System.Int32>({CacheApi},System.Object,!!0&)");

    // String keys cannot dispatch equality or hashing to user code. Both
    // the key and the boxed value may stay in the dictionary until disposal.
    static Value? CacheCall(MethodReference call, Value[] inputs, Lazy<HashSet<string>> contracts)
    {
        if (inputs.Length == 0 || !inputs[0].Is(R.MemoryCache)) return null;
        if (call.HasThis && FromCore(call.DeclaringType) &&
            call.FullName == "System.Void System.IDisposable::Dispose()") return default(Value);
        if (call.DeclaringType.Scope is not AssemblyNameReference { Name: CachePackage } ||
            !contracts.Value.Contains(CachePackage)) return null;
        if (call.HasThis && call.FullName == $"System.Void {Cache}::Dispose()") return default(Value);
        if (inputs.Length < 2 || inputs[1].Receiver != R.StringKey) return null;
        if (call.HasThis && call.FullName == $"System.Void {Cache}::Remove(System.Object)") return default(Value);
        if (call is GenericInstanceMethod { HasThis: true, DeclaringType.FullName: Cache, Name: "Get",
            GenericArguments: [{ MetadataType: MetadataType.Int32 or MetadataType.String } result] } &&
            Takes(call, "System.String") && call.ReturnType.FullName == "!!0")
            return inputs[0].Read(result.MetadataType == MetadataType.Int32);
        if (call is not GenericInstanceMethod { HasThis: false, DeclaringType.FullName: CacheMethods,
            GenericArguments: [{ MetadataType: MetadataType.Int32 or MetadataType.String } type] } ||
            call.ReturnType.FullName != "!!0") return null;
        // Treat string results as borrowed even if Set happens to return
        // its original argument in this version of the package.
        if (call.Name == "Set" && (Takes(call, CacheApi, "System.Object", "!!0") ||
            Takes(call, CacheApi, "System.Object", "!!0", "System.TimeSpan")) ||
            call.Name == "Get" && Takes(call, CacheApi, "System.Object"))
            return inputs[0].Read(type.MetadataType == MetadataType.Int32);
        return null;
    }

    // Check the synchronous path, including the extension methods that
    // select the concrete Store implementation and dispatch TryGetValue.
    static void CacheContracts(string file, List<string> signatures)
    {
        using var module = ModuleDefinition.ReadModule(file);
        TypeDefinition Require(string name) => module.GetType(name) ??
            throw new ToolFailure("temporary-contracts", $"Cannot find {name} in '{file}'.");
        var cache = Require(Cache);
        var options = Require(Cache + "Options");
        var extensions = Require(CacheMethods);
        var entry = Require(Cache + "/Entry");
        var storage = Require(Caching + "CacheStorage");
        var strings = Require(Caching + "StringStorage");
        if (!strings.IsSealed || strings.BaseType != storage || storage.BaseType.FullName != "System.Object" ||
            storage.Fields.Concat(strings.Fields).Any(f => !f.IsStatic) ||
            module.GetTypes().Any(t => t.BaseType == storage && t != strings) ||
            strings.Methods.Any(m => m.HasOverrides))
            throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify MemoryCache storage in '{file}'.");
        VerifyCheckedStrings(cache);
        if (module.Assembly.Name.Name != CachePackage || !cache.IsSealed || !options.IsSealed ||
            !entry.IsSealed || cache.Methods.Any(m => m.HasOverrides) || entry.Methods.Any(m => m.HasOverrides))
            throw new ToolFailure("temporary-contracts", $"Cannot verify MemoryCache dispatch in '{file}'.");

        // Include the interface fallback in Set, even though a concrete
        // MemoryCache currently takes the faster Store branch.
        var types = new[] { cache, options, extensions, entry, strings, Require(Cache + "EntryOptions"),
            Require(Cache + "/Item"), Require(Caching + "CacheCapacity") };
        foreach (var method in types.SelectMany(t => t.Methods))
        {
            if (method.DeclaringType == extensions && method.Name is "GetOrCreate" or "GetOrCreateAsync" ||
                method.DeclaringType == cache && method.Name == "Compact") continue;
            // A local cache has no storage policy. A shared cache can only
            // read or evict, so the allocation path in Copy is unreachable.
            if (method.DeclaringType == strings && (method.IsConstructor || method.Name == "Copy")) continue;
            if (!method.HasBody) throw new ToolFailure("temporary-contracts", $"Cannot verify {method.FullName}.");
            foreach (var op in method.Body.Instructions)
            {
                if (method.DeclaringType == options && method.Name == "set_CopyStrings" &&
                    op.OpCode.Code == Code.Ldsfld && op.Operand is FieldDefinition { IsInitOnly: true, Name: "Instance" } fInstance &&
                    fInstance.DeclaringType == strings && fInstance.FieldType == strings) continue;
                if (op.OpCode.Code is Code.Stsfld or Code.Ldsflda or Code.Stelem_Ref or Code.Calli or
                    Code.Ldftn or Code.Ldvirtftn or Code.Cpblk or Code.Cpobj ||
                    op.OpCode.Code == Code.Ldsfld && op.Operand is not FieldReference { FullName: "System.TimeSpan System.TimeSpan::Zero" } ||
                    op.OpCode.Code is Code.Stind_Ref or Code.Stobj && method.Name != "TryGetValue" ||
                    op.OpCode.Code == Code.Stfld && op.Operand is FieldReference f &&
                        f.DeclaringType != method.DeclaringType && f.DeclaringType.FullName != Cache + "/Item")
                    throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify MemoryCache in {method.FullName} at {op}.");
                if (op.Operand is not MethodReference call) continue;
                if (call.DeclaringType.Scope == module)
                {
                    if (call.DeclaringType == storage && (call.Name is "CheckKey" or "Read" or "Release" ||
                        method.DeclaringType == cache && method.Name == "Store" && call.Name is "CheckValue" or "Copy"))
                        continue;
                    if (call.DeclaringType.FullName == CacheApi && call.Name is "TryGetValue" or "CreateEntry" ||
                        call.DeclaringType.FullName == Caching + "ICacheEntry" && call.Name.StartsWith("set_") ||
                        call.DeclaringType != strings && types.Contains(call.DeclaringType) && call.Name is not ("GetOrCreate" or "GetOrCreateAsync" or "Compact"))
                        continue;
                }
                else if (CacheLeaf(call)) continue;
                throw new ToolFailure("temporary-contracts", $"Cannot verify {method.FullName} through {call.FullName}.");
            }
        }
        signatures.Add(CachePackage + " " + Fingerprint(file));
    }

    // The getter must check both immutable fields before returning the
    // shared receiver. A custom clock or a non-string key can run user code.
    static void VerifyCheckedStrings(TypeDefinition cache)
    {
        var getter = cache.Methods.Single(m => m.Name == "get_CheckedStrings");
        if (getter.HasBody && !getter.Body.HasExceptionHandlers && getter.Body.Instructions.ToArray() is
            [{ OpCode.Code: Code.Ldarg_0 },
             { OpCode.Code: Code.Ldfld, Operand: FieldDefinition { Name: "_storage", IsInitOnly: true } policy },
             { OpCode.Code: Code.Brfalse or Code.Brfalse_S } missing,
             { OpCode.Code: Code.Ldarg_0 },
             { OpCode.Code: Code.Ldfld, Operand: FieldDefinition { Name: "_time", IsInitOnly: true } clock },
             { OpCode.Code: Code.Call, Operand: MethodReference { FullName: "System.TimeProvider System.TimeProvider::get_System()" } },
             { OpCode.Code: Code.Beq or Code.Beq_S } valid,
             { OpCode.Code: Code.Ldstr } error, { OpCode.Code: Code.Newobj }, { OpCode.Code: Code.Throw },
             { OpCode.Code: Code.Ldarg_0 } receiver, { OpCode.Code: Code.Ret }] &&
            policy.DeclaringType == cache && clock.DeclaringType == cache &&
            missing.Operand == error && valid.Operand == receiver) return;
        throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify MemoryCache in {getter.FullName}.");
    }

    static bool CacheLeaf(MethodReference call)
    {
        var type = call.DeclaringType;
        if (type.Scope.Name == "BflatLib")
            return call.FullName is "System.Void Arena::Destroy()" or
                $"{CharSpanName} System.MemoryExtensions::AsSpan(System.String)" ||
                (type.FullName, call.Name) is ("System.Threading.Lock", ".ctor" or "EnterScope") or
                ("System.Threading.Lock/Scope", "Dispose") or ("System.TimeProvider", "get_System" or "GetUtcNow");
        if (!FromCore(type)) return false;
        return type.GetElementType().FullName switch
        {
            "System.Collections.Generic.Dictionary`2" => call.Name is ".ctor" or "TryGetValue" or "set_Item" or
                "Remove" or "Clear" or "get_Count" or "GetEnumerator" or "get_Capacity" or "EnsureCapacity",
            "System.Collections.Generic.Dictionary`2/Enumerator" => call.Name is "get_Current" or "MoveNext",
            "System.Collections.Generic.KeyValuePair`2" => call.Name is "get_Key" or "get_Value",
            "System.Nullable`1" => call.Name is ".ctor" or "get_HasValue" or "get_Value" or "GetValueOrDefault",
            "System.DateTimeOffset" => call.Name is "get_UtcTicks" or "op_Addition",
            "System.TimeSpan" => call.Name is "FromMinutes" or "get_Ticks" or "op_LessThanOrEqual",
            "System.TimeProvider" => call.Name is "get_System" or "GetUtcNow",
            "System.Threading.Lock" => call.Name is ".ctor" or "EnterScope",
            "System.Threading.Lock/Scope" or "System.IDisposable" => call.Name == "Dispose",
            "System.OperatingSystem" => call.Name == "IsWasi",
            "System.Math" => call.Name == "Min",
            "System.ArgumentNullException" => call.Name == "ThrowIfNull",
            "System.String" => call.FullName == $"System.Void System.String::.ctor({CharSpanName})",
            "System.ArgumentException" or "System.OutOfMemoryException" or
            "System.Object" or "System.ArgumentOutOfRangeException" or "System.ObjectDisposedException" or
                "System.InvalidOperationException" => call.Name == ".ctor",
            _ => false
        };
    }
}
