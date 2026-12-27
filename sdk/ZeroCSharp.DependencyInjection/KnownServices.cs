// Registrations by Type: AddScoped(typeof(IStore), typeof(Store)), and open
// generic ones, AddScoped(typeof(IStore<>), typeof(Store<>)).
//
// .NET makes Store<Order> when somebody asks for IStore<Order>. Here every
// type is made by the build, so the SDK (zero-bitcode, OpenServices.cs) looks
// for the open types the program and its libraries name, and for each closed
// service the program asks for. It writes one class that tells this one how
// each of those is made, and calls it before the program can need it:
//
//   IStore<>  +  IStore<Order> asked for  ->  a => new Store<Order>(a.Get<IDb>(0))
//
// Whether an open type is registered, and with what lifetime, is only known
// at run time: ServiceProvider puts the two together.
using System;
using System.Collections.Generic;

namespace Microsoft.Extensions.DependencyInjection
{
    /// <summary>A closed service that registrations of open types may provide.</summary>
    sealed class ClosedService(ServiceContract contract, Type open)
    {
        internal readonly ServiceContract Contract = contract;
        internal readonly Type Open = open;
        internal readonly List<KnownClass> Implementations = new();
    }

    /// <summary>A class the container can create, as the build saw it.</summary>
    sealed class KnownClass
    {
        internal Type Type = null!;
        internal Type? Open;              // Store<> of Store<Order>
        internal string Name = "type";
        internal string? Violation;       // of the open class's constraints: it can't be made
        internal bool Disposes;
        internal ServiceConstructor[]? Constructors; // null if it is abstract
        internal readonly List<Type> Services = new();  // those it can be registered as
    }

    sealed class OpenType(string name, int arity, bool canMake)
    {
        internal readonly string Name = name;
        internal readonly int Arity = arity;
        internal readonly bool CanMake = canMake; // not an interface or abstract
    }

    /// <summary>
    /// What a provider asks about registrations by Type. Only KnownServices
    /// makes one, so a program without such registrations gets no code or
    /// tables for them.
    /// </summary>
    abstract class TypeRegistrations
    {
        internal static TypeRegistrations? Used;

        internal abstract ServiceContract? Contract(Type service);
        internal abstract OpenType? Open(Type type);
        /// <summary>What is wrong with the object as this service, or null.</summary>
        internal abstract string? Mismatch(Type service, object instance);
        internal abstract bool IsOpen(ServiceDescriptor descriptor);
        internal abstract void AddClosed(ServiceProvider provider, List<Service> open, List<Service> offered, ref int slots);
    }

    sealed class KnownTypes : TypeRegistrations
    {
        internal readonly Dictionary<Type, ServiceContract> Contracts = new();
        internal readonly Dictionary<Type, Func<object, bool>> Tests = new(); // x is IStore
        internal readonly Dictionary<Type, KnownClass> Implementations = new();
        internal readonly Dictionary<Type, OpenType> OpenTypes = new();
        internal readonly List<ClosedService> Closed = new();

        internal override ServiceContract? Contract(Type service) =>
            Contracts.TryGetValue(service, out ServiceContract? contract) ? contract : null;

        internal override OpenType? Open(Type type) =>
            OpenTypes.TryGetValue(type, out OpenType? open) ? open : null;

        internal override string? Mismatch(Type service, object instance)
        {
            if (!Tests.TryGetValue(service, out Func<object, bool>? test) || test(instance)) return null;
            // Its class has a name here only if typeof(...) of it is where services are registered.
            string name = Implementations.TryGetValue(instance.GetType(), out KnownClass? known)
                ? "Constant value of type '" + known.Name + "'" : "Constant value of another type";
            return name + " can't be converted to service type '" + Contracts[service].Name + "'";
        }

        internal override bool IsOpen(ServiceDescriptor descriptor) => ServiceProvider.IsOpen(descriptor, this);

        internal override void AddClosed(ServiceProvider provider, List<Service> open, List<Service> offered, ref int slots)
        {
            foreach (ClosedService closed in Closed) provider.AddClosed(closed, open, offered, ref slots);
        }
    }

    /// <summary>What the SDK's class fills in, once, from a static constructor.</summary>
    public static class KnownServices
    {
        internal static readonly KnownTypes Types;

        // Static constructors allocate on the heap, whatever scope is open.
        static KnownServices() => TypeRegistrations.Used = Types = new KnownTypes();

        internal static KnownClass? Implementation(Type type) =>
            Types.Implementations.TryGetValue(type, out KnownClass? known) ? known : null;

        /// <summary>typeof(IStore&lt;&gt;) is in the program.</summary>
        public static void AddOpen(Type type, string name, int arity, bool canMake) =>
            Types.OpenTypes[type] = new OpenType(name, arity, canMake);

        /// <summary>typeof(IStore) is in a method that registers services, or kept in a field.</summary>
        public static void AddService<T>(string name)
        {
            ServiceContract contract = ServiceContract.Of<T>();
            contract.Name = name;
            Types.Contracts[typeof(T)] = contract;
            Types.Tests[typeof(T)] = new Func<object, bool>(Is<T>);
        }
        static bool Is<T>(object instance) => instance is T;

        /// <summary>typeof(Store) is in a method that registers services.</summary>
        public static void AddImplementation(Type type, string name, bool disposes, ServiceConstructor[]? constructors) =>
            Types.Implementations[type] = new KnownClass
            {
                Type = type, Name = name, Disposes = disposes, Constructors = constructors
            };

        /// <summary>The class, added before, can be registered as this service.</summary>
        public static void AddServiceOf(Type type, Type service) => Types.Implementations[type].Services.Add(service);

        /// <summary>T is asked for, and open is its open type. AddClosed follows for each class that could be it.</summary>
        public static void AddClosedService<T>(string name, Type open)
        {
            AddService<T>(name);
            Types.Closed.Add(new ClosedService(ServiceContract.Of<T>(), open));
        }

        /// <summary>A class for the closed service added last.</summary>
        public static void AddClosed(Type open, Type type, string name, bool disposes, string? violation,
            ServiceConstructor[]? constructors) =>
            Types.Closed[Types.Closed.Count - 1].Implementations.Add(new KnownClass
            {
                Open = open, Type = type, Name = name, Disposes = disposes, Violation = violation,
                Constructors = constructors
            });
    }
}
