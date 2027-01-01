using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    sealed class PrintfAssemblies : DefaultAssemblyResolver
    {
        public ModuleDefinition Read(string file)
        {
            var module = ModuleDefinition.ReadModule(file, new ReaderParameters { AssemblyResolver = this });
            RegisterAssembly(module.Assembly);
            return module;
        }
    }

    // Follow what a printf call runs, from the functions the compiler inlines
    // into the program down to the console and zerocore. Nothing on the way
    // may put an object in a static or in an object that was there before.
    // The functions in statics are made by static constructors, which
    // allocate outside every scope. What isn't known to be safe is refused.
    // This believes the types in the IL, which the compilers check: it's for a
    // mistake in these libraries, not for one that calls an object a number.
    static void VerifyPrintf(string library, string printf, string core, List<string> signatures)
    {
        using var assemblies = new PrintfAssemblies();
        var lib = assemblies.Read(library);
        var fsharp = assemblies.Read(core);
        var module = assemblies.Read(printf);
        var seen = new HashSet<(MethodDefinition, bool)>();

        foreach (string name in new[] { "PrintfRun", "PrintfBuilder", "PrintfSink`2",
            "PrintfToOut", "PrintfToOutLine", "PrintfToString" })
            foreach (var m in Type(module, name).Methods)
                if (!(name == "PrintfBuilder" && m.IsConstructor)) Visit(m);
        foreach (string name in new[] { "PrintfFormat`4", "PrintfFormat`5", "FSharpFunc`2" })
            foreach (var m in Type(fsharp, name).Methods)
                if (!m.IsAbstract && (m.IsConstructor || m.Name is "get_Value" or "get_Captures" or "InvokeFast")) Visit(m);
        foreach (var type in Type(fsharp, "OptimizedClosures").NestedTypes)
            if (type.Name.StartsWith("FSharpFunc`", StringComparison.Ordinal))
                foreach (var m in type.Methods)
                    if (!m.IsAbstract && (m.IsConstructor || m.Name == "Invoke")) Visit(m);
        Visit(Type(fsharp, "ExtraTopLevelOperators").Methods.Single(m => m.Name == "PrintFormatToStringThen"));
        Visit(lib.GetType("Arena/FormatScope").Methods.Single(m => m.Name == "Dispose"));
        // The check of the program takes the result of these for what it gave.
        foreach (var (type, name) in new[] { (Type(module, "PrintfRun"), "Keep"),
            (Type(fsharp, "PrintfFormat`4"), "get_Value"), (Type(fsharp, "PrintfFormat`4"), "get_Captures") })
        {
            var m = type.Methods.Single(m => m.Name == name);
            var il = m.Body.Instructions.Where(op => op.OpCode.Code != Code.Nop).ToArray();
            if (!(il[0].OpCode.Code == Code.Ldarg_0 && il[^1].OpCode.Code == Code.Ret &&
                (name == "Keep" ? il.Length == 2 : il.Length == 3 && il[1].OpCode.Code == Code.Ldfld)))
                throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {m.FullName}: it must only return what it was given");
        }
        // And what an output returns outlives the format scope.
        foreach (string name in new[] { "PrintfToOut", "PrintfToOutLine", "PrintfToString" })
        {
            var write = Type(module, name).Methods.Single(m => m.Name.EndsWith("Write", StringComparison.Ordinal));
            if (!Returns(write, op => op.OpCode.Code == Code.Ldnull))
                throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {write.FullName}: it must return null");
        }
        signatures.Add(PrintfAssembly + " " + Fingerprint(printf));
        signatures.Add(PrintfCore + " " + Fingerprint(core));

        static TypeDefinition Type(ModuleDefinition from, string name) => from.GetType(FSharpNamespace + name) ??
            throw new ToolFailure("temporary-contracts", $"Cannot find {name} in {from.Name}");

        void Visit(MethodDefinition m, bool fromConstructor = false)
        {
            // Console output does not follow a continuation supplied to
            // the sink. No constructor or helper it calls may invoke it.
            fromConstructor |= m.IsConstructor;
            if (!seen.Add((m, fromConstructor))) return;
            if (!m.HasBody) throw new ToolFailure("temporary-contracts", $"Cannot inspect {m.FullName}");
            bool own = m.Module != lib;
            var targets = JumpTargets(m);
            bool opens = m.Body.Instructions.Any(OpensFormatScope);
            // What opens a format scope also closes it, so no caller works in one unseen.
            var (scope, inside) = own && opens ? InFormatScope(m) : default;
            foreach (var op in m.Body.Instructions)
            {
                bool allowed = op.OpCode.Code switch
                {
                    Code.Call or Code.Callvirt or Code.Newobj => true, // checked below
                    // What doesn't fit in the buffer goes to the scope's allocator.
                    Code.Calli => m.FullName == "System.Void* Arena::AllocateFormatObject(System.Void*,System.UIntPtr)",
                    Code.Ldfld => true,
                    // default(T) in a local of that type, so not over an open scope.
                    Code.Initobj => !own || op.Operand is GenericParameter cleared && !targets.Contains(op) &&
                        op.Previous is { OpCode.Code: Code.Ldloca or Code.Ldloca_S, Operand: VariableDefinition local } && local.VariableType == cleared,
                    // A constructor's this is new. It must stay that.
                    Code.Ldarga or Code.Ldarga_S when own => !m.IsConstructor || ((ParameterDefinition)op.Operand).Index >= 0,
                    Code.Ldarga or Code.Ldarga_S => true,
                    Code.Ldsfld when own => FunctionConstructor(op) != null,
                    Code.Stfld when own => Initializes(m, op, targets),
                    Code.Stelem_Ref or Code.Stelem_Any when own => FillsNewArray(op, targets),
                    // A value of the printf, or a text: no struct of the library's.
                    Code.Box when own => op.Operand is GenericParameter or TypeReference { MetadataType: MetadataType.String },
                    Code.Newarr or Code.Ldlen or Code.Ldelem_Any or Code.Ldelem_U2 or Code.Stelem_I2 or Code.Isinst or Code.Unbox_Any or
                        Code.Constrained or Code.Tail or Code.Throw or Code.Leave or Code.Leave_S or Code.Endfinally when own => true,
                    // The library works on numbers and native memory: no
                    // object that was there before, and none to keep.
                    Code.Ldsfld or Code.Ldsflda or Code.Stsfld or Code.Ldflda or Code.Stfld when !own =>
                        NativeType(((FieldReference)op.Operand).FieldType),
                    Code.Ldftn or Code.Sizeof or (>= Code.Ldind_I1 and <= Code.Ldind_R8) or (>= Code.Stind_I1 and <= Code.Stind_R8) => !own,
                    var code => Plain(code)
                };
                // A builder that stays would grow into the scope's memory. So one
                // is only ever in a local or an argument, and not around a
                // format scope, which takes back what it grew into.
                if (own && op.Operand is MemberReference used && (KeepsBuilder(used) || opens &&
                    (IsBuilder(used.DeclaringType) || used is MethodReference to && to.Parameters.Any(p => IsBuilder(p.ParameterType))))) allowed = false;
                if (!allowed) throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {m.FullName} at {op}");
                if (op.OpCode.Code == Code.Ldsfld && own) VisitType(FunctionConstructor(op)!.DeclaringType);
                // A struct's own ToString or Dispose, called without a box.
                if (op.OpCode.Code == Code.Constrained && own && op.Operand is TypeReference constrained &&
                    !FromCore(constrained) && constrained.Resolve() is { } called && called.Module != lib)
                    VisitType(called);
                // Generic code can call the ToString of a struct it's given.
                if (own && op.Operand is MemberReference user)
                    foreach (var given in TypeArguments(user).Concat(TypeArguments(user.DeclaringType)).SelectMany(AllTypes))
                        if (given is not GenericParameter && !FromCore(given) && given.Resolve() is { IsValueType: true } value && value.Module != lib)
                            VisitType(value);
                if (op.Operand is MethodReference { Name: "Dispose", DeclaringType.FullName: "System.IDisposable" } &&
                    op.Previous is not { OpCode.Code: Code.Constrained, Operand: TypeReference
                        { FullName: "Arena/FormatScope", Scope.Name: "BflatLib" } })
                    throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {m.FullName} at {op}");
                if (op.Operand is not MethodReference call || FromCore(call.DeclaringType) && PrintfLeaf(call, own)) continue;
                // The program's own function and the kind of output: the
                // check of the program follows the one, and allows only the
                // three kinds above for the other. That is the type argument
                // the program gave, so the library may not choose one itself.
                if (own && op.OpCode.Code == Code.Callvirt && call.HasThis &&
                    (!fromConstructor && call.Name == "Invoke" && IsFunctionType(call.DeclaringType) ||
                     call.DeclaringType.FullName == FSharpNamespace + "IPrintfTarget" &&
                     op.Previous is { OpCode.Code: Code.Constrained, Operand: GenericParameter })) continue;
                if (own && (TypeArguments(call.DeclaringType).Concat(TypeArguments(call)).Any(IsPrintfOutputType) ||
                    // Called on an object that is there, not by newobj: only
                    // the base's, on this, or a new struct's, in its local.
                    call.Name == ".ctor" && op.OpCode.Code != Code.Newobj &&
                        !(Below(op, call.Parameters.Count, targets) is { } made &&
                            (m.IsConstructor && made.OpCode.Code == Code.Ldarg_0 || made.OpCode.Code is Code.Ldloca or Code.Ldloca_S)) ||
                    // The one object here that changes later: a ref cell. It
                    // can hold a number, but nothing to keep.
                    call.Name != ".ctor" && IsRefCell(call.DeclaringType) && call.Parameters.Count > 0 &&
                        !TypeArguments(call.DeclaringType).All(NativeType)))
                    throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {m.FullName} at {op}");
                var target = FromCore(call.DeclaringType) ? null : call.Resolve();
                if (target == null || target.IsVirtual && !target.IsFinal && own ||
                    target.Module == lib && !(own ? PrintfOutput(target) : target.IsPInvokeImpl || !target.IsVirtual))
                    throw new ToolFailure("temporary-contracts", $"Cannot verify {m.FullName} through {call.FullName}");
                if (target.IsPInvokeImpl) continue;
                if (target.IsConstructor) VisitType(target.DeclaringType);
                Visit(target, fromConstructor);
            }
            if (inside != null && !LeavesFormatScope(m, scope, inside, targets))
                throw new ToolFailure("temporary-contracts", $"ZERO035: Cannot verify {m.FullName}: it lets something out of its format scope");
        }

        // What is made here is called later, through a base type or an
        // interface: Invoke and ToString are the calls let through for that.
        void VisitType(TypeDefinition? type)
        {
            for (; type != null; type = type.BaseType is { } b && !FromCore(b) ? b.Resolve() : null)
                foreach (var m in type.Methods)
                    if (!m.IsAbstract && !m.IsStatic && (m.IsConstructor ||
                        m.IsVirtual && m.Overrides.Select(o => o.Name).Append(m.Name).Any(n => n is "Invoke" or "ToString"))) Visit(m);
        }
    }

    // Numbers, locals, arguments and jumps.
    static bool Plain(Code code) => code is Code.Nop or (>= Code.Ldarg_0 and <= Code.Ldarg_S) or Code.Ldarg or
        (>= Code.Ldloc_S and <= Code.Pop) or Code.Ldloc or Code.Ldloca or Code.Stloc or Code.Ret or
        (>= Code.Br_S and <= Code.Switch) or (>= Code.Add and <= Code.Conv_U8) or Code.Ldstr or
        Code.Conv_R_Un or Code.Conv_U2 or Code.Conv_U1 or Code.Conv_I or Code.Conv_U or
        Code.Ceq or Code.Cgt or Code.Cgt_Un or Code.Clt or Code.Clt_Un;

    // use scope = Arena.OpenFormatScope(): one in the method, in a local of its
    // own, and a finally right after it that does nothing but close it. Gives
    // that local and the instructions inside, or fails.
    static (VariableDefinition Scope, Op[] Inside) InFormatScope(MethodDefinition m)
    {
        var il = m.Body.Instructions.Where(op => op.OpCode.Code != Code.Nop).ToArray();
        int open = Array.FindIndex(il, OpensFormatScope);
        if (il.Count(OpensFormatScope) != 1 || open + 2 >= il.Length || Stored(m, il[open + 1]) is not { } scope ||
            il.Count(op => Stored(m, op) == scope) != 1) throw LeftOpen();
        foreach (var h in m.Body.ExceptionHandlers)
            if (h.HandlerType == ExceptionHandlerType.Finally && After(h.TryStart) == open + 2 && After(h.HandlerStart) is var f &&
                After(h.HandlerEnd) == f + 4 && il[f] is { OpCode.Code: Code.Ldloca or Code.Ldloca_S } close && close.Operand == scope &&
                il[f + 1] is { OpCode.Code: Code.Constrained, Operand: TypeReference { FullName: "Arena/FormatScope" } } &&
                il[f + 2].Operand is MethodReference { Name: "Dispose" } && il[f + 3].OpCode.Code == Code.Endfinally) return (scope, il[(open + 2)..f]);
        throw LeftOpen();

        ToolFailure LeftOpen() => new("temporary-contracts", $"ZERO035: Cannot verify {m.FullName}: it leaves a format scope open");

        int After(Op? op)
        {
            while (op?.OpCode.Code == Code.Nop) op = op.Next;
            return op == null ? il.Length : Array.IndexOf(il, op);
        }
    }

    // What is made inside is gone after the scope. So one text comes out, in
    // the only local stored there, from a method that copies it out. The rest
    // is called with the format's parts and the values, never with the whole
    // sink: the program's function in it runs after the scope. CopyOut itself
    // is the library's, and believed.
    static bool LeavesFormatScope(MethodDefinition m, VariableDefinition scope, Op[] inside, HashSet<Op> targets) =>
        !m.HasThis && inside.Length > 2 && inside[^1].OpCode.Code is Code.Leave or Code.Leave_S &&
        inside.Count(op => Stored(m, op) != null) == 1 && Stored(m, inside[^2]) != null && !targets.Contains(inside[^2]) &&
        inside[^2].Previous is { OpCode.Code: Code.Call, Operand: MethodReference deliver } && deliver.Resolve() is { HasBody: true } made &&
        Returns(made, op => op.Operand is MethodReference { FullName: "System.String Arena/FormatScope::CopyOut(System.String)" } or
            MethodReference { Name: "Write", DeclaringType.FullName: FSharpNamespace + "IPrintfTarget" }) &&
        inside.All(op => op.OpCode.Code switch
        {
            Code.Ldloca or Code.Ldloca_S => op.Operand == scope,
            >= Code.Ldloc_0 and <= Code.Ldloc_3 or Code.Ldloc or Code.Ldloc_S => false,
            >= Code.Ldarg_0 and <= Code.Ldarg_3 and var code => m.Parameters[code - Code.Ldarg_0].ParameterType is GenericParameter,
            Code.Ldarg or Code.Ldarg_S => ((ParameterDefinition)op.Operand).ParameterType is GenericParameter,
            Code.Ldarga or Code.Ldarga_S => op.Next is { OpCode.Code: Code.Ldfld, Operand: FieldReference part } && !IsFunctionType(part.FieldType),
            _ => true
        });

    // Every return is right after an instruction like this, on every path.
    static bool Returns(MethodDefinition m, Func<Op, bool> made)
    {
        var targets = JumpTargets(m);
        return m.Body.Instructions.All(op => op.OpCode.Code != Code.Ret || !targets.Contains(op) && op.Previous is { } before && made(before));
    }

    static bool OpensFormatScope(Op op) => op.Operand is MethodReference { Name: "OpenFormatScope" };

    static bool IsBuilder(TypeReference? type) => type?.FullName == "System.Text.StringBuilder";

    static VariableDefinition? Stored(MethodDefinition m, Op op) => op.OpCode.Code switch
    {
        >= Code.Stloc_0 and <= Code.Stloc_3 and var code => m.Body.Variables[code - Code.Stloc_0],
        Code.Stloc or Code.Stloc_S => (VariableDefinition)op.Operand,
        _ => null
    };

    // A field, an array, a cast or a type argument that has a builder in it.
    static bool KeepsBuilder(MemberReference used) => (used switch
    {
        TypeReference type => AllTypes(type),
        FieldReference field => AllTypes(field.FieldType).Concat(AllTypes(field.DeclaringType)),
        _ => TypeArguments(used).Concat(TypeArguments(used.DeclaringType)).SelectMany(AllTypes)
    }).Any(IsBuilder);

    static IEnumerable<TypeReference> AllTypes(TypeReference type) =>
        TypeArguments(type).Concat(type is TypeSpecification of ? [of.ElementType] : []).SelectMany(AllTypes).Append(type);

    // By name alone: FSharp.Core itself is one of the assemblies.
    static bool IsFunctionType(TypeReference type) => type.GetElementType().FullName is { } name &&
        (name == FSharpNamespace + "FSharpFunc`2" || name.StartsWith(OptimizedFunction, StringComparison.Ordinal));

    // A constructor's store in the object it makes, or a ref cell's setter,
    // whose calls are checked.
    static bool Initializes(MethodDefinition m, Op store, HashSet<Op> targets) =>
        ((FieldReference)store.Operand).DeclaringType.GetElementType().FullName == m.DeclaringType.FullName &&
        (m.IsConstructor && !m.IsStatic || IsRefCell(m.DeclaringType)) &&
        Below(store, 1, targets) is { OpCode.Code: Code.Ldarg_0 };

    static bool IsRefCell(TypeReference type) => type.GetElementType().FullName == FSharpNamespace + "FSharpRef`1";

    static IEnumerable<TypeReference> TypeArguments(MemberReference member) =>
        member is IGenericInstance { HasGenericArguments: true } g ? g.GenericArguments : [];

    static bool IsPrintfOutputType(TypeReference type) => type is not GenericParameter && !FromCore(type) &&
        type.Resolve() is { } t && t.Interfaces.Any(i => i.InterfaceType.FullName == FSharpNamespace + "IPrintfTarget");

    // The instruction that puts the value on the stack that lies under the
    // last ones op takes. Null unless it's plain: no jump on the way.
    static Op? Below(Op op, int above, HashSet<Op> targets)
    {
        while (!targets.Contains(op) && op.Previous is { } before)
        {
            op = before;
            if (op.OpCode.FlowControl is not (FlowControl.Next or FlowControl.Call or FlowControl.Meta)) return null;
            int pushes = Pushes(op), pops = Pops(op);
            if (above < pushes) return pushes == 1 ? op : null;
            above += pops - pushes;
        }
        return null;
    }

    internal static int Pushes(Op op) => op.OpCode.StackBehaviourPush switch
    {
        StackBehaviour.Push0 => 0,
        StackBehaviour.Push1_push1 => 2,
        // An init setter returns void with a modifier.
        StackBehaviour.Varpush => op.Operand is IMethodSignature { ReturnType: var type } &&
            (type is IModifierType modified ? modified.ElementType : type).MetadataType == MetadataType.Void ? 0 : 1,
        _ => 1
    };

    internal static int Pops(Op op) => op.OpCode.StackBehaviourPop switch
    {
        StackBehaviour.Pop0 => 0,
        StackBehaviour.Pop1 or StackBehaviour.Popi or StackBehaviour.Popref => 1,
        StackBehaviour.Pop1_pop1 or StackBehaviour.Popi_pop1 or StackBehaviour.Popi_popi or StackBehaviour.Popi_popi8 or
            StackBehaviour.Popi_popr4 or StackBehaviour.Popi_popr8 or StackBehaviour.Popref_pop1 or StackBehaviour.Popref_popi => 2,
        // A function pointer is on the stack, too.
        StackBehaviour.Varpop => op.Operand is IMethodSignature call ? call.Parameters.Count +
            (call.HasThis && op.OpCode.Code != Code.Newobj ? 1 : 0) + (op.OpCode.Code == Code.Calli ? 1 : 0) : 1000,
        _ => 3
    };

    static HashSet<Op> JumpTargets(MethodDefinition m)
    {
        var targets = new HashSet<Op>();
        foreach (var op in m.Body.Instructions)
        {
            if (op.Operand is Op target) targets.Add(target);
            if (op.Operand is Op[] cases) targets.UnionWith(cases);
        }
        foreach (var h in m.Body.ExceptionHandlers)
        {
            targets.Add(h.HandlerStart);
            if (h.FilterStart != null) targets.Add(h.FilterStart);
        }
        return targets;
    }

    // [| box a; box b |]: the array is made here, and each store is on its
    // copy. Nothing may jump in between with another array.
    static bool FillsNewArray(Op store, HashSet<Op> targets)
    {
        for (var op = store; op.OpCode.Code != Code.Newarr; op = op.Previous)
            if (targets.Contains(op) || op.Previous == null) return false;
        for (; store.Previous is { OpCode.Code: Code.Box, Previous: { Previous: { Previous: { OpCode.Code: Code.Dup } copy } index } value };
            store = copy.Previous)
        {
            if (value.OpCode.Code is not (>= Code.Ldarg_0 and <= Code.Ldloc_3 or Code.Ldarg or Code.Ldarg_S or Code.Ldloc or Code.Ldloc_S) ||
                index.OpCode.Code is not (>= Code.Ldc_I4_0 and <= Code.Ldc_I4)) return false;
            if (copy.Previous.OpCode.Code == Code.Newarr) return true;
        }
        return false;
    }

    // Numbers, native memory and structs of these: no object anywhere in it.
    static bool NativeType(TypeReference type) => type is PointerType or FunctionPointerType ||
        CollectionScalar(type) || type.MetadataType is MetadataType.IntPtr or MetadataType.UIntPtr ||
        type is not (TypeSpecification or GenericParameter) && !FromCore(type) &&
        type.Resolve() is { IsValueType: true } value &&
        value.Fields.All(f => f.IsStatic || NativeType(f.FieldType));

    static bool PrintfOutput(MethodDefinition m) => m.FullName is
        "Arena/FormatScope Arena::OpenFormatScope()" or "System.String Arena/FormatScope::CopyOut(System.String)" or
        "System.String Arena::ToStringOutsideFormatScope(System.Object)" or
        "System.Void Out::Write(System.String)" or "System.Void Out::Flush()" or "System.Void Out::Line(System.String)";

    // Zerocore's members on this path. Its ToString of a number and the
    // formatting ones keep nothing; the check of the program doesn't let
    // any other value in, so an IFormattable is one of zerocore's.
    static bool PrintfLeaf(MethodReference call, bool own) => own
        ? call.DeclaringType.FullName switch
        {
            "System.String" => call.Name is "get_Chars" or "get_Length" or "Substring" or "Concat",
            "System.Text.StringBuilder" => call.FullName is "System.Void System.Text.StringBuilder::.ctor()" or
                "System.Text.StringBuilder System.Text.StringBuilder::Append(System.Char)" or
                "System.Text.StringBuilder System.Text.StringBuilder::Append(System.String)",
            "System.Object" or "System.ArgumentException" or "System.NotSupportedException" => call.Name is ".ctor" or "ToString",
            "System.Math" => call.Name == "Floor",
            "System.IDisposable" => call.Name == "Dispose", // the format scope's
            "System.Decimal" => call.Name is "ToString" or "op_Explicit",
            var type => type.StartsWith("System.ValueTuple`", StringComparison.Ordinal) ? call.Name == ".ctor" : call.Name == "ToString"
        }
        : call.DeclaringType.FullName switch
        {
            "System.Runtime.ObjectAllocator" => call.Name is "Get" or "Set" or "AllocateFromHeap",
            "System.Runtime.InteropServices.NativeMemory" => call.Name is "Alloc" or "Free" or "Clear" or "Fill",
            "System.Runtime.Platform" => call.Name is "pthread_key_create" or "pthread_getspecific" or "pthread_setspecific",
            "System.Runtime.OutThreads" => OutThreadsLeaf(call),
            "System.Runtime.CompilerCache" => call.Name == "ScopeOpened",
            "System.Runtime.LeakReport" => call.Name is "get_Enabled" or "Remove",
            "System.Threading.Volatile" => call.Name is "Read" or "Write",
            "System.Threading.Interlocked" => call.Name == "CompareExchange",
            "System.Runtime.CompilerServices.Unsafe" => call.Name == "AsPointer",
            "System.Environment" => call.Name == "FailFast",
            CharSpanName => call.Name is ".ctor" or "get_Item" or "get_Length",
            "System.String" => call.Name is "get_Length" or "Concat" or "GetPinnableReference",
            "System.Object" => call.Name == "ToString",
            _ => false
        };
}
