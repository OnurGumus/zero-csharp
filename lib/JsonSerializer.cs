// JsonSerializer: objects to JSON and back, with the code for each type
// written at build time, as .NET's System.Text.Json source generator does.
//
//   [JsonSerializable(typeof(Person))]
//   partial class AppJson : JsonSerializerContext { }
//
//   string json = JsonSerializer.Serialize(person, AppJson.Default.Person);
//   Person back = JsonSerializer.Deserialize(json, AppJson.Default.Person);
//
// The generator (sdk/ZeroCSharp.Json, which the SDK and build.sh run) fills
// in the partial class: a JsonTypeInfo<T> for each type named in a
// [JsonSerializable], and for each type those reach (a property's type, an
// element's type), with the code that writes a T with a Utf8JsonWriter and
// reads one with a Utf8JsonReader. There is no reflection: a type that no
// context names isn't serialized, and costs nothing.
//
// The JSON that comes out, what is read back, and the exceptions are .NET
// 11's: samples/JsonSerialization and JsonSerializationErrors run on .NET
// with .NET's own generator to check. The same source builds there.
//
// What differs from .NET:
// - Only source generation: no overloads that take a Type or options in
//   place of a JsonTypeInfo<T>, no JsonSerializer.Serialize(value) that finds
//   the type by reflection.
// - No custom converters ([JsonConverter], JsonConverter<T>), no
//   polymorphism ([JsonDerivedType]), no reference handling, no
//   JsonNumberHandling (numbers in strings), no DateTime, Guid or Uri
//   members yet: the generator says which member it can't do (ZERO019).
// - Collections: arrays, List<T> and Dictionary<string, TValue>.
// - JsonSerializerOptions can't be locked: changing one after it was used
//   is allowed here, an InvalidOperationException on .NET.

#nullable enable annotations
using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace System.Text.Json
{
    /// <summary>The settings of a JsonSerializerOptions that come in a set.</summary>
    public enum JsonSerializerDefaults
    {
        /// <summary>The defaults of a new JsonSerializerOptions.</summary>
        General = 0,
        /// <summary>camelCase names, read without regard to case.</summary>
        Web = 1,
    }

    /// <summary>How JsonSerializer writes and reads: names, indentation, what it leaves out, what it accepts.</summary>
    public sealed class JsonSerializerOptions
    {
        private int _maxDepth;
        private char _indentCharacter = ' ';
        private int _indentSize = 2;
        private string? _newLine;
        private JsonIgnoreCondition _defaultIgnoreCondition;
        private JsonCommentHandling _readCommentHandling;

        /// <summary>Options with .NET's defaults.</summary>
        public JsonSerializerOptions() { }

        /// <summary>Options with the defaults of <paramref name="defaults"/>.</summary>
        public JsonSerializerOptions(JsonSerializerDefaults defaults)
        {
            if (defaults == JsonSerializerDefaults.Web)
            {
                PropertyNameCaseInsensitive = true;
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
            }
            else if (defaults != JsonSerializerDefaults.General)
            {
                throw new ArgumentOutOfRangeException(nameof(defaults));
            }
        }

        /// <summary>A copy of <paramref name="options"/>.</summary>
        public JsonSerializerOptions(JsonSerializerOptions options)
        {
            if (options == null)
                throw new ArgumentNullException(nameof(options));
            _maxDepth = options._maxDepth;
            _indentCharacter = options._indentCharacter;
            _indentSize = options._indentSize;
            _newLine = options._newLine;
            _defaultIgnoreCondition = options._defaultIgnoreCondition;
            _readCommentHandling = options._readCommentHandling;
            AllowTrailingCommas = options.AllowTrailingCommas;
            DictionaryKeyPolicy = options.DictionaryKeyPolicy;
            Encoder = options.Encoder;
            IgnoreReadOnlyFields = options.IgnoreReadOnlyFields;
            IgnoreReadOnlyProperties = options.IgnoreReadOnlyProperties;
            IncludeFields = options.IncludeFields;
            PropertyNameCaseInsensitive = options.PropertyNameCaseInsensitive;
            PropertyNamingPolicy = options.PropertyNamingPolicy;
            WriteIndented = options.WriteIndented;
        }

        /// <summary>Options with .NET's defaults, shared; not to be changed.</summary>
        public static JsonSerializerOptions Default => Shared.General;

        /// <summary>The options of JsonSerializerDefaults.Web, shared; not to be changed.</summary>
        public static JsonSerializerOptions Web => Shared.Web;

        // Made the first time a program asks for them (ILC can't make objects
        // with reference fields while compiling): a program that never does
        // doesn't run this.
        private static class Shared
        {
            internal static readonly JsonSerializerOptions General = new JsonSerializerOptions();
            internal static readonly JsonSerializerOptions Web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        }

        /// <summary>Whether a comma may follow the last item of an object or array.</summary>
        public bool AllowTrailingCommas { get; set; }

        /// <summary>What the names of properties are turned into; null (the default) keeps them.</summary>
        public JsonNamingPolicy? PropertyNamingPolicy { get; set; }

        /// <summary>What the keys of dictionaries are turned into when written; null (the default) keeps them.</summary>
        public JsonNamingPolicy? DictionaryKeyPolicy { get; set; }

        /// <summary>Whether properties are matched by name without regard to case when read.</summary>
        public bool PropertyNameCaseInsensitive { get; set; }

        /// <summary>Whether output is indented, each item on a line of its own.</summary>
        public bool WriteIndented { get; set; }

        /// <summary>How strings are escaped; null (the default) means JavaScriptEncoder.Default.</summary>
        public System.Text.Encodings.Web.JavaScriptEncoder? Encoder { get; set; }

        /// <summary>Whether public fields are written and read, as properties are.</summary>
        public bool IncludeFields { get; set; }

        /// <summary>Whether properties without a setter are left out when writing.</summary>
        public bool IgnoreReadOnlyProperties { get; set; }

        /// <summary>Whether readonly fields are left out when writing.</summary>
        public bool IgnoreReadOnlyFields { get; set; }

        /// <summary>Which members are left out when written, unless their own [JsonIgnore] says otherwise.</summary>
        public JsonIgnoreCondition DefaultIgnoreCondition
        {
            get => _defaultIgnoreCondition;
            set
            {
                if (value == JsonIgnoreCondition.Always)
                    throw new ArgumentException("The value cannot be 'JsonIgnoreCondition.Always'.");
                if ((uint)value > (uint)JsonIgnoreCondition.WhenReading)
                    throw new ArgumentOutOfRangeException(nameof(value));
                _defaultIgnoreCondition = value;
            }
        }

        /// <summary>What reading does with comments: Disallow (the default) or Skip.</summary>
        public JsonCommentHandling ReadCommentHandling
        {
            get => _readCommentHandling;
            set
            {
                if (value == JsonCommentHandling.Allow)
                    throw new ArgumentOutOfRangeException(nameof(value), "Comments cannot be stored when deserializing objects, only the Skip and Disallow comment handling modes are supported.");
                if ((byte)value > (byte)JsonCommentHandling.Allow)
                    throw new ArgumentOutOfRangeException(nameof(value));
                _readCommentHandling = value;
            }
        }

        /// <summary>How deep objects and arrays may nest; 0 (the default) means 64.</summary>
        public int MaxDepth
        {
            get => _maxDepth;
            set
            {
                if (value < 0)
                    throw new ArgumentOutOfRangeException(nameof(value), "Max depth must be positive.");
                _maxDepth = value;
            }
        }

        /// <summary>The character indented output indents with: a space (the default) or a tab.</summary>
        public char IndentCharacter
        {
            get => _indentCharacter;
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
            get => _indentSize;
            set
            {
                if ((uint)value > 127)
                    throw new ArgumentOutOfRangeException(nameof(value), "Indentation size must be between 0 and 127.");
                _indentSize = value;
            }
        }

        /// <summary>The line break of indented output: "\n" or "\r\n"; Environment.NewLine by default.</summary>
        public string NewLine
        {
            get => _newLine ?? Environment.NewLine;
            set
            {
                if (value == null)
                    throw new ArgumentNullException(nameof(value));
                if (value != "\n" && value != "\r\n")
                    throw new ArgumentOutOfRangeException(nameof(value), "New line can be only \"\\n\" or \"\\r\\n\".");
                _newLine = value;
            }
        }

        internal JsonReaderOptions ReaderOptions => new JsonReaderOptions
        {
            AllowTrailingCommas = AllowTrailingCommas,
            CommentHandling = _readCommentHandling,
            MaxDepth = _maxDepth,
        };

        internal JsonWriterOptions WriterOptions
        {
            get
            {
                var options = new JsonWriterOptions
                {
                    Encoder = Encoder,
                    Indented = WriteIndented,
                    IndentCharacter = _indentCharacter,
                    IndentSize = _indentSize,
                    MaxDepth = _maxDepth == 0 ? 64 : _maxDepth,
                    SkipValidation = true,
                };
                if (_newLine != null)
                    options.NewLine = _newLine;
                return options;
            }
        }
    }

    /// <summary>Turns the names of properties into others: camelCase, snake_case, kebab-case.</summary>
    public abstract class JsonNamingPolicy
    {
        private static JsonNamingPolicy s_camelCase = new CamelCasePolicy();
        private static JsonNamingPolicy s_snakeLower = new SeparatorPolicy('_', true);
        private static JsonNamingPolicy s_snakeUpper = new SeparatorPolicy('_', false);
        private static JsonNamingPolicy s_kebabLower = new SeparatorPolicy('-', true);
        private static JsonNamingPolicy s_kebabUpper = new SeparatorPolicy('-', false);

        /// <summary>A policy.</summary>
        protected JsonNamingPolicy() { }

        /// <summary>firstName: the first word in lower case.</summary>
        public static JsonNamingPolicy CamelCase => s_camelCase;
        /// <summary>first_name.</summary>
        public static JsonNamingPolicy SnakeCaseLower => s_snakeLower;
        /// <summary>FIRST_NAME.</summary>
        public static JsonNamingPolicy SnakeCaseUpper => s_snakeUpper;
        /// <summary>first-name.</summary>
        public static JsonNamingPolicy KebabCaseLower => s_kebabLower;
        /// <summary>FIRST-NAME.</summary>
        public static JsonNamingPolicy KebabCaseUpper => s_kebabUpper;

        /// <summary>The name <paramref name="name"/> becomes.</summary>
        public abstract string ConvertName(string name);

        // .NET's: lower-cases the leading capitals, all but the last of a run
        // that a lower-case letter follows (URLValue -> urlValue).
        private sealed class CamelCasePolicy : JsonNamingPolicy
        {
            public override string ConvertName(string name)
            {
                if (string.IsNullOrEmpty(name) || !char.IsUpper(name[0]))
                    return name;
                Span<char> chars = name.Length <= 128 ? stackalloc char[name.Length] : new char[name.Length];
                name.AsSpan().CopyTo(chars);
                for (int i = 0; i < chars.Length; i++)
                {
                    if (i == 1 && !char.IsUpper(chars[i]))
                        break;
                    bool hasNext = i + 1 < chars.Length;
                    if (i > 0 && hasNext && !char.IsUpper(chars[i + 1]))
                    {
                        if (chars[i + 1] == ' ')
                            chars[i] = char.ToLowerInvariant(chars[i]);
                        break;
                    }
                    chars[i] = char.ToLowerInvariant(chars[i]);
                }
                return new string(chars);
            }
        }

        // .NET's: words start at a capital after lower-case letters, digits or
        // spaces, and at the last capital of a run that a lower-case letter
        // follows (XMLReader -> xml_reader); spaces at either end go, those
        // between words become the separator; anything else is kept and starts
        // over.
        private sealed class SeparatorPolicy : JsonNamingPolicy
        {
            private readonly char _separator;
            private readonly bool _lower;

            public SeparatorPolicy(char separator, bool lower)
            {
                _separator = separator;
                _lower = lower;
            }

            public override string ConvertName(string name)
            {
                if (name == null)
                    throw new ArgumentNullException(nameof(name));
                char[] output = new char[name.Length * 2 + 1];
                int written = 0;
                const int NotStarted = 0, Upper = 1, LowerOrDigit = 2, Space = 3;
                int state = NotStarted;
                for (int i = 0; i < name.Length; i++)
                {
                    char current = name[i];
                    System.Globalization.UnicodeCategory category = char.GetUnicodeCategory(current);
                    switch (category)
                    {
                        case System.Globalization.UnicodeCategory.UppercaseLetter:
                            if (state == LowerOrDigit || state == Space)
                                output[written++] = _separator;
                            else if (state == Upper && i + 1 < name.Length && char.IsLower(name[i + 1]))
                                output[written++] = _separator;
                            if (_lower)
                                current = char.ToLowerInvariant(current);
                            output[written++] = current;
                            state = Upper;
                            break;
                        case System.Globalization.UnicodeCategory.LowercaseLetter:
                        case System.Globalization.UnicodeCategory.DecimalDigitNumber:
                            if (state == Space)
                                output[written++] = _separator;
                            if (!_lower && category == System.Globalization.UnicodeCategory.LowercaseLetter)
                                current = char.ToUpperInvariant(current);
                            output[written++] = current;
                            state = LowerOrDigit;
                            break;
                        case System.Globalization.UnicodeCategory.SpaceSeparator:
                            if (state != NotStarted)
                                state = Space;
                            break;
                        default:
                            output[written++] = current;
                            state = NotStarted;
                            break;
                    }
                }
                return new string(output, 0, written);
            }
        }
    }

    /// <summary>Turns objects into JSON and back, with the code a JsonSerializerContext's generator wrote for their type.</summary>
    public static class JsonSerializer
    {
        /// <summary><paramref name="value"/> as JSON text.</summary>
        public static string Serialize<T>(T value, JsonTypeInfo<T> jsonTypeInfo)
        {
            var output = Write(value, jsonTypeInfo);
            return Encoding.UTF8.GetString(output.WrittenSpan);
        }

        /// <summary><paramref name="value"/> as JSON text in UTF-8.</summary>
        public static byte[] SerializeToUtf8Bytes<T>(T value, JsonTypeInfo<T> jsonTypeInfo)
        {
            var output = Write(value, jsonTypeInfo);
            return output.WrittenSpan.ToArray();
        }

        /// <summary>Writes <paramref name="value"/> with <paramref name="writer"/>, as one value of what it is writing.</summary>
        public static void Serialize<T>(Utf8JsonWriter writer, T value, JsonTypeInfo<T> jsonTypeInfo)
        {
            if (writer == null)
                throw new ArgumentNullException(nameof(writer));
            if (jsonTypeInfo == null)
                throw new ArgumentNullException(nameof(jsonTypeInfo));
            jsonTypeInfo.Write(writer, value);
        }

        /// <summary>Writes <paramref name="value"/> to <paramref name="utf8Json"/> as JSON text in UTF-8.</summary>
        public static void Serialize<T>(Stream utf8Json, T value, JsonTypeInfo<T> jsonTypeInfo)
        {
            if (utf8Json == null)
                throw new ArgumentNullException(nameof(utf8Json));
            var output = Write(value, jsonTypeInfo);
            utf8Json.Write(output.WrittenSpan);
        }

        /// <summary>The <typeparamref name="T"/> that JSON text <paramref name="json"/> holds.</summary>
        public static T? Deserialize<T>(string json, JsonTypeInfo<T> jsonTypeInfo)
        {
            if (json == null)
                throw new ArgumentNullException(nameof(json));
            return Deserialize(json.AsSpan(), jsonTypeInfo);
        }

        /// <summary>The <typeparamref name="T"/> that JSON text <paramref name="json"/> holds.</summary>
        public static T? Deserialize<T>(ReadOnlySpan<char> json, JsonTypeInfo<T> jsonTypeInfo)
        {
            if (jsonTypeInfo == null)
                throw new ArgumentNullException(nameof(jsonTypeInfo));
            int length = Encoding.UTF8.GetByteCount(json);
            byte[] utf8 = new byte[length];
            Encoding.UTF8.GetBytes(json, utf8);
            return Deserialize(new ReadOnlySpan<byte>(utf8), jsonTypeInfo);
        }

        /// <summary>The <typeparamref name="T"/> that JSON text in UTF-8 <paramref name="utf8Json"/> holds.</summary>
        public static T? Deserialize<T>(ReadOnlySpan<byte> utf8Json, JsonTypeInfo<T> jsonTypeInfo)
        {
            if (jsonTypeInfo == null)
                throw new ArgumentNullException(nameof(jsonTypeInfo));
            var reader = new Utf8JsonReader(utf8Json, jsonTypeInfo.Options.ReaderOptions);
            var state = new JsonReadState(jsonTypeInfo.Options);
            reader._path = state;
            reader.Read();
            T value = jsonTypeInfo.Read(ref reader, state);
            // Throws at anything but whitespace (and comments, if skipped).
            reader.Read();
            return value;
        }

        /// <summary>The <typeparamref name="T"/> that <paramref name="utf8Json"/> holds, read to its end.</summary>
        public static T? Deserialize<T>(Stream utf8Json, JsonTypeInfo<T> jsonTypeInfo)
        {
            if (utf8Json == null)
                throw new ArgumentNullException(nameof(utf8Json));
            var buffer = new MemoryStream();
            utf8Json.CopyTo(buffer);
            return Deserialize(new ReadOnlySpan<byte>(buffer.GetBuffer(), 0, (int)buffer.Length), jsonTypeInfo);
        }

        /// <summary>The <typeparamref name="T"/> that <paramref name="reader"/>'s next value holds: the reader is left on its last token.</summary>
        public static T? Deserialize<T>(ref Utf8JsonReader reader, JsonTypeInfo<T> jsonTypeInfo)
        {
            if (jsonTypeInfo == null)
                throw new ArgumentNullException(nameof(jsonTypeInfo));
            var state = new JsonReadState(jsonTypeInfo.Options);
            IJsonPath? outer = reader._path;
            reader._path = state;
            if (reader.TokenType == JsonTokenType.None || reader.TokenType == JsonTokenType.PropertyName)
                reader.Read();
            T value = jsonTypeInfo.Read(ref reader, state);
            reader._path = outer;
            return value;
        }

        private static ArrayBufferWriter<byte> Write<T>(T value, JsonTypeInfo<T> jsonTypeInfo)
        {
            if (jsonTypeInfo == null)
                throw new ArgumentNullException(nameof(jsonTypeInfo));
            var output = new ArrayBufferWriter<byte>();
            using (var writer = new Utf8JsonWriter(output, jsonTypeInfo.Options.WriterOptions))
                jsonTypeInfo.Write(writer, value);
            return output;
        }
    }
}

namespace System.Text.Json.Serialization
{
    /// <summary>When a member is left out.</summary>
    public enum JsonIgnoreCondition
    {
        /// <summary>Always written and read.</summary>
        Never = 0,
        /// <summary>Never written or read.</summary>
        Always = 1,
        /// <summary>Not written when it holds its type's default value.</summary>
        WhenWritingDefault = 2,
        /// <summary>Not written when it is null.</summary>
        WhenWritingNull = 3,
        /// <summary>Never written, but read.</summary>
        WhenWriting = 4,
        /// <summary>Written, but never read.</summary>
        WhenReading = 5,
    }

    /// <summary>The naming policies a [JsonSourceGenerationOptions] can name.</summary>
    public enum JsonKnownNamingPolicy
    {
        Unspecified = 0,
        CamelCase = 1,
        SnakeCaseLower = 2,
        SnakeCaseUpper = 3,
        KebabCaseLower = 4,
        KebabCaseUpper = 5,
    }

    /// <summary>What the generator writes for a context: here always the code that writes and reads.</summary>
    public enum JsonSourceGenerationMode
    {
        Default = 0,
        Metadata = 1,
        Serialization = 2,
    }

    /// <summary>The base of attributes System.Text.Json reads.</summary>
    public abstract class JsonAttribute : Attribute
    {
    }

    /// <summary>On a JsonSerializerContext: a type the generator writes code for, with every type it reaches.</summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
    public sealed class JsonSerializableAttribute : JsonAttribute
    {
        /// <summary>The type <paramref name="type"/>.</summary>
        public JsonSerializableAttribute(Type type) { }

        /// <summary>The name of the context's property for this type, in place of the type's own.</summary>
        public string? TypeInfoPropertyName { get; set; }

        /// <summary>What to write for this type.</summary>
        public JsonSourceGenerationMode GenerationMode { get; set; }
    }

    /// <summary>On a JsonSerializerContext: the options of its Default instance, which the generator also writes the code for.</summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
    public sealed class JsonSourceGenerationOptionsAttribute : JsonAttribute
    {
        /// <summary>.NET's defaults.</summary>
        public JsonSourceGenerationOptionsAttribute() { }

        /// <summary>The defaults of <paramref name="defaults"/>.</summary>
        public JsonSourceGenerationOptionsAttribute(JsonSerializerDefaults defaults) { }

        public bool AllowTrailingCommas { get; set; }
        public JsonIgnoreCondition DefaultIgnoreCondition { get; set; }
        public JsonKnownNamingPolicy DictionaryKeyPolicy { get; set; }
        public bool IgnoreReadOnlyFields { get; set; }
        public bool IgnoreReadOnlyProperties { get; set; }
        public bool IncludeFields { get; set; }
        public int MaxDepth { get; set; }
        public bool PropertyNameCaseInsensitive { get; set; }
        public JsonKnownNamingPolicy PropertyNamingPolicy { get; set; }
        public JsonCommentHandling ReadCommentHandling { get; set; }
        public bool WriteIndented { get; set; }
        public char IndentCharacter { get; set; }
        public int IndentSize { get; set; }
        public string? NewLine { get; set; }
        public JsonSourceGenerationMode GenerationMode { get; set; }
    }

    /// <summary>The name a member has in JSON.</summary>
    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
    public sealed class JsonPropertyNameAttribute : JsonAttribute
    {
        /// <summary>The name <paramref name="name"/>.</summary>
        public JsonPropertyNameAttribute(string name) { Name = name; }

        /// <summary>The name.</summary>
        public string Name { get; }
    }

    /// <summary>A member left out: always, or under its Condition.</summary>
    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
    public sealed class JsonIgnoreAttribute : JsonAttribute
    {
        /// <summary>Left out always.</summary>
        public JsonIgnoreAttribute() { }

        /// <summary>When it is left out.</summary>
        public JsonIgnoreCondition Condition { get; set; } = JsonIgnoreCondition.Always;
    }

    /// <summary>A field, or a property with a non-public getter or setter, written and read as public properties are.</summary>
    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
    public sealed class JsonIncludeAttribute : JsonAttribute
    {
        public JsonIncludeAttribute() { }
    }

    /// <summary>Where a member goes among the others: lower first; 0 by default.</summary>
    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
    public sealed class JsonPropertyOrderAttribute : JsonAttribute
    {
        /// <summary>The place <paramref name="order"/>.</summary>
        public JsonPropertyOrderAttribute(int order) { Order = order; }

        /// <summary>The place.</summary>
        public int Order { get; }
    }

    /// <summary>A member that JSON being read must have.</summary>
    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
    public sealed class JsonRequiredAttribute : JsonAttribute
    {
        public JsonRequiredAttribute() { }
    }

    /// <summary>The constructor reading uses, when a type has more than one.</summary>
    [AttributeUsage(AttributeTargets.Constructor, AllowMultiple = false)]
    public sealed class JsonConstructorAttribute : JsonAttribute
    {
        public JsonConstructorAttribute() { }
    }

    /// <summary>The base of the classes the generator fills in: a JsonTypeInfo&lt;T&gt; for each type, as a property named after it.</summary>
    public abstract class JsonSerializerContext
    {
        private readonly JsonSerializerOptions _options;

        /// <summary>A context that writes and reads with <paramref name="options"/>; null means the generated defaults.</summary>
        protected JsonSerializerContext(JsonSerializerOptions options)
        {
            _options = options ?? GeneratedSerializerOptions ?? new JsonSerializerOptions();
        }

        /// <summary>The options it writes and reads with.</summary>
        public JsonSerializerOptions Options => _options;

        /// <summary>The options from the [JsonSourceGenerationOptions], if there is one.</summary>
        protected abstract JsonSerializerOptions GeneratedSerializerOptions { get; }
    }
}

namespace System.Text.Json.Serialization.Metadata
{
    /// <summary>What JsonSerializer knows of a type, and the code that writes and reads it.</summary>
    public abstract class JsonTypeInfo
    {
        private readonly JsonSerializerOptions _options;

        private protected JsonTypeInfo(JsonSerializerOptions options) { _options = options; }

        /// <summary>The options it writes and reads with.</summary>
        public JsonSerializerOptions Options => _options;
    }

    /// <summary>What JsonSerializer knows of <typeparamref name="T"/>, and the code that writes and reads it, which a generator wrote.</summary>
    public abstract class JsonTypeInfo<T> : JsonTypeInfo
    {
        private readonly bool _skipNull;
        private readonly bool _skipDefault;

        /// <summary>For generated code.</summary>
        protected JsonTypeInfo(JsonSerializerOptions options) : base(options)
        {
            JsonIgnoreCondition ignore = options.DefaultIgnoreCondition;
            _skipNull = ignore == JsonIgnoreCondition.WhenWritingNull || ignore == JsonIgnoreCondition.WhenWritingDefault;
            _skipDefault = ignore == JsonIgnoreCondition.WhenWritingDefault;
        }

        /// <summary>For generated code: writes <paramref name="value"/>.</summary>
        public abstract void Write(Utf8JsonWriter writer, T value);

        /// <summary>For generated code: reads a <typeparamref name="T"/> from the reader's token on, leaving it on the value's last token.</summary>
        public abstract T Read(ref Utf8JsonReader reader, JsonReadState state);

        /// <summary>For generated code: whether members that are null are left out (DefaultIgnoreCondition).</summary>
        protected bool SkipNull => _skipNull;

        /// <summary>For generated code: whether members that hold their default are left out (DefaultIgnoreCondition).</summary>
        protected bool SkipDefault => _skipDefault;

        /// <summary>For generated code: the JSON name of a member named <paramref name="name"/>, by the naming policy.</summary>
        protected string PropertyName(string name)
        {
            JsonNamingPolicy? policy = Options.PropertyNamingPolicy;
            if (policy == null)
                return name;
            return policy.ConvertName(name);
        }

        /// <summary>For generated code: the JSON name of a dictionary key, by the dictionary key policy.</summary>
        protected string KeyName(string key)
        {
            JsonNamingPolicy? policy = Options.DictionaryKeyPolicy;
            return policy == null ? key : policy.ConvertName(key);
        }

        /// <summary>For generated code: writes a double, which must be finite.</summary>
        protected static void WriteDouble(Utf8JsonWriter writer, double value)
        {
            if (!double.IsFinite(value))
                throw NotFinite();
            writer.WriteNumberValue(value);
        }

        /// <summary>For generated code: writes a float, which must be finite.</summary>
        protected static void WriteSingle(Utf8JsonWriter writer, float value)
        {
            if (!float.IsFinite(value))
                throw NotFinite();
            writer.WriteNumberValue(value);
        }

        private static ArgumentException NotFinite() =>
            new ArgumentException(".NET number values such as positive and negative infinity cannot be written as valid JSON. To make it work when using 'JsonSerializer', consider specifying 'JsonNumberHandling.AllowNamedFloatingPointLiterals' (see https://learn.microsoft.com/dotnet/api/system.text.json.serialization.jsonnumberhandling).");

        /// <summary>For generated code: writes a char as a string of one.</summary>
        protected static void WriteChar(Utf8JsonWriter writer, char value)
        {
            Span<char> one = stackalloc char[1];
            one[0] = value;
            writer.WriteStringValue(one);
        }
    }

    /// <summary>For generated code: where JsonSerializer is in what it reads (for the Path of its exceptions), and the options.</summary>
    public sealed class JsonReadState : IJsonPath
    {
        private readonly JsonSerializerOptions _options;
        private readonly bool _insensitive;
        [ScopeSafe("a JsonReadState lives for one Deserialize call, which makes it", nameof(Grow))]
        private string[] _names = new string[8];
        [ScopeSafe("a JsonReadState lives for one Deserialize call, which makes it", nameof(Grow))]
        private int[] _indexes = new int[8];
        private int _depth;

        internal JsonReadState(JsonSerializerOptions options)
        {
            _options = options;
            _insensitive = options.PropertyNameCaseInsensitive;
        }

        /// <summary>The options.</summary>
        public JsonSerializerOptions Options => _options;

        /// <summary>Entering member <paramref name="name"/> or dictionary key.</summary>
        public void Push(string name)
        {
            Grow();
            _names[_depth] = name;
            _indexes[_depth] = -1;
            _depth++;
        }

        /// <summary>Entering element <paramref name="index"/> of an array.</summary>
        public void Push(int index)
        {
            Grow();
            _names[_depth] = null!;
            _indexes[_depth] = index;
            _depth++;
        }

        /// <summary>Moving on to element <paramref name="index"/> of the array the last Push entered.</summary>
        public void SetIndex(int index) => _indexes[_depth - 1] = index;

        /// <summary>Leaving what the last Push entered.</summary>
        public void Pop() => _depth--;

        private void Grow()
        {
            if (_depth < _names.Length)
                return;
            var names = new string[_names.Length * 2];
            var indexes = new int[_names.Length * 2];
            _names.AsSpan(0, _depth).CopyTo(names);
            _indexes.AsSpan(0, _depth).CopyTo(indexes);
            _names = names;
            _indexes = indexes;
        }

        // The JSONPath of where reading is: $.Shapes[0].Kind.
        string IJsonPath.Path() => Path();

        private string Path()
        {
            var text = new StringBuilder("$");
            for (int i = 0; i < _depth; i++)
            {
                if (_names[i] == null)
                {
                    text.Append('[');
                    text.Append(_indexes[i]);
                    text.Append(']');
                }
                else if (NeedsBrackets(_names[i]))
                {
                    // In ['...'], with ' and \ escaped, as .NET's.
                    text.Append("['");
                    foreach (char c in _names[i])
                    {
                        if (c == '\'' || c == '\\')
                            text.Append('\\');
                        text.Append(c);
                    }
                    text.Append("']");
                }
                else
                {
                    text.Append('.');
                    text.Append(_names[i]);
                }
            }
            return text.ToString();
        }

        // JSONPath's special characters, as .NET's list.
        private static bool NeedsBrackets(string name)
        {
            foreach (char c in name)
                if (c == '$' || c == '.' || c == ' ' || c == '\'' || c == '/' || c == '"' || c == '[' || c == ']' || c == '(' || c == ')'
                    || c == '\t' || c == '\n' || c == '\r' || c == '\f' || c == '\b' || c == '\\' || c == '\u0085' || c == '\u2028' || c == '\u2029')
                    return true;
            return false;
        }

        [ScopeSafe("a JsonReadState lives for one Deserialize call, which makes it", nameof(Defer))]
        private int[]? _lateMembers;
        [ScopeSafe("a JsonReadState lives for one Deserialize call, which makes it", nameof(Defer))]
        private int[]? _lateStarts;
        private int _lateCount;

        /// <summary>Where the members of the object being read that Defer keeps start.</summary>
        public int DeferMark => _lateCount;

        /// <summary>Keeps member <paramref name="member"/>, the value at the reader, to be read after the object, and skips it.</summary>
        public void Defer(ref Utf8JsonReader reader, int member)
        {
            if (_lateMembers == null)
            {
                _lateMembers = new int[8];
                _lateStarts = new int[8];
            }
            else if (_lateCount == _lateMembers.Length)
            {
                var members = new int[_lateCount * 2];
                var starts = new int[_lateCount * 2];
                _lateMembers.AsSpan().CopyTo(members);
                _lateStarts.AsSpan().CopyTo(starts);
                _lateMembers = members;
                _lateStarts = starts;
            }
            _lateMembers[_lateCount] = member;
            _lateStarts![_lateCount] = (int)reader.TokenStartIndex;
            _lateCount++;
            reader.Skip();
        }

        /// <summary>A reader of the value Defer kept as number <paramref name="index"/>; the reader is at the object's end, where its errors are put.</summary>
        public Utf8JsonReader Deferred(ref Utf8JsonReader reader, int index, out int member)
        {
            member = _lateMembers![index];
            Utf8JsonReader value = reader.ValueReaderAt(_lateStarts![index]);
            value.Read();
            return value;
        }

        /// <summary>Forgets what Defer kept since <paramref name="mark"/>.</summary>
        public void EndDeferred(int mark) => _lateCount = mark;

        /// <summary>Which of <paramref name="names"/> the property name at the reader is: -1 for none.</summary>
        public int Match(ref Utf8JsonReader reader, string[] names)
        {
            // ValueTextEquals throws for a lone escaped surrogate. Decode
            // escaped names at the same conversion boundary as values.
            if (!_insensitive && !reader.ValueIsEscaped)
            {
                for (int i = 0; i < names.Length; i++)
                    if (names[i] != null && reader.ValueTextEquals(names[i]))
                        return i;
                return -1;
            }
            string name = ReadPropertyName(ref reader);
            var comparison = _insensitive ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            for (int i = 0; i < names.Length; i++)
                if (names[i] != null && string.Equals(name, names[i], comparison))
                    return i;
            return -1;
        }

        /// <summary>The exception for a value that isn't a <paramref name="typeName"/>.</summary>
        public JsonException CannotConvert(ref Utf8JsonReader reader, string typeName) =>
            reader.ErrorAfterToken("The JSON value could not be converted to " + typeName + ".");

        /// <summary>The exception for an object that lacks members it must have (<paramref name="names"/>, from AddName).</summary>
        public JsonException MissingRequired(string typeName, string names) =>
            new JsonException("JSON deserialization for type '" + typeName + "' was missing required properties including: " + names + ".");

        /// <summary>The list of missing members <paramref name="names"/> with <paramref name="name"/> added.</summary>
        public static string AddName(string names, string name) =>
            names == null ? "'" + name + "'" : names + ", '" + name + "'";

        /// <summary>The exception for a type that has no constructor reading can use.</summary>
        public NotSupportedException NoConstructor(ref Utf8JsonReader reader, string typeName) =>
            new NotSupportedException("Deserialization of types without a parameterless constructor, a singular parameterized constructor, or a parameterized constructor annotated with 'JsonConstructorAttribute' is not supported. Type '" + typeName + "'. Path: " + Path() + " | LineNumber: 0 | BytePositionInLine: 0.");

        /// <summary>Reads that the token is the start of an object, or null for a reference type.</summary>
        public bool StartObject(ref Utf8JsonReader reader, string typeName, bool nullable)
        {
            if (reader.TokenType == JsonTokenType.StartObject)
                return true;
            if (nullable && reader.TokenType == JsonTokenType.Null)
                return false;
            throw CannotConvert(ref reader, typeName);
        }

        /// <summary>Reads that the token is the start of an array, or null for a reference type.</summary>
        public bool StartArray(ref Utf8JsonReader reader, string typeName, bool nullable)
        {
            if (reader.TokenType == JsonTokenType.StartArray)
                return true;
            if (nullable && reader.TokenType == JsonTokenType.Null)
                return false;
            throw CannotConvert(ref reader, typeName);
        }

        /// <summary>Decodes the current property name or reports a JSON conversion error.</summary>
        public string ReadPropertyName(ref Utf8JsonReader reader)
        {
            if (reader.TokenType == JsonTokenType.PropertyName && reader.TryDecodeString(out string? name))
                return name;
            throw CannotConvert(ref reader, "System.String");
        }

        public string? ReadString(ref Utf8JsonReader reader, string? typeName = null)
        {
            if (reader.TokenType == JsonTokenType.String && reader.TryDecodeString(out string? text))
                return text;
            if (reader.TokenType == JsonTokenType.Null)
                return null;
            throw CannotConvert(ref reader, typeName ?? "System.String");
        }

        public char ReadChar(ref Utf8JsonReader reader, string? typeName = null)
        {
            if (reader.TokenType == JsonTokenType.String &&
                reader.TryDecodeString(out string? text) && text.Length == 1)
                return text[0];
            throw CannotConvert(ref reader, typeName ?? "System.Char");
        }

        public bool ReadBoolean(ref Utf8JsonReader reader, string? typeName = null)
        {
            if (reader.TokenType == JsonTokenType.True)
                return true;
            if (reader.TokenType == JsonTokenType.False)
                return false;
            throw CannotConvert(ref reader, typeName ?? "System.Boolean");
        }

        public byte ReadByte(ref Utf8JsonReader reader, string? typeName = null) =>
            reader.TokenType == JsonTokenType.Number && reader.TryGetByte(out byte v) ? v : throw CannotConvert(ref reader, typeName ?? "System.Byte");

        public sbyte ReadSByte(ref Utf8JsonReader reader, string? typeName = null) =>
            reader.TokenType == JsonTokenType.Number && reader.TryGetSByte(out sbyte v) ? v : throw CannotConvert(ref reader, typeName ?? "System.SByte");

        public short ReadInt16(ref Utf8JsonReader reader, string? typeName = null) =>
            reader.TokenType == JsonTokenType.Number && reader.TryGetInt16(out short v) ? v : throw CannotConvert(ref reader, typeName ?? "System.Int16");

        public ushort ReadUInt16(ref Utf8JsonReader reader, string? typeName = null) =>
            reader.TokenType == JsonTokenType.Number && reader.TryGetUInt16(out ushort v) ? v : throw CannotConvert(ref reader, typeName ?? "System.UInt16");

        public int ReadInt32(ref Utf8JsonReader reader, string? typeName = null) =>
            reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int v) ? v : throw CannotConvert(ref reader, typeName ?? "System.Int32");

        public uint ReadUInt32(ref Utf8JsonReader reader, string? typeName = null) =>
            reader.TokenType == JsonTokenType.Number && reader.TryGetUInt32(out uint v) ? v : throw CannotConvert(ref reader, typeName ?? "System.UInt32");

        public long ReadInt64(ref Utf8JsonReader reader, string? typeName = null) =>
            reader.TokenType == JsonTokenType.Number && reader.TryGetInt64(out long v) ? v : throw CannotConvert(ref reader, typeName ?? "System.Int64");

        public ulong ReadUInt64(ref Utf8JsonReader reader, string? typeName = null) =>
            reader.TokenType == JsonTokenType.Number && reader.TryGetUInt64(out ulong v) ? v : throw CannotConvert(ref reader, typeName ?? "System.UInt64");

        public float ReadSingle(ref Utf8JsonReader reader, string? typeName = null) =>
            reader.TokenType == JsonTokenType.Number && reader.TryGetSingle(out float v) ? v : throw CannotConvert(ref reader, typeName ?? "System.Single");

        public double ReadDouble(ref Utf8JsonReader reader, string? typeName = null) =>
            reader.TokenType == JsonTokenType.Number && reader.TryGetDouble(out double v) ? v : throw CannotConvert(ref reader, typeName ?? "System.Double");

        public decimal ReadDecimal(ref Utf8JsonReader reader, string? typeName = null) =>
            reader.TokenType == JsonTokenType.Number && reader.TryGetDecimal(out decimal v) ? v : throw CannotConvert(ref reader, typeName ?? "System.Decimal");
    }
}
