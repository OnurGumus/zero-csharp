// The container. Where things live, which is the point of having it here:
//
//   singletons        where the provider was built: the heap, or the object
//                     scope open around BuildServiceProvider
//   scoped services   in the scope's own memory, freed by its Dispose
//   transients        with the object that asked for them; asked for directly,
//                     in the object scope open at the call, or with none open
//                     (or if they are IDisposable) in the DI scope's memory
//
//   provider ---- singletons, plans, a pool of scope records
//     |
//     +-- scope 1 --- [ IOrders, IDb, lists ... ]   freed together
//     +-- scope 2 --- [ ... ]
//
// A generated finally disposes a scope on both paths. If a throw
// bypasses disposal, Catch.Tracker.ClosesScope ensures its services are
// disposed, then the exception is copied out, then the memory goes.
//
// A Catch.Run also closes the files opened inside it. Those a service's
// constructor opened belong to the service, which outlives the Catch.Run
// that happened to ask first: each constructor gets a Catch.Run of its own,
// which lets go of them if it succeeds (Catch.Tracker.KeepOpened).
using System;
using System.Collections.Generic;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Threading;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("ZeroCSharp.Extensions.Options")]

namespace Microsoft.Extensions.DependencyInjection
{
    public class ServiceProviderOptions
    {
        /// <summary>Refuse a scoped service outside a scope or inside a singleton.</summary>
        public bool ValidateScopes { get; set; }
        /// <summary>Check in BuildServiceProvider that every service can be made.</summary>
        public bool ValidateOnBuild { get; set; }
    }

    public interface IServiceScope : IDisposable
    {
        IServiceProvider ServiceProvider { get; }
    }

    // .NET's returns IServiceScope. A box for each scope would have no owner
    // to free it, so this returns the struct. `var` hides the difference.
    public interface IServiceScopeFactory
    {
        ServiceScope CreateScope();
    }

    /// <summary>An open scope. Copies share it, and only the first Dispose counts.</summary>
    public readonly struct ServiceScope : IServiceScope
    {
        readonly ScopeRecord _record;
        readonly int _generation;

        // Keep the original ticket, including its generation. Looking it
        // up through State on a copied, closed scope could read freed memory.
        readonly Catch.Ticket _ticket;

        internal ServiceScope(ScopeRecord record, Catch.Ticket ticket)
        {
            _record = record;
            _generation = record.Generation;
            _ticket = ticket;
        }

        /// <summary>Used by the native compiler for a local that outlives its try.</summary>
        public static void RetainForHandler<T>(ref T value, int levels)
        {
            // Do not box an arbitrary T each time a generic local is written.
            // SAFETY: each reinterpretation is guarded by the exact type or
            // by a reference type that can hold a boxed ServiceScope.
            if (typeof(T) == typeof(ServiceScope))
                Catch.RetainScope(Unsafe.As<T, ServiceScope>(ref value)._ticket, levels);
            else if (typeof(T) == typeof(ServiceScope?))
            {
                if (Unsafe.As<T, ServiceScope?>(ref value) is ServiceScope scope)
                    Catch.RetainScope(scope._ticket, levels);
            }
            else if (typeof(T) == typeof(object) || typeof(T) == typeof(IServiceScope) ||
                typeof(T) == typeof(IDisposable) || typeof(T) == typeof(ValueType))
            {
                if (Unsafe.As<T, object>(ref value) is ServiceScope scope)
                    Catch.RetainScope(scope._ticket, levels);
            }
        }

        public IServiceProvider ServiceProvider =>
            _record != null && Volatile.Read(ref _record.Generation) == _generation
                ? _record.State! : throw ServiceScopeState.Disposed();

        public void Dispose() => _record?.BeginClose(_generation)?.Close();
    }

    // Outlives the scope's memory, so that a scope disposed twice can tell.
    // The provider reuses them: as many as there were scopes open at once.
    sealed class ScopeRecord
    {
        internal ServiceScopeState? State;
        internal ScopeRecord? NextFree;
        internal int Generation; // even while the scope is open or the record is free
        int _closed;             // the generation whose closing is over
        nint _closer, _closerThread; // who holds _closing: a fiber, or a thread outside its fibers
        internal bool KeepsMemory;   // the closer frees it, although a Catch.Run took the scope
        readonly Lock _closing = new(); // held meanwhile, for others to wait on

        // The state for the one caller that may close it, which calls
        // EndClose when it's done with the state. Null for the others: the
        // memory may be gone, or serve the next scope. So who comes late
        // must not touch the lock either: only this exchange decides.
        internal ServiceScopeState? BeginClose(int generation)
        {
            if (Interlocked.CompareExchange(ref Generation, generation + 1, generation) != generation) return null;
            _closing.Enter();
            _closerThread = LockOwner.ThisThread;
            Volatile.Write(ref _closer, LockOwner.Current);
            return State;
        }

        internal void EndClose()
        {
            Volatile.Write(ref _closer, 0);
            Volatile.Write(ref _closed, Generation);
            _closing.Exit();
        }

        // For a Catch.Run about to free the memory another thread or fiber
        // is closing the scope in. False if that one can't go on before this
        // one does: one is a fiber of this thread, and the other the code
        // outside the fibers, which runs them.
        internal bool WaitClosed(int generation)
        {
            while (Volatile.Read(ref _closed) != generation + 1)
            {
                nint closer = Volatile.Read(ref _closer), thread = LockOwner.ThisThread;
                if (closer != 0 && _closerThread == thread && (closer == thread || LockOwner.Current == thread || LockOwner.Current == closer)) return false;
                _closing.Enter();
                _closing.Exit();
                // It has decided to close, but isn't in the lock yet.
                if (Volatile.Read(ref _closed) != generation + 1) LockOwner.WaitATurn(0, 0, long.MaxValue);
            }
            return true;
        }
    }

    enum ServiceKind : byte { Instance, Factory, Constructor, Items, Provider, ScopeFactory }

    // One registration in one provider, with its plan once somebody asks.
    sealed class Service
    {
        internal Type Type = null!;
        internal string Name = "type";
        internal ServiceDescriptor? Descriptor;
        internal ServiceKind Kind;
        internal ServiceLifetime Lifetime;
        internal Service? Earlier;        // registered before it for the same type
        internal Service? Last;           // the end of that chain, if this isn't: see AddClosed
        internal int Order;               // of its registration
        internal string? Violation;       // why the class can't be this service
        internal bool Omitted;            // it breaks a constraint: lists do without it, as in .NET
        internal int Slot;                // in ServiceScopeState._instances, if scoped
        internal object? Instance;        // a singleton's
        internal ServiceContract? Contract;
        internal Service?[] Needs = [];   // constructor arguments, or the items
        internal Func<ServiceArguments, object>? Create;
        internal Service? Scoped;         // a scoped service it reaches, itself included
        internal int Planned;
        internal Service? AskedBy;        // while both are being planned, under the provider's lock
        internal bool Disposes;
        internal Lock? Making;            // while the root makes it, if the provider is on the heap
    }

    // A provider's own services, or a scope's: what a factory is given.
    sealed class ServiceScopeState : IServiceProvider
    {
        internal readonly ServiceProvider Root;
        readonly Arena.AllocatorSetting _home;
        readonly Arena _memory;           // a scope's; unused in the root
        readonly bool _isRoot;
        readonly Lock _gate;
        readonly bool _serial;            // one constructor at a time: _home is an arena
        int _generation;                  // the record's
        readonly object?[] _instances;
        readonly List<object> _disposables = new();
        HashSet<object>? _listed;         // the same, once a factory has made one of many
        ScopeRecord? _record;             // null in the root
        Catch.Ticket _ticket;
        readonly Action _disposeRest;
        List<string>? _errors;            // of the services' Dispose
        bool _closed;

        // The current allocator is the new state's home.
        internal ServiceScopeState(ServiceProvider root, int slots, Arena memory, bool isRoot, Lock gate)
        {
            Root = root;
            _gate = gate;
            _home = Arena.CurrentAllocator();
            _memory = memory;
            _isRoot = isRoot;
            _serial = !Same(_home, default);
            _instances = new object?[slots];
            _disposeRest = DisposeRest;
        }

        internal static ObjectDisposedException Disposed() => new("IServiceProvider");

        public object? GetService(Type serviceType)
        {
            ArgumentNullException.ThrowIfNull(serviceType);
            Service? service = Root.Find(serviceType, null);
            return service == null ? CheckOpen() : ResolveAsked(service);
        }

        // T is IEnumerable<items' type>.
        internal object? GetItems(Type serviceType, ServiceContract items) =>
            ResolveAsked(Root.Find(serviceType, items)!);

        object? CheckOpen() => Volatile.Read(ref _closed) || Root.Closed ? throw Disposed() : null;

        // From the program, not from another service's constructor.
        internal object? ResolveAsked(Service service)
        {
            CheckOpen();
            Root.Plan(service);
            if (_isRoot && Root.ValidateScopes && service.Scoped != null)
                throw new InvalidOperationException(service.Scoped == service
                    ? "Cannot resolve scoped service '" + service.Name + "' from root provider."
                    : "Cannot resolve '" + service.Name + "' from root provider because it requires scoped service '"
                        + service.Scoped.Name + "'.");
            return Resolve(service);
        }

        // In place of a service whose factory returned null: it isn't asked again.
        static readonly object s_null = new();

        static object? Kept(object found) => ReferenceEquals(found, s_null) ? null : found;

        internal object? Resolve(Service service)
        {
            switch (service.Kind)
            {
                case ServiceKind.Instance: return service.Instance;
                case ServiceKind.Provider: return this;
                case ServiceKind.ScopeFactory: return Root;
            }
            switch (service.Lifetime)
            {
                case ServiceLifetime.Singleton:
                    return Kept(Volatile.Read(ref service.Instance) ?? Root.State.Keep(service, ref service.Instance));
                case ServiceLifetime.Scoped:
                    ref object? slot = ref _instances[service.Slot];
                    return Kept(Volatile.Read(ref slot) ?? Keep(service, ref slot));
                default:
                    // An object scope open here frees it sooner than this
                    // scope would, unless Close has to find it.
                    if (!service.Disposes && !Same(Arena.CurrentAllocator(), default))
                    {
                        object? here = MakeGuarded(service, false, out Exception? failed);
                        return failed == null ? here : throw failed;
                    }
                    // Two threads may share the scope, but not its memory.
                    if (_serial) _gate.Enter();
                    object? made = MakeAtHome(service, false, out Exception? error);
                    if (_serial) _gate.Exit();
                    return error == null ? made : throw error;
            }
        }

        object Keep(Service service, ref object? slot)
        {
            Exception? error = null;
            // A singleton may take long, or wait for threads that want
            // another one: on the heap each has a lock of its own, as in .NET.
            Lock gate = _serial ? _gate : service.Making!;
            gate.Enter();
            object? made = slot;
            // Closed by another thread since it was asked.
            if (made == null && _closed) error = Disposed();
            else if (made == null)
            {
                made = MakeAtHome(service, true, out error) ?? s_null;
                if (error == null) Volatile.Write(ref slot, made);
            }
            gate.Exit();
            return error == null ? made! : throw error;
        }

        object? Make(Service service)
        {
            object? made = service.Kind switch
            {
                ServiceKind.Factory => service.Descriptor!.ImplementationFactory!(this),
                ServiceKind.Items => service.Contract!.Collect(this, service.Needs!),
                _ => service.Create!(new ServiceArguments(this, service.Needs))
            };
            if (service.Disposes && (made is IDisposable || made is IAsyncDisposable))
                Own(made!, service.Kind == ServiceKind.Factory);
            return made;
        }

        // A factory may return an object that is here already, for example
        // one service registered under two types.
        void Own(object made, bool fromFactory)
        {
            _gate.Enter();
            bool closed = _closed;
            if (!closed && !(fromFactory && Listed(made)))
            {
                _disposables.Add(made);
                _listed?.Add(made);
            }
            _gate.Exit();
            if (!closed) return;
            if (made is IDisposable late) late.Dispose();
            throw Disposed();
        }

        // Whether made is to be disposed already. With many, from a set.
        bool Listed(object made)
        {
            if (_listed == null && _disposables.Count > 16)
            {
                _listed = new HashSet<object>(ReferenceEqualityComparer.Instance);
                foreach (object other in _disposables) _listed.Add(other);
            }
            if (_listed != null) return _listed.Contains(made);
            foreach (object other in _disposables)
                if (ReferenceEquals(other, made)) return true;
            return false;
        }

        struct Making
        {
            internal ServiceScopeState Scope;
            internal Service Service;
            internal bool Keep;
            internal object? Made;
        }

        static readonly CatchAction<Making> s_make = static (ref Making m) =>
        {
            m.Made = m.Scope.Make(m.Service);
            KeepOpened(m.Service.Name, m.Keep);
        };

        static void KeepOpened(string service, bool keep)
        {
            // It would run when the caller's Catch.Run fails, perhaps after
            // this scope's memory, which the callback is in, is gone.
            if (Catch.Tracker.s_instance!.HasCallbacks())
                throw new InvalidOperationException(
                    "The constructor or factory of '" + service
                    + "' left a Catch.Defer callback. Clean up in the service's Dispose, or cancel the callback.");
            if (keep) Catch.Tracker.s_instance!.KeepOpened();
        }

        // For a service that makes objects later than in its constructor, and
        // keeps them (IOptions<T>): they need the same memory, and an arena's
        // one lock, not another beside it. own is for a provider on the heap.
        internal Lock LockFor(Lock own) => _serial ? _gate : own;

        struct Later<T>
        {
            internal T State;
            internal CatchAction<T> Make;
            internal string Name;
        }

        // Under that lock. As for a constructor, the exception is returned: in
        // this memory, for the service to keep. Leave gives what to throw.
        internal Exception? MakeLater<T>(ref T state, CatchAction<T> make, string name)
        {
            Arena.AllocatorSetting outer = Arena.CurrentAllocator();
            bool away = !Same(outer, _home);
            if (away) Arena.SetAllocator(_home);
            Exception? error = null;
            if (!HasRecovery()) make(ref state);
            else
            {
                var later = new Later<T> { State = state, Make = make, Name = name };
                error = Catch.Run(ref later, static (ref Later<T> l) =>
                {
                    l.Make(ref l.State);
                    KeepOpened(l.Name, true);
                });
                state = later.State;
            }
            if (away) Arena.SetAllocator(outer);
            return error;
        }

        // Under the lock, too. Whoever catches it may close the scope first.
        internal Exception Leave(Exception error) =>
            _isRoot || Same(Arena.CurrentAllocator(), _home) ? error : Catch.PromoteFromScope(_memory, error);

        // Under the lock. A constructor's exception is returned, so that the lock
        // is left before it is thrown on: this memory may be gone when an
        // outer Catch.Run gets to the lock.
        object? MakeAtHome(Service service, bool keep, out Exception? error)
        {
            Arena.AllocatorSetting outer = Arena.CurrentAllocator();
            bool away = !Same(outer, _home);
            if (away) Arena.SetAllocator(_home);
            object? made = MakeGuarded(service, keep || service.Disposes, out error);
            if (!away) return made;
            Arena.SetAllocator(outer);
            // Whoever catches it may close the scope first.
            if (error != null && !_isRoot) error = Catch.PromoteFromScope(_memory, error);
            return made;
        }

        object? MakeGuarded(Service service, bool keep, out Exception? error)
        {
            error = null;
            if (!HasRecovery()) return Make(service);
            var making = new Making { Scope = this, Service = service, Keep = keep };
            error = Catch.Run(ref making, s_make);
            return making.Made;
        }

        internal static bool HasRecovery()
        {
            unsafe { return CatchFrames.Innermost != null; } // SAFETY: compared only
        }

        // Every arena has its own context, and the heap none.
        internal static bool Same(Arena.AllocatorSetting a, Arena.AllocatorSetting b)
        {
            unsafe { return a.Context == b.Context; } // SAFETY: compared only
        }

        // Opens a scope: its state, record and services' memory. The memory
        // is tracked first, so if there isn't enough for the rest, whoever
        // catches that gives it back.
        internal static ServiceScope Open(ServiceProvider root)
        {
            if (root.Closed) throw Disposed();
            Catch.EnsureScopeTracker();
            Arena memory = Arena.TemporaryPool.Take();
            Catch.Ticket ticket = Catch.Tracker.s_instance?.TrackTemporary(memory, default) ?? default;
            ServiceScopeState state;
            Action abandon;
            Arena.ObjectScope objects;
            unsafe { objects = memory.AllocateObjectsHere(); } // SAFETY: Close frees the memory after the services
            using (objects)
            {
                state = new ServiceScopeState(root, root.Slots, memory, false, new Lock());
                abandon = state.Abandon;
            }
            // Last, and nothing after it allocates: only Close returns it.
            ScopeRecord record = root.RentRecord();
            state._record = record;
            state._generation = record.Generation;
            state._ticket = ticket;
            record.State = state;
            Catch.Tracker.s_instance?.ClosesScope(ticket, abandon);
            return new ServiceScope(record, ticket);
        }

        // False if it was closed before.
        bool MarkClosed()
        {
            _gate.Enter();
            bool first = !_closed;
            Volatile.Write(ref _closed, true);
            _gate.Exit();
            return first;
        }

        static readonly CatchAction<ServiceScopeState> s_disposeLast =
            static (ref ServiceScopeState scope) => scope.DisposeLast();

        // Newest first. Off the list before its Dispose, which may throw.
        void DisposeLast()
        {
            object last = _disposables[_disposables.Count - 1];
            _disposables.RemoveAt(_disposables.Count - 1);
            if (last is IDisposable disposable) disposable.Dispose();
            else throw new InvalidOperationException(
                "A service only implements IAsyncDisposable. Use DisposeAsync to dispose the container.");
        }

        // Every service is disposed, whatever the others throw: a throw ends
        // the program if nothing catches it, and is returned otherwise.
        // Several are returned as one.
        internal Exception? DisposeServices(bool report)
        {
            if (!MarkClosed()) return null;
            Exception? first = DisposeUntilError();
            if (first == null) return null;
            // One of the rest may close another scope, which the first
            // error's text is in: CleanUp gives back what is left of it.
            if (_disposables.Count > 0) first = Catch.CleanUp(first, _disposeRest);
            if (!report || _errors == null || _errors.Count == 1) return first;
            var several = new Failed { Scope = this, Error = first };
            Catch.Run(ref several, s_join);
            return several.Error;
        }

        struct Failed
        {
            internal ServiceScopeState Scope;
            internal Exception Error;
        }

        // Each under a Catch.Run: a Message can throw, and memory run out,
        // but the closing has to end.
        static readonly CatchAction<Failed> s_note = static (ref Failed f) => f.Scope.Note(f.Error.Message);
        // .NET's AggregateException has the same text.
        static readonly CatchAction<Failed> s_join = static (ref Failed f) =>
            f.Error = new InvalidOperationException(f.Scope.ErrorTexts(), f.Error);

        void DisposeRest()
        {
            while (DisposeUntilError() != null) { }
        }

        Exception? DisposeUntilError()
        {
            bool recovers = HasRecovery();
            while (_disposables.Count > 0)
            {
                if (!recovers)
                {
                    DisposeLast();
                    continue;
                }
                ServiceScopeState scope = this;
                Exception? error = Catch.Run(ref scope, s_disposeLast);
                if (error == null) continue;
                var failed = new Failed { Scope = this, Error = error };
                Catch.Run(ref failed, s_note);
                return error;
            }
            return null;
        }

        void Note(string text)
        {
            _gate.Enter(); // for _home
            Arena.AllocatorSetting current = Arena.CurrentAllocator();
            Arena.SetAllocator(_home);
            (_errors ??= new()).Add(string.Concat(" (", text, ")"));
            Arena.SetAllocator(current);
            _gate.Exit();
        }

        string ErrorTexts()
        {
            _gate.Enter();
            Arena.AllocatorSetting current = Arena.CurrentAllocator();
            Arena.SetAllocator(_home);
            string text = "One or more errors occurred." + string.Concat(_errors!);
            Arena.SetAllocator(current);
            _gate.Exit();
            return Arena.CopyStringWith(current, text)!;
        }

        // From the Catch.Run that caught a throw: it frees the memory later.
        // The throw it caught is the one to report.
        void Abandon()
        {
            ScopeRecord record = _record!;
            if (record.BeginClose(_generation) != null)
            {
                DisposeServices(report: false);
                record.EndClose();
            }
            else if (!record.WaitClosed(_generation))
            {
                // On this thread, so it does nothing meanwhile.
                Catch.PromoteLeaving(_memory);
                Catch.MemoryKept(_ticket);
                record.KeepsMemory = true;
                return;
            }
            Root.ReturnRecord(record);
        }

        // Only for the caller BeginClose chose.
        internal void Close()
        {
            Arena memory = _memory;
            ScopeRecord record = _record!;
            Catch.RollBackScope(_ticket);
            Exception? error = DisposeServices(report: true);
            // False: a Catch.Run is closing it, and does the rest. It may
            // free this object as soon as the closing is over.
            bool mine = Catch.Closing(_ticket) || record.KeepsMemory;
            record.EndClose();
            if (!mine) return;
            Root.ReturnRecord(record);
            // What a Dispose threw may be in the memory about to go, and
            // what made F#'s `use` close the scope too.
            Catch.PromoteLeaving(memory);
            if (error != null) error = Catch.PromoteFromScope(memory, error);
            Arena.TemporaryPool.Return(memory); // this object too
            if (error != null) throw error;
        }
    }

    /// <summary>Makes services and keeps the singletons.</summary>
    public sealed class ServiceProvider : IServiceProvider, IServiceScopeFactory, IDisposable
    {
        readonly Arena.AllocatorSetting _home;
        readonly Lock _gate = new();
        readonly Dictionary<Type, Service> _services = new();     // read only once built
        readonly Dictionary<Type, Service> _unregistered = new(); // empty IEnumerable<T>, under _gate
        ScopeRecord? _freeRecords;
        internal readonly ServiceScopeState State;
        internal readonly bool ValidateScopes;
        internal readonly int Slots;
        bool _closed;
        // Read without the lock: another thread may dispose the provider.
        internal bool Closed => Volatile.Read(ref _closed);

        internal ServiceProvider(IServiceCollection services, ServiceProviderOptions options)
        {
            _home = Arena.CurrentAllocator();
            ValidateScopes = options.ValidateScopes;
            int slots = 0;
            var all = new List<Service>(services.Count);
            List<Service>? open = null;
            for (int i = 0; i < services.Count; i++)
            {
                ServiceDescriptor descriptor = services[i];
                bool isOpen = TypeRegistrations.Used?.IsOpen(descriptor) ?? false;
                var service = new Service
                {
                    Type = descriptor.ServiceType,
                    Name = descriptor.ServiceName,
                    Descriptor = descriptor,
                    Contract = descriptor.Contract,
                    Lifetime = descriptor.Lifetime,
                    Instance = descriptor.ImplementationInstance,
                    Disposes = descriptor.Disposes,
                    Kind = descriptor.Constructors != null ? ServiceKind.Constructor
                        : descriptor.ImplementationFactory != null ? ServiceKind.Factory : ServiceKind.Instance,
                    Order = i,
                    Violation = descriptor.Mismatch
                };
                if (isOpen)
                {
                    (open ??= new List<Service>()).Add(service);
                    continue;
                }
                if (service.Lifetime == ServiceLifetime.Scoped) service.Slot = slots++;
                _services.TryGetValue(service.Type, out service.Earlier);
                _services[service.Type] = service;
                AddLock(service);
                all.Add(service);
            }
            List<Service> offered = all;
            if (open != null)
            {
                // Not among all: as in .NET, they aren't checked by ValidateOnBuild.
                // (new List<Service>(all) would bring much code into every program.)
                offered = new List<Service>(all.Count);
                foreach (Service service in all) offered.Add(service);
                TypeRegistrations.Used!.AddClosed(this, open, offered, ref slots);
            }
            AddBuiltIn(typeof(IServiceProvider), "System.IServiceProvider", ServiceKind.Provider);
            AddBuiltIn(typeof(IServiceScopeFactory), "Microsoft.Extensions.DependencyInjection.IServiceScopeFactory",
                ServiceKind.ScopeFactory);
            // IEnumerable<T> for each T, unless the program registered its own.
            foreach (Service service in offered)
            {
                if (service.Contract == null || _services.ContainsKey(service.Contract.Enumerable)) continue;
                Service items = Items(service.Contract, _services[service.Type]);
                if (items.Lifetime == ServiceLifetime.Scoped) items.Slot = slots++;
                AddLock(items);
                _services[items.Type] = items;
            }
            Slots = slots;
            // An arena serves one thread at a time, so everything the
            // provider makes in it needs one lock. The heap doesn't care.
            State = new ServiceScopeState(this, slots, default, true,
                OnHeap ? new Lock() : _gate);
            // No Catch.Run closes the provider: the program may have put it
            // in a static, for requests after the one that failed.
            if (options.ValidateOnBuild) Validate(all);
        }

        bool OnHeap => ServiceScopeState.Same(_home, default);

        // Refuses what .NET refuses.
        internal static bool IsOpen(ServiceDescriptor descriptor, KnownTypes known)
        {
            OpenType? service = known.Open(descriptor.ServiceType);
            OpenType? made = descriptor.ImplementationType == null ? null : known.Open(descriptor.ImplementationType);
            if (service != null && made == null)
                throw new ArgumentException("Open generic service type '" + service.Name
                    + "' requires registering an open generic implementation type.", "descriptors");
            if (service != null && made!.Arity != service.Arity)
                throw new ArgumentException("Arity of open generic service type '" + service.Name
                    + "' does not equal arity of open generic implementation type '" + made.Name + "'.", "descriptors");
            bool canMake = service != null ? made!.CanMake
                : made == null && (descriptor.ImplementationType == null || descriptor.Constructors != null);
            if (!canMake)
                throw new ArgumentException("Cannot instantiate implementation type '" + descriptor.ImplementationName
                    + "' for service type '" + descriptor.ServiceName + "'.");
            return service != null;
        }

        // IStore<Order>, for a program that registered IStore<>. An exact
        // registration is used before an open one, wherever it was added,
        // but the list keeps the order:
        //
        //   AddScoped(typeof(IStore<>), typeof(Store<>))     list: Store<Order>
        //   AddScoped<IStore<Order>, OrderStore>()                 OrderStore    <- one
        //   AddScoped(typeof(IStore<>), typeof(Cached<>))          Cached<Order>
        internal void AddClosed(ClosedService closed, List<Service> open, List<Service> offered, ref int slots)
        {
            Type type = closed.Contract.Element;
            _services.TryGetValue(type, out Service? exact);
            Service? one = exact, last = exact;
            foreach (Service registered in open)
            {
                if (registered.Type != closed.Open) continue;
                KnownClass? made = null;
                foreach (KnownClass candidate in closed.Implementations)
                    if (candidate.Open == registered.Descriptor!.ImplementationType) made = candidate;
                string name = closed.Contract.Name ?? "type";
                // Swapped`2[A,B] for IPair`2[System.Int32,System.String], which it isn't:
                // the build left it out.
                string openName = registered.Descriptor!.ImplementationName;
                string madeName = made?.Name ?? openName.Substring(0, openName.IndexOf('[')) + name.Substring(name.IndexOf('['));
                var service = new Service
                {
                    Type = type,
                    Name = name,
                    Descriptor = new ServiceDescriptor(closed.Contract, registered.Lifetime, made?.Type ?? type,
                        madeName, made?.Disposes ?? false, made?.Constructors ?? []),
                    Contract = closed.Contract,
                    Lifetime = registered.Lifetime,
                    Disposes = made?.Disposes ?? false,
                    Kind = ServiceKind.Constructor,
                    Order = registered.Order,
                    Violation = made == null ? ServiceDescriptor.NotConvertible(madeName, name) : made.Violation,
                    Omitted = made?.Violation != null
                };
                if (service.Violation == null) // it is never made
                {
                    if (service.Lifetime == ServiceLifetime.Scoped) service.Slot = slots++;
                    AddLock(service);
                }
                if (exact == null) one = service;
                // Into the chain by order: open ones come in theirs.
                if (last == null || last.Order < service.Order)
                {
                    service.Earlier = last;
                    last = service;
                }
                else
                {
                    Service later = last;
                    while (later.Earlier != null && later.Earlier.Order > service.Order) later = later.Earlier;
                    service.Earlier = later.Earlier;
                    later.Earlier = service;
                }
            }
            if (last == null) return;
            if (last != one) one!.Last = last;
            _services[type] = one!;
            if (exact == null) offered.Add(one!);
        }

        // For singletons, and scoped services asked for without a scope.
        void AddLock(Service service)
        {
            if (OnHeap && service.Lifetime != ServiceLifetime.Transient) service.Making = new Lock();
        }

        // As in .NET, a program's own gives way to it, in the list too. The
        // list is empty if there was none.
        void AddBuiltIn(Type type, string name, ServiceKind kind)
        {
            _services.TryGetValue(type, out Service? own);
            _services[type] = new Service { Type = type, Name = name, Kind = kind, Planned = 1,
                Descriptor = own?.Descriptor, Earlier = own?.Earlier };
        }

        // Cached as long as the shortest-lived item, as in .NET.
        static Service Items(ServiceContract contract, Service? last)
        {
            last = last?.Last ?? last;
            int count = 0;
            for (Service? s = last; s != null; s = s.Earlier)
                if (!s.Omitted) count++;
            var items = new Service
            {
                Type = contract.Enumerable,
                Name = "System.Collections.Generic.IEnumerable`1[" + (contract.Name ?? "type") + "]",
                Kind = ServiceKind.Items,
                Contract = contract,
                Needs = new Service?[count]
            };
            for (Service? s = last; s != null; s = s.Earlier)
            {
                if (s.Omitted) continue;
                items.Needs[--count] = s;
                // Each scope has a provider of its own: the list isn't kept.
                if (s.Kind == ServiceKind.Provider) items.Lifetime = ServiceLifetime.Transient;
                if (s.Lifetime > items.Lifetime) items.Lifetime = s.Lifetime;
            }
            return items;
        }

        void Validate(List<Service> all)
        {
            List<Exception>? errors = null;
            foreach (Service service in all)
            {
                Exception? error = Catch.Run(() => Plan(service));
                if (error != null)
                    (errors ??= new List<Exception>()).Add(new InvalidOperationException(
                        "Error while validating the service descriptor '" + service.Descriptor + "': " + error.Message, error));
            }
            if (errors != null)
            {
                // .NET throws an AggregateException, which zerocore doesn't have.
                string text = "Some services are not able to be constructed";
                foreach (Exception error in errors) text += " (" + error.Message + ")";
                throw new InvalidOperationException(text, errors[0]);
            }
        }

        internal Service? Find(Type type, ServiceContract? items)
        {
            if (_services.TryGetValue(type, out Service? service)) return service;
            if (items == null) return null;
            _gate.Enter();
            if (!_unregistered.TryGetValue(type, out service))
            {
                Arena.AllocatorSetting outer = Arena.CurrentAllocator();
                Arena.SetAllocator(_home);
                // Registered without its type at build time, or not at all.
                _services.TryGetValue(items.Element, out Service? last);
                if (last?.Descriptor == null) last = null; // built in: see AddBuiltIn
                service = Items(items, last);
                if (service.Lifetime == ServiceLifetime.Scoped) service.Lifetime = ServiceLifetime.Transient;
                AddLock(service);
                _unregistered[type] = service;
                Arena.SetAllocator(outer);
            }
            _gate.Exit();
            return service;
        }

        // Chooses the constructor and finds what it needs, all the way down,
        // before any constructor runs. A failure leaves the service
        // unplanned: the next request reports it again.
        internal void Plan(Service service)
        {
            if (Volatile.Read(ref service.Planned) != 0) return;
            var planning = new Planning { Provider = this, Service = service };
            Exception? error = null;
            _gate.Enter();
            // The lock is left before the throw goes on: this provider's
            // memory may be gone when an outer Catch.Run gets to it.
            if (ServiceScopeState.HasRecovery()) error = Catch.Run(ref planning, s_plan);
            else Plan(service, null);
            _gate.Exit();
            if (error != null) throw error;
        }

        struct Planning
        {
            internal ServiceProvider Provider;
            internal Service Service;
        }

        static readonly CatchAction<Planning> s_plan = static (ref Planning p) => p.Provider.Plan(p.Service, null);

        void Plan(Service service, Service? askedBy)
        {
            if (service.Planned != 0) return;
            if (service.Violation != null) throw new ArgumentException(service.Violation);
            for (Service? s = askedBy; s != null; s = s.AskedBy)
                if (s == service) throw Circular(service, askedBy!);
            service.AskedBy = askedBy;
            Service? scoped = service.Lifetime == ServiceLifetime.Scoped && service.Kind != ServiceKind.Items
                ? service : null;
            ServiceConstructor? chosen = null;
            if (service.Kind == ServiceKind.Constructor)
            {
                chosen = Choose(service);
                foreach (ServiceParameter parameter in chosen.Parameters)
                    scoped ??= Find(parameter.Type, parameter.Items)?.Scoped;
            }
            else
                foreach (Service? item in service.Needs)
                {
                    Plan(item!, service);
                    scoped ??= item!.Scoped;
                }
            if (service.Lifetime == ServiceLifetime.Singleton)
            {
                if (ValidateScopes && scoped != null)
                    throw new InvalidOperationException("Cannot consume scoped service '" + scoped.Name
                        + "' from singleton '" + service.Name + "'.");
                scoped = null;
            }
            // Only now, when nothing can fail anymore: a request that fails
            // is planned again each time, and what it put in the provider's
            // memory would stay there.
            if (chosen != null)
            {
                Arena.AllocatorSetting outer = Arena.CurrentAllocator();
                Arena.SetAllocator(_home);
                var needs = new Service?[chosen.Parameters.Length];
                Arena.SetAllocator(outer);
                for (int i = 0; i < needs.Length; i++)
                    needs[i] = Find(chosen.Parameters[i].Type, chosen.Parameters[i].Items);
                service.Needs = needs;
                service.Create = chosen.Create;
            }
            service.Scoped = scoped;
            Volatile.Write(ref service.Planned, 1);
        }

        ServiceConstructor Choose(Service service)
        {
            ServiceConstructor[] all = service.Descriptor!.Constructors!;
            string name = service.Descriptor.ImplementationName;
            if (all.Length == 0)
                throw new InvalidOperationException("A suitable constructor for type '" + name
                    + "' could not be located. Ensure the type is concrete and services are registered for all parameters of a public constructor.");
            ServiceConstructor? best = null;
            // The SDK sorts them, most parameters first.
            foreach (ServiceConstructor candidate in all)
            {
                if (!Binds(service, candidate, all.Length == 1 ? name : null)) continue;
                if (best == null) best = candidate;
                else if (!Covers(best, candidate))
                    throw new InvalidOperationException("Unable to activate type '" + name
                        + "'. The following constructors are ambiguous:" + Environment.NewLine
                        + Signature(best) + Environment.NewLine + Signature(candidate));
            }
            if (best == null)
                throw new InvalidOperationException("No constructor for type '" + name
                    + "' can be instantiated using services from the service container and default values.");
            return best;
        }

        // Whether there is something for each parameter. Plans those services.
        bool Binds(Service asking, ServiceConstructor constructor, string? requiredBy)
        {
            ServiceParameter[] parameters = constructor.Parameters;
            foreach (ServiceParameter parameter in parameters)
            {
                Service? service = Find(parameter.Type, parameter.Items);
                if (service != null)
                {
                    if (service.Contract is { Name: null } contract) contract.Name = parameter.Name;
                    Plan(service, asking);
                }
                else if (!parameter.Optional)
                {
                    if (requiredBy == null) return false;
                    throw new InvalidOperationException("Unable to resolve service for type '" + parameter.Name
                        + "' while attempting to activate '" + requiredBy + "'.");
                }
            }
            return true;
        }

        static bool Covers(ServiceConstructor best, ServiceConstructor other)
        {
            foreach (ServiceParameter wanted in other.Parameters)
            {
                bool has = false;
                foreach (ServiceParameter parameter in best.Parameters)
                    has |= parameter.Type == wanted.Type;
                if (!has) return false;
            }
            return true;
        }

        static string Signature(ServiceConstructor constructor)
        {
            string text = "Void .ctor(";
            for (int i = 0; i < constructor.Parameters.Length; i++)
                text += (i == 0 ? "" : ", ") + constructor.Parameters[i].Name;
            return text + ")";
        }

        static InvalidOperationException Circular(Service service, Service inner)
        {
            string text = service.Name;
            for (Service? s = inner; s != null; s = s.AskedBy)
                text = Step(s) + " -> " + text;
            return new InvalidOperationException("A circular dependency was detected for the service of type '"
                + service.Name + "'." + Environment.NewLine + text);
        }

        static string Step(Service service) =>
            service.Descriptor?.ImplementationType == null || service.Descriptor.ImplementationType == service.Type
                ? service.Name : service.Name + "(" + service.Descriptor.ImplementationName + ")";

        internal ScopeRecord RentRecord()
        {
            _gate.Enter();
            ScopeRecord? record = _freeRecords;
            if (record != null) _freeRecords = record.NextFree;
            else
            {
                Arena.AllocatorSetting outer = Arena.CurrentAllocator();
                Arena.SetAllocator(_home);
                record = new ScopeRecord();
                Arena.SetAllocator(outer);
            }
            _gate.Exit();
            return record;
        }

        internal void ReturnRecord(ScopeRecord record)
        {
            _gate.Enter();
            Volatile.Write(ref record.Generation, record.Generation + 1);
            record.State = null;
            record.KeepsMemory = false;
            record.NextFree = _freeRecords;
            _freeRecords = record;
            _gate.Exit();
        }

        public object? GetService(Type serviceType) => State.GetService(serviceType);

        public ServiceScope CreateScope() => ServiceScopeState.Open(this);

        /// <summary>Disposes the singletons, newest first.</summary>
        public void Dispose()
        {
            Volatile.Write(ref _closed, true);
            Exception? error = State.DisposeServices(report: true);
            if (error != null) throw error;
        }
    }

    public static class ServiceCollectionContainerBuilderExtensions
    {
        public static ServiceProvider BuildServiceProvider(this IServiceCollection services) =>
            BuildServiceProvider(services, new ServiceProviderOptions());

        public static ServiceProvider BuildServiceProvider(this IServiceCollection services, bool validateScopes) =>
            BuildServiceProvider(services, new ServiceProviderOptions { ValidateScopes = validateScopes });

        public static ServiceProvider BuildServiceProvider(this IServiceCollection services, ServiceProviderOptions options)
        {
            ArgumentNullException.ThrowIfNull(services);
            ArgumentNullException.ThrowIfNull(options);
            return new ServiceProvider(services, options);
        }
    }

    public static class ServiceProviderServiceExtensions
    {
        static object? Ask<T>(IServiceProvider provider)
        {
            ArgumentNullException.ThrowIfNull(provider);
            if (ServiceContract.Of<T>().Items is { } items && ScopeOf(provider) is { } scope)
                return scope.GetItems(typeof(T), items);
            return provider.GetService(typeof(T));
        }

        static ServiceScopeState? ScopeOf(IServiceProvider provider) =>
            provider as ServiceScopeState ?? (provider as ServiceProvider)?.State;

        public static T? GetService<T>(this IServiceProvider provider)
        {
            object? service = Ask<T>(provider);
            return service == null ? default : System.Runtime.TypeCast.To<T>(service);
        }

        public static T GetRequiredService<T>(this IServiceProvider provider) where T : notnull
        {
            object? service = Ask<T>(provider);
            return service == null ? throw Missing(ServiceContract.Of<T>().Name) : System.Runtime.TypeCast.To<T>(service);
        }

        public static object GetRequiredService(this IServiceProvider provider, Type serviceType)
        {
            ArgumentNullException.ThrowIfNull(provider);
            return provider.GetService(serviceType) ?? throw Missing(null);
        }

        static InvalidOperationException Missing(string? name) =>
            new("No service for type '" + (name ?? "type") + "' has been registered.");

        public static IEnumerable<T> GetServices<T>(this IServiceProvider provider)
        {
            ArgumentNullException.ThrowIfNull(provider);
            ServiceScopeState? scope = ScopeOf(provider);
            if (scope == null) return GetRequiredService<IEnumerable<T>>(provider);
            return (IEnumerable<T>)scope.GetItems(typeof(IEnumerable<T>), ServiceContract.Of<T>())!;
        }

        /// <summary>Opens a scope. Its Dispose frees every service it made.</summary>
        public static ServiceScope CreateScope(this IServiceProvider provider) =>
            GetRequiredService<IServiceScopeFactory>(provider).CreateScope();
    }
}
