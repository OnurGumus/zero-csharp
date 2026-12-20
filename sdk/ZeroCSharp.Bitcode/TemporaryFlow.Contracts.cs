namespace ZeroBitcode;

// An alias may point into the round, but it could also be an older
// object supplied to a constructor. Only a known allocation can own
// another temporary reference.
internal enum TemporaryOrigin { Outside, Allocation, Alias }

internal static class TemporaryFlow
{
    internal static TemporaryOrigin Read(TemporaryOrigin owner, bool scalar) =>
        scalar || owner == TemporaryOrigin.Outside ? TemporaryOrigin.Outside : TemporaryOrigin.Alias;

    internal static bool CanStore(TemporaryOrigin receiver, TemporaryOrigin value) =>
        value == TemporaryOrigin.Outside || receiver == TemporaryOrigin.Allocation;
}
