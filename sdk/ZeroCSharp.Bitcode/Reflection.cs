// Rewrite direct Reflect calls in a private copy of the executable. No
// registration runs at startup. A generic request roots just one factory.
// Only a query by System.Type needs a dispatch over the preserved types.
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ZeroBitcode;

sealed partial class Reflection(ModuleDefinition module, ModuleDefinition api, ModuleDefinition core)
{
    static ToolFailure Error(string message) => new("reflect", "error ZERO034: " + message);

    internal static bool IsInjectionLibrary(string path) =>
        Path.GetFileName(path) == InjectionAssembly + ".dll";

    // The assemblies the compiler gets. The resolver may find another next to one of them.
    static HashSet<string> s_given = [];

    public static void Build(string[] args)
    {
        ToolFailure RewriteError(string message) => args.Contains("--exceptions")
            ? ExceptionRegions.Error(message) : Error(message);

        if (args.Length < 3)
            throw RewriteError("expected INPUT OUTPUT API [--entry] [--full] [--fsharp] [--exceptions] [--no-reflection] [@REFERENCES]");
        string input = args[0], output = args[1];
        if (Path.GetFullPath(input) == Path.GetFullPath(output))
            throw RewriteError("the output must be separate from the compiler's assembly");
        string dir = Path.GetDirectoryName(Path.GetFullPath(output))!;
        Directory.CreateDirectory(dir);
        using var resolver = new DefaultAssemblyResolver();
        string refs = Path.GetDirectoryName(Path.GetFullPath(args[2]))!;
        resolver.AddSearchDirectory(refs);
        resolver.AddSearchDirectory(Path.Combine(refs, "fsharp"));
        s_given = Directory.GetFiles(refs, "*.dll", SearchOption.AllDirectories).Select(Path.GetFileNameWithoutExtension).ToHashSet()!;
        foreach (string option in args.Skip(3))
        {
            if (option is "--entry" or "--full" or "--fsharp" or "--exceptions" or "--no-reflection" or "--checked-loops") continue;
            if (!File.Exists(option)) throw RewriteError($"missing assembly {option}");
            resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(option))!);
            s_given.Add(Path.GetFileNameWithoutExtension(option));
        }

        var options = new ReaderParameters { AssemblyResolver = resolver };
        using var program = CompilerCaches.ReadWithSymbols(input, resolver);
        using var contract = ModuleDefinition.ReadModule(args[2], options);
        using var system = ModuleDefinition.ReadModule(Path.Combine(refs, "System.Private.CoreLib.dll"), options);
        string? binder = args.Skip(3).FirstOrDefault(IsSettingsLibrary);
        using var settings = binder == null ? null : ModuleDefinition.ReadModule(binder, options);
        // After the container's part, if there is one.
        bool BindSettings(Reflection rewriter)
        {
            try { return settings != null && rewriter.RewriteSettings(settings); }
            catch (AssemblyResolutionException e) { throw RewriteError($"cannot rewrite {input}: {e.Message}"); }
        }
        bool binds = args.Contains("--no-reflection") && BindSettings(new Reflection(program, contract, system));
        // Without either option, only the settings package asked for this.
        if ((args.Contains("--exceptions") || args.Contains("--no-reflection")) && !args.Contains("--fsharp"))
        {
            // Keep unmodified C# IL byte-for-byte, including the embedded
            // PDB used for WebAssembly source locations. Desktop builds
            // can compile the original sources and keep native exports.
            bool direct = args.Contains("--no-reflection") && !binds &&
                !(args.Contains("--exceptions") && ExceptionRegions.NeedsRewrite(program));
            if (args.Contains("--entry"))
            {
                Files.WriteText(Path.Combine(dir, "entry-mode.txt"), direct ? "source" : "wrapper");
                if (direct)
                    Files.WriteText(Path.Combine(dir, "Entry.cs"), "// Compiled directly from source.");
            }
            if (direct)
            {
                CompilerCaches.CopyWithSymbols(input, output);
                return;
            }
        }
        else if (args.Contains("--fsharp") && args.Contains("--no-reflection") && !args.Contains("--exceptions") && !binds)
        {
            // Nothing to do, so a signed one is fine too.
            CompilerCaches.CopyWithSymbols(input, output);
            return;
        }
        if (program.Assembly.Name.HasPublicKey)
            throw RewriteError("signed programs are not supported");
        if (args.Contains("--entry") && (program.EntryPoint == null || GuardedLoops.HasNamedExports(program) ||
                                        !GuardedLoops.WriteEntry(program, dir)))
            throw RewriteError(args.Contains("--exceptions")
                ? "expected a C# program with a standard entry point and no native exports"
                : "ZeroReflection, ZeroCSharp.DependencyInjection and settings bound to a class need a C# program with a standard entry point " +
                  "and no native exports ([UnmanagedCallersOnly(EntryPoint = ...)])");

        string? library = args.Skip(3).FirstOrDefault(IsInjectionLibrary);
        try
        {
            using var services = library == null ? null : ModuleDefinition.ReadModule(library, options);
            if (!args.Contains("--no-reflection"))
            {
                var rewriter = new Reflection(program, contract, system);
                if (services != null) rewriter.RewriteInjection(services);
                BindSettings(rewriter);
                rewriter.Rewrite(args.Contains("--full"));
            }
            if (args.Contains("--exceptions"))
                ExceptionRegions.Rewrite(program, system, args.Contains("--fsharp"), services);
            if (args.Contains("--fsharp") && !args.Contains("--checked-loops"))
                FSharpInvocations.Add(program, Path.Combine(refs, "System.Private.CoreLib.dll"));
            CompilerCaches.WriteWithSymbols(program, output);
        }
        catch (AssemblyResolutionException e)
        {
            throw RewriteError($"cannot rewrite {input}: {e.Message}");
        }
    }

    enum Query { TypeInfo, Properties, Methods, Constructors, UnionCases }
    readonly Dictionary<(Query, string), MethodDefinition> factories = new();
    readonly Dictionary<string, TypeReference> known = new();

    // Cecil uses a module for a definition and an assembly reference
    // for the same type at a call site in another assembly.
    internal static string Key(TypeReference t)
    {
        if (t is GenericParameter parameter) return "!" + parameter.Position;
        if (t is GenericInstanceType g)
            return Key(g.ElementType) + "<" + string.Join(",", g.GenericArguments.Select(Key)) + ">";
        if (t is ArrayType array)
            return Key(array.ElementType) + array.FullName[array.ElementType.FullName.Length..];
        string scope = t.Scope switch
        {
            ModuleDefinition m => m.Assembly.Name.FullName,
            AssemblyNameReference a => a.FullName,
            _ => t.Scope.Name
        };
        return scope + ":" + t.FullName;
    }

    void Preserve(TypeReference type)
    {
        if (type.ContainsGenericParameter || type is TypeSpecification and not GenericInstanceType ||
            type.Resolve().IsValueType || (type is not GenericInstanceType && type.Resolve().HasGenericParameters))
            throw Error($"{type}: a closed class or interface is required");
        known.TryAdd(Key(type), type);
    }

    internal void Rewrite(bool full)
    {
        var types = module.GetTypes().ToArray();
        foreach (var attr in module.Assembly.CustomAttributes)
            if (attr.AttributeType.FullName == "Zero.Reflection.ReflectAttribute" &&
                attr.AttributeType.Scope.Name == api.Assembly.Name.Name)
                Preserve((TypeReference)attr.ConstructorArguments[0].Value);
        if (full)
            foreach (var type in types)
                if (!type.IsValueType && !type.HasGenericParameters && !type.Name.StartsWith('<') &&
                    type.BaseType?.FullName != "System.MulticastDelegate" &&
                    !type.CustomAttributes.Any(a => a.AttributeType.FullName ==
                        "System.Runtime.CompilerServices.CompilerGeneratedAttribute"))
                    Preserve(type);

        var dynamicCalls = new List<(Mono.Cecil.Cil.Instruction Site, Query Kind)>();
        foreach (var method in types.SelectMany(t => t.Methods).Where(m => m.HasBody))
        foreach (var instruction in method.Body.Instructions)
        {
            // A closed application class instantiated in IL also has a
            // concrete runtime identity even when no generic query names it.
            if (full && instruction.OpCode == OpCodes.Newobj &&
                instruction.Operand is MethodReference { DeclaringType: GenericInstanceType instance } &&
                instance.ElementType is TypeDefinition local && !instance.ContainsGenericParameter &&
                !local.IsValueType && !local.Name.StartsWith('<') &&
                local.BaseType?.FullName != "System.MulticastDelegate")
                Preserve(instance);
            if (instruction.Operand is not MethodReference call ||
                call.DeclaringType.FullName != "Zero.Reflection.Reflect" ||
                call.DeclaringType.Scope.Name != api.Assembly.Name.Name ||
                !call.Name.StartsWith("Get", StringComparison.Ordinal) ||
                !Enum.TryParse<Query>(call.Name[3..], out var kind)) continue;
            if (instruction.OpCode != OpCodes.Call || call.ContainsGenericParameter)
                throw Error($"{method.FullName}: use a direct call to {call.Name} with a closed type");
            if (call is GenericInstanceMethod generic)
            {
                var target = generic.GenericArguments.Single();
                Preserve(target);
                instruction.Operand = Factory(kind, target);
            }
            else
            {
                // Both C# typeof and F# typeof emit this pair. Keep it
                // intact, since another branch can share the call.
                if (instruction.Previous is { Operand: MethodReference { Name: "GetTypeFromHandle",
                        DeclaringType.FullName: "System.Type" },
                        Previous: { Operand: TypeReference token } } &&
                    instruction.Previous.Previous.OpCode == OpCodes.Ldtoken)
                    Preserve(token);
                dynamicCalls.Add((instruction, kind));
            }
        }

        foreach (var calls in dynamicCalls.GroupBy(c => c.Kind))
        {
            if (known.Count == 0)
                throw Error($"Get{calls.Key}(Type) needs a closed query, ReflectAttribute or ZeroReflection=Full");
            var dispatch = Dispatch(calls.Key);
            foreach (var call in calls) call.Site.Operand = dispatch;
        }
    }

    // A reference to Box<int>.Get still has !0 in its IL signature.
    // Substitute actual arguments only for conversion and type metadata.
    internal static TypeReference Close(TypeReference type, TypeReference owner)
    {
        if (owner is not GenericInstanceType closed) return type;
        if (type is GenericParameter p) return closed.GenericArguments[p.Position];
        if (type is GenericInstanceType generic)
        {
            var result = new GenericInstanceType(generic.ElementType);
            foreach (var arg in generic.GenericArguments)
                result.GenericArguments.Add(Close(arg, owner));
            return result;
        }
        if (type is ArrayType array)
            return ArrayOf(Close(array.ElementType, owner), array);
        if (type.ContainsGenericParameter)
            throw Error($"unsupported signature {type} on {owner}");
        return type;
    }

    // As many dimensions as the other.
    static ArrayType ArrayOf(TypeReference element, ArrayType other)
    {
        var array = new ArrayType(element);
        if (other.IsVector) return array;
        array.Dimensions.Clear();
        foreach (var dimension in other.Dimensions) array.Dimensions.Add(dimension);
        return array;
    }

    // Also when the assembly is there, but no longer has the type.
    static TypeDefinition Definition(TypeReference type) => type.Resolve() ??
        throw new AssemblyResolutionException(type.Scope as AssemblyNameReference ?? new AssemblyNameReference(type.Scope?.Name ?? "?", new Version()));

    static IEnumerable<TypeReference> Interfaces(TypeReference target)
    {
        var seen = new HashSet<string>();
        IEnumerable<TypeReference> Walk(TypeReference owner)
        {
            var definition = Definition(owner);
            if (definition.BaseType != null && definition.BaseType.FullName != "System.Object")
                foreach (var inherited in Walk(Close(definition.BaseType, owner)))
                    yield return inherited;
            foreach (var entry in definition.Interfaces)
            {
                var contract = Close(entry.InterfaceType, owner);
                if (!seen.Add(Key(contract))) continue;
                yield return contract;
                foreach (var inherited in Walk(contract)) yield return inherited;
            }
        }
        return Walk(target);
    }

    static bool Supported(TypeReference type)
    {
        if (type is ByReferenceType or PointerType or FunctionPointerType or IModifierType ||
            type.MetadataType == MetadataType.TypedByReference) return false;
        if (!type.IsValueType || type.IsPrimitive) return true;
        return !Definition(type).CustomAttributes.Any(a =>
            a.AttributeType.FullName == "System.Runtime.CompilerServices.IsByRefLikeAttribute");
    }

    // An init accessor returns void with a mark on it.
    static TypeReference Plain(TypeReference type) => type is IModifierType marked ? marked.ElementType : type;

    // Identify the overridden declaration in the open hierarchy. Closing
    // B<T> over int first would make A<T>.M(T) and A<T>.M(int) identical.
    static MethodDefinition? BaseSlot(MethodDefinition method)
    {
        foreach (var entry in method.Overrides)
            if (!entry.DeclaringType.Resolve().IsInterface) return entry.Resolve();
        if (method.IsNewSlot) return null;

        var signature = method.Parameters.Select(p => Key(p.ParameterType)).ToArray();
        var owner = method.DeclaringType.BaseType;
        while (owner != null && owner.FullName != "System.Object")
        {
            var definition = owner.Resolve();
            foreach (var candidate in definition.Methods)
            {
                if (!candidate.IsVirtual || candidate.HasGenericParameters || candidate.Name != method.Name ||
                    candidate.Parameters.Count != signature.Length ||
                    candidate.Parameters.Any(p => !Supported(p.ParameterType)) ||
                    !Supported(Plain(candidate.ReturnType))) continue;
                if (Key(Close(Plain(candidate.ReturnType), owner)) == Key(Plain(method.ReturnType)) &&
                    candidate.Parameters.Select(p => Key(Close(p.ParameterType, owner))).SequenceEqual(signature))
                    return candidate;
            }
            owner = definition.BaseType == null ? null : Close(definition.BaseType, owner);
        }
        return null;
    }

    sealed record Member(string Name, TypeReference Owner, MethodDefinition Method,
                         TypeReference Result, TypeReference[] Parameters,
                         MethodDefinition? Setter = null, int Tag = -1);

    IEnumerable<Member> Members(Query kind, TypeReference target)
    {
        var properties = new HashSet<(string, string)>();
        var overrides = new HashSet<MethodDefinition>();
        for (TypeReference? owner = target; owner != null;)
        {
            if (kind == Query.Methods && owner.FullName == "System.Object") yield break;
            var def = owner.Resolve() ?? throw Error($"cannot resolve {owner}");
            if (def.Module != module && !def.IsPublic && !def.IsNestedPublic)
                throw Error($"{owner}: external types must be public");
            if (kind == Query.Properties)
            {
                foreach (var property in def.Properties)
                {
                    var getter = property.GetMethod;
                    var setter = property.SetMethod;
                    // An instance declaration hides the same signature even
                    // when only the setter is public. Private declarations
                    // further up the hierarchy are not inherited.
                    if (property.HasParameters || (getter ?? setter)?.IsStatic != false ||
                        (owner != target && getter?.IsPrivate != false && setter?.IsPrivate != false))
                        continue;
                    var result = Close(property.PropertyType, owner);
                    if (!properties.Add((property.Name, Key(result)))) continue;
                    if (getter == null ||
                        !PropertyRules.Readable((ushort)getter.Attributes, getter.Parameters.Count)) continue;
                    if (!Supported(result))
                        throw Error($"{owner}.{property.Name}: cannot return {result} as object");
                    if (setter != null && !PropertyRules.Writable((ushort)setter.Attributes,
                        setter.Parameters.Count, setter.ReturnType is RequiredModifierType))
                        setter = null;
                    yield return new Member(property.Name, owner, getter, result, [], setter);
                }
            }
            else
            {
                foreach (var method in def.Methods)
                {
                    string name = method.Name;
                    int tag = -1;
                    if (kind == Query.Constructors)
                    {
                        if (def.IsAbstract || !method.IsConstructor || !method.IsPublic || method.IsStatic) continue;
                    }
                    else if (kind == Query.UnionCases)
                    {
                        if (!method.IsPublic || !method.IsStatic) continue;
                        var mapping = method.CustomAttributes.FirstOrDefault(a =>
                            a.AttributeType.FullName == "Microsoft.FSharp.Core.CompilationMappingAttribute");
                        if (mapping == null || mapping.ConstructorArguments.Count != 2 ||
                            (int)mapping.ConstructorArguments[0].Value != 8) continue;
                        tag = (int)mapping.ConstructorArguments[1].Value;
                        name = name[(name.StartsWith("get_", StringComparison.Ordinal) ? 4 : 3)..];
                    }
                    else if (!PropertyRules.Callable((ushort)method.Attributes, owner != target,
                                                     method.HasGenericParameters)) continue;
                    if (method.CallingConvention == MethodCallingConvention.VarArg ||
                        method.CustomAttributes.Any(a => a.AttributeType.FullName ==
                            "System.Runtime.InteropServices.UnmanagedCallersOnlyAttribute") ||
                        method.Parameters.Any(p => !Supported(p.ParameterType)) ||
                        !Supported(method.ReturnType)) continue;
                    var parameters = method.Parameters.Select(p => Close(p.ParameterType, owner)).ToArray();
                    var result = Close(method.ReturnType, owner);
                    // A type parameter constrained with "allows ref struct"
                    // can become an unboxable type only after substitution.
                    if (!Supported(result) || parameters.Any(p => !Supported(p))) continue;
                    if (method.IsVirtual)
                    {
                        if (BaseSlot(method) is { } slot) overrides.Add(slot);
                        if (overrides.Contains(method)) continue;
                    }
                    yield return new Member(name, owner, method, result, parameters, Tag: tag);
                }
            }
            if (kind is Query.Constructors or Query.UnionCases) yield break;
            owner = def.BaseType == null ? null : Close(def.BaseType, owner);
        }
    }
}
