using System;
using System.Diagnostics.Contracts;
using System.Net.Http;
using System.Text.Json;

namespace TodoMvc;

// Keep the last confirmed list, including rows hidden by the current tab.
// Only value types and copied characters survive a request's object scope.
sealed class TodoViewModel
{
    const string Api = "/api/todos";
    // JSON can escape each UTF-16 unit as six bytes. Allow room for
    // the property names, row number, ID and completion flag too.
    const int ViewHeader = 256;
    const int RowOverhead = 100;
    const int MaxResponse = Rules.Capacity * (6 * Rules.MaxTitle + RowOverhead);
    readonly HttpClient _client = new() { MaxResponseContentBufferSize = MaxResponse };
    readonly Arena _requests = Arena.Create(64 * 1024);
    readonly long[] _ids = new long[Rules.Capacity];
    readonly bool[] _done = new bool[Rules.Capacity];
    readonly int[] _lengths = new int[Rules.Capacity];
    readonly char[] _titles = new char[Rules.Capacity * Rules.MaxTitle];
    int _count;
    int _editing = -1;
    int _failure;
    bool _loaded;

    // Size the output once per confirmed list, including the view header.
    public int ViewCapacity { get; private set; } = ViewHeader;

    [Pure, NoAlloc]
    static int TitleOffset(int row)
    {
        Contract.Requires(row >= 0 && row < Rules.Capacity);
        Contract.Ensures(Contract.Result<int>() == row * Rules.MaxTitle);
        Contract.Ensures(Contract.Result<int>() >= 0 &&
            Contract.Result<int>() + Rules.MaxTitle <= Rules.Capacity * Rules.MaxTitle);

        return row * Rules.MaxTitle;
    }

    ReadOnlySpan<char> Title(int row) =>
        _titles.AsSpan(TitleOffset(row), _lengths[row]);

    [Pure, NoAlloc]
    bool Valid(int row)
    {
        Contract.Requires(_count >= 0 && _count <= Rules.Capacity);
        Contract.Ensures(Contract.Result<bool>() == (row >= 0 && row < _count));
        return (uint)row < (uint)_count;
    }

    [NoAlloc]
    public void Begin(int row)
    {
        Contract.Requires(_count >= 0 && _count <= Rules.Capacity);
        Contract.Requires(_editing == -1 || (_editing >= 0 && _editing < _count));
        Contract.Ensures(_count == Contract.OldValue(_count));
        Contract.Ensures(_editing == (row >= 0 && row < _count
            ? row : Contract.OldValue(_editing)));
        Contract.Ensures(_editing == -1 || (_editing >= 0 && _editing < _count));

        if (Valid(row)) _editing = row;
    }

    [NoAlloc]
    public void Cancel()
    {
        Contract.Ensures(_editing == -1);
        Contract.Ensures(_count == Contract.OldValue(_count));
        _editing = -1;
    }

    // -1 creates a task. Only the current editor can save an existing row.
    [Pure, NoAlloc]
    bool CanChange(int row)
    {
        Contract.Requires(_count >= 0 && _count <= Rules.Capacity);
        Contract.Ensures(Contract.Result<bool>() ==
            (row == -1 || (row >= 0 && row < _count && row == _editing)));

        return row == -1 || (Valid(row) && row == _editing);
    }

    public bool Change(ReadOnlySpan<char> input, int row)
    {
        if (!CanChange(row)) return false;
        bool editing = row != -1;
        if (editing && input.SequenceEqual(Title(row)))
        {
            Cancel();
            return false;
        }
        var title = input.Trim();
        switch (Rules.Title(title.Length, editing))
        {
            case Rules.Operation.Delete:
                return Delete(row);
            case Rules.Operation.Add:
                return Send(HttpMethod.Post, row, title);
            case Rules.Operation.Rename:
                return Send(HttpMethod.Put, row, title);
            default:
                return false;
        }
    }

    public bool Refresh() => Send(HttpMethod.Get);
    public bool Delete(int row) => Valid(row) && Send(HttpMethod.Delete, row);
    public bool Clear() => Send(HttpMethod.Delete);
    public bool Toggle(int row, int value)
    {
        var change = Rules.Completion(value, row == -1);
        return (change.Op == Rules.Operation.SetAll ||
            (change.Op == Rules.Operation.SetDone && Valid(row))) &&
            Send(HttpMethod.Patch, row, change.Done ? "1" : "0");
    }

    bool Send(HttpMethod method, int row = -1,
        ReadOnlySpan<char> body = default)
    {
        Contract.Assert(row == -1 || Valid(row));
        // JSPI suspends this scope during Fetch. zero-dom serializes calls.
        // SAFETY: no request, response or decoded string escapes this scope.
        Arena.ObjectScope scope;
        unsafe { scope = _requests.OpenObjectScope(); }
        using (scope)
        {
            string url = row == -1 ? Api : Api + "/" + _ids[row].ToString();
            using var request = new HttpRequestMessage(method, url);
            request.Headers.Add("X-Todo", "1");
            if (!body.IsEmpty) request.Content = new StringContent(new string(body));
            if (!_client.TrySend(request, out var reply, out _)) return Reject(-1);
            using (reply)
            {
                if (!reply.IsSuccessStatusCode) return Reject((int)reply.StatusCode);
                if (!ReadList(reply.Content.ReadAsByteArray())) return Reject(-2);
                return true;
            }
        }
    }

    [NoAlloc]
    bool Reject(int reason)
    {
        Contract.Ensures(!Contract.Result<bool>() && _failure == reason);
        Contract.Ensures(_count == Contract.OldValue(_count));
        Contract.Ensures(_editing == Contract.OldValue(_editing));
        Contract.Ensures(_loaded == Contract.OldValue(_loaded));
        Contract.Ensures(ViewCapacity == Contract.OldValue(ViewCapacity));

        _failure = reason;
        return false;
    }

    [Pure, NoAlloc]
    static bool ValidCount(int count)
    {
        Contract.Ensures(Contract.Result<bool>() ==
            (count >= 0 && count <= Rules.Capacity));
        return (uint)count <= Rules.Capacity;
    }

    [Pure, NoAlloc]
    static bool ValidTask(long previous, long id, int length)
    {
        Contract.Ensures(Contract.Result<bool>() ==
            (id > 0 && id > previous && length >= 1 && length <= Rules.MaxTitle));
        return id > 0 && id > previous && length is > 0 and <= Rules.MaxTitle;
    }

    [Pure, NoAlloc]
    static int IncludeTitle(int read, int capacity, int length)
    {
        Contract.Requires(read >= 0 && read < Rules.Capacity);
        Contract.Requires(capacity >= ViewHeader &&
            capacity <= ViewHeader + read * (RowOverhead + 6 * Rules.MaxTitle));
        Contract.Requires(length > 0 && length <= Rules.MaxTitle);
        Contract.Ensures(Contract.Result<int>() == capacity + RowOverhead + 6 * length);
        Contract.Ensures(Contract.Result<int>() <=
            ViewHeader + (read + 1) * (RowOverhead + 6 * Rules.MaxTitle));
        Contract.Ensures(Contract.Result<int>() <= ViewHeader + MaxResponse);

        return capacity + RowOverhead + 6 * length;
    }

    // Publish only after every row has been validated and copied.
    [NoAlloc]
    void Confirm(int count, int capacity)
    {
        Contract.Requires(count >= 0 && count <= Rules.Capacity);
        Contract.Requires(capacity >= ViewHeader &&
            capacity <= ViewHeader + MaxResponse);
        Contract.Ensures(_count == count && _editing == -1);
        Contract.Ensures(_loaded && _failure == 0);
        Contract.Ensures(ViewCapacity == capacity);

        _count = count;
        _editing = -1;
        _loaded = true;
        _failure = 0;
        ViewCapacity = capacity;
    }

    // Validate the entire response before replacing any confirmed rows.
    bool ReadList(byte[] bytes)
    {
        using var doc = JsonDocument.Parse(bytes);
        var list = doc.RootElement;
        if (list.ValueKind != JsonValueKind.Array) return false;
        int count = list.GetArrayLength();
        if (!ValidCount(count)) return false;
        var ids = new long[count];
        var titles = new string[count];
        var done = new bool[count];
        int i = 0;
        foreach (var task in list.EnumerateArray())
        {
            if (task.ValueKind != JsonValueKind.Object ||
                !task.TryGetProperty("id", out var id) ||
                id.ValueKind != JsonValueKind.String ||
                !long.TryParse(id.GetString(), out ids[i]) ||
                !task.TryGetProperty("title", out var title) ||
                title.ValueKind != JsonValueKind.String ||
                !task.TryGetProperty("done", out var flag) ||
                flag.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                return false;
            titles[i] = title.GetString();
            if (!ValidTask(i == 0 ? 0 : ids[i - 1], ids[i], titles[i].Length))
                return false;
            done[i++] = flag.GetBoolean();
        }
        Contract.Assert(i == count);
        int capacity = ViewHeader;
        ids.AsSpan().CopyTo(_ids);
        done.AsSpan().CopyTo(_done);
        for (i = 0; i < count; i++)
        {
            _lengths[i] = titles[i].Length;
            capacity = IncludeTitle(i, capacity, _lengths[i]);
            titles[i].AsSpan().CopyTo(_titles.AsSpan(TitleOffset(i)));
        }
        Confirm(count, capacity);
        return true;
    }

    string Error => _failure switch
    {
        0 => "",
        -1 => "Could not reach your list. Check the server and refresh.",
        409 => "List full. Delete a task first.",
        404 => "That task has been deleted. Refresh the list.",
        _ => "Could not update your list. Check the server and refresh."
    };

    // Lit gets only the selected rows and presentation state. IDs stay
    // decimal strings in the browser, even above Number.MAX_SAFE_INTEGER.
    public void WriteView(Utf8JsonWriter json, int tab)
    {
        json.WriteStartObject();
        json.WriteBoolean("loaded", _loaded);
        json.WriteString("error", Error);
        json.WriteNumber("edit", _editing);
        json.WriteNumber("tab", tab);
        json.WriteStartArray("visible");
        int active = 0, visible = 0;
        Span<char> id = stackalloc char[19];
        for (int i = 0; i < _count; i++)
        {
            var next = Rules.Project(tab, _done[i], visible, active);
            active = next.Active;
            if (next.Visible == visible) continue;
            visible = next.Visible;
            _ids[i].TryFormat(id, out int length);
            json.WriteStartObject();
            json.WriteNumber("row", i);
            json.WriteString("id", id[..length]);
            json.WriteString("title", Title(i));
            json.WriteBoolean("done", _done[i]);
            json.WriteEndObject();
            // Bound the writer's staging buffer even for a full list.
            if (json.BytesPending >= 2048) json.Flush();
        }
        Contract.Assert((uint)visible <= (uint)_count);
        Contract.Assert((uint)active <= (uint)_count);
        json.WriteEndArray();
        json.WriteStartArray("counts");
        json.WriteNumberValue(_count);
        json.WriteNumberValue(active);
        json.WriteNumberValue(_count - active);
        json.WriteEndArray();
        json.WriteEndObject();
    }
}
