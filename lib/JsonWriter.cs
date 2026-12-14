// Utf8JsonWriter: writes JSON text as UTF-8, with .NET's names and output
// (see lib/Json.cs for an example and for what differs from .NET).
//
// What is written collects in the writer's own byte[] (BytesPending) until
// Flush, or Dispose, hands it to the Stream or IBufferWriter<byte>. The array
// comes from where objects come from: the heap, or the arena of an
// AllocateObjectsHere scope. Dispose the writer (using), or call Flush, or the
// output never sees what is still pending.
//
// Unless JsonWriterOptions.SkipValidation is set, each call checks that the
// result stays JSON, and throws InvalidOperationException with .NET's message
// when it wouldn't (a value in an object with no property name before it, an
// end with no matching start, a second value at the top level).

#nullable enable annotations
using System;
using System.Buffers;
using System.Buffers.Text;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;

namespace System.Text.Json
{
    /// <summary>Writes JSON text as UTF-8 to a Stream or an IBufferWriter&lt;byte&gt;.</summary>
    public sealed class Utf8JsonWriter : IDisposable
    {
        private IBufferWriter<byte>? _output;
        private Stream? _stream;
        private JsonWriterOptions _options;
        private JavaScriptEncoder? _encoder;
        private int _maxDepth;
        private bool _indented;
        private bool _validate;
        private byte[]? _newLine;
        private byte _indentByte;
        private int _indentSize;

        private byte[]? _buffer;
        private int _pending;
        private long _committed;

        private int _depth;
        private ulong _kinds;     // bit d-1 set: the container at depth d is an object
        private byte[]? _deepKinds; // the same past depth 64
        private bool _inObject;
        private bool _commaNeeded;
        private JsonTokenType _tokenType;
        private bool _commentAfterNoneOrPropertyName;

        /// <summary>A writer whose text goes to <paramref name="bufferWriter"/> at each Flush.</summary>
        public Utf8JsonWriter(IBufferWriter<byte> bufferWriter, JsonWriterOptions options = default)
        {
            _output = bufferWriter ?? throw new ArgumentNullException(nameof(bufferWriter));
            SetOptions(options);
        }

        /// <summary>A writer whose text is written to <paramref name="utf8Json"/> at each Flush.</summary>
        public Utf8JsonWriter(Stream utf8Json, JsonWriterOptions options = default)
        {
            if (utf8Json == null)
                throw new ArgumentNullException(nameof(utf8Json));
            if (!utf8Json.CanWrite)
                throw new ArgumentException("Stream was not writable.");
            _stream = utf8Json;
            SetOptions(options);
        }

        private void SetOptions(JsonWriterOptions options)
        {
            _options = options;
            _encoder = options.Encoder ?? JavaScriptEncoder.Default;
            _maxDepth = options.MaxDepth == 0 ? JsonWriterOptions.DefaultMaxDepth : options.MaxDepth;
            _indented = options.Indented;
            _validate = !options.SkipValidation;
            _newLine = options.NewLine == "\n" ? new byte[] { (byte)'\n' } : new byte[] { (byte)'\r', (byte)'\n' };
            _indentByte = (byte)options.IndentCharacter;
            _indentSize = options.IndentSize;
        }

        /// <summary>The options the writer was made with.</summary>
        public JsonWriterOptions Options => _options;

        /// <summary>Bytes written but not yet handed to the output (Flush does).</summary>
        public int BytesPending => _pending;

        /// <summary>Bytes handed to the output so far.</summary>
        public long BytesCommitted => _committed;

        /// <summary>How many objects and arrays are open.</summary>
        public int CurrentDepth => _depth;

        /// <summary>Hands what is pending to the output (and flushes a Stream).</summary>
        public void Flush()
        {
            CheckNotDisposed();
            if (_pending > 0)
            {
                if (_stream != null)
                {
                    _stream.Write(new ReadOnlySpan<byte>(_buffer, 0, _pending));
                }
                else
                {
                    Span<byte> space = _output!.GetSpan(_pending);
                    new ReadOnlySpan<byte>(_buffer, 0, _pending).CopyTo(space);
                    _output.Advance(_pending);
                }
                _committed += _pending;
                _pending = 0;
            }
            _stream?.Flush();
        }

        /// <summary>Flushes, then stops: the writer can't be used again until Reset.</summary>
        public void Dispose()
        {
            if (_output == null && _stream == null)
                return;
            Flush();
            ResetState();
            _output = null;
            _stream = null;
        }

        /// <summary>Forgets what was written but not flushed, and starts a new document on the same output.</summary>
        public void Reset()
        {
            CheckNotDisposed();
            ResetState();
        }

        /// <summary>Starts a new document, written to <paramref name="utf8Json"/>.</summary>
        public void Reset(Stream utf8Json)
        {
            if (utf8Json == null)
                throw new ArgumentNullException(nameof(utf8Json));
            if (!utf8Json.CanWrite)
                throw new ArgumentException("Stream was not writable.");
            _stream = utf8Json;
            _output = null;
            ResetState();
        }

        /// <summary>Starts a new document, written to <paramref name="bufferWriter"/>.</summary>
        public void Reset(IBufferWriter<byte> bufferWriter)
        {
            _output = bufferWriter ?? throw new ArgumentNullException(nameof(bufferWriter));
            _stream = null;
            ResetState();
        }

        private void ResetState()
        {
            _pending = 0;
            _committed = 0;
            _depth = 0;
            _kinds = 0;
            _deepKinds = null;
            _inObject = false;
            _commaNeeded = false;
            _tokenType = JsonTokenType.None;
            _commentAfterNoneOrPropertyName = false;
        }

        private void CheckNotDisposed()
        {
            if (_output == null && _stream == null)
                throw new ObjectDisposedException(nameof(Utf8JsonWriter));
        }

        // ---- structure ----

        /// <summary>Writes {.</summary>
        public void WriteStartObject() => WriteStart((byte)'{', true);

        /// <summary>Writes [.</summary>
        public void WriteStartArray() => WriteStart((byte)'[', false);

        /// <summary>Writes "propertyName":{.</summary>
        public void WriteStartObject(string propertyName) { CheckDepth(); WritePropertyName(propertyName); WriteStart((byte)'{', true); }
        /// <summary>Writes "propertyName":{.</summary>
        public void WriteStartObject(ReadOnlySpan<char> propertyName) { CheckDepth(); WritePropertyName(propertyName); WriteStart((byte)'{', true); }
        /// <summary>Writes "propertyName":{, the name given as UTF-8.</summary>
        public void WriteStartObject(ReadOnlySpan<byte> utf8PropertyName) { CheckDepth(); WritePropertyName(utf8PropertyName); WriteStart((byte)'{', true); }

        /// <summary>Writes "propertyName":[.</summary>
        public void WriteStartArray(string propertyName) { CheckDepth(); WritePropertyName(propertyName); WriteStart((byte)'[', false); }
        /// <summary>Writes "propertyName":[.</summary>
        public void WriteStartArray(ReadOnlySpan<char> propertyName) { CheckDepth(); WritePropertyName(propertyName); WriteStart((byte)'[', false); }
        /// <summary>Writes "propertyName":[, the name given as UTF-8.</summary>
        public void WriteStartArray(ReadOnlySpan<byte> utf8PropertyName) { CheckDepth(); WritePropertyName(utf8PropertyName); WriteStart((byte)'[', false); }

        /// <summary>Writes }.</summary>
        public void WriteEndObject() => WriteEnd((byte)'}', true);

        /// <summary>Writes ].</summary>
        public void WriteEndArray() => WriteEnd((byte)']', false);

        private void WriteStart(byte token, bool isObject)
        {
            CheckNotDisposed();
            CheckDepth();
            if (_validate)
                ValidateValue(start: true);
            if (_tokenType != JsonTokenType.PropertyName && _commaNeeded)
                WriteByte((byte)',');
            // Unlike a value, a start goes on a new line after a comment that
            // followed nothing or a property name, as in .NET.
            if (_indented && ((_tokenType != JsonTokenType.None && _tokenType != JsonTokenType.PropertyName) || _commentAfterNoneOrPropertyName))
            {
                WriteNewLine();
                WriteIndent(_depth);
            }
            WriteByte(token);
            Push(isObject);
            _tokenType = isObject ? JsonTokenType.StartObject : JsonTokenType.StartArray;
            _commentAfterNoneOrPropertyName = false;
        }

        // Checked before a property name is written with the start, as in .NET.
        private void CheckDepth()
        {
            if (_depth >= _maxDepth)
                throw new InvalidOperationException("CurrentDepth (" + _depth.ToString() + ") is equal to or larger than the maximum allowed depth of " + _maxDepth.ToString() + ". Cannot write the next JSON object or array.");
        }

        private void WriteEnd(byte token, bool isObject)
        {
            CheckNotDisposed();
            if (_validate)
            {
                if (_tokenType == JsonTokenType.PropertyName)
                    throw new InvalidOperationException("'" + (char)token + "' is invalid following a property name.");
                if (_depth == 0 || _inObject != isObject)
                    throw new InvalidOperationException("'" + (char)token + "' is invalid without a matching open.");
            }
            // With validation off, an end can come at depth 0; .NET writes it there.
            bool empty = _tokenType == JsonTokenType.StartObject || _tokenType == JsonTokenType.StartArray;
            if (_depth > 0)
                Pop();
            if (_indented && !empty)
            {
                WriteNewLine();
                WriteIndent(_depth);
            }
            WriteByte(token);
            _tokenType = isObject ? JsonTokenType.EndObject : JsonTokenType.EndArray;
            _commaNeeded = true;
            _commentAfterNoneOrPropertyName = false;
        }

        private void Push(bool isObject)
        {
            if (_depth < 64)
            {
                if (isObject) _kinds |= 1UL << _depth;
                else _kinds &= ~(1UL << _depth);
            }
            else
            {
                int index = _depth - 64;
                if (_deepKinds == null || index >= _deepKinds.Length)
                {
                    byte[] grown = new byte[_deepKinds == null ? 64 : _deepKinds.Length * 2];
                    if (_deepKinds != null)
                        _deepKinds.AsSpan().CopyTo(grown);
                    _deepKinds = grown;
                }
                _deepKinds[index] = isObject ? (byte)1 : (byte)0;
            }
            _depth++;
            _inObject = isObject;
            _commaNeeded = false;
        }

        private void Pop()
        {
            _depth--;
            if (_depth == 0)
                _inObject = false;
            else if (_depth <= 64)
                _inObject = (_kinds & (1UL << (_depth - 1))) != 0;
            else
                _inObject = _deepKinds![_depth - 1 - 64] != 0;
        }

        // Throws, with .NET's message, if a value (or the start of an object or
        // array) can't go here.
        private void ValidateValue(bool start)
        {
            if (_depth > 0)
            {
                if (_inObject && _tokenType != JsonTokenType.PropertyName)
                    throw new InvalidOperationException((start ? "Cannot write the start of an object or array without a property name." : "Cannot write a JSON value within an object without a property name.") + " Current token type is '" + JsonHelpers.TokenName(_tokenType) + "'.");
            }
            else if (_tokenType != JsonTokenType.None)
            {
                throw new InvalidOperationException(start
                    ? "Cannot write the start of an object/array after a single JSON value or outside of an existing closed object/array. Current token type is '" + JsonHelpers.TokenName(_tokenType) + "'."
                    : "Cannot write a JSON value after a single JSON value or outside of an existing closed object/array. Current token type is '" + JsonHelpers.TokenName(_tokenType) + "'.");
            }
        }

        // The comma and indentation before a value, unless it follows its property name.
        private void BeforeValue()
        {
            if (_tokenType == JsonTokenType.PropertyName)
                return;
            if (_commaNeeded)
                WriteByte((byte)',');
            if (_indented && _tokenType != JsonTokenType.None)
            {
                WriteNewLine();
                WriteIndent(_depth);
            }
        }

        private void AfterValue(JsonTokenType type)
        {
            _tokenType = type;
            _commaNeeded = true; // at depth 0 too: with validation off, .NET separates top-level values with commas
            _commentAfterNoneOrPropertyName = false;
        }

        // ---- property names ----

        /// <summary>Writes "propertyName": (the value comes next).</summary>
        public void WritePropertyName(string propertyName)
        {
            if (propertyName == null)
                throw new ArgumentNullException(nameof(propertyName));
            WritePropertyName(propertyName.AsSpan());
        }

        /// <summary>Writes "propertyName": (the value comes next).</summary>
        public void WritePropertyName(ReadOnlySpan<char> propertyName)
        {
            BeforePropertyName();
            WriteQuoted(propertyName);
            AfterPropertyName();
        }

        /// <summary>Writes "propertyName": (the value comes next), the name given as UTF-8.</summary>
        public void WritePropertyName(ReadOnlySpan<byte> utf8PropertyName)
        {
            BeforePropertyName();
            WriteQuoted(utf8PropertyName);
            AfterPropertyName();
        }

        private void BeforePropertyName()
        {
            CheckNotDisposed();
            if (_validate)
            {
                if (_tokenType == JsonTokenType.PropertyName)
                    throw new InvalidOperationException("Cannot write a JSON property name following another property name. A JSON value is missing.");
                if (!_inObject || _depth == 0)
                    throw new InvalidOperationException("Cannot write a JSON property within an array or as the first JSON token. Current token type is '" + JsonHelpers.TokenName(_tokenType) + "'.");
            }
            if (_commaNeeded)
                WriteByte((byte)',');
            if (_indented && _tokenType != JsonTokenType.None)
            {
                WriteNewLine();
                WriteIndent(_depth);
            }
        }

        private void AfterPropertyName()
        {
            WriteByte((byte)':');
            if (_indented)
                WriteByte((byte)' ');
            _tokenType = JsonTokenType.PropertyName;
            _commaNeeded = false;
            _commentAfterNoneOrPropertyName = false;
        }

        // ---- values ----

        /// <summary>Writes a string, or null when <paramref name="value"/> is null.</summary>
        public void WriteStringValue(string value)
        {
            if (value == null)
            {
                WriteNullValue();
                return;
            }
            WriteStringValue(value.AsSpan());
        }

        /// <summary>Writes a string.</summary>
        public void WriteStringValue(ReadOnlySpan<char> value)
        {
            StartValue();
            WriteQuoted(value);
            AfterValue(JsonTokenType.String);
        }

        /// <summary>Writes a Guid as a string in the "D" format, as .NET does.</summary>
        public void WriteStringValue(Guid value)
        {
            Span<char> text = stackalloc char[36];
            value.TryFormat(text, out _);
            WriteQuotedAscii(text);
        }

        /// <summary>Writes a DateTime as an ISO 8601 string, as .NET does: the "O" format with the fraction's trailing zeros left out.</summary>
        public void WriteStringValue(DateTime value)
        {
            Span<char> chars = stackalloc char[33];
            value.TryFormat(chars, out int length, "O", CultureInfo.InvariantCulture);
            WriteTrimmedDate(chars.Slice(0, length));
        }

        /// <summary>Writes a DateTimeOffset as an ISO 8601 string, as .NET does: the "O" format with the fraction's trailing zeros left out.</summary>
        public void WriteStringValue(DateTimeOffset value)
        {
            Span<char> chars = stackalloc char[33];
            value.TryFormat(chars, out int length, "O", CultureInfo.InvariantCulture);
            WriteTrimmedDate(chars.Slice(0, length));
        }

        // "O" text (YYYY-MM-DDThh:mm:ss.fffffff, then nothing, Z or an
        // offset) without the fraction's trailing zeros, and without the
        // point when all seven are: .NET's JsonWriterHelper.TrimDateTimeOffset.
        private void WriteTrimmedDate(ReadOnlySpan<char> o)
        {
            Span<char> text = stackalloc char[33];
            int end = 27;
            while (end > 20 && o[end - 1] == '0')
                end--;
            if (end == 20)
                end = 19;
            o.Slice(0, end).CopyTo(text);
            o.Slice(27).CopyTo(text.Slice(end));
            WriteQuotedAscii(text.Slice(0, end + o.Length - 27));
        }

        // A string value of ASCII that .NET writes as it is, not through the
        // encoder: a date's "+" stays "+", as in .NET.
        private void WriteQuotedAscii(ReadOnlySpan<char> text)
        {
            StartValue();
            WriteByte((byte)'"');
            WriteAscii(text);
            WriteByte((byte)'"');
            AfterValue(JsonTokenType.String);
        }

        /// <summary>Writes a string given as UTF-8.</summary>
        public void WriteStringValue(ReadOnlySpan<byte> utf8Value)
        {
            StartValue();
            WriteQuoted(utf8Value);
            AfterValue(JsonTokenType.String);
        }

        /// <summary>Writes <paramref name="bytes"/> as a Base64 string.</summary>
        public void WriteBase64StringValue(ReadOnlySpan<byte> bytes)
        {
            StartValue();
            int length = Base64.GetMaxEncodedToUtf8Length(bytes.Length);
            Span<byte> space = Reserve(length + 2);
            space[0] = (byte)'"';
            Base64.EncodeToUtf8(bytes, space.Slice(1), out _, out int written);
            space[1 + written] = (byte)'"';
            _pending += written + 2;
            AfterValue(JsonTokenType.String);
        }

        /// <summary>Writes a number.</summary>
        public void WriteNumberValue(int value) { StartValue(); WriteFormatted(value); AfterValue(JsonTokenType.Number); }
        // A number already written as JSON (JsonElement.WriteTo), laid out as numbers are.
        internal void WriteNumberValue(ReadOnlySpan<byte> utf8FormattedNumber) { StartValue(); WriteBytes(utf8FormattedNumber); AfterValue(JsonTokenType.Number); }
        /// <summary>Writes a number.</summary>
        public void WriteNumberValue(long value) { StartValue(); WriteFormatted(value); AfterValue(JsonTokenType.Number); }
        /// <summary>Writes a number.</summary>
        public void WriteNumberValue(uint value) { StartValue(); WriteFormatted(value); AfterValue(JsonTokenType.Number); }
        /// <summary>Writes a number.</summary>
        public void WriteNumberValue(ulong value) { StartValue(); WriteFormatted(value); AfterValue(JsonTokenType.Number); }
        /// <summary>Writes a number, as few digits as read back to the same value.</summary>
        public void WriteNumberValue(double value) { CheckFinite(double.IsFinite(value)); StartValue(); WriteFormatted(value); AfterValue(JsonTokenType.Number); }
        /// <summary>Writes a number, as few digits as read back to the same value.</summary>
        public void WriteNumberValue(float value) { CheckFinite(float.IsFinite(value)); StartValue(); WriteFormatted(value); AfterValue(JsonTokenType.Number); }
        /// <summary>Writes a number, with its scale (1.50 stays 1.50).</summary>
        public void WriteNumberValue(decimal value) { StartValue(); WriteFormatted(value); AfterValue(JsonTokenType.Number); }

        /// <summary>Writes true or false.</summary>
        public void WriteBooleanValue(bool value)
        {
            StartValue();
            WriteBytes(value ? "true"u8 : "false"u8);
            AfterValue(value ? JsonTokenType.True : JsonTokenType.False);
        }

        /// <summary>Writes null.</summary>
        public void WriteNullValue()
        {
            StartValue();
            WriteBytes("null"u8);
            AfterValue(JsonTokenType.Null);
        }

        /// <summary>Writes /*value*/; with Indented, on a line of its own.</summary>
        public void WriteCommentValue(string value)
        {
            if (value == null)
                throw new ArgumentNullException(nameof(value));
            WriteCommentValue(value.AsSpan());
        }

        /// <summary>Writes /*value*/; with Indented, on a line of its own.</summary>
        public void WriteCommentValue(ReadOnlySpan<char> value)
        {
            for (int i = 0; i + 1 < value.Length; i++)
                if (value[i] == '*' && value[i + 1] == '/')
                    throw new ArgumentException("Cannot write a comment value which contains the end of comment delimiter.");
            BeforeComment();
            WriteBytes("/*"u8);
            // .NET has written "/*" when it finds a lone surrogate, but none of the text.
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (char.IsHighSurrogate(c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
                    i++;
                else if (char.IsSurrogate(c))
                    throw new ArgumentException("Cannot encode invalid UTF-16 text as JSON. Invalid surrogate value: '0x" + ((int)c).ToString("X") + "'.");
            }
            WriteUtf8(value);
            WriteBytes("*/"u8);
            AfterComment();
        }

        /// <summary>Writes /*value*/, the text given as UTF-8; with Indented, on a line of its own.</summary>
        public void WriteCommentValue(ReadOnlySpan<byte> utf8Value)
        {
            for (int i = 0; i + 1 < utf8Value.Length; i++)
                if (utf8Value[i] == '*' && utf8Value[i + 1] == '/')
                    throw new ArgumentException("Cannot write a comment value which contains the end of comment delimiter.");
            for (int i = 0; i < utf8Value.Length;)
            {
                if (JsonHelpers.DecodeUtf8(utf8Value, i, out int length) < 0)
                    throw new ArgumentException("Cannot transcode invalid UTF-8 JSON text to UTF-16 string.");
                i += length;
            }
            BeforeComment();
            WriteBytes("/*"u8);
            WriteBytes(utf8Value);
            WriteBytes("*/"u8);
            AfterComment();
        }

        private void BeforeComment()
        {
            CheckNotDisposed();
            if (_indented && (_tokenType != JsonTokenType.None || _commentAfterNoneOrPropertyName))
            {
                WriteNewLine();
                WriteIndent(_depth);
            }
        }

        // Only once the comment is written, as in .NET (a failed one leaves it as it was).
        private void AfterComment()
        {
            _commentAfterNoneOrPropertyName = _tokenType == JsonTokenType.None || _tokenType == JsonTokenType.PropertyName;
        }

        /// <summary>Writes <paramref name="json"/> as it is, as one value; unless told to skip it, checks first that it is one JSON value.</summary>
        public void WriteRawValue(string json, bool skipInputValidation = false)
        {
            if (json == null)
                throw new ArgumentNullException(nameof(json));
            WriteRawValue(json.AsSpan(), skipInputValidation);
        }

        /// <summary>Writes <paramref name="json"/> as it is, as one value; unless told to skip it, checks first that it is one JSON value.</summary>
        public void WriteRawValue(ReadOnlySpan<char> json, bool skipInputValidation = false)
        {
            CheckNotDisposed();
            if (_validate)
                ValidateValue(start: false);
            for (int i = 0; i < json.Length; i++)
            {
                if (char.IsHighSurrogate(json[i]) && i + 1 < json.Length && char.IsLowSurrogate(json[i + 1]))
                    i++;
                else if (char.IsSurrogate(json[i]))
                    throw new ArgumentException("Cannot transcode invalid UTF-16 string to UTF-8 JSON text.");
            }
            int count = Encoding.UTF8.GetByteCount(json);
            byte[] utf8 = new byte[count];
            Encoding.UTF8.GetBytes(json, utf8);
            WriteRawValue(new ReadOnlySpan<byte>(utf8), skipInputValidation);
        }

        /// <summary>Writes <paramref name="utf8Json"/> as it is, as one value; unless told to skip it, checks first that it is one JSON value.</summary>
        public void WriteRawValue(ReadOnlySpan<byte> utf8Json, bool skipInputValidation = false)
        {
            CheckNotDisposed();
            if (_validate)
                ValidateValue(start: false);
            JsonTokenType last = JsonTokenType.String;
            if (!skipInputValidation)
            {
                if (utf8Json.Length == 0)
                    throw new ArgumentException("The input does not contain any JSON tokens. Expected the input to start with a valid JSON token, when isFinalBlock is true.");
                // Reading it all throws JsonException, as on .NET, if it isn't one value.
                var reader = new Utf8JsonReader(utf8Json);
                while (reader.Read())
                    last = reader.TokenType;
            }
            // A raw value gets its comma, but no new line or indentation, as in .NET.
            if (_tokenType != JsonTokenType.PropertyName && _commaNeeded)
                WriteByte((byte)',');
            WriteBytes(utf8Json);
            AfterValue(last);
        }

        // ---- property and value together ----

        /// <summary>Writes "propertyName":"value" (null when value is null).</summary>
        public void WriteString(string propertyName, string value) { WritePropertyName(propertyName); WriteStringValue(value); }
        /// <summary>Writes "propertyName":"value".</summary>
        public void WriteString(string propertyName, ReadOnlySpan<char> value) { WritePropertyName(propertyName); WriteStringValue(value); }
        /// <summary>Writes "propertyName":"value", the value given as UTF-8.</summary>
        public void WriteString(string propertyName, ReadOnlySpan<byte> utf8Value) { WritePropertyName(propertyName); WriteStringValue(utf8Value); }
        /// <summary>Writes "propertyName":"value" (null when value is null).</summary>
        public void WriteString(ReadOnlySpan<char> propertyName, string value) { WritePropertyName(propertyName); WriteStringValue(value); }
        /// <summary>Writes "propertyName":"value".</summary>
        public void WriteString(ReadOnlySpan<char> propertyName, ReadOnlySpan<char> value) { WritePropertyName(propertyName); WriteStringValue(value); }
        /// <summary>Writes "propertyName":"value", the value given as UTF-8.</summary>
        public void WriteString(ReadOnlySpan<char> propertyName, ReadOnlySpan<byte> utf8Value) { WritePropertyName(propertyName); WriteStringValue(utf8Value); }
        /// <summary>Writes "propertyName":"value" (null when value is null), the name given as UTF-8.</summary>
        public void WriteString(ReadOnlySpan<byte> utf8PropertyName, string value) { WritePropertyName(utf8PropertyName); WriteStringValue(value); }
        /// <summary>Writes "propertyName":"value", the name given as UTF-8.</summary>
        public void WriteString(ReadOnlySpan<byte> utf8PropertyName, ReadOnlySpan<char> value) { WritePropertyName(utf8PropertyName); WriteStringValue(value); }
        /// <summary>Writes "propertyName":"value", both given as UTF-8.</summary>
        public void WriteString(ReadOnlySpan<byte> utf8PropertyName, ReadOnlySpan<byte> utf8Value) { WritePropertyName(utf8PropertyName); WriteStringValue(utf8Value); }
        /// <summary>Writes "propertyName":"value", the Guid in the "D" format.</summary>
        public void WriteString(string propertyName, Guid value) { WritePropertyName(propertyName); WriteStringValue(value); }
        /// <summary>Writes "propertyName":"value", the Guid in the "D" format.</summary>
        public void WriteString(ReadOnlySpan<char> propertyName, Guid value) { WritePropertyName(propertyName); WriteStringValue(value); }
        /// <summary>Writes "propertyName":"value", the Guid in the "D" format.</summary>
        public void WriteString(ReadOnlySpan<byte> utf8PropertyName, Guid value) { WritePropertyName(utf8PropertyName); WriteStringValue(value); }
        /// <summary>Writes "propertyName":"value", the date in ISO 8601 as WriteStringValue(DateTime) writes it.</summary>
        public void WriteString(string propertyName, DateTime value) { WritePropertyName(propertyName); WriteStringValue(value); }
        /// <summary>Writes "propertyName":"value", the date in ISO 8601 as WriteStringValue(DateTime) writes it.</summary>
        public void WriteString(ReadOnlySpan<char> propertyName, DateTime value) { WritePropertyName(propertyName); WriteStringValue(value); }
        /// <summary>Writes "propertyName":"value", the date in ISO 8601 as WriteStringValue(DateTime) writes it.</summary>
        public void WriteString(ReadOnlySpan<byte> utf8PropertyName, DateTime value) { WritePropertyName(utf8PropertyName); WriteStringValue(value); }
        /// <summary>Writes "propertyName":"value", the date in ISO 8601 as WriteStringValue(DateTimeOffset) writes it.</summary>
        public void WriteString(string propertyName, DateTimeOffset value) { WritePropertyName(propertyName); WriteStringValue(value); }
        /// <summary>Writes "propertyName":"value", the date in ISO 8601 as WriteStringValue(DateTimeOffset) writes it.</summary>
        public void WriteString(ReadOnlySpan<char> propertyName, DateTimeOffset value) { WritePropertyName(propertyName); WriteStringValue(value); }
        /// <summary>Writes "propertyName":"value", the date in ISO 8601 as WriteStringValue(DateTimeOffset) writes it.</summary>
        public void WriteString(ReadOnlySpan<byte> utf8PropertyName, DateTimeOffset value) { WritePropertyName(utf8PropertyName); WriteStringValue(value); }

        /// <summary>Writes "propertyName":number.</summary>
        public void WriteNumber(string propertyName, int value) { WritePropertyName(propertyName); WriteNumberValue(value); }
        /// <summary>Writes "propertyName":number.</summary>
        public void WriteNumber(string propertyName, long value) { WritePropertyName(propertyName); WriteNumberValue(value); }
        /// <summary>Writes "propertyName":number.</summary>
        public void WriteNumber(string propertyName, uint value) { WritePropertyName(propertyName); WriteNumberValue(value); }
        /// <summary>Writes "propertyName":number.</summary>
        public void WriteNumber(string propertyName, ulong value) { WritePropertyName(propertyName); WriteNumberValue(value); }
        /// <summary>Writes "propertyName":number.</summary>
        public void WriteNumber(string propertyName, double value) { CheckFinite(double.IsFinite(value)); WritePropertyName(propertyName); WriteNumberValue(value); }
        /// <summary>Writes "propertyName":number.</summary>
        public void WriteNumber(string propertyName, float value) { CheckFinite(float.IsFinite(value)); WritePropertyName(propertyName); WriteNumberValue(value); }
        /// <summary>Writes "propertyName":number.</summary>
        public void WriteNumber(string propertyName, decimal value) { WritePropertyName(propertyName); WriteNumberValue(value); }
        /// <summary>Writes "propertyName":number.</summary>
        public void WriteNumber(ReadOnlySpan<char> propertyName, int value) { WritePropertyName(propertyName); WriteNumberValue(value); }
        /// <summary>Writes "propertyName":number.</summary>
        public void WriteNumber(ReadOnlySpan<char> propertyName, long value) { WritePropertyName(propertyName); WriteNumberValue(value); }
        /// <summary>Writes "propertyName":number.</summary>
        public void WriteNumber(ReadOnlySpan<char> propertyName, uint value) { WritePropertyName(propertyName); WriteNumberValue(value); }
        /// <summary>Writes "propertyName":number.</summary>
        public void WriteNumber(ReadOnlySpan<char> propertyName, ulong value) { WritePropertyName(propertyName); WriteNumberValue(value); }
        /// <summary>Writes "propertyName":number.</summary>
        public void WriteNumber(ReadOnlySpan<char> propertyName, double value) { CheckFinite(double.IsFinite(value)); WritePropertyName(propertyName); WriteNumberValue(value); }
        /// <summary>Writes "propertyName":number.</summary>
        public void WriteNumber(ReadOnlySpan<char> propertyName, float value) { CheckFinite(float.IsFinite(value)); WritePropertyName(propertyName); WriteNumberValue(value); }
        /// <summary>Writes "propertyName":number.</summary>
        public void WriteNumber(ReadOnlySpan<char> propertyName, decimal value) { WritePropertyName(propertyName); WriteNumberValue(value); }
        /// <summary>Writes "propertyName":number, the name given as UTF-8.</summary>
        public void WriteNumber(ReadOnlySpan<byte> utf8PropertyName, int value) { WritePropertyName(utf8PropertyName); WriteNumberValue(value); }
        /// <summary>Writes "propertyName":number, the name given as UTF-8.</summary>
        public void WriteNumber(ReadOnlySpan<byte> utf8PropertyName, long value) { WritePropertyName(utf8PropertyName); WriteNumberValue(value); }
        /// <summary>Writes "propertyName":number, the name given as UTF-8.</summary>
        public void WriteNumber(ReadOnlySpan<byte> utf8PropertyName, uint value) { WritePropertyName(utf8PropertyName); WriteNumberValue(value); }
        /// <summary>Writes "propertyName":number, the name given as UTF-8.</summary>
        public void WriteNumber(ReadOnlySpan<byte> utf8PropertyName, ulong value) { WritePropertyName(utf8PropertyName); WriteNumberValue(value); }
        /// <summary>Writes "propertyName":number, the name given as UTF-8.</summary>
        public void WriteNumber(ReadOnlySpan<byte> utf8PropertyName, double value) { CheckFinite(double.IsFinite(value)); WritePropertyName(utf8PropertyName); WriteNumberValue(value); }
        /// <summary>Writes "propertyName":number, the name given as UTF-8.</summary>
        public void WriteNumber(ReadOnlySpan<byte> utf8PropertyName, float value) { CheckFinite(float.IsFinite(value)); WritePropertyName(utf8PropertyName); WriteNumberValue(value); }
        /// <summary>Writes "propertyName":number, the name given as UTF-8.</summary>
        public void WriteNumber(ReadOnlySpan<byte> utf8PropertyName, decimal value) { WritePropertyName(utf8PropertyName); WriteNumberValue(value); }

        /// <summary>Writes "propertyName":true or false.</summary>
        public void WriteBoolean(string propertyName, bool value) { WritePropertyName(propertyName); WriteBooleanValue(value); }
        /// <summary>Writes "propertyName":true or false.</summary>
        public void WriteBoolean(ReadOnlySpan<char> propertyName, bool value) { WritePropertyName(propertyName); WriteBooleanValue(value); }
        /// <summary>Writes "propertyName":true or false, the name given as UTF-8.</summary>
        public void WriteBoolean(ReadOnlySpan<byte> utf8PropertyName, bool value) { WritePropertyName(utf8PropertyName); WriteBooleanValue(value); }

        /// <summary>Writes "propertyName":null.</summary>
        public void WriteNull(string propertyName) { WritePropertyName(propertyName); WriteNullValue(); }
        /// <summary>Writes "propertyName":null.</summary>
        public void WriteNull(ReadOnlySpan<char> propertyName) { WritePropertyName(propertyName); WriteNullValue(); }
        /// <summary>Writes "propertyName":null, the name given as UTF-8.</summary>
        public void WriteNull(ReadOnlySpan<byte> utf8PropertyName) { WritePropertyName(utf8PropertyName); WriteNullValue(); }

        /// <summary>Writes "propertyName":"Base64 of bytes".</summary>
        public void WriteBase64String(string propertyName, ReadOnlySpan<byte> bytes) { WritePropertyName(propertyName); WriteBase64StringValue(bytes); }
        /// <summary>Writes "propertyName":"Base64 of bytes".</summary>
        public void WriteBase64String(ReadOnlySpan<char> propertyName, ReadOnlySpan<byte> bytes) { WritePropertyName(propertyName); WriteBase64StringValue(bytes); }
        /// <summary>Writes "propertyName":"Base64 of bytes", the name given as UTF-8.</summary>
        public void WriteBase64String(ReadOnlySpan<byte> utf8PropertyName, ReadOnlySpan<byte> bytes) { WritePropertyName(utf8PropertyName); WriteBase64StringValue(bytes); }

        // ---- output ----

        private void StartValue()
        {
            CheckNotDisposed();
            if (_validate)
                ValidateValue(start: false);
            BeforeValue();
        }

        private static void CheckFinite(bool finite)
        {
            if (!finite)
                throw new ArgumentException(".NET number values such as positive and negative infinity cannot be written as valid JSON. To make it work when using 'JsonSerializer', consider specifying 'JsonNumberHandling.AllowNamedFloatingPointLiterals' (see https://learn.microsoft.com/dotnet/api/system.text.json.serialization.jsonnumberhandling).");
        }

        // Room for count more bytes at the end of what is pending.
        private Span<byte> Reserve(int count)
        {
            if (_buffer == null || _buffer.Length - _pending < count)
            {
                int size = _buffer == null ? 256 : _buffer.Length * 2;
                while (size - _pending < count)
                    size *= 2;
                byte[] grown = new byte[size];
                if (_buffer != null)
                    new ReadOnlySpan<byte>(_buffer, 0, _pending).CopyTo(grown);
                _buffer = grown;
            }
            return new Span<byte>(_buffer, _pending, _buffer.Length - _pending);
        }

        private void WriteByte(byte b)
        {
            Reserve(1)[0] = b;
            _pending++;
        }

        private void WriteBytes(ReadOnlySpan<byte> bytes)
        {
            bytes.CopyTo(Reserve(bytes.Length));
            _pending += bytes.Length;
        }

        private void WriteNewLine() => WriteBytes(_newLine);

        private void WriteIndent(int depth)
        {
            int count = depth * _indentSize;
            Reserve(count).Slice(0, count).Fill(_indentByte);
            _pending += count;
        }

        private void WriteFormatted(int value) { Span<char> chars = stackalloc char[16]; value.TryFormat(chars, out int n, default, NumberFormatInfo.InvariantInfo); WriteAscii(chars.Slice(0, n)); }
        private void WriteFormatted(long value) { Span<char> chars = stackalloc char[24]; value.TryFormat(chars, out int n, default, NumberFormatInfo.InvariantInfo); WriteAscii(chars.Slice(0, n)); }
        private void WriteFormatted(uint value) { Span<char> chars = stackalloc char[16]; value.TryFormat(chars, out int n, default, NumberFormatInfo.InvariantInfo); WriteAscii(chars.Slice(0, n)); }
        private void WriteFormatted(ulong value) { Span<char> chars = stackalloc char[24]; value.TryFormat(chars, out int n, default, NumberFormatInfo.InvariantInfo); WriteAscii(chars.Slice(0, n)); }
        private void WriteFormatted(double value) { Span<char> chars = stackalloc char[32]; value.TryFormat(chars, out int n, default, NumberFormatInfo.InvariantInfo); WriteAscii(chars.Slice(0, n)); }
        private void WriteFormatted(float value) { Span<char> chars = stackalloc char[32]; value.TryFormat(chars, out int n, default, NumberFormatInfo.InvariantInfo); WriteAscii(chars.Slice(0, n)); }
        private void WriteFormatted(decimal value) { Span<char> chars = stackalloc char[40]; value.TryFormat(chars, out int n, default, NumberFormatInfo.InvariantInfo); WriteAscii(chars.Slice(0, n)); }

        private void WriteAscii(ReadOnlySpan<char> chars)
        {
            Span<byte> space = Reserve(chars.Length);
            for (int i = 0; i < chars.Length; i++)
                space[i] = (byte)chars[i];
            _pending += chars.Length;
        }

        // Text as UTF-8 with no escaping (comments); a lone surrogate is an error.
        private void WriteUtf8(ReadOnlySpan<char> text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (char.IsSurrogate(c))
                {
                    if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                    {
                        WriteCodePoint(char.ConvertToUtf32(c, text[i + 1]));
                        i++;
                        continue;
                    }
                    throw new ArgumentException("Cannot encode invalid UTF-16 text as JSON. Invalid surrogate value: '0x" + ((int)c).ToString("X") + "'.");
                }
                WriteCodePoint(c);
            }
        }

        private void WriteCodePoint(int cp)
        {
            Span<byte> space = Reserve(4);
            if (cp < 0x80) { space[0] = (byte)cp; _pending += 1; }
            else if (cp < 0x800) { space[0] = (byte)(0xC0 | (cp >> 6)); space[1] = (byte)(0x80 | (cp & 0x3F)); _pending += 2; }
            else if (cp < 0x10000) { space[0] = (byte)(0xE0 | (cp >> 12)); space[1] = (byte)(0x80 | ((cp >> 6) & 0x3F)); space[2] = (byte)(0x80 | (cp & 0x3F)); _pending += 3; }
            else { space[0] = (byte)(0xF0 | (cp >> 18)); space[1] = (byte)(0x80 | ((cp >> 12) & 0x3F)); space[2] = (byte)(0x80 | ((cp >> 6) & 0x3F)); space[3] = (byte)(0x80 | (cp & 0x3F)); _pending += 4; }
        }

        // One BMP character, escaped as the encoder wants it.
        private void WriteChar(char c)
        {
            if (!_encoder!.MustEscape(c))
            {
                WriteCodePoint(c);
                return;
            }
            switch (c)
            {
                case '\b': WriteBytes("\\b"u8); return;
                case '\t': WriteBytes("\\t"u8); return;
                case '\n': WriteBytes("\\n"u8); return;
                case '\f': WriteBytes("\\f"u8); return;
                case '\r': WriteBytes("\\r"u8); return;
                case '\\': WriteBytes("\\\\"u8); return;
                case '"':
                    if (_encoder.Relaxed) { WriteBytes("\\\""u8); return; }
                    break;
            }
            WriteEscaped(c);
        }

        private void WriteEscaped(int unit)
        {
            Span<byte> space = Reserve(6);
            space[0] = (byte)'\\';
            space[1] = (byte)'u';
            space[2] = (byte)JsonHelpers.HexDigit((unit >> 12) & 0xF);
            space[3] = (byte)JsonHelpers.HexDigit((unit >> 8) & 0xF);
            space[4] = (byte)JsonHelpers.HexDigit((unit >> 4) & 0xF);
            space[5] = (byte)JsonHelpers.HexDigit(unit & 0xF);
            _pending += 6;
        }

        private void WriteSupplementary(int cp)
        {
            // Both encoders escape characters past U+FFFF, as a surrogate pair.
            cp -= 0x10000;
            WriteEscaped(0xD800 + (cp >> 10));
            WriteEscaped(0xDC00 + (cp & 0x3FF));
        }

        private void WriteQuoted(ReadOnlySpan<char> text)
        {
            if (text.Length > 166666666)
                throw new ArgumentException("The JSON value of length " + text.Length.ToString() + " is too large and not supported.");
            WriteByte((byte)'"');
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (char.IsSurrogate(c))
                {
                    if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                    {
                        WriteSupplementary(char.ConvertToUtf32(c, text[i + 1]));
                        i++;
                    }
                    else
                    {
                        WriteEscaped(0xFFFD); // a lone surrogate, as .NET writes it
                    }
                    continue;
                }
                WriteChar(c);
            }
            WriteByte((byte)'"');
        }

        private void WriteQuoted(ReadOnlySpan<byte> utf8)
        {
            if (utf8.Length > 166666666)
                throw new ArgumentException("The JSON value of length " + utf8.Length.ToString() + " is too large and not supported.");
            WriteByte((byte)'"');
            for (int i = 0; i < utf8.Length;)
            {
                int cp = JsonHelpers.DecodeUtf8(utf8, i, out int length);
                if (cp < 0)
                {
                    int first = utf8[i];
                    int need = first >= 0xC2 && first <= 0xDF ? 2
                        : first >= 0xE0 && first <= 0xEF ? 3
                        : first >= 0xF0 && first <= 0xF4 ? 4 : 1;
                    while (length < need && i + length < utf8.Length)
                    {
                        int next = utf8[i + length];
                        if ((next & 0xC0) != 0x80 ||
                            (length == 1 && ((first == 0xE0 && next < 0xA0) ||
                                (first == 0xED && next >= 0xA0) ||
                                (first == 0xF0 && next < 0x90) ||
                                (first == 0xF4 && next >= 0x90))))
                            break;
                        length++;
                    }
                    WriteEscaped(0xFFFD);
                    i += length;
                    continue;
                }
                if (cp >= 0x10000)
                    WriteSupplementary(cp);
                else
                    WriteChar((char)cp);
                i += length;
            }
            WriteByte((byte)'"');
        }
    }
}
