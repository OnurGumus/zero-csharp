// Translate synchronous handlers before native compilation. A try becomes
// a private static method called under one internal recovery point. Its
// caller still has the locals, so it can run the original handler IL on
// both paths. No delegates, heap closures or target-specific unwind tables.
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;
using Op = Mono.Cecil.Cil.Instruction;
using static Mono.Cecil.Cil.OpCodes;

namespace ZeroBitcode;

sealed class ExceptionRegions(ModuleDefinition module, ModuleDefinition core, ModuleDefinition lib, ModuleDefinition? services)
{
    internal static ToolFailure Error(string reason) => new("exceptions", "error ZERO039: " + reason);

    // The executable owns the choice. Never change an assembly in another
    // project's bin directory or in the shared NuGet cache. Include transitive
    // references too: a callback can throw across any number of assemblies.
    public static void RewriteLibraries(string corePath, string directory, string[] references)
    {
        Directory.CreateDirectory(directory);
        using var resolver = new DefaultAssemblyResolver();
        string refs = Path.GetDirectoryName(Path.GetFullPath(corePath))!;
        resolver.AddSearchDirectory(refs);
        resolver.AddSearchDirectory(Path.Combine(refs, "fsharp"));
        foreach (string path in references)
            resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var options = new ReaderParameters { AssemblyResolver = resolver };
        using var system = ModuleDefinition.ReadModule(corePath, options);
        var injection = references.FirstOrDefault(Reflection.IsInjectionLibrary);
        using var services = injection == null ? null : ModuleDefinition.ReadModule(injection, options);
        var outputs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in references)
        {
            string output = Path.Combine(directory, Path.GetFileName(path));
            if (!outputs.Add(output) || Path.GetFullPath(path) == Path.GetFullPath(output))
                throw Error($"cannot create a separate native copy of {path}");
            using var library = CompilerCaches.ReadWithSymbols(path, resolver);
            if (!NeedsRewrite(library))
            {
                // Preserve signatures, resources and metadata for untouched libraries.
                CompilerCaches.CopyWithSymbols(path, output);
                continue;
            }
            if (library.Assembly.Name.HasPublicKey)
                throw Error($"cannot rewrite signed library {path}");
            // A C# library can refer to FSharp.Core too. Only fsc writes this.
            bool fsharp = library.Assembly.CustomAttributes.Any(a =>
                a.AttributeType.FullName == "Microsoft.FSharp.Core.FSharpInterfaceDataVersionAttribute");
            Rewrite(library, system, fsharp, services);
            CompilerCaches.WriteWithSymbols(library, output);
        }
    }

    static IEnumerable<MethodDefinition> ProtectedMethods(ModuleDefinition program) =>
        program.GetTypes().SelectMany(t => t.Methods).Where(NeedsRewrite);

    internal static bool NeedsRewrite(ModuleDefinition program) =>
        ProtectedMethods(program).Any() || SequenceHandler(program) != null;

    // fsc passes the handler of a try/with in seq { }, [ ] or [| |] to this
    // function, and the one here ignores it: the sequence has no recovery.
    static MethodDefinition? SequenceHandler(ModuleDefinition program) =>
        program.GetMemberReferences().Any(m => m.Name == "EnumerateTryWith")
            ? program.GetTypes().SelectMany(t => t.Methods).FirstOrDefault(m => m.HasBody && m.Body.Instructions.Any(i =>
                i.Operand is MethodReference { Name: "EnumerateTryWith", DeclaringType: var type } &&
                type.FullName == "Microsoft.FSharp.Core.CompilerServices.RuntimeHelpers" && type.Scope.Name == "FSharp.Core"))
            : null;

    // ZERO027 sees the original IL. Report each generated recovery call's
    // owning MethodDef row and first try offset in that same assembly.
    internal static void ListProtectedMethods(string path)
    {
        using var program = ModuleDefinition.ReadModule(path);
        foreach (var method in ProtectedMethods(program))
            Console.WriteLine($"protect {method.MetadataToken.RID} {method.Body.ExceptionHandlers[0].TryStart.Offset}");
    }

    static bool IsAsync(MethodDefinition method) => method.DeclaringType.Interfaces.Any(i =>
        i.InterfaceType.FullName == "System.Runtime.CompilerServices.IAsyncStateMachine");

    static bool IsBuilderCatch(MethodDefinition method, ExceptionHandler handler)
    {
        if (method.Name != "MoveNext" || handler.HandlerType != ExceptionHandlerType.Catch ||
            handler.CatchType.FullName != "System.Exception") return false;
        for (var op = handler.HandlerStart; op != handler.HandlerEnd; op = op.Next)
            if (op.Operand is MethodReference { Name: "SetException" } m &&
                m.DeclaringType.Namespace == "System.Runtime.CompilerServices" &&
                m.DeclaringType.Scope.Name == "BflatLib") return true;
        return false;
    }

    // A plain async method already has Catch.RunStep. Temporary.Open's
    // own cleanup ticket also requires no generated recovery point.
    static bool NeedsRewrite(MethodDefinition method)
    {
        if (!method.HasBody || !method.Body.HasExceptionHandlers) return false;
        var handlers = method.Body.ExceptionHandlers;
        return !handlers.All(TemporaryCheck.IsScopeCleanup) &&
            !(handlers.Count == 1 && IsAsync(method) && IsBuilderCatch(method, handlers[0]));
    }

    public static void Rewrite(ModuleDefinition program, ModuleDefinition system, bool fsharp, ModuleDefinition? services)
    {
        if (SequenceHandler(program) is { } sequence)
            throw Error($"{sequence.FullName}: ZeroExceptionHandling does not support try/with in a sequence, list or array expression. " +
                "Put it in a function that the expression calls.");
        // Recovery shares the allocator and scratch snapshots in BflatLib.
        using var lib = ModuleDefinition.ReadModule(Path.Combine(Path.GetDirectoryName(system.FileName)!, "BflatLib.dll"));
        var pass = new ExceptionRegions(program, system, lib, services);
        foreach (var method in ProtectedMethods(program).ToArray())
        {
            if (fsharp) LowerFilters(method, system);
            new RewriteMethod(pass, method).Run();
        }
    }

    // Calls can refer to helpers already outlined by this pass.
    readonly Dictionary<MethodDefinition, MethodBody> originalBodies = [];
    readonly MethodReference? finish = services != null ? Helper(module, lib, "Finish") : null;
    readonly TypeDefinition? serviceScope = services?.GetType("Microsoft.Extensions.DependencyInjection.ServiceScope");
    readonly MethodReference protect = Helper(module, lib, "Protect");
    readonly MethodReference protectGeneric = Helper(module, lib, "ProtectGeneric");
    readonly MethodReference scopeOrder = Helper(module, lib, "ScopeOrder");
    readonly MethodReference restoreScope = Helper(module, lib, "RestoreScope");
    readonly MethodReference retainScope = Helper(module, lib, "RetainScope");
    readonly MethodReference retainLock = Helper(module, lib, "RetainLock");
    readonly MethodReference preserveObjects = Helper(module, lib, "PreserveObjectError");
    readonly MethodReference preserveScope = Helper(module, lib, "PreserveScopeError");
    readonly MethodReference resume = Helper(module, lib, "Resume");
    readonly MethodReference byRefLike = module.ImportReference(core.GetType(
        "System.Runtime.CompilerServices.IsByRefLikeAttribute").Methods.Single(m => m.IsConstructor));

    static MethodReference Helper(ModuleDefinition module, ModuleDefinition lib, string name)
    {
        var region = lib.GetType("System.Runtime.CompilerServices.ExceptionRegion");
        var helper = region?.Methods.SingleOrDefault(m => m.Name == name);
        if (helper == null)
            throw Error($"BflatLib lacks ExceptionRegion.{name}. Use the runtime packaged with this SDK.");
        return module.ImportReference(helper);
    }

    // fsc makes a filter only of a pattern or condition without side effects,
    // so nobody can tell when it runs. (--generatefilterblocks makes one of
    // any handler.) Turn it into a catch. A filter that only tests the type
    // becomes the type of the catch. Any other one runs at the start of the
    // handler, and the exception goes on if the filter doesn't accept it:
    //
    //     stloc error; ldloc error; filter; brtrue accepted; rethrow
    //     accepted: ldloc error; handler
    static void LowerFilters(MethodDefinition method, ModuleDefinition core)
    {
        var body = method.Body;
        if (body.ExceptionHandlers.All(h => h.HandlerType != ExceptionHandlerType.Filter)) return;
        body.SimplifyMacros();
        foreach (var h in body.ExceptionHandlers.Where(h => h.HandlerType == ExceptionHandlerType.Filter).ToArray())
        {
            var indexes = body.Instructions.Select((op, index) => (op, index)).ToDictionary(p => p.op, p => p.index);
            var type = AcceptedType(h, indexes);
            if (type == null)
            {
                var filter = body.Instructions.Skip(indexes[h.FilterStart])
                    .TakeWhile(op => op != h.HandlerStart).ToArray();
                // Going on from here would skip a later catch of the same try.
                bool hasSibling = body.ExceptionHandlers.Any(other => other != h &&
                    other.TryStart == h.TryStart && other.TryEnd == h.TryEnd);
                if (hasSibling || filter.Any(HasEffect)) continue; // refused below
                type = method.Module.ImportReference(core.GetType("System.Exception"));
                var error = new VariableDefinition(type);
                body.Variables.Add(error);
                var il = body.GetILProcessor();
                var start = il.Create(Stloc, error);
                il.InsertBefore(h.FilterStart, start);
                il.InsertBefore(h.FilterStart, il.Create(Ldloc, error));
                foreach (var other in body.ExceptionHandlers)
                {
                    if (other.TryEnd == h.FilterStart) other.TryEnd = start;
                    if (other.HandlerEnd == h.FilterStart) other.HandlerEnd = start;
                }
                var accepted = il.Create(Ldloc, error);
                il.InsertBefore(h.HandlerStart, accepted);
                foreach (var end in filter.Where(op => op.OpCode.Code == Code.Endfilter))
                {
                    end.OpCode = Brtrue;
                    end.Operand = accepted;
                    il.InsertAfter(end, il.Create(OpCodes.Rethrow));
                }
                h.HandlerStart = start;
            }
            h.HandlerType = ExceptionHandlerType.Catch;
            h.CatchType = type;
            h.FilterStart = null;
        }
    }

    // Reading a value of a module or a field of an F# exception is a call
    // of a property that only loads a field. Any other property may do more.
    static bool HasEffect(Op op) => op.OpCode.Code switch
    {
        Code.Call or Code.Callvirt => op.Operand is not MethodReference call || !OnlyLoads(call.Resolve()),
        Code.Stfld or Code.Stsfld or Code.Stobj or Code.Initobj or Code.Cpobj or Code.Newobj or Code.Newarr or
            Code.Calli or Code.Throw or Code.Localloc or Code.Cpblk or Code.Initblk => true,
        var code => code is >= Code.Stind_Ref and <= Code.Stind_R8 or >= Code.Stelem_I and <= Code.Stelem_Ref or Code.Stelem_Any
    };

    static bool OnlyLoads(MethodDefinition? method) =>
        method is { IsGetter: true, HasBody: true, IsVirtual: false } && method.Body.Instructions.All(op => op.OpCode.Code is
            Code.Nop or Code.Ldarg_0 or Code.Ldfld or Code.Ldsfld or Code.Ret);

    // The one type a filter accepts, or null if it does anything else.
    // A null on the stack or in a local is the exception itself. A type
    // is the result of testing for it.
    static TypeReference? AcceptedType(ExceptionHandler h, Dictionary<Op, int> indexes)
    {
        var stack = new Stack<object?>([null]);
        var locals = new Dictionary<object, object?>();
        TypeReference? any = null, accepted = null;
        Op? miss = null;
        Dictionary<object, object?> missLocals = [];
        for (Op? op = h.FilterStart, next; op != h.HandlerStart; op = next)
        {
            if (op == null) return null;
            next = op.Next;
            switch (op.OpCode.Code)
            {
                case Code.Nop: break;
                case Code.Castclass when ((TypeReference)op.Operand).FullName == "System.Exception" &&
                    stack.TryPeek(out var thrown) && thrown == null: any = (TypeReference)op.Operand; break;
                case Code.Stloc when stack.TryPop(out var stored): locals[op.Operand] = stored; break;
                case Code.Ldloc when locals.TryGetValue(op.Operand, out var loaded): stack.Push(loaded); break;
                case Code.Isinst when stack.TryPop(out var tested) && tested == null:
                    stack.Push(op.Operand); break;
                case Code.Ldc_I4: stack.Push(op.Operand); break;
                case Code.Br when indexes[(Op)op.Operand] > indexes[op]: next = (Op)op.Operand; break;
                // Follow the match first, then the other path.
                case Code.Brfalse when miss == null && accepted == null && indexes[(Op)op.Operand] > indexes[op] &&
                    stack.TryPop(out var test) && test is TypeReference type && stack.Count == 0:
                    accepted = type;
                    miss = (Op)op.Operand;
                    missLocals = new(locals);
                    break;
                case Code.Endfilter when stack.TryPop(out var result) && result is int answer && stack.Count == 0:
                    if (miss == null)
                        return answer == 0 ? accepted : answer == 1 ? any : null;
                    if (answer != 1) return null;
                    next = miss;
                    locals = missLocals;
                    miss = null;
                    break;
                default: return null;
            }
        }
        return null;
    }

    // Adjacent catches share one try. C# emits try/catch/finally as a
    // try/catch nested in another try with a finally. Keep that nesting:
    // an exception from the catch must still run the outer finally.
    sealed record Region(int Begin, int End, ExceptionHandler[] Handlers)
    {
        internal readonly List<FieldDefinition> Retained = [];
    }

    sealed class RewriteMethod(ExceptionRegions pass, MethodDefinition method)
    {
        readonly ModuleDefinition module = method.Module;
        ExceptionRegions Runtime => pass;
        MethodDefinition Original => method;
        readonly MethodBody source = method.Body;
        readonly IDictionary<Op, SequencePoint> points = method.DebugInformation.GetSequencePointMapping();
        readonly Dictionary<object, FieldDefinition> slots = new();
        readonly List<Region> regions = [];
        readonly TypeDefinition frame = new("", $"<ExceptionState{method.MetadataToken.RID}>",
            TypeAttributes.NestedPrivate | TypeAttributes.Sealed | TypeAttributes.SequentialLayout,
            new TypeReference("System", "ValueType", method.Module, method.Module.TypeSystem.CoreLibrary));
        readonly Dictionary<Op, int> indexes = method.Body.Instructions
            .Select((op, index) => (op, index)).ToDictionary(pair => pair.op, pair => pair.index);
        ExceptionHandler? step;
        int nextRegion;
        int nextHelper;

        ToolFailure Unsupported(string what) => Error($"{method.FullName}: ZeroExceptionHandling does not support {what}.");

        // A nested state type has its own type parameters. Class arguments
        // precede method arguments in the closed state used by each helper.
        GenericInstanceType? stateType;
        readonly Dictionary<FieldDefinition, TypeReference> originalTypes = new();

        TypeReference InState(TypeReference type)
        {
            if (stateType == null || !type.ContainsGenericParameter) return type;
            if (type is GenericParameter p)
                return frame.GenericParameters[p.Position + (p.Type == GenericParameterType.Method
                    ? method.DeclaringType.GenericParameters.Count : 0)];
            if (type is GenericInstanceType instance)
                return instance.ElementType.MakeGenericInstanceType(instance.GenericArguments.Select(InState).ToArray());
            if (type is ByReferenceType byref) return new ByReferenceType(InState(byref.ElementType));
            if (type is PointerType pointer) return new PointerType(InState(pointer.ElementType));
            if (type is ArrayType array) return new ArrayType(InState(array.ElementType), array.Rank);
            throw Unsupported($"generic local of type {type.FullName}");
        }

        FieldReference Bind(FieldDefinition field) => stateType == null ? field :
            new FieldReference(field.Name, field.FieldType, stateType);

        MethodReference Bind(MethodDefinition helper)
        {
            MethodReference target = helper;
            if (method.DeclaringType.HasGenericParameters)
            {
                var host = method.DeclaringType.MakeGenericInstanceType(method.DeclaringType.GenericParameters.ToArray());
                target = new MethodReference(helper.Name, helper.ReturnType, host);
                target.Parameters.Add(new ParameterDefinition(helper.Parameters[0].ParameterType));
                foreach (var param in helper.GenericParameters)
                    target.GenericParameters.Add(new GenericParameter(param.Name, target));
            }
            if (!method.HasGenericParameters) return target;
            var bound = new GenericInstanceMethod(target);
            foreach (var param in method.GenericParameters) bound.GenericArguments.Add(param);
            return bound;
        }

        FieldDefinition Field(TypeReference type)
        {
            var field = new FieldDefinition("v" + frame.Fields.Count, FieldAttributes.Public, InState(type));
            originalTypes.Add(field, type);
            frame.Fields.Add(field);
            return field;
        }

        int Index(Op? op) => op == null ? source.Instructions.Count : indexes[op];

        public void Run()
        {
            // Hand-written enumerators can use ordinary synchronous cleanup.
            // A yield iterator can suspend inside a protected region.
            var type = method.DeclaringType;
            if (type.Interfaces.Any(i => i.InterfaceType.FullName == "System.Collections.IEnumerator") &&
                type.CustomAttributes.Any(a => a.AttributeType.FullName ==
                    "System.Runtime.CompilerServices.CompilerGeneratedAttribute"))
                throw Unsupported("iterator state machines");
            if (IsAsync(method))
            {
                // The task builder already runs MoveNext under Catch.RunStep.
                // Keep its failure path in charge of faulting the task and
                // releasing suspended resources. Only lower handlers inside it.
                step = source.ExceptionHandlers.Last();
                if (!IsBuilderCatch(method, step))
                    throw Unsupported("a nonstandard async state machine");
            }
            if (method.HasGenericParameters || method.DeclaringType.HasGenericParameters)
            {
                stateType = new GenericInstanceType(frame);
                foreach (var p in method.DeclaringType.GenericParameters.Concat(method.GenericParameters))
                {
                    frame.GenericParameters.Add(new GenericParameter(p.Name, frame) { Attributes = p.Attributes });
                    stateType.GenericArguments.Add(p);
                }
            }
            if (source.Variables.Any(v => v.VariableType.FullName == "ScratchScope"))
                throw Unsupported("scratch scopes in a method with handlers");
            // Pinned is a local signature modifier, invalid on a field.
            // Only native Zero IL is rewritten. Objects cannot move here,
            // and the pointer or byref still lives in the original frame.
            foreach (var v in source.Variables)
                if (v.VariableType is PinnedType pinned)
                    v.VariableType = pinned.ElementType;
            // A tail call, which fsc makes of a last call in Release, can stay:
            // IL allows none in a protected block, so every region is done.
            if (source.Instructions.Any(i => i.OpCode.Code is Code.Jmp or Code.Arglist))
                throw Unsupported("jumps to other methods or variable arguments in a method with handlers");

            source.SimplifyMacros();
            foreach (var group in source.ExceptionHandlers.Where(h => h != step).GroupBy(h => (h.TryStart, h.TryEnd)))
            {
                var handlers = group.ToArray();
                foreach (var h in handlers)
                {
                    // C# runs a condition before any finally in between.
                    if (h.HandlerType == ExceptionHandlerType.Filter)
                        throw Unsupported("exception filters with conditions");
                    if (h.HandlerType is not (ExceptionHandlerType.Catch or ExceptionHandlerType.Finally))
                        throw Unsupported("fault handlers");
                }
                regions.Add(new(Index(group.Key.TryStart), Index(group.Key.TryEnd), handlers));
            }
            regions.Sort((a, b) => a.Begin != b.Begin ? a.Begin.CompareTo(b.Begin) : b.End.CompareTo(a.End));

            // This value lives in the original activation, including across
            // a jump out of an outlined method. Ref arguments remain aliases.
            frame.CustomAttributes.Add(new CustomAttribute(pass.byRefLike));
            method.DeclaringType.NestedTypes.Add(frame);
            foreach (var v in source.Variables)
                slots.Add(v, Field(v.VariableType));
            // Old local slots become frame fields. Neither their scopes nor
            // state machine offsets describe the replacement body.
            method.DebugInformation.SequencePoints.Clear();
            method.DebugInformation.Scope = null;
            method.CustomDebugInformations.Clear();
            if (Runtime.serviceScope != null) pass.originalBodies.Add(method, source);
            method.Body = new MethodBody(method) { InitLocals = true };
            var state = new VariableDefinition((TypeReference?)stateType ?? frame);
            method.Body.Variables.Add(state);
            var outer = new Emitter(this, method.Body, state, 0, source.Instructions.Count, []);
            if (method.HasThis) Capture(source.ThisParameter);
            foreach (var p in method.Parameters) Capture(p);
            outer.Range(0, source.Instructions.Count, null, null);
            outer.Finish();
            if (nextRegion != regions.Count) throw Unsupported("overlapping handler regions");

            void Capture(ParameterDefinition p)
            {
                var field = Field(p.ParameterType);
                slots.Add(p, field);
                outer.Address();
                outer.Emit(Op.Create(Ldarg, p));
                outer.Emit(Op.Create(Stfld, Bind(field)));
            }
        }

        static bool ObjectScope(TypeReference? type) =>
            type is { FullName: "Arena/ObjectScope", Scope.Name: "BflatLib" };

        static bool ServiceScope(TypeReference type) =>
            type is { FullName: "Microsoft.Extensions.DependencyInjection.ServiceScope",
                Scope.Name: "ZeroCSharp.DependencyInjection" };

        static bool ServiceScopeInterface(TypeReference type) =>
            type is { FullName: "Microsoft.Extensions.DependencyInjection.IServiceScope",
                Scope.Name: "ZeroCSharp.DependencyInjection" };

        // The same local can hold a boxed scope or an unrelated object.
        // Only check at runtime for stores that reach a handler or exit,
        // and only when the program uses dependency injection.
        bool MayHoldService(TypeReference type) => Runtime.serviceScope != null &&
            (ServiceScopeInterface(type) || type.FullName is "System.Object" or "System.IDisposable" or "System.ValueType" ||
                type is GenericParameter p && !AllowsRefStruct(p));

        // Node<string>.Value has the type T in the instruction.
        static TypeReference FieldType(FieldReference field) =>
            field.FieldType is GenericParameter p && field.DeclaringType is GenericInstanceType host ?
                host.GenericArguments[p.Position] : field.FieldType;

        static bool AllowsRefStruct(GenericParameter p) =>
            ((System.Reflection.GenericParameterAttributes)p.Attributes &
                System.Reflection.GenericParameterAttributes.AllowByRefLike) != 0;

        MethodReference RetainMethod(TypeReference type)
        {
            if (ObjectScope(type)) return Runtime.retainScope;
            var retain = Runtime.serviceScope?.Methods.SingleOrDefault(m =>
                m.Name == "RetainForHandler" && m.IsStatic && m.HasGenericParameters);
            if (retain == null)
                throw Unsupported("retaining a service scope with this version of ZeroCSharp.DependencyInjection");
            var call = new GenericInstanceMethod(module.ImportReference(retain));
            call.GenericArguments.Add(type);
            return call;
        }

        static bool AllocatorOverride(TypeReference type) =>
            type is { FullName: "System.Runtime.ObjectAllocator/LastingScope", Scope.Name: "System.Private.CoreLib" }
                or { FullName: "Arena/HeapGuard", Scope.Name: "BflatLib" };

        // A helper can return a whole struct without a single stfld in
        // the protected method. ServiceScope fits in ordinary structs too.
        // Check nested fields as well as closed type arguments.
        // BflatLib's Temporary.Scope has its own cleanup protocol.
        // An object may be a scope, too. But storing objects is ordinary code,
        // so only a type that says that it is one counts.
        bool ContainsScope(TypeReference type, TypeReference? owner = null, IMethodSignature? call = null)
        {
            HashSet<TypeReference>? seen = null;
            return Check(type, signature: true);

            bool Check(TypeReference field, bool signature)
            {
                if (field is ByReferenceType byref) field = byref.ElementType;
                if (ObjectScope(field) || AllocatorOverride(field) ||
                    ServiceScope(field) || ServiceScopeInterface(field)) return true;
                if (field is GenericParameter p)
                {
                    // A field or parameter signature still names !0 or !!0
                    // inside a closed type such as Holder<Slot<T>>. Resolve
                    // the argument at this use site, not at the definition.
                    // When walking definitions we already checked their args.
                    if (!signature) return false;
                    if (p.Type == GenericParameterType.Type && owner is GenericInstanceType host)
                        return ContainsScope(host.GenericArguments[p.Position]);
                    if (p.Type == GenericParameterType.Method && call is GenericInstanceMethod method)
                        return ContainsScope(method.GenericArguments[p.Position]);
                    // An ordinary one can be ServiceScope too, but nothing says so.
                    return AllowsRefStruct(p);
                }
                if (!field.IsValueType || field.IsPrimitive) return false;
                // A field can name its enclosing type as a generic argument.
                seen ??= [];
                if (!seen.Add(field)) return false;
                if (field is GenericInstanceType instance &&
                    instance.GenericArguments.Any(t => Check(t, signature))) return true;
                if (field.Scope.Name is "BflatLib" or "System.Private.CoreLib") return false;
                var definition = field.Resolve();
                // Await passes the entire machine by ref. Check its hoisted
                // locals at their stores, not at the call to the builder.
                if (definition == null || definition.IsEnum || IsAsyncMachine(definition)) return false;
                return definition.Fields.Any(f => !f.IsStatic && Check(f.FieldType, signature: false));
            }
        }

        static bool IsAsyncMachine(TypeDefinition type) =>
            type.Interfaces.Any(i => i.InterfaceType.FullName == "System.Runtime.CompilerServices.IAsyncStateMachine")
            && type.CustomAttributes.Any(a =>
                a.AttributeType.FullName == "System.Runtime.CompilerServices.CompilerGeneratedAttribute");

        // A helper can set an out/ref argument and then throw before
        // control returns to the caller. A check after the call is too late.
        bool ScopeByReference(IMethodSignature call) =>
            call.Parameters.Any(p => p.ParameterType is ByReferenceType byref &&
                (ContainsScope(byref.ElementType, (call as MethodReference)?.DeclaringType, call) ||
                 ConstrainedToScope(ParameterType(byref.ElementType, call)) && !ReadOnly(call, p.Index)));

        // A MemberRef does not carry the callee's parameter attributes.
        static bool ReadOnly(IMethodSignature call, int index)
        {
            if (call is not MethodReference method) return false;
            try
            {
                return method.Resolve()?.Parameters[index] is { IsIn: true, IsOut: false } parameter &&
                    parameter.CustomAttributes.Any(a => a.AttributeType.FullName is
                        "System.Runtime.CompilerServices.IsReadOnlyAttribute" or
                        "System.Runtime.CompilerServices.RequiresLocationAttribute");
            }
            catch (AssemblyResolutionException) { return false; }
        }

        // Interlocked.Exchange(ref _kept, provider.CreateScope()): an object argument
        // next to a reference to an object.
        bool PassesScope(Op op)
        {
            var call = (IMethodSignature)op.Operand;
            if (!call.Parameters.Any(p => TakesObject(p, call))) return false;
            return call.Parameters.Any(p =>
            {
                var type = ParameterType(p.ParameterType, call);
                return (HidesScope(type) || ServiceScope(type) || ServiceScopeInterface(type) || ConstrainedToScope(type)) &&
                    AnyScope(Argument(op, p.Index)) && MayStoreArgument(op, p.Index);
            });
        }

        // Store(ref kept, inspect, value) can look at a scope without keeping it.
        // Follow the argument itself. A helper can keep it in a field or
        // pass it to another method even if it never touches the reference.
        bool MayStoreArgument(Op op, int argument)
        {
            if (op.Operand is not MethodReference call ||
                call.DeclaringType.FullName == "System.Threading.Interlocked") return true;
            MethodDefinition? target;
            try { target = call.Resolve(); }
            catch (AssemblyResolutionException) { return true; }
            if (target is not { HasBody: true } ||
                op.OpCode == Callvirt && target.IsVirtual && !target.IsFinal && !target.DeclaringType.IsSealed) return true;

            var body = pass.originalBodies.GetValueOrDefault(target, target.Body);
            var stacks = FindStacks(body);
            var copies = new HashSet<int>();
            bool Supplies(Op load) => TemporaryCheck.LoadedParameter(target, load)?.Index == argument ||
                copies.Contains(TemporaryCheck.Local(load));

            // Revisit loads preceding a store on a loop back edge. A local
            // copy is safe only if every use is itself an inspection.
            int count;
            do
            {
                count = copies.Count;
                foreach (var use in body.Instructions)
                {
                    var code = use.OpCode.Code;
                    if (code is Code.Jmp or Code.Starg or Code.Starg_S) return true;
                    // A struct receiver is passed by address even to read
                    // scope.ServiceProvider. The provider is not the scope.
                    if (code is Code.Ldarga or Code.Ldarga_S ||
                        code is Code.Ldloca or Code.Ldloca_S && copies.Contains(TemporaryCheck.Local(use)))
                    {
                        if (!ReadsProvider(use.Next)) return true;
                        continue;
                    }
                    if (ReadsProvider(use)) continue;
                    if (code is Code.Pop or Code.Dup or Code.Ceq or Code.Cgt_Un ||
                        use.OpCode.FlowControl == FlowControl.Cond_Branch) continue;
                    var input = stacks[use];
                    for (int i = TemporaryCheck.Pops(use); i > 0 && input != null; i--, input = input.Below)
                    {
                        if (!input.Makers.Any(Supplies)) continue;
                        if (code is >= Code.Stloc_0 and <= Code.Stloc_3 or Code.Stloc or Code.Stloc_S)
                            copies.Add(TemporaryCheck.Local(use));
                        else return true;
                    }
                }
            } while (copies.Count != count);
            return false;

            static bool ReadsProvider(Op op) => op.OpCode.Code is Code.Call or Code.Callvirt &&
                op.Operand is MethodReference { Name: "get_ServiceProvider", Parameters.Count: 0, DeclaringType: var owner } &&
                (ServiceScope(owner) || ServiceScopeInterface(owner));
        }

        bool TakesObject(ParameterDefinition p, IMethodSignature call) => Runtime.serviceScope != null &&
            p.ParameterType is ByReferenceType { ElementType: var type } && MayHoldService(ParameterType(type, call));

        // T is the type that this call has for it.
        static TypeReference ParameterType(TypeReference type, IMethodSignature call) => type is not GenericParameter p ? type :
            p.Type == GenericParameterType.Method ? call is GenericInstanceMethod method ? method.GenericArguments[p.Position] : p :
            call is MethodReference { DeclaringType: GenericInstanceType host } ? host.GenericArguments[p.Position] : p;

        // A function pointer comes after its arguments.
        IReadOnlyCollection<Op> Argument(Op op, int index) =>
            Makers(op, ((IMethodSignature)op.Operand).Parameters.Count - 1 - index + (op.OpCode.Code == Code.Calli ? 1 : 0));

        // The instructions that made a value on the stack before op: an if expression has
        // one for each branch. `below` counts from the top.
        IReadOnlyCollection<Op> Makers(Op op, int below = 0)
        {
            var value = Stacks[op];
            for (; value != null && below > 0; below--) value = value.Below;
            return value?.Makers ?? [];
        }

        sealed record StackValue(IReadOnlyCollection<Op> Makers, StackValue? Below);

        // The stack before each instruction.
        Dictionary<Op, StackValue?>? stacks;
        Dictionary<Op, StackValue?> Stacks => stacks ??= FindStacks(source);

        // One pass is enough: compilers don't jump back with values on the stack.
        static Dictionary<Op, StackValue?> FindStacks(MethodBody source)
        {
            var found = new Dictionary<Op, StackValue?>();
            var jumps = new Dictionary<Op, List<StackValue?>>();
            foreach (var h in source.ExceptionHandlers)
            {
                // The exception, which nothing in the method made.
                if (h.HandlerType is ExceptionHandlerType.Catch or ExceptionHandlerType.Filter) jumps[h.HandlerStart] = [new([], null)];
                if (h.FilterStart != null) jumps[h.FilterStart] = [new([], null)];
            }
            StackValue? stack = null;
            bool falls = false;
            foreach (var op in source.Instructions)
            {
                if (jumps.TryGetValue(op, out var from)) stack = Merge(falls ? [.. from, stack] : from);
                else if (!falls) stack = null;
                found.Add(op, stack);
                if (op.OpCode == Dup) stack = new(stack?.Makers ?? [], stack);
                // A cast to object or IDisposable leaves open what it is.
                // F# boxes a reference, too, which does nothing.
                else if (op.OpCode.Code is not (Code.Castclass or Code.Isinst or Code.Unbox_Any or Code.Box) ||
                    !TransparentCast(op))
                {
                    for (int i = TemporaryCheck.Pops(op); i > 0 && stack != null; i--) stack = stack.Below;
                    if (TemporaryCheck.Pushes(op) > 0) stack = new([op], stack);
                }
                foreach (var to in op.Operand is Op one ? [one] : op.Operand as Op[] ?? [])
                {
                    if (!jumps.TryGetValue(to, out var all)) jumps.Add(to, all = []);
                    all.Add(op.OpCode.Code is Code.Leave or Code.Leave_S ? null : stack);
                }
                falls = op.OpCode.FlowControl is not (FlowControl.Branch or FlowControl.Return or FlowControl.Throw);
            }
            return found;

            static StackValue? Merge(List<StackValue?> all) =>
                all.TrueForAll(one => one == null || ReferenceEquals(one, all[0])) ? all[0] :
                    new([.. all.SelectMany(one => one?.Makers ?? []).Distinct()], Merge(all.ConvertAll(one => one?.Below)));
        }

        static bool Linear(Op op) => op.OpCode.FlowControl is FlowControl.Next or FlowControl.Call or FlowControl.Meta;

        // The field, array or reference may be of objects. Then the value tells,
        // if what made it names a scope: `_kept = provider.CreateScope()`.
        bool StoresScope(Op store) => Runtime.serviceScope != null &&
            (store.Operand is not FieldReference target || MayHoldService(FieldType(target))) && AnyScope(Makers(store));

        // A property assignment is a call, including an F# module's mutable
        // binding. An indexer's last argument is the value being stored.
        bool StoresProperty(Op op) => Runtime.serviceScope != null &&
            op.Operand is MethodReference { Name: ['s', 'e', 't', '_', ..], Parameters.Count: > 0 } &&
            ProtectedRange(op) is { } region &&
            Makers(op).Any(value => Opened(value, region) || Opened(value, region, arrays: 1));

        bool AnyScope(IReadOnlyCollection<Op> values) =>
            values.Any(value => NamesScope(value) || NamesScope(value, 1) || HoldsScope(value));

        // Sorting an array of scopes that were opened before the try is ordinary code, and
        // so is `row[0] = value ?? "none"`. An element and an object local count only if
        // the store itself says what it stores.
        bool StoresScopeElement(Op store)
        {
            if (Runtime.serviceScope == null) return false;
            var seen = new HashSet<Op>();
            var pending = new Stack<Op>([store]);
            while (pending.TryPop(out var at))
            {
                if (!seen.Add(at)) continue;
                foreach (var value in StoredValues(at))
                {
                    if (value == null) continue;
                    // some ? null : scope, as an IDisposable: stored in a local of that type and
                    // read back. What went into it tells, not its type.
                    if (value.OpCode == Ldloc && value.Previous is { } kept && kept.OpCode == Stloc &&
                        kept.Operand == value.Operand && !Jumps[value].Any())
                    {
                        pending.Push(kept);
                        continue;
                    }
                    if (value.OpCode.Code is not (Code.Ldelem_Ref or Code.Ldind_Ref) &&
                        !(value.OpCode == Ldelem_Any && value.Operand is GenericParameter) && NamesScope(value)) return true;
                }
            }
            // some ? made : null, if this try opened it.
            return Makers(store).Any(HoldsScope);
        }

        // Whether the type of this value is a scope, or that of an element of the arrays it is.
        bool NamesScope(Op value, int arrays = 0)
        {
            // C# reads an IServiceScope[] or a ref IServiceScope without naming the type.
            if (value.OpCode.Code is Code.Ldelem_Ref or Code.Ldind_Ref)
                return Makers(value, value.OpCode.Code == Code.Ldelem_Ref ? 1 : 0).Any(from => NamesScope(from, arrays + 1));
            TypeReference? type = null, owner = null;
            IMethodSignature? call = null;
            switch (value.OpCode.Code)
            {
                case Code.Box or Code.Ldobj or Code.Ldelem_Any or Code.Castclass or Code.Isinst or Code.Unbox_Any:
                    type = (TypeReference)value.Operand;
                    break;
                // new Wrapper(provider.CreateScope()), or with a variable that gets its scope in the same try.
                case Code.Newobj:
                    return ProtectedRange(value) is { } region && Opened(value, region, arrays);
                case Code.Newarr or Code.Ldelema when arrays > 0:
                    type = (TypeReference)value.Operand;
                    arrays--;
                    break;
                case Code.Ldloca or Code.Ldarga when arrays > 0:
                    type = originalTypes[slots[value.Operand]];
                    arrays--;
                    break;
                case Code.Ldflda or Code.Ldsflda when arrays > 0:
                    type = ((FieldReference)value.Operand).FieldType;
                    owner = ((FieldReference)value.Operand).DeclaringType;
                    arrays--;
                    break;
                case Code.Call or Code.Callvirt or Code.Calli:
                    call = (IMethodSignature)value.Operand;
                    type = call.ReturnType;
                    owner = (call as MethodReference)?.DeclaringType;
                    break;
                case Code.Ldloc or Code.Ldarg:
                    type = originalTypes[slots[value.Operand]];
                    break;
                case Code.Ldfld or Code.Ldsfld:
                    type = ((FieldReference)value.Operand).FieldType;
                    owner = ((FieldReference)value.Operand).DeclaringType;
                    break;
            }
            for (; type != null && arrays > 0; arrays--)
            {
                // T and T[] have the types of this field or call: Holder<IServiceScope[]>.Value, Make<IServiceScope>().
                if (type is GenericParameter)
                {
                    type = Given(type);
                    owner = null;
                    call = null;
                }
                if (type is IModifierType modified) type = modified.ElementType;
                type = type is ArrayType or ByReferenceType ? ((TypeSpecification)type).ElementType : null;
            }
            return type != null && (ContainsScope(type, owner, call) ||
                // Of a T, only `where T : IServiceScope` says that it is one.
                ConstrainedToScope(Given(type)));

            TypeReference Given(TypeReference type) => type is not GenericParameter p ? type :
                p.Type == GenericParameterType.Method ? call is GenericInstanceMethod method ? method.GenericArguments[p.Position] : p :
                owner is GenericInstanceType host ? host.GenericArguments[p.Position] : p;
        }

        // Whether this value is or holds a scope that the try opens. One that a variable had before
        // the try was open before, including one in an array or a wrapper.
        bool Opened(Op value, ScopeRange region, int arrays = 0, HashSet<Op>? seen = null)
        {
            if (!(seen ??= []).Add(value)) return false;
            bool Any(IEnumerable<Op> values, int arrays) => values.Any(from => Opened(from, region, arrays, seen));
            bool AnyStored() => (ObjectLocal(value) is not { } local || ScopeLocals.Contains(local)) &&
                Any(Reaching(value, region).SelectMany(store => Makers(store)), arrays);
            switch (value.OpCode.Code)
            {
                case Code.Call or Code.Callvirt or Code.Calli:
                    if (!NamesScope(value, arrays)) return false;
                    if (!Passes(value)) return true;
                    var call = (MethodReference)value.Operand;
                    // A getter on a wrapper can return its constructor argument.
                    if (call.HasThis && Any(Makers(value, call.Parameters.Count), 0)) return true;
                    // F#'s `let scope, clock = openBoth provider` and `Some scope`, and OpenAsync().Result.
                    if (Getter(value))
                        return WrappedResult(call) && Makers(value).Any(from => Made(from, region, []));
                    // Pass(provider.CreateScope())
                    return call.Parameters.Any(p => Any(Argument(value, p.Index), arrays));
                // An IServiceScope is boxed first.
                case Code.Box:
                    return Any(Makers(value), arrays);
                case Code.Castclass or Code.Isinst or Code.Unbox_Any:
                    // Follow a boxed scope through its original arguments or receiver.
                    // A factory returning object only reveals the scope at the cast.
                    return NamesScope(value, arrays) &&
                        (Any(Makers(value), arrays) || Makers(value).Any(from => Made(from, region, [])));
                case Code.Newobj:
                    return ((IMethodSignature)value.Operand).Parameters.Any(p => Any(Argument(value, p.Index), arrays));
                case Code.Ldelem_Ref or Code.Ldelem_Any:
                    return Any(Makers(value, 1), arrays + 1);
                case Code.Ldloc or Code.Ldarg:
                    return (NamesScope(value, arrays) || ObjectLocal(value) != null) && AnyStored();
                // var (scope, clock) = OpenBoth(provider) reads the fields of a struct.
                case Code.Ldfld:
                    return (NamesScope(value, arrays) || ObjectLocal(value) != null) && (AnyStored() || Any(Makers(value), 0));
                case Code.Ldloca or Code.Ldarga or Code.Ldflda or Code.Ldind_Ref:
                    return AnyStored();
                default:
                    return false;
            }
        }

        // (IServiceScope)Open(provider), where Open returns an object, also with a variable for it.
        bool Made(Op value, ScopeRange region, HashSet<Op> seen) => seen.Add(value) && (Calls(value) ? !Passes(value) : value.OpCode.Code switch
        {
            Code.Castclass or Code.Isinst or Code.Unbox_Any => Makers(value).Any(from => Made(from, region, seen)),
            Code.Ldloc or Code.Ldarg or Code.Ldfld or Code.Ldloca or Code.Ldarga or Code.Ldflda => Reaching(value, region).SelectMany(store => Makers(store)).Any(from => Made(from, region, seen)),
            _ => false
        });

        static bool Calls(Op op) => op.OpCode.Code is Code.Call or Code.Callvirt or Code.Calli;

        static bool WrappedResult(MethodReference call) =>
            call.DeclaringType.Name is ['T', 'u', 'p', 'l', 'e', '`', ..] or "FSharpOption`1" or "FSharpValueOption`1" or "Task`1" or "ValueTask`1";

        // Properties and collection methods such as First and ToArray can
        // pass on an existing scope. An await, delegate invocation or a
        // factory argument (`T Retry<T>(Func<T>)`) can produce a fresh scope.
        static bool Passes(Op call)
        {
            if (call.Operand is not MethodReference method) return false;
            if (Getter(call))
            {
                // Even a library getter can run a factory (Lazy<T>.Value).
                // Trust known accessors and getters that simply read fields.
                var type = method.DeclaringType;
                if (type.Scope.Name is "System.Private.CoreLib" or "BflatLib" or "FSharp.Core" &&
                    (WrappedResult(method) || type.Name == "Nullable`1" ||
                        type.Namespace == "System.Collections.Generic" && method.Name is "get_Item" or "get_Current")) return true;
                try { return ReadsFields(method.Resolve()); }
                catch (AssemblyResolutionException) { return false; }
            }
            return method.ReturnType.ContainsGenericParameter && method.Name is not ("GetResult" or "Invoke") &&
                !method.Parameters.Any(p => p.ParameterType is GenericInstanceType func &&
                    (func is { Namespace: "Microsoft.FSharp.Core", Name: "FSharpFunc`2" } ||
                        func.Namespace == "System" && func.Name.StartsWith("Func`", StringComparison.Ordinal)) &&
                    Carries(method.ReturnType, func.GenericArguments[^1]));

            // T[] OpenArray<T>(Func<T> open) invokes a factory for its elements.
            static bool Carries(TypeReference result, TypeReference item) =>
                result.FullName == item.FullName || result is ArrayType array && Carries(array.ElementType, item);
        }

        // Debug can spill the result of a field selection (a ?? b) to a
        // local and branch to a common return. Calls may create a new scope.
        static bool ReadsFields(MethodDefinition? method) =>
            method is { IsGetter: true, HasBody: true } &&
            (!method.IsVirtual || method.IsFinal || method.DeclaringType.IsSealed) &&
            method.Body.Instructions.All(op => op.OpCode.Code is
                Code.Nop or Code.Ldarg_0 or Code.Ldfld or Code.Ldsfld or Code.Ret or Code.Ldnull or
                Code.Dup or Code.Pop or Code.Br or Code.Br_S or Code.Brtrue or Code.Brtrue_S or
                Code.Brfalse or Code.Brfalse_S or >= Code.Ldloc_0 and <= Code.Stloc_3 or
                Code.Ldloc or Code.Ldloc_S or Code.Stloc or Code.Stloc_S);

        static bool Getter(Op call) => call.Operand is MethodReference { Name: ['g', 'e', 't', '_', ..] };

        // Follow T : U, U : IServiceScope, without examining a container's
        // type arguments. A List<T>.Enumerator is not itself a scope.
        static bool ConstrainedToScope(TypeReference type, HashSet<GenericParameter>? seen = null)
        {
            if (type is not GenericParameter { HasConstraints: true } p || !(seen ??= []).Add(p)) return false;
            return p.Constraints.Any(c => ServiceScopeInterface(c.ConstraintType) || ConstrainedToScope(c.ConstraintType, seen));
        }

        // A reference local can hide a scope as an object or in a wrapper
        // of its own class. In an async method, locals are fields.
        object? ObjectLocal(Op op) => op.OpCode.Code switch
        {
            Code.Ldloc or Code.Ldarg or Code.Stloc or Code.Starg or Code.Ldfld or Code.Stfld => ObjectVariable(op),
            // Release reads `ref object other = ref made` at once.
            Code.Ldind_Ref => Makers(op).Select(from => from.OpCode.Code is Code.Ldloca or Code.Ldarga or Code.Ldflda ? ObjectVariable(from) : null)
                .FirstOrDefault(variable => variable != null),
            _ => null
        };

        object? ObjectVariable(Op op) =>
            op.Operand is not FieldReference field ? CanWrap(originalTypes[slots[op.Operand]]) ? op.Operand : null :
            CanWrap(FieldType(field)) && field.DeclaringType.Resolve() is { } step && IsAsyncMachine(step) ? Variable(field) : null;

        static bool CanWrap(TypeReference type) => !type.IsValueType && !type.IsByReference && !type.IsPointer &&
            !type.IsArray && type.MetadataType != MetadataType.String;

        // In a generic class each instruction has a reference of its own to the same field.
        readonly Dictionary<FieldReference, object> fields = [];
        object? Variable(object? operand)
        {
            if (operand is not FieldReference field) return operand;
            if (!fields.TryGetValue(field, out var found)) fields.Add(field, found = field.Resolve() ?? field);
            return found;
        }

        // The object locals that get a scope anywhere in the method, also from one to another or in
        // a new object. All others need no search, which is slow for an array literal of thousands.
        HashSet<object>? scopeLocals;
        HashSet<object> ScopeLocals => scopeLocals ??= FindScopeLocals();

        HashSet<object> FindScopeLocals()
        {
            var found = new HashSet<object>();
            var copies = new List<(object From, object To)>();
            foreach (var store in source.Instructions)
            {
                if (store.OpCode.Code is not (Code.Stloc or Code.Starg or Code.Stfld) || ObjectLocal(store) is not { } to) continue;
                var seen = new HashSet<Op>();
                var values = new Stack<Op>(Makers(store));
                while (values.TryPop(out var value))
                    if (!seen.Add(value)) continue;
                    else if (value.OpCode == Newobj)
                        foreach (var p in ((IMethodSignature)value.Operand).Parameters)
                            foreach (var from in Argument(value, p.Index)) values.Push(from);
                    else if (NamesScope(value) || NamesScope(value, 1)) found.Add(to);
                    else if (ObjectLocal(value) is { } from) copies.Add((from, to));
            }
            var next = copies.ToLookup(copy => copy.From, copy => copy.To);
            var pending = new Stack<object>(found);
            while (pending.TryPop(out var local))
                foreach (var to in next[local])
                    if (found.Add(to)) pending.Push(to);
            return found;
        }

        // Whether an object local can have a scope here, also one from another such local.
        bool HoldsScope(Op read) => ObjectLocal(read) is { } local && ScopeLocals.Contains(local) &&
            ProtectedRange(read) is { } region && (Opened(read, region) || Opened(read, region, arrays: 1));

        // The stores whose value a read can get, in the region only. Release has one slot for the
        // locals of two blocks: `{ object a = scope; } { object b = name; }`.
        IEnumerable<Op> Reaching(Op read, ScopeRange region)
        {
            var from = read.OpCode.Code == Code.Ldind_Ref ? ObjectLocal(read) : Variable(read.Operand);
            if (from == null) return [];
            var all = Stores[from].Select(Index).Where(region.Contains).ToList();
            if (all.Count == 0) return [];
            int index = Index(read);
            if (Last(Blocks[index], index) is { } near) return [source.Instructions[near]];
            // A big array literal reads the same local for thousands of elements.
            var key = (from, Blocks[index], region);
            if (reaching.TryGetValue(key, out var found)) return found;
            reaching.Add(key, found = []);
            Trace(index, null);
            return found;

            // On a normal leave, only paths through the cleanup that reach
            // its entry without a write can use the value at that leave.
            // The exceptional entries from elsewhere in the try do not
            // resume at this leave's destination.
            bool Trace(int at, Op? entry)
            {
                var seen = new HashSet<int>();
                var pending = new Stack<int>();
                if (entry == null) pending.Push(Blocks[at]);
                else Before(at);
                bool needsInput = false;
                while (pending.TryPop(out int block))
                {
                    if (!seen.Add(block)) continue;
                    var first = source.Instructions[block];
                    if (first == entry) needsInput = true;
                    else if (block > 0 && FallsThrough(first.Previous)) Before(block - 1);
                    foreach (var jump in Jumps[first])
                    {
                        int origin = Index(jump);
                        if (jump.OpCode != Leave || !OverwrittenInFinally(origin, block)) Before(origin);
                    }
                    if (first == entry) continue;
                    // An exception can come from anywhere in the try.
                    foreach (var h in source.ExceptionHandlers)
                        if (h.HandlerStart == first || h.FilterStart == first)
                        {
                            int start = Index(h.TryStart);
                            found.UnionWith(all.Where(i => start <= i && i < Index(h.TryEnd)).Select(i => source.Instructions[i]));
                            if (region.Contains(start)) pending.Push(start);
                        }
                }
                return needsInput;

                void Before(int instruction)
                {
                    if (!region.Contains(instruction)) return;
                    if (Last(Blocks[instruction], instruction + 1) is { } store) found.Add(source.Instructions[store]);
                    else pending.Push(Blocks[instruction]);
                }
            }

            // Work backwards through the cleanups a leave runs, outermost first.
            bool OverwrittenInFinally(int at, int target)
            {
                foreach (var nested in regions)
                {
                    if (!ExitsTry(nested.Begin, nested.End, at, target)) continue;
                    var h = nested.Handlers[0];
                    if (h.HandlerType != ExceptionHandlerType.Finally ||
                        Last(Index(h.HandlerStart), Index(h.HandlerEnd)) == null) continue;
                    bool needsInput = false;
                    for (var op = h.HandlerStart; op != h.HandlerEnd; op = op.Next)
                        if (op.OpCode == Endfinally && !NestedExit(h, Index(op)))
                            needsInput |= Trace(Index(op), h.HandlerStart);
                    if (!needsInput) return true;
                }
                return false;
            }

            // An inner endfinally resumes in the outer handler. Only the
            // outer handler's own exits reach the destination of this leave.
            bool NestedExit(ExceptionHandler outer, int end) => source.ExceptionHandlers.Any(h =>
                h.HandlerType == ExceptionHandlerType.Finally && Index(h.HandlerStart) > Index(outer.HandlerStart) &&
                Index(h.HandlerStart) <= end && end < Index(h.HandlerEnd));

            int? Last(int start, int end)
            {
                int i = all.FindLastIndex(at => at < end);
                return i >= 0 && all[i] >= start ? all[i] : null;
            }
        }

        static bool ExitsTry(int start, int end, int from, int to) =>
            start <= from && from < end && (to < start || to >= end);

        readonly Dictionary<(object, int, ScopeRange), HashSet<Op>> reaching = [];

        static bool FallsThrough(Op op) => op.OpCode.FlowControl is not (FlowControl.Branch or FlowControl.Return or FlowControl.Throw);

        // Where the straight-line code around each instruction starts.
        int[]? blocks;
        int[] Blocks => blocks ??= FindBlocks();

        int[] FindBlocks()
        {
            var starts = source.ExceptionHandlers.SelectMany(h => new[] { h.TryStart, h.HandlerStart, h.FilterStart }).ToHashSet();
            var found = new int[source.Instructions.Count];
            for (int i = 1; i < found.Length; i++)
            {
                var op = source.Instructions[i];
                found[i] = starts.Contains(op) || Jumps[op].Any() || !FallsThrough(op.Previous) ? i : found[i - 1];
            }
            return found;
        }

        ILookup<object, Op>? stores;
        ILookup<object, Op> Stores => stores ??= source.Instructions
            .Where(op => op.OpCode.Code is Code.Stloc or Code.Starg or Code.Stfld).ToLookup(op => Variable(op.Operand)!);

        readonly record struct ScopeRange(int Begin, int End)
        {
            public bool Contains(int at) => Begin <= at && at < End;
        }

        // A catch or finally can see stores across nested cleanups. An outer
        // using or lock must not pull an earlier acquisition into the try.
        ScopeRange? ProtectedRange(Op op)
        {
            int at = Index(op);
            ScopeRange? inner = null;
            foreach (var region in regions)
            {
                var handler = region.Handlers[0];
                var body = new ScopeRange(region.Begin, region.End);
                if (body.Contains(at))
                {
                    if (!CleanupOnly(handler)) return body;
                    inner = body;
                }
                else if (handler.HandlerType == ExceptionHandlerType.Finally)
                {
                    // Finish protects the cleanup itself while an exception
                    // is pending. Its mark starts after the try body.
                    var cleanup = new ScopeRange(Index(handler.HandlerStart), Index(handler.HandlerEnd));
                    if (cleanup.Contains(at)) return cleanup;
                }
            }
            return inner;

            bool CleanupOnly(ExceptionHandler h)
            {
                if (h.HandlerType != ExceptionHandlerType.Finally) return false;
                // Even a compiler-generated using can run application code
                // that reads a field or array written inside a nested lock.
                var ops = new List<Op>();
                for (var op = h.HandlerStart; op != h.HandlerEnd; op = op.Next)
                {
                    if (op.OpCode != Nop) ops.Add(op);
                    if (ops.Count > 5) return false;
                }
                return ops switch
                {
                    [{ OpCode.Code: Code.Ldloc } test, { OpCode.Code: Code.Brfalse } guard,
                        { OpCode.Code: Code.Ldloc } load, var call, { OpCode.Code: Code.Endfinally } end]
                        when guard.Operand == end =>
                        call.Operand is MethodReference { Name: "Exit", DeclaringType.FullName: "System.Threading.Monitor" } ||
                        test.Operand == load.Operand && Dispose(load, call),
                    [{ OpCode.Code: Code.Ldloca } load, { OpCode.Code: Code.Constrained }, var call,
                        { OpCode.Code: Code.Endfinally }] => Dispose(load, call),
                    [{ OpCode.Code: Code.Ldloca } load, var call, { OpCode.Code: Code.Endfinally }] => Dispose(load, call),
                    _ => false
                };

                bool Dispose(Op load, Op call)
                {
                    if (call.Operand is not MethodReference { Name: "Dispose", Parameters.Count: 0 }) return false;
                    var type = ((VariableDefinition)load.Operand).VariableType;
                    if (ServiceScope(type)) return true;
                    // A user subclass can override Dispose. Require a concrete
                    // library allocation, not just a library-typed local.
                    if (type.Scope.Name is not ("BflatLib" or "System.Private.CoreLib")) return false;
                    return Stores[load.Operand].SelectMany(store => Makers(store)).ToArray() is [var value] &&
                        value.OpCode == Newobj && value.Operand is MethodReference ctor &&
                        ctor.DeclaringType.Scope.Name == type.Scope.Name;
                }
            }
        }

        // A scope can be in it, but nothing says so.
        static bool HidesScope(TypeReference type) => type.FullName is "System.Object" or "System.IDisposable" or "System.ValueType";

        // Casting a visible scope through an unconstrained T does not hide its origin.
        static bool TransparentCast(Op op) => op.Operand is GenericParameter p
            ? !ConstrainedToScope(p) && !AllowsRefStruct(p)
            : HidesScope((TypeReference)op.Operand);

        // Makers for an element, which counts only what the store itself says: a statement
        // that Release puts between a value and its store ends it. Null for one that can't be followed.
        HashSet<Op?> StoredValues(Op store)
        {
            var found = new HashSet<Op?>();
            var seen = new HashSet<Op>();
            // A loop, since a big array literal has a statement for each element.
            var pending = new Stack<Op>([store]);
            while (pending.TryPop(out var at))
            {
                if (!seen.Add(at)) continue;
                if (at.Previous is { } value && value.OpCode.FlowControl is not
                    (FlowControl.Branch or FlowControl.Return or FlowControl.Throw))
                {
                    // A cast to object or IDisposable leaves open what it is.
                    // F# boxes a reference, too, which does nothing.
                    if (value.OpCode.Code is Code.Nop or Code.Dup ||
                        value.OpCode.Code is Code.Castclass or Code.Isinst or Code.Unbox_Any or Code.Box &&
                        TransparentCast(value)) pending.Push(value);
                    else if (TemporaryCheck.Pushes(value) == 0 && Linear(value))
                    {
                        // Only `last = value`, without statements: not a property's setter.
                        bool last = value.OpCode.Code is Code.Stloc or Code.Starg or Code.Stsfld &&
                            value.Previous?.OpCode.Code == Code.Dup && !Jumps[value].Any();
                        if (last && Start(value) is { } first) pending.Push(first);
                        else found.Add(null);
                    }
                    else found.Add(value.OpCode.FlowControl == FlowControl.Cond_Branch ? null : value);
                }
                foreach (var jump in Jumps[at])
                    if (jump.OpCode.Code is Code.Br or Code.Br_S) pending.Push(jump);
                    // value ?? other: dup, brtrue, pop, other
                    else if (jump.OpCode.Code is Code.Brtrue or Code.Brtrue_S or Code.Brfalse or Code.Brfalse_S &&
                        jump.Previous?.OpCode.Code == Code.Dup && !Jumps[jump].Any()) pending.Push(jump.Previous);
                    else found.Add(null);
            }
            return found;
        }

        // The first instruction of a statement that ends with op, or null if it has a branch.
        Op? Start(Op op)
        {
            for (int needs = TemporaryCheck.Pops(op); ; needs += TemporaryCheck.Pops(op) - TemporaryCheck.Pushes(op))
            {
                if (needs <= 0) return op;
                if (Jumps[op].Any() || op.Previous is not { } previous || !Linear(previous)) return null;
                op = previous;
            }
        }

        // The branches to each instruction.
        ILookup<Op, Op>? jumps;
        ILookup<Op, Op> Jumps => jumps ??= source.Instructions
            .SelectMany(from => from.Operand is Op one ? [(from, to: one)] : from.Operand is Op[] all ? all.Select(to => (from, to)) : [])
            .ToLookup(jump => jump.to, jump => jump.from);

        // The local lives in the original method. A try may assign it
        // for an enclosing handler to read or dispose. Count only marks
        // between that assignment and its outermost use in this method.
        int ScopeDepth(Op store)
        {
            var v = store.Operand;
            var type = originalTypes[slots[v]];
            bool service = ServiceScope(type) || MayHoldService(type);
            if (!service && !ContainsScope(type)) return 0;
            // A ref local can already point at the destination when the
            // try starts. Reads via that alias never name the stored slot.
            if (type is ByReferenceType ||
                source.Variables.Any(v => v.VariableType is ByReferenceType alias && ContainsScope(alias)))
                throw Unsupported("aliasing ServiceScope, an allocator override or Arena.ObjectScope by reference " +
                    "while assigning a scope inside a protected block. Use the scope local directly");
            bool aliased = MayHoldService(type) && Aliased.Contains(v);
            if (aliased && StoresScope(store))
                throw Unsupported("aliasing an object that is a ServiceScope by reference inside a protected block. Use the local directly");
            int at = Index(store);
            int levels = 0;
            foreach (var region in regions)
            {
                if (at < region.Begin || at >= region.End || !aliased && !LiveAfterExit(store, region)) continue;
                // A service scope owns a cleanup ticket but does not
                // install an allocator that needs reactivation on failure.
                if (service)
                {
                    levels++;
                    continue;
                }
                if (AllocatorOverride(type))
                    throw Unsupported("keeping an allocator override assigned inside a protected block " +
                        "for use after it. Open Lasting or GuardHeapAllocations before the try");
                if (!ObjectScope(type))
                    throw Unsupported("keeping a struct containing Arena.ObjectScope, ServiceScope or an allocator override " +
                        "across a protected block. Keep the scope in a separate local variable");
                levels++;
                if (!region.Retained.Contains(slots[v])) region.Retained.Add(slots[v]);
            }
            return levels;
        }

        // A handler may keep the service without keeping the scope (#746).
        // At the getter the receiver is still on the stack, even if the
        // compiler gave the scope no local. Never inspect the service itself:
        // a reused slot can contain an object whose scope has already closed.
        // The runtime checks which mark owns this exact ticket. A scope
        // from before the try is left alone, even behind a cast or ref.
        int ServiceDepth(Op getter, out int outer)
        {
            int at = Index(getter), levels = 0;
            outer = int.MaxValue;
            foreach (var region in regions)
            {
                if (at < region.Begin || at >= region.End) continue;
                // Outer regions come first. Count every intervening mark.
                if (levels == 0 && !KeepsReference(region)) continue;
                if (levels == 0) outer = region.Begin;
                levels++;
            }
            return levels;
        }

        readonly Dictionary<Region, bool> keepsReference = [];
        bool KeepsReference(Region region)
        {
            if (keepsReference.TryGetValue(region, out bool kept)) return kept;
            for (int i = region.Begin; i < region.End; i++)
            {
                var store = source.Instructions[i];
                // An indirect write can replace a local through a ref
                // acquired before the try. The store need not name the local.
                if (store.OpCode.Code == Code.Stind_Ref && Aliased.Count != 0)
                    return keepsReference[region] = true;
                // An async local can be a field of MoveNext's state machine.
                var type = store.OpCode.Code switch
                {
                    Code.Stloc or Code.Starg => originalTypes[slots[store.Operand]],
                    Code.Stfld when store.Operand is FieldReference field &&
                        field.DeclaringType.GetElementType().FullName == method.DeclaringType.FullName &&
                        IsAsyncMachine(method.DeclaringType) => FieldType(field),
                    _ => null
                };
                if (type != null && !type.IsValueType && !type.IsByReference && !type.IsPointer &&
                    (Aliased.Contains(Variable(store.Operand)!) || LiveAfterExit(store, region)))
                    return keepsReference[region] = true;
            }
            return keepsReference[region] = false;
        }

        // The variables that a ref local may refer to: `ref kept`, `some ? ref kept : ref spare`,
        // or what a method makes of it, `ref Pick(ref kept)`. In an async method they are fields.
        HashSet<object>? aliased;
        HashSet<object> Aliased => aliased ??= FindAliased();

        HashSet<object> FindAliased()
        {
            var found = new HashSet<object>();
            var pending = new Stack<Op>(source.Instructions
                .Where(op => op is { OpCode.Code: Code.Stloc, Operand: VariableDefinition { VariableType: ByReferenceType } }).SelectMany(op => Makers(op)));
            while (pending.TryPop(out var value))
                if (value.OpCode.Code is Code.Ldloca or Code.Ldarga or Code.Ldflda) found.Add(Variable(value.Operand)!);
                else if (value.OpCode.Code is Code.Call or Code.Callvirt or Code.Calli && value.Operand is IMethodSignature call &&
                    (call.ReturnType is IModifierType modified ? modified.ElementType : call.ReturnType) is ByReferenceType)
                    foreach (var p in call.Parameters)
                        foreach (var from in Argument(value, p.Index)) pending.Push(from);
            return found;
        }

        // C# nests a catch inside the try of a trailing finally. Move only
        // acquisitions with a pending Exit past the intervening catches.
        // An ordinary lock statement has no intervening catch.
        int LockDepth(Op enter, MethodReference call)
        {
            int at = Index(enter), catches = 0;
            // A ref flag is the last argument. A bool result can instead
            // be stored into the flag, including after a timeout expression.
            var input = enter.Previous;
            object? flag = null;
            if (call.Parameters.LastOrDefault()?.ParameterType.FullName == "System.Boolean&")
            {
                if (input.OpCode.Code is not (Code.Ldloca or Code.Ldarga)) return 0;
                flag = input.Operand;
            }
            else if (call.ReturnType.MetadataType == MetadataType.Boolean &&
                enter.Next.OpCode.Code is Code.Stloc or Code.Starg)
                flag = enter.Next.Operand;

            bool direct = call.Parameters.Count == (call.HasThis ? 0 : 1);
            for (int i = regions.Count - 1; i >= 0; i--)
            {
                var region = regions[i];
                if (at < region.Begin || at >= region.End) continue;
                var handler = region.Handlers[0];
                if (handler.HandlerType != ExceptionHandlerType.Finally)
                {
                    catches++;
                    continue;
                }
                bool readsFlag = false;
                for (var op = handler.HandlerStart; op != handler.HandlerEnd; op = op.Next)
                {
                    if (flag != null && op.OpCode.Code is Code.Ldloc or Code.Ldarg && op.Operand == flag)
                        readsFlag = true;
                    if (op.OpCode.Code is Code.Call or Code.Callvirt &&
                        op.Operand is MethodReference { Name: "Exit", DeclaringType.Scope.Name: "BflatLib" } exit &&
                        exit.DeclaringType.FullName == call.DeclaringType.FullName &&
                        (readsFlag || direct && SameGate(input, op.Previous)))
                        return catches;
                }
            }
            return 0;
        }

        // Match the receiver too. Two different instances can have the
        // same field definition and still hold unrelated locks.
        static bool SameGate(Op left, Op right)
        {
            while (left.OpCode == Ldfld && right.OpCode == Ldfld && left.Operand == right.Operand)
            {
                left = left.Previous;
                right = right.Previous;
            }
            return left.OpCode.Code is Code.Ldloc or Code.Ldarg or Code.Ldsfld &&
                left.OpCode == right.OpCode && left.Operand == right.Operand;
        }

        // Async steps and closures can store a local in a generated
        // field. A callback inside a using may capture the scope safely
        // when the handler never needs that field after the block.
        bool HoistedScopeLocal(Op store, FieldReference target)
        {
            if (store.OpCode != Stfld) return false;
            var type = target.DeclaringType.Resolve();
            // An IDisposable field may hold a boxed scope: `using (log.BeginScope(id))`
            // around an await. Only this method uses an async step's fields, so
            // where it does says enough. A closure's may be read by the method
            // around it, after the block.
            if (!ServiceScope(target.FieldType) &&
                !(MayHoldService(FieldType(target)) && type != null && IsAsyncMachine(type))) return false;
            if (MayHoldService(FieldType(target)) && Aliased.Contains(Variable(target)!)) return false;
            if (type == null || !type.CustomAttributes.Any(a =>
                    a.AttributeType.FullName == "System.Runtime.CompilerServices.CompilerGeneratedAttribute"))
                return false;
            int at = Index(store);
            foreach (var region in regions)
            {
                if (at < region.Begin || at >= region.End) continue;
                if (LiveAfterExit(store, region)) return false;
                if (CaptureEscapes(type, region))
                    throw Unsupported("a callback that may carry a ServiceScope outside a protected block. " +
                        "Invoke it directly inside the block or open the scope before the try");
            }
            return true;
        }

        // A catch can read the field indirectly by invoking a delegate
        // made from this closure. Follow delegate locals as well as the
        // field itself. An inline callback used inside the try stays local.
        bool CaptureEscapes(TypeDefinition closure, Region region)
        {
            if (IsAsyncMachine(closure)) return false;
            for (int i = 0; i < source.Instructions.Count; i++)
            {
                var op = source.Instructions[i];
                if (op.OpCode.Code is not (Code.Ldftn or Code.Ldvirtftn) ||
                    op.Operand is not MethodReference target ||
                    target.DeclaringType.GetElementType().FullName != closure.FullName) continue;
                if (i < region.Begin || i >= region.End) return true;
                if (op.Next?.OpCode != Newobj || !UsedLocally(op.Next.Next)) return true;
            }
            return false;

            // A call may store or return the callback. Follow copies into
            // locals and require a known consumer on every read. Taking
            // the address of a local also allows the delegate to escape.
            bool UsedLocally(Op? use)
            {
                while (use?.OpCode == Nop) use = use.Next;
                if (use == null || Index(use) < region.Begin || Index(use) >= region.End) return false;
                if (use.OpCode == Pop || InvokedHere(use)) return true;
                if (use.OpCode == Call && use.Operand is MethodReference helper)
                    return InvokesLastArgument(helper);
                if (use.OpCode != Stloc || LiveAfterExit(use, region)) return false;
                foreach (var read in source.Instructions)
                    if (read.Operand == use.Operand && read.OpCode != Stloc &&
                        (read.OpCode != Ldloc || !InvokedHere(read.Next))) return false;
                return true;
            }
        }

        static bool InvokedHere(Op? use)
        {
            while (use?.OpCode == Nop) use = use.Next;
            // Catch.Run(Func<T>, out T) takes the result address last.
            if (use?.OpCode.Code is Code.Ldloca or Code.Ldloca_S or Code.Ldarga or Code.Ldarga_S)
                return use.Next?.OpCode == Call && use.Next.Operand is MethodReference
                    { DeclaringType: { FullName: "Catch", Scope.Name: "BflatLib" }, Name: "Run", Parameters.Count: 2 };
            if (use?.OpCode.Code is not (Code.Call or Code.Callvirt) ||
                use.Operand is not MethodReference call) return false;
            return call is { DeclaringType: { FullName: "Catch", Scope.Name: "BflatLib" }, Name: "Run" } ||
                call is { Name: "Invoke", HasThis: true, Parameters.Count: 0 } &&
                call.DeclaringType.Resolve()?.BaseType?.FullName == "System.MulticastDelegate";
        }

        // Accept synchronous wrappers such as Fails(label, action) when
        // every load of the callback goes straight to an invocation. The
        // callee may still have the short argument opcodes from Roslyn.
        static bool InvokesLastArgument(MethodReference helper)
        {
            if (helper.Resolve() is not { IsStatic: true, HasBody: true, Parameters.Count: > 0 } target ||
                target.IsAbstract || target.IsVirtual)
                return false;
            var parameter = target.Parameters[^1];
            foreach (var op in target.Body.Instructions)
            {
                if (op.OpCode == Jmp) return false;
                if (op.OpCode.Code is >= Code.Ldarg_0 and <= Code.Ldarg_3)
                {
                    if (op.OpCode.Code - Code.Ldarg_0 != parameter.Index) continue;
                }
                else if (op.Operand != parameter) continue;
                else if (op.OpCode.Code is not (Code.Ldarg or Code.Ldarg_S)) return false;
                if (!InvokedHere(op.Next)) return false;
            }
            return true;
        }

        // A handler can continue at a loop header before the assignment.
        // Follow both normal and exceptional successors until this value
        // is overwritten. A path may even re-enter the same try.
        bool LiveAfterExit(Op store, Region owner)
        {
            var variable = Variable(store.Operand);
            var seen = new HashSet<(Op, bool)>();
            var pending = new Stack<(Op?, bool)>();
            pending.Push((store.Next, false));
            while (pending.TryPop(out var item))
            {
                var (op, exited) = item;
                if (op == null) continue;
                int i = Index(op);
                exited |= i < owner.Begin || i >= owner.End;
                if (!seen.Add((op, exited))) continue;
                if (op.Operand != null && Variable(op.Operand) == variable)
                {
                    if (op.OpCode.Code is Code.Stloc or Code.Starg or Code.Stfld) continue;
                    if (op.OpCode.Code is Code.Ldloca or Code.Ldarga or Code.Ldflda && op.Next?.OpCode == Initobj)
                        continue;
                    if (exited) return true;
                }

                // A leave reaches its destination via enclosing finally
                // blocks. A throw can also skip nonmatching catches.
                foreach (var region in regions)
                    if (region.Begin <= i && i < region.End)
                        foreach (var handler in region.Handlers)
                            pending.Push((handler.HandlerStart, exited));
                if (op.Operand is Op target) pending.Push((target, exited));
                if (op.Operand is Op[] targets)
                    foreach (var branch in targets) pending.Push((branch, exited));
                if (op.OpCode.FlowControl is not (FlowControl.Branch or FlowControl.Return or FlowControl.Throw))
                    pending.Push((op.Next, exited));
            }
            return false;
        }

        bool MultipleExits(int begin, int end)
        {
            Op? first = null;
            for (int i = begin; i < end; i++)
            {
                var op = source.Instructions[i];
                if (op.OpCode != Leave) continue;
                var target = (Op)op.Operand;
                int index = Index(target);
                if (index >= begin && index < end) continue;
                first ??= target;
                if (first != target) return true;
            }
            return false;
        }

        sealed class Emitter(RewriteMethod owner, MethodBody output, VariableDefinition? state, int begin, int end,
            (int Start, FieldDefinition Error)[] cleanups)
        {
            readonly Dictionary<Op, int> exits = new();
            readonly Dictionary<FieldDefinition, VariableDefinition> scratch = new();
            readonly Dictionary<Op, int> positions = new();
            // A single destination (including the usual return) needs no
            // selector. For break/continue, save which path left the try.
            readonly FieldDefinition? destination = state == null && owner.MultipleExits(begin, end)
                ? owner.Field(owner.module.TypeSystem.Int32) : null;

            public void Emit(Op op) => output.Instructions.Add(op);
            public void Address() => Emit(state == null ? Op.Create(Ldarg_0) : Op.Create(Ldloca, state));
            void Read(FieldDefinition field)
            {
                Address();
                Emit(Op.Create(Ldfld, owner.Bind(field)));
            }

            // A label is needed only at branch targets. Inserting a nop
            // between a prefix (e.g. constrained.) and its call is invalid.
            readonly List<Op> branches = new();

            void Branch(Op op)
            {
                branches.Add(op);
                Emit(op);
            }

            public void Finish()
            {
                foreach (var branch in branches)
                    branch.Operand = branch.Operand is Op target ? Resolve(target)
                        : ((Op[])branch.Operand).Select(Resolve).ToArray();

                Op Resolve(Op target)
                {
                    if (!positions.TryGetValue(target, out int index) || index >= output.Instructions.Count)
                        throw owner.Unsupported("a branch across protected regions");
                    return output.Instructions[index];
                }
            }

            void RetainService(Op op)
            {
                // Prefixes must stay adjacent to their call. A constrained
                // receiver is already a managed pointer, including ref T.
                var constraint = op.OpCode == Constrained ? (TypeReference)op.Operand : null;
                var getter = constraint == null ? op : op.Next;
                if (getter?.Operand is not MethodReference { Name: "get_ServiceProvider", DeclaringType: var scope } ||
                    !(ServiceScope(scope) || ServiceScopeInterface(scope))) return;
                int depth = owner.ServiceDepth(getter, out int outer);
                if (depth == 0) return;

                Emit(Op.Create(Dup));
                if (constraint == null && ServiceScopeInterface(scope))
                {
                    var box = new VariableDefinition(scope);
                    output.Variables.Add(box);
                    Emit(Op.Create(Stloc, box));
                    Emit(Op.Create(Ldloca, box));
                }
                Emit(Op.Create(Ldc_I4, depth));
                // Finish installs an extra mark only when unwinding an
                // exception. Count it if it lies inside the outermost try.
                foreach (var cleanup in cleanups)
                {
                    if (cleanup.Start < outer) continue;
                    Read(cleanup.Error);
                    Emit(Op.Create(Ldnull));
                    Emit(Op.Create(Cgt_Un));
                    Emit(Op.Create(Add));
                }
                Emit(Op.Create(Call, owner.RetainMethod(constraint ?? scope)));
            }

            public void Range(int first, int limit, FieldDefinition? caught, Op? done)
            {
                for (int k = first; k < limit;)
                {
                    var op = owner.source.Instructions[k];
                    if (op == owner.step?.HandlerStart)
                    {
                        k = owner.Index(owner.step.HandlerEnd);
                        continue;
                    }
                    positions.Add(op, output.Instructions.Count);
                    if (owner.nextRegion < owner.regions.Count && owner.regions[owner.nextRegion].Begin == k)
                    {
                        var region = owner.regions[owner.nextRegion++];
                        k = Protected(region, caught, done);
                        if (k > limit) throw owner.Unsupported("overlapping handlers");
                        continue;
                    }
                    k++;
                    int start = output.Instructions.Count;
                    if (state == null && owner.Runtime.serviceScope != null &&
                        op.OpCode.Code is Code.Constrained or Code.Call or Code.Callvirt &&
                        op.Previous is not { OpCode.OpCodeType: OpCodeType.Prefix })
                        RetainService(op);
                    switch (op.OpCode.Code)
                    {
                        case Code.Stfld or Code.Stsfld when state == null && op.Operand is FieldReference target &&
                            (!ServiceScopeInterface(FieldType(target)) && owner.ContainsScope(target.FieldType, target.DeclaringType) || owner.StoresScope(op)) && !owner.HoistedScopeLocal(op, target):
                            throw owner.Unsupported("storing ServiceScope, Arena.ObjectScope or an allocator override in a field " +
                                "inside a protected block. Keep the scope in a local variable");
                        case Code.Call or Code.Callvirt when state == null && owner.StoresProperty(op):
                            throw owner.Unsupported("storing ServiceScope in a property inside a protected block. " +
                                "Keep the scope in a local variable");
                        // A struct instance call can write through its implicit ref this.
                        case Code.Call or Code.Callvirt when state == null &&
                            op.Operand is MethodReference { HasThis: true, DeclaringType.IsValueType: true } receiver &&
                            !ObjectScope(receiver.DeclaringType) && !AllocatorOverride(receiver.DeclaringType) &&
                            !ServiceScope(receiver.DeclaringType) &&
                            owner.ContainsScope(receiver.DeclaringType):
                            throw owner.Unsupported("calling a method by reference on a struct containing " +
                                "Arena.ObjectScope, ServiceScope or an allocator override inside a protected block. " +
                                "Keep the scope in a separate local variable");
                        case Code.Call or Code.Callvirt or Code.Calli or Code.Newobj
                            when state == null && (owner.ScopeByReference((IMethodSignature)op.Operand) || owner.PassesScope(op)):
                        case Code.Stelem_Any or Code.Stobj or Code.Cpobj when state == null &&
                            !(op.OpCode == Stelem_Any && ServiceScopeInterface((TypeReference)op.Operand)) &&
                            owner.ContainsScope((TypeReference)op.Operand):
                        case Code.Stelem_Any or Code.Stobj or Code.Stelem_Ref or Code.Stind_Ref when state == null &&
                            owner.StoresScopeElement(op):
                            throw owner.Unsupported("passing or assigning ServiceScope, an allocator override or Arena.ObjectScope by reference " +
                                "inside a protected block. Return the scope by value instead");
                        case Code.Localloc when state == null:
                            // The pointer could outlive the outlined try body.
                            throw owner.Unsupported("stackalloc inside a protected block");
                        case Code.Call or Code.Callvirt when op.Operand is MethodReference
                            { DeclaringType.FullName: "System.Threading.Monitor" or "System.Threading.Lock",
                              DeclaringType.Scope.Name: "BflatLib", Name: "Enter" or "TryEnter" } enter:
                            Emit(Op.Create(op.OpCode, enter));
                            int catches = owner.LockDepth(op, enter);
                            if (catches != 0)
                            {
                                // A failed TryEnter must leave the preceding
                                // acquisition alone. Keep the caller's result.
                                var doneTaking = Op.Create(Nop);
                                if (enter.Name == "TryEnter")
                                {
                                    if (enter.ReturnType.MetadataType == MetadataType.Boolean)
                                        Emit(Op.Create(Dup));
                                    else
                                        Read(owner.slots[op.Previous.Operand]);
                                    Emit(Op.Create(Brfalse, doneTaking));
                                }
                                Emit(Op.Create(Ldc_I4, catches));
                                Emit(Op.Create(Call, owner.Runtime.retainLock));
                                Emit(doneTaking);
                            }
                            break;
                        case Code.Leave:
                            Leave((Op)op.Operand);
                            break;
                        case Code.Endfinally:
                            Emit(Op.Create(Br, done ?? throw owner.Unsupported("an unpaired endfinally")));
                            break;
                        case Code.Rethrow:
                            Resume(caught ?? throw owner.Unsupported("an unpaired rethrow"));
                            break;
                        case Code.Ldloc: case Code.Ldarg:
                            Read(owner.slots[op.Operand]);
                            break;
                        case Code.Ldloca: case Code.Ldarga:
                            Address();
                            Emit(Op.Create(Ldflda, owner.Bind(owner.slots[op.Operand])));
                            break;
                        case Code.Stloc: case Code.Starg:
                            var field = owner.slots[op.Operand];
                            if (!scratch.TryGetValue(field, out var value))
                            {
                                value = new VariableDefinition(owner.originalTypes[field]);
                                output.Variables.Add(value);
                                scratch.Add(field, value);
                            }
                            Emit(Op.Create(Stloc, value));
                            Address();
                            Emit(Op.Create(Ldloc, value));
                            Emit(Op.Create(Stfld, owner.Bind(field)));
                            int levels = state == null ? owner.ScopeDepth(op) : 0;
                            if (levels > 0)
                            {
                                Address();
                                Emit(Op.Create(Ldflda, owner.Bind(field)));
                                Emit(Op.Create(Ldc_I4, levels));
                                Emit(Op.Create(Call, owner.RetainMethod(owner.originalTypes[field])));
                            }
                            break;
                        default:
                            var copy = Op.Create(Nop);
                            copy.OpCode = op.OpCode;
                            copy.Operand = op.Operand;
                            if (op.Operand is Op or Op[]) Branch(copy);
                            else Emit(copy);
                            break;
                    }
                    // Only the emitter that translated this instruction owns
                    // its source location. Protected emits the try in a helper.
                    if (owner.points.TryGetValue(op, out var point))
                        output.Method.DebugInformation.SequencePoints.Add(
                            new SequencePoint(output.Instructions[start], point.Document)
                            {
                                StartLine = point.StartLine, StartColumn = point.StartColumn,
                                EndLine = point.EndLine, EndColumn = point.EndColumn
                            });
                }
            }

            void Resume(FieldDefinition error)
            {
                Read(error);
                Emit(Op.Create(Call, owner.Runtime.resume));
                Emit(Op.Create(Throw));
            }

            // A leave can cross several finally blocks. Each helper returns
            // its destination to its immediate caller. Only that caller can
            // tell whether another finally lies on the way.
            void Leave(Op target)
            {
                int index = owner.Index(target);
                if (index >= begin && index < end)
                {
                    Branch(Op.Create(Br, target));
                    return;
                }
                if (state != null) throw owner.Unsupported("a leave outside the method");
                if (!exits.TryGetValue(target, out int number))
                    exits.Add(target, number = exits.Count);
                if (destination != null)
                {
                    Address();
                    Emit(Op.Create(Ldc_I4, number));
                    Emit(Op.Create(Stfld, owner.Bind(destination)));
                }
                Emit(Op.Create(Ret));
            }

            MethodDefinition NewHelper()
            {
                var types = owner.module.TypeSystem;
                // A bounded allocation or crash trace may stop before the
                // caller of Protect. Keep the source method on the frame.
                var name = $"{owner.Original.Name}<ZeroTry{owner.Original.MetadataToken.RID}_{owner.nextHelper++}>";
                var helper = new MethodDefinition(name,
                    MethodAttributes.Static | MethodAttributes.Private, types.Void);
                helper.Parameters.Add(new ParameterDefinition(new PointerType(types.Void)));
                foreach (var p in owner.Original.GenericParameters)
                    helper.GenericParameters.Add(new GenericParameter(p.Name, helper) { Attributes = p.Attributes });
                owner.Original.DeclaringType.Methods.Add(helper);
                return helper;
            }

            int Protected(Region region, FieldDefinition? caught, Op? done)
            {
                var types = owner.module.TypeSystem;
                var helper = NewHelper();
                var body = new Emitter(owner, helper.Body, null, region.Begin, region.End, cleanups);
                body.Range(region.Begin, region.End, caught, null);
                body.Finish();

                // Ignore scopes that were already active on entry. Protect
                // restores those even if this region runs repeatedly in a loop.
                VariableDefinition? latest = null;
                if (region.Retained.Count != 0)
                {
                    latest = new VariableDefinition(types.UInt64);
                    output.Variables.Add(latest);
                    Emit(Op.Create(Call, owner.Runtime.scopeOrder));
                    Emit(Op.Create(Stloc, latest));
                }
                var handlers = region.Handlers;
                bool finallyOnly = handlers[0].HandlerType == ExceptionHandlerType.Finally;
                var error = owner.Field(owner.Runtime.protect.ReturnType);
                Address();
                Emit(Op.Create(Ldftn, owner.Bind(helper)));
                Address();
                Emit(Op.Create(Conv_U));
                Emit(Op.Create(finallyOnly ? Ldc_I4_0 : Ldc_I4_1));
                Emit(Op.Create(Call, owner.stateType == null ? owner.Runtime.protect : owner.Runtime.protectGeneric));
                Emit(Op.Create(Stfld, owner.Bind(error)));
                if (latest != null)
                {
                    // Protect first discards allocators in abandoned calls.
                    // Reinstall live scopes before the catch or finally runs.
                    var normal = Op.Create(Nop);
                    Read(error);
                    Emit(Op.Create(Brfalse, normal));
                    foreach (var field in region.Retained)
                    {
                        Address();
                        Emit(Op.Create(Ldflda, owner.Bind(field)));
                        Emit(Op.Create(Ldloca, latest));
                        Emit(Op.Create(Call, owner.Runtime.restoreScope));
                    }
                    Emit(normal);
                }
                var success = Op.Create(Nop);
                if (finallyOnly)
                {
                    if (TemporaryCheck.IsScopeCleanup(handlers[0]))
                    {
                        // The cleanup ticket is on the mark enclosing Open.
                        // Calling Dispose here would free the exception first.
                        var normal = Op.Create(Nop);
                        Read(error);
                        Emit(Op.Create(Brfalse, normal));
                        Resume(error);
                        Emit(normal);
                    }
                    else if (TemporaryCheck.DisposedArenaScope(handlers[0]) is { } scope)
                    {
                        // Keep the compiler's Dispose on both paths, but copy
                        // an escaping exception before its storage is freed.
                        var normal = Op.Create(Nop);
                        Read(error);
                        Emit(Op.Create(Brfalse, normal));
                        Address();
                        Address();
                        Emit(Op.Create(Ldflda, owner.Bind(owner.slots[scope])));
                        Read(error);
                        Emit(Op.Create(Call, scope.VariableType.FullName == "Arena/ObjectScope"
                            ? owner.Runtime.preserveObjects : owner.Runtime.preserveScope));
                        Emit(Op.Create(Stfld, owner.Bind(error)));
                        Emit(normal);
                    }
                    int start = owner.Index(handlers[0].HandlerStart);
                    int limit = owner.Index(handlers[0].HandlerEnd);
                    if (owner.Runtime.finish is { } finish)
                    {
                        // Dispose can close a service scope owning part of
                        // the pending exception. Keep it visible to cleanup.
                        var cleanup = NewHelper();
                        var code = new Emitter(owner, cleanup.Body, null, start, limit, [.. cleanups, (start, error)]);
                        var ret = Op.Create(Ret);
                        code.Range(start, limit, caught, ret);
                        code.Emit(ret);
                        code.Finish();
                        Address();
                        Emit(Op.Create(Ldftn, owner.Bind(cleanup)));
                        Address();
                        Emit(Op.Create(Conv_U));
                        Read(error);
                        Emit(Op.Create(Call, finish));
                        Emit(Op.Create(Stfld, owner.Bind(error)));
                    }
                    else
                    {
                        var after = Op.Create(Nop);
                        Range(start, limit, caught, after);
                        Emit(after);
                    }
                    Read(error);
                    Emit(Op.Create(Brfalse, success));
                    Resume(error);
                }
                else
                {
                    Read(error);
                    Emit(Op.Create(Brfalse, success));
                    foreach (var h in handlers)
                    {
                        // Enter the handler with the typed value on the
                        // evaluation stack, just as the CLR does.
                        var miss = Op.Create(Pop);
                        Read(error);
                        Emit(Op.Create(Isinst, h.CatchType));
                        Emit(Op.Create(Dup));
                        Emit(Op.Create(Brfalse, miss));
                        Range(owner.Index(h.HandlerStart), owner.Index(h.HandlerEnd), error, done);
                        Emit(miss);
                    }
                    Resume(error);
                }
                Emit(success);
                if (body.exits.Count == 0)
                {
                    // A try ending only in throw has no normal successor.
                    Emit(Op.Create(Ldnull));
                    Emit(Op.Create(Throw));
                }
                else
                {
                    foreach (var (target, number) in body.exits)
                    {
                        var next = Op.Create(Nop);
                        if (number + 1 < body.exits.Count)
                        {
                            Read(body.destination!);
                            Emit(Op.Create(Ldc_I4, number));
                            Emit(Op.Create(Bne_Un, next));
                        }
                        Leave(target);
                        if (number + 1 < body.exits.Count) Emit(next);
                    }
                }
                return owner.Index(handlers[^1].HandlerEnd);
            }
        }
    }
}
