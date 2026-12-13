using System.Data;
using Microsoft.Extensions.Caching.Memory;
using System.IO.Compression;
using System.Net.Http;

static class OptionalLibraries
{
    // After an accepted write the updated position fits in a classic ZIP
    // directory field and cannot be mistaken for a ZIP64 marker.
    [Prove]
    static bool ZipPositionFits(long position, int count)
    {
        Prove.Assume(count >= 0);
        if (!Zip32.CanAppendZipData(position, count)) return true;
        return checked((uint)(position + count)) < uint.MaxValue;
    }

    // The old guard could accept a stream starting near long.MaxValue.
    [ProveFails("returns false")]
    static bool ZipUncheckedEnd(long position, int count)
    {
        Prove.Assume(position >= 0 && count >= 0);
        if (position + count >= uint.MaxValue) return true;
        return Zip32.CanAppendZipData(position, count);
    }

    [Prove]
    static bool CacheAdditionFits(long used, long size, long limit)
    {
        Prove.Assume(used >= 0 && size >= 0 && limit >= 0);
        if (!CacheCapacity.FitsCacheLimit(used, size, limit)) return true;
        return checked(used + size) <= limit;
    }

    // An accepted prefix can be fed to the next step. Neither step can
    // turn an oversized chunk into the zero terminator by wrapping.
    [Prove]
    static bool ChunkLengthFits(int prefix, byte next, int remaining)
    {
        Prove.Assume(prefix >= 0 && remaining >= 0);
        int high = ChunkSize.AppendChunkDigit(prefix, next >> 4, remaining);
        int length = high < 0 ? -1 : ChunkSize.AppendChunkDigit(high, next & 15, remaining);
        long expected = (long)prefix * 256 + next;
        return expected > remaining ? length == -1 : length == expected;
    }
}

static class DatabaseSpecs
{
    [Prove]
    static bool DatabaseTerminatorFits(int bytes)
    {
        Prove.Assume(bytes >= 0);
        int size = System.Data.DatabaseBounds.BufferSize(bytes);
        if (size < 0) return bytes == int.MaxValue;
        return checked(bytes + 1) == size && bytes < size;
    }

    [Prove]
    static bool DatabaseColumnFits(int ordinal, int count)
    {
        Prove.Assume(count >= 0);
        if (!System.Data.DatabaseBounds.ValidColumn(ordinal, count))
            return ordinal < 0 || ordinal >= count;
        return checked(ordinal + 1) <= count && ordinal >= 0;
    }

    [Prove]
    static bool DatabaseIsolation(int raw)
    {
        var level = (IsolationLevel)raw;
        bool standard = level == IsolationLevel.ReadUncommitted ||
            level == IsolationLevel.ReadCommitted || level == IsolationLevel.RepeatableRead ||
            level == IsolationLevel.Serializable;
        var sqlite = Microsoft.Data.Sqlite.SqliteIsolation.Effective(level);
        var pg = Npgsql.PgIsolation.Effective(level);
        if (level == IsolationLevel.Unspecified)
            return sqlite == IsolationLevel.Serializable && pg == IsolationLevel.ReadCommitted;
        if (standard) return sqlite == IsolationLevel.Serializable && pg == level;
        return sqlite == IsolationLevel.Chaos &&
            pg == (level == IsolationLevel.Snapshot ? level : IsolationLevel.Chaos);
    }
}
