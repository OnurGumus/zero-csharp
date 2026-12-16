using System;
using System.Text;

namespace TodoMvc;

// A failed JsonDocument.Parse traps the WASM instance. Read the flat
// snapshot schema without throwing, staging rows in the request arena.
ref struct SnapshotReader
{
    readonly string _text;
    int _at;

    SnapshotReader(string text) => _text = text;

    public static bool TryRead(byte[] bytes, Span<Rules.Item> rows, out int count)
    {
        count = 0;
        string text = Encoding.UTF8.GetString(bytes);
        // The decoder replaces invalid UTF-8. Only round-trip when we
        // need to distinguish that from a literal replacement character.
        if (text.Contains('\uFFFD') &&
            !bytes.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(text)))
            return false;

        var reader = new SnapshotReader(text);
        if (!reader.Take("[")) return false;
        if (!reader.Take("]"))
        {
            do
            {
                if (count == rows.Length || !reader.Task(out rows[count]))
                    return false;
                count++;
            } while (reader.Take(","));
            if (!reader.Take("]")) return false;
        }
        reader.Space();
        return reader._at == text.Length;
    }

    void Space()
    {
        while (_at < _text.Length && _text[_at] is ' ' or '\t' or '\n' or '\r')
            _at++;
    }

    bool Take(string token)
    {
        Space();
        if (_text.Length - _at < token.Length ||
            !_text.AsSpan(_at, token.Length).SequenceEqual(token.AsSpan()))
            return false;
        _at += token.Length;
        return true;
    }

    bool Task(out Rules.Item item)
    {
        item = default;
        if (!Take("{")) return false;
        long id = 0;
        string title = null;
        bool? done = null;
        do
        {
            if (!Quoted(out string key) || !Take(":")) return false;
            switch (key)
            {
                case "id" when id == 0:
                    if (!Quoted(out string number) ||
                        !long.TryParse(number, out id) || id <= 0) return false;
                    break;
                case "title" when title == null:
                    if (!Quoted(out title)) return false;
                    break;
                case "done" when !done.HasValue:
                    if (Take("true")) done = true;
                    else if (Take("false")) done = false;
                    else return false;
                    break;
                default:
                    return false;
            }
        } while (Take(","));
        if (!Take("}") || id == 0 || title == null || !done.HasValue)
            return false;
        item = new(id, title, done.Value);
        return true;
    }

    // All three field names and decimal IDs also fit the title buffer.
    bool Quoted(out string value)
    {
        value = null;
        if (!Take("\"")) return false;
        Span<char> buffer = stackalloc char[Rules.MaxTitle];
        int n = 0;
        bool high = false;
        while (_at < _text.Length)
        {
            char c = _text[_at++];
            if (c == '"')
            {
                if (high) return false;
                value = new string(buffer[..n]);
                return true;
            }
            if (c < ' ' || n == buffer.Length) return false;
            if (c == '\\' && !Escape(out c)) return false;
            if (high != char.IsLowSurrogate(c)) return false;
            high = char.IsHighSurrogate(c);
            buffer[n++] = c;
        }
        return false;
    }

    bool Escape(out char c)
    {
        c = default;
        if (_at == _text.Length) return false;
        char code = _text[_at++];
        if (code != 'u')
        {
            int i = "\"\\/bfnrt".IndexOf(code);
            if (i < 0) return false;
            c = "\"\\/\b\f\n\r\t"[i];
            return true;
        }
        if (_text.Length - _at < 4) return false;
        for (int i = 0; i < 4; i++)
        {
            char digit = _text[_at++];
            int hex = "0123456789abcdef".IndexOf(char.ToLowerInvariant(digit));
            if (hex < 0) return false;
            c = (char)(c * 16 + hex);
        }
        return true;
    }
}
