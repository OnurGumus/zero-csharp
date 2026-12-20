using System.Diagnostics.Contracts;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    // A saved state selects its own dispatch entry. A negative state
    // (running or finished) and a missing entry have no resume target.
    internal static int ResumeTarget(int state, int count)
    {
        Contract.Ensures(Contract.Result<int>() ==
            (state >= 0 && state < count ? state : -1));
        if (count <= 0 || (uint)state >= (uint)count) return -1;
        return state;
    }
}
