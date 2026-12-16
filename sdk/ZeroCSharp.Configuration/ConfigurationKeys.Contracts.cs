using System.Diagnostics.Contracts;

namespace Microsoft.Extensions.Configuration;

internal static class ConfigurationKeys
{
    // Numeric children precede named ones. Do not subtract signed keys:
    // MinValue and MaxValue can occur in the same section.
    [Pure, NoAlloc, NoLock]
    internal static int CompareNumbers(int left, int right)
    {
        Contract.Ensures(Contract.Result<int>() ==
            ((long)left - right < 0 ? -1 : (long)left - right > 0 ? 1 : 0));
        return left < right ? -1 : left > right ? 1 : 0;
    }

    // For --key=value, /key=value or key=value, split at the first '='.
    // A switch without '=' takes the next argument. Ignore a bare word.
    [Pure, NoAlloc, NoLock]
    internal static int KeyLength(int length, int prefix, int equals)
    {
        Contract.Requires(length >= 0 && prefix >= 0 && prefix <= length);
        Contract.Requires(equals == -1 || (equals >= prefix && equals < length));
        Contract.Ensures(Contract.Result<int>() == -1
            ? prefix == 0 && equals == -1
            : Contract.Result<int>() >= 0 && (prefix > 0 || equals >= 0) &&
              prefix + Contract.Result<int>() == (equals < 0 ? length : equals));
        Contract.Ensures(Contract.Result<int>() <= length - prefix);

        if (equals >= 0) return equals - prefix;
        return prefix == 0 ? -1 : length - prefix;
    }
}
