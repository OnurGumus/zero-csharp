// Utf8JsonReader: reads JSON text (UTF-8) one token at a time, with .NET's
// names, tokens and messages (see lib/Json.cs for an example and for what
// differs from .NET).
//
// It is a ref struct over the whole document: ValueSpan points into the text.
// Reading at depths beyond 64 allocates a stack. In zero mode this is an
// unresolved lifetime hazard: if Read allocates or grows the stack in an
// object scope, the reader and its copies must not use it after that scope
// closes. Copies also share the stack and can interfere when they diverge.
// GetString makes a string (on the heap, or in an arena); ValueTextEquals and
// CopyString compare or copy without one.
//
// Text that isn't JSON throws JsonException with .NET's message, which says
// where: "'x' is an invalid start of a value. LineNumber: 2 |
// BytePositionInLine: 1." Lines and positions count from 0, positions in
// bytes.

#nullable enable annotations
using System;
using System.Buffers.Text;
using System.Globalization;
using System.Text;

namespace System.Text.Json
{
    /// <summary>Reads JSON text, given as UTF-8, one token at a time.</summary>
    public ref struct Utf8JsonReader
    {
        private readonly ReadOnlySpan<byte> _buffer;
        private readonly JsonReaderOptions _options;
        private readonly int _maxDepth;

        private int _consumed;
        private int _tokenStart;
        private int _valueStart;
        private int _valueLength;
        private JsonTokenType _tokenType;
        private JsonTokenType _previous; // the last token that wasn't a comment
        private bool _escaped;
        private bool _afterComma; // a comma was read, then a comment (CommentHandling.Allow)
        private bool _commaAfterName; // the comma followed a property name and a comment
        private bool _commaRead; // ReadComma read a comma since the last token
        private int _extraLines;      // line breaks that aren't \n: a // comment's lone \r, U+2028 or U+2029
        private int _extraLineStart;  // where the line after the last of them starts

        private int _depth;
        private ulong _kinds;      // bit d-1 set: the container at depth d is an object
        private byte[]? _deepKinds; // the same past depth 64
        private bool _inObject;
        internal IJsonPath? _path; // JsonSerializer's, while it reads
        private int _errorAt;     // ValueReaderAt's: where its conversion errors are

        /// <summary>A reader of <paramref name="jsonData"/>, which must be the whole document.</summary>
        public Utf8JsonReader(ReadOnlySpan<byte> jsonData, JsonReaderOptions options = default)
        {
            _buffer = jsonData;
            _options = options;
            _maxDepth = options.MaxDepth == 0 ? JsonReaderOptions.DefaultMaxDepth : options.MaxDepth;
            _consumed = 0;
            _tokenStart = 0;
            _valueStart = 0;
            _valueLength = 0;
            _tokenType = JsonTokenType.None;
            _previous = JsonTokenType.None;
            _escaped = false;
            _afterComma = false;
            _commaAfterName = false;
            _commaRead = false;
            _extraLines = 0;
            _extraLineStart = 0;
            _depth = 0;
            _kinds = 0;
            _deepKinds = null;
            _inObject = false;
            _path = null;
            _errorAt = -1;
        }

        // The whole text, for JsonDocument.ParseValue.
        internal readonly ReadOnlySpan<byte> Buffer => _buffer;
        internal readonly JsonReaderOptions Options => _options;

        /// <summary>The kind of the last token read.</summary>
        public readonly JsonTokenType TokenType => _tokenType;

        /// <summary>The text of the last token: a string's or property name's without its quotes and with its escapes as written, a number's, a literal's, a comment's.</summary>
        public readonly ReadOnlySpan<byte> ValueSpan => _buffer.Slice(_valueStart, _valueLength);

        /// <summary>Whether the last string or property name has escapes (\n, \u00E9) in ValueSpan.</summary>
        public readonly bool ValueIsEscaped => _escaped;

        /// <summary>Always false: the reader takes one span.</summary>
        public readonly bool HasValueSequence => false;

        /// <summary>How many bytes have been read.</summary>
        public readonly long BytesConsumed => _consumed;

        /// <summary>Where the last token starts (a string's at its opening quote).</summary>
        public readonly long TokenStartIndex => _tokenStart;

        /// <summary>How deep the last token is: 0 at the top level, the inside of an object or array one more than the object or array itself.</summary>
        public readonly int CurrentDepth =>
            _tokenType == JsonTokenType.StartObject || _tokenType == JsonTokenType.StartArray ? _depth - 1 : _depth;

        /// <summary>Whether the whole document is in the reader: always true.</summary>
        public readonly bool IsFinalBlock => true;

        // ---- reading ----

        /// <summary>Reads the next token: false at the end of the text. Throws JsonException where the text isn't JSON.</summary>
        public bool Read()
        {
            SkipSpace();
            if (_consumed >= _buffer.Length)
                return AtEnd();

            byte b = _buffer[_consumed];
            if (b == '/' && _options.CommentHandling == JsonCommentHandling.Allow)
                return ReadComment();

            if (_previous == JsonTokenType.None)
            {
                if (_tokenType == JsonTokenType.Comment && (b == '}' || b == ']'))
                    throw Error("'" + Printable(b) + "' is invalid without a matching open.", _consumed);
                return ReadValue(b);
            }

            if (_depth == 0)
            {
                if (_options.AllowMultipleValues)
                    return ReadValue(b);
                // A '/' that isn't a comment, when comments are skipped, gets the message of a value.
                if (b == (byte)'/' && _options.CommentHandling == JsonCommentHandling.Skip)
                    throw Error("'/' is an invalid start of a value.", _consumed);
                throw Error("'" + Printable(b) + "' is invalid after a single JSON value. Expected end of data.", _consumed);
            }

            // A '/' that isn't a comment: with comments disallowed, .NET says
            // this of it anywhere inside an object or array; with comments
            // skipped, that it can't start a value.
            if (b == (byte)'/' && _options.CommentHandling == JsonCommentHandling.Disallow)
                throw Error("'/' is invalid after a value. Expected either ',', '}', or ']'.", _consumed);
            if (b == (byte)'/' && _options.CommentHandling == JsonCommentHandling.Skip)
                throw Error("'/' is an invalid start of a value.", _consumed);

            if (_afterComma)
                return AfterComma(b);

            // After a comment token, .NET doesn't ask for the comma between
            // two items ([1/*c*/2] reads as [1,2]), and takes an end after a
            // property name ({"a":/*c*/} reads). Matched here, so a document
            // reads the same on both.
            bool afterComment = _tokenType == JsonTokenType.Comment;

            switch (_previous)
            {
                case JsonTokenType.PropertyName:
                    if (afterComment && (b == '}' || b == ']'))
                        return ReadEnd(b);
                    if (afterComment && b == ',')
                    {
                        _commaAfterName = true;
                        return ReadComma(); // {"a":/*c*/,"b":1} reads, in .NET
                    }
                    return ReadValue(b);
                case JsonTokenType.StartObject:
                    // After a comment, an end of either kind is taken as an end (a
                    // mismatch for ']'), as in .NET.
                    if (b == '}' || (afterComment && b == ']'))
                        return ReadEnd(b);
                    if (b == '"')
                        return ReadPropertyName();
                    throw Error(AfterCommentOr(b, "' is an invalid start of a property name. Expected a '\"'."), _consumed);
                case JsonTokenType.StartArray:
                    if (b == ']' || (afterComment && b == '}'))
                        return ReadEnd(b);
                    return ReadValue(b);
                default:
                    if (b == ',')
                        return ReadComma();
                    if (b == '}' || b == ']')
                        return ReadEnd(b);
                    if (afterComment)
                        return AfterComma(b);
                    throw Error("'" + Printable(b) + "' is invalid after a value. Expected either ',', '}', or ']'.", _consumed);
            }
        }

        // The comma at _consumed, and the token after it.
        private bool ReadComma()
        {
            int comma = _consumed;
            _consumed++;
            SkipSpace();
            if (_consumed >= _buffer.Length)
            {
                // .NET names the comma's place when nothing follows it, else the end.
                throw Error("Expected start of a property name or value, but instead reached end of data.", _consumed == comma + 1 ? comma : _consumed);
            }
            byte next = _buffer[_consumed];
            if (next == '/' && _options.CommentHandling == JsonCommentHandling.Allow)
            {
                _afterComma = true;
                return ReadComment();
            }
            _commaRead = true;
            bool read = AfterComma(next);
            _commaRead = false;
            return read;
        }

        /// <summary>Skips the children of the current object or array (or the value of the current property name): afterwards the token is its end (or the value).</summary>
        public void Skip()
        {
            if (_tokenType == JsonTokenType.PropertyName)
                Read();
            if (_tokenType == JsonTokenType.StartObject || _tokenType == JsonTokenType.StartArray)
            {
                int depth = CurrentDepth;
                do
                {
                    Read();
                }
                while (depth < CurrentDepth || !(_tokenType == JsonTokenType.EndObject || _tokenType == JsonTokenType.EndArray));
            }
        }

        /// <summary>Skip, which always succeeds: the whole document is in the reader.</summary>
        public bool TrySkip()
        {
            Skip();
            return true;
        }

        private bool AtEnd()
        {
            if (_depth != 0)
                throw Error("Expected depth to be zero at the end of the JSON payload. There is an open JSON object or array that should be closed.", _consumed);
            if (_tokenType == JsonTokenType.None && !_options.AllowMultipleValues)
                throw Error("The input does not contain any JSON tokens. Expected the input to start with a valid JSON token, when isFinalBlock is true.", _consumed);
            return false;
        }

        private bool AfterComma(byte b)
        {
            bool commentAfterComma = _afterComma; // a comment token came between the comma and b
            _afterComma = false;
            if (b == (byte)'/' && _options.CommentHandling == JsonCommentHandling.Skip)
                throw Error("'/' is an invalid start of a value.", _consumed);
            // After a comma and a comment, an end of the other kind is a mismatch
            // to .NET; with trailing commas allowed, one of the right kind ends.
            if (commentAfterComma && (b == '}' || b == ']') && ((b == '}') != _inObject || _options.AllowTrailingCommas))
                return ReadEnd(b);
            // A comma that followed a property name and a comment, and came
            // before another comment ({"a":/*c*/,/*d*/): .NET then takes a value
            // where a name would be, a string too ({"a":/*c*/,/*d*/"b","c":1}
            // reads "b" as a value).
            bool afterName = _commaAfterName;
            _commaAfterName = false;
            if (afterName && commentAfterComma && _inObject && b != '}')
                return ReadValue(b);
            if (_inObject)
            {
                if (b == '"')
                    return ReadPropertyName();
                if (b == '}')
                {
                    if (_options.AllowTrailingCommas)
                        return ReadEnd(b);
                    throw Error("The JSON object contains a trailing comma at the end which is not supported in this mode. Change the reader options.", _consumed);
                }
                throw Error(AfterCommentOr(b, "' is an invalid start of a property name. Expected a '\"'."), _consumed);
            }
            if (b == ']')
            {
                if (_options.AllowTrailingCommas)
                    return ReadEnd(b);
                throw Error("The JSON array contains a trailing comma at the end which is not supported in this mode. Change the reader options.", _consumed);
            }
            return ReadValue(b);
        }

        private bool ReadValue(byte b)
        {
            switch (b)
            {
                case (byte)'"':
                    ReadString();
                    SetToken(JsonTokenType.String);
                    return true;
                case (byte)'{':
                case (byte)'[':
                    bool isObject = b == '{';
                    if (_depth >= _maxDepth)
                        throw Error("The maximum configured depth of " + _maxDepth.ToString() + " has been exceeded. Cannot read next JSON " + (isObject ? "object." : "array."), _consumed);
                    _tokenStart = _consumed;
                    _valueStart = _consumed;
                    _valueLength = 1;
                    _escaped = false;
                    _consumed++;
                    Push(isObject);
                    SetToken(isObject ? JsonTokenType.StartObject : JsonTokenType.StartArray);
                    return true;
                case (byte)'t':
                    ReadLiteral("true"u8, "true");
                    SetToken(JsonTokenType.True);
                    return true;
                case (byte)'f':
                    ReadLiteral("false"u8, "false");
                    SetToken(JsonTokenType.False);
                    return true;
                case (byte)'n':
                    ReadLiteral("null"u8, "null");
                    SetToken(JsonTokenType.Null);
                    return true;
                default:
                    if (b == '-' || (b >= '0' && b <= '9'))
                    {
                        ReadNumber();
                        SetToken(JsonTokenType.Number);
                        return true;
                    }
                    throw Error(AfterCommentOr(b, "' is an invalid start of a value."), _consumed);
            }
        }

        private void SetToken(JsonTokenType type)
        {
            _tokenType = type;
            _previous = type;
        }

        private bool ReadEnd(byte b)
        {
            bool isObject = b == '}';
            if (isObject != _inObject)
                throw Error("'" + Printable(b) + "' is invalid without a matching open.", _consumed);
            _tokenStart = _consumed;
            _valueStart = _consumed;
            _valueLength = 1;
            _escaped = false;
            _consumed++;
            Pop();
            SetToken(isObject ? JsonTokenType.EndObject : JsonTokenType.EndArray);
            return true;
        }

        private bool ReadPropertyName()
        {
            ReadString();
            // The colon is read with the name; no comment may come between them.
            while (_consumed < _buffer.Length && IsSpace(_buffer[_consumed]))
                _consumed++;
            if (_consumed >= _buffer.Length)
                throw Error("Expected a value, but instead reached end of data.", _consumed);
            byte b = _buffer[_consumed];
            if (b != ':')
                throw Error("'" + Printable(b) + "' is invalid after a property name. Expected a ':'.", _consumed);
            _consumed++;
            SetToken(JsonTokenType.PropertyName);
            return true;
        }

        // A string or property name, from its opening quote at _consumed.
        private void ReadString()
        {
            int start = _consumed;
            int i = start + 1;
            bool escaped = false;
            while (true)
            {
                if (i >= _buffer.Length)
                    throw Error("Expected end of string, but instead reached end of data.", i);
                byte b = _buffer[i];
                if (b == '"')
                    break;
                if (b == '\\')
                {
                    escaped = true;
                    i++;
                    if (i >= _buffer.Length)
                        throw Error("Expected end of string, but instead reached end of data.", i);
                    byte e = _buffer[i];
                    if (e == 'u')
                    {
                        for (int k = 1; k <= 4; k++)
                        {
                            if (i + k >= _buffer.Length)
                                throw Error("Expected end of string, but instead reached end of data.", i + k);
                            if (JsonHelpers.HexValue(_buffer[i + k]) < 0)
                                throw Error("'" + Printable(_buffer[i + k]) + "' is not a hex digit following '\\u' within a JSON string. The string should be correctly escaped.", i + k);
                        }
                        i += 5;
                        continue;
                    }
                    if (e != '"' && e != '\\' && e != '/' && e != 'b' && e != 'f' && e != 'n' && e != 'r' && e != 't')
                        throw Error("'" + Printable(e) + "' is an invalid escapable character within a JSON string. The string should be correctly escaped.", i);
                    i++;
                    continue;
                }
                if (b < 0x20)
                    throw Error("'" + Printable(b) + "' is invalid within a JSON string. The string should be correctly escaped.", i);
                i++;
            }
            _tokenStart = start;
            _valueStart = start + 1;
            _valueLength = i - start - 1;
            _escaped = escaped;
            _consumed = i + 1;
        }

        private void ReadNumber()
        {
            int start = _consumed;
            int i = start;
            bool fraction = false; // the digits last read were after the decimal point
            if (_buffer[i] == '-')
            {
                i++;
                if (i >= _buffer.Length)
                    throw Error("Expected a digit ('0'-'9'), but instead reached end of data.", i);
                if (!IsDigit(_buffer[i]))
                    throw Error("'" + Printable(_buffer[i]) + "' is invalid within a number, immediately after a sign character ('+' or '-'). Expected a digit ('0'-'9').", i);
            }
            if (_buffer[i] == '0')
            {
                i++;
                if (i < _buffer.Length && IsDigit(_buffer[i]))
                    throw Error("Invalid leading zero before '" + Printable(_buffer[i]) + "'.", i);
            }
            else
            {
                while (i < _buffer.Length && IsDigit(_buffer[i]))
                    i++;
            }
            if (i < _buffer.Length && _buffer[i] == '.')
            {
                i++;
                if (i >= _buffer.Length)
                    throw Error("Expected a digit ('0'-'9'), but instead reached end of data.", i);
                if (!IsDigit(_buffer[i]))
                    throw Error("'" + Printable(_buffer[i]) + "' is invalid within a number, immediately after a decimal point ('.'). Expected a digit ('0'-'9').", i);
                while (i < _buffer.Length && IsDigit(_buffer[i]))
                    i++;
                fraction = true;
            }
            if (i < _buffer.Length && (_buffer[i] == 'e' || _buffer[i] == 'E'))
            {
                i++;
                if (i >= _buffer.Length)
                    throw Error("Expected a digit ('0'-'9'), but instead reached end of data.", i);
                if (_buffer[i] == '+' || _buffer[i] == '-')
                {
                    i++;
                    if (i >= _buffer.Length)
                        throw Error("Expected a digit ('0'-'9'), but instead reached end of data.", i);
                    if (!IsDigit(_buffer[i]))
                        throw Error("'" + Printable(_buffer[i]) + "' is invalid within a number, immediately after a sign character ('+' or '-'). Expected a digit ('0'-'9').", i);
                }
                else if (!IsDigit(_buffer[i]))
                {
                    throw Error("'" + Printable(_buffer[i]) + "' is invalid within a number, immediately after a sign character ('+' or '-'). Expected a digit ('0'-'9').", i);
                }
                while (i < _buffer.Length && IsDigit(_buffer[i]))
                    i++;
                fraction = false;
            }
            if (i >= _buffer.Length)
            {
                if (_depth != 0)
                    throw Error("'" + Printable(_buffer[i - 1]) + "' is an invalid end of a number. Expected a delimiter.", i);
            }
            else
            {
                byte d = _buffer[i];
                if (d != ',' && d != '}' && d != ']' && d != ' ' && d != '\n' && d != '\r' && d != '\t' && d != '/')
                    throw Error("'" + Printable(d) + (fraction ? "' is an invalid end of a number. Expected 'E' or 'e'." : "' is an invalid end of a number. Expected a delimiter."), i);
            }
            _tokenStart = start;
            _valueStart = start;
            _valueLength = i - start;
            _escaped = false;
            _consumed = i;
        }

        private void ReadLiteral(ReadOnlySpan<byte> literal, string name)
        {
            int start = _consumed;
            for (int k = 1; k < literal.Length; k++)
            {
                // .NET's message quotes the rest of the text, from the literal on.
                if (start + k >= _buffer.Length || _buffer[start + k] != literal[k])
                    throw Error("'" + Encoding.UTF8.GetString(_buffer.Slice(start)) + "' is an invalid JSON literal. Expected the literal '" + name + "'.", start + k);
            }
            _tokenStart = start;
            _valueStart = start;
            _valueLength = literal.Length;
            _escaped = false;
            _consumed = start + literal.Length;
        }

        private bool ReadComment()
        {
            int start = _consumed;
            int end = SkipComment(start, out int textStart, out int textLength);
            _tokenStart = start;
            _valueStart = textStart;
            _valueLength = textLength;
            _escaped = false;
            _consumed = end;
            _tokenType = JsonTokenType.Comment;
            return true;
        }

        // The comment at start ('/'): where it ends, and where its text is.
        private int SkipComment(int start, out int textStart, out int textLength)
        {
            int i = start + 1;
            if (i >= _buffer.Length)
                throw Error("Unexpected end of data while reading a comment.", start);
            byte kind = _buffer[i];
            if (kind == '*')
            {
                textStart = i + 1;
                for (int k = textStart; k + 1 < _buffer.Length; k++)
                {
                    if (_buffer[k] == '*' && _buffer[k + 1] == '/')
                    {
                        textLength = k - textStart;
                        return k + 2;
                    }
                }
                throw Error("Expected end of comment, but instead reached end of data.", start);
            }
            if (kind == '/')
            {
                textStart = i + 1;
                int k = textStart;
                while (k < _buffer.Length)
                {
                    byte b = _buffer[k];
                    if (b == '\n' || b == '\r')
                        break;
                    if (b == 0xE2 && k + 2 < _buffer.Length && _buffer[k + 1] == 0x80 && (_buffer[k + 2] == 0xA8 || _buffer[k + 2] == 0xA9))
                        break;
                    k++;
                }
                textLength = k - textStart;
                // The line's end is part of the comment.
                if (k < _buffer.Length)
                {
                    if (_buffer[k] == (byte)'\r' && k + 1 < _buffer.Length && _buffer[k + 1] == (byte)'\n')
                    {
                        k += 2;
                    }
                    else if (_buffer[k] == (byte)'\n')
                    {
                        k++;
                    }
                    else
                    {
                        // .NET starts a new line here too, for its messages.
                        k += _buffer[k] == 0xE2 ? 3 : 1;
                        _extraLines++;
                        _extraLineStart = k;
                    }
                }
                return k;
            }
            throw Error("'" + Printable(kind) + "' is invalid after '/' at the beginning of the comment. Expected either '/' or '*'.", start);
        }

        // The message for a byte that can't start what comes next: right after
        // a comment token .NET says so, in a message of its own; once a comma
        // has followed the comment ([{}/*c*/,,), the usual message.
        private readonly string AfterCommentOr(byte b, string rest) =>
            _tokenType == JsonTokenType.Comment && !_commaRead && b == (byte)',' && _previous != JsonTokenType.PropertyName && (_depth > 0 || _previous == JsonTokenType.None)
                ? "'" + Printable(b) + "' is an invalid start of a property name or value, after a comment."
                : "'" + Printable(b) + rest;

        // Whether a comment starts at start: /* or //. A '/' that isn't one is left for
        // the grammar to report.
        private readonly bool IsComment(int start) =>
            start + 1 < _buffer.Length && (_buffer[start + 1] == (byte)'*' || _buffer[start + 1] == (byte)'/');

        private void SkipSpace()
        {
            while (_consumed < _buffer.Length)
            {
                byte b = _buffer[_consumed];
                if (b == ' ' || b == '\n' || b == '\r' || b == '\t')
                {
                    _consumed++;
                    continue;
                }
                if (b == '/' && _options.CommentHandling == JsonCommentHandling.Skip && IsComment(_consumed))
                {
                    _consumed = SkipComment(_consumed, out _, out _);
                    continue;
                }
                break;
            }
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
                        new ReadOnlySpan<byte>(_deepKinds).CopyTo(grown);
                    _deepKinds = grown;
                }
                _deepKinds[index] = isObject ? (byte)1 : (byte)0;
            }
            _depth++;
            _inObject = isObject;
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

        private static bool IsDigit(byte b) => b >= '0' && b <= '9';

        private static bool IsSpace(byte b) => b == (byte)' ' || b == (byte)'\n' || b == (byte)'\r' || b == (byte)'\t';

        // A byte as .NET's messages show it: itself if printable ASCII, else 0xXX.
        private static string Printable(byte b) =>
            b >= 0x20 && b < 0x7F ? ((char)b).ToString() : "0x" + JsonHelpers.HexDigit(b >> 4) + JsonHelpers.HexDigit(b & 0xF);

        private static string Text(ReadOnlySpan<byte> bytes)
        {
            Span<char> chars = stackalloc char[bytes.Length];
            for (int i = 0; i < bytes.Length; i++)
                chars[i] = (char)bytes[i];
            return new string(chars);
        }

        // JsonSerializer's exception for the token just read: where it ends.
        internal readonly JsonException ErrorAfterToken(string message) => Error(message, _errorAt >= 0 ? _errorAt : _consumed);

        // A reader of the value that starts at start, read already by this
        // one (JsonSerializer reads some members after their object): its
        // conversion errors are put where this reader is, as .NET's.
        internal readonly Utf8JsonReader ValueReaderAt(int start)
        {
            var value = new Utf8JsonReader(_buffer, _options);
            value._consumed = start;
            value._path = _path;
            value._errorAt = _consumed;
            value._extraLines = _extraLines;
            value._extraLineStart = _extraLineStart;
            return value;
        }

        // A JsonException for the text at index, with its line and position,
        // and, while JsonSerializer reads, the JSONPath of where it is.
        private readonly JsonException Error(string message, int index)
        {
            Where(index, out long line, out long position);
            string? path = _path?.Path();
            string where = path == null ? " LineNumber: " : " Path: " + path + " | LineNumber: ";
            return new JsonException(message + where + line.ToString() + " | BytePositionInLine: " + position.ToString() + ".", path, line, position);
        }

        private readonly void Where(int index, out long line, out long position)
        {
            line = 0;
            int lineStart = 0;
            for (int i = 0; i < index && i < _buffer.Length; i++)
            {
                if (_buffer[i] == '\n')
                {
                    line++;
                    lineStart = i + 1;
                }
            }
            line += _extraLines;
            if (_extraLineStart > lineStart && _extraLineStart <= index)
                lineStart = _extraLineStart;
            position = index - lineStart;
        }

        // ---- values ----

        /// <summary>The string or property name, unescaped; null for a null token.</summary>
        public readonly string? GetString()
        {
            if (_tokenType == JsonTokenType.Null)
                return null;
            if (_tokenType != JsonTokenType.String && _tokenType != JsonTokenType.PropertyName)
                throw new InvalidOperationException("Cannot get the value of a token type '" + JsonHelpers.TokenName(_tokenType) + "' as a string.");
            ReadOnlySpan<byte> value = ValueSpan;
            char[] chars = new char[value.Length];
            int count = Unescape(value, chars);
            return new string(chars, 0, count);
        }

        // JsonSerializer reports a conversion error with a path for bad
        // UTF-8 and unpaired surrogates. Direct GetString keeps its own
        // InvalidOperationException and the order of its checks.
        internal readonly bool TryDecodeString([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? text)
        {
            ReadOnlySpan<byte> value = ValueSpan;
            char[] chars = new char[value.Length];
            bool valid = TryUnescape(value, chars, out int count);
            text = valid ? new string(chars, 0, count) : null;
            return valid;
        }

        /// <summary>Copies the string or property name, unescaped, into <paramref name="destination"/>: how many chars.</summary>
        public readonly int CopyString(Span<char> destination)
        {
            if (_tokenType != JsonTokenType.String && _tokenType != JsonTokenType.PropertyName)
                throw new InvalidOperationException("Cannot get the value of a token type '" + JsonHelpers.TokenName(_tokenType) + "' as a string.");
            ReadOnlySpan<byte> utf8 = UnescapedUtf8();
            // In order, as .NET's UTF-8 decoder goes: whichever comes first, bytes
            // that aren't UTF-8 or the end of the room, is what's thrown, with
            // the decoder's message; out of room, the destination is cleared.
            int n = 0;
            for (int i = 0; i < utf8.Length;)
            {
                int cp = JsonHelpers.DecodeUtf8(utf8, i, out int length);
                if (cp < 0)
                    throw new InvalidOperationException("Cannot transcode invalid UTF-8 JSON text to UTF-16 string.");
                int units = cp >= 0x10000 ? 2 : 1;
                if (n + units > destination.Length)
                {
                    destination.Clear();
                    throw new ArgumentException("The output char buffer is too small to contain the decoded characters, encoding codepage '65001' and fallback 'System.Text.DecoderExceptionFallback'.", "chars");
                }
                if (units == 2)
                {
                    destination[n++] = (char)(0xD800 + ((cp - 0x10000) >> 10));
                    destination[n++] = (char)(0xDC00 + ((cp - 0x10000) & 0x3FF));
                }
                else
                {
                    destination[n++] = (char)cp;
                }
                i += length;
            }
            return n;
        }

        // The string's text with its escapes undone, as UTF-8 that may not be
        // valid (checked by whoever uses it); a lone escaped surrogate throws.
        internal readonly ReadOnlySpan<byte> UnescapedUtf8()
        {
            ReadOnlySpan<byte> value = ValueSpan;
            if (!_escaped)
                return value;
            byte[] bytes = new byte[value.Length];
            if (!TryUnescapeUtf8(value, bytes, out int count, out string? error, checkUtf8: false))
                throw new InvalidOperationException(error);
            return new ReadOnlySpan<byte>(bytes, 0, count);
        }

        /// <summary>Copies the string or property name, unescaped, as UTF-8 into <paramref name="utf8Destination"/>: how many bytes.</summary>
        public readonly int CopyString(Span<byte> utf8Destination)
        {
            if (_tokenType != JsonTokenType.String && _tokenType != JsonTokenType.PropertyName)
                throw new InvalidOperationException("Cannot get the value of a token type '" + JsonHelpers.TokenName(_tokenType) + "' as a string.");
            ReadOnlySpan<byte> value = ValueSpan;
            int written;
            if (!_escaped)
            {
                if (value.Length > utf8Destination.Length)
                    throw new ArgumentException("Destination is too short.", "destination");
                value.CopyTo(utf8Destination);
                written = value.Length;
            }
            else if (!TryUnescapeInto(value, utf8Destination, out written))
            {
                utf8Destination.Slice(0, written).Clear();
                throw new ArgumentException("Destination is too short.");
            }
            // Then, as in .NET, that what was copied is UTF-8.
            for (int i = 0; i < written;)
            {
                if (JsonHelpers.DecodeUtf8(utf8Destination.Slice(0, written), i, out int length) < 0)
                    throw new InvalidOperationException("Cannot transcode invalid UTF-8 JSON text to UTF-16 string.");
                i += length;
            }
            return written;
        }

        // Unescapes value (which has an escape) straight into destination, in
        // the order .NET does, so the same thing is found first: no room (false),
        // or a lone escaped surrogate (thrown). As in .NET, the text after the
        // last escape must leave a byte to spare.
        private static bool TryUnescapeInto(ReadOnlySpan<byte> value, Span<byte> destination, out int written)
        {
            int i = value.IndexOf((byte)'\\');
            written = 0;
            if (i > destination.Length)
                return false;
            value.Slice(0, i).CopyTo(destination);
            written = i;
            while (true)
            {
                // At a backslash.
                if (written == destination.Length)
                    return false;
                byte e = value[i + 1];
                if (e != 'u')
                {
                    destination[written++] = e switch
                    {
                        (byte)'b' => (byte)'\b',
                        (byte)'f' => (byte)'\f',
                        (byte)'n' => (byte)'\n',
                        (byte)'r' => (byte)'\r',
                        (byte)'t' => (byte)'\t',
                        _ => e,
                    };
                    i += 2;
                }
                else
                {
                    int cp = Hex4(value, i + 2);
                    i += 6;
                    if (cp >= 0xDC00 && cp <= 0xDFFF)
                        throw new InvalidOperationException("Cannot read invalid UTF-16 JSON text as string. Invalid surrogate value: '0x" + HexString(cp) + "'.");
                    if (cp >= 0xD800 && cp <= 0xDBFF)
                    {
                        if (value.Length < i + 6 || value[i] != '\\' || value[i + 1] != 'u')
                            throw new InvalidOperationException("Cannot read incomplete UTF-16 JSON text as string with missing low surrogate.");
                        int low = Hex4(value, i + 2);
                        i += 6;
                        if (low < 0xDC00 || low > 0xDFFF)
                            throw new InvalidOperationException("Cannot read invalid UTF-16 JSON text as string. Invalid surrogate value: '0x" + HexString(low) + "'.");
                        cp = 0x10000 + ((cp - 0xD800) << 10) + (low - 0xDC00);
                    }
                    int size = cp < 0x80 ? 1 : cp < 0x800 ? 2 : cp < 0x10000 ? 3 : 4;
                    if (written + size > destination.Length)
                        return false;
                    if (size == 1) { destination[written++] = (byte)cp; }
                    else if (size == 2) { destination[written++] = (byte)(0xC0 | (cp >> 6)); destination[written++] = (byte)(0x80 | (cp & 0x3F)); }
                    else if (size == 3) { destination[written++] = (byte)(0xE0 | (cp >> 12)); destination[written++] = (byte)(0x80 | ((cp >> 6) & 0x3F)); destination[written++] = (byte)(0x80 | (cp & 0x3F)); }
                    else { destination[written++] = (byte)(0xF0 | (cp >> 18)); destination[written++] = (byte)(0x80 | ((cp >> 12) & 0x3F)); destination[written++] = (byte)(0x80 | ((cp >> 6) & 0x3F)); destination[written++] = (byte)(0x80 | (cp & 0x3F)); }
                }
                if (i == value.Length)
                    return true;
                if (value[i] != '\\')
                {
                    int next = value.Slice(i).IndexOf((byte)'\\');
                    int plain = next < 0 ? value.Length - i : next;
                    if (written + plain >= destination.Length)
                        return false;
                    value.Slice(i, plain).CopyTo(destination.Slice(written));
                    written += plain;
                    i += plain;
                    if (i == value.Length)
                        return true;
                }
            }
        }

        /// <summary>Whether the string or property name, unescaped, is <paramref name="utf8Text"/>.</summary>
        public readonly bool ValueTextEquals(ReadOnlySpan<byte> utf8Text)
        {
            CheckComparable();
            ReadOnlySpan<byte> value = ValueSpan;
            if (!_escaped)
                return value.SequenceEqual(utf8Text);
            // Unescaping makes text at most 6 times shorter (A is A), so
            // only text that could match is unescaped, and only once the text
            // before the first escape matches, as in .NET.
            if (utf8Text.Length > value.Length || utf8Text.Length < value.Length / 6)
                return false;
            int escape = value.IndexOf((byte)'\\');
            if (!utf8Text.StartsWith(value.Slice(0, escape)))
                return false;
            CheckEscapedSurrogates(value);
            // Unescaped text is shorter than the escaped: on the stack when
            // short, so a lookup in a loop doesn't fill the arena.
            Span<byte> bytes = value.Length <= 256 ? stackalloc byte[value.Length] : new byte[value.Length];
            TryUnescapeUtf8(value, bytes, out int count, out _, checkUtf8: false);
            return bytes.Slice(0, count).SequenceEqual(utf8Text);
        }

        /// <summary>Whether the string or property name, unescaped, is <paramref name="text"/>.</summary>
        public readonly bool ValueTextEquals(ReadOnlySpan<char> text)
        {
            CheckComparable();
            ReadOnlySpan<byte> value = ValueSpan;
            if (!_escaped)
                return Utf8EqualsUtf16(value, text);
            // As UTF-8, then as the bytes are compared (which turns down text
            // that can't match before it looks at the escapes, as .NET does);
            // text that isn't valid UTF-16 matches nothing.
            int max = text.Length * 3;
            Span<byte> utf8 = max <= 256 ? stackalloc byte[max] : new byte[max];
            int n = 0;
            for (int i = 0; i < text.Length; i++)
            {
                int cp = text[i];
                if (char.IsSurrogate(text[i]))
                {
                    if (!char.IsHighSurrogate(text[i]) || i + 1 >= text.Length || !char.IsLowSurrogate(text[i + 1]))
                        return false;
                    cp = char.ConvertToUtf32(text[i], text[i + 1]);
                    i++;
                }
                if (cp < 0x80) { utf8[n++] = (byte)cp; }
                else if (cp < 0x800) { utf8[n++] = (byte)(0xC0 | (cp >> 6)); utf8[n++] = (byte)(0x80 | (cp & 0x3F)); }
                else if (cp < 0x10000) { utf8[n++] = (byte)(0xE0 | (cp >> 12)); utf8[n++] = (byte)(0x80 | ((cp >> 6) & 0x3F)); utf8[n++] = (byte)(0x80 | (cp & 0x3F)); }
                else { utf8[n++] = (byte)(0xF0 | (cp >> 18)); utf8[n++] = (byte)(0x80 | ((cp >> 12) & 0x3F)); utf8[n++] = (byte)(0x80 | ((cp >> 6) & 0x3F)); utf8[n++] = (byte)(0x80 | (cp & 0x3F)); }
            }
            return ValueTextEquals(utf8.Slice(0, n));
        }

        // Whether UTF-8 text is the UTF-16 text, compared one code point
        // at a time, without a copy. Text that isn't valid UTF-16 matches
        // nothing.
        internal static bool Utf8EqualsUtf16(ReadOnlySpan<byte> utf8, ReadOnlySpan<char> text)
        {
            if (utf8.Length < text.Length || utf8.Length > text.Length * 3)
                return false;
            int n = 0;
            for (int i = 0; i < text.Length; i++)
            {
                int cp = text[i];
                if (char.IsSurrogate(text[i]))
                {
                    if (!char.IsHighSurrogate(text[i]) || i + 1 >= text.Length || !char.IsLowSurrogate(text[i + 1]))
                        return false;
                    cp = char.ConvertToUtf32(text[i], text[i + 1]);
                    i++;
                }
                int length = cp < 0x80 ? 1 : cp < 0x800 ? 2 : cp < 0x10000 ? 3 : 4;
                if (n + length > utf8.Length)
                    return false;
                bool same = length switch
                {
                    1 => utf8[n] == cp,
                    2 => utf8[n] == (byte)(0xC0 | (cp >> 6)) && utf8[n + 1] == (byte)(0x80 | (cp & 0x3F)),
                    3 => utf8[n] == (byte)(0xE0 | (cp >> 12)) && utf8[n + 1] == (byte)(0x80 | ((cp >> 6) & 0x3F)) && utf8[n + 2] == (byte)(0x80 | (cp & 0x3F)),
                    _ => utf8[n] == (byte)(0xF0 | (cp >> 18)) && utf8[n + 1] == (byte)(0x80 | ((cp >> 12) & 0x3F)) && utf8[n + 2] == (byte)(0x80 | ((cp >> 6) & 0x3F)) && utf8[n + 3] == (byte)(0x80 | (cp & 0x3F)),
                };
                if (!same)
                    return false;
                n += length;
            }
            return n == utf8.Length;
        }

        /// <summary>Whether the string or property name, unescaped, is <paramref name="text"/>.</summary>
        public readonly bool ValueTextEquals(string text) => ValueTextEquals(text.AsSpan());

        private readonly void CheckComparable()
        {
            if (_tokenType != JsonTokenType.String && _tokenType != JsonTokenType.PropertyName)
                throw new InvalidOperationException("Cannot compare the value of a token type '" + JsonHelpers.TokenName(_tokenType) + "' to text.");
        }

        /// <summary>True for true, false for false.</summary>
        public readonly bool GetBoolean()
        {
            if (_tokenType == JsonTokenType.True)
                return true;
            if (_tokenType == JsonTokenType.False)
                return false;
            throw new InvalidOperationException("Cannot get the value of a token type '" + JsonHelpers.TokenName(_tokenType) + "' as a boolean.");
        }

        /// <summary>The bytes of a Base64 string.</summary>
        public readonly byte[] GetBytesFromBase64()
        {
            if (!TryGetBytesFromBase64(out byte[]? value))
                throw new FormatException("Cannot decode JSON text that is not encoded as valid Base64 to bytes.");
            return value;
        }

        /// <summary>The bytes of a Base64 string, if it is one.</summary>
        public readonly bool TryGetBytesFromBase64([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out byte[]? value)
        {
            if (_tokenType != JsonTokenType.String)
                throw new InvalidOperationException("Cannot get the value of a token type '" + JsonHelpers.TokenName(_tokenType) + "' as a string.");
            ReadOnlySpan<byte> text = ValueSpan;
            if (_escaped)
            {
                // Surrogates are checked, as in GetString; bytes that aren't UTF-8
                // just aren't Base64.
                byte[] unescaped = new byte[text.Length];
                if (!TryUnescapeUtf8(text, unescaped, out int count, out string? error, checkUtf8: false))
                    throw new InvalidOperationException(error);
                text = new ReadOnlySpan<byte>(unescaped, 0, count);
            }
            value = null;
            // Whitespace is skipped, as .NET's Base64 does.
            byte[] bytes = new byte[Base64.GetMaxDecodedFromUtf8Length(text.Length)];
            if (Base64.DecodeFromUtf8(text, bytes, out int consumed, out int written) != System.Buffers.OperationStatus.Done || consumed != text.Length)
                return false;
            if (written != bytes.Length)
            {
                byte[] exact = new byte[written];
                new ReadOnlySpan<byte>(bytes, 0, written).CopyTo(exact);
                bytes = exact;
            }
            value = bytes;
            return true;
        }

        /// <summary>The string as a Guid; FormatException unless it is one in the "D" format (dddddddd-dddd-dddd-dddd-dddddddddddd).</summary>
        public readonly Guid GetGuid()
        {
            if (!TryGetGuid(out Guid value))
                throw new FormatException("The JSON value is not in a supported Guid format.");
            return value;
        }

        /// <summary>The string as a Guid, if it is one in the "D" format: 32 hex digits, either case, with the four dashes.</summary>
        public readonly bool TryGetGuid(out Guid value)
        {
            if (_tokenType != JsonTokenType.String)
                throw new InvalidOperationException("Cannot get the value of a token type '" + JsonHelpers.TokenName(_tokenType) + "' as a string.");
            value = default;
            scoped ReadOnlySpan<byte> text = ValueSpan;
            // .NET's limit: 36 characters, each escaped as \uXXXX at most.
            if (text.Length > 6 * 36)
                return false;
            Span<byte> unescaped = stackalloc byte[6 * 36];
            if (_escaped)
            {
                // Surrogates are checked, as in GetString.
                if (!TryUnescapeUtf8(text, unescaped, out int count, out string? error, checkUtf8: false))
                    throw new InvalidOperationException(error);
                text = unescaped.Slice(0, count);
            }
            // Only "D", strictly (as .NET's Utf8Parser): none of Guid.Parse's
            // other formats or leniencies.
            if (text.Length != 36)
                return false;
            Span<byte> bytes = stackalloc byte[16];
            int at = 0;
            for (int i = 0; i < 16; i++)
            {
                if (at == 8 || at == 13 || at == 18 || at == 23)
                {
                    if (text[at] != '-')
                        return false;
                    at++;
                }
                int high = HexDigit(text[at]), low = HexDigit(text[at + 1]);
                if ((high | low) < 0)
                    return false;
                bytes[i] = (byte)(high << 4 | low);
                at += 2;
            }
            value = new Guid(bytes, bigEndian: true);
            return true;
        }

        /// <summary>The string as a DateTime; FormatException unless it is an ISO 8601 date (and time) as .NET reads one.</summary>
        public readonly DateTime GetDateTime()
        {
            if (!TryGetDateTime(out DateTime value))
                throw new FormatException("The JSON value is not in a supported DateTime format.");
            return value;
        }

        /// <summary>The string as a DateTimeOffset; FormatException unless it is an ISO 8601 date (and time) as .NET reads one.</summary>
        public readonly DateTimeOffset GetDateTimeOffset()
        {
            if (!TryGetDateTimeOffset(out DateTimeOffset value))
                throw new FormatException("The JSON value is not in a supported DateTimeOffset format.");
            return value;
        }

        /// <summary>
        /// The string as a DateTime, if it is an ISO 8601 date and time as .NET reads one:
        /// YYYY-MM-DD, then optionally Thh:mm, :ss, a fraction of up to 16 digits (7 kept), and Z or
        /// an offset (+|-)hh[:mm]. With Z it's UTC; with an offset, converted to local time; else Unspecified.
        /// </summary>
        public readonly bool TryGetDateTime(out DateTime value)
        {
            value = default;
            if (!IsoDate.TryRead(this, out IsoDate date))
                return false;
            if (date.OffsetToken == 'Z')
                return date.TryCreateDateTime(DateTimeKind.Utc, out value);
            if (date.OffsetToken == 0)
                return date.TryCreateDateTime(DateTimeKind.Unspecified, out value);
            if (!date.TryCreateDateTimeOffset(out DateTimeOffset withOffset))
                return false;
            value = withOffset.LocalDateTime;
            return true;
        }

        /// <summary>The string as a DateTimeOffset, if it is an ISO 8601 date and time (see TryGetDateTime); without Z or an offset, it is local time.</summary>
        public readonly bool TryGetDateTimeOffset(out DateTimeOffset value)
        {
            value = default;
            if (!IsoDate.TryRead(this, out IsoDate date))
                return false;
            if (date.OffsetToken != 0)
                return date.TryCreateDateTimeOffset(out value);
            // Local time, with the zone's offset at that time.
            if (!date.TryCreateDateTime(DateTimeKind.Local, out DateTime local))
                return false;
            return IsoDate.TryCreate(local.Ticks, TimeZoneInfo.Local.GetUtcOffset(local).Ticks, out value);
        }

        // An ISO 8601-1:2019 date and time as .NET's JsonHelpers.Date.cs reads
        // it (dotnet/runtime, MIT), checked here before anything is made
        // where .NET catches DateTimeOffset's ArgumentOutOfRangeException.
        private struct IsoDate
        {
            // The longest .NET reads: 'O' for a DateTimeOffset (33) with up to
            // 16 fraction digits instead of 7.
            private const int MaxLength = 33 + 16 - 7;

            private int _year, _month, _day, _hour, _minute, _second, _fraction, _offsetHours, _offsetMinutes;
            public byte OffsetToken;

            public static bool TryRead(in Utf8JsonReader reader, out IsoDate date)
            {
                date = default;
                if (reader._tokenType != JsonTokenType.String)
                    throw new InvalidOperationException("Cannot get the value of a token type '" + JsonHelpers.TokenName(reader._tokenType) + "' as a string.");
                ReadOnlySpan<byte> text = reader.ValueSpan;
                if (text.Length < 10 || text.Length > 6 * MaxLength)
                    return false;
                if (reader._escaped)
                {
                    Span<byte> unescaped = stackalloc byte[6 * MaxLength];
                    // Surrogates are checked, as in GetString.
                    if (!TryUnescapeUtf8(text, unescaped, out int count, out string? error, checkUtf8: false))
                        throw new InvalidOperationException(error);
                    return count >= 10 && count <= MaxLength && date.Parse(unescaped.Slice(0, count));
                }
                return date.Parse(text);
            }

            private bool Parse(ReadOnlySpan<byte> s)
            {
                // YYYY-MM-DD
                if (!Digits(s, 0, out int high) || !Digits(s, 2, out int low))
                    return false;
                _year = high * 100 + low;
                if (s[4] != '-' || !Digits(s, 5, out _month) || s[7] != '-' || !Digits(s, 8, out _day))
                    return false;
                if (s.Length == 10)
                    return true;
                // Thh:mm
                if (s.Length < 16 || s[10] != 'T' || s[13] != ':' || !Digits(s, 11, out _hour) || !Digits(s, 14, out _minute))
                    return false;
                if (s.Length == 16)
                    return true;
                int at = 17;
                byte c = s[16];
                if (c != ':')
                    return Offset(s, c, at);
                // :ss
                if (s.Length < 19 || !Digits(s, 17, out _second))
                    return false;
                if (s.Length == 19)
                    return true;
                c = s[19];
                at = 20;
                if (c != '.')
                    return Offset(s, c, at);
                // .s: up to 16 digits, the first 7 kept.
                if (s.Length < 21)
                    return false;
                int kept = 0, end = Math.Min(at + 16, s.Length);
                while (at < end && (uint)(s[at] - '0') <= 9)
                {
                    if (kept < 7)
                    {
                        _fraction = _fraction * 10 + (s[at] - '0');
                        kept++;
                    }
                    at++;
                }
                if (_fraction != 0)
                    for (; kept < 7; kept++)
                        _fraction *= 10;
                if (at == s.Length)
                    return true;
                c = s[at++];
                return Offset(s, c, at);
            }

            // Z, or (+|-)hh, or (+|-)hh:mm, ending the text.
            private bool Offset(ReadOnlySpan<byte> s, byte c, int at)
            {
                if (c == 'Z')
                {
                    OffsetToken = c;
                    return at == s.Length;
                }
                if (c != '+' && c != '-')
                    return false;
                OffsetToken = c;
                ReadOnlySpan<byte> o = s.Slice(at);
                if (o.Length < 2 || !Digits(o, 0, out _offsetHours))
                    return false;
                if (o.Length == 2)
                    return true;
                return o.Length == 5 && o[2] == ':' && Digits(o, 3, out _offsetMinutes);
            }

            private static bool Digits(ReadOnlySpan<byte> s, int at, out int value)
            {
                uint high = (uint)(s[at] - '0'), low = (uint)(s[at + 1] - '0');
                value = (int)(high * 10 + low);
                return high <= 9 && low <= 9;
            }

            public readonly bool TryCreateDateTime(DateTimeKind kind, out DateTime value)
            {
                value = default;
                if (_year == 0 || (uint)(_month - 1) >= 12)
                    return false;
                if ((uint)(_day - 1) >= 28 && (uint)(_day - 1) >= DateTime.DaysInMonth(_year, _month))
                    return false;
                // 24:00:00 is the end of the day: the next one's 00:00:00.
                int hour = _hour;
                bool endOfDay = false;
                if (hour == 24)
                {
                    if (_minute != 0 || _second != 0 || _fraction != 0)
                        return false;
                    hour = 0;
                    endOfDay = true;
                }
                if ((uint)hour > 23 || (uint)_minute > 59 || (uint)_second > 59)
                    return false;
                long ticks = new DateTime(_year, _month, _day).Ticks
                    + (hour * 3600L + _minute * 60 + _second) * TimeSpan.TicksPerSecond + _fraction;
                if (endOfDay)
                {
                    ticks += TimeSpan.TicksPerDay;
                    if ((ulong)ticks > (ulong)DateTime.MaxValue.Ticks)
                        return false;
                }
                value = new DateTime(ticks, kind);
                return true;
            }

            public readonly bool TryCreateDateTimeOffset(out DateTimeOffset value)
            {
                value = default;
                if (!TryCreateDateTime(DateTimeKind.Unspecified, out DateTime dateTime))
                    return false;
                if ((uint)_offsetHours > 14 || (uint)_offsetMinutes > 59 || (_offsetHours == 14 && _offsetMinutes != 0))
                    return false;
                long offset = (_offsetHours * 3600L + _offsetMinutes * 60) * TimeSpan.TicksPerSecond;
                return TryCreate(dateTime.Ticks, OffsetToken == '-' ? -offset : offset, out value);
            }

            // A DateTimeOffset, if its UTC time is within DateTime's range
            // (where .NET's constructor would throw).
            public static bool TryCreate(long ticks, long offsetTicks, out DateTimeOffset value)
            {
                long utc = ticks - offsetTicks;
                if (utc < 0 || utc > DateTime.MaxValue.Ticks)
                {
                    value = default;
                    return false;
                }
                value = new DateTimeOffset(ticks, new TimeSpan(offsetTicks));
                return true;
            }
        }

        private static int HexDigit(byte b)
        {
            if ((uint)(b - '0') <= 9)
                return b - '0';
            uint letter = (uint)((b | 0x20) - 'a');
            return letter <= 5 ? (int)letter + 10 : -1;
        }

        /// <summary>The number as an int; FormatException if it has a fraction or exponent, or doesn't fit.</summary>
        public readonly int GetInt32() { if (!TryGetInt32(out int v)) throw NotFormat("Int32"); return v; }
        /// <summary>The number as a long; FormatException if it has a fraction or exponent, or doesn't fit.</summary>
        public readonly long GetInt64() { if (!TryGetInt64(out long v)) throw NotFormat("Int64"); return v; }
        /// <summary>The number as a uint; FormatException if it has a fraction or exponent, or doesn't fit.</summary>
        public readonly uint GetUInt32() { if (!TryGetUInt32(out uint v)) throw NotFormat("UInt32"); return v; }
        /// <summary>The number as a ulong; FormatException if it has a fraction or exponent, or doesn't fit.</summary>
        public readonly ulong GetUInt64() { if (!TryGetUInt64(out ulong v)) throw NotFormat("UInt64"); return v; }
        /// <summary>The number as a short; FormatException if it has a fraction or exponent, or doesn't fit.</summary>
        public readonly short GetInt16() { if (!TryGetInt16(out short v)) throw NotFormat("Int16"); return v; }
        /// <summary>The number as a ushort; FormatException if it has a fraction or exponent, or doesn't fit.</summary>
        public readonly ushort GetUInt16() { if (!TryGetUInt16(out ushort v)) throw NotFormat("UInt16"); return v; }
        /// <summary>The number as a byte; FormatException if it has a fraction or exponent, or doesn't fit.</summary>
        public readonly byte GetByte() { if (!TryGetByte(out byte v)) throw NotFormat("Byte"); return v; }
        /// <summary>The number as an sbyte; FormatException if it has a fraction or exponent, or doesn't fit.</summary>
        public readonly sbyte GetSByte() { if (!TryGetSByte(out sbyte v)) throw NotFormat("SByte"); return v; }
        /// <summary>The number as a double (too large: infinity).</summary>
        public readonly double GetDouble() { if (!TryGetDouble(out double v)) throw NotFormat("Double"); return v; }
        /// <summary>The number as a float (too large: infinity).</summary>
        public readonly float GetSingle() { if (!TryGetSingle(out float v)) throw NotFormat("Single"); return v; }
        /// <summary>The number as a decimal; FormatException if it doesn't fit.</summary>
        public readonly decimal GetDecimal() { if (!TryGetDecimal(out decimal v)) throw NotFormat("Decimal"); return v; }

        private static FormatException NotFormat(string type) =>
            new FormatException("Either the JSON value is not in a supported format, or is out of bounds for the " + type + " type.");

        /// <summary>The number as an int, if it is a whole number that fits.</summary>
        public readonly bool TryGetInt32(out int value) { Span<char> s = NumberChars(stackalloc char[_valueLength <= 64 ? _valueLength : 0]); return int.TryParse(s, NumberStyles.AllowLeadingSign, NumberFormatInfo.InvariantInfo, out value); }
        /// <summary>The number as a long, if it is a whole number that fits.</summary>
        public readonly bool TryGetInt64(out long value) { Span<char> s = NumberChars(stackalloc char[_valueLength <= 64 ? _valueLength : 0]); return long.TryParse(s, NumberStyles.AllowLeadingSign, NumberFormatInfo.InvariantInfo, out value); }
        /// <summary>The number as a uint, if it is a whole number that fits.</summary>
        public readonly bool TryGetUInt32(out uint value) { Span<char> s = NumberChars(stackalloc char[_valueLength <= 64 ? _valueLength : 0]); value = 0; return s[0] != '-' && uint.TryParse(s, NumberStyles.AllowLeadingSign, NumberFormatInfo.InvariantInfo, out value); }
        /// <summary>The number as a ulong, if it is a whole number that fits.</summary>
        public readonly bool TryGetUInt64(out ulong value) { Span<char> s = NumberChars(stackalloc char[_valueLength <= 64 ? _valueLength : 0]); value = 0; return s[0] != '-' && ulong.TryParse(s, NumberStyles.AllowLeadingSign, NumberFormatInfo.InvariantInfo, out value); }
        /// <summary>The number as a short, if it is a whole number that fits.</summary>
        public readonly bool TryGetInt16(out short value) { Span<char> s = NumberChars(stackalloc char[_valueLength <= 64 ? _valueLength : 0]); return short.TryParse(s, NumberStyles.AllowLeadingSign, NumberFormatInfo.InvariantInfo, out value); }
        /// <summary>The number as a ushort, if it is a whole number that fits.</summary>
        public readonly bool TryGetUInt16(out ushort value) { Span<char> s = NumberChars(stackalloc char[_valueLength <= 64 ? _valueLength : 0]); value = 0; return s[0] != '-' && ushort.TryParse(s, NumberStyles.AllowLeadingSign, NumberFormatInfo.InvariantInfo, out value); }
        /// <summary>The number as a byte, if it is a whole number that fits.</summary>
        public readonly bool TryGetByte(out byte value) { Span<char> s = NumberChars(stackalloc char[_valueLength <= 64 ? _valueLength : 0]); value = 0; return s[0] != '-' && byte.TryParse(s, NumberStyles.AllowLeadingSign, NumberFormatInfo.InvariantInfo, out value); }
        /// <summary>The number as an sbyte, if it is a whole number that fits.</summary>
        public readonly bool TryGetSByte(out sbyte value) { Span<char> s = NumberChars(stackalloc char[_valueLength <= 64 ? _valueLength : 0]); return sbyte.TryParse(s, NumberStyles.AllowLeadingSign, NumberFormatInfo.InvariantInfo, out value); }
        /// <summary>The number as a double (too large: infinity).</summary>
        public readonly bool TryGetDouble(out double value) { Span<char> s = NumberChars(stackalloc char[_valueLength <= 64 ? _valueLength : 0]); return double.TryParse(s, NumberStyles.Float, NumberFormatInfo.InvariantInfo, out value); }
        /// <summary>The number as a float (too large: infinity).</summary>
        public readonly bool TryGetSingle(out float value) { Span<char> s = NumberChars(stackalloc char[_valueLength <= 64 ? _valueLength : 0]); return float.TryParse(s, NumberStyles.Float, NumberFormatInfo.InvariantInfo, out value); }
        /// <summary>The number as a decimal, if it fits.</summary>
        public readonly bool TryGetDecimal(out decimal value) { Span<char> s = NumberChars(stackalloc char[_valueLength <= 64 ? _valueLength : 0]); return decimal.TryParse(s, NumberStyles.Float, NumberFormatInfo.InvariantInfo, out value); }

        // The number's text as chars, in the stack space given when it fits (64
        // chars), else in a new array. Throws unless the token is a number.
        private readonly Span<char> NumberChars(Span<char> space)
        {
            if (_tokenType != JsonTokenType.Number)
                throw new InvalidOperationException("Cannot get the value of a token type '" + JsonHelpers.TokenName(_tokenType) + "' as a number.");
            ReadOnlySpan<byte> value = ValueSpan;
            Span<char> chars = space.Length >= value.Length ? space : new char[value.Length];
            for (int i = 0; i < value.Length; i++)
                chars[i] = (char)value[i];
            return chars.Slice(0, value.Length);
        }

        // ---- unescaping ----

        // value (a string's text, escapes and all) as UTF-16 into chars (as
        // long as value at least): how many chars. Throws on invalid UTF-8 or
        // a lone escaped surrogate, as .NET's GetString does.
        private static int Unescape(ReadOnlySpan<byte> value, Span<char> chars)
        {
            CheckEscapedSurrogates(value);
            if (!TryUnescape(value, chars, out int count, out string? error))
                throw new InvalidOperationException(error);
            return count;
        }

        // Throws, as .NET does before it looks at the UTF-8, if an escaped
        // surrogate (\\uD800) has no partner.
        private static void CheckEscapedSurrogates(ReadOnlySpan<byte> value)
        {
            for (int i = 0; i < value.Length; i++)
            {
                if (value[i] != (byte)'\\')
                    continue;
                if (value[i + 1] != (byte)'u')
                {
                    i++;
                    continue;
                }
                int unit = Hex4(value, i + 2);
                i += 5;
                if (unit >= 0xD800 && unit <= 0xDBFF)
                {
                    if (i + 7 > value.Length || value[i + 1] != (byte)'\\' || value[i + 2] != (byte)'u')
                        throw new InvalidOperationException("Cannot read incomplete UTF-16 JSON text as string with missing low surrogate.");
                    int low = Hex4(value, i + 3);
                    if (low < 0xDC00 || low > 0xDFFF)
                        throw new InvalidOperationException("Cannot read invalid UTF-16 JSON text as string. Invalid surrogate value: '0x" + HexString(low) + "'.");
                    i += 6;
                }
                else if (unit >= 0xDC00 && unit <= 0xDFFF)
                {
                    throw new InvalidOperationException("Cannot read invalid UTF-16 JSON text as string. Invalid surrogate value: '0x" + HexString(unit) + "'.");
                }
            }
        }

        private static bool TryUnescape(ReadOnlySpan<byte> value, Span<char> chars, out int count) =>
            TryUnescape(value, chars, out count, out _);

        private static bool TryUnescape(ReadOnlySpan<byte> value, Span<char> chars, out int count, out string? error)
        {
            int n = 0;
            error = null;
            for (int i = 0; i < value.Length;)
            {
                byte b = value[i];
                if (b == '\\')
                {
                    byte e = value[i + 1];
                    if (e != 'u')
                    {
                        chars[n++] = e switch
                        {
                            (byte)'b' => '\b',
                            (byte)'f' => '\f',
                            (byte)'n' => '\n',
                            (byte)'r' => '\r',
                            (byte)'t' => '\t',
                            _ => (char)e,
                        };
                        i += 2;
                        continue;
                    }
                    int unit = Hex4(value, i + 2);
                    i += 6;
                    if (unit >= 0xD800 && unit <= 0xDBFF)
                    {
                        if (i + 6 > value.Length || value[i] != '\\' || value[i + 1] != 'u')
                        {
                            count = n;
                            error = "Cannot read incomplete UTF-16 JSON text as string with missing low surrogate.";
                            return false;
                        }
                        int low = Hex4(value, i + 2);
                        if (low < 0xDC00 || low > 0xDFFF)
                        {
                            count = n;
                            error = "Cannot read invalid UTF-16 JSON text as string. Invalid surrogate value: '0x" + HexString(low) + "'.";
                            return false;
                        }
                        chars[n++] = (char)unit;
                        chars[n++] = (char)low;
                        i += 6;
                        continue;
                    }
                    if (unit >= 0xDC00 && unit <= 0xDFFF)
                    {
                        count = n;
                        error = "Cannot read invalid UTF-16 JSON text as string. Invalid surrogate value: '0x" + HexString(unit) + "'.";
                        return false;
                    }
                    chars[n++] = (char)unit;
                    continue;
                }
                int cp = JsonHelpers.DecodeUtf8(value, i, out int length);
                if (cp < 0)
                {
                    count = n;
                    error = "Cannot transcode invalid UTF-8 JSON text to UTF-16 string.";
                    return false;
                }
                if (cp >= 0x10000)
                {
                    cp -= 0x10000;
                    chars[n++] = (char)(0xD800 + (cp >> 10));
                    chars[n++] = (char)(0xDC00 + (cp & 0x3FF));
                }
                else
                {
                    chars[n++] = (char)cp;
                }
                i += length;
            }
            count = n;
            return true;
        }

        // value as UTF-8 with its escapes undone, into bytes (as long as value
        // at least): how many bytes. A lone escaped surrogate throws, as in
        // GetString.
        private static int UnescapeUtf8(ReadOnlySpan<byte> value, Span<byte> bytes)
        {
            CheckEscapedSurrogates(value);
            if (!TryUnescapeUtf8(value, bytes, out int count, out string? error))
                throw new InvalidOperationException(error);
            return count;
        }

        private static bool TryUnescapeUtf8(ReadOnlySpan<byte> value, Span<byte> bytes, out int count, out string? error, bool checkUtf8 = true)
        {
            int n = 0;
            count = 0;
            error = null;
            for (int i = 0; i < value.Length;)
            {
                byte b = value[i];
                if (b != '\\')
                {
                    int length = 1;
                    if (checkUtf8 && JsonHelpers.DecodeUtf8(value, i, out length) < 0)
                    {
                        error = "Cannot transcode invalid UTF-8 JSON text to UTF-16 string.";
                        return false;
                    }
                    value.Slice(i, length).CopyTo(bytes.Slice(n));
                    n += length;
                    i += length;
                    continue;
                }
                byte e = value[i + 1];
                if (e != 'u')
                {
                    bytes[n++] = e switch
                    {
                        (byte)'b' => (byte)'\b',
                        (byte)'f' => (byte)'\f',
                        (byte)'n' => (byte)'\n',
                        (byte)'r' => (byte)'\r',
                        (byte)'t' => (byte)'\t',
                        _ => e,
                    };
                    i += 2;
                    continue;
                }
                int cp = Hex4(value, i + 2);
                i += 6;
                if (cp >= 0xD800 && cp <= 0xDBFF)
                {
                    if (i + 6 > value.Length || value[i] != '\\' || value[i + 1] != 'u')
                    {
                        error = "Cannot read incomplete UTF-16 JSON text as string with missing low surrogate.";
                        return false;
                    }
                    int low = Hex4(value, i + 2);
                    if (low < 0xDC00 || low > 0xDFFF)
                    {
                        error = "Cannot read invalid UTF-16 JSON text as string. Invalid surrogate value: '0x" + HexString(low) + "'.";
                        return false;
                    }
                    cp = 0x10000 + ((cp - 0xD800) << 10) + (low - 0xDC00);
                    i += 6;
                }
                else if (cp >= 0xDC00 && cp <= 0xDFFF)
                {
                    error = "Cannot read invalid UTF-16 JSON text as string. Invalid surrogate value: '0x" + HexString(cp) + "'.";
                    return false;
                }
                if (cp < 0x80) { bytes[n++] = (byte)cp; }
                else if (cp < 0x800) { bytes[n++] = (byte)(0xC0 | (cp >> 6)); bytes[n++] = (byte)(0x80 | (cp & 0x3F)); }
                else if (cp < 0x10000) { bytes[n++] = (byte)(0xE0 | (cp >> 12)); bytes[n++] = (byte)(0x80 | ((cp >> 6) & 0x3F)); bytes[n++] = (byte)(0x80 | (cp & 0x3F)); }
                else { bytes[n++] = (byte)(0xF0 | (cp >> 18)); bytes[n++] = (byte)(0x80 | ((cp >> 12) & 0x3F)); bytes[n++] = (byte)(0x80 | ((cp >> 6) & 0x3F)); bytes[n++] = (byte)(0x80 | (cp & 0x3F)); }
            }
            count = n;
            return true;
        }

        private static int Hex4(ReadOnlySpan<byte> value, int at) =>
            (JsonHelpers.HexValue(value[at]) << 12) | (JsonHelpers.HexValue(value[at + 1]) << 8) | (JsonHelpers.HexValue(value[at + 2]) << 4) | JsonHelpers.HexValue(value[at + 3]);

        // As .NET's messages show it: hexadecimal without leading zeros (0x1E4).
        private static string HexString(int unit) => unit.ToString("X");
    }
}
