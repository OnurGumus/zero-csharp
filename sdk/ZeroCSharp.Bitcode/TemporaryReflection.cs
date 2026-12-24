using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;
using R = ZeroBitcode.TemporaryReceiver;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    const string ReflectionApi = "Zero.Reflection";
    const string ReflectProperty = "Zero.Reflection.Property";
    const string Constructor = "Zero.Reflection.Constructor";
    const string InvokeConstructor = $"System.Object {Constructor}::Invoke(System.Object[])";
    const string ReadProperty = $"System.Object {ReflectProperty}::GetValue(System.Object)";
    const string PropertyName = $"System.String {ReflectProperty}::get_Name()";

    const string ReflectionUnbox = "FSharp.Core UnboxGeneric ";
    const string Intrinsics = "Microsoft.FSharp.Core.LanguagePrimitives/IntrinsicFunctions";

    static void VerifyReflectionUnbox(string file, List<string> signatures)
    {
        using var module = ModuleDefinition.ReadModule(file);
        var unbox = module.GetType(Intrinsics).Methods.Single(m => m.Name == "UnboxGeneric");
        if (unbox.IsStatic && !unbox.Body.HasExceptionHandlers && unbox.Body.Instructions is [
            { OpCode.Code: Code.Ldarg_0 }, { OpCode.Code: Code.Unbox_Any, Operand: GenericParameter { Position: 0 } },
            { OpCode.Code: Code.Ret }])
            signatures.Add(ReflectionUnbox + Fingerprint(file));
    }

    // Keep the compiler's output untouched. The native check independently
    // verifies the factories in the actual rewritten program.
    static void PrepareReflection(ModuleDefinition module, DefaultAssemblyResolver resolver, string[] references, bool full)
    {
        string file = references.First(path =>
            string.Equals(System.Reflection.AssemblyName.GetAssemblyName(path).Name, ReflectionApi,
                StringComparison.OrdinalIgnoreCase));
        foreach (string dir in references.Select(r => Path.GetDirectoryName(Path.GetFullPath(r))!).Distinct())
            resolver.AddSearchDirectory(dir);
        var options = new ReaderParameters { AssemblyResolver = resolver };
        using var api = ModuleDefinition.ReadModule(file, options);
        using var core = ModuleDefinition.ReadModule(Path.Combine(Path.GetDirectoryName(file)!,
            "System.Private.CoreLib.dll"), options);
        try
        {
            new Reflection(module, api, core).Rewrite(full);
        }
        catch (AssemblyResolutionException e)
        {
            throw new ToolFailure("reflect", $"error ZERO034: cannot rewrite {module.FileName}: {e.Message}");
        }
    }

    // Property and Constructor carry arbitrary delegates. Only the sealed
    // wrappers in the verified SDK, with delegates checked below, may run.
    static void VerifyReflectionApi(string file, List<string> signatures)
    {
        using var module = ModuleDefinition.ReadModule(file);
        var property = module.GetType(ReflectProperty);
        var constructor = module.GetType(Constructor);
        var callable = module.GetType("Zero.Reflection.Callable");
        if (module.Assembly.Name.Name != ReflectionApi || !property.IsSealed || !constructor.IsSealed ||
            constructor.BaseType != callable)
            throw new ToolFailure("temporary-contracts", "Cannot verify reflection descriptors.");
        foreach (var m in property.Methods.Concat(constructor.Methods).Concat(callable.Methods)
            .Concat(module.GetType("Zero.Reflection.Reflect").Methods))
        {
            if (!m.IsConstructor && m.Name is not ("GetValue" or "get_Name" or "Invoke" or "Call" or
                "get_ParameterCount" or "Argument" or "UnknownType")) continue;
            if (!m.HasBody || m.Body.HasExceptionHandlers || m.IsVirtual)
                throw new ToolFailure("temporary-contracts", $"Cannot verify {m.FullName}");
            foreach (var op in m.Body.Instructions)
            {
                if (op.OpCode.Code is Code.Stsfld or Code.Ldsfld or Code.Ldsflda or Code.Stind_Ref or
                    Code.Stelem_Ref or Code.Calli or Code.Ldftn or Code.Ldvirtftn ||
                    op.OpCode.Code == Code.Stfld && !(m.IsConstructor &&
                        op.Operand is FieldDefinition f && f.DeclaringType == m.DeclaringType))
                    throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {m.FullName} at {op}");
                if (op.Operand is not MethodReference call) continue;
                if (call is MethodDefinition local && local.DeclaringType == callable &&
                    local.Name is ".ctor" or "Call" or "get_ParameterCount") continue;
                if (FromCore(call.DeclaringType) && call.FullName is
                    "System.Void System.Object::.ctor()" or
                    "System.Void System.ArgumentNullException::ThrowIfNull(System.Object,System.String)" or
                    "System.Void System.ArgumentException::.ctor(System.String)" or
                    "System.Void System.NotSupportedException::.ctor(System.String)" or
                    "!1 System.Func`2<System.Object,System.Object>::Invoke(!0)" or
                    "!2 System.Func`3<System.Object,System.Object[],System.Object>::Invoke(!0,!1)") continue;
                throw new ToolFailure("temporary-contracts", $"Cannot verify {m.FullName} through {call.FullName}");
            }
        }
        signatures.Add(ReflectionApi + " " + Fingerprint(file));
    }

    static Value? ReflectionCall(MethodDefinition method, Op op, MethodReference call, Value[] args,
        HashSet<Op> region, HashSet<Op> targets, Lazy<HashSet<string>> contracts, Value fresh)
    {
        if (call is GenericInstanceMethod { HasThis: false, Name: "UnboxGeneric",
                DeclaringType: { FullName: Intrinsics, Scope.Name: "FSharp.Core" },
                GenericArguments: [TypeDefinition { IsValueType: false, IsSealed: true }] } &&
            Takes(call, "System.Object") && region.Contains(op.Previous) && !targets.Contains(op) &&
            op.Previous.Operand is MethodReference { FullName: InvokeConstructor, DeclaringType.Scope.Name: ReflectionApi } &&
            contracts.Value.Contains(ReflectionUnbox)) return args[0];
        if (call.HasThis && call.DeclaringType.Scope.Name == ReflectionApi)
        {
            if (args[0].Receiver == R.Property && call.FullName == PropertyName) return args[0].Read();
            if (args[0].Receiver == R.Property && call.FullName == ReadProperty)
                return fresh.Read() with { Receiver = R.ReflectedValue };
            if (args[0].Receiver == R.Constructor && call.FullName == InvokeConstructor) return fresh;
        }
        if (call.FullName == "System.Void System.Console::WriteLine(System.Object)" &&
            call.DeclaringType.Scope.Name == "BflatLib" && args[0].Receiver == R.ReflectedValue)
            return default(Value);
        if (call.FullName == "System.Type System.Object::GetType()" && FromCore(call.DeclaringType) &&
            op.Next?.Operand is MethodDefinition { ReturnType.FullName: ReflectProperty + "[]" } && region.Contains(op.Next))
            return default(Value);
        if (call is not MethodDefinition { HasBody: true, IsStatic: true, Name: "Create",
            ReturnType: ArrayType { ElementType.Scope.Name: ReflectionApi } result } factory ||
            result.ElementType.FullName is not (ReflectProperty or Constructor)) return null;
        bool properties = result.ElementType.FullName == ReflectProperty;
        if (!contracts.Value.Contains(ReflectionApi) || !VerifiedFactory(factory, properties) ||
            !ReadOnlyArrayUse(method, op, region, targets))
            throw Unknown(method, op, "an unverified reflection factory or mutable descriptor list");
        return fresh with { Receiver = properties ? R.Properties : R.Constructors };
    }

    // A descriptor or address array is mutable, even through an object[] alias.
    // Accept only direct indexing and the local used by an array loop.
    static bool ReadOnlyArrayUse(MethodDefinition method, Op query, HashSet<Op> region, HashSet<Op> targets)
    {
        bool Index(Op index) => index.OpCode.Code is Code.Ldloc or Code.Ldloc_S or
            >= Code.Ldloc_0 and <= Code.Ldloc_3 or >= Code.Ldc_I4_0 and <= Code.Ldc_I4 &&
            region.Contains(index) && !targets.Contains(index) && region.Contains(index.Next) &&
            !targets.Contains(index.Next) && index.Next.OpCode.Code is Code.Ldelem_Ref or Code.Ldelem_Any;
        var store = query.Next;
        if (!region.Contains(store) || targets.Contains(store)) return false;
        if (Index(store)) return true;
        if (!StoreLocal(store)) return false;
        foreach (var i in method.Body.Instructions)
        {
            if (i == store || Local(i) != Local(store) || !region.Contains(i)) continue;
            if (i.OpCode.Code is not (Code.Ldloc or Code.Ldloc_S or >= Code.Ldloc_0 and <= Code.Ldloc_3) ||
                !(Index(i.Next) || region.Contains(i.Next) && !targets.Contains(i.Next) && i.Next.OpCode.Code == Code.Ldlen))
                return false;
        }
        return true;
    }

    static bool SimpleModel(TypeDefinition type) =>
        type.IsSealed && !type.IsValueType && !type.IsExplicitLayout && !type.HasGenericParameters &&
        type.BaseType is { FullName: "System.Object" } parent && FromCore(parent) &&
        !type.Methods.Any(m => m.Name is ".cctor" or "Finalize" || m.HasOverrides && m.IsGetter);

    static bool ColumnType(TypeReference type) =>
        FromCore(type) && type.MetadataType is MetadataType.Int32 or MetadataType.String;

    // Only automatic getters, and constructors that just initialize
    // fields. An arbitrary getter can publish even a read-only receiver.
    static bool SimpleCallback(MethodDefinition callback, bool properties)
    {
        if (!callback.IsStatic || !callback.HasBody || callback.Body.HasExceptionHandlers ||
            callback.HasGenericParameters) return false;
        var body = callback.Body.Instructions;
        if (properties)
        {
            return body.Count is 4 or 5 && body[0].OpCode.Code == Code.Ldarg_0 &&
                body[1].OpCode.Code == Code.Castclass && body[1].Operand is TypeDefinition owner &&
                SimpleModel(owner) && body[2].OpCode.Code == Code.Callvirt &&
                body[2].Operand is MethodDefinition { IsGetter: true } get && get.DeclaringType == owner &&
                AccessorField(get) is { } field && ColumnType(field.FieldType) && ColumnType(get.ReturnType) &&
                body[^1].OpCode.Code == Code.Ret && (body.Count == 4
                    ? get.ReturnType.MetadataType == MetadataType.String
                    : body[3] is { OpCode.Code: Code.Box, Operand: TypeReference { MetadataType: MetadataType.Int32 } });
        }
        if (body.Count < 2 || body[^1].OpCode.Code != Code.Ret ||
            body[^2] is not { OpCode.Code: Code.Newobj, Operand: MethodDefinition
                { IsConstructor: true, HasBody: true, Body.HasExceptionHandlers: false } ctor } ||
            !SimpleModel(ctor.DeclaringType) || body.Count != 4 * ctor.Parameters.Count + 2) return false;
        foreach (var parameter in ctor.Parameters)
        {
            int i = 4 * parameter.Index;
            if (!ColumnType(parameter.ParameterType) || body[i].OpCode.Code != Code.Ldarg_1 ||
                body[i + 1].OpCode.Code != Code.Ldc_I4 || body[i + 2].OpCode.Code != Code.Ldelem_Ref ||
                body[i + 3] is not { OpCode.Code: Code.Call, Operand: GenericInstanceMethod
                    { DeclaringType: { FullName: "Zero.Reflection.Reflect", Scope.Name: ReflectionApi },
                      Name: "Argument", GenericArguments: [var type] } } ||
                !ColumnType(type) || type.FullName != parameter.ParameterType.FullName) return false;
        }
        return ctor.Body.Instructions.All(i => i.OpCode.Code switch
        {
            Code.Nop or Code.Ret or Code.Ldarg or Code.Ldarg_S or >= Code.Ldarg_0 and <= Code.Ldarg_3 => true,
            Code.Stfld => i.Operand is FieldDefinition f && f.DeclaringType == ctor.DeclaringType && ColumnType(f.FieldType),
            Code.Call or Code.Callvirt => i.Operand is MethodReference { FullName: "System.Void System.Object::.ctor()" } m &&
                FromCore(m.DeclaringType),
            _ => false
        });
    }

    // Validate the generated program itself, including every branch of
    // a runtime type query. Never infer a guarantee from a factory name.
    static bool VerifiedFactory(MethodDefinition factory, bool properties)
    {
        if (!factory.HasBody || !factory.IsStatic || factory.Body.HasExceptionHandlers ||
            factory.DeclaringType.Methods.Any(m => m.IsConstructor)) return false;
        var il = factory.Body.Instructions;
        if (factory.HasParameters)
        {
            if (!properties || !Takes(factory, "System.Type") || il.Count < 10 || il.Count % 8 != 2 ||
                il[^2] is not { OpCode.Code: Code.Call, Operand: MethodReference
                    { DeclaringType.Scope.Name: ReflectionApi, FullName: "System.NotSupportedException Zero.Reflection.Reflect::UnknownType()" } } ||
                il[^1].OpCode.Code != Code.Throw) return false;
            for (int i = 0; i < il.Count - 2; i += 8)
                if (il[i].OpCode.Code != Code.Ldarg_0 || il[i+1].OpCode.Code != Code.Ldtoken ||
                    !CoreCall(il[i+2], FromHandle) ||
                    !CoreCall(il[i+3], "System.Boolean System.Type::op_Equality(System.Type,System.Type)") ||
                    il[i+4].OpCode.Code != Code.Brfalse || il[i+4].Operand != il[i+7] ||
                    il[i+5] is not { OpCode.Code: Code.Call, Operand: MethodDefinition { HasParameters: false } create } ||
                    !VerifiedFactory(create, true) || il[i+6].OpCode.Code != Code.Ret || il[i+7].OpCode.Code != Code.Nop)
                    return false;
            return true;
        }
        static bool CoreCall(Op i, string name) => i.OpCode.Code == Code.Call &&
            i.Operand is MethodReference m && m.FullName == name && FromCore(m.DeclaringType);
        var descriptor = properties ? ReflectProperty : Constructor;
        if (il.Count < 3 || il[0].OpCode.Code != Code.Ldc_I4 || il[^1].OpCode.Code != Code.Ret ||
            il[1] is not { OpCode.Code: Code.Newarr, Operand: TypeReference { Scope.Name: ReflectionApi } type } ||
            type.FullName != descriptor) return false;
        foreach (var i in il.Skip(2).SkipLast(1))
        {
            bool safe = i.OpCode.Code switch
            {
                Code.Dup or Code.Ldc_I4 or Code.Ldstr or Code.Ldnull or Code.Stelem_Ref => true,
                Code.Ldtoken => i.Operand is TypeReference t && ColumnType(t),
                Code.Call => CoreCall(i, FromHandle),
                Code.Newarr => i.Operand is TypeReference { FullName: "System.Type" } t && FromCore(t),
                Code.Ldftn => i.Operand is MethodDefinition callback && callback.DeclaringType == factory.DeclaringType &&
                    SimpleCallback(callback, properties),
                Code.Newobj when i.Operand is MethodReference { Name: ".ctor" } ctor =>
                    ctor.DeclaringType.Scope.Name == ReflectionApi && ctor.DeclaringType.FullName == descriptor ||
                    FromCore(ctor.DeclaringType) && ctor.DeclaringType.GetElementType().FullName ==
                        (properties ? "System.Func`2" : "System.Func`3") && i.Previous.OpCode.Code == Code.Ldftn,
                _ => false
            };
            if (!safe) return false;
        }
        return true;
    }
}
