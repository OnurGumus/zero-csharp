// AddScoped<IOrders, Orders>() without reflection. Each call that registers
// by type is replaced with a method written here, which passes the type's
// public constructors to the library: their parameter types, and for each a
// delegate that calls it with typed arguments.
//
//   services.AddScoped<IOrders, Orders>()
//     ->  ServiceRegistration.Add<IOrders>(services, Scoped, false, "IOrders",
//             typeof(Orders), "Orders", false, [
//             new ServiceConstructor([IDb, IClock],
//                 a => new Orders(a.Get<IDb>(0), a.Get<IClock>(1)))])
//
// The library finds what a constructor needs at run time, so registrations
// in branches, loops and helper methods work as in .NET. Zero mode's Type has
// no name, so other generic calls (GetRequiredService<T>) are given T's here.
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

namespace ZeroBitcode;

sealed partial class Reflection
{
    const string InjectionAssembly = "ZeroCSharp.DependencyInjection";
    const string InjectionSpace = "Microsoft.Extensions.DependencyInjection.";
    readonly Dictionary<string, MethodDefinition> registrations = new();
    ModuleDefinition injection = null!;

    static ToolFailure InjectionError(string message) => new("inject", "error ZERO041: " + message);

    void RewriteInjection(ModuleDefinition library)
    {
        injection = library;
        var openItems = new List<(MethodDefinition, Mono.Cecil.Cil.Instruction, TypeReference[])>();
        foreach (var method in module.GetTypes().ToArray().SelectMany(t => t.Methods).Where(m => m.HasBody).ToArray())
        foreach (var instruction in method.Body.Instructions)
        {
            if (instruction.Operand is MethodReference helper && helper.DeclaringType.Scope.Name != InjectionAssembly &&
                HelperItems(helper) is { Length: > 0 } wanted) openItems.Add((method, instruction, wanted));
            if (instruction.Operand is not GenericInstanceMethod call ||
                call.DeclaringType.Scope.Name != InjectionAssembly) continue;
            string owner = call.DeclaringType.FullName[InjectionSpace.Length..];
            if (owner is not ("ServiceCollectionServiceExtensions" or "ServiceProviderServiceExtensions" or
                              "Extensions.ServiceCollectionDescriptorExtensions")) continue;
            bool registers = call.Parameters.Count == 1 && call.Name.Contains("Add", StringComparison.Ordinal);
            // Nothing can prepare that list: a span can't be a service.
            if (call.Name is "GetService" or "GetRequiredService" && ListItem(call.GenericArguments[0]) is GenericParameter span && AllowsSpans(span))
                throw InjectionError($"{method.FullName}: a list of services can't be of {span.Name}, which 'allows ref struct'. Remove that constraint");
            // GetService never names the type, but IEnumerable<T> needs T.
            if (!registers && call.Name == "GetService" && ItemsOf(call.GenericArguments[0]) == null) continue;
            bool open = call.GenericArguments.Any(a => a.ContainsGenericParameter);
            if (instruction.OpCode != OpCodes.Call || open)
            {
                if (!registers)
                {
                    // Only an error message is less exact, but IEnumerable<T> needs T.
                    if (ItemsOf(call.GenericArguments[0]) is { } item) openItems.Add((method, instruction, [item]));
                    continue;
                }
                throw InjectionError($"{method.FullName}: call {call.Name} directly, with types known at build time");
            }
            string key = owner + call.Name + call.Parameters.Count +
                string.Join(";", call.GenericArguments.Select(Key)) +
                (registers ? "" : ":" + string.Join(";", call.Parameters.Select(p => p.ParameterType.FullName)));
            if (!registrations.TryGetValue(key, out var replacement))
                registrations.Add(key, replacement = registers ? Registration(call) : Naming(call));
            instruction.Operand = replacement;
        }
        foreach (var (method, instruction, items) in openItems) NameItems(method, instruction, items);
        WriteKnownServices();
        var factories = FactoryCode();
        foreach (var method in module.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody))
            CheckDelegates(method, factories.Contains(method));
    }

    // zero-bitcode boxed-scopes: CreateScope returns a struct. As an
    // IServiceScope, an IDisposable or an object it is copied to a new
    // object, which nothing frees. (So is the scope of a delegate,
    // scope.Dispose, but no other type avoids that.)
    public static void WarnOfBoxes(string file)
    {
        using var program = ModuleDefinition.ReadModule(file);
        try { program.ReadSymbols(); }
        catch (SymbolsNotMatchingException) { }
        catch (SymbolsNotFoundException) { }
        foreach (var method in program.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody))
        foreach (var instruction in method.Body.Instructions)
        {
            if (instruction.OpCode != OpCodes.Box ||
                instruction.Operand is not TypeReference { FullName: InjectionSpace + "ServiceScope" } boxed ||
                boxed.Scope.Name != InjectionAssembly) continue;
            var next = instruction.Next?.OpCode == OpCodes.Dup ? instruction.Next.Next : instruction.Next;
            if (next?.OpCode.Code is Code.Ldftn or Code.Ldvirtftn) continue;
            var point = method.DebugInformation.SequencePoints.LastOrDefault(p => !p.IsHidden && p.Offset <= instruction.Offset);
            string where = point == null ? file : $"{point.Document.Url}({point.StartLine},{point.StartColumn})";
            Console.WriteLine($"{where}: warning ZERO040: this keeps a scope as an IServiceScope, an IDisposable or an object, " +
                "which leaves a small object in memory each time. Declare it with var, or as ServiceScope.");
        }
    }

    // The factories, and the lambdas and local functions inside them, at any
    // depth: the compiler's names for those have a '<', which C#'s can't.
    HashSet<MethodDefinition> FactoryCode()
    {
        var found = module.GetTypes().SelectMany(t => t.Methods).Where(IsFactory).ToHashSet();
        var next = new Queue<MethodDefinition>(found);
        while (next.TryDequeue(out var method))
            foreach (var instruction in method.Body.Instructions)
                if (instruction.Operand is MethodReference inner && inner.Name.Contains('<') &&
                    inner.DeclaringType.GetElementType().Scope is ModuleDefinition &&
                    inner.Resolve() is { HasBody: true } code && found.Add(code)) next.Enqueue(code);
        return found;
    }

    static bool IsFactory(MethodDefinition method) => method.HasBody &&
        method.Parameters.Count == 1 && method.Parameters[0].ParameterType.FullName == "System.IServiceProvider";

    static Mono.Cecil.Cil.Instruction[] DelegateStores(MethodDefinition method) =>
        method.Body.Instructions.Where(i => i.OpCode.Code == Code.Stfld && i.Operand is FieldReference field &&
            field.Name.StartsWith("<>9__", StringComparison.Ordinal)).ToArray();

    // services.AddScoped<Db>(_ => new Db(() => path)): the compiler makes the
    // inner lambda's delegate once, and keeps it in the object that holds
    // path. But it is in the memory of the scope that first ran the factory,
    // which goes with that scope. So it is kept only if that is safe:
    //     if (ServiceContract.KeepsFactoryDelegate(closure)) closure.<>9__N = made;
    // which is on the heap, where nothing would free one made each time round
    // a loop. A factory can run any other code, too, through a delegate or an
    // interface: that gets the same with KeepsDelegate.
    void CheckDelegates(MethodDefinition method, bool factory)
    {
        var stores = DelegateStores(method);
        if (stores.Length == 0) return;
        var body = method.Body;
        body.SimplifyMacros(); // short jumps may get too far
        body.InitLocals = true;
        var il = body.GetILProcessor();
        foreach (var store in stores)
        {
            // One each: a Temporary scope's may not be used after it.
            var made = new VariableDefinition(module.TypeSystem.Object);
            body.Variables.Add(made);
            var after = il.Create(OpCodes.Nop);
            var keep = il.Create(OpCodes.Ldloc, made);
            foreach (var instruction in (Mono.Cecil.Cil.Instruction[])[
                il.Create(OpCodes.Stloc, made), il.Create(OpCodes.Dup),
                il.Create(OpCodes.Call, InjectionMethod("ServiceContract", factory ? "KeepsFactoryDelegate" : "KeepsDelegate")),
                il.Create(OpCodes.Brtrue, keep), il.Create(OpCodes.Pop), il.Create(OpCodes.Br, after), keep])
                il.InsertBefore(store, instruction);
            il.InsertAfter(store, after);
        }
        body.OptimizeMacros();
    }

    // A helper of the program's or a library's, such as Resolve<T>(provider),
    // may ask for its T: the X of each that is an IEnumerable<X> here.
    TypeReference[] HelperItems(MethodReference helper)
    {
        var arguments = (helper as GenericInstanceMethod)?.GenericArguments.AsEnumerable() ?? [];
        if (helper.DeclaringType is GenericInstanceType type) arguments = arguments.Concat(type.GenericArguments);
        var items = arguments.Select(ItemsOf).OfType<TypeReference>().ToArray();
        if (items.Length == 0) return items;
        // Making a delegate runs nothing, and belongs to the ldftn before it.
        if (helper.Name == ".ctor" && helper.DeclaringType.Resolve()?.BaseType?.FullName == "System.MulticastDelegate")
            return [];
        var scope = helper.DeclaringType.GetElementType().Scope;
        if (scope is ModuleDefinition) return items;
        return module.AssemblyResolver.Resolve((AssemblyNameReference)scope).MainModule
            .AssemblyReferences.Any(a => a.Name is InjectionAssembly) ? items : [];
    }

    // In a generic method, or before a helper: NamedItems<T> before the
    // call, in the call's own instruction, which a jump may lead to.
    void NameItems(MethodDefinition method, Mono.Cecil.Cil.Instruction call, TypeReference[] items)
    {
        // A prefix belongs to the call right after it, and so does the dup
        // before ldvirtftn: go before those.
        var at = call;
        while (at.Previous is { } before && (before.OpCode is { OpCodeType: OpCodeType.Prefix, Code: not Code.Tail } ||
                                             before.OpCode.Code == Code.Dup && at.OpCode.Code == Code.Ldvirtftn))
            at = before;
        call = at;
        var body = method.Body;
        body.SimplifyMacros(); // short jumps may get too far
        if (call.Previous?.OpCode.Code == Code.Tail) call.Previous.OpCode = OpCodes.Nop;
        var il = body.GetILProcessor();
        var same = il.Create(OpCodes.Nop);
        same.OpCode = call.OpCode;
        same.Operand = call.Operand;
        il.InsertAfter(call, same);
        for (int i = items.Length - 1; i >= 0; i--)
        {
            il.InsertAfter(call, il.Create(OpCodes.Call, Generic(InjectionMethod("ServiceContract", "NamedItems"), items[i])));
            if (i > 0) il.InsertAfter(call, il.Create(OpCodes.Ldnull));
        }
        call.OpCode = OpCodes.Ldnull;
        call.Operand = null;
        body.OptimizeMacros();
    }

    TypeDefinition InjectionType(string name) => injection.GetType(InjectionSpace + name);

    MethodReference InjectionMethod(string type, string name) =>
        module.ImportReference(InjectionType(type).Methods.Single(m => m.Name == name && !m.IsStatic == (name is ".ctor" or "Get" or "GetOr")));

    MethodReference Generic(MethodReference method, TypeReference argument)
    {
        var closed = new GenericInstanceMethod(method);
        closed.GenericArguments.Add(module.ImportReference(argument));
        return closed;
    }

    // Type.ToString() on .NET.
    static string DotnetName(TypeReference type) => type switch
    {
        GenericInstanceType g => DotnetName(g.ElementType) + "[" + string.Join(",", g.GenericArguments.Select(DotnetName)) + "]",
        ArrayType a => DotnetName(a.ElementType) + "[" + new string(',', a.Rank - 1) + "]",
        _ => type.FullName.Replace('/', '+')
    };

    // where T : allows ref struct
    static bool AllowsSpans(GenericParameter parameter) => ((int)parameter.Attributes & 0x20) != 0;

    // T of an IEnumerable<T>.
    static TypeReference? ListItem(TypeReference type) =>
        type is GenericInstanceType { ElementType.FullName: "System.Collections.Generic.IEnumerable`1" } items
            ? items.GenericArguments[0] : null;

    // The same, unless T is a span or may be one: that isn't a list of services.
    static TypeReference? ItemsOf(TypeReference type) => ListItem(type) is { } item &&
        (item is GenericParameter parameter ? !AllowsSpans(parameter) : Supported(item)) ? item : null;

    // Names the service, then makes the same call.
    MethodDefinition Naming(GenericInstanceMethod call)
    {
        var target = call.Resolve();
        var arguments = call.GenericArguments.ToArray();
        TypeReference Closed(TypeReference type) => type switch
        {
            GenericParameter p => arguments[p.Position],
            GenericInstanceType g => CloseAll(g),
            _ => type
        };
        TypeReference CloseAll(GenericInstanceType generic)
        {
            var result = new GenericInstanceType(module.ImportReference(generic.ElementType));
            foreach (var argument in generic.GenericArguments)
                result.GenericArguments.Add(module.ImportReference(Closed(argument)));
            return result;
        }
        var method = NewFactory("Named" + registrations.Count, module.ImportReference(Closed(target.ReturnType)));
        foreach (var parameter in target.Parameters)
            method.Parameters.Add(new ParameterDefinition(module.ImportReference(Closed(parameter.ParameterType))));
        var il = method.Body.GetILProcessor();
        il.Emit(OpCodes.Ldstr, DotnetName(arguments[0]));
        il.Emit(OpCodes.Call, Generic(InjectionMethod("ServiceContract", "Named"), arguments[0]));
        if (ItemsOf(arguments[0]) is { } element)
        {
            il.Emit(OpCodes.Ldstr, DotnetName(element));
            il.Emit(OpCodes.Call, Generic(InjectionMethod("ServiceContract", "NamedItems"), element));
        }
        foreach (var parameter in method.Parameters) il.Emit(OpCodes.Ldarg, parameter);
        il.Emit(OpCodes.Call, call);
        il.Emit(OpCodes.Ret);
        return method;
    }

    // Close refuses what it can't fill in, such as a ref T.
    static bool IsService(TypeReference parameter, TypeReference owner) =>
        Supported(parameter) && Closes(parameter) && Supported(Close(parameter, owner));

    static bool Closes(TypeReference type) => type switch
    {
        GenericParameter => true,
        GenericInstanceType generic => generic.GenericArguments.All(Closes),
        ArrayType array => Closes(array.ElementType),
        _ => !type.ContainsGenericParameter
    };

    static bool Disposes(TypeReference type) =>
        Interfaces(type).Any(i => i.FullName is "System.IDisposable" or "System.IAsyncDisposable");

    // The public ones, most parameters first. None that can be used is an
    // error only if the container is sure to need one.
    static MethodDefinition[] Constructors(TypeReference type, bool needed = true)
    {
        var all = type.Resolve().Methods.Where(m => m.IsConstructor && m.IsPublic && !m.IsStatic).ToArray();
        // One with a span or a ref can't be used, but another may do.
        var constructors = all.Where(m => m.Parameters.All(p => IsService(p.ParameterType, type)))
            .OrderByDescending(m => m.Parameters.Count).ToArray();
        if (needed && constructors.Length == 0 && all.Length > 0)
            throw InjectionError($"{DotnetName(type)}: a constructor parameter of type " +
                $"{all[0].Parameters.First(p => !IsService(p.ParameterType, type)).ParameterType} can't be a service");
        return constructors;
    }

    MethodDefinition Registration(GenericInstanceMethod call)
    {
        var service = call.GenericArguments[0];
        var type = call.GenericArguments[^1];
        var definition = type.Resolve() ?? throw InjectionError($"cannot resolve {type}");
        if (definition.IsAbstract || definition.IsInterface)
            throw InjectionError($"Cannot instantiate implementation type '{DotnetName(type)}' for service type '{DotnetName(service)}'.");
        int lifetime = call.Name.EndsWith("Singleton", StringComparison.Ordinal) ? 0
            : call.Name.EndsWith("Scoped", StringComparison.Ordinal) ? 1 : 2;
        bool returns = call.ReturnType.MetadataType != MetadataType.Void;
        bool disposes = Disposes(type);
        var constructors = Constructors(type);
        var create = NewFactory("Register" + registrations.Count, returns
            ? module.ImportReference(call.Resolve().ReturnType) : SystemType("Void"));
        create.Parameters.Add(new ParameterDefinition(module.ImportReference(call.Resolve().Parameters[0].ParameterType)));

        var il = create.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldc_I4, lifetime);
        il.Emit(call.Name.StartsWith("Try", StringComparison.Ordinal) ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Ldstr, DotnetName(service));
        EmitType(il, type);
        il.Emit(OpCodes.Ldstr, DotnetName(type));
        il.Emit(disposes ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
        EmitConstructors(il, constructors, type);
        il.Emit(OpCodes.Call, Generic(InjectionMethod("ServiceRegistration", "Add"), service));
        if (!returns) il.Emit(OpCodes.Pop);
        il.Emit(OpCodes.Ret);
        return create;
    }

    // new ServiceConstructor[] { ... }
    void EmitConstructors(ILProcessor il, MethodDefinition[] constructors, TypeReference type)
    {
        var constructor = InjectionMethod("ServiceConstructor", ".ctor");
        il.Emit(OpCodes.Ldc_I4, constructors.Length);
        il.Emit(OpCodes.Newarr, constructor.DeclaringType);
        for (int i = 0; i < constructors.Length; i++)
        {
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Ldc_I4, i);
            EmitParameters(il, constructors[i], type);
            EmitCreate(il, constructor.Parameters[1].ParameterType, constructors[i], type, i);
            il.Emit(OpCodes.Newobj, constructor);
            il.Emit(OpCodes.Stelem_Ref);
        }
    }

    // A parameter's default as IL can load it. decimal's is an attribute.
    static bool HasDefault(ParameterDefinition parameter) => parameter.HasDefault && parameter.HasConstant;

    void EmitParameters(ILProcessor il, MethodDefinition constructor, TypeReference owner)
    {
        var create = InjectionMethod("ServiceParameter", ".ctor");
        il.Emit(OpCodes.Ldc_I4, constructor.Parameters.Count);
        il.Emit(OpCodes.Newarr, create.DeclaringType);
        for (int i = 0; i < constructor.Parameters.Count; i++)
        {
            var parameter = constructor.Parameters[i];
            var type = Close(parameter.ParameterType, owner);
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Ldc_I4, i);
            EmitType(il, type);
            il.Emit(OpCodes.Ldstr, DotnetName(type));
            il.Emit(HasDefault(parameter) ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
            if (ItemsOf(type) is { } element)
                il.Emit(OpCodes.Call, Generic(InjectionMethod("ServiceContract", "Of"), element));
            else il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Newobj, create);
            il.Emit(OpCodes.Stelem_Ref);
        }
    }

    void EmitCreate(ILProcessor factory, TypeReference callback, MethodDefinition constructor, TypeReference owner, int index)
    {
        var arguments = module.ImportReference(InjectionType("ServiceArguments"));
        var action = new MethodDefinition("Create" + index, MethodAttributes.Private | MethodAttributes.Static, SystemType("Object"));
        action.Parameters.Add(new ParameterDefinition(arguments));
        action.Body.InitLocals = true;
        factory.Body.Method.DeclaringType.Methods.Add(action);
        var il = action.Body.GetILProcessor();
        for (int i = 0; i < constructor.Parameters.Count; i++)
        {
            var parameter = constructor.Parameters[i];
            var type = Close(parameter.ParameterType, owner);
            il.Emit(OpCodes.Ldarga, action.Parameters[0]);
            il.Emit(OpCodes.Ldc_I4, i);
            if (HasDefault(parameter)) EmitDefault(il, parameter.Constant, type);
            il.Emit(OpCodes.Call, Generic(InjectionMethod("ServiceArguments", HasDefault(parameter) ? "GetOr" : "Get"), type));
        }
        il.Emit(OpCodes.Newobj, Bind(module, constructor, owner));
        if (owner.Resolve().IsValueType) il.Emit(OpCodes.Box, module.ImportReference(owner));
        il.Emit(OpCodes.Ret);

        var make = new MethodReference(".ctor", SystemType("Void"), callback) { HasThis = true };
        make.Parameters.Add(new ParameterDefinition(SystemType("Object")));
        make.Parameters.Add(new ParameterDefinition(SystemType("IntPtr")));
        factory.Emit(OpCodes.Ldnull);
        factory.Emit(OpCodes.Ldftn, action);
        factory.Emit(OpCodes.Newobj, make);
    }

    void EmitDefault(ILProcessor il, object? value, TypeReference type)
    {
        switch (value)
        {
            case null when type.IsValueType:
                var local = new VariableDefinition(module.ImportReference(type));
                il.Body.Variables.Add(local);
                il.Emit(OpCodes.Ldloc, local); // InitLocals: default(T)
                break;
            case null: il.Emit(OpCodes.Ldnull); break;
            case string text: il.Emit(OpCodes.Ldstr, text); break;
            case float f: il.Emit(OpCodes.Ldc_R4, f); break;
            case double d: il.Emit(OpCodes.Ldc_R8, d); break;
            case long l: il.Emit(OpCodes.Ldc_I8, l); break;
            case ulong u: il.Emit(OpCodes.Ldc_I8, unchecked((long)u)); break;
            case bool b: il.Emit(OpCodes.Ldc_I4, b ? 1 : 0); break;
            case char c: il.Emit(OpCodes.Ldc_I4, c); break;
            case uint n: il.Emit(OpCodes.Ldc_I4, unchecked((int)n)); break;
            default: il.Emit(OpCodes.Ldc_I4, Convert.ToInt32(value)); break;
        }
        // int? n = 5: the constant is an int.
        if (value != null && NullableElement(type) != null)
            il.Emit(OpCodes.Newobj, Bind(module, core.GetType("System.Nullable`1").Methods.Single(m => m.IsConstructor), type));
        // [Optional, DefaultParameterValue(42)] object n: here, too.
        else if (value is not (null or string) && !type.IsValueType)
            il.Emit(OpCodes.Box, SystemType(value.GetType().Name));
    }
}
