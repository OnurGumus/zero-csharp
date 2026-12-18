// Model successful atomic head operations in their serialization order.
// Addresses are distinct nonempty values, never dereferenced here.
static class InboxSpecs
{
    // A post can precede the attempt to spin, race its final exchange,
    // or follow it. In all cases exactly one path owns this node.
    [Prove, NoAlloc]
    static bool InboxWakeOwnership(long node, bool early, bool beforeExchange)
    {
        Prove.Assume(node != InboxState.Parked && node != InboxState.Spinning);
        long head = early ? node : InboxState.Parked;
        bool wake = early && InboxState.NeedsWake(InboxState.Parked);
        long direct = 0;
        if (head == InboxState.Parked)
        {
            head = InboxState.Spinning;
            if (beforeExchange)
            {
                wake = InboxState.NeedsWake(head);
                head = node;
            }
            direct = InboxState.List(head);
            head = InboxState.Parked;
            if (!beforeExchange)
            {
                wake = InboxState.NeedsWake(head);
                head = node;
            }
        }
        return wake ? direct == 0 && head == node : direct == node && head == 0;
    }

    // The second post links to the first unless the owner has taken it.
    // A detached node must never appear in the next batch.
    [Prove, NoAlloc]
    static bool InboxBatchDelivery(long first, long second, bool spinning, bool detach)
    {
        Prove.Assume(first != 0 && first != -1 && second != 0 && second != -1 && first != second);
        long empty = spinning ? InboxState.Spinning : InboxState.Parked;
        long firstNext = InboxState.List(empty);
        long previous = detach ? InboxState.Parked : first;
        long secondNext = InboxState.List(previous);
        int bytes = (InboxState.NeedsWake(empty) ? 1 : 0) +
            (InboxState.NeedsWake(previous) ? 1 : 0);
        return firstNext == 0 && secondNext != second &&
            (detach ? secondNext == 0 : secondNext == first) &&
            bytes + (spinning ? 1 : 0) == (detach ? 2 : 1);
    }

    [Prove, NoAlloc]
    static bool InboxFairness(long now, long lastWait, long lastPoll, bool delivered, bool others)
    {
        Prove.Assume(now >= 0 && lastWait >= 0 && lastPoll >= 0);
        // Check both edges of the burst window. Always declining to spin
        // would satisfy the fairness limit but disable direct handoffs.
        bool burst = lastWait > 0 && now >= lastWait && now - lastWait <= 25_000;
        bool pollDue = others && (now < lastPoll || now - lastPoll >= 100_000);
        return InboxState.CanSpin(now, lastWait, lastPoll, delivered, others)
            == (delivered && burst && !pollDue);
    }
}
