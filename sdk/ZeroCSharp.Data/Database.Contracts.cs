using System.Diagnostics.Contracts;

namespace System.Data;

public enum IsolationLevel
{
    Unspecified = -1, Chaos = 16, ReadUncommitted = 256, ReadCommitted = 4096,
    RepeatableRead = 65536, Serializable = 1048576, Snapshot = 16777216
}

internal static class DatabaseBounds
{
    // Reserve a C string terminator, including for the empty string.
    internal static int BufferSize(int bytes)
    {
        Contract.Requires(bytes >= 0);
        Contract.Ensures(Contract.Result<int>() ==
            (bytes == int.MaxValue ? -1 : bytes + 1));
        return bytes == int.MaxValue ? -1 : bytes + 1;
    }

    // Readers must reject negative ordinals before calling a native accessor.
    internal static bool ValidColumn(int ordinal, int count)
    {
        Contract.Requires(count >= 0);
        Contract.Ensures(Contract.Result<bool>() == (ordinal >= 0 && ordinal < count));
        return (uint)ordinal < (uint)count;
    }
}
