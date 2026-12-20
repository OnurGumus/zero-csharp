// Also compiled into scripts/prove/specs. A real fault takes precedence
// over a cancellation observed while draining the group.
internal static class TemporaryOutcome
{
    [NoThrow, NoAlloc]
    internal static bool Replace(bool haveError, bool wasCanceled, bool newCancellation)
        => !haveError || (wasCanceled && !newCancellation);

    [NoThrow, NoAlloc]
    internal static bool CanStart(bool sealedGroup, bool canceled)
        => !sealedGroup && !canceled;
}
