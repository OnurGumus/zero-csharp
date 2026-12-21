using System.Diagnostics.Contracts;

namespace System.Net.Http;

internal static class RedirectPolicy
{
    [Pure, NoAlloc, NoLock]
    internal static bool ValidEscape(ReadOnlySpan<char> target, int index)
    {
        Contract.Requires(index >= 0 && index < target.Length);
        Contract.Ensures(Contract.Result<bool>() == (target.Length - index >= 3 &&
            target[index] == '%' && char.IsAsciiHexDigit(target[index + 1]) &&
            char.IsAsciiHexDigit(target[index + 2])));
        return target.Length - index >= 3 && target[index] == '%' &&
            char.IsAsciiHexDigit(target[index + 1]) && char.IsAsciiHexDigit(target[index + 2]);
    }

    // Match only whole dot segments. Decoding the path first would also
    // turn escaped slashes into separators and change ordinary filenames.
    [Pure, NoAlloc, NoLock]
    internal static int DotCount(ReadOnlySpan<char> part)
    {
        if (part.Length == 0) return 0;
        int first = DotWidth(part, 0);
        if (first == 0) return 0;
        if (first == part.Length) return 1;
        return first + DotWidth(part, first) == part.Length ? 2 : 0;
    }

    static int DotWidth(ReadOnlySpan<char> part, int start)
    {
        if (part[start] == '.') return 1;
        return part.Length - start >= 3 && part[start] == '%' &&
            part[start + 1] == '2' && part[start + 2] is 'e' or 'E' ? 3 : 0;
    }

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
