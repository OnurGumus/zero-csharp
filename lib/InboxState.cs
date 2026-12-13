// Shared with scripts/prove/specs/Inbox.cs. An empty head says whether
// the owner needs a pipe byte. A nonempty head is always a node address.
internal static class InboxState
{
    internal const long Parked = 0;
    internal const long Spinning = -1; // cannot be an aligned node

    // Nanoseconds. Only spin in a burst. Give other descriptors a poll
    // at least every 100 us even when all handoffs succeed directly.
    internal const long SpinBudget = 4_000;
    internal static bool CanSpin(long now, long previous, long lastPoll, bool delivered, bool otherWaiters)
        => delivered && previous > 0 && (ulong)(now - previous) <= 25_000 &&
            (!otherWaiters || (ulong)(now - lastPoll) < 100_000);

    internal static long List(long head) => head == Spinning ? 0 : head;
    internal static bool NeedsWake(long previous) => previous == Parked;
}
