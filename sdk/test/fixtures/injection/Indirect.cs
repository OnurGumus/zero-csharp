#if SCOPE_CAPTURE || SCOPE_SAVE || SCOPE_IDENTITY || SCOPE_FORWARD
#define CALLBACK
#endif
#if BOX_PARAMETER || BOX_ELEMENT || BOX_LOCAL || BOX_SWITCH || BOX_SETTER || BOX_EXCHANGE || BOX_ALIAS || BOX_FIELD || SCOPE_ARRAY || BOX_ARRAY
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
    static ServiceScope s_field;
    static object Property { get; set; }
    static Func<IServiceProvider> s_read;
    static void Save(Func<IServiceProvider> read) => s_read = read;
    static Func<IServiceProvider> Identity(Func<IServiceProvider> read) => read;
    struct Holder { public ServiceScope Value; }
    static Holder Wrapped(ServiceProvider provider) => new Holder { Value = provider.CreateScope() };

    static void Open(ServiceProvider provider, out ServiceScope result)
        => result = provider.CreateScope();

    static void Replace(ServiceProvider provider, ref ServiceScope result)
        => result = provider.CreateScope();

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
#elif BOX_ALIAS
        object kept = null;
        ref object other = ref kept;
#elif SCOPE_ARRAY
        var scopes = new ServiceScope[1];
#elif BOX_ARRAY
        var scopes = new object[1];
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
#elif BOX_PARAMETER
            given ??= provider.CreateScope();
            _boxed = given;
#elif BOX_ELEMENT
            IServiceScope[] all = Several(provider);
            _boxed = all[0];
#elif BOX_ALIAS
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
        catch
        {
#if SCOPE_FIELD
            _ = _field.ServiceProvider;
#elif BOX_ALIAS
            _ = ((IServiceScope)other).ServiceProvider;
#elif BOX_PARAMETER || BOX_ELEMENT || BOX_LOCAL || BOX_SWITCH || BOX_SETTER || BOX_EXCHANGE || BOX_FIELD
            _ = ((IServiceScope)_boxed).ServiceProvider;
#elif SCOPE_ARRAY
            _ = scopes[0].ServiceProvider;
#elif BOX_ARRAY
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
#if BOX_STEP
using System;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;

// The same with an await: the local is a field of the generated class then.
sealed class Indirect
{
    public static async Task Recover(ServiceProvider provider)
    {
        IDisposable kept = null;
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
