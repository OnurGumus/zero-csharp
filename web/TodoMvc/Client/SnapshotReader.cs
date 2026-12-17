using System;
using System.Text.Json;

namespace TodoMvc;

// Stage the whole response inside the request arena. A malformed document
// or an invalid string must leave the last confirmed list untouched.
ref struct SnapshotReader
{
    readonly byte[] _bytes;
    readonly Span<Rules.Item> _rows;
    int _count;
    bool _valid;

    SnapshotReader(byte[] bytes, Span<Rules.Item> rows)
    {
        _bytes = bytes;
        _rows = rows;
    }

    // docs:try-read
    static readonly CatchAction<SnapshotReader> Read =
        static (ref SnapshotReader reader) => reader._valid = reader.Parse();

    public static bool TryRead(byte[] bytes, Span<Rules.Item> rows, out int count)
    {
        var reader = new SnapshotReader(bytes, rows);
        var error = Catch.Run(ref reader, Read);
        // String decoding is lazy and can fail after Parse succeeds.
        if (error != null &&
            error is not (JsonException or InvalidOperationException))
            throw error;
        count = reader._count;
        return error == null && reader._valid;
    }
    // docs:end

    bool Parse()
    {
        using var doc = JsonDocument.Parse(_bytes);
        var list = doc.RootElement;
        if (list.ValueKind != JsonValueKind.Array ||
            list.GetArrayLength() > _rows.Length) return false;
        foreach (var task in list.EnumerateArray())
        {
            if (task.ValueKind != JsonValueKind.Object ||
                task.GetPropertyCount() != 3 ||
                !task.TryGetProperty("id", out var id) ||
                id.ValueKind != JsonValueKind.String ||
                !long.TryParse(id.GetString(), out long number) ||
                !task.TryGetProperty("title", out var title) ||
                title.ValueKind != JsonValueKind.String ||
                !task.TryGetProperty("done", out var done) ||
                done.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                return false;
            var text = title.GetString();
            if (text.AsSpan().Trim().Length != text.Length || text.Contains('\0'))
                return false;
            _rows[_count++] = new(number, text, done.GetBoolean());
        }
        return true;
    }
}
