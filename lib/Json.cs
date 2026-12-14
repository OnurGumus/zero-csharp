// JSON: .NET's System.Text.Json reader and writer, so code written against
// them compiles here and on .NET alike.
//
//   var output = new ArrayBufferWriter<byte>();
//   using (var json = new Utf8JsonWriter(output))
//   {
//       json.WriteStartObject();
//       json.WriteString("name", "Ada");
//       json.WriteNumber("born", 1815);
//       json.WriteEndObject();
//   }
//   // output.WrittenSpan: {"name":"Ada","born":1815}
//
//   var reader = new Utf8JsonReader(output.WrittenSpan);
//   while (reader.Read())
//       if (reader.TokenType == JsonTokenType.PropertyName && reader.ValueTextEquals("born"))
//       {
//           reader.Read();
//           int born = reader.GetInt32();
//       }
//
// This file has what the reader and the writer share (token types, options,
// JsonException, the encoders); lib/JsonWriter.cs and lib/JsonReader.cs have
// the two. The output, the tokens, the positions and the messages of the
// exceptions are .NET 11's: scripts/json-check compares them with .NET's over
// millions of random documents and random writer calls. That includes
// .NET's leniency with comments (CommentHandling.Allow): after a comment it
// doesn't ask for the comma between two items, so [1/*c*/2] reads as two
// numbers here too, and a document reads the same on both.
//
// What differs from .NET:
// - A throw ends the program (as everywhere in zero mode) unless a Catch.Run
//   is waiting for it (Catch.cs). Reading text that isn't JSON throws
//   JsonException, as on .NET (where it is an internal subclass of it,
//   JsonReaderException, with the same message).
// - The reader takes the whole document as one span: no ReadOnlySequence, no
//   reading in pieces (isFinalBlock, JsonReaderState).
// - The writer writes to a Stream or an IBufferWriter<byte>; there is no
//   FlushAsync or DisposeAsync, and no JsonEncodedText. Guids are read and
//   written as .NET does (the "D" format only), and so are DateTime and
//   DateTimeOffset (ISO 8601, trimmed "O" when written).
// - JavaScriptEncoder has .NET's two ready-made encoders, Default and
//   UnsafeRelaxedJsonEscaping, but no way to make another.
// - A comment (WriteCommentValue) with a lone surrogate names that surrogate
//   in its ArgumentException. .NET looks it up by its UTF-8 offset, so after
//   non-ASCII text it names another character, or throws
//   IndexOutOfRangeException instead.
// - JsonDocument is in lib/JsonDocument.cs, JsonNode in lib/JsonNode.cs,
//   JsonSerializer in lib/JsonSerializer.cs.

#nullable enable annotations
using System;
using System.Globalization;

namespace System.Text.Json
{
    /// <summary>What a token of JSON text is.</summary>
    public enum JsonTokenType : byte
    {
        None,
        StartObject,
        EndObject,
        StartArray,
        EndArray,
        PropertyName,
        Comment,
        String,
        Number,
        True,
        False,
        Null,
    }

    /// <summary>What a reader does with comments (/* */ and //), which JSON doesn't allow.</summary>
    public enum JsonCommentHandling : byte
    {
        /// <summary>A comment is an error.</summary>
        Disallow = 0,
        /// <summary>Comments are skipped, as whitespace is.</summary>
        Skip = 1,
        /// <summary>Each comment is a token (JsonTokenType.Comment).</summary>
        Allow = 2,
    }

    /// <summary>What a Utf8JsonReader accepts beyond strict JSON.</summary>
    public struct JsonReaderOptions
    {
        internal const int DefaultMaxDepth = 64;

        private int _maxDepth;
        private JsonCommentHandling _commentHandling;

        /// <summary>What to do with comments; Disallow by default.</summary>
        public JsonCommentHandling CommentHandling
        {
            readonly get => _commentHandling;
            set
            {
                if ((byte)value > (byte)JsonCommentHandling.Allow)
                    throw new ArgumentOutOfRangeException(nameof(value), "The JsonCommentHandling enum must be set to one of the supported values.");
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

        /// <summary>Whether a comma may follow the last item of an object or array.</summary>
        public bool AllowTrailingCommas { get; set; }

        /// <summary>Whether the text may hold more than one value, separated by whitespace.</summary>
        public bool AllowMultipleValues { get; set; }
    }

    /// <summary>How a Utf8JsonWriter writes: indented or not, how strings are escaped, and whether it checks that the result is JSON.</summary>
    public struct JsonWriterOptions
    {
        internal const int DefaultMaxDepth = 1000;

        private int _maxDepth;
        private int _optionsMask; // 1 indented, 2 skip validation
        private char _indentCharacter; // '\0' means ' '
        private int _indentSize;       // 0 means 2; -1 means 0
        private string _newLine;

        /// <summary>How strings are escaped; null (the default) means JavaScriptEncoder.Default.</summary>
        public System.Text.Encodings.Web.JavaScriptEncoder? Encoder { readonly get; set; }

        /// <summary>Whether to put each item on a line of its own, indented by its depth.</summary>
        public bool Indented
        {
            readonly get => (_optionsMask & 1) != 0;
            set => _optionsMask = value ? _optionsMask | 1 : _optionsMask & ~1;
        }

        /// <summary>What indents: ' ' (the default) or '\t'.</summary>
        public char IndentCharacter
        {
            readonly get => _indentCharacter == '\0' ? ' ' : _indentCharacter;
            set
            {
                if (value != ' ' && value != '\t')
                    throw new ArgumentOutOfRangeException(nameof(value), "Supported indentation characters are space and horizontal tab.");
                _indentCharacter = value;
            }
        }

        /// <summary>How many IndentCharacters make one level; 2 by default, at most 127.</summary>
        public int IndentSize
        {
            readonly get => _indentSize == 0 ? 2 : _indentSize == -1 ? 0 : _indentSize;
            set
            {
                if ((uint)value > 127)
                    throw new ArgumentOutOfRangeException(nameof(value), "Indentation size must be between 0 and 127.");
                _indentSize = value == 0 ? -1 : value;
            }
        }

        /// <summary>How deep objects and arrays may nest; 0 (the default) means 1000.</summary>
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

        /// <summary>The line break of indented output: "\n" or "\r\n"; Environment.NewLine by default.</summary>
        public string NewLine
        {
            readonly get => _newLine ?? Environment.NewLine;
            set
            {
                if (value == null)
                    throw new ArgumentNullException(nameof(value));
                if (value != "\n" && value != "\r\n")
                    throw new ArgumentOutOfRangeException(nameof(value), "New line can be only \"\\n\" or \"\\r\\n\".");
                _newLine = value;
            }
        }

        /// <summary>Whether to skip checking that what is written is JSON (a value where a property name belongs, an unmatched end...).</summary>
        public bool SkipValidation
        {
            readonly get => (_optionsMask & 2) != 0;
            set => _optionsMask = value ? _optionsMask | 2 : _optionsMask & ~2;
        }
    }

    /// <summary>Text that isn't JSON, or JSON that doesn't fit what was asked of it.</summary>
    // Where JsonSerializer is in what it reads (JsonReadState): a reader that
    // has one puts the JSONPath in its exceptions, as .NET's serializer does.
    internal interface IJsonPath
    {
        string Path();
    }

    public class JsonException : Exception
    {
        /// <summary>A JsonException with .NET's default message.</summary>
        public JsonException() : base("The JSON value could not be converted.") { }

        /// <summary>A JsonException with <paramref name="message"/>.</summary>
        public JsonException(string message) : base(message ?? "The JSON value could not be converted.") { }

        /// <summary>A JsonException with <paramref name="message"/> and where in the text it happened.</summary>
        public JsonException(string message, string? path, long? lineNumber, long? bytePositionInLine)
            : base(message ?? "The JSON value could not be converted.")
        {
            Path = path;
            LineNumber = lineNumber;
            BytePositionInLine = bytePositionInLine;
        }

        /// <summary>The line (from 0) the error was found on.</summary>
        public long? LineNumber { get; }

        /// <summary>How many bytes into its line (from 0) the error was found.</summary>
        public long? BytePositionInLine { get; }

        /// <summary>Where in the document the error was found ($.a.b[2]), when known.</summary>
        public string? Path { get; }
    }
}

namespace System.Text.Encodings.Web
{
    /// <summary>How a Utf8JsonWriter escapes strings. Default escapes all but printable ASCII, and the characters HTML gives meaning to; UnsafeRelaxedJsonEscaping only what JSON requires, and characters that are invisible or not yet assigned.</summary>
    public abstract class JavaScriptEncoder
    {
        private protected JavaScriptEncoder() { }

        internal abstract bool Relaxed { get; }

        /// <summary>Escapes every character outside printable ASCII, and " &amp; ' + &lt; &gt; \ ` as well.</summary>
        public static JavaScriptEncoder Default => DefaultEncoder.Instance;

        /// <summary>Escapes only what JSON itself requires, and characters that are invisible (controls, spaces other than ' ', line separators), private-use or not assigned. Not safe to put into HTML as is.</summary>
        public static JavaScriptEncoder UnsafeRelaxedJsonEscaping => RelaxedEncoder.Instance;

        private sealed class DefaultEncoder : JavaScriptEncoder
        {
            internal static readonly DefaultEncoder Instance = new DefaultEncoder();
            internal override bool Relaxed => false;
        }

        private sealed class RelaxedEncoder : JavaScriptEncoder
        {
            internal static readonly RelaxedEncoder Instance = new RelaxedEncoder();
            internal override bool Relaxed => true;
        }

        // Whether this encoder writes BMP character c (not a surrogate) as \uXXXX
        // (or a short escape). Supplementary characters are always escaped,
        // by both encoders, as a surrogate pair.
        internal bool MustEscape(char c)
        {
            if (!Relaxed)
                return c < 0x20 || c > 0x7E || c == '"' || c == '&' || c == '\'' || c == '+' || c == '<' || c == '>' || c == '\\' || c == '`';
            if (c < 0x20 || c == '"' || c == '\\')
                return true;
            if (c < 0x7F)
                return false;
            if (c == 0xFEFF)
                return true;
            switch (CharUnicodeInfo.GetUnicodeCategory(c))
            {
                case UnicodeCategory.Control:
                case UnicodeCategory.OtherNotAssigned:
                case UnicodeCategory.PrivateUse:
                case UnicodeCategory.Surrogate:
                case UnicodeCategory.LineSeparator:
                case UnicodeCategory.ParagraphSeparator:
                case UnicodeCategory.SpaceSeparator:
                    return true;
                default:
                    return false;
            }
        }
    }
}

namespace System.Text.Json
{
    // What the reader and the writer share: the throws, with .NET's messages,
    // and UTF-8 helpers.
    internal static class JsonHelpers
    {
        internal static string TokenName(JsonTokenType type) => type switch
        {
            JsonTokenType.None => "None",
            JsonTokenType.StartObject => "StartObject",
            JsonTokenType.EndObject => "EndObject",
            JsonTokenType.StartArray => "StartArray",
            JsonTokenType.EndArray => "EndArray",
            JsonTokenType.PropertyName => "PropertyName",
            JsonTokenType.Comment => "Comment",
            JsonTokenType.String => "String",
            JsonTokenType.Number => "Number",
            JsonTokenType.True => "True",
            JsonTokenType.False => "False",
            _ => "Null",
        };

        internal static char HexDigit(int value) => (char)(value < 10 ? '0' + value : 'A' + value - 10);

        internal static int HexValue(byte b)
        {
            if (b >= '0' && b <= '9') return b - '0';
            if (b >= 'a' && b <= 'f') return b - 'a' + 10;
            if (b >= 'A' && b <= 'F') return b - 'A' + 10;
            return -1;
        }

        // Decodes one UTF-8 sequence at text[index]: the code point, or -1 when
        // the bytes there aren't valid UTF-8 (then length is 1).
        internal static int DecodeUtf8(ReadOnlySpan<byte> text, int index, out int length)
        {
            int b0 = text[index];
            length = 1;
            if (b0 < 0x80)
                return b0;
            int need, cp, min;
            if (b0 >= 0xC2 && b0 <= 0xDF) { need = 1; cp = b0 & 0x1F; min = 0x80; }
            else if (b0 >= 0xE0 && b0 <= 0xEF) { need = 2; cp = b0 & 0x0F; min = 0x800; }
            else if (b0 >= 0xF0 && b0 <= 0xF4) { need = 3; cp = b0 & 0x07; min = 0x10000; }
            else return -1;
            if (index + need >= text.Length)
                return -1;
            for (int i = 1; i <= need; i++)
            {
                int b = text[index + i];
                if ((b & 0xC0) != 0x80)
                    return -1;
                cp = (cp << 6) | (b & 0x3F);
            }
            if (cp < min || cp > 0x10FFFF || (cp >= 0xD800 && cp <= 0xDFFF))
                return -1;
            length = need + 1;
            return cp;
        }
    }
}
