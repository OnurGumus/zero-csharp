using System.Diagnostics.Contracts;

namespace Microsoft.AspNetCore.Authentication;

internal static class Access
{
    [Pure, NoAlloc, NoLock]
    internal static bool Active(long start, long now, long lifetime)
    {
        Contract.Requires(lifetime > 0);
        Contract.Ensures(Contract.Result<bool>() ==
            (start >= 0 && now >= start && now - start < lifetime));
        if (start < 0 || now < start) return false;
        return now - start < lifetime;
    }

    // Zero continues the pipeline. Never challenge an authenticated user.
    [Pure, NoAlloc, NoLock]
    internal static int Decision(bool authenticated, bool allowed)
    {
        Contract.Ensures(Contract.Result<int>() == (!authenticated ? 401 : allowed ? 0 : 403));
        if (!authenticated) return 401;
        return allowed ? 0 : 403;
    }

    [Pure, NoAlloc, NoLock]
    internal static bool AcceptOrigin(bool safeMethod, bool upgrade, bool matches)
    {
        Contract.Ensures(Contract.Result<bool>() == (matches || (safeMethod && !upgrade)));
        return safeMethod && !upgrade || matches;
    }
}
