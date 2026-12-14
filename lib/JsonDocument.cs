// JsonDocument: a JSON document read once, then looked at in any order, as
// .NET's System.Text.Json has it.
//
//   using JsonDocument document = JsonDocument.Parse(text);
//   JsonElement root = document.RootElement;
//   string name = root.GetProperty("name").GetString();
//   foreach (JsonElement tag in root.GetProperty("tags").EnumerateArray())
//       Console.WriteLine(tag.GetString());
//
// Parse reads the text with a Utf8JsonReader and keeps the UTF-8 bytes and
// one row per token: where it is, what it is and, for an object or array,
// how many items it has and where it ends. A JsonElement is the document
// and the number of a row, so finding a property or an element walks the
// rows, and a value (GetString, GetInt32) is read from the bytes when asked
// for. Nothing is made for a value that isn't looked at.
//
// The answers, and the exceptions with their messages, are .NET 11's:
// scripts/json-check compares them over random documents.
//
// What differs from .NET:
// - Dispose doesn't hand memory back (the document's arrays are wherever
//   objects go, an arena perhaps); a disposed document still throws
//   ObjectDisposedException when used, as on .NET.

#nullable enable annotations
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace System.Text.Json
{
    /// <summary>What a JsonElement is.</summary>
    public enum JsonValueKind : byte
    {
        Undefined = 0,
        Object = 1,
        Array = 2,
        String = 3,
        Number = 4,
        True = 5,
        False = 6,
        Null = 7,
    }

    /// <summary>What JsonDocument.Parse accepts beyond strict JSON.</summary>
    public struct JsonDocumentOptions
    {
        private int _maxDepth;
        private JsonCommentHandling _commentHandling;

        /// <summary>Whether a comma may follow the last item of an object or array.</summary>
        public bool AllowTrailingCommas { get; set; }

        /// <summary>Disallow (the default) or Skip: a document can't keep comments.</summary>
        public JsonCommentHandling CommentHandling
        {
            readonly get => _commentHandling;
            set
            {
                if (value == JsonCommentHandling.Allow)
                    throw new ArgumentOutOfRangeException(nameof(value), "Comments cannot be stored in a JsonDocument, only the Skip and Disallow comment handling modes are supported.");
                if ((byte)value > (byte)JsonCommentHandling.Allow)
                    throw new ArgumentOutOfRangeException(nameof(value));
                _commentHandling = value;
            }
        }

        /// <summary>How deep objects and arrays may nest; 0 (the default) means 64.</summary>
        public int MaxDepth
        {
            readonly get => _maxDepth;
            set
            {
                if (value < 0)
                    throw new ArgumentOutOfRangeException(nameof(value), "Max depth must be positive.");
                _maxDepth = value;
            }
        }

        internal readonly JsonReaderOptions ReaderOptions => new JsonReaderOptions
        {
            AllowTrailingCommas = AllowTrailingCommas,
            CommentHandling = _commentHandling,
            MaxDepth = _maxDepth,
        };
    }

    /// <summary>A JSON document, read once into rows, its values read when asked for.</summary>
    public sealed class JsonDocument : IDisposable
    {
        // One row per token, ends of objects and arrays included.
        internal struct Row
        {
            public int Start;     // the token's first byte: a string's opening quote
            public int Length;    // a string's or name's bytes inside the quotes; a number's or literal's
            public int Count;     // an object's properties, an array's elements
            public int End;       // an object's or array's: the row of its end
            public JsonTokenType Type;
            public bool Escaped;  // a string or name with escapes
        }

        private readonly ReadOnlyMemory<byte> _utf8;
        [ScopeSafe("rows grow while JsonDocument.Parse builds the document, before anyone else has it", nameof(Add))]
        private Row[] _rows;
        private int _count;
        private bool _disposed;

        private JsonDocument(ReadOnlyMemory<byte> utf8, int rowCapacity = -1)
        {
            _utf8 = utf8;
            _rows = new Row[rowCapacity < 0 ? Math.Max(8, utf8.Length / 8) : rowCapacity];
        }

        /// <summary>The document's value.</summary>
        public JsonElement RootElement
        {
            get
            {
                CheckNotDisposed();
                return new JsonElement(this, 0);
            }
        }

        /// <summary>The document is done with: using it afterwards throws ObjectDisposedException.</summary>
        public void Dispose() => _disposed = true;

        /// <summary>Writes the document's value with <paramref name="writer"/>.</summary>
        public void WriteTo(Utf8JsonWriter writer) => RootElement.WriteTo(writer);

        // ---- reading the text ----

        /// <summary>The document JSON text in UTF-8 <paramref name="utf8Json"/> holds; the bytes are kept, not copied.</summary>
        public static JsonDocument Parse(ReadOnlyMemory<byte> utf8Json, JsonDocumentOptions options = default)
        {
            var document = new JsonDocument(utf8Json);
            var reader = new Utf8JsonReader(utf8Json.Span, options.ReaderOptions);
            document.ReadValue(ref reader, true);
            // Throws at anything after the value but whitespace (and skipped comments).
            reader.Read();
            return document;
        }

        /// <summary>The document JSON text <paramref name="json"/> holds.</summary>
        public static JsonDocument Parse(ReadOnlyMemory<char> json, JsonDocumentOptions options = default)
        {
            byte[] utf8 = new byte[Encoding.UTF8.GetByteCount(json.Span)];
            Encoding.UTF8.GetBytes(json.Span, utf8);
            return Parse(new ReadOnlyMemory<byte>(utf8), options);
        }

        /// <summary>The document JSON text <paramref name="json"/> holds.</summary>
        public static JsonDocument Parse(string json, JsonDocumentOptions options = default)
        {
            if (json == null)
                throw new ArgumentNullException(nameof(json));
            return Parse(json.AsMemory(), options);
        }

        /// <summary>The document <paramref name="utf8Json"/> holds, read to its end.</summary>
        public static JsonDocument Parse(Stream utf8Json, JsonDocumentOptions options = default)
        {
            if (utf8Json == null)
                throw new ArgumentNullException(nameof(utf8Json));
            var buffer = new MemoryStream();
            utf8Json.CopyTo(buffer);
            ReadOnlySpan<byte> bytes = new ReadOnlySpan<byte>(buffer.GetBuffer(), 0, (int)buffer.Length);
            // A byte order mark, as .NET skips it.
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                bytes = bytes.Slice(3);
            return Parse(new ReadOnlyMemory<byte>(bytes.ToArray()), options);
        }

        /// <summary>The next value <paramref name="reader"/> has, as a document of its own; the reader is left on its last token.</summary>
        public static JsonDocument ParseValue(ref Utf8JsonReader reader)
        {
            if (reader.Options.CommentHandling == JsonCommentHandling.Allow)
                throw new ArgumentException("Comments cannot be stored in a JsonDocument, only the Skip and Disallow comment handling modes are supported.", nameof(reader));
            if (reader.TokenType == JsonTokenType.None || reader.TokenType == JsonTokenType.PropertyName)
            {
                if (!reader.Read())
                    throw new JsonException("Expected a value, but instead reached end of data. LineNumber: 0 | BytePositionInLine: 0.");
            }
            // The value's text, copied: the reader's span may not outlive this.
            Utf8JsonReader copy = reader;
            int start = (int)reader.TokenStartIndex;
            reader.Skip();
            int end = (int)reader.BytesConsumed;
            ReadOnlySpan<byte> text = copy.Buffer.Slice(start, end - start);
            var options = new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, MaxDepth = reader.Options.MaxDepth };
            return Parse(new ReadOnlyMemory<byte>(text.ToArray()), options);
        }

        /// <summary>ParseValue, or false when the reader has no whole value.</summary>
        public static bool TryParseValue(ref Utf8JsonReader reader, out JsonDocument document)
        {
            document = ParseValue(ref reader);
            return true;
        }

        private void ReadValue(ref Utf8JsonReader reader, bool first)
        {
            if (first)
                reader.Read();
            int depth = 0;
            Span<int> openSmall = stackalloc int[64];
            int[]? openLarge = null;
            Span<int> open = openSmall; // rows of the objects and arrays not yet ended
            do
            {
                JsonTokenType type = reader.TokenType;
                if (type == JsonTokenType.Comment)
                    continue;
                if (depth > 0 && type != JsonTokenType.EndObject && type != JsonTokenType.EndArray)
                {
                    ref Row container = ref _rows[open[depth - 1]];
                    bool inObject = container.Type == JsonTokenType.StartObject;
                    if (inObject ? type == JsonTokenType.PropertyName : true)
                        container.Count++;
                }
                int row = Add(ref reader, type);
                if (type == JsonTokenType.StartObject || type == JsonTokenType.StartArray)
                {
                    if (depth == open.Length)
                    {
                        openLarge = new int[open.Length * 2];
                        open.CopyTo(openLarge);
                        open = openLarge;
                    }
                    open[depth++] = row;
                }
                else if (type == JsonTokenType.EndObject || type == JsonTokenType.EndArray)
                {
                    _rows[open[--depth]].End = row;
                }
                if (depth == 0)
                    return;
            }
            while (reader.Read());
        }

        private int Add(ref Utf8JsonReader reader, JsonTokenType type)
        {
            if (_count == _rows.Length)
            {
                var rows = new Row[_rows.Length * 2];
                _rows.AsSpan().CopyTo(rows);
                _rows = rows;
            }
            ref Row row = ref _rows[_count];
            row.Start = (int)reader.TokenStartIndex;
            row.Length = reader.ValueSpan.Length;
            row.Type = type;
            row.Escaped = reader.ValueIsEscaped;
            row.Count = 0;
            row.End = _count;
            return _count++;
        }

        // ---- for JsonElement ----

        internal void CheckNotDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException("JsonDocument");
        }

        internal ref Row RowAt(int index)
        {
            CheckNotDisposed();
            return ref _rows[index];
        }

        internal ReadOnlySpan<byte> Bytes => _utf8.Span;

        // The text of the row's value: an object or array whole, a string with its quotes.
        internal ReadOnlySpan<byte> RawText(int index)
        {
            ref Row row = ref RowAt(index);
            switch (row.Type)
            {
                case JsonTokenType.StartObject:
                case JsonTokenType.StartArray:
                    return Bytes.Slice(row.Start, _rows[row.End].Start + 1 - row.Start);
                case JsonTokenType.String:
                case JsonTokenType.PropertyName:
                    return Bytes.Slice(row.Start, row.Length + 2);
                default:
                    return Bytes.Slice(row.Start, row.Length);
            }
        }

        // The row after the value at index: past an object's or array's end.
        internal int Next(int index)
        {
            ref Row row = ref _rows[index];
            return row.Type == JsonTokenType.StartObject || row.Type == JsonTokenType.StartArray ? row.End + 1 : index + 1;
        }

        // A reader on the value at index alone, after its first Read.
        internal Utf8JsonReader ReaderAt(int index)
        {
            var reader = new Utf8JsonReader(RawText(index));
            reader.Read();
            return reader;
        }

        // A reader on the property name at index, read as a string value.
        internal Utf8JsonReader NameReaderAt(int index)
        {
            ref Row row = ref RowAt(index);
            var reader = new Utf8JsonReader(Bytes.Slice(row.Start, row.Length + 2));
            reader.Read();
            return reader;
        }

        // Where the row's value ends in the bytes.
        internal int RawEnd(int index)
        {
            ref Row row = ref RowAt(index);
            switch (row.Type)
            {
                case JsonTokenType.StartObject:
                case JsonTokenType.StartArray:
                    return _rows[row.End].Start + 1;
                case JsonTokenType.String:
                case JsonTokenType.PropertyName:
                    return row.Start + row.Length + 2;
                default:
                    return row.Start + row.Length;
            }
        }

        // UTF-8 as a string, with .NET's exception for bytes that aren't UTF-8.
        internal static string Transcode(ReadOnlySpan<byte> utf8)
        {
            for (int i = 0; i < utf8.Length;)
            {
                if (JsonHelpers.DecodeUtf8(utf8, i, out int length) < 0)
                    throw new InvalidOperationException("Cannot transcode invalid UTF-8 JSON text to UTF-16 string.");
                i += length;
            }
            return Encoding.UTF8.GetString(utf8);
        }

        internal JsonDocument CloneValue(int index)
        {
            ReadOnlySpan<byte> text = RawText(index);
            int start = _rows[index].Start;
            int count = Next(index) - index;
            var clone = new JsonDocument(new ReadOnlyMemory<byte>(text.ToArray()), count);
            clone._count = count;
            for (int i = 0; i < count; i++)
            {
                Row row = _rows[index + i];
                row.Start -= start;
                row.End -= index;
                clone._rows[i] = row;
            }
            return clone;
        }
    }

    /// <summary>A value in a JsonDocument: an object, an array, a string, a number, true, false or null.</summary>
    // ISpanFormattable (not on .NET's) so that $"{element}" builds in zero
    // mode, whose interpolation takes only that; it gives ToString().
    public readonly struct JsonElement : ISpanFormattable
    {
        private readonly JsonDocument _parent;
        private readonly int _index;

        internal JsonElement(JsonDocument parent, int index)
        {
            _parent = parent;
            _index = index;
        }

        private JsonTokenType TokenType
        {
            get
            {
                if (_parent == null)
                    throw new InvalidOperationException("Operation is not valid due to the current state of the object.");
                return _parent.RowAt(_index).Type;
            }
        }

        /// <summary>What the value is; Undefined for a default JsonElement.</summary>
        public JsonValueKind ValueKind => _parent == null ? JsonValueKind.Undefined : Kind(_parent.RowAt(_index).Type);

        private static JsonValueKind Kind(JsonTokenType type) => type switch
        {
            JsonTokenType.StartObject => JsonValueKind.Object,
            JsonTokenType.StartArray => JsonValueKind.Array,
            JsonTokenType.String => JsonValueKind.String,
            JsonTokenType.PropertyName => JsonValueKind.String,
            JsonTokenType.Number => JsonValueKind.Number,
            JsonTokenType.True => JsonValueKind.True,
            JsonTokenType.False => JsonValueKind.False,
            JsonTokenType.Null => JsonValueKind.Null,
            _ => JsonValueKind.Undefined,
        };

        private static string KindName(JsonValueKind kind) => kind switch
        {
            JsonValueKind.Object => "Object",
            JsonValueKind.Array => "Array",
            JsonValueKind.String => "String",
            JsonValueKind.Number => "Number",
            JsonValueKind.True => "True",
            JsonValueKind.False => "False",
            JsonValueKind.Null => "Null",
            _ => "Undefined",
        };

        private InvalidOperationException WrongKind(string expected, JsonTokenType actual) =>
            new InvalidOperationException("The requested operation requires an element of type '" + expected + "', but the target element has type '" + KindName(Kind(actual)) + "'.");

        private JsonTokenType Expect(JsonTokenType expected, string name)
        {
            JsonTokenType type = TokenType;
            if (type != expected)
                throw WrongKind(name, type);
            return type;
        }

        // ---- objects ----

        /// <summary>The value of property <paramref name="propertyName"/> (the last, if there are several); KeyNotFoundException if there is none.</summary>
        public JsonElement GetProperty(string propertyName)
        {
            if (propertyName == null)
                throw new ArgumentNullException(nameof(propertyName));
            return GetProperty(propertyName.AsSpan());
        }

        /// <summary>The value of property <paramref name="propertyName"/>.</summary>
        public JsonElement GetProperty(ReadOnlySpan<char> propertyName)
        {
            if (!TryGetProperty(propertyName, out JsonElement value))
                throw new KeyNotFoundException("The given key '" + propertyName.ToString() + "' was not present in the dictionary.");
            return value;
        }

        /// <summary>The value of property <paramref name="utf8PropertyName"/>.</summary>
        public JsonElement GetProperty(ReadOnlySpan<byte> utf8PropertyName)
        {
            if (!TryGetProperty(utf8PropertyName, out JsonElement value))
                throw new KeyNotFoundException("The given key '" + Encoding.UTF8.GetString(utf8PropertyName) + "' was not present in the dictionary.");
            return value;
        }

        /// <summary>The value of property <paramref name="propertyName"/>, or false if there is none.</summary>
        public bool TryGetProperty(string propertyName, out JsonElement value)
        {
            if (propertyName == null)
                throw new ArgumentNullException(nameof(propertyName));
            return TryGetProperty(propertyName.AsSpan(), out value);
        }

        /// <summary>The value of property <paramref name="propertyName"/>, or false if there is none.</summary>
        public bool TryGetProperty(ReadOnlySpan<char> propertyName, out JsonElement value)
        {
            Expect(JsonTokenType.StartObject, "Object");
            // .NET transcodes the name to compare it, so only an object with
            // properties refuses one that isn't UTF-16; an empty one has nothing to find.
            if (_parent.RowAt(_index).Count == 0)
            {
                value = default;
                return false;
            }
            if (!IsUtf16(propertyName))
                throw new ArgumentException("Cannot transcode invalid UTF-16 string to UTF-8 JSON text.");
            // Once in UTF-8 on the stack, then compared as bytes, as .NET
            // does. A longer name is compared as it is, row by row.
            int count = Encoding.UTF8.GetByteCount(propertyName);
            if (count > 256)
                return TryFindLongProperty(propertyName, out value);
            Span<byte> utf8 = stackalloc byte[count];
            Encoding.UTF8.GetBytes(propertyName, utf8);
            return TryFindProperty(utf8, out value);
        }

        // TryFindProperty for a name too long for the stack, without a copy.
        private bool TryFindLongProperty(ReadOnlySpan<char> propertyName, out JsonElement value)
        {
            int found = -1;
            ref JsonDocument.Row row = ref _parent.RowAt(_index);
            ReadOnlySpan<byte> bytes = _parent.Bytes;
            for (int i = _index + 1; i < row.End; i = _parent.Next(i + 1))
            {
                ref JsonDocument.Row name = ref _parent.RowAt(i);
                if (name.Escaped ? _parent.NameReaderAt(i).ValueTextEquals(propertyName)
                    : Utf8JsonReader.Utf8EqualsUtf16(bytes.Slice(name.Start + 1, name.Length), propertyName))
                    found = i + 1;
            }
            value = found < 0 ? default : new JsonElement(_parent, found);
            return found >= 0;
        }

        // The last of several with the name, as .NET: names without escapes
        // compared as bytes, the others through a reader that unescapes them.
        private bool TryFindProperty(ReadOnlySpan<byte> utf8PropertyName, out JsonElement value)
        {
            int found = -1;
            ref JsonDocument.Row row = ref _parent.RowAt(_index);
            ReadOnlySpan<byte> bytes = _parent.Bytes;
            for (int i = _index + 1; i < row.End; i = _parent.Next(i + 1))
            {
                ref JsonDocument.Row name = ref _parent.RowAt(i);
                if (!name.Escaped)
                {
                    if (name.Length == utf8PropertyName.Length
                        && bytes.Slice(name.Start + 1, name.Length).SequenceEqual(utf8PropertyName))
                        found = i + 1;
                }
                else if (_parent.NameReaderAt(i).ValueTextEquals(utf8PropertyName))
                    found = i + 1;
            }
            value = found < 0 ? default : new JsonElement(_parent, found);
            return found >= 0;
        }

        /// <summary>The value of property <paramref name="utf8PropertyName"/>, or false if there is none.</summary>
        public bool TryGetProperty(ReadOnlySpan<byte> utf8PropertyName, out JsonElement value)
        {
            Expect(JsonTokenType.StartObject, "Object");
            return TryFindProperty(utf8PropertyName, out value);
        }

        /// <summary>How many properties the object has.</summary>
        public int GetPropertyCount()
        {
            Expect(JsonTokenType.StartObject, "Object");
            return _parent.RowAt(_index).Count;
        }

        /// <summary>The object's properties, in order.</summary>
        public ObjectEnumerator EnumerateObject()
        {
            Expect(JsonTokenType.StartObject, "Object");
            return new ObjectEnumerator(this);
        }

        // ---- arrays ----

        /// <summary>How many elements the array has.</summary>
        public int GetArrayLength()
        {
            Expect(JsonTokenType.StartArray, "Array");
            return _parent.RowAt(_index).Count;
        }

        /// <summary>Element <paramref name="index"/> of the array.</summary>
        public JsonElement this[int index]
        {
            get
            {
                Expect(JsonTokenType.StartArray, "Array");
                ref JsonDocument.Row row = ref _parent.RowAt(_index);
                if ((uint)index >= (uint)row.Count)
                    throw new IndexOutOfRangeException();
                int i = _index + 1;
                for (int n = 0; n < index; n++)
                    i = _parent.Next(i);
                return new JsonElement(_parent, i);
            }
        }

        /// <summary>The array's elements, in order.</summary>
        public ArrayEnumerator EnumerateArray()
        {
            Expect(JsonTokenType.StartArray, "Array");
            return new ArrayEnumerator(this);
        }

        // ---- values ----

        /// <summary>The string, unescaped; null for null.</summary>
        public string? GetString()
        {
            JsonTokenType type = TokenType;
            if (type == JsonTokenType.Null)
                return null;
            if (type != JsonTokenType.String && type != JsonTokenType.PropertyName)
                throw WrongKind("String", type);
            return _parent.ReaderAt(_index).GetString();
        }

        /// <summary>true or false.</summary>
        public bool GetBoolean()
        {
            JsonTokenType type = TokenType;
            if (type == JsonTokenType.True)
                return true;
            if (type == JsonTokenType.False)
                return false;
            throw WrongKind("Boolean", type);
        }

        /// <summary>The bytes a Base64 string holds.</summary>
        public byte[] GetBytesFromBase64()
        {
            if (!TryGetBytesFromBase64(out byte[]? value))
                throw new FormatException("The input is not a valid Base-64 string as it contains a non-base 64 character, more than two padding characters, or an illegal character among the padding characters.");
            return value;
        }

        /// <summary>The bytes a Base64 string holds, or false if it isn't Base64.</summary>
        public bool TryGetBytesFromBase64([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out byte[]? value)
        {
            Expect(JsonTokenType.String, "String");
            return _parent.ReaderAt(_index).TryGetBytesFromBase64(out value);
        }

        /// <summary>The string as a Guid, in the "D" format; FormatException unless it is one.</summary>
        public Guid GetGuid() => TryGetGuid(out Guid value) ? value : throw new FormatException();

        /// <summary>The string as a Guid, or false unless it is one in the "D" format.</summary>
        public bool TryGetGuid(out Guid value)
        {
            Expect(JsonTokenType.String, "String");
            return _parent.ReaderAt(_index).TryGetGuid(out value);
        }

        /// <summary>The string as a DateTime, an ISO 8601 date as .NET reads one; FormatException unless it is one.</summary>
        public DateTime GetDateTime() => TryGetDateTime(out DateTime value) ? value : throw new FormatException();

        /// <summary>The string as a DateTime, or false unless it is an ISO 8601 date.</summary>
        public bool TryGetDateTime(out DateTime value)
        {
            Expect(JsonTokenType.String, "String");
            return _parent.ReaderAt(_index).TryGetDateTime(out value);
        }

        /// <summary>The string as a DateTimeOffset, an ISO 8601 date as .NET reads one; FormatException unless it is one.</summary>
        public DateTimeOffset GetDateTimeOffset() => TryGetDateTimeOffset(out DateTimeOffset value) ? value : throw new FormatException();

        /// <summary>The string as a DateTimeOffset, or false unless it is an ISO 8601 date.</summary>
        public bool TryGetDateTimeOffset(out DateTimeOffset value)
        {
            Expect(JsonTokenType.String, "String");
            return _parent.ReaderAt(_index).TryGetDateTimeOffset(out value);
        }

        private Utf8JsonReader Number()
        {
            Expect(JsonTokenType.Number, "Number");
            return _parent.ReaderAt(_index);
        }

        public bool TryGetSByte(out sbyte value) => Number().TryGetSByte(out value);
        public bool TryGetByte(out byte value) => Number().TryGetByte(out value);
        public bool TryGetInt16(out short value) => Number().TryGetInt16(out value);
        public bool TryGetUInt16(out ushort value) => Number().TryGetUInt16(out value);
        public bool TryGetInt32(out int value) => Number().TryGetInt32(out value);
        public bool TryGetUInt32(out uint value) => Number().TryGetUInt32(out value);
        public bool TryGetInt64(out long value) => Number().TryGetInt64(out value);
        public bool TryGetUInt64(out ulong value) => Number().TryGetUInt64(out value);
        public bool TryGetSingle(out float value) => Number().TryGetSingle(out value);
        public bool TryGetDouble(out double value) => Number().TryGetDouble(out value);
        public bool TryGetDecimal(out decimal value) => Number().TryGetDecimal(out value);

        public sbyte GetSByte() => TryGetSByte(out sbyte v) ? v : throw new FormatException();
        public byte GetByte() => TryGetByte(out byte v) ? v : throw new FormatException();
        public short GetInt16() => TryGetInt16(out short v) ? v : throw new FormatException();
        public ushort GetUInt16() => TryGetUInt16(out ushort v) ? v : throw new FormatException();
        public int GetInt32() => TryGetInt32(out int v) ? v : throw new FormatException();
        public uint GetUInt32() => TryGetUInt32(out uint v) ? v : throw new FormatException();
        public long GetInt64() => TryGetInt64(out long v) ? v : throw new FormatException();
        public ulong GetUInt64() => TryGetUInt64(out ulong v) ? v : throw new FormatException();
        public float GetSingle() => TryGetSingle(out float v) ? v : throw new FormatException();
        public double GetDouble() => TryGetDouble(out double v) ? v : throw new FormatException();
        public decimal GetDecimal() => TryGetDecimal(out decimal v) ? v : throw new FormatException();

        /// <summary>Whether the string is <paramref name="text"/>, unescaped.</summary>
        public bool ValueEquals(string text)
        {
            if (TokenType == JsonTokenType.Null)
                return text == null;
            return ValueEquals(text.AsSpan());
        }

        /// <summary>Whether the string is <paramref name="text"/>, unescaped.</summary>
        public bool ValueEquals(ReadOnlySpan<char> text)
        {
            JsonTokenType type = TokenType;
            // .NET: text that isn't UTF-16 (a lone surrogate) equals nothing, whatever the value.
            if (type != JsonTokenType.Null && !IsUtf16(text))
                return false;
            // .NET: true only for a default span, which zerocore can't tell from an empty one.
            if (type == JsonTokenType.Null)
                return false;
            if (type != JsonTokenType.String && type != JsonTokenType.PropertyName)
                throw WrongKind("String", type);
            return _parent.ReaderAt(_index).ValueTextEquals(text);
        }

        internal static bool IsUtf16(ReadOnlySpan<char> text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                    i++;
                else if (char.IsSurrogate(c))
                    return false;
            }
            return true;
        }

        /// <summary>Whether the string is <paramref name="utf8Text"/>, unescaped.</summary>
        public bool ValueEquals(ReadOnlySpan<byte> utf8Text)
        {
            JsonTokenType type = TokenType;
            if (type == JsonTokenType.Null)
                return false;
            if (type != JsonTokenType.String && type != JsonTokenType.PropertyName)
                throw WrongKind("String", type);
            return _parent.ReaderAt(_index).ValueTextEquals(utf8Text);
        }

        /// <summary>The value's text as it is in the document.</summary>
        public string GetRawText()
        {
            _ = TokenType;
            return JsonDocument.Transcode(_parent.RawText(_index));
        }

        // JsonMarshal.GetRawUtf8Value: the bytes GetRawText transcodes.
        internal ReadOnlySpan<byte> RawUtf8()
        {
            _ = TokenType;
            return _parent.RawText(_index);
        }

        // JsonMarshal.GetRawUtf8PropertyName: for the value of a property,
        // its name's bytes between the quotes, escapes kept.
        internal ReadOnlySpan<byte> RawNameUtf8()
        {
            _ = TokenType;
            ref JsonDocument.Row name = ref _parent.RowAt(_index - 1);
            return _parent.Bytes.Slice(name.Start + 1, name.Length);
        }

        /// <summary>A string's value; the text of a number, object or array; "True", "False"; "" for null and Undefined.</summary>
        public override string ToString()
        {
            switch (ValueKind)
            {
                case JsonValueKind.Undefined:
                case JsonValueKind.Null:
                    return "";
                case JsonValueKind.True:
                    return "True";
                case JsonValueKind.False:
                    return "False";
                case JsonValueKind.String:
                    return GetString()!;
                default:
                    return GetRawText();
            }
        }

        string IFormattable.ToString(string? format, IFormatProvider? formatProvider) => ToString();

        bool ISpanFormattable.TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
        {
            string text = ToString();
            if (text.Length > destination.Length)
            {
                charsWritten = 0;
                return false;
            }
            text.AsSpan().CopyTo(destination);
            charsWritten = text.Length;
            return true;
        }

        /// <summary>The same value in a document of its own, which outlives this one's.</summary>
        public JsonElement Clone()
        {
            _ = TokenType;
            return _parent.CloneValue(_index).RootElement;
        }

        /// <summary>Writes the value with <paramref name="writer"/>.</summary>
        public void WriteTo(Utf8JsonWriter writer)
        {
            if (writer == null)
                throw new ArgumentNullException(nameof(writer));
            _ = TokenType;
            WriteRow(writer, _parent, _index);
        }

        private static int WriteRow(Utf8JsonWriter writer, JsonDocument document, int index)
        {
            ref JsonDocument.Row row = ref document.RowAt(index);
            switch (row.Type)
            {
                case JsonTokenType.StartObject:
                {
                    writer.WriteStartObject();
                    int i = index + 1;
                    while (i < row.End)
                    {
                        writer.WritePropertyName(document.NameReaderAt(i).GetString()!);
                        i = WriteRow(writer, document, i + 1);
                    }
                    writer.WriteEndObject();
                    return row.End + 1;
                }
                case JsonTokenType.StartArray:
                {
                    writer.WriteStartArray();
                    int i = index + 1;
                    while (i < row.End)
                        i = WriteRow(writer, document, i);
                    writer.WriteEndArray();
                    return row.End + 1;
                }
                case JsonTokenType.String:
                    writer.WriteStringValue(document.ReaderAt(index).GetString()!);
                    return index + 1;
                case JsonTokenType.Number:
                    writer.WriteNumberValue(document.RawText(index));
                    return index + 1;
                case JsonTokenType.True:
                    writer.WriteBooleanValue(true);
                    return index + 1;
                case JsonTokenType.False:
                    writer.WriteBooleanValue(false);
                    return index + 1;
                default:
                    writer.WriteNullValue();
                    return index + 1;
            }
        }

        /// <summary>Whether two values are the same JSON, as .NET decides: numbers by value (1.0 is 1e0),
        /// strings unescaped, objects whatever the order of their properties (several with one name in
        /// order), arrays element by element.</summary>
        public static bool DeepEquals(JsonElement element1, JsonElement element2)
        {
            JsonValueKind kind = element1.ValueKind;
            if (kind != element2.ValueKind)
                return false;
            switch (kind)
            {
                case JsonValueKind.Object:
                {
                    int count = element1.GetPropertyCount();
                    if (count != element2.GetPropertyCount())
                        return false;
                    ObjectEnumerator left = element1.EnumerateObject();
                    ObjectEnumerator right = element2.EnumerateObject();
                    // In order while the names agree, then without order.
                    while (left.MoveNext())
                    {
                        right.MoveNext();
                        JsonProperty a = left.Current, b = right.Current;
                        if (a.Name != b.Name)
                            return UnorderedEquals(left, right, count);
                        if (!DeepEquals(a.Value, b.Value))
                            return false;
                        count--;
                    }
                    return true;
                }
                case JsonValueKind.Array:
                {
                    if (element1.GetArrayLength() != element2.GetArrayLength())
                        return false;
                    ArrayEnumerator left = element1.EnumerateArray();
                    ArrayEnumerator right = element2.EnumerateArray();
                    while (left.MoveNext() && right.MoveNext())
                        if (!DeepEquals(left.Current, right.Current))
                            return false;
                    return true;
                }
                case JsonValueKind.String:
                    return SameString(element1, element2);
                case JsonValueKind.Number:
                    return SameNumber(element1._parent.RawText(element1._index), element2._parent.RawText(element2._index));
                default:
                    return true;
            }
        }

        // As .NET: bytes, not decoded (text that isn't UTF-8 still compares); with
        // escapes on one side, ValueTextEquals, which may answer before unescaping;
        // with escapes on both, both unescaped (which throws for bad escapes).
        private static bool SameString(JsonElement element1, JsonElement element2)
        {
            ref JsonDocument.Row row1 = ref element1._parent.RowAt(element1._index);
            ref JsonDocument.Row row2 = ref element2._parent.RowAt(element2._index);
            if (row1.Escaped && row2.Escaped)
            {
                return element1._parent.ReaderAt(element1._index).UnescapedUtf8().SequenceEqual(
                    element2._parent.ReaderAt(element2._index).UnescapedUtf8());
            }
            if (row2.Escaped)
            {
                JsonElement swap = element1;
                element1 = element2;
                element2 = swap;
            }
            ref JsonDocument.Row other = ref element2._parent.RowAt(element2._index);
            ReadOnlySpan<byte> text = element2._parent.Bytes.Slice(other.Start + 1, other.Length);
            return element1._parent.ReaderAt(element1._index).ValueTextEquals(text);
        }

        // The rest of two objects' properties, from the enumerators' current ones on.
        private static bool UnorderedEquals(ObjectEnumerator left, ObjectEnumerator right, int remaining)
        {
            var values = new Dictionary<string, Queue<JsonElement>>(remaining);
            do
            {
                JsonProperty b = right.Current;
                string name = b.Name;
                if (!values.TryGetValue(name, out Queue<JsonElement>? queue))
                {
                    queue = new Queue<JsonElement>();
                    values[name] = queue;
                }
                queue.Enqueue(b.Value);
            }
            while (right.MoveNext());
            do
            {
                JsonProperty a = left.Current;
                if (!values.TryGetValue(a.Name, out Queue<JsonElement>? queue) || queue.Count == 0)
                    return false;
                if (!DeepEquals(a.Value, queue.Dequeue()))
                    return false;
            }
            while (left.MoveNext());
            return true;
        }

        // Two JSON numbers by value: sign, digits without leading or trailing
        // zeros, and the power of ten.
        private static bool SameNumber(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right)
        {
            Normalize(left, out bool leftNegative, out ReadOnlySpan<byte> leftIntegral, out ReadOnlySpan<byte> leftFraction, out long leftExponent);
            Normalize(right, out bool rightNegative, out ReadOnlySpan<byte> rightIntegral, out ReadOnlySpan<byte> rightFraction, out long rightExponent);
            if (leftNegative != rightNegative || leftExponent != rightExponent
                || leftIntegral.Length + leftFraction.Length != rightIntegral.Length + rightFraction.Length)
                return false;
            int n = leftIntegral.Length + leftFraction.Length;
            for (int i = 0; i < n; i++)
            {
                byte a = i < leftIntegral.Length ? leftIntegral[i] : leftFraction[i - leftIntegral.Length];
                byte b = i < rightIntegral.Length ? rightIntegral[i] : rightFraction[i - rightIntegral.Length];
                if (a != b)
                    return false;
            }
            return true;
        }

        private static void Normalize(ReadOnlySpan<byte> number, out bool negative, out ReadOnlySpan<byte> integral, out ReadOnlySpan<byte> fraction, out long exponent)
        {
            negative = number[0] == (byte)'-';
            if (negative)
                number = number.Slice(1);
            int i = 0;
            while (i < number.Length && number[i] >= (byte)'0' && number[i] <= (byte)'9')
                i++;
            integral = number.Slice(0, i);
            fraction = default;
            exponent = 0;
            if (i < number.Length && number[i] == (byte)'.')
            {
                int start = ++i;
                while (i < number.Length && number[i] >= (byte)'0' && number[i] <= (byte)'9')
                    i++;
                fraction = number.Slice(start, i - start);
            }
            if (i < number.Length)
            {
                // e or E, a sign, digits: as an int, or .NET's exception.
                // The input sets how many digits there are, leading zeros
                // included: they go first, and more than int's 10 digits are
                // out of range, so the buffer stays small.
                ReadOnlySpan<byte> digits = number.Slice(i + 1);
                int sign = digits.Length > 0 && (digits[0] == (byte)'+' || digits[0] == (byte)'-') ? 1 : 0;
                int z = sign;
                while (z < digits.Length - 1 && digits[z] == (byte)'0')
                    z++;
                Span<char> chars = stackalloc char[11];
                int count = 0;
                if (sign == 1)
                    chars[count++] = (char)digits[0];
                bool fits = digits.Length - z <= 10;
                for (int k = z; fits && k < digits.Length; k++)
                    chars[count++] = (char)digits[k];
                if (!fits || !int.TryParse(chars.Slice(0, count), System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out int e))
                    throw new ArgumentOutOfRangeException("exponent", "The exponent value in the specified JSON number is too large.");
                exponent = e;
            }
            // Trailing zeros of the fraction go; with no fraction left, those of the integral part count in the exponent.
            int end = fraction.Length;
            while (end > 0 && fraction[end - 1] == (byte)'0')
                end--;
            fraction = fraction.Slice(0, end);
            if (fraction.IsEmpty)
            {
                end = integral.Length;
                while (end > 0 && integral[end - 1] == (byte)'0')
                    end--;
                exponent += integral.Length - end;
                integral = integral.Slice(0, end);
            }
            exponent -= fraction.Length;
            // Leading zeros go; with no integral part left, those of the fraction too.
            int first = 0;
            while (first < integral.Length && integral[first] == (byte)'0')
                first++;
            integral = integral.Slice(first);
            if (integral.IsEmpty)
            {
                first = 0;
                while (first < fraction.Length && fraction[first] == (byte)'0')
                    first++;
                fraction = fraction.Slice(first);
            }
            if (integral.IsEmpty && fraction.IsEmpty)
            {
                exponent = 0; // zero: 0, -0, 0.00, 0e5 alike
                negative = false;
            }
        }

        internal JsonDocument Parent => _parent;
        internal int Index => _index;

        /// <summary>The elements of an array, one by one.</summary>
        public struct ArrayEnumerator : IEnumerable<JsonElement>, IEnumerator<JsonElement>
        {
            private readonly JsonElement _target;
            private int _current; // -1 before the first
            private readonly int _end;

            internal ArrayEnumerator(JsonElement target)
            {
                _target = target;
                _current = -1;
                _end = target._parent.RowAt(target._index).End;
            }

            public JsonElement Current => _current < 0 ? default : new JsonElement(_target._parent, _current);
            object? IEnumerator.Current => Current;

            public ArrayEnumerator GetEnumerator()
            {
                ArrayEnumerator copy = this;
                copy._current = -1;
                return copy;
            }

            IEnumerator<JsonElement> IEnumerable<JsonElement>.GetEnumerator() => GetEnumerator();
            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

            public bool MoveNext()
            {
                if (_current >= _end)
                    return false;
                _current = _current < 0 ? _target._index + 1 : _target._parent.Next(_current);
                return _current < _end;
            }

            public void Reset() => _current = -1;

            public void Dispose() => _current = _end;
        }

        /// <summary>The properties of an object, one by one.</summary>
        public struct ObjectEnumerator : IEnumerable<JsonProperty>, IEnumerator<JsonProperty>
        {
            private readonly JsonElement _target;
            private int _current; // the row of the current property's name; -1 before the first
            private readonly int _end;

            internal ObjectEnumerator(JsonElement target)
            {
                _target = target;
                _current = -1;
                _end = target._parent.RowAt(target._index).End;
            }

            public JsonProperty Current => _current < 0 ? default : new JsonProperty(new JsonElement(_target._parent, _current + 1));
            object? IEnumerator.Current => Current;

            public ObjectEnumerator GetEnumerator()
            {
                ObjectEnumerator copy = this;
                copy._current = -1;
                return copy;
            }

            IEnumerator<JsonProperty> IEnumerable<JsonProperty>.GetEnumerator() => GetEnumerator();
            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

            public bool MoveNext()
            {
                if (_current >= _end)
                    return false;
                _current = _current < 0 ? _target._index + 1 : _target._parent.Next(_current + 1);
                return _current < _end;
            }

            public void Reset() => _current = -1;

            public void Dispose() => _current = _end;
        }
    }

    /// <summary>A property of an object: its name and value.</summary>
    public readonly struct JsonProperty
    {
        private readonly JsonElement _value; // the name's row is the one before

        internal JsonProperty(JsonElement value) { _value = value; }

        /// <summary>The value.</summary>
        public JsonElement Value => _value;

        /// <summary>The name, unescaped.</summary>
        public string Name => _value.Parent.NameReaderAt(_value.Index - 1).GetString()!;

        /// <summary>Whether the name is <paramref name="text"/>, unescaped.</summary>
        public bool NameEquals(string text) => NameEquals(text.AsSpan());

        /// <summary>Whether the name is <paramref name="text"/>, unescaped.</summary>
        public bool NameEquals(ReadOnlySpan<char> text) => _value.Parent.NameReaderAt(_value.Index - 1).ValueTextEquals(text);

        /// <summary>Whether the name is <paramref name="utf8Text"/>, unescaped.</summary>
        public bool NameEquals(ReadOnlySpan<byte> utf8Text) => _value.Parent.NameReaderAt(_value.Index - 1).ValueTextEquals(utf8Text);

        /// <summary>Writes the name and the value with <paramref name="writer"/>.</summary>
        public void WriteTo(Utf8JsonWriter writer)
        {
            if (writer == null)
                throw new ArgumentNullException(nameof(writer));
            writer.WritePropertyName(Name);
            _value.WriteTo(writer);
        }

        /// <summary>The name and the value as the document has them: "name": value.</summary>
        public override string ToString()
        {
            JsonDocument document = _value.Parent;
            int start = document.RowAt(_value.Index - 1).Start;
            int end = document.RawEnd(_value.Index);
            return JsonDocument.Transcode(document.Bytes.Slice(start, end - start));
        }
    }
}
