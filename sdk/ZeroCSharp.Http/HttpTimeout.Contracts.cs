using System.Diagnostics.Contracts;

namespace System.Net.Http;

internal static class HttpTimeout
{
    // Zero means the request deadline has passed. Never pass a zero
    // timeout to a socket, where it would mean an unbounded wait.
    [Pure, NoAlloc, NoLock]
    internal static int RemainingMilliseconds(int timeout, long elapsed)
    {
        Contract.Requires(timeout > 0 && elapsed >= 0);
        Contract.Ensures(Contract.Result<int>() ==
            (elapsed >= timeout ? 0 : timeout - elapsed));
        return elapsed >= timeout ? 0 : timeout - (int)elapsed;
    }
}
