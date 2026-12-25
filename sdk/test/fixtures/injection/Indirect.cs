#if SCOPE_CAPTURE || SCOPE_SAVE || SCOPE_IDENTITY || SCOPE_FORWARD
#define CALLBACK
#endif
#if SCOPE_INTERFACE || SCOPE_FACTORY || SCOPE_OBJECT || SCOPE_DISPOSABLE
#define BOXED
#endif
#if SCOPE_OUT || SCOPE_REF || SCOPE_FIELD || SCOPE_STATIC || SCOPE_ALIAS || SCOPE_HOLDER || CALLBACK || BOXED
using System;
using Microsoft.Extensions.DependencyInjection;

// A handler must not see a scope whose cleanup ticket has already run.
sealed class Indirect
{
    ServiceScope _field;
    static ServiceScope s_field;
    static Func<IServiceProvider> s_read;
    static void Save(Func<IServiceProvider> read) => s_read = read;
    static Func<IServiceProvider> Identity(Func<IServiceProvider> read) => read;
    struct Holder { public ServiceScope Value; }
    static Holder Wrapped(ServiceProvider provider) => new Holder { Value = provider.CreateScope() };

    static IServiceScope Boxed(ServiceProvider provider) => provider.CreateScope();

    static void Open(ServiceProvider provider, out ServiceScope result)
        => result = provider.CreateScope();

    static void Replace(ServiceProvider provider, ref ServiceScope result)
        => result = provider.CreateScope();

    public void Recover(ServiceProvider provider)
    {
#if SCOPE_ALIAS
        ServiceScope local = default;
        ref ServiceScope alias = ref local;
#elif SCOPE_HOLDER
        Holder holder = default;
#elif SCOPE_CAPTURE || SCOPE_IDENTITY
        Func<IServiceProvider> read = null;
#elif SCOPE_INTERFACE || SCOPE_FACTORY
        IServiceScope local = null;
#elif SCOPE_OBJECT
        object local = null;
#elif SCOPE_DISPOSABLE
        IDisposable local = null;
#elif SCOPE_OUT || SCOPE_REF
        ServiceScope local = default;
#endif
        try
        {
#if SCOPE_OUT
            Open(provider, out local);
#elif SCOPE_HOLDER
            holder = Wrapped(provider);
#elif SCOPE_FACTORY
            local = Boxed(provider);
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
#elif BOXED
            _ = ((IServiceScope)local).ServiceProvider;
#else
            _ = local.ServiceProvider;
#endif
        }
    }
}
#endif
