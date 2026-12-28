// Registrations by Type, open generic ones included:
//
//   services.AddScoped(typeof(IStore<>), typeof(Store<>));
//   class Orders(IStore<Order> store)
//
// The library pairs types at run time, but Store<Order> has to be made by the
// build. So ServiceSearch.cs looks for
//
//   - the open types named with typeof, in the program and in the libraries
//     that use the container (such as one with an AddStores method)
//   - the closed types their code asks for: IStore<Order> above, as a
//     constructor's parameter or in GetRequiredService<IStore<Order>>()
//   - the classes named with typeof in a method that registers by Type
//   - the services named there, or kept in a field: static readonly Type Key
//
// and writes a class whose static constructor tells KnownServices how each is
// made. Every method that registers, builds a provider or asks starts with a
// call that runs it. A program that registers nothing by Type gets none of it.
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

namespace ZeroBitcode;

sealed partial class Reflection
{
    void WriteKnownServices()
    {
        if (InjectionType("KnownServices") == null) return; // SDK 0.28.0's package
        s_given.Add(module.Assembly.Name.Name);
        var (libraries, reaching) = LibrariesWithServices();
        var search = new ServiceSearch([module, .. libraries], reaching);
        if (!search.Any) return;
        var touched = module.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody && m.Body.Instructions.Any(i =>
            i.Operand is MemberReference mentioned && (UsesContainer(mentioned) || search.Mentions(mentioned) ||
            // A library's code isn't rewritten, so before it is called. (Main isn't always
            // first: a static constructor may call it.)
            search.MayReachContainer(mentioned)))).ToHashSet();
        if (module.EntryPoint is { } main) touched.Add(main);
        else touched.UnionWith(module.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody && m.CustomAttributes.Any(a =>
            a.AttributeType.FullName == "System.Runtime.InteropServices.UnmanagedCallersOnlyAttribute")));

        var fill = NewFactory("Services", SystemType("Void"));
        fill.Body.GetILProcessor().Emit(OpCodes.Ret); // the static constructor does it
        var start = new MethodDefinition(".cctor", MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig |
            MethodAttributes.SpecialName | MethodAttributes.RTSpecialName, SystemType("Void"));
        fill.DeclaringType.Methods.Add(start);
        var il = start.Body.GetILProcessor();
        foreach (var type in search.Open.Values)
        {
            EmitType(il, type);
            il.Emit(OpCodes.Ldstr, OpenName(type));
            il.Emit(OpCodes.Ldc_I4, type.GenericParameters.Count);
            il.Emit(type.IsAbstract ? OpCodes.Ldc_I4_0 : OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Call, InjectionMethod("KnownServices", "AddOpen"));
        }
        foreach (var type in search.Closed.Values.Concat(search.Keys.Values).DistinctBy(Id))
        {
            il.Emit(OpCodes.Ldstr, DotnetName(type));
            il.Emit(OpCodes.Call, Generic(InjectionMethod("KnownServices", "AddService"), type));
        }
        var services = search.Closed.Values.Concat(search.Keys.Values).Concat(search.Asked.Values.Select(a => a.Service)).DistinctBy(Id).ToArray();
        foreach (var type in search.Closed.Values.Where(IsClass))
        {
            EmitType(il, type);
            il.Emit(OpCodes.Ldstr, DotnetName(type));
            il.Emit(Disposes(type) ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
            EmitKnownConstructors(il, type);
            il.Emit(OpCodes.Call, InjectionMethod("KnownServices", "AddImplementation"));
            if (type.Resolve().IsAbstract) continue;
            // What it can be registered as.
            foreach (var service in services.Where(s => Fits(type, s)))
            {
                EmitType(il, type);
                EmitType(il, service);
                il.Emit(OpCodes.Call, InjectionMethod("KnownServices", "AddServiceOf"));
            }
        }
        foreach (var (service, classes) in search.Asked.Values)
        {
            il.Emit(OpCodes.Ldstr, DotnetName(service));
            EmitType(il, service.ElementType);
            il.Emit(OpCodes.Call, Generic(InjectionMethod("KnownServices", "AddClosedService"), service));
            foreach (var (open, made, violation) in classes)
            {
                EmitType(il, open);
                // Its type can't be loaded if it breaks a constraint.
                EmitType(il, violation == null ? made : service);
                il.Emit(OpCodes.Ldstr, DotnetName(made));
                il.Emit(violation == null && Disposes(made) ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
                if (violation == null) il.Emit(OpCodes.Ldnull);
                else il.Emit(OpCodes.Ldstr, violation);
                if (violation == null) EmitKnownConstructors(il, made);
                else il.Emit(OpCodes.Ldnull);
                il.Emit(OpCodes.Call, InjectionMethod("KnownServices", "AddClosed"));
            }
        }
        il.Emit(OpCodes.Ret);
        foreach (var method in touched)
            method.Body.GetILProcessor().InsertBefore(method.Body.Instructions[0], Mono.Cecil.Cil.Instruction.Create(OpCodes.Call, fill));
    }

    // The constructors, from a method of their own: each class has its own Create0.
    void EmitKnownConstructors(ILProcessor il, TypeReference type)
    {
        if (type.Resolve().IsAbstract) { il.Emit(OpCodes.Ldnull); return; }
        var create = NewFactory("Known" + knownClasses++,
            new ArrayType(module.ImportReference(InjectionType("ServiceConstructor"))));
        EmitConstructors(create.Body.GetILProcessor(), Constructors(type, false), type);
        create.Body.GetILProcessor().Emit(OpCodes.Ret);
        il.Emit(OpCodes.Call, create);
    }
    int knownClasses;

    // Registering, building a provider and asking all go through its extension methods or types.
    static bool UsesContainer(object? operand) => operand is MethodReference method &&
        (method.DeclaringType.Scope.Name == InjectionAssembly || method.DeclaringType.Name.StartsWith("<ZeroRegister", StringComparison.Ordinal));

    // The libraries that may ask for services: those that use the container, those that use
    // them, and those that know IServiceProvider, which isn't the container's.
    // Reaching: the names of the first two.
    (ModuleDefinition[] Asking, HashSet<string> Reaching) LibrariesWithServices()
    {
        var found = new List<ModuleDefinition>();
        var reaching = new HashSet<string>();
        var seen = new HashSet<string>();
        bool Walk(ModuleDefinition from)
        {
            bool reaches = false;
            foreach (var reference in from.AssemblyReferences)
            {
                if (reference.Name == InjectionAssembly) { reaches = true; continue; }
                if (s_given.Contains(reference.Name) && seen.Add(reference.Name))
                {
                    ModuleDefinition library;
                    // A reference only the compiler knew, that no code is used from.
                    try { library = module.AssemblyResolver.Resolve(reference).MainModule; }
                    catch (AssemblyResolutionException) { continue; }
                    bool uses = Walk(library);
                    if (uses) reaching.Add(reference.Name);
                    if (uses || library.GetTypeReferences().Any(t => t.FullName == "System.IServiceProvider")) found.Add(library);
                }
                reaches |= reaching.Contains(reference.Name);
            }
            return reaches;
        }
        Walk(module);
        return (found.ToArray(), reaching);
    }

    // Type.ToString() of an open type on .NET: IStore`1[T]
    static string OpenName(TypeDefinition type) =>
        type.FullName.Replace('/', '+') + "[" + string.Join(",", type.GenericParameters.Select(p => p.Name)) + "]";

    // What .NET says when the type arguments break a constraint, or null.
    static string? Violation(TypeDefinition open, GenericInstanceType made)
    {
        for (int i = 0; i < open.GenericParameters.Count; i++)
        {
            var parameter = open.GenericParameters[i];
            var argument = made.GenericArguments[i];
            if (!Allowed(parameter, argument, made))
                return $"GenericArguments[{i}], '{DotnetName(argument)}', on '{OpenName(open)}' violates the constraint of type '{parameter.Name}'.";
        }
        return null;
    }

    // A wrong yes would stop the build: the compiler can't load such a type.
    static bool Allowed(GenericParameter parameter, TypeReference argument, GenericInstanceType made)
    {
        bool value = IsValue(argument);
        if (parameter.HasNotNullableValueTypeConstraint) { if (!value || NullableElement(argument) != null) return false; }
        else if (parameter.HasDefaultConstructorConstraint && !value &&
            (argument is ArrayType || argument.Resolve() is not { IsAbstract: false } definition ||
             !definition.Methods.Any(m => m is { IsConstructor: true, IsStatic: false, IsPublic: true } && m.Parameters.Count == 0)))
            return false;
        if (parameter.HasReferenceTypeConstraint && value || IsSpan(argument) && !AllowsSpans(parameter)) return false;
        return parameter.Constraints.All(constraint =>
        {
            var wanted = constraint.ConstraintType;
            if (wanted is IModifierType modified) wanted = modified.ElementType; // unmanaged
            wanted = Close(wanted, made);
            // A Nullable<T> meets no interface constraint, whatever T has.
            return wanted.FullName == "System.Object" || wanted.FullName == "System.ValueType" && value || Id(argument) == Id(wanted) ||
                NullableElement(argument) == null && Fits(argument, wanted);
        });
    }

    static bool IsValue(TypeReference type) => type is not ArrayType && type.Resolve() is { IsValueType: true };

    // Whether a reference to one can be used as the other, without boxing it.
    // class Node : INode<INode<Node>>, with INode<in T>, is an INode<Node> if it is
    // an INode<Node>: asked again while it is being answered, that is a no.
    static bool Fits(TypeReference type, TypeReference wanted)
    {
        string question = Id(type) + " " + Id(wanted);
        if (!s_asked.Add(question)) return false;
        try { return FitsOnce(type, wanted); }
        finally { s_asked.Remove(question); }
    }
    static readonly HashSet<string> s_asked = new();

    static bool FitsOnce(TypeReference type, TypeReference wanted)
    {
        if (Id(type) == Id(wanted) || wanted.FullName == "System.Object") return true;
        if (type is ArrayType array)
        {
            if (wanted is ArrayType other)
                return array.Rank == other.Rank && Convertible(array.ElementType, other.ElementType);
            return wanted.FullName is "System.Array" or "System.ICloneable" or "System.Collections.IList" or
                    "System.Collections.ICollection" or "System.Collections.IEnumerable" ||
                array.IsVector && wanted is GenericInstanceType { ElementType: { Namespace: "System.Collections.Generic", Name:
                    "IList`1" or "ICollection`1" or "IEnumerable`1" or "IReadOnlyList`1" or "IReadOnlyCollection`1" } } list &&
                Convertible(array.ElementType, list.GenericArguments[0]);
        }
        for (var t = type; t != null; t = Definition(t).BaseType is { } parent ? Close(parent, t) : null)
            if (Matches(t, wanted)) return true;
        return Interfaces(type).Any(i => Matches(i, wanted));
    }

    static bool Convertible(TypeReference type, TypeReference wanted) =>
        Id(type) == Id(wanted) || !IsValue(type) && !IsValue(wanted) && Fits(type, wanted);

    // The same type, or the same interface with arguments that vary: IEnumerable<Dog> for IEnumerable<IAnimal>.
    static bool Matches(TypeReference type, TypeReference wanted)
    {
        if (Id(type) == Id(wanted)) return true;
        if (type is not GenericInstanceType from || wanted is not GenericInstanceType to ||
            Id(from.ElementType) != Id(to.ElementType)) return false;
        var parameters = from.ElementType.Resolve().GenericParameters;
        return parameters.Select((p, i) => (p, From: from.GenericArguments[i], To: to.GenericArguments[i])).All(x =>
            Id(x.From) == Id(x.To) || x.p.IsCovariant && Convertible(x.From, x.To) || x.p.IsContravariant && Convertible(x.To, x.From));
    }
}
