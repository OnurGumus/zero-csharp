#if SCOPE_OUT || SCOPE_REF || SCOPE_FIELD || SCOPE_STATIC || SCOPE_ALIAS
using System;
using Microsoft.Extensions.DependencyInjection;

// A handler must not see a scope whose cleanup ticket has already run.
sealed class Indirect
{
    ServiceScope _field;
    static ServiceScope s_field;

    static void Open(ServiceProvider provider, out ServiceScope result)
        => result = provider.CreateScope();

    static void Replace(ServiceProvider provider, ref ServiceScope result)
        => result = provider.CreateScope();

    public void Recover(ServiceProvider provider)
    {
#if SCOPE_ALIAS
        ServiceScope local = default;
        ref ServiceScope alias = ref local;
#elif SCOPE_OUT || SCOPE_REF
        ServiceScope local = default;
#endif
        try
        {
#if SCOPE_OUT
            Open(provider, out local);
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
#else
            _ = local.ServiceProvider;
#endif
        }
    }
}
#endif
