using System;
using System.Runtime;

static class AsyncFlowSpecs
{
    // A successful capture forces a private copy on the next write.
    // Giving up that share leaves the original map alive and unchanged.
    [Prove, NoAlloc]
    static bool AsyncFlowCapture(int owners)
    {
        Prove.Assume(owners > 0);
        int shared = AsyncFlowRules.Capture(owners);
        if (shared == 0)
            return owners == int.MaxValue;
        return shared > owners && AsyncFlowRules.MustCopy(shared)
            && shared - 1 == owners && AsyncFlowRules.MustCopy(owners) == (owners != 1);
    }

    // Even on a narrow target, allocating a header and an unboxed T
    // cannot wrap and leave a short buffer for the write.
    [Prove, NoAlloc]
    static bool AsyncFlowSlot(nuint header, nuint size, nuint index)
    {
        Prove.Assume(header > 0 && index < size);
        nuint bytes = AsyncFlowRules.SlotBytes(header, size);
        if (bytes == 0)
            return header + size < header;
        return bytes - header == size && header + index >= header && header + index < bytes;
    }
}
