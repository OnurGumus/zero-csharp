// Which services of open generic types a program asks for, and which classes
// it registers by Type: see OpenServices.cs, which writes them down.
//
// It reads the code of the program and of the libraries that use the
// container. Generic code is read once for each set of types it runs with:
//
//   Resolve<T>(p) => p.GetRequiredService<IStore<T>>()   and   Resolve<Order>(p)
//
// asks for IStore<Order>. So does the code of the classes the container makes
// for a service, and what their constructors need. It goes on until nothing
// new turns up.
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ZeroBitcode;

sealed partial class Reflection
{
    /// <summary>A class an open registration can give a closed service. Violation: why it can't.</summary>
    record MadeClass(TypeDefinition Open, GenericInstanceType Type, string? Violation);

    sealed class ServiceSearch
    {
        // How much longer than the types in the source one may be: IStore<List<List<...>>>
        // comes from code that never ends, or from a class that needs itself with a longer type
        // until an exact registration ends that. If the program needs one after all, the
        // container says that it isn't registered.
        const int Longest = 12;
        // The source may have a longer open type of a service. That, and a little more for what it needs.
        const int LongerThanOpen = 4;
        int longest;
        // Virtual methods that each return a longer type multiply. So what has grown least is
        // read first, and after this many methods only what has hardly grown.
        const int Most = 100_000, LongestOfMany = 4;
        // The closed types in the source, and all they are made of.
        readonly HashSet<string> written = new();

        // By name: two references with different versions are resolved to two of it.
        readonly HashSet<string> modules;
        readonly HashSet<string> reaching;
        readonly Dictionary<MethodDefinition, (bool Registers, bool Defines)> kinds = new();
        readonly PriorityQueue<(MethodDefinition Method, TypeReference[] Types, TypeReference[] Methods), (int Growth, int Order)> code = new();
        readonly HashSet<string> queued = new();
        readonly HashSet<string> seen = new();

        /// <summary>typeof(IStore&lt;&gt;), anywhere.</summary>
        internal readonly Dictionary<string, TypeDefinition> Open = new();
        /// <summary>typeof(Store), in a method that registers by Type.</summary>
        internal readonly Dictionary<string, TypeReference> Closed = new();
        /// <summary>typeof(IStore) in a field or as a result, which may be registered elsewhere: static readonly Type Key.</summary>
        internal readonly Dictionary<string, TypeReference> Keys = new();
        /// <summary>IStore&lt;Order&gt;, and what can be made for it.</summary>
        internal readonly Dictionary<string, (GenericInstanceType Service, List<MadeClass> Classes)> Asked = new();
        /// <summary>Whether anything is registered by Type. If not, the rest is empty.</summary>
        internal readonly bool Any;

        /// <summary>reaching: the libraries that use the container, and those that use them.</summary>
        internal ServiceSearch(ModuleDefinition[] from, HashSet<string> reaching)
        {
            this.reaching = reaching;
            modules = from.Select(Name).ToHashSet();
            var methods = from.SelectMany(m => m.GetTypes()).SelectMany(t => t.Methods).Where(m => m.HasBody).ToArray();
            Any = methods.Any(m => KindOf(m).Registers);
            if (!Any) return; // typeof(List<>) for something else
            foreach (var method in methods) FindOpen(method, [], []);
            // Also what only a constructor takes or a class derives from.
            var types = from.SelectMany(m => m.GetTypes()).ToArray();
            var open = new List<TypeReference>();
            foreach (var type in methods.SelectMany(m => m.Body.Instructions).Select(i => i.Operand).OfType<MemberReference>().SelectMany(Mentioned)
                .Concat(types.SelectMany(t => t.Methods).Where(m => m.IsConstructor).SelectMany(m => m.Parameters).Select(p => p.ParameterType))
                .Concat(types.SelectMany(t => t.Interfaces.Select(i => i.InterfaceType).Append(t.BaseType)).Where(t => t != null)))
            {
                if (!type.ContainsGenericParameter) AddWritten(type);
                else if (Depth(type) > Longest - LongerThanOpen) open.Add(type);
            }
            // Again if generic code named more open types: what was read may ask for those.
            for (int known = -1; known != Open.Count;)
            {
                known = Open.Count;
                longest = open.Where(t => Generics(t).Any(IsOpenService)).Select(t => Depth(t) + LongerThanOpen).Append(Longest).Max();
                queued.Clear();
                seen.Clear();
                Closed.Clear();
                Keys.Clear();
                Asked.Clear();
                foreach (var method in methods) Read(method, [], []);
                foreach (var type in types.Where(t => !t.HasGenericParameters))
                    IfFound(() => SeeBases(type));
                while (code.TryDequeue(out var next, out _)) Read(next.Method, next.Types, next.Methods);
            }
        }

        // A library may have code that nothing runs, for a package that isn't there.
        // The compiler doesn't look at it, and the search passes over it.
        static void IfFound(Action look)
        {
            try { look(); }
            catch (AssemblyResolutionException) { }
        }

        // What is written down has to be there, and all the compiler needs to lay it out
        // and make it: its bases, its fields and what its constructors take. The same goes
        // for the types it is made of: Local of IStore<Local> may have a missing base.
        static readonly HashSet<TypeDefinition> s_complete = [];

        static void MustBeFound(TypeReference type)
        {
            var complete = new HashSet<TypeDefinition>();
            void Find(TypeReference? part, bool made = true)
            {
                if (part is null or GenericParameter) return;
                if (part is GenericInstanceType generic)
                    foreach (var argument in generic.GenericArguments) Find(argument, made);
                if (part is TypeSpecification outer)
                {
                    Find(outer.ElementType, made);
                    return;
                }
                var definition = Definition(part);
                if (definition.Module.Assembly.Name is { } name && !s_given.Contains(name.Name)) throw new AssemblyResolutionException(name);
                if (!made || s_complete.Contains(definition) || !complete.Add(definition)) return;
                Find(definition.BaseType);
                foreach (var contract in definition.Interfaces) Find(contract.InterfaceType);
                // Of a class in a field, nothing is needed but that it is there.
                foreach (var field in definition.Fields.Where(f => !f.IsStatic)) Find(field.FieldType, IsHeldInPlace(field.FieldType));
            }
            Find(type);
            if (IsClass(type))
                foreach (var parameter in Constructors(type, false).SelectMany(m => m.Parameters)) Find(Close(parameter.ParameterType, type));
            s_complete.UnionWith(complete);
        }

        static bool IsHeldInPlace(TypeReference type) => type is not (GenericParameter or TypeSpecification and not GenericInstanceType) && IsValue(type);

        static string Name(ModuleDefinition library) => library.Assembly.Name.Name;

        // Defines: such as F#'s typedefof<IStore<_>>, typeof(IStore<object>).GetGenericTypeDefinition().
        (bool Registers, bool Defines) KindOf(MethodDefinition method)
        {
            if (!kinds.TryGetValue(method, out var kind))
                kinds[method] = kind = (method.Body.Instructions.Any(i => RegistersByType(i.Operand)),
                    method.Body.Instructions.Any(i => i.Operand is MethodReference
                        { Name: "GetGenericTypeDefinition", DeclaringType.FullName: "System.Type" }));
            return kind;
        }

        /// <summary>Whether using it may run a library's code that uses the container.</summary>
        internal bool MayReachContainer(MemberReference member) => member is MethodReference or FieldReference &&
            member.DeclaringType?.GetElementType().Scope is AssemblyNameReference library && reaching.Contains(library.Name);

        internal bool IsOpenService(TypeReference type) => Open.ContainsKey(Id(type.GetElementType()));

        void FindOpen(MethodDefinition method, TypeReference[] types, TypeReference[] methods)
        {
            bool defines = KindOf(method).Defines;
            foreach (var type in Tokens(method).Select(t => Fill(t, types, methods))) IfFound(() =>
            {
                if ((defines || type is not GenericInstanceType) && type is not (GenericParameter or ArrayType) &&
                    CanBeArgument(type) && type.Resolve() is { HasGenericParameters: true } definition)
                {
                    MustBeFound(definition);
                    Open[Id(definition)] = definition;
                }
            });
        }

        static IEnumerable<TypeReference> Tokens(MethodDefinition method) => method.Body.Instructions
            .Where(i => i.OpCode == OpCodes.Ldtoken).Select(i => i.Operand).OfType<TypeReference>();

        void Read(MethodDefinition method, TypeReference[] types, TypeReference[] methods)
        {
            foreach (var instruction in method.Body.Instructions)
                if (instruction.Operand is MemberReference mentioned) IfFound(() =>
                {
                    Follow(mentioned, types, methods);
                    if (mentioned is GenericInstanceMethod call && Constraint(instruction) is { } type)
                        FollowImplementation(call, Fill(type, types, methods), types, methods);
                });
            if (KindOf(method).Defines) FindOpen(method, types, methods);
            if (!KindOf(method).Registers)
            {
                foreach (var key in method.Body.Instructions.Where(IsKept).Select(i => (TypeReference)i.Operand)) IfFound(() =>
                {
                    if (ClosedType(key, types, methods) is { } type) Keys.TryAdd(Id(type), type);
                });
                return;
            }
            foreach (var token in Tokens(method)) IfFound(() =>
            {
                if (ClosedType(token, types, methods) is not { } type || !Closed.TryAdd(Id(type), type)) return;
                See(type);
                if (IsClass(type)) SeeConstructors(type);
            });
        }

        static TypeReference? ClosedType(TypeReference token, TypeReference[] types, TypeReference[] methods)
        {
            var type = Fill(token, types, methods);
            if (type.ContainsGenericParameter || !CanBeArgument(type) ||
                type is not (GenericInstanceType or ArrayType) && type.Resolve() is not { HasGenericParameters: false }) return null;
            MustBeFound(type);
            return IsAllowed(type) ? type : null;
        }

        // An overload that nothing calls may be read too (FollowImplementation), with types that
        // its constraints don't allow. The compiler can't load a Box<int> where T : class.
        static bool IsAllowed(TypeReference type) => Generics(type).All(g => Violation(Definition(g), g) == null);

        // Not each typeof: most are compared with another at once.
        static bool IsKept(Mono.Cecil.Cil.Instruction token) => token is { OpCode.Code: Mono.Cecil.Cil.Code.Ldtoken, Operand: TypeReference,
            Next: { Operand: MethodReference { Name: "GetTypeFromHandle" }, Next.OpCode.Code: Mono.Cecil.Cil.Code.Stsfld or
                Mono.Cecil.Cil.Code.Stfld or Mono.Cecil.Cil.Code.Ret } };

        // Its lambdas and async methods are those of generic classes, which it mentions.
        // (A generic method called through an interface can't be compiled, unless the type is
        // known: see FollowImplementation.)
        void Follow(MemberReference mentioned, TypeReference[] types, TypeReference[] methods)
        {
            foreach (var type in Mentioned(mentioned)) See(Fill(type, types, methods));
            // GetServices<Order>() asks for an IEnumerable<Order>, which only its result says.
            if (mentioned is GenericInstanceMethod { DeclaringType.Scope.Name: InjectionAssembly, Name: "GetServices" } all)
                See(Fill(Fill(all.ElementMethod.ReturnType, [], all.GenericArguments.ToArray()), types, methods));
            if (mentioned is not MethodReference { DeclaringType: not ArrayType } call ||
                call is not GenericInstanceMethod && call.DeclaringType is not GenericInstanceType ||
                call.Resolve() is not { } called || !modules.Contains(Name(called.Module))) return;
            var owner = Fill(call.DeclaringType, types, methods);
            var arguments = (call as GenericInstanceMethod)?.GenericArguments.Select(a => Fill(a, types, methods)).ToArray() ?? [];
            if (!owner.ContainsGenericParameter && !arguments.Any(a => a.ContainsGenericParameter))
                Queue(called, (owner as GenericInstanceType)?.GenericArguments.ToArray() ?? [], arguments);
        }

        // J.Run<int>(p) or visitor.Visit<int>(p), where J and the visitor's type are type
        // parameters: the call names the interface's method, and the type before it whose runs.
        static TypeReference? Constraint(Mono.Cecil.Cil.Instruction call)
        {
            for (var before = call.Previous; before?.OpCode.OpCodeType == OpCodeType.Prefix; before = before.Previous)
                if (before.OpCode == OpCodes.Constrained) return (TypeReference)before.Operand;
            return null;
        }

        void FollowImplementation(GenericInstanceMethod call, TypeReference type, TypeReference[] types, TypeReference[] methods)
        {
            var arguments = call.GenericArguments.Select(a => Fill(a, types, methods)).ToArray();
            if (type is GenericParameter or ArrayType || type.ContainsGenericParameter || arguments.Any(a => a.ContainsGenericParameter)) return;
            string contract = Id(call.DeclaringType.GetElementType());
            for (var owner = type; owner != null; owner = Definition(owner).BaseType is { } parent ? Close(parent, owner) : null)
            {
                var definition = Definition(owner);
                if (!modules.Contains(Name(definition.Module))) continue;
                var like = definition.Methods.Where(m => m.GenericParameters.Count == arguments.Length && m.Parameters.Count == call.Parameters.Count).ToArray();
                var found = like.Where(m => m.Overrides.Any(o => o.Name == call.Name && Id(o.DeclaringType.GetElementType()) == contract)).ToArray();
                // One too many of an overloaded name does no harm: see IsAllowed.
                if (found.Length == 0) found = like.Where(m => m.IsPublic && m.Name == call.Name).ToArray();
                foreach (var method in found) Queue(method, (owner as GenericInstanceType)?.GenericArguments.ToArray() ?? [], arguments);
                if (found.Length > 0) return;
            }
        }

        void Queue(MethodDefinition method, TypeReference[] types, TypeReference[] methods)
        {
            if (!method.HasBody) return;
            int growth = types.Concat(methods).Select(Growth).DefaultIfEmpty().Max();
            if (IsShort(growth) && queued.Add(Id(method.DeclaringType) + " " + method.FullName + List(types) + List(methods)))
                code.Enqueue((method, types, methods), (growth, queued.Count));
        }

        static string List(TypeReference[] types) => "<" + string.Join(",", types.Select(Id)) + ">";

        // Each closed generic type in it may be a service. Of its methods, those
        // are read that nothing has to name: the rest are where they are called.
        void See(TypeReference type)
        {
            foreach (var one in ClosedIn(type))
            {
                if (!IsShort(Growth(one)) || !seen.Add(Id(one))) continue;
                IfFound(() => Ask(one));
                if (one.Resolve() is not { } definition || !modules.Contains(Name(definition.Module))) continue;
                var types = one.GenericArguments.ToArray();
                foreach (var method in definition.Methods.Where(m => !m.HasGenericParameters && (m.IsVirtual || m.IsConstructor || m.HasOverrides)))
                    Queue(method, types, []);
                SeeBases(one);
            }
        }

        // An interface can have code, too.
        void SeeBases(TypeReference type)
        {
            if (Definition(type).BaseType is { } parent) See(Close(parent, type));
            foreach (var contract in Interfaces(type)) See(contract);
        }

        static IEnumerable<GenericInstanceType> ClosedIn(TypeReference type) =>
            Generics(type).Where(g => !g.ContainsGenericParameter).ToArray();

        void Ask(GenericInstanceType service)
        {
            if (!IsOpenService(service) || !CanBeArgument(service) || !IsAllowed(service)) return;
            MustBeFound(service);
            var classes = new List<MadeClass>();
            Asked.Add(Id(service), (service, classes));
            foreach (var open in Open.Values.ToArray()) IfFound(() =>
            {
                if (open.IsInterface || open.IsAbstract || IsDelegate(open) || open.GenericParameters.Count != service.GenericArguments.Count) return;
                var made = new GenericInstanceType(open);
                foreach (var argument in service.GenericArguments) made.GenericArguments.Add(argument);
                // As .NET, which closes the class before it looks at what the class is.
                string? violation = Violation(open, made);
                if (violation == null && !Fits(made, service)) return;
                if (violation == null) MustBeFound(made);
                classes.Add(new MadeClass(open, made, violation));
                if (violation != null) return; // its type can't be loaded
                See(made);
                SeeConstructors(made);
            });
        }

        void SeeConstructors(TypeReference type)
        {
            foreach (var parameter in Constructors(type, false).SelectMany(m => m.Parameters))
                See(Close(parameter.ParameterType, type));
        }

        // T of ServiceContract<T>. (Supported goes by the reference, which doesn't always say it is a value type.)
        static bool CanBeArgument(TypeReference type) => type.FullName != "System.Void" && Supported(type) &&
            (type is ArrayType || !IsSpan(type));

        static int Depth(TypeReference type) => type switch
        {
            GenericInstanceType generic => 1 + generic.GenericArguments.Max(Depth),
            ArrayType array => 1 + Depth(array.ElementType),
            _ => 0
        };

        void AddWritten(TypeReference type)
        {
            if (type is not (GenericInstanceType or ArrayType) || !written.Add(Id(type))) return;
            if (type is ArrayType array) AddWritten(array.ElementType);
            else foreach (var argument in ((GenericInstanceType)type).GenericArguments) AddWritten(argument);
        }

        // How deep the source's types are in this one: 0 for one of those, however long it is.
        // A wide one counts as too long: (T, T, T) of (T, T, T) of... has ever more parts. Those
        // of the source's types count when one is there again.
        int Growth(TypeReference type)
        {
            int parts = 0;
            var once = new HashSet<string>();
            static int Parts(TypeReference part) => 1 + (part is ArrayType array ? Parts(array.ElementType) :
                part is GenericInstanceType generic ? generic.GenericArguments.Sum(Parts) : 0);
            int Of(TypeReference part)
            {
                if (parts > 1000) return int.MaxValue / 2;
                parts++;
                if (part is not (GenericInstanceType or ArrayType)) return 0;
                if (Id(part) is var id && written.Contains(id))
                {
                    if (!once.Add(id)) parts += Parts(part);
                    return 0;
                }
                return 1 + (part is ArrayType array ? Of(array.ElementType) : ((GenericInstanceType)part).GenericArguments.Max(Of));
            }
            return Of(type);
        }

        bool IsShort(int growth) => growth <= (queued.Count >= Most ? LongestOfMany : longest);

        static IEnumerable<TypeReference> Mentioned(MemberReference member)
        {
            if (member is TypeReference type)
            {
                yield return type;
                yield break;
            }
            if (member.DeclaringType is { } owner) yield return owner;
            if (member is GenericInstanceMethod method)
                foreach (var argument in method.GenericArguments) yield return argument;
        }

        // Every generic type in it: both of IEnumerable<IStore<Order>>.
        static IEnumerable<GenericInstanceType> Generics(TypeReference type) => type switch
        {
            ArrayType array => Generics(array.ElementType),
            GenericInstanceType generic => generic.GenericArguments.SelectMany(Generics).Prepend(generic),
            _ => []
        };

        internal bool Mentions(MemberReference member) => Mentioned(member).SelectMany(Generics).Any(IsOpenService);

        // The type with a generic method's and its class's arguments filled in.
        internal static TypeReference Fill(TypeReference type, TypeReference[] types, TypeReference[] methods)
        {
            if (type is GenericParameter parameter)
            {
                var from = parameter.Type == GenericParameterType.Method ? methods : types;
                return parameter.Position < from.Length ? from[parameter.Position] : type;
            }
            if (type is ArrayType array) return ArrayOf(Fill(array.ElementType, types, methods), array);
            if (type is not GenericInstanceType generic || !generic.ContainsGenericParameter) return type;
            var result = new GenericInstanceType(generic.ElementType);
            foreach (var argument in generic.GenericArguments) result.GenericArguments.Add(Fill(argument, types, methods));
            return result;
        }
    }

    static bool IsSpan(TypeReference type) => type is not ArrayType && type.Resolve() is { IsValueType: true } definition &&
        definition.CustomAttributes.Any(a => a.AttributeType.FullName == "System.Runtime.CompilerServices.IsByRefLikeAttribute");

    static bool RegistersByType(object? operand) => operand is MethodReference method &&
        method.DeclaringType.Scope.Name == InjectionAssembly &&
        method.DeclaringType.FullName is InjectionSpace + "ServiceCollectionServiceExtensions" or InjectionSpace + "ServiceDescriptor" or
            InjectionSpace + "Extensions.ServiceCollectionDescriptorExtensions" &&
        method.Parameters.Any(p => p.ParameterType.FullName == "System.Type");

    static bool IsDelegate(TypeDefinition type) => type.BaseType?.FullName == "System.MulticastDelegate";

    // What the container may have to make. Not an int, a string or a delegate: those are registered as they are.
    static bool IsClass(TypeReference type) => type is not ArrayType && type.FullName != "System.String" &&
        type.Resolve() is { } definition && !IsDelegate(definition) && !(definition.IsValueType &&
            (definition.IsEnum || definition.Module.Assembly.Name.Name == "System.Private.CoreLib"));

    // Key without the versions: two libraries may be built against two of a third.
    static string Id(TypeReference type) => type switch
    {
        GenericInstanceType generic => Id(generic.ElementType) + "<" + string.Join(",", generic.GenericArguments.Select(Id)) + ">",
        ArrayType array => Id(array.ElementType) + "[" + array.Rank + "]",
        GenericParameter or TypeSpecification => Key(type),
        _ => Found(type) is { } definition ? definition.Module.Assembly.Name.Name + ":" + definition.FullName : Key(type)
    };

    static TypeDefinition? Found(TypeReference type)
    {
        try { return type.Resolve(); }
        catch (AssemblyResolutionException) { return null; }
    }
}
