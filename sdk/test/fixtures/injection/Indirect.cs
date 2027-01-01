#if BOX_ARRAY_WRAPPER
#define BOX_ARRAY
#endif
#if SCOPE_CAPTURE || SCOPE_SAVE || SCOPE_IDENTITY || SCOPE_FORWARD
#define CALLBACK
#endif
#if BOX_PARAMETER || BOX_ELEMENT || BOX_LOCAL || BOX_SWITCH || BOX_SETTER || BOX_EXCHANGE || BOX_ALIAS || BOX_FIELD || SCOPE_ARRAY || BOX_ARRAY
#define INDIRECT
#endif
#if BOX_BRANCH || BOX_BEFORE || BOX_POINTER || BOX_POINTED || BOX_CLOSED || BOX_MADE || BOX_THROW || BOX_BETWEEN || BOX_JAGGED || BOX_CAST || BOX_WRAPPER || BOX_WRAPPED || BOX_HELD || BOX_WHOLE || BOX_LOCK || BOX_PASSED || BOX_DELEGATE
#define INDIRECT
#define KEPT
#endif
#if BOX_USING || BOX_HOLDER_ARRAY || BOX_FACTORY_ARRAY || BOX_SERVICE || BOX_INTERFACE
#define INDIRECT
#define KEPT
#endif
#if BOX_PARTIAL || BOX_DISPOSE || BOX_HELPER_FIELD || BOX_PROPERTY_ARRAY
#define INDIRECT
#define KEPT
#endif
#if BOX_RECAST || BOX_RECAST_GETTER || BOX_FRESH || BOX_LAZY || BOX_CLEANUP || BOX_PROPERTY || BOX_SESSION || BOX_GETTER || BOX_RETRY || BOX_INNER_FINALLY || BOX_TAKEN || BOX_FORWARD
#define INDIRECT
#define KEPT
#endif
#if BOX_FINALLY
#define BOX_CONDITION
#endif
#if BOX_ALIAS || BOX_ALIAS_IF || BOX_ALIAS_CALL
#define INDIRECT
#define ALIAS
#endif
#if BOX_CONDITION || BOX_READ || BOX_TYPED || BOX_ITEM || BOX_FIRST || BOX_RAW || BOX_ALL
#define INDIRECT
#endif
#if SCOPE_OUT || SCOPE_REF || SCOPE_FIELD || SCOPE_STATIC || SCOPE_ALIAS || SCOPE_HOLDER || CALLBACK || INDIRECT
using System;
using Microsoft.Extensions.DependencyInjection;

// A handler must not see a scope whose cleanup ticket has already run.
sealed class Indirect
{
    ServiceScope _field;
    object _boxed;
    static object s_boxed;
    static ServiceScope s_field;
    static object Property { get; set; }
#if BOX_FRESH
    static ServiceProvider s_provider;
    static ServiceScope Fresh => s_provider.CreateScope();
#endif
#if BOX_CLEANUP
    // Finish runs this handler under its own recovery point.
    void RecoverFinally(ServiceProvider provider)
    {
        try { throw new InvalidOperationException(); }
        finally
        {
            object made = provider.CreateScope();
            if (made != null) _boxed = made;
        }
    }
#endif
#if BOX_DISPOSE || BOX_USING
    sealed class Reader : IDisposable
    {
        public object[] Row = new object[1];
        public void Dispose() => _ = ((IServiceScope)Row[0]).ServiceProvider;
    }

    static void RecoverDispose(ServiceProvider provider)
    {
#if BOX_USING
        using var reader = new Reader();
#else
        var reader = new Reader();
        try
#endif
        {
            object made = provider.CreateScope();
            lock (reader) reader.Row[0] = provider != null ? made : null;
            throw new InvalidOperationException();
        }
#if BOX_DISPOSE
        finally { reader.Dispose(); }
#endif
    }
#endif
#if BOX_HELPER_FIELD
    void Save(ref object unused, object value) => _boxed = value;
#endif
#if BOX_SERVICE
    static void Save(ref object kept, ServiceScope value) => kept = value;
#elif BOX_INTERFACE
    static void Save(ref object kept, IServiceScope value) => kept = value;
#endif
    sealed class Group(IServiceScope[] scopes) { public IServiceScope[] Scopes => scopes; }
    static T[] OpenArray<T>(Func<T> open) => new[] { open() };
    static Func<IServiceProvider> s_read;
    static void Save(Func<IServiceProvider> read) => s_read = read;
    static Func<IServiceProvider> Identity(Func<IServiceProvider> read) => read;
    struct Holder { public ServiceScope Value; }
    static Holder Wrapped(ServiceProvider provider) => new Holder { Value = provider.CreateScope() };

    static void Open(ServiceProvider provider, out ServiceScope result)
        => result = provider.CreateScope();

    static void Replace(ServiceProvider provider, ref ServiceScope result)
        => result = provider.CreateScope();

    static string s_name = "name";
    class Typed<T> { public T Value; }
    static ref object Pick(ref object value) => ref value;
    class Wrapper(ServiceScope scope) : IServiceScope
    {
        public IServiceProvider ServiceProvider => scope.ServiceProvider;
        public void Dispose() => scope.Dispose();
    }
    class Taker(IServiceScope scope) : IServiceScope
    {
        public IServiceProvider ServiceProvider => scope.ServiceProvider;
        public void Dispose() => scope.Dispose();
    }
    static T[] Make<T>(T value) => new[] { value };
    static void Put(object value, string name, ref object kept) => kept = value;
    static void Put(ref object kept, object value) => kept = value;
    static IServiceScope Made(ServiceProvider provider) => provider.CreateScope();

    class Session(ServiceScope scope) { public ServiceScope Scope => scope; }
    static T Retry<T>(Func<T> open) => open();
    static void Forward(ref object kept, object value) => Put(ref kept, value);
    static T Pass<T>(T value) => value;
    static object Hidden(ServiceProvider provider) => provider.CreateScope();
    static (IServiceScope, int) Both(ServiceProvider provider) => (provider.CreateScope(), 1);
    static IServiceScope[] Several(ServiceProvider provider) => new IServiceScope[] { provider.CreateScope() };

    public void Recover(ServiceProvider provider, IDisposable given = null)
    {
#if SCOPE_ALIAS
        ServiceScope local = default;
        ref ServiceScope alias = ref local;
#elif SCOPE_HOLDER
        Holder holder = default;
#elif SCOPE_CAPTURE || SCOPE_IDENTITY
        Func<IServiceProvider> read = null;
#elif ALIAS
        object kept = null, spare = null;
#if BOX_ALIAS
        ref object other = ref kept;
#elif BOX_ALIAS_IF
        ref object other = ref given != null ? ref spare : ref kept;
#else
        ref object other = ref Pick(ref kept);
#endif
#elif SCOPE_ARRAY
        var scopes = new ServiceScope[1];
#elif BOX_ARRAY || BOX_CONDITION || BOX_TYPED || BOX_ITEM || BOX_FIRST || BOX_RAW || BOX_ALL
        var scopes = new object[1];
#elif BOX_READ
        object read = null;
#elif SCOPE_OUT || SCOPE_REF
        ServiceScope local = default;
#endif
        try
        {
#if SCOPE_OUT
            Open(provider, out local);
#elif BOX_FIELD
            _boxed = provider.CreateScope();
#elif BOX_LOCAL
            object made = provider.CreateScope();
            Console.WriteLine("made");
            _boxed = made;
#elif BOX_SWITCH
            _boxed = Environment.TickCount64 switch { 0 => "none", 1 => null, _ => provider.CreateScope() };
#elif BOX_SETTER
            _boxed = Property = provider.CreateScope();
#elif BOX_EXCHANGE
            System.Threading.Interlocked.Exchange(ref _boxed, provider.CreateScope());
#elif BOX_BRANCH
            System.Threading.Interlocked.Exchange(ref _boxed, given == null ? provider.CreateScope() : null);
#elif BOX_THROW
            IServiceScope maybe = given == null ? provider.CreateScope() : null;
            System.Threading.Interlocked.Exchange(ref _boxed, maybe ?? throw new Exception("none"));
#elif BOX_BETWEEN
            object made = provider.CreateScope();
            Console.WriteLine(given == null ? "yes" : "no");
            s_boxed = made;
#elif BOX_RECAST || BOX_RECAST_GETTER
#if BOX_RECAST_GETTER
            object made = new Session(provider.CreateScope()).Scope;
#else
            object made = provider.CreateScope();
#endif
            object copy = (IServiceScope)made;
            if (copy != null) _boxed = copy;
#elif BOX_FRESH
            s_provider = provider;
            object made = Fresh;
            if (made != null) _boxed = made;
#elif BOX_LAZY
            object made = new Lazy<ServiceScope>(() => provider.CreateScope()).Value;
            if (made != null) _boxed = made;
#elif BOX_CLEANUP
            RecoverFinally(provider);
#elif BOX_DISPOSE || BOX_USING
            RecoverDispose(provider);
#elif BOX_INTERFACE || BOX_SERVICE
            Save(ref _boxed, provider.CreateScope());
#elif BOX_HOLDER_ARRAY
            Property = new Group(Several(provider));
#elif BOX_FACTORY_ARRAY
            Property = OpenArray(() => provider.CreateScope());
#elif BOX_HELPER_FIELD
            Save(ref s_boxed, provider.CreateScope());
#elif BOX_PROPERTY_ARRAY
            Property = Several(provider);
#elif BOX_PROPERTY
            Property = provider.CreateScope();
#elif BOX_SESSION
            var session = new Wrapper(provider.CreateScope());
            _boxed = session;
#elif BOX_GETTER
            var session = new Session(provider.CreateScope());
            _boxed = new Wrapper(session.Scope);
#elif BOX_RETRY
            _boxed = new Wrapper(Retry(() => provider.CreateScope()));
#elif BOX_TAKEN
            _boxed = new Taker(Several(provider)[0]);
#elif BOX_PARTIAL
            object value = provider.CreateScope();
            try { Console.WriteLine("work"); }
            finally { if (given != null) value = "replaced"; }
            _boxed = value;
#elif BOX_INNER_FINALLY
            object value;
            try { Console.WriteLine("work"); }
            finally { value = provider.CreateScope(); }
            _boxed = value;
#elif BOX_FORWARD
            Forward(ref _boxed, provider.CreateScope());
#elif BOX_WRAPPER
            _boxed = new Wrapper(provider.CreateScope());
#elif BOX_WRAPPED
            _boxed = new Taker(provider.CreateScope());
#elif BOX_HELD
            var held = provider.CreateScope();
            _boxed = new Taker(held);
#elif BOX_WHOLE
            _boxed = Several(provider);
#elif BOX_ARRAY_WRAPPER
            scopes[0] = new Wrapper(provider.CreateScope());
#elif BOX_CONDITION
            object opened = provider.CreateScope();
            Console.WriteLine("opened");
            scopes[0] = given == null ? opened : null;
#elif BOX_TYPED
            object typed = (IServiceScope)Hidden(provider);
            scopes[0] = given == null ? typed : null;
#elif BOX_ITEM
            var (item, count) = Both(provider);
            object first = item;
            scopes[0] = count == 1 ? first : null;
#elif BOX_FIRST
            object first = Several(provider)[0];
            scopes[0] = given == null ? first : null;
#elif BOX_RAW
            object raw = Hidden(provider);
            Console.WriteLine("opened");
            if (raw is IServiceScope typed) scopes[0] = given == null ? typed : null;
            object again = (IServiceScope)raw;
            scopes[0] = given == null ? again : null;
#elif BOX_ALL
            object several = Several(provider);
            scopes[0] = given == null ? several : null;
#elif BOX_LOCK
            Keep(provider);
            _boxed = s_boxed;
            static void Keep(ServiceProvider provider) { lock (s_name) s_boxed = new Taker(provider.CreateScope()); }
#elif BOX_DELEGATE
            Func<IServiceScope> make = () => provider.CreateScope();
            _boxed = new Taker(make());
#elif BOX_PASSED
            _boxed = new Taker(Pass<IServiceScope>(provider.CreateScope()));
#elif BOX_READ
            read = provider.CreateScope();
            ref object same = ref read;
            s_boxed = same;
#elif BOX_JAGGED
            IServiceScope[][] rows = { Several(provider) };
            _boxed = rows[0][0];
#elif BOX_CAST
            object row = Several(provider);
            _boxed = ((IServiceScope[])row)[0];
#elif BOX_BEFORE
            Put(provider.CreateScope(), s_name, ref _boxed);
#elif BOX_POINTER
            delegate*<ref object, object, void> put = &Put;
            unsafe { put(ref _boxed, provider.CreateScope()); }
#elif BOX_POINTED
            delegate*<ServiceProvider, IServiceScope> open = &Made;
            unsafe { _boxed = open(provider); }
#elif BOX_CLOSED
            var typed = new Typed<IServiceScope[]> { Value = Several(provider) };
            _boxed = typed.Value[0];
#elif BOX_MADE
            _boxed = Make<IServiceScope>(provider.CreateScope())[0];
#elif BOX_PARAMETER
            given ??= provider.CreateScope();
            _boxed = given;
#elif BOX_ELEMENT
            IServiceScope[] all = Several(provider);
            _boxed = all[0];
#elif ALIAS
            kept = provider.CreateScope();
#elif SCOPE_ARRAY || BOX_ARRAY
            scopes[0] = provider.CreateScope();
#elif SCOPE_HOLDER
            holder = Wrapped(provider);
#elif CALLBACK
            var captured = provider.CreateScope();
#if SCOPE_SAVE
            Save(() => captured.ServiceProvider);
#elif SCOPE_IDENTITY
            read = Identity(() => captured.ServiceProvider);
#elif SCOPE_FORWARD
            Func<IServiceProvider> callback = () => captured.ServiceProvider;
            Save(callback);
#else
            read = () => captured.ServiceProvider;
#endif
#elif SCOPE_REF
            Replace(provider, ref local);
#elif SCOPE_FIELD
            _field = provider.CreateScope();
#elif SCOPE_STATIC
            s_field = provider.CreateScope();
#else
            local = provider.CreateScope();
#endif
            throw new InvalidOperationException();
        }
#if BOX_FINALLY
        finally
#else
        catch
#endif
        {
#if BOX_PROPERTY_ARRAY || BOX_FACTORY_ARRAY
            _ = ((IServiceScope[])Property)[0].ServiceProvider;
#elif BOX_HOLDER_ARRAY
            _ = ((Group)Property).Scopes[0].ServiceProvider;
#elif BOX_PROPERTY
            _ = ((IServiceScope)Property).ServiceProvider;
#elif SCOPE_FIELD
            _ = _field.ServiceProvider;
#elif ALIAS
            _ = ((IServiceScope)other).ServiceProvider;
#elif BOX_WHOLE
            _ = ((IServiceScope[])_boxed)[0].ServiceProvider;
#elif BOX_BETWEEN || BOX_READ
            _ = ((IServiceScope)s_boxed).ServiceProvider;
#elif KEPT || BOX_PARAMETER || BOX_ELEMENT || BOX_LOCAL || BOX_SWITCH || BOX_SETTER || BOX_EXCHANGE || BOX_FIELD
            _ = ((IServiceScope)_boxed).ServiceProvider;
#elif SCOPE_ARRAY
            _ = scopes[0].ServiceProvider;
#elif BOX_ARRAY || BOX_CONDITION || BOX_TYPED || BOX_ITEM || BOX_FIRST || BOX_RAW || BOX_ALL
            _ = ((IServiceScope)scopes[0]).ServiceProvider;
#elif SCOPE_STATIC
            _ = s_field.ServiceProvider;
#elif SCOPE_ALIAS
            _ = alias.ServiceProvider;
#elif SCOPE_HOLDER
            _ = holder.Value.ServiceProvider;
#elif SCOPE_CAPTURE || SCOPE_IDENTITY
            _ = read();
#elif SCOPE_SAVE || SCOPE_FORWARD
            _ = s_read();
#else
            _ = local.ServiceProvider;
#endif
        }
    }
}
#endif
#if BOX_STEP || BOX_STEP_ALIAS
using System;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;

// The same with an await: the local is a field of the generated class then.
sealed class Indirect
{
    public static async Task Recover(ServiceProvider provider)
    {
        IDisposable kept = null;
#if BOX_STEP_ALIAS
        await Task.Yield();
        kept?.Dispose();
        ref IDisposable other = ref kept;
        try
        {
            kept = provider.CreateScope();
            throw new InvalidOperationException();
        }
        catch
        {
            _ = ((IServiceScope)other).ServiceProvider;
        }
#else
        try
        {
            kept = provider.CreateScope();
            await Task.Yield();
            throw new InvalidOperationException();
        }
        catch
        {
            _ = ((IServiceScope)kept).ServiceProvider;
        }
#endif
    }
}
#endif
#if BOX_CONSTRAINT || BOX_OUT || BOX_REF || BOX_CHAIN
using System;
using Microsoft.Extensions.DependencyInjection;

// The constraint says what T is.
sealed class Indirect
{
    static IServiceScope s_kept;
    static void Open<T>(Func<T> open, out T kept) => kept = open();
    static void Replace<T>(Func<T> open, ref T kept) => kept = open();
#if BOX_CHAIN
    static void Recover<T, U>(Func<T> open) where T : U where U : IServiceScope
#else
    static void Recover<T>(Func<T> open) where T : IServiceScope
#endif
    {
#if BOX_OUT || BOX_REF || BOX_CHAIN
        T kept = default;
        try
        {
#if BOX_OUT || BOX_CHAIN
            Open(open, out kept);
#else
            Replace(open, ref kept);
#endif
            throw new InvalidOperationException();
        }
        catch { _ = kept.ServiceProvider; }
#else
        try { s_kept = open(); throw new InvalidOperationException(); }
        catch { _ = s_kept.ServiceProvider; }
#endif
    }
#if BOX_CHAIN
    public void Recover(ServiceProvider provider) => Recover<ServiceScope, IServiceScope>(() => provider.CreateScope());
#else
    public void Recover(ServiceProvider provider) => Recover(() => provider.CreateScope());
#endif
}
#endif
#if BOX_STEP_GENERIC
using System;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;

// In a generic class, too.
sealed class Indirect
{
    public static Task Recover(ServiceProvider provider) => new Generic<string>().Recover(provider);

    sealed class Generic<T>
    {
        object _boxed;
        public async Task Recover(ServiceProvider provider)
        {
            try
            {
                object made = provider.CreateScope();
                await Task.Yield();
                _boxed = made;
                throw new InvalidOperationException();
            }
            catch
            {
                _ = ((IServiceScope)_boxed).ServiceProvider;
            }
        }
    }
}
#endif
#if BOX_CAPTURE
using System;
using Microsoft.Extensions.DependencyInjection;

// A lambda's block stores it, and the method around the lambda uses it.
sealed class Indirect
{
    public static void Recover(ServiceProvider provider)
    {
        IDisposable kept = null;
        Action open = () =>
        {
            try
            {
                kept = provider.CreateScope();
                throw new InvalidOperationException();
            }
            catch { }
        };
        open();
        _ = ((IServiceScope)kept).ServiceProvider;
    }
}
#endif
#if BOX_GENERIC_CAST
using System;
using Microsoft.Extensions.DependencyInjection;

sealed class Indirect
{
    static object s_kept;
    static void Recover<T>(ServiceProvider provider)
    {
        try { s_kept = (T)(object)provider.CreateScope(); throw new InvalidOperationException(); }
        catch { _ = ((IServiceScope)s_kept).ServiceProvider; }
    }
    public void Recover(ServiceProvider provider) => Recover<ServiceScope>(provider);
}
#endif
