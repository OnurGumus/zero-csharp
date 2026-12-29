// What a program registers: Microsoft.Extensions.DependencyInjection's names,
// so the same source builds on .NET, where the package brings Microsoft's.
//
// AddScoped<IOrders, Orders>() needs to know Orders' constructors. .NET reads
// them by reflection. Here the SDK (zero-bitcode, DependencyInjection.cs)
// replaces the call with one to ServiceRegistration.Add, and gives it the
// constructors' parameters and a delegate for each that calls it:
//
//   args => new Orders(args.Get<IDb>(0), args.Get<IClock>(1))
using System;
using System.Collections;
using System.Collections.Generic;

namespace Microsoft.Extensions.DependencyInjection
{
    /// <summary>How long a service lives.</summary>
    public enum ServiceLifetime
    {
        /// <summary>One for the provider.</summary>
        Singleton,
        /// <summary>One for each scope.</summary>
        Scoped,
        /// <summary>A new one each time.</summary>
        Transient
    }

    /// <summary>One registration.</summary>
    public class ServiceDescriptor
    {
        internal readonly ServiceContract? Contract; // knows IEnumerable of the service
        internal readonly ServiceConstructor[]? Constructors;
        internal readonly bool Disposes; // whether what it makes may be IDisposable
        internal readonly string? Mismatch; // the class isn't the service
        readonly string? _implementationName;

        public ServiceDescriptor(Type serviceType, object instance)
        {
            ArgumentNullException.ThrowIfNull(serviceType);
            ArgumentNullException.ThrowIfNull(instance);
            Contract = TypeRegistrations.Used?.Contract(serviceType);
            ServiceType = serviceType;
            ImplementationInstance = instance;
            Mismatch = TypeRegistrations.Used?.Mismatch(serviceType, instance);
        }

        /// <summary>Both types may be open: typeof(IStore&lt;&gt;) and typeof(Store&lt;&gt;).</summary>
        public ServiceDescriptor(Type serviceType, Type implementationType, ServiceLifetime lifetime)
        {
            ArgumentNullException.ThrowIfNull(serviceType);
            ArgumentNullException.ThrowIfNull(implementationType);
            Contract = KnownServices.Types.Contract(serviceType);
            ServiceType = serviceType;
            ImplementationType = implementationType;
            Lifetime = lifetime;
            if (KnownServices.Types.Open(implementationType) is { } open)
            {
                _implementationName = open.Name;
                return;
            }
            // .NET reads the constructors from any Type. Here the build must
            // have seen which class it is.
            KnownClass known = KnownServices.Implementation(implementationType)
                ?? throw new InvalidOperationException("The build doesn't know the constructors of the class registered for '"
                    + ServiceName + "'. Write its typeof(...) in the method that registers it.");
            _implementationName = known.Name;
            Disposes = known.Disposes;
            Constructors = known.Constructors;
            if (Constructors != null && Contract != null && !known.Services.Contains(serviceType))
                Mismatch = NotConvertible(known.Name, ServiceName);
        }

        internal static string NotConvertible(string implementation, string service) =>
            "Implementation type '" + implementation + "' can't be converted to service type '" + service + "'";

        public static ServiceDescriptor Describe(Type serviceType, Type implementationType, ServiceLifetime lifetime) =>
            new(serviceType, implementationType, lifetime);
        public static ServiceDescriptor Describe(Type serviceType, Func<IServiceProvider, object> implementationFactory,
            ServiceLifetime lifetime) => new(serviceType, implementationFactory, lifetime);
        public static ServiceDescriptor Singleton(Type service, Type implementationType) =>
            new(service, implementationType, ServiceLifetime.Singleton);
        public static ServiceDescriptor Singleton(Type serviceType, object implementationInstance) =>
            new(serviceType, implementationInstance);
        public static ServiceDescriptor Singleton(Type serviceType, Func<IServiceProvider, object> implementationFactory) =>
            new(serviceType, implementationFactory, ServiceLifetime.Singleton);
        public static ServiceDescriptor Scoped(Type service, Func<IServiceProvider, object> implementationFactory) =>
            new(service, implementationFactory, ServiceLifetime.Scoped);
        public static ServiceDescriptor Transient(Type service, Func<IServiceProvider, object> implementationFactory) =>
            new(service, implementationFactory, ServiceLifetime.Transient);
        public static ServiceDescriptor Scoped(Type service, Type implementationType) =>
            new(service, implementationType, ServiceLifetime.Scoped);
        public static ServiceDescriptor Transient(Type service, Type implementationType) =>
            new(service, implementationType, ServiceLifetime.Transient);

        public ServiceDescriptor(Type serviceType, Func<IServiceProvider, object> factory, ServiceLifetime lifetime)
        {
            ArgumentNullException.ThrowIfNull(serviceType);
            ArgumentNullException.ThrowIfNull(factory);
            Contract = TypeRegistrations.Used?.Contract(serviceType);
            ServiceType = serviceType;
            ImplementationFactory = factory;
            Lifetime = lifetime;
            Disposes = true;
        }

        internal ServiceDescriptor(ServiceContract contract, object instance)
            : this(contract.Element, instance) => Contract = contract;

        internal ServiceDescriptor(ServiceContract contract, Func<IServiceProvider, object> factory, ServiceLifetime lifetime)
            : this(contract.Element, factory, lifetime) => Contract = contract;

        internal ServiceDescriptor(ServiceContract contract, ServiceLifetime lifetime, Type implementation,
            string name, bool disposes, ServiceConstructor[] constructors)
        {
            Contract = contract;
            ServiceType = contract.Element;
            ImplementationType = implementation;
            Lifetime = lifetime;
            Constructors = constructors;
            Disposes = disposes;
            _implementationName = name;
        }

        public ServiceLifetime Lifetime { get; }
        public Type ServiceType { get; }
        public Type? ImplementationType { get; }
        public object? ImplementationInstance { get; }
        public Func<IServiceProvider, object>? ImplementationFactory { get; }

        internal string ServiceName => Contract?.Name ?? TypeRegistrations.Used?.Open(ServiceType)?.Name ?? "type";
        internal string ImplementationName => _implementationName ?? ServiceName;

        public override string ToString()
        {
            string text = "ServiceType: " + ServiceName + " Lifetime: " + LifetimeName + " ";
            if (ImplementationType != null) return text + "ImplementationType: " + ImplementationName;
            return text + (ImplementationFactory != null ? "ImplementationFactory: " : "ImplementationInstance: ")
                + ServiceName;
        }

        string LifetimeName => Lifetime switch
        {
            ServiceLifetime.Singleton => "Singleton",
            ServiceLifetime.Scoped => "Scoped",
            _ => "Transient"
        };
    }

    /// <summary>The registrations a provider is built from.</summary>
    public interface IServiceCollection : IList<ServiceDescriptor> { }

    public class ServiceCollection : IServiceCollection
    {
        readonly List<ServiceDescriptor> _items = new();

        public int Count => _items.Count;
        public bool IsReadOnly => false;
        public ServiceDescriptor this[int index] { get => _items[index]; set => _items[index] = value; }
        public void Clear() => _items.Clear();
        public bool Contains(ServiceDescriptor item) => IndexOf(item) >= 0;
        public void CopyTo(ServiceDescriptor[] array, int arrayIndex) => _items.CopyTo(array, arrayIndex);
        public bool Remove(ServiceDescriptor item)
        {
            int index = IndexOf(item);
            if (index >= 0) _items.RemoveAt(index);
            return index >= 0;
        }
        public IEnumerator<ServiceDescriptor> GetEnumerator() => _items.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        void ICollection<ServiceDescriptor>.Add(ServiceDescriptor item) => _items.Add(item);
        public int IndexOf(ServiceDescriptor item)
        {
            for (int i = 0; i < _items.Count; i++)
                if (ReferenceEquals(_items[i], item)) return i;
            return -1;
        }
        public void Insert(int index, ServiceDescriptor item) => _items.Insert(index, item);
        public void RemoveAt(int index) => _items.RemoveAt(index);
    }

    public static class ServiceCollectionServiceExtensions
    {
        // The SDK replaces every call to one of these with a closed type.
        static Exception NotBuilt() => new NotSupportedException(
            "Register by type in the program itself, with types that are known at build time.");

        public static IServiceCollection AddSingleton<TService, TImplementation>(this IServiceCollection services)
            where TService : class where TImplementation : class, TService => throw NotBuilt();
        public static IServiceCollection AddScoped<TService, TImplementation>(this IServiceCollection services)
            where TService : class where TImplementation : class, TService => throw NotBuilt();
        public static IServiceCollection AddTransient<TService, TImplementation>(this IServiceCollection services)
            where TService : class where TImplementation : class, TService => throw NotBuilt();
        public static IServiceCollection AddSingleton<TService>(this IServiceCollection services)
            where TService : class => throw NotBuilt();
        public static IServiceCollection AddScoped<TService>(this IServiceCollection services)
            where TService : class => throw NotBuilt();
        public static IServiceCollection AddTransient<TService>(this IServiceCollection services)
            where TService : class => throw NotBuilt();

        public static IServiceCollection AddSingleton<TService>(this IServiceCollection services,
            Func<IServiceProvider, TService> implementationFactory) where TService : class =>
            Add<TService>(services, implementationFactory, ServiceLifetime.Singleton);
        public static IServiceCollection AddScoped<TService>(this IServiceCollection services,
            Func<IServiceProvider, TService> implementationFactory) where TService : class =>
            Add<TService>(services, implementationFactory, ServiceLifetime.Scoped);
        public static IServiceCollection AddTransient<TService>(this IServiceCollection services,
            Func<IServiceProvider, TService> implementationFactory) where TService : class =>
            Add<TService>(services, implementationFactory, ServiceLifetime.Transient);

        public static IServiceCollection AddSingleton<TService, TImplementation>(this IServiceCollection services,
            Func<IServiceProvider, TImplementation> implementationFactory)
            where TService : class where TImplementation : class, TService =>
            Add<TService>(services, implementationFactory, ServiceLifetime.Singleton);
        public static IServiceCollection AddScoped<TService, TImplementation>(this IServiceCollection services,
            Func<IServiceProvider, TImplementation> implementationFactory)
            where TService : class where TImplementation : class, TService =>
            Add<TService>(services, implementationFactory, ServiceLifetime.Scoped);
        public static IServiceCollection AddTransient<TService, TImplementation>(this IServiceCollection services,
            Func<IServiceProvider, TImplementation> implementationFactory)
            where TService : class where TImplementation : class, TService =>
            Add<TService>(services, implementationFactory, ServiceLifetime.Transient);

        public static IServiceCollection AddSingleton<TService>(this IServiceCollection services,
            TService implementationInstance) where TService : class
        {
            ArgumentNullException.ThrowIfNull(services);
            ArgumentNullException.ThrowIfNull(implementationInstance);
            services.Add(new ServiceDescriptor(ServiceContract.Of<TService>(), implementationInstance));
            return services;
        }

        public static IServiceCollection AddSingleton(this IServiceCollection services, Type serviceType, Type implementationType) =>
            Add(services, serviceType, implementationType, ServiceLifetime.Singleton);
        public static IServiceCollection AddSingleton(this IServiceCollection services, Type serviceType) =>
            Add(services, serviceType, serviceType, ServiceLifetime.Singleton);
        public static IServiceCollection AddSingleton(this IServiceCollection services, Type serviceType,
            Func<IServiceProvider, object> implementationFactory)
        {
            ArgumentNullException.ThrowIfNull(services);
            services.Add(new ServiceDescriptor(serviceType, implementationFactory, ServiceLifetime.Singleton));
            return services;
        }
        public static IServiceCollection AddScoped(this IServiceCollection services, Type serviceType, Type implementationType) =>
            Add(services, serviceType, implementationType, ServiceLifetime.Scoped);
        public static IServiceCollection AddScoped(this IServiceCollection services, Type serviceType) =>
            Add(services, serviceType, serviceType, ServiceLifetime.Scoped);
        public static IServiceCollection AddScoped(this IServiceCollection services, Type serviceType,
            Func<IServiceProvider, object> implementationFactory)
        {
            ArgumentNullException.ThrowIfNull(services);
            services.Add(new ServiceDescriptor(serviceType, implementationFactory, ServiceLifetime.Scoped));
            return services;
        }
        public static IServiceCollection AddTransient(this IServiceCollection services, Type serviceType, Type implementationType) =>
            Add(services, serviceType, implementationType, ServiceLifetime.Transient);
        public static IServiceCollection AddTransient(this IServiceCollection services, Type serviceType) =>
            Add(services, serviceType, serviceType, ServiceLifetime.Transient);
        public static IServiceCollection AddTransient(this IServiceCollection services, Type serviceType,
            Func<IServiceProvider, object> implementationFactory)
        {
            ArgumentNullException.ThrowIfNull(services);
            services.Add(new ServiceDescriptor(serviceType, implementationFactory, ServiceLifetime.Transient));
            return services;
        }

        public static IServiceCollection AddSingleton(this IServiceCollection services, Type serviceType, object implementationInstance)
        {
            ArgumentNullException.ThrowIfNull(services);
            services.Add(new ServiceDescriptor(serviceType, implementationInstance));
            return services;
        }

        static IServiceCollection Add(IServiceCollection services, Type serviceType, Type implementationType,
            ServiceLifetime lifetime)
        {
            ArgumentNullException.ThrowIfNull(services);
            services.Add(new ServiceDescriptor(serviceType, implementationType, lifetime));
            return services;
        }

        static IServiceCollection Add<TService>(IServiceCollection services,
            Func<IServiceProvider, object> factory, ServiceLifetime lifetime)
        {
            ArgumentNullException.ThrowIfNull(services);
            ArgumentNullException.ThrowIfNull(factory);
            services.Add(new ServiceDescriptor(ServiceContract.Of<TService>(), factory, lifetime));
            return services;
        }
    }

    /// <summary>
    /// A service type and how to make an array of it, which needs the type at
    /// build time. Made by a static constructor, so one per type for good.
    /// </summary>
    public abstract class ServiceContract
    {
        internal readonly Type Element;
        internal readonly Type Enumerable;
        internal ServiceContract? Items; // T's, if this is IEnumerable<T>'s and the program asks for it
        internal string? Name; // zero mode's Type has no name: the SDK gives it

        internal ServiceContract(Type element, Type enumerable)
        {
            Element = element;
            Enumerable = enumerable;
        }

        internal abstract object Collect(ServiceScopeState scope, Service[] items);

        public static ServiceContract Of<T>() => ServiceContract<T>.Instance;

        /// <summary>
        /// T as .NET's Type.ToString() has it, once the program registers T or
        /// asks for it. Otherwise null: Type has no name in zero mode.
        /// </summary>
        public static string? NameOf<T>() => ServiceContract<T>.Instance.Name;

        /// <summary>The SDK calls this before each generic call of the program.</summary>
        public static void Named<T>(string name) => ServiceContract<T>.Instance.Name = name;

        /// <summary>The same before a call that asks for an IEnumerable of T.</summary>
        public static void NamedItems<T>(string? name)
        {
            ServiceContract items = ServiceContract<T>.Instance;
            if (name != null) items.Name = name; // unknown in a generic method
            ServiceContract<IEnumerable<T>>.Instance.Items = items;
        }

        /// <summary>
        /// The SDK calls this before a delegate just made is kept in closure:
        /// not if it is in a scope's memory, and closure isn't. Never in an
        /// arena of the program's: an object scope opened there after closure
        /// was made frees the delegate sooner.
        /// </summary>
        public static bool KeepsDelegate(object closure)
        {
            Arena.AllocatorSetting current = Arena.CurrentAllocator();
            if (ServiceScopeState.Same(current, default)) return true; // nothing frees the heap
            Arena memory = Arena.Of(current);
            if (!Arena.TemporaryPool.Owns(memory)) return false;
            // SAFETY: only the address is used.
            unsafe { return memory.IsLive((void*)System.Runtime.CompilerServices.Unsafe.As<object, nint>(ref closure)); }
        }

        /// <summary>
        /// The same in a factory, whose delegates are used by many scopes:
        /// only on the heap. An arena may free it before closure, even if
        /// both are in it: an object scope opened between them ends sooner.
        /// </summary>
        public static bool KeepsFactoryDelegate(object closure)
        {
            if (!ServiceScopeState.Same(Arena.CurrentAllocator(), default)) return false;
            // Threads can run a transient's factory at once: they must not
            // see the delegate before what is in it.
            System.Threading.Interlocked.MemoryBarrier();
            return true;
        }
    }

    sealed class ServiceContract<T> : ServiceContract
    {
        internal static readonly ServiceContract Instance = new ServiceContract<T>();

        ServiceContract() : base(typeof(T), typeof(IEnumerable<T>)) { }

        internal override object Collect(ServiceScopeState scope, Service[] items)
        {
            var result = new T[items.Length];
            // Not into the array itself, which refuses an IShow<object> as an IShow<string>.
            Span<T> places = result;
            for (int i = 0; i < items.Length; i++)
                places[i] = System.Runtime.TypeCast.To<T>(scope.Resolve(items[i]));
            return result;
        }
    }

    /// <summary>One constructor parameter, written by the SDK.</summary>
    public sealed class ServiceParameter(Type type, string name, bool optional, ServiceContract? items)
    {
        internal readonly Type Type = type;
        internal readonly string Name = name;
        internal readonly bool Optional = optional;
        internal readonly ServiceContract? Items = items; // T's, for an IEnumerable<T>
    }

    /// <summary>One public constructor, written by the SDK.</summary>
    public sealed class ServiceConstructor(ServiceParameter[] parameters, Func<ServiceArguments, object> create)
    {
        internal readonly ServiceParameter[] Parameters = parameters;
        internal readonly Func<ServiceArguments, object> Create = create;
    }

    /// <summary>What a constructor is called with.</summary>
    public readonly struct ServiceArguments
    {
        readonly ServiceScopeState _scope;
        readonly Service?[] _services;

        internal ServiceArguments(ServiceScopeState scope, Service?[] services)
        {
            _scope = scope;
            _services = services;
        }

        public T Get<T>(int index)
        {
            object? value = _scope.Resolve(_services[index]!);
            return value == null ? default! : System.Runtime.TypeCast.To<T>(value);
        }

        public T GetOr<T>(int index, T fallback) => _services[index] == null ? fallback : Get<T>(index);
    }

    public static class ServiceRegistration
    {
        /// <summary>What AddSingleton, AddScoped, AddTransient and their TryAdd forms become.</summary>
        public static IServiceCollection Add<TService>(IServiceCollection services, ServiceLifetime lifetime,
            bool onlyIfMissing, string serviceName, Type implementation, string implementationName, bool disposes,
            ServiceConstructor[] constructors)
        {
            ArgumentNullException.ThrowIfNull(services);
            ServiceContract contract = ServiceContract.Of<TService>();
            contract.Name = serviceName;
            var descriptor = new ServiceDescriptor(contract, lifetime, implementation, implementationName,
                disposes, constructors);
            if (onlyIfMissing) Extensions.ServiceCollectionDescriptorExtensions.TryAdd(services, descriptor);
            else services.Add(descriptor);
            return services;
        }
    }
}

namespace Microsoft.Extensions.DependencyInjection.Extensions
{
    public static class ServiceCollectionDescriptorExtensions
    {
        static Exception NotBuilt() => new NotSupportedException(
            "Register by type in the program itself, with types that are known at build time.");

        public static void TryAddSingleton<TService, TImplementation>(this IServiceCollection collection)
            where TService : class where TImplementation : class, TService => throw NotBuilt();
        public static void TryAddScoped<TService, TImplementation>(this IServiceCollection collection)
            where TService : class where TImplementation : class, TService => throw NotBuilt();
        public static void TryAddTransient<TService, TImplementation>(this IServiceCollection collection)
            where TService : class where TImplementation : class, TService => throw NotBuilt();
        public static void TryAddSingleton<TService>(this IServiceCollection collection)
            where TService : class => throw NotBuilt();
        public static void TryAddScoped<TService>(this IServiceCollection collection)
            where TService : class => throw NotBuilt();
        public static void TryAddTransient<TService>(this IServiceCollection collection)
            where TService : class => throw NotBuilt();

        public static void TryAddSingleton<TService>(this IServiceCollection collection, TService instance)
            where TService : class
        {
            ArgumentNullException.ThrowIfNull(collection);
            ArgumentNullException.ThrowIfNull(instance);
            TryAdd(collection, new ServiceDescriptor(ServiceContract.Of<TService>(), instance));
        }

        public static void TryAddSingleton<TService>(this IServiceCollection collection,
            Func<IServiceProvider, TService> implementationFactory) where TService : class =>
            TryAdd<TService>(collection, implementationFactory, ServiceLifetime.Singleton);
        public static void TryAddScoped<TService>(this IServiceCollection collection,
            Func<IServiceProvider, TService> implementationFactory) where TService : class =>
            TryAdd<TService>(collection, implementationFactory, ServiceLifetime.Scoped);
        public static void TryAddTransient<TService>(this IServiceCollection collection,
            Func<IServiceProvider, TService> implementationFactory) where TService : class =>
            TryAdd<TService>(collection, implementationFactory, ServiceLifetime.Transient);

        public static void TryAddSingleton(this IServiceCollection collection, Type service, Type implementationType) =>
            TryAdd(collection, new ServiceDescriptor(service, implementationType, ServiceLifetime.Singleton));
        public static void TryAddSingleton(this IServiceCollection collection, Type service) =>
            TryAdd(collection, new ServiceDescriptor(service, service, ServiceLifetime.Singleton));
        public static void TryAddSingleton(this IServiceCollection collection, Type service,
            Func<IServiceProvider, object> implementationFactory) =>
            TryAdd(collection, new ServiceDescriptor(service, implementationFactory, ServiceLifetime.Singleton));
        public static void TryAddScoped(this IServiceCollection collection, Type service, Type implementationType) =>
            TryAdd(collection, new ServiceDescriptor(service, implementationType, ServiceLifetime.Scoped));
        public static void TryAddScoped(this IServiceCollection collection, Type service) =>
            TryAdd(collection, new ServiceDescriptor(service, service, ServiceLifetime.Scoped));
        public static void TryAddScoped(this IServiceCollection collection, Type service,
            Func<IServiceProvider, object> implementationFactory) =>
            TryAdd(collection, new ServiceDescriptor(service, implementationFactory, ServiceLifetime.Scoped));
        public static void TryAddTransient(this IServiceCollection collection, Type service, Type implementationType) =>
            TryAdd(collection, new ServiceDescriptor(service, implementationType, ServiceLifetime.Transient));
        public static void TryAddTransient(this IServiceCollection collection, Type service) =>
            TryAdd(collection, new ServiceDescriptor(service, service, ServiceLifetime.Transient));
        public static void TryAddTransient(this IServiceCollection collection, Type service,
            Func<IServiceProvider, object> implementationFactory) =>
            TryAdd(collection, new ServiceDescriptor(service, implementationFactory, ServiceLifetime.Transient));

        static void TryAdd<TService>(IServiceCollection collection, Func<IServiceProvider, object> factory,
            ServiceLifetime lifetime)
        {
            ArgumentNullException.ThrowIfNull(collection);
            ArgumentNullException.ThrowIfNull(factory);
            TryAdd(collection, new ServiceDescriptor(ServiceContract.Of<TService>(), factory, lifetime));
        }

        public static IServiceCollection Add(this IServiceCollection collection, ServiceDescriptor descriptor)
        {
            ArgumentNullException.ThrowIfNull(collection);
            ArgumentNullException.ThrowIfNull(descriptor);
            ((ICollection<ServiceDescriptor>)collection).Add(descriptor);
            return collection;
        }

        public static void TryAdd(this IServiceCollection collection, ServiceDescriptor descriptor)
        {
            ArgumentNullException.ThrowIfNull(collection);
            ArgumentNullException.ThrowIfNull(descriptor);
            for (int i = 0; i < collection.Count; i++)
                if (collection[i].ServiceType == descriptor.ServiceType) return;
            collection.Add(descriptor);
        }
    }
}
