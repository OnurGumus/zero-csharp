using System.Diagnostics.Contracts;

namespace Microsoft.AspNetCore.Http;

internal static class EventStreamBounds
{
    // UTF-8 needs at most three bytes per UTF-16 code unit. When a full
    // slice ends in a high surrogate, leave it for the next slice.
    [Pure, NoAlloc, NoLock]
    internal static int TextCount(int length, int room, bool split)
    {
        Contract.Requires(length > 0 && room >= 6);
        Contract.Ensures(Contract.Result<int>() > 0 && Contract.Result<int>() <= length);
        Contract.Ensures(Contract.Result<int>() <= room / 3);
        Contract.Ensures(Contract.Result<int>() == (length <= room / 3 ? length :
            room / 3 - (split ? 1 : 0)));
        int fit = room / 3;
        return length <= fit ? length : split ? fit - 1 : fit;
    }

    [Pure, NoAlloc, NoLock]
    internal static int AfterBreak(int index, int length, bool crlf)
    {
        Contract.Requires(index >= 0 && index < length);
        Contract.Requires(!crlf || index < length - 1);
        Contract.Ensures(Contract.Result<int>() > index && Contract.Result<int>() <= length);
        Contract.Ensures(Contract.Result<int>() == index + (crlf ? 2 : 1));
        return index + (crlf ? 2 : 1);
    }
}
