// Compiled by scripts/prove/specs too. Each owner is a running step,
// a caller waiting for it to return, or a suspended continuation.
namespace System.Runtime
{
    internal static class AsyncFlowRules
    {
        internal static int Capture(int owners) =>
            owners == int.MaxValue ? 0 : owners + 1;

        internal static bool MustCopy(int owners) => owners > 1;

        internal static nuint SlotBytes(nuint header, nuint value) =>
            value > ~(nuint)0 - header ? 0 : header + value;
    }
}
