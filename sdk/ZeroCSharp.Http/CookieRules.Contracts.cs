using System.Diagnostics.Contracts;

namespace System.Net.Http;

internal static class CookieRules
{
    // Only a nonempty name followed by '=' can introduce a value.
    [Pure, NoAlloc, NoLock]
    internal static int ValueStart(int length, int equals)
    {
        Contract.Requires(length >= 0);
        Contract.Ensures(Contract.Result<int>() ==
            (equals > 0 && equals < length ? equals + 1 : -1));
        return equals > 0 && equals < length ? equals + 1 : -1;
    }

    // Widen before adding the lengths of the four slices in one slot.
    [Pure, NoAlloc, NoLock]
    internal static bool Fits(int capacity, int host, int path, int site, int pair)
    {
        Contract.Requires(capacity >= 0 && host >= 0 && path >= 0 && site >= 0 && pair >= 0);
        Contract.Ensures(Contract.Result<bool>() == ((long)host + path + site + pair <= capacity));
        return (long)host + path + site + pair <= capacity;
    }

    // Shared by the server serializer and native client's Set-Cookie reader.
    [Pure, NoAlloc, NoLock]
    internal static bool Accept(bool secure, bool httpOnly, bool root, bool domain,
        bool partitioned, bool none, bool securePrefix, bool hostPrefix, bool httpPrefix)
    {
        Contract.Ensures(Contract.Result<bool>() ==
            ((!partitioned || secure) && (!none || secure) && (!securePrefix || secure) &&
             (!hostPrefix || secure && root && !domain) && (!httpPrefix || secure && httpOnly)));
        if (hostPrefix && (!root || domain) || httpPrefix && !httpOnly) return false;
        return secure || !(none || partitioned || hostPrefix || httpPrefix || securePrefix);
    }

    [Pure, NoAlloc, NoLock]
    internal static bool CanSend(bool secure, bool https, bool allowsCrossSite, bool sameSite,
        bool partitioned, bool matchesPartition)
    {
        Contract.Ensures(Contract.Result<bool>() == ((!secure || https) &&
            (sameSite || allowsCrossSite) && (!partitioned || matchesPartition)));
        if (secure && !https) return false;
        if (partitioned && !matchesPartition) return false;
        return sameSite || allowsCrossSite;
    }
}
