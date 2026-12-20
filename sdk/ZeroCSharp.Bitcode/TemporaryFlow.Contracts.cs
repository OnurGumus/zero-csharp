namespace ZeroBitcode;

// An alias may point into the round, but it could also be an older
// object supplied to a constructor. Only a known allocation can own
// another temporary reference.
internal enum TemporaryOrigin { Outside, Allocation, Alias }

internal static class TemporaryFlow
{
    // A reference is safe to publish only if every path is outside the
    // round. It can own temporaries only if every path allocated it here.
    internal static TemporaryOrigin Join(TemporaryOrigin a, TemporaryOrigin b) =>
        a == b ? a : TemporaryOrigin.Alias;

    internal static TemporaryOrigin Read(TemporaryOrigin owner, bool scalar) =>
        scalar || owner == TemporaryOrigin.Outside ? TemporaryOrigin.Outside : TemporaryOrigin.Alias;

    internal static bool CanStore(TemporaryOrigin receiver, TemporaryOrigin value) =>
        value == TemporaryOrigin.Outside || receiver == TemporaryOrigin.Allocation;
}
