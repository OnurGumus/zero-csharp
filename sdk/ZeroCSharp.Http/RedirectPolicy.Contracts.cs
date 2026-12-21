using System.Diagnostics.Contracts;

namespace System.Net.Http;

internal static class RedirectPolicy
{
    [Pure, NoAlloc, NoLock]
    internal static bool Follow(int status, int remaining)
    {
        Contract.Ensures(Contract.Result<bool>() ==
            (remaining > 0 && (status == 300 || status == 301 || status == 302 ||
                status == 303 || status == 307 || status == 308)));
        return remaining > 0 && status is >= 300 and <= 303 or 307 or 308;
    }

    [Pure, NoAlloc, NoLock]
    internal static bool ChangeToGet(int status, bool post, bool getOrHead)
    {
        Contract.Ensures(Contract.Result<bool>() ==
            (status == 303 ? !getOrHead : post && status >= 300 && status <= 302));
        return (post && status is 300 or 301 or 302) || (status == 303 && !getOrHead);
    }
}
