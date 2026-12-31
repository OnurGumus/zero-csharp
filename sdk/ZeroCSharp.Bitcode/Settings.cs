// config.Get<Mail>() and services.Configure<Mail>(...) without reflection.
// ZeroCSharp.Configuration has the rules, for which it needs to know what a
// Mail is. This finds the types a program binds, and writes that down:
//
//   class Mail { public int Port { get; set; } }
//     ->  SettingsType.Add<Mail>(new ObjectSettings<Mail>("Mail",
//             a => new Mail(), null, [], [new SettingsProperty<Mail, int>("Port", ...)]))
//         SettingsType.Add<int>(new ScalarSettings<int>("System.Int32"))
//
// A static constructor does it, which runs before the first code that may bind.
//
// SettingsSearch finds the types. A generic method that binds its own T has a
// demand, which each call of it with a type fills in:
//
//   T Load<T>(string name) => config.GetSection(name).Get<T>()
//   Load<Mail>("Mail")        // so a Mail is bound
//
// It works on what the container's part has written (OpenServices.cs), so
// IOptions<Mail> in a constructor is a demand of the options package's class.
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ZeroBitcode;

sealed partial class Reflection
{
    const string SettingsAssembly = "ZeroCSharp.Configuration";
    const string SettingsSpace = "Microsoft.Extensions.Configuration.Binding.";
    const string BinderName = "Microsoft.Extensions.Configuration.ConfigurationBinder";

    internal static bool IsSettingsLibrary(string path) => Path.GetFileName(path) == SettingsAssembly + ".dll";

    ModuleDefinition settings = null!;
    bool hiddenSettings;
    int settingsTables;

    /// <summary>False if the program binds nothing. Then it is as it was.</summary>
    internal bool RewriteSettings(ModuleDefinition library)
    {
        settings = library;
        if (settings.GetType(SettingsSpace + "SettingsType") == null) return false; // SDK 0.28.0's package
        s_given.Add(module.Assembly.Name.Name);
        ModuleDefinition[] modules = [module, .. LibrariesWithSettings()];
        var search = new SettingsSearch(modules);
        if (search.Bound.Count == 0 && search.Made.Count == 0) return false;
        hiddenSettings = modules.SelectMany(m => m.GetMemberReferences()).Any(m => m.Name == "set_BindNonPublicProperties");

        var names = modules.Select(m => m.Assembly.Name.Name).Append(SettingsAssembly).ToHashSet();
        names.Remove(module.Assembly.Name.Name);
        var touched = module.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody && (m == module.EntryPoint ||
            m.CustomAttributes.Any(a => a.AttributeType.FullName == "System.Runtime.InteropServices.UnmanagedCallersOnlyAttribute") ||
            m.Body.Instructions.Any(i => i.Operand is MemberReference { DeclaringType: { } owner } &&
                i.Operand is MethodReference or FieldReference && owner.GetElementType().Scope is AssemblyNameReference scope && names.Contains(scope.Name)))).ToArray();

        var types = new Dictionary<string, TypeReference>();
        foreach (var type in search.Bound.Values)
        {
            FindSettings(type, types);
            // Bind asks an object for its class: the usual one for a variable that can't add.
            string? usual = IsInterface(type, "IEnumerable`1", "IReadOnlyCollection`1", "IReadOnlyList`1") ? "List`1"
                : IsInterface(type, "IReadOnlySet`1") ? "HashSet`1" : IsInterface(type, "IReadOnlyDictionary`2") ? "Dictionary`2" : null;
            if (usual != null) FindSettings(Closed(core.GetType(Collections + usual), ((GenericInstanceType)type).GenericArguments.ToArray()), types);
        }
        var fill = NewFactory("Settings", SystemType("Void"));
        fill.Body.GetILProcessor().Emit(OpCodes.Ret); // the static constructor does it
        var start = new MethodDefinition(".cctor", MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig |
            MethodAttributes.SpecialName | MethodAttributes.RTSpecialName, SystemType("Void"));
        fill.DeclaringType.Methods.Add(start);
        var il = start.Body.GetILProcessor();
        foreach (var type in types.Values)
        {
            if (type is not ArrayType && Found(type) is { IsEnum: true })
                new FSharpInvocations(module, core).EnumTable(il, module.ImportReference(type));
            il.Emit(OpCodes.Call, SettingsTable(type));
            il.Emit(OpCodes.Call, Generic(SettingsMethod("SettingsType", "Add"), type));
        }
        foreach (var type in search.Made.Values.Where(t => PlainConstructor(t) != null))
        {
            var table = NewFactory("New" + settingsTables++, module.ImportReference(type));
            table.Body.InitLocals = true;
            EmitNew(table.Body, type);
            EmitDelegate(il, DelegateOf("Func`1", type), table);
            il.Emit(OpCodes.Call, Generic(SettingsMethod("SettingsType", "AddNew"), type));
        }
        il.Emit(OpCodes.Ret);
        foreach (var method in touched)
            method.Body.GetILProcessor().InsertBefore(method.Body.Instructions[0], Mono.Cecil.Cil.Instruction.Create(OpCodes.Call, fill));
        return true;
    }

    // Those that use the package, and those that use them.
    List<ModuleDefinition> LibrariesWithSettings()
    {
        var found = new List<ModuleDefinition>();
        var seen = new Dictionary<string, bool>();
        bool Walk(ModuleDefinition from)
        {
            bool uses = false;
            foreach (var reference in from.AssemblyReferences)
            {
                if (reference.Name == SettingsAssembly) { uses = true; continue; }
                if (!s_given.Contains(reference.Name)) continue;
                if (!seen.TryGetValue(reference.Name, out bool known))
                {
                    seen[reference.Name] = false;
                    ModuleDefinition library;
                    try { library = module.AssemblyResolver.Resolve(reference).MainModule; }
                    catch (AssemblyResolutionException) { continue; }
                    seen[reference.Name] = known = Walk(library);
                    if (known) found.Add(library);
                }
                uses |= known;
            }
            return uses;
        }
        Walk(module);
        return found;
    }

    sealed class SettingsSearch
    {
        // A type that generic code makes longer each time round never ends.
        internal const int Longest = 12;

        enum Demand { Bind, Value, New }

        internal readonly Dictionary<string, TypeReference> Bound = new(), Made = new();
        // What a generic method or class does with its own type parameters.
        readonly Dictionary<string, Dictionary<string, (Demand Kind, TypeReference Type)>> demands = new();
        bool changed;

        internal SettingsSearch(ModuleDefinition[] modules)
        {
            var types = modules.SelectMany(m => m.GetTypes()).ToArray();
            var code = types.SelectMany(t => t.Methods).Select(m => (Method: m, Uses: Uses(m).ToArray())).Where(m => m.Uses.Length > 0).ToArray();
            var shapes = types.Select(t => (Type: t, Uses: Shape(t).OfType<MemberReference>().ToArray())).Where(t => t.Uses.Length > 0).ToArray();
            do
            {
                changed = false;
                foreach (var (method, uses) in code)
                    foreach (var use in uses) Follow(use, method.DeclaringType, method);
                foreach (var (type, uses) in shapes)
                    foreach (var use in uses) Follow(use, type, null);
            } while (changed);
        }

        static IEnumerable<MemberReference> Uses(MethodDefinition method)
        {
            var types = method.Parameters.Select(p => p.ParameterType).Append(method.ReturnType);
            if (method.HasBody)
            {
                foreach (var member in method.Body.Instructions.Select(i => i.Operand).OfType<MemberReference>())
                {
                    if (member is GenericInstanceMethod call) yield return call;
                    foreach (var type in Parts(member is TypeReference own ? own : member.DeclaringType)) yield return type;
                    if (member is GenericInstanceMethod generic)
                        foreach (var type in generic.GenericArguments.SelectMany(Parts)) yield return type;
                }
                types = types.Concat(method.Body.Variables.Select(v => v.VariableType));
            }
            foreach (var type in types.SelectMany(Parts)) yield return type;
        }

        static IEnumerable<TypeReference> Shape(TypeDefinition type) => type.Fields.Select(f => f.FieldType)
            .Concat(type.Interfaces.Select(i => i.InterfaceType)).Append(type.BaseType).SelectMany(Parts);

        // The generic types something is made of.
        static IEnumerable<GenericInstanceType> Parts(TypeReference? type)
        {
            if (type is GenericInstanceType generic)
                return generic.GenericArguments.SelectMany(Parts).Prepend(generic);
            return type is TypeSpecification outer ? Parts(outer.ElementType) : [];
        }

        // Keep the assembly and the open signature. Load<T>(string) and
        // Load<T>(IConfiguration) need not have the same demands.
        static string Name(TypeReference type) => Id(type.GetElementType());
        static string Name(MethodReference method) =>
            Name(method.DeclaringType) + "::" + Signature(method.GetElementMethod());

        static string Signature(MethodReference method, TypeReference? owner = null)
        {
            TypeReference[] types = owner is GenericInstanceType g ? g.GenericArguments.ToArray() : [];
            string Part(TypeReference t) => ParameterName(types.Length == 0 ? t : Fill(t, types, []));
            return (method.HasThis ? "instance " : "static ") + method.Name + "`" + method.GenericParameters.Count +
                "(" + string.Join(",", method.Parameters.Select(p => Part(p.ParameterType))) + "):" + Part(method.ReturnType);
        }

        void Follow(MemberReference use, TypeDefinition type, MethodDefinition? method)
        {
            var owner = (use is TypeReference own ? own : use.DeclaringType) as GenericInstanceType;
            TypeReference[] types = owner?.GenericArguments.ToArray() ?? [];
            var call = use as GenericInstanceMethod;
            TypeReference[] methods = call?.GenericArguments.ToArray() ?? [];
            if (call != null && Name(call.DeclaringType) == SettingsAssembly + ":" + BinderName)
                Add(call.Name switch { "Get" or "Bind" => Demand.Bind, _ => Demand.Value }, methods[0], type, method);
            else if (use is TypeReference made && Name(made) == SettingsAssembly + ":" + SettingsSpace + "NewSettings`1")
                Add(Demand.New, types[0], type, method);
            else if (demands.TryGetValue(call != null ? Name(call) : Name((TypeReference)use), out var known))
                foreach (var (kind, wanted) in known.Values.ToArray()) Add(kind, Fill(wanted, types, methods), type, method);
        }

        void Add(Demand kind, TypeReference wanted, TypeDefinition type, MethodDefinition? method)
        {
            if (wanted is ByReferenceType or PointerType || Length(wanted) > Longest) return;
            if (!wanted.ContainsGenericParameter)
            {
                // GetValue reads numbers and texts by itself.
                if (kind == Demand.Value && (wanted.FullName == "System.String" || s_scalars.Contains(wanted.FullName))) return;
                changed |= (kind == Demand.New ? Made : Bound).TryAdd(Id(wanted), wanted);
                return;
            }
            if (method == null || !UsesMethod(wanted)) { Demanded(Name(type), kind, wanted); return; }
            Demanded(Name(method), kind, wanted);
            if (!method.IsVirtual) return;
            // Called as the method it implements or overrides.
            foreach (var slot in method.Overrides) Demanded(Name(slot), kind, wanted);
            IfFoundOnly(() =>
            {
                string signature = Signature(method);
                void Slots(TypeReference owner)
                {
                    foreach (var slot in Definition(owner).Methods)
                        if (slot.IsVirtual && slot.Name == method.Name && Signature(slot, owner) == signature)
                            Demanded(Name(slot), kind, wanted);
                }
                if (method.IsPublic)
                    foreach (var contract in Interfaces(type)) Slots(contract);
                if (!method.IsNewSlot)
                    for (var parent = type.BaseType; parent != null;)
                    {
                        Slots(parent);
                        parent = Definition(parent).BaseType is { } next ? Close(next, parent) : null;
                    }
            });
        }

        static void IfFoundOnly(Action look)
        {
            try { look(); }
            catch (AssemblyResolutionException) { }
        }

        void Demanded(string by, Demand kind, TypeReference wanted)
        {
            if (!demands.TryGetValue(by, out var known)) demands[by] = known = new();
            changed |= known.TryAdd(kind + ParameterName(wanted), (kind, wanted));
        }

        // !0 of the class and !!0 of the method have the same Key.
        static string ParameterName(TypeReference type) => type switch
        {
            GenericParameter parameter => (parameter.Type == GenericParameterType.Method ? "!!" : "!") + parameter.Position,
            GenericInstanceType generic => Name(generic) + "<" + string.Join(",", generic.GenericArguments.Select(ParameterName)) + ">",
            ArrayType array => ParameterName(array.ElementType) + "[" + array.Rank + "]",
            ByReferenceType by => ParameterName(by.ElementType) + "&",
            PointerType pointer => ParameterName(pointer.ElementType) + "*",
            _ => Id(type)
        };

        static bool UsesMethod(TypeReference type) => type switch
        {
            GenericParameter parameter => parameter.Type == GenericParameterType.Method,
            GenericInstanceType generic => generic.GenericArguments.Any(UsesMethod),
            TypeSpecification outer => UsesMethod(outer.ElementType),
            _ => false
        };

        internal static int Length(TypeReference type) => type switch
        {
            GenericInstanceType generic => 1 + generic.GenericArguments.Max(Length),
            TypeSpecification outer => 1 + Length(outer.ElementType),
            _ => 1
        };

        static TypeReference Fill(TypeReference type, TypeReference[] types, TypeReference[] methods) => ServiceSearch.Fill(type, types, methods);
    }

    static readonly HashSet<string> s_scalars = new[] { "Boolean", "Char", "SByte", "Byte", "Int16", "UInt16", "Int32", "UInt32", "Int64",
        "UInt64", "Single", "Double", "Half", "Decimal", "TimeSpan", "Guid", "DateTime", "DateTimeOffset", "DateOnly", "TimeOnly" }.Select(n => "System." + n).ToHashSet();

    static readonly Dictionary<string, string> s_fixed = new()
    {
        ["System.String"] = "StringSettings", ["System.Object"] = "AnySettings", ["System.Uri"] = "UriSettings",
        ["System.Globalization.CultureInfo"] = "CultureSettings", ["System.Byte[]"] = "BytesSettings",
        ["Microsoft.Extensions.Configuration.IConfigurationSection"] = "SectionSettings"
    };

    const string Collections = "System.Collections.Generic.";

    // The generic interface, or the one a class has.
    static GenericInstanceType? AsInterface(TypeReference type, string name) =>
        type is ArrayType ? null : type is GenericInstanceType own && own.ElementType.FullName == Collections + name ? own
            : Interfaces(type).OfType<GenericInstanceType>().FirstOrDefault(i => i.ElementType.FullName == Collections + name);

    static bool IsInterface(TypeReference type, params string[] names) =>
        type is GenericInstanceType generic && names.Any(n => generic.ElementType.FullName == Collections + n);

    // .NET's own classes have properties, too, but none that settings are for.
    static bool HasSettings(TypeReference type) => type is not ArrayType && Definition(type) is var definition &&
        !IsDelegate(definition) && definition.Module.Assembly.Name.Name != "System.Private.CoreLib";

    /// <summary>The type, and all that can be inside it.</summary>
    void FindSettings(TypeReference type, Dictionary<string, TypeReference> found)
    {
        // As above: class Tree<T> { Tree<List<T>>? Inner; ... }
        if (SettingsSearch.Length(type) > SettingsSearch.Longest || !Supported(type) || !found.TryAdd(Id(type), type) || s_fixed.ContainsKey(type.FullName) && type.FullName != "System.Byte[]" ||
            s_scalars.Contains(type.FullName)) return;
        IEnumerable<TypeReference> inside;
        if (NullableElement(type) is { } element) inside = [element];
        else if (type is ArrayType array) inside = array.Rank == 1 ? [array.ElementType] : [];
        else if (Definition(type).IsEnum) return;
        else if (IsInterface(type, "IEnumerable`1", "IReadOnlyCollection`1", "IReadOnlyList`1", "ISet`1", "IReadOnlySet`1", "IReadOnlyDictionary`2"))
            inside = ((GenericInstanceType)type).GenericArguments;
        else if (AsInterface(type, "IDictionary`2") is { } dictionary) inside = dictionary.GenericArguments;
        else if (AsInterface(type, "ICollection`1") is { } collection) inside = collection.GenericArguments;
        else inside = SettingsProperties(type).Where(p => !p.Ignored).Select(p => p.Type)
            .Concat(UsedConstructor(type, out _)?.Parameters.Select(p => Close(p.ParameterType, type)) ?? []);
        foreach (var part in inside) FindSettings(part, found);
    }

    record SettingsMember(string Name, string? Key, bool Ignored, TypeReference Owner, TypeReference Type, MethodDefinition Get, MethodDefinition? Set);

    // In .NET's order: the class's own, then its base's. An overridden one is its base's.
    List<SettingsMember> SettingsProperties(TypeReference type)
    {
        var found = new List<SettingsMember>();
        if (!HasSettings(type)) return found;
        for (var owner = type; owner != null && HasSettings(owner);)
        {
            var definition = Definition(owner);
            foreach (var property in definition.Properties)
            {
                if (property.GetMethod is not { } get || get.Parameters.Count > 0 || !hiddenSettings && !get.IsPublic) continue;
                if (property.SetMethod is { IsVirtual: true } setter && !definition.IsInterface && BaseSlot(setter) != null) continue;
                var result = Close(property.PropertyType, owner);
                if (!Supported(result)) continue;
                found.Add(new(property.Name, PropertyKey(property),
                    IsIgnored(property), owner, result, get,
                    property.SetMethod is { } set && (hiddenSettings || set.IsPublic) ? set : null));
            }
            owner = definition.BaseType == null ? null : Close(definition.BaseType, owner);
        }
        return found;
    }

    // Those that .NET knows, but doesn't set either: ErrorOnUnknownConfiguration accepts them.
    string[] OtherNames(TypeReference type, List<SettingsMember> properties)
    {
        var names = new HashSet<string>();
        for (var owner = type; owner != null && HasSettings(owner); owner = Definition(owner).BaseType)
            foreach (var property in Definition(owner).Properties) names.Add(PropertyKey(property) ?? property.Name);
        names.ExceptWith(properties.Select(p => p.Key ?? p.Name));
        return names.ToArray();
    }

    // Also by the property it overrides. A name isn't taken from there.
    static bool IsIgnored(PropertyDefinition? property)
    {
        for (; property != null;)
        {
            if (property.CustomAttributes.Any(a => a.AttributeType.Name == "ConfigurationIgnoreAttribute")) return true;
            var slot = (property.GetMethod ?? property.SetMethod) is { IsVirtual: true } accessor && !property.DeclaringType.IsInterface
                ? BaseSlot(accessor) : null;
            property = slot?.DeclaringType.Properties.FirstOrDefault(p => p.GetMethod == slot || p.SetMethod == slot);
        }
        return false;
    }

    static string? PropertyKey(PropertyDefinition property) => property.CustomAttributes
        .FirstOrDefault(a => a.AttributeType.Name == "ConfigurationKeyNameAttribute")?.ConstructorArguments.FirstOrDefault().Value
        is string key && !string.IsNullOrWhiteSpace(key) ? key : null;

    // Null for a struct without one of its own: default(T).
    MethodDefinition? PlainConstructor(TypeReference type) => type is ArrayType || Definition(type) is { IsAbstract: true } ? null
        : Definition(type).Methods.FirstOrDefault(m => m.IsConstructor && !m.IsStatic && m.IsPublic && m.Parameters.Count == 0);

    // The constructor .NET would call. Why: there is none, as its message says it.
    MethodDefinition? UsedConstructor(TypeReference type, out string? why)
    {
        why = null;
        if (type is ArrayType) { why = "multidimensional arrays are not supported."; return null; }
        var definition = Definition(type);
        if (definition.IsAbstract) { why = "it is either abstract or an interface."; return null; }
        if (PlainConstructor(type) is { } plain) return plain;
        if (definition.IsValueType) return null;
        var all = definition.Methods.Where(m => m.IsConstructor && !m.IsStatic && m.IsPublic).ToArray();
        if (all.Length == 0) { why = "it is missing a public instance constructor."; return null; }
        if (all.Length > 1) { why = "it has multiple public parameterized constructors."; return null; }
        const string cannot = "one or more parameters cannot be bound to. ";
        if (all[0].Parameters.FirstOrDefault(p => !Supported(Close(p.ParameterType, type))) is { } invalid)
        {
            why = cannot + "Constructor parameters cannot be declared as in, out, or ref. Invalid parameters are: '" + invalid.Name + "'";
            return null;
        }
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var owner = type; owner != null && owner.FullName != "System.Object"; owner = Definition(owner).BaseType)
            names.UnionWith(Definition(owner).Properties.Where(p => !IsIgnored(p)).Select(p => p.Name));
        var missing = all[0].Parameters.Where(p => !names.Contains(p.Name)).Select(p => p.Name).ToArray();
        if (missing.Length == 0) return all[0];
        why = cannot + "Constructor parameters must have corresponding properties. Fields are not supported. Missing properties are: '" +
            string.Join(",", missing) + "'";
        return null;
    }

    MethodReference SettingsMethod(string type, string name) =>
        module.ImportReference(settings.GetType(SettingsSpace + type).Methods.Single(m => m.Name == name));

    // new ArraySettings<int[], int>: the constructor of the package's class.
    MethodReference SettingsConstructor(string name, params TypeReference[] arguments)
    {
        var definition = settings.GetType(SettingsSpace + name + (arguments.Length == 0 ? "" : "`" + arguments.Length));
        var constructor = definition.Methods.Single(m => m.IsConstructor && !m.IsStatic);
        return arguments.Length == 0 ? module.ImportReference(constructor) : Bind(module, constructor, Closed(definition, arguments));
    }

    GenericInstanceType Closed(TypeReference open, params TypeReference[] arguments)
    {
        var closed = new GenericInstanceType(module.ImportReference(open));
        foreach (var argument in arguments) closed.GenericArguments.Add(module.ImportReference(argument));
        return closed;
    }

    GenericInstanceType DelegateOf(string name, params TypeReference[] arguments) => Closed(core.GetType("System." + name), arguments);

    void EmitDelegate(ILProcessor il, TypeReference type, MethodDefinition target)
    {
        var make = new MethodReference(".ctor", SystemType("Void"), type) { HasThis = true };
        make.Parameters.Add(new ParameterDefinition(SystemType("Object")));
        make.Parameters.Add(new ParameterDefinition(SystemType("IntPtr")));
        il.Emit(OpCodes.Ldnull);
        il.Emit(OpCodes.Ldftn, target);
        il.Emit(OpCodes.Newobj, make);
    }

    // new T(), or default(T).
    void EmitNew(MethodBody body, TypeReference type)
    {
        var il = body.GetILProcessor();
        if (PlainConstructor(type) is { } constructor) il.Emit(OpCodes.Newobj, Bind(module, constructor, type));
        else EmitDefault(il, null, type);
        il.Emit(OpCodes.Ret);
    }

    /// <summary>A method that returns what the package needs to know of the type.</summary>
    MethodDefinition SettingsTable(TypeReference type)
    {
        var table = NewFactory("Settings" + settingsTables++, Closed(settings.GetType(SettingsSpace + "SettingsType`1"), type));
        table.Body.InitLocals = true;
        var il = table.Body.GetILProcessor();
        if (s_fixed.TryGetValue(type.FullName, out string? own))
        {
            il.Emit(OpCodes.Newobj, SettingsConstructor(own));
            il.Emit(OpCodes.Ret);
            return table;
        }
        il.Emit(OpCodes.Ldstr, DotnetName(type));
        if (s_scalars.Contains(type.FullName)) il.Emit(OpCodes.Newobj, SettingsConstructor("ScalarSettings", type));
        else if (NullableElement(type) is { } element) il.Emit(OpCodes.Newobj, SettingsConstructor("NullableSettings", element));
        else if (type is ArrayType { Rank: 1 } array) il.Emit(OpCodes.Newobj, SettingsConstructor("ArraySettings", type, array.ElementType));
        else if (type is not ArrayType && Definition(type).IsEnum) il.Emit(OpCodes.Newobj, SettingsConstructor("EnumSettings", type));
        else if (IsInterface(type, "IEnumerable`1", "IReadOnlyCollection`1", "IReadOnlyList`1"))
            il.Emit(OpCodes.Newobj, SettingsConstructor("ArraySettings", type, ((GenericInstanceType)type).GenericArguments[0]));
        else if (IsInterface(type, "ISet`1", "IReadOnlySet`1"))
            il.Emit(OpCodes.Newobj, SettingsConstructor("SetSettings", type, ((GenericInstanceType)type).GenericArguments[0]));
        else if ((IsInterface(type, "IReadOnlyDictionary`2") ? (GenericInstanceType)type : AsInterface(type, "IDictionary`2")) is { } dictionary)
            EmitCollection(table, type, "DictionarySettings", "Dictionary`2", dictionary.GenericArguments.ToArray());
        else if (AsInterface(type, "ICollection`1") is { } collection)
            EmitCollection(table, type, "CollectionSettings", "List`1", collection.GenericArguments.ToArray());
        else EmitObject(table, type);
        il.Emit(OpCodes.Ret);
        return table;
    }

    void EmitCollection(MethodDefinition table, TypeReference type, string kind, string ordinary, TypeReference[] items)
    {
        var il = table.Body.GetILProcessor();
        UsedConstructor(type, out string? why);
        // An interface gets .NET's usual class. An empty item of it is an error all the same.
        TypeReference? made = IsInterface(type, "ICollection`1", "IList`1", "IDictionary`2", "IReadOnlyDictionary`2")
            ? Closed(core.GetType(Collections + ordinary), items) : why == null ? type : null;
        // Settings can't be a list's or a dictionary's constructor arguments.
        if (made == type && PlainConstructor(type) == null && !IsValue(type)) (made, why) = (null, "it has no constructor without parameters.");
        if (made == null) il.Emit(OpCodes.Ldnull);
        else
        {
            var create = new MethodDefinition("New", MethodAttributes.Private | MethodAttributes.Static, module.ImportReference(type));
            create.Body.InitLocals = true;
            table.DeclaringType.Methods.Add(create);
            EmitNew(create.Body, made);
            EmitDelegate(il, DelegateOf("Func`1", type), create);
        }
        EmitText(il, why);
        il.Emit(OpCodes.Newobj, SettingsConstructor(kind, [type, .. items]));
    }

    static void EmitText(ILProcessor il, string? text)
    {
        if (text == null) il.Emit(OpCodes.Ldnull);
        else il.Emit(OpCodes.Ldstr, text);
    }

    static void EmitFlag(ILProcessor il, bool value) => il.Emit(value ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);

    void EmitObject(MethodDefinition table, TypeReference type)
    {
        var il = table.Body.GetILProcessor();
        var constructor = UsedConstructor(type, out string? why);
        var arguments = module.ImportReference(settings.GetType(SettingsSpace + "SettingsArguments"));
        if (why != null) il.Emit(OpCodes.Ldnull);
        else
        {
            var create = new MethodDefinition("New", MethodAttributes.Private | MethodAttributes.Static, module.ImportReference(type));
            create.Parameters.Add(new ParameterDefinition(arguments));
            create.Body.InitLocals = true;
            table.DeclaringType.Methods.Add(create);
            if (constructor is { HasParameters: true })
            {
                var code = create.Body.GetILProcessor();
                var get = SettingsMethod("SettingsArguments", "Get");
                for (int i = 0; i < constructor.Parameters.Count; i++)
                {
                    code.Emit(OpCodes.Ldarga, create.Parameters[0]);
                    code.Emit(OpCodes.Ldc_I4, i);
                    code.Emit(OpCodes.Call, Generic(get, Close(constructor.Parameters[i].ParameterType, type)));
                }
                code.Emit(OpCodes.Newobj, Bind(module, constructor, type));
                code.Emit(OpCodes.Ret);
            }
            else EmitNew(create.Body, type);
            EmitDelegate(il, DelegateOf("Func`2", arguments, type), create);
        }
        EmitText(il, why);

        var parameters = why == null && constructor != null ? constructor.Parameters.ToArray() : [];
        il.Emit(OpCodes.Ldc_I4, parameters.Length);
        il.Emit(OpCodes.Newarr, module.ImportReference(settings.GetType(SettingsSpace + "SettingsParameter")));
        for (int i = 0; i < parameters.Length; i++)
        {
            var parameter = parameters[i];
            var kind = Close(parameter.ParameterType, type);
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Ldc_I4, i);
            il.Emit(OpCodes.Ldstr, parameter.Name);
            var money = parameter.CustomAttributes.FirstOrDefault(a => a.AttributeType.Name == "DecimalConstantAttribute");
            EmitFlag(il, HasDefault(parameter) || money != null);
            if (money != null) EmitDecimal(il, money, kind);
            else EmitDefault(il, HasDefault(parameter) ? parameter.Constant : null, kind);
            il.Emit(OpCodes.Newobj, SettingsConstructor("SettingsParameter", kind));
            il.Emit(OpCodes.Stelem_Ref);
        }

        var properties = SettingsProperties(type);
        il.Emit(OpCodes.Ldc_I4, properties.Count);
        il.Emit(OpCodes.Newarr, Closed(settings.GetType(SettingsSpace + "SettingsProperty`1"), type));
        for (int i = 0; i < properties.Count; i++)
        {
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Ldc_I4, i);
            EmitProperty(table, type, properties[i], i);
            il.Emit(OpCodes.Stelem_Ref);
        }
        string[] others = OtherNames(type, properties);
        il.Emit(OpCodes.Ldc_I4, others.Length);
        il.Emit(OpCodes.Newarr, SystemType("String"));
        for (int i = 0; i < others.Length; i++)
        {
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Ldc_I4, i);
            il.Emit(OpCodes.Ldstr, others[i]);
            il.Emit(OpCodes.Stelem_Ref);
        }
        il.Emit(OpCodes.Newobj, SettingsConstructor("ObjectSettings", type));
    }

    // decimal price = 1.5m: [DecimalConstant(scale, sign, high, middle, low)]
    void EmitDecimal(ILProcessor il, CustomAttribute constant, TypeReference type)
    {
        int Part(int index) => unchecked((int)Convert.ToInt64(constant.ConstructorArguments[index].Value));
        foreach (int index in (int[])[4, 3, 2]) il.Emit(OpCodes.Ldc_I4, Part(index));
        EmitFlag(il, Part(1) != 0);
        il.Emit(OpCodes.Ldc_I4, Part(0));
        il.Emit(OpCodes.Newobj, module.ImportReference(core.GetType("System.Decimal").Methods.Single(m => m.IsConstructor && m.Parameters.Count == 5)));
        if (NullableElement(type) != null)
            il.Emit(OpCodes.Newobj, Bind(module, core.GetType("System.Nullable`1").Methods.Single(m => m.IsConstructor), type));
    }

    // new SettingsProperty<Mail, int>("Port", null, false, (ref Mail o) => o.Port, false, (ref Mail o, int v) => o.Port = v, false)
    void EmitProperty(MethodDefinition table, TypeReference type, SettingsMember member, int index)
    {
        var il = table.Body.GetILProcessor();
        var owner = new ByReferenceType(module.ImportReference(type));
        var value = module.ImportReference(member.Type);
        MethodDefinition Access(string name, TypeReference result, MethodDefinition method)
        {
            var access = new MethodDefinition(name + index, MethodAttributes.Private | MethodAttributes.Static, result);
            access.Parameters.Add(new ParameterDefinition(owner));
            table.DeclaringType.Methods.Add(access);
            var code = access.Body.GetILProcessor();
            if (!method.IsStatic)
            {
                code.Emit(OpCodes.Ldarg_0);
                if (!IsValue(type)) code.Emit(OpCodes.Ldind_Ref);
            }
            if (method.HasParameters)
            {
                access.Parameters.Add(new ParameterDefinition(value));
                code.Emit(OpCodes.Ldarg_1);
            }
            code.Emit(method.IsVirtual && !IsValue(type) ? OpCodes.Callvirt : OpCodes.Call, Bind(module, method, member.Owner));
            code.Emit(OpCodes.Ret);
            return access;
        }
        il.Emit(OpCodes.Ldstr, member.Name);
        EmitText(il, member.Key);
        EmitFlag(il, member.Ignored);
        EmitDelegate(il, Closed(settings.GetType(SettingsSpace + "SettingsGetter`2"), type, value), Access("Get", value, member.Get));
        EmitFlag(il, !member.Get.IsPublic);
        if (member.Set == null) il.Emit(OpCodes.Ldnull);
        else EmitDelegate(il, Closed(settings.GetType(SettingsSpace + "SettingsSetter`2"), type, value), Access("Set", SystemType("Void"), member.Set));
        EmitFlag(il, member.Set is { IsPublic: false });
        il.Emit(OpCodes.Newobj, SettingsConstructor("SettingsProperty", type, value));
    }
}
