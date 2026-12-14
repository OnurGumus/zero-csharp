// JsonNode: a JSON document as objects that can be changed, as .NET's
// System.Text.Json.Nodes has it.
//
//   JsonNode root = JsonNode.Parse("{\"name\":\"Ada\",\"tags\":[\"math\"]}");
//   root["born"] = 1815;
//   root["tags"].AsArray().Add("poetry");
//   string name = (string)root["name"];
//   string json = root.ToJsonString(); // {"name":"Ada","tags":["math","poetry"],"born":1815}
//
// A parsed object or array keeps the JsonElement it was read from until it
// is first looked into, then makes its children (JsonNodeConverter.Create in
// .NET); a parsed string, number or literal stays a JsonElement. A value made
// in code (JsonValue.Create, the implicit conversions) holds the .NET value
// itself. What can be asked of a value differs between the two, as on .NET:
// a parsed 5 gives GetValue<long>() and GetValue<double>(), a JsonValue made
// from the int 5 only GetValue<int>().
//
// The answers, the text written and the exceptions with their messages are
// .NET 11's: scripts/json-check compares them over random documents and
// random changes.
//
// What differs from .NET:
// - No reflection: JsonValue.Create<T>, JsonArray.Add<T> and ReplaceWith<T>
//   take the types JsonValue.Create has overloads for (numbers, bool, char,
//   string, JsonElement) and JsonNodes, but not other types, for which .NET
//   uses the serializer: those throw NotSupportedException. No overload
//   with a JsonTypeInfo<T>.
// - No DateTime, DateTimeOffset or Guid conversions yet (implicit and
//   explicit operators, GetValue).
// - The type in "cannot be converted" messages is named for the types above
//   only; another type is called "the requested type".
// - No ParseAsync, no JsonDocumentOptions.AllowDuplicateProperties.

#nullable enable annotations
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace System.Text.Json.Nodes
{
    /// <summary>Options of a JsonNode tree.</summary>
    public struct JsonNodeOptions
    {
        /// <summary>Whether a JsonObject's property names compare without regard to case.</summary>
        public bool PropertyNameCaseInsensitive { get; set; }
    }

    /// <summary>A JSON value that can be changed: a JsonObject, a JsonArray or a JsonValue.</summary>
    // ISpanFormattable (not on .NET's) so that $"{node}" builds in zero mode,
    // whose interpolation takes only that; it gives ToString().
    public abstract class JsonNode : ISpanFormattable
    {
        private JsonNode? _parent;
        private JsonNodeOptions? _options;

        private protected JsonNode(JsonNodeOptions? options) { _options = options; }

        // The element a node still is, before it has made its children.
        internal virtual bool TryGetUnderlyingElement(out JsonElement element)
        {
            element = default;
            return false;
        }

        /// <summary>The options, the parent's if none were given.</summary>
        public JsonNodeOptions? Options
        {
            get
            {
                if (!_options.HasValue && _parent != null)
                    _options = _parent.Options;
                return _options;
            }
        }

        /// <summary>The object or array this node is in, or null.</summary>
        public JsonNode? Parent
        {
            get => _parent;
            internal set => _parent = value;
        }

        /// <summary>The node at the top of the tree.</summary>
        public JsonNode Root
        {
            get
            {
                JsonNode node = this;
                while (node._parent != null)
                    node = node._parent;
                return node;
            }
        }

        public JsonArray AsArray() => this as JsonArray ?? throw WrongType("JsonArray");
        public JsonObject AsObject() => this as JsonObject ?? throw WrongType("JsonObject");
        public JsonValue AsValue() => this as JsonValue ?? throw WrongType("JsonValue");

        internal static InvalidOperationException WrongType(string names) =>
            new InvalidOperationException("The node must be of type '" + names + "'.");

        /// <summary>Where the node is from the root: $.store.books[0].</summary>
        public string GetPath()
        {
            if (_parent == null)
                return "$";
            var path = new StringBuilder("$");
            GetPath(path, null);
            return path.ToString();
        }

        internal abstract void GetPath(StringBuilder path, JsonNode? child);

        /// <summary>The value as <typeparamref name="T"/>; see JsonValue for which types a value gives.</summary>
        public T GetValue<T>()
        {
            if (this is JsonValue value)
                return value.GetValueCore<T>();
            throw WrongType("JsonValue");
        }

        /// <summary>Element <paramref name="index"/> of an array, or property number <paramref name="index"/> of an object.</summary>
        public JsonNode? this[int index]
        {
            get
            {
                if (this is JsonArray array)
                    return array.GetItem(index);
                if (this is JsonObject obj)
                    return obj.GetAt(index).Value;
                throw WrongType("JsonArray, JsonObject");
            }
            set
            {
                if (this is JsonArray array)
                    array.SetItem(index, value);
                else if (this is JsonObject obj)
                    obj.SetAt(index, value);
                else
                    throw WrongType("JsonArray, JsonObject");
            }
        }

        /// <summary>Property <paramref name="propertyName"/> of an object: null when it has none.</summary>
        public JsonNode? this[string propertyName]
        {
            get => AsObject().GetItem(propertyName);
            set => AsObject().SetItem(propertyName, value);
        }

        /// <summary>A copy of the node and everything in it, without a parent.</summary>
        public JsonNode DeepClone() => DeepCloneCore();

        internal abstract JsonNode DeepCloneCore();

        /// <summary>What the node is.</summary>
        public JsonValueKind GetValueKind() => GetValueKindCore();

        private protected abstract JsonValueKind GetValueKindCore();

        /// <summary>The name of the property this node is the value of.</summary>
        public string GetPropertyName()
        {
            if (_parent is not JsonObject obj)
                throw new InvalidOperationException("The node must have a parent node of type 'JsonObject'.");
            return obj.GetPropertyName(this);
        }

        /// <summary>Where this node is in its array.</summary>
        public int GetElementIndex()
        {
            if (_parent is not JsonArray array)
                throw new InvalidOperationException("The node must have a parent node of type 'JsonArray'.");
            return array.GetElementIndex(this);
        }

        /// <summary>Whether two nodes are the same JSON (JsonElement.DeepEquals's rules for values).</summary>
        public static bool DeepEquals(JsonNode? node1, JsonNode? node2)
        {
            if (node1 is null)
                return node2 is null;
            if (node2 is null)
                return false;
            return node1.DeepEqualsCore(node2);
        }

        internal abstract bool DeepEqualsCore(JsonNode node);

        /// <summary>Puts <paramref name="value"/> where this node is, in its object or array.</summary>
        public void ReplaceWith<T>(T value)
        {
            switch (_parent)
            {
                case JsonObject obj:
                    obj.SetItem(GetPropertyName(), ConvertFromValue(value));
                    return;
                case JsonArray array:
                    array.SetItem(GetElementIndex(), ConvertFromValue(value));
                    return;
            }
        }

        internal void AssignParent(JsonNode parent)
        {
            if (_parent != null)
                throw new InvalidOperationException("The node already has a parent.");
            for (JsonNode? p = parent; p != null; p = p._parent)
                if (p == this)
                    throw new InvalidOperationException("A node cycle was detected.");
            _parent = parent;
        }

        // A node for value: a node as it is, an element's node, or a JsonValue of a type Create takes.
        internal static JsonNode? ConvertFromValue<T>(T value, JsonNodeOptions? options = null)
        {
            if (value is null)
                return null;
            if (value is JsonNode node)
                return node;
            if (value is JsonElement element)
                return CreateNode(element, options);
            return JsonValue.CreatePrimitive(value, options);
        }

        // JsonNodeConverter.Create: a node for what an element is.
        internal static JsonNode? CreateNode(JsonElement element, JsonNodeOptions? options)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Null:
                    return null;
                case JsonValueKind.Object:
                    return new JsonObject(element, options);
                case JsonValueKind.Array:
                    return new JsonArray(element, options);
                default:
                    return new JsonValueOfElement(element, options);
            }
        }

        // ---- reading ----

        /// <summary>The node the next value of <paramref name="reader"/> is; the reader is left on its last token.</summary>
        public static JsonNode? Parse(ref Utf8JsonReader reader, JsonNodeOptions? nodeOptions = null)
        {
            JsonElement element = JsonDocument.ParseValue(ref reader).RootElement;
            return CreateNode(element, nodeOptions);
        }

        /// <summary>The node JSON text <paramref name="json"/> is; null for null.</summary>
        public static JsonNode? Parse(string json, JsonNodeOptions? nodeOptions = null, JsonDocumentOptions documentOptions = default)
        {
            if (json == null)
                throw new ArgumentNullException(nameof(json));
            return CreateNode(JsonDocument.Parse(json, documentOptions).RootElement, nodeOptions);
        }

        /// <summary>The node JSON text in UTF-8 <paramref name="utf8Json"/> is.</summary>
        public static JsonNode? Parse(ReadOnlySpan<byte> utf8Json, JsonNodeOptions? nodeOptions = null, JsonDocumentOptions documentOptions = default)
        {
            return CreateNode(JsonDocument.Parse(new ReadOnlyMemory<byte>(utf8Json.ToArray()), documentOptions).RootElement, nodeOptions);
        }

        /// <summary>The node <paramref name="utf8Json"/> holds, read to its end.</summary>
        public static JsonNode? Parse(Stream utf8Json, JsonNodeOptions? nodeOptions = null, JsonDocumentOptions documentOptions = default)
        {
            if (utf8Json == null)
                throw new ArgumentNullException(nameof(utf8Json));
            return CreateNode(JsonDocument.Parse(utf8Json, documentOptions).RootElement, nodeOptions);
        }

        // ---- writing ----

        /// <summary>The node as JSON text, laid out by <paramref name="options"/>.</summary>
        public string ToJsonString(JsonSerializerOptions? options = null)
        {
            var output = new System.Buffers.ArrayBufferWriter<byte>();
            using (var writer = new Utf8JsonWriter(output, options == null ? default : options.WriterOptions))
                WriteTo(writer, options);
            return Encoding.UTF8.GetString(output.WrittenSpan);
        }

        /// <summary>A string value's text; anything else as indented JSON.</summary>
        public override string ToString()
        {
            if (this is JsonValuePrimitive primitive && primitive.Value is string text)
                return text;
            if (this is JsonValueOfElement element && element.Value.ValueKind == JsonValueKind.String)
                return element.Value.GetString()!;
            var output = new System.Buffers.ArrayBufferWriter<byte>();
            using (var writer = new Utf8JsonWriter(output, new JsonWriterOptions { Indented = true }))
                WriteTo(writer);
            return Encoding.UTF8.GetString(output.WrittenSpan);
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

        /// <summary>Writes the node with <paramref name="writer"/>.</summary>
        public abstract void WriteTo(Utf8JsonWriter writer, JsonSerializerOptions? options = null);

        // ---- conversions ----

        public static implicit operator JsonNode(bool value) => JsonValue.Create(value);
        public static implicit operator JsonNode?(bool? value) => JsonValue.Create(value);
        public static implicit operator JsonNode(byte value) => JsonValue.Create(value);
        public static implicit operator JsonNode?(byte? value) => JsonValue.Create(value);
        public static implicit operator JsonNode(char value) => JsonValue.Create(value);
        public static implicit operator JsonNode?(char? value) => JsonValue.Create(value);
        public static implicit operator JsonNode(decimal value) => JsonValue.Create(value);
        public static implicit operator JsonNode?(decimal? value) => JsonValue.Create(value);
        public static implicit operator JsonNode(double value) => JsonValue.Create(value);
        public static implicit operator JsonNode?(double? value) => JsonValue.Create(value);
        public static implicit operator JsonNode(short value) => JsonValue.Create(value);
        public static implicit operator JsonNode?(short? value) => JsonValue.Create(value);
        public static implicit operator JsonNode(int value) => JsonValue.Create(value);
        public static implicit operator JsonNode?(int? value) => JsonValue.Create(value);
        public static implicit operator JsonNode(long value) => JsonValue.Create(value);
        public static implicit operator JsonNode?(long? value) => JsonValue.Create(value);
        public static implicit operator JsonNode(sbyte value) => JsonValue.Create(value);
        public static implicit operator JsonNode?(sbyte? value) => JsonValue.Create(value);
        public static implicit operator JsonNode(float value) => JsonValue.Create(value);
        public static implicit operator JsonNode?(float? value) => JsonValue.Create(value);
        public static implicit operator JsonNode?(string? value) => JsonValue.Create(value);
        public static implicit operator JsonNode(ushort value) => JsonValue.Create(value);
        public static implicit operator JsonNode?(ushort? value) => JsonValue.Create(value);
        public static implicit operator JsonNode(uint value) => JsonValue.Create(value);
        public static implicit operator JsonNode?(uint? value) => JsonValue.Create(value);
        public static implicit operator JsonNode(ulong value) => JsonValue.Create(value);
        public static implicit operator JsonNode?(ulong? value) => JsonValue.Create(value);

        public static explicit operator bool(JsonNode value) => value.GetValue<bool>();
        public static explicit operator bool?(JsonNode value) => value?.GetValue<bool>();
        public static explicit operator byte(JsonNode value) => value.GetValue<byte>();
        public static explicit operator byte?(JsonNode value) => value?.GetValue<byte>();
        public static explicit operator char(JsonNode value) => value.GetValue<char>();
        public static explicit operator char?(JsonNode value) => value?.GetValue<char>();
        public static explicit operator decimal(JsonNode value) => value.GetValue<decimal>();
        public static explicit operator decimal?(JsonNode value) => value?.GetValue<decimal>();
        public static explicit operator double(JsonNode value) => value.GetValue<double>();
        public static explicit operator double?(JsonNode value) => value?.GetValue<double>();
        public static explicit operator short(JsonNode value) => value.GetValue<short>();
        public static explicit operator short?(JsonNode value) => value?.GetValue<short>();
        public static explicit operator int(JsonNode value) => value.GetValue<int>();
        public static explicit operator int?(JsonNode value) => value?.GetValue<int>();
        public static explicit operator long(JsonNode value) => value.GetValue<long>();
        public static explicit operator long?(JsonNode value) => value?.GetValue<long>();
        public static explicit operator sbyte(JsonNode value) => value.GetValue<sbyte>();
        public static explicit operator sbyte?(JsonNode value) => value?.GetValue<sbyte>();
        public static explicit operator float(JsonNode value) => value.GetValue<float>();
        public static explicit operator float?(JsonNode value) => value?.GetValue<float>();
        public static explicit operator string?(JsonNode? value) => value?.GetValue<string>();
        public static explicit operator ushort(JsonNode value) => value.GetValue<ushort>();
        public static explicit operator ushort?(JsonNode value) => value?.GetValue<ushort>();
        public static explicit operator uint(JsonNode value) => value.GetValue<uint>();
        public static explicit operator uint?(JsonNode value) => value?.GetValue<uint>();
        public static explicit operator ulong(JsonNode value) => value.GetValue<ulong>();
        public static explicit operator ulong?(JsonNode value) => value?.GetValue<ulong>();

        // How .NET's Type.ToString names T, for the messages (no reflection here).
        internal static string TypeName<T>()
        {
            if (typeof(T) == typeof(object)) return "System.Object";
            if (typeof(T) == typeof(string)) return "System.String";
            if (typeof(T) == typeof(JsonElement)) return "System.Text.Json.JsonElement";
            if (typeof(T) == typeof(JsonElement?)) return "System.Nullable`1[System.Text.Json.JsonElement]";
            if (typeof(T) == typeof(JsonNode)) return "System.Text.Json.Nodes.JsonNode";
            if (typeof(T) == typeof(JsonValue)) return "System.Text.Json.Nodes.JsonValue";
            if (typeof(T) == typeof(JsonObject)) return "System.Text.Json.Nodes.JsonObject";
            if (typeof(T) == typeof(JsonArray)) return "System.Text.Json.Nodes.JsonArray";
            if (typeof(T) == typeof(DateTime)) return "System.DateTime";
            if (typeof(T) == typeof(DateTime?)) return "System.Nullable`1[System.DateTime]";
            if (typeof(T) == typeof(DateTimeOffset)) return "System.DateTimeOffset";
            if (typeof(T) == typeof(DateTimeOffset?)) return "System.Nullable`1[System.DateTimeOffset]";
            string? name = PrimitiveName<T>();
            if (name != null)
                return name;
            name = NullablePrimitiveName<T>();
            return name != null ? "System.Nullable`1[" + name + "]" : "the requested type";
        }

        private static string? PrimitiveName<T>()
        {
            if (typeof(T) == typeof(bool)) return "System.Boolean";
            if (typeof(T) == typeof(byte)) return "System.Byte";
            if (typeof(T) == typeof(sbyte)) return "System.SByte";
            if (typeof(T) == typeof(short)) return "System.Int16";
            if (typeof(T) == typeof(ushort)) return "System.UInt16";
            if (typeof(T) == typeof(int)) return "System.Int32";
            if (typeof(T) == typeof(uint)) return "System.UInt32";
            if (typeof(T) == typeof(long)) return "System.Int64";
            if (typeof(T) == typeof(ulong)) return "System.UInt64";
            if (typeof(T) == typeof(float)) return "System.Single";
            if (typeof(T) == typeof(double)) return "System.Double";
            if (typeof(T) == typeof(decimal)) return "System.Decimal";
            if (typeof(T) == typeof(char)) return "System.Char";
            return null;
        }

        private static string? NullablePrimitiveName<T>()
        {
            if (typeof(T) == typeof(bool?)) return "System.Boolean";
            if (typeof(T) == typeof(byte?)) return "System.Byte";
            if (typeof(T) == typeof(sbyte?)) return "System.SByte";
            if (typeof(T) == typeof(short?)) return "System.Int16";
            if (typeof(T) == typeof(ushort?)) return "System.UInt16";
            if (typeof(T) == typeof(int?)) return "System.Int32";
            if (typeof(T) == typeof(uint?)) return "System.UInt32";
            if (typeof(T) == typeof(long?)) return "System.Int64";
            if (typeof(T) == typeof(ulong?)) return "System.UInt64";
            if (typeof(T) == typeof(float?)) return "System.Single";
            if (typeof(T) == typeof(double?)) return "System.Double";
            if (typeof(T) == typeof(decimal?)) return "System.Decimal";
            if (typeof(T) == typeof(char?)) return "System.Char";
            return null;
        }

        internal static string KindName(JsonValueKind kind) => kind switch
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

        // JSONPath's: a name with these characters goes in ['...'], with ' and \ escaped.
        internal static void AppendPropertyName(StringBuilder path, string name)
        {
            bool special = false;
            foreach (char c in name)
            {
                if (c == '$' || c == '.' || c == ' ' || c == '\'' || c == '/' || c == '"' || c == '[' || c == ']' || c == '(' || c == ')'
                    || c == '\t' || c == '\n' || c == '\r' || c == '\f' || c == '\b' || c == '\\' || c == '\u0085' || c == '\u2028' || c == '\u2029')
                {
                    special = true;
                    break;
                }
            }
            if (!special)
            {
                path.Append('.').Append(name);
                return;
            }
            path.Append("['");
            foreach (char c in name)
            {
                if (c == '\'' || c == '\\')
                    path.Append('\\');
                path.Append(c);
            }
            path.Append("']");
        }
    }

    /// <summary>A string, a number, true or false in a JsonNode tree.</summary>
    public abstract class JsonValue : JsonNode
    {
        private protected JsonValue(JsonNodeOptions? options) : base(options) { }

        /// <summary>The value as <typeparamref name="T"/>, or false if it isn't one.</summary>
        public bool TryGetValue<T>([System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out T value)
        {
            if (this is JsonValueOfElement element)
                return element.TryGetValueCore(out value);
            return ((JsonValuePrimitive)this).TryGetValueCore(out value);
        }

        internal T GetValueCore<T>()
        {
            if (TryGetValue<T>(out T? value))
                return value;
            if (this is JsonValueOfElement element)
                throw new InvalidOperationException("An element of type '" + KindName(element.Value.ValueKind) + "' cannot be converted to a '" + TypeName<T>() + "'.");
            throw new InvalidOperationException("A value of type '" + ((JsonValuePrimitive)this).TypeName + "' cannot be converted to a '" + TypeName<T>() + "'.");
        }

        public static JsonValue Create(bool value, JsonNodeOptions? options = null) => new JsonValuePrimitive(value, JsonValuePrimitive.Code.Boolean, options);
        public static JsonValue? Create(bool? value, JsonNodeOptions? options = null) => value.HasValue ? Create(value.Value, options) : null;
        public static JsonValue Create(byte value, JsonNodeOptions? options = null) => new JsonValuePrimitive(value, JsonValuePrimitive.Code.Byte, options);
        public static JsonValue? Create(byte? value, JsonNodeOptions? options = null) => value.HasValue ? Create(value.Value, options) : null;
        public static JsonValue Create(char value, JsonNodeOptions? options = null) => new JsonValuePrimitive(value, JsonValuePrimitive.Code.Char, options);
        public static JsonValue? Create(char? value, JsonNodeOptions? options = null) => value.HasValue ? Create(value.Value, options) : null;
        public static JsonValue Create(decimal value, JsonNodeOptions? options = null) => new JsonValuePrimitive(value, JsonValuePrimitive.Code.Decimal, options);
        public static JsonValue? Create(decimal? value, JsonNodeOptions? options = null) => value.HasValue ? Create(value.Value, options) : null;
        public static JsonValue Create(double value, JsonNodeOptions? options = null) => new JsonValuePrimitive(value, JsonValuePrimitive.Code.Double, options);
        public static JsonValue? Create(double? value, JsonNodeOptions? options = null) => value.HasValue ? Create(value.Value, options) : null;
        public static JsonValue Create(short value, JsonNodeOptions? options = null) => new JsonValuePrimitive(value, JsonValuePrimitive.Code.Int16, options);
        public static JsonValue? Create(short? value, JsonNodeOptions? options = null) => value.HasValue ? Create(value.Value, options) : null;
        public static JsonValue Create(int value, JsonNodeOptions? options = null) => new JsonValuePrimitive(value, JsonValuePrimitive.Code.Int32, options);
        public static JsonValue? Create(int? value, JsonNodeOptions? options = null) => value.HasValue ? Create(value.Value, options) : null;
        public static JsonValue Create(long value, JsonNodeOptions? options = null) => new JsonValuePrimitive(value, JsonValuePrimitive.Code.Int64, options);
        public static JsonValue? Create(long? value, JsonNodeOptions? options = null) => value.HasValue ? Create(value.Value, options) : null;
        public static JsonValue Create(sbyte value, JsonNodeOptions? options = null) => new JsonValuePrimitive(value, JsonValuePrimitive.Code.SByte, options);
        public static JsonValue? Create(sbyte? value, JsonNodeOptions? options = null) => value.HasValue ? Create(value.Value, options) : null;
        public static JsonValue Create(float value, JsonNodeOptions? options = null) => new JsonValuePrimitive(value, JsonValuePrimitive.Code.Single, options);
        public static JsonValue? Create(float? value, JsonNodeOptions? options = null) => value.HasValue ? Create(value.Value, options) : null;
        public static JsonValue? Create(string? value, JsonNodeOptions? options = null) => value != null ? new JsonValuePrimitive(value, JsonValuePrimitive.Code.String, options) : null;
        public static JsonValue Create(ushort value, JsonNodeOptions? options = null) => new JsonValuePrimitive(value, JsonValuePrimitive.Code.UInt16, options);
        public static JsonValue? Create(ushort? value, JsonNodeOptions? options = null) => value.HasValue ? Create(value.Value, options) : null;
        public static JsonValue Create(uint value, JsonNodeOptions? options = null) => new JsonValuePrimitive(value, JsonValuePrimitive.Code.UInt32, options);
        public static JsonValue? Create(uint? value, JsonNodeOptions? options = null) => value.HasValue ? Create(value.Value, options) : null;
        public static JsonValue Create(ulong value, JsonNodeOptions? options = null) => new JsonValuePrimitive(value, JsonValuePrimitive.Code.UInt64, options);
        public static JsonValue? Create(ulong? value, JsonNodeOptions? options = null) => value.HasValue ? Create(value.Value, options) : null;
        public static JsonValue? Create(JsonElement value, JsonNodeOptions? options = null) => CreateFromElement(value, options);
        public static JsonValue? Create(JsonElement? value, JsonNodeOptions? options = null) => value.HasValue ? CreateFromElement(value.Value, options) : null;

        /// <summary>A JsonValue of <paramref name="value"/>: the types the other overloads take.</summary>
        public static JsonValue? Create<T>(T value, JsonNodeOptions? options = null)
        {
            if (value is null)
                return null;
            if (value is JsonNode)
                throw new ArgumentException("A JsonNode cannot be used as a value.", nameof(value));
            if (value is JsonElement element)
                return CreateFromElement(element, options);
            return CreatePrimitive(value, options);
        }

        internal static JsonValue? CreateFromElement(JsonElement element, JsonNodeOptions? options)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Null:
                    return null;
                case JsonValueKind.Object:
                case JsonValueKind.Array:
                    throw new InvalidOperationException("The element cannot be an object or array.");
                default:
                    return new JsonValueOfElement(element, options);
            }
        }

        // What JsonValue<T> does for the primitive types, without reflection.
        internal static JsonValue? CreatePrimitive<T>(T value, JsonNodeOptions? options)
        {
            object? boxed = value;
            switch (boxed)
            {
                case bool v: return Create(v, options);
                case byte v: return Create(v, options);
                case sbyte v: return Create(v, options);
                case short v: return Create(v, options);
                case ushort v: return Create(v, options);
                case int v: return Create(v, options);
                case uint v: return Create(v, options);
                case long v: return Create(v, options);
                case ulong v: return Create(v, options);
                case float v: return Create(v, options);
                case double v: return Create(v, options);
                case decimal v: return Create(v, options);
                case char v: return Create(v, options);
                case string v: return Create(v, options);
            }
            throw new NotSupportedException("JsonValue.Create<T> takes only the types JsonValue.Create has overloads for in zero mode: the serializer would need reflection for '" + TypeName<T>() + "'.");
        }

        internal override void GetPath(StringBuilder path, JsonNode? child) => Parent?.GetPath(path, this);

        internal override bool DeepEqualsCore(JsonNode other)
        {
            if (GetValueKind() != other.GetValueKind())
                return false;
            return JsonElement.DeepEquals(ToElement(this), ToElement(other));
        }

        // The node's element, written and read again if it has none.
        private protected static JsonElement ToElement(JsonNode node)
        {
            if (node.TryGetUnderlyingElement(out JsonElement element))
                return element;
            var output = new System.Buffers.ArrayBufferWriter<byte>();
            using (var writer = new Utf8JsonWriter(output))
                node.WriteTo(writer);
            return JsonDocument.Parse(new ReadOnlyMemory<byte>(output.WrittenSpan.ToArray())).RootElement;
        }
    }

    // A value parsed from JSON: its JsonElement.
    internal sealed class JsonValueOfElement : JsonValue
    {
        internal readonly JsonElement Value;

        internal JsonValueOfElement(JsonElement value, JsonNodeOptions? options) : base(options) { Value = value; }

        internal override bool TryGetUnderlyingElement(out JsonElement element)
        {
            element = Value;
            return true;
        }

        internal override JsonNode DeepCloneCore() => new JsonValueOfElement(Value.Clone(), Options);

        private protected override JsonValueKind GetValueKindCore() => Value.ValueKind;

        internal override bool DeepEqualsCore(JsonNode other)
        {
            if (other.TryGetUnderlyingElement(out JsonElement element))
                return JsonElement.DeepEquals(Value, element);
            if (other is JsonValue)
                return other.DeepEqualsCore(this);
            return base.DeepEqualsCore(other);
        }

        public override void WriteTo(Utf8JsonWriter writer, JsonSerializerOptions? options = null)
        {
            if (writer == null)
                throw new ArgumentNullException(nameof(writer));
            Value.WriteTo(writer);
        }

        internal bool TryGetValueCore<T>([System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out T value)
        {
            if ((object)Value is T element)
            {
                value = element;
                return true;
            }
            switch (Value.ValueKind)
            {
                case JsonValueKind.Number:
                    if (typeof(T) == typeof(int) || typeof(T) == typeof(int?)) { bool ok = Value.TryGetInt32(out int r); value = (T)(object)r; return ok; }
                    if (typeof(T) == typeof(long) || typeof(T) == typeof(long?)) { bool ok = Value.TryGetInt64(out long r); value = (T)(object)r; return ok; }
                    if (typeof(T) == typeof(double) || typeof(T) == typeof(double?)) { bool ok = Value.TryGetDouble(out double r); value = (T)(object)r; return ok; }
                    if (typeof(T) == typeof(short) || typeof(T) == typeof(short?)) { bool ok = Value.TryGetInt16(out short r); value = (T)(object)r; return ok; }
                    if (typeof(T) == typeof(decimal) || typeof(T) == typeof(decimal?)) { bool ok = Value.TryGetDecimal(out decimal r); value = (T)(object)r; return ok; }
                    if (typeof(T) == typeof(byte) || typeof(T) == typeof(byte?)) { bool ok = Value.TryGetByte(out byte r); value = (T)(object)r; return ok; }
                    if (typeof(T) == typeof(float) || typeof(T) == typeof(float?)) { bool ok = Value.TryGetSingle(out float r); value = (T)(object)r; return ok; }
                    if (typeof(T) == typeof(uint) || typeof(T) == typeof(uint?)) { bool ok = Value.TryGetUInt32(out uint r); value = (T)(object)r; return ok; }
                    if (typeof(T) == typeof(ushort) || typeof(T) == typeof(ushort?)) { bool ok = Value.TryGetUInt16(out ushort r); value = (T)(object)r; return ok; }
                    if (typeof(T) == typeof(ulong) || typeof(T) == typeof(ulong?)) { bool ok = Value.TryGetUInt64(out ulong r); value = (T)(object)r; return ok; }
                    if (typeof(T) == typeof(sbyte) || typeof(T) == typeof(sbyte?)) { bool ok = Value.TryGetSByte(out sbyte r); value = (T)(object)r; return ok; }
                    break;
                case JsonValueKind.String:
                    if (typeof(T) == typeof(string))
                    {
                        value = (T)(object)Value.GetString()!;
                        return true;
                    }
                    if (typeof(T) == typeof(char) || typeof(T) == typeof(char?))
                    {
                        string text = Value.GetString()!;
                        if (text.Length == 1)
                        {
                            value = (T)(object)text[0];
                            return true;
                        }
                    }
                    break;
                case JsonValueKind.True:
                case JsonValueKind.False:
                    if (typeof(T) == typeof(bool) || typeof(T) == typeof(bool?))
                    {
                        value = (T)(object)Value.GetBoolean();
                        return true;
                    }
                    break;
            }
            value = default;
            return false;
        }
    }

    // A value made in code: the .NET value itself, boxed, and what it is.
    internal sealed class JsonValuePrimitive : JsonValue
    {
        internal enum Code : byte { Boolean, Byte, SByte, Int16, UInt16, Int32, UInt32, Int64, UInt64, Single, Double, Decimal, Char, String }

        internal readonly object Value;
        private readonly Code _code;

        internal JsonValuePrimitive(object value, Code code, JsonNodeOptions? options) : base(options)
        {
            Value = value;
            _code = code;
        }

        internal string TypeName => _code switch
        {
            Code.Boolean => "System.Boolean",
            Code.Byte => "System.Byte",
            Code.SByte => "System.SByte",
            Code.Int16 => "System.Int16",
            Code.UInt16 => "System.UInt16",
            Code.Int32 => "System.Int32",
            Code.UInt32 => "System.UInt32",
            Code.Int64 => "System.Int64",
            Code.UInt64 => "System.UInt64",
            Code.Single => "System.Single",
            Code.Double => "System.Double",
            Code.Decimal => "System.Decimal",
            Code.Char => "System.Char",
            _ => "System.String",
        };

        internal override JsonNode DeepCloneCore() => new JsonValuePrimitive(Value, _code, Options);

        private protected override JsonValueKind GetValueKindCore() => _code switch
        {
            Code.Boolean => (bool)Value ? JsonValueKind.True : JsonValueKind.False,
            Code.Char or Code.String => JsonValueKind.String,
            _ => JsonValueKind.Number,
        };

        internal bool TryGetValueCore<T>([System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out T value)
        {
            if (Value is T result)
            {
                value = result;
                return true;
            }
            value = default;
            return false;
        }

        internal override bool DeepEqualsCore(JsonNode other)
        {
            if (other is JsonValue otherValue)
            {
                switch (_code)
                {
                    case Code.Boolean: if (otherValue.TryGetValue(out bool b)) return b == (bool)Value; break;
                    case Code.Byte: if (otherValue.TryGetValue(out byte u8)) return u8 == (byte)Value; break;
                    case Code.SByte: if (otherValue.TryGetValue(out sbyte i8)) return i8 == (sbyte)Value; break;
                    case Code.Int16: if (otherValue.TryGetValue(out short i16)) return i16 == (short)Value; break;
                    case Code.UInt16: if (otherValue.TryGetValue(out ushort u16)) return u16 == (ushort)Value; break;
                    case Code.Int32: if (otherValue.TryGetValue(out int i32)) return i32 == (int)Value; break;
                    case Code.UInt32: if (otherValue.TryGetValue(out uint u32)) return u32 == (uint)Value; break;
                    case Code.Int64: if (otherValue.TryGetValue(out long i64)) return i64 == (long)Value; break;
                    case Code.UInt64: if (otherValue.TryGetValue(out ulong u64)) return u64 == (ulong)Value; break;
                    case Code.Single: if (otherValue.TryGetValue(out float f)) return f.Equals((float)Value); break;
                    case Code.Double: if (otherValue.TryGetValue(out double d)) return d.Equals((double)Value); break;
                    case Code.Decimal: if (otherValue.TryGetValue(out decimal m)) return m == (decimal)Value; break;
                    case Code.Char: if (otherValue.TryGetValue(out char c)) return c == (char)Value; break;
                    case Code.String: if (otherValue.TryGetValue(out string? s)) return s == (string)Value; break;
                }
            }
            return base.DeepEqualsCore(other);
        }

        public override void WriteTo(Utf8JsonWriter writer, JsonSerializerOptions? options = null)
        {
            if (writer == null)
                throw new ArgumentNullException(nameof(writer));
            switch (_code)
            {
                case Code.Boolean: writer.WriteBooleanValue((bool)Value); break;
                case Code.Byte: writer.WriteNumberValue((uint)(byte)Value); break;
                case Code.SByte: writer.WriteNumberValue((int)(sbyte)Value); break;
                case Code.Int16: writer.WriteNumberValue((int)(short)Value); break;
                case Code.UInt16: writer.WriteNumberValue((uint)(ushort)Value); break;
                case Code.Int32: writer.WriteNumberValue((int)Value); break;
                case Code.UInt32: writer.WriteNumberValue((uint)Value); break;
                case Code.Int64: writer.WriteNumberValue((long)Value); break;
                case Code.UInt64: writer.WriteNumberValue((ulong)Value); break;
                case Code.Single: writer.WriteNumberValue((float)Value); break;
                case Code.Double: writer.WriteNumberValue((double)Value); break;
                case Code.Decimal: writer.WriteNumberValue((decimal)Value); break;
                case Code.Char:
                    Span<char> one = stackalloc char[1];
                    one[0] = (char)Value;
                    writer.WriteStringValue(one);
                    break;
                default: writer.WriteStringValue((string)Value); break;
            }
        }
    }

    internal sealed class OrdinalIgnoreCaseComparer : IEqualityComparer<string>
    {
        internal static readonly OrdinalIgnoreCaseComparer Instance = new OrdinalIgnoreCaseComparer();

        public bool Equals(string? x, string? y) => string.Equals(x, y, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode(string s) => s.GetHashCode(StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A JSON object that can be changed: properties in the order they were added.</summary>
    public sealed class JsonObject : JsonNode, IDictionary<string, JsonNode?>, IList<KeyValuePair<string, JsonNode?>>
    {
        private JsonElement _element;
        private bool _hasElement;
        private List<KeyValuePair<string, JsonNode?>>? _items; // null until made
        private Dictionary<string, int>? _index;

        public JsonObject(JsonNodeOptions? options = null) : base(options) { }

        public JsonObject(IEnumerable<KeyValuePair<string, JsonNode?>> properties, JsonNodeOptions? options = null) : this(options)
        {
            Items();
            foreach (KeyValuePair<string, JsonNode?> property in properties)
            {
                AddItem(property.Key, property.Value);
                property.Value?.AssignParent(this);
            }
        }

        internal JsonObject(JsonElement element, JsonNodeOptions? options) : this(options)
        {
            _element = element;
            _hasElement = true;
        }

        /// <summary>A JsonObject of <paramref name="element"/>, which must be an object (or null).</summary>
        public static JsonObject? Create(JsonElement element, JsonNodeOptions? options = null) => element.ValueKind switch
        {
            JsonValueKind.Null => null,
            JsonValueKind.Object => new JsonObject(element, options),
            _ => throw new InvalidOperationException("The element must be of type 'Object'"),
        };

        internal override bool TryGetUnderlyingElement(out JsonElement element)
        {
            element = _element;
            return _hasElement && _items == null;
        }

        // The properties, made from the element on first use (a duplicate name throws then, as on .NET).
        [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(_items), nameof(_index))]
        private List<KeyValuePair<string, JsonNode?>> Items()
        {
            if (_items != null && _index != null)
                return _items;
            var items = new List<KeyValuePair<string, JsonNode?>>();
            Dictionary<string, int> index = Options?.PropertyNameCaseInsensitive ?? false
                ? new Dictionary<string, int>(OrdinalIgnoreCaseComparer.Instance)
                : new Dictionary<string, int>();
            if (_hasElement)
            {
                foreach (JsonProperty property in _element.EnumerateObject())
                {
                    JsonNode? node = CreateNode(property.Value, Options);
                    if (node != null)
                        node.Parent = this;
                    AddItem(items, index, property.Name, node);
                }
            }
            // Kept only when whole: a duplicate name throws again next time, as on .NET.
            _items = items;
            _index = index;
            _hasElement = false;
            return _items;
        }

        private void AddItem(string name, JsonNode? node) => AddItem(_items!, _index!, name, node);

        private static void AddItem(List<KeyValuePair<string, JsonNode?>> items, Dictionary<string, int> index, string name, JsonNode? node)
        {
            if (index.ContainsKey(name))
                throw Duplicate(name);
            index[name] = items.Count;
            items.Add(new KeyValuePair<string, JsonNode?>(name, node));
        }

        private static ArgumentException Duplicate(string name) =>
            new ArgumentException("An item with the same key has already been added. Key: " + name, "key");

        private void Reindex()
        {
            _index!.Clear();
            for (int i = 0; i < _items!.Count; i++)
                _index[_items[i].Key] = i;
        }

        private static ArgumentOutOfRangeException IndexOutOfRange() => new ArgumentOutOfRangeException("index");

        /// <summary>How many properties it has.</summary>
        public int Count => Items().Count;

        public void Add(string propertyName, JsonNode? value)
        {
            if (propertyName == null)
                throw new ArgumentNullException(nameof(propertyName));
            Items();
            AddItem(propertyName, value);
            value?.AssignParent(this);
        }

        public void Add(KeyValuePair<string, JsonNode?> property) => Add(property.Key, property.Value);

        public bool TryAdd(string propertyName, JsonNode? value) => TryAdd(propertyName, value, out _);

        public bool TryAdd(string propertyName, JsonNode? value, out int index)
        {
            if (propertyName == null)
                throw new ArgumentNullException(nameof(propertyName));
            Items();
            if (_index.TryGetValue(propertyName, out index))
                return false;
            index = _items.Count;
            AddItem(propertyName, value);
            value?.AssignParent(this);
            return true;
        }

        public void Clear()
        {
            if (_items == null)
            {
                _hasElement = false;
                return;
            }
            foreach (KeyValuePair<string, JsonNode?> item in _items)
                if (item.Value != null)
                    item.Value.Parent = null;
            _items.Clear();
            _index!.Clear();
        }

        public bool ContainsKey(string propertyName)
        {
            if (propertyName == null)
                throw new ArgumentNullException(nameof(propertyName));
            Items();
            return _index.ContainsKey(propertyName);
        }

        public bool Remove(string propertyName)
        {
            if (propertyName == null)
                throw new ArgumentNullException(nameof(propertyName));
            Items();
            if (!_index.TryGetValue(propertyName, out int i))
                return false;
            JsonNode? node = _items[i].Value;
            _items.RemoveAt(i);
            Reindex();
            if (node != null)
                node.Parent = null;
            return true;
        }

        public bool TryGetPropertyValue(string propertyName, out JsonNode? jsonNode) => TryGetPropertyValue(propertyName, out jsonNode, out _);

        public bool TryGetPropertyValue(string propertyName, out JsonNode? jsonNode, out int index)
        {
            if (propertyName == null)
                throw new ArgumentNullException(nameof(propertyName));
            Items();
            if (_index.TryGetValue(propertyName, out index))
            {
                jsonNode = _items[index].Value;
                return true;
            }
            index = -1;
            jsonNode = null;
            return false;
        }

        public KeyValuePair<string, JsonNode?> GetAt(int index)
        {
            List<KeyValuePair<string, JsonNode?>> items = Items();
            if ((uint)index >= (uint)items.Count)
                throw IndexOutOfRange();
            return items[index];
        }

        public void SetAt(int index, string propertyName, JsonNode? value)
        {
            if (propertyName == null)
                throw new ArgumentNullException(nameof(propertyName));
            KeyValuePair<string, JsonNode?> existing = GetAt(index);
            if (_index!.TryGetValue(propertyName, out int other) && other != index)
                throw Duplicate(propertyName);
            _items![index] = new KeyValuePair<string, JsonNode?>(propertyName, value);
            Reindex();
            if (existing.Value != null)
                existing.Value.Parent = null;
            value?.AssignParent(this);
        }

        public void SetAt(int index, JsonNode? value)
        {
            KeyValuePair<string, JsonNode?> existing = GetAt(index);
            _items![index] = new KeyValuePair<string, JsonNode?>(existing.Key, value);
            if (existing.Value != null)
                existing.Value.Parent = null;
            value?.AssignParent(this);
        }

        public int IndexOf(string propertyName)
        {
            if (propertyName == null)
                throw new ArgumentNullException(nameof(propertyName));
            Items();
            return _index.TryGetValue(propertyName, out int i) ? i : -1;
        }

        public void Insert(int index, string propertyName, JsonNode? value)
        {
            if (propertyName == null)
                throw new ArgumentNullException(nameof(propertyName));
            List<KeyValuePair<string, JsonNode?>> items = Items();
            if ((uint)index > (uint)items.Count)
                throw new ArgumentOutOfRangeException(nameof(index));
            if (_index.ContainsKey(propertyName))
                throw Duplicate(propertyName);
            items.Insert(index, new KeyValuePair<string, JsonNode?>(propertyName, value));
            Reindex();
            value?.AssignParent(this);
        }

        public void RemoveAt(int index)
        {
            KeyValuePair<string, JsonNode?> existing = GetAt(index);
            _items!.RemoveAt(index);
            Reindex();
            if (existing.Value != null)
                existing.Value.Parent = null;
        }

        public IEnumerator<KeyValuePair<string, JsonNode?>> GetEnumerator() => Items().GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => Items().GetEnumerator();

        ICollection<string> IDictionary<string, JsonNode?>.Keys
        {
            get
            {
                var keys = new List<string>();
                foreach (KeyValuePair<string, JsonNode?> item in Items())
                    keys.Add(item.Key);
                return keys;
            }
        }

        ICollection<JsonNode?> IDictionary<string, JsonNode?>.Values
        {
            get
            {
                var values = new List<JsonNode?>();
                foreach (KeyValuePair<string, JsonNode?> item in Items())
                    values.Add(item.Value);
                return values;
            }
        }

        JsonNode? IDictionary<string, JsonNode?>.this[string key]
        {
            get => this[key];
            set => this[key] = value;
        }

        bool IDictionary<string, JsonNode?>.TryGetValue(string propertyName, out JsonNode? jsonNode) => TryGetPropertyValue(propertyName, out jsonNode);
        bool ICollection<KeyValuePair<string, JsonNode?>>.IsReadOnly => false;

        bool ICollection<KeyValuePair<string, JsonNode?>>.Contains(KeyValuePair<string, JsonNode?> item) =>
            TryGetPropertyValue(item.Key, out JsonNode? node) && ReferenceEquals(node, item.Value);

        void ICollection<KeyValuePair<string, JsonNode?>>.CopyTo(KeyValuePair<string, JsonNode?>[] array, int index) => Items().CopyTo(array, index);
        bool ICollection<KeyValuePair<string, JsonNode?>>.Remove(KeyValuePair<string, JsonNode?> item) => Remove(item.Key);

        KeyValuePair<string, JsonNode?> IList<KeyValuePair<string, JsonNode?>>.this[int index]
        {
            get => GetAt(index);
            set => SetAt(index, value.Key, value.Value);
        }

        int IList<KeyValuePair<string, JsonNode?>>.IndexOf(KeyValuePair<string, JsonNode?> item)
        {
            int i = IndexOf(item.Key);
            return i >= 0 && ReferenceEquals(_items![i].Value, item.Value) ? i : -1;
        }

        void IList<KeyValuePair<string, JsonNode?>>.Insert(int index, KeyValuePair<string, JsonNode?> item) => Insert(index, item.Key, item.Value);

        internal JsonNode? GetItem(string propertyName)
        {
            if (propertyName == null)
                throw new ArgumentNullException(nameof(propertyName));
            return TryGetPropertyValue(propertyName, out JsonNode? value) ? value : null;
        }

        internal void SetItem(string propertyName, JsonNode? value)
        {
            if (propertyName == null)
                throw new ArgumentNullException(nameof(propertyName));
            Items();
            if (_index.TryGetValue(propertyName, out int i))
            {
                JsonNode? replaced = _items[i].Value;
                if (ReferenceEquals(value, replaced))
                    return;
                if (replaced != null)
                    replaced.Parent = null;
                _items[i] = new KeyValuePair<string, JsonNode?>(_items[i].Key, value);
            }
            else
            {
                AddItem(propertyName, value);
            }
            value?.AssignParent(this);
        }

        internal string GetPropertyName(JsonNode? node)
        {
            foreach (KeyValuePair<string, JsonNode?> item in Items())
                if (ReferenceEquals(item.Value, node))
                    return item.Key;
            return "";
        }

        internal override void GetPath(StringBuilder path, JsonNode? child)
        {
            Parent?.GetPath(path, this);
            if (child != null)
                AppendPropertyName(path, GetPropertyName(child));
        }

        internal override JsonNode DeepCloneCore()
        {
            if (_items == null)
                return _hasElement ? new JsonObject(_element.Clone(), Options) : new JsonObject(Options);
            var copy = new JsonObject(Options);
            copy.Items();
            foreach (KeyValuePair<string, JsonNode?> item in _items)
                copy.Add(item.Key, item.Value?.DeepCloneCore());
            return copy;
        }

        private protected override JsonValueKind GetValueKindCore() => JsonValueKind.Object;

        internal override bool DeepEqualsCore(JsonNode? node)
        {
            switch (node)
            {
                case JsonArray:
                    return false;
                case JsonValue value:
                    return value.DeepEqualsCore(this);
                case JsonObject other:
                    List<KeyValuePair<string, JsonNode?>> mine = Items();
                    other.Items();
                    if (mine.Count != other._items.Count)
                        return false;
                    foreach (KeyValuePair<string, JsonNode?> item in mine)
                        if (!other.TryGetPropertyValue(item.Key, out JsonNode? theirs) || !DeepEquals(item.Value, theirs))
                            return false;
                    return true;
            }
            return false;
        }

        public override void WriteTo(Utf8JsonWriter writer, JsonSerializerOptions? options = null)
        {
            if (writer == null)
                throw new ArgumentNullException(nameof(writer));
            if (_items == null && _hasElement)
            {
                _element.WriteTo(writer);
                return;
            }
            writer.WriteStartObject();
            foreach (KeyValuePair<string, JsonNode?> item in Items())
            {
                writer.WritePropertyName(item.Key);
                if (item.Value == null)
                    writer.WriteNullValue();
                else
                    item.Value.WriteTo(writer, options);
            }
            writer.WriteEndObject();
        }
    }

    /// <summary>A JSON array that can be changed.</summary>
    public sealed class JsonArray : JsonNode, IList<JsonNode?>
    {
        private JsonElement _element;
        private bool _hasElement;
        private List<JsonNode?>? _list; // null until made

        public JsonArray(JsonNodeOptions? options = null) : base(options) { }

        public JsonArray(JsonNodeOptions options, params JsonNode?[] items) : base(options) { InitializeFrom(items); }

        public JsonArray(params JsonNode?[] items) : base(null) { InitializeFrom(items); }

        internal JsonArray(JsonElement element, JsonNodeOptions? options) : base(options)
        {
            _element = element;
            _hasElement = true;
        }

        private void InitializeFrom(JsonNode?[] items)
        {
            var list = new List<JsonNode?>(items);
            for (int i = 0; i < list.Count; i++)
                list[i]?.AssignParent(this);
            _list = list;
        }

        /// <summary>A JsonArray of <paramref name="element"/>, which must be an array (or null).</summary>
        public static JsonArray? Create(JsonElement element, JsonNodeOptions? options = null) => element.ValueKind switch
        {
            JsonValueKind.Null => null,
            JsonValueKind.Array => new JsonArray(element, options),
            _ => throw new InvalidOperationException("The element must be of type 'Array'"),
        };

        internal override bool TryGetUnderlyingElement(out JsonElement element)
        {
            element = _element;
            return _hasElement && _list == null;
        }

        private List<JsonNode?> List
        {
            get
            {
                if (_list != null)
                    return _list;
                var list = new List<JsonNode?>();
                if (_hasElement)
                {
                    foreach (JsonElement element in _element.EnumerateArray())
                    {
                        JsonNode? node = CreateNode(element, Options);
                        node?.AssignParent(this);
                        list.Add(node);
                    }
                    _hasElement = false;
                }
                _list = list;
                return list;
            }
        }

        public int Count => List.Count;

        public void Add(JsonNode? item)
        {
            item?.AssignParent(this);
            List.Add(item);
        }

        /// <summary>Adds <paramref name="value"/>: a JsonNode, a JsonElement, or a type JsonValue.Create takes.</summary>
        public void Add<T>(T value) => Add(ConvertFromValue(value, Options));

        public void Clear()
        {
            if (_list == null)
            {
                _hasElement = false;
                return;
            }
            for (int i = 0; i < _list.Count; i++)
                if (_list[i] is JsonNode node)
                    node.Parent = null;
            _list.Clear();
        }

        public bool Contains(JsonNode? item) => List.Contains(item);
        public int IndexOf(JsonNode? item) => List.IndexOf(item);

        public void Insert(int index, JsonNode? item)
        {
            item?.AssignParent(this);
            List.Insert(index, item);
        }

        public bool Remove(JsonNode? item)
        {
            if (List.Remove(item))
            {
                if (item != null)
                    item.Parent = null;
                return true;
            }
            return false;
        }

        public void RemoveAt(int index)
        {
            JsonNode? item = List[index];
            List.RemoveAt(index);
            if (item != null)
                item.Parent = null;
        }

        public int RemoveAll(Func<JsonNode?, bool> match)
        {
            if (match == null)
                throw new ArgumentNullException(nameof(match));
            return List.RemoveAll(node =>
            {
                if (!match(node))
                    return false;
                if (node != null)
                    node.Parent = null;
                return true;
            });
        }

        public void RemoveRange(int index, int count)
        {
            // .NET's message, unformatted as it is there.
            if (index < 0)
                throw new ArgumentOutOfRangeException(nameof(index), "{0} ('{1}') must be a non-negative value.");
            if (count < 0)
                throw new ArgumentOutOfRangeException(nameof(count), "{0} ('{1}') must be a non-negative value.");
            List<JsonNode?> list = List;
            if (list.Count - index < count)
                throw new ArgumentException("Offset and length were out of bounds for the array or count is greater than the number of elements from index to the end of the source collection.");
            for (int i = 0; i < count; i++)
                if (list[index + i] is JsonNode node)
                    node.Parent = null;
            if (count > 0)
                list.RemoveRange(index, count);
        }

        /// <summary>Every element as <typeparamref name="T"/> (a null one as default).</summary>
        public IEnumerable<T?> GetValues<T>()
        {
            foreach (JsonNode? item in List)
            {
                // A null element as a value type: .NET unboxes null, which throws.
                if (item is null && (object?)default(T) != null)
                    throw new NullReferenceException();
                yield return item is null ? default : item.GetValue<T>();
            }
        }

        void ICollection<JsonNode?>.CopyTo(JsonNode?[] array, int index) => List.CopyTo(array, index);
        bool ICollection<JsonNode?>.IsReadOnly => false;
        public IEnumerator<JsonNode?> GetEnumerator() => List.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => List.GetEnumerator();

        JsonNode? IList<JsonNode?>.this[int index]
        {
            get => GetItem(index);
            set => SetItem(index, value);
        }

        internal JsonNode? GetItem(int index) => List[index];

        internal void SetItem(int index, JsonNode? value)
        {
            value?.AssignParent(this);
            JsonNode? old = List[index];
            if (old != null)
                old.Parent = null;
            List[index] = value;
        }

        internal int GetElementIndex(JsonNode? node) => List.IndexOf(node);

        internal override void GetPath(StringBuilder path, JsonNode? child)
        {
            Parent?.GetPath(path, this);
            if (child != null)
                path.Append('[').Append(((uint)List.IndexOf(child)).ToString()).Append(']');
        }

        internal override JsonNode DeepCloneCore()
        {
            if (_list == null)
                return _hasElement ? new JsonArray(_element.Clone(), Options) : new JsonArray(Options);
            var copy = new JsonArray(Options);
            copy._list = new List<JsonNode?>(_list.Count);
            for (int i = 0; i < _list.Count; i++)
                copy.Add(_list[i]?.DeepCloneCore());
            return copy;
        }

        private protected override JsonValueKind GetValueKindCore() => JsonValueKind.Array;

        internal override bool DeepEqualsCore(JsonNode? node)
        {
            switch (node)
            {
                case JsonObject:
                    return false;
                case JsonValue value:
                    return value.DeepEqualsCore(this);
                case JsonArray other:
                    List<JsonNode?> mine = List, theirs = other.List;
                    if (mine.Count != theirs.Count)
                        return false;
                    for (int i = 0; i < mine.Count; i++)
                        if (!DeepEquals(mine[i], theirs[i]))
                            return false;
                    return true;
            }
            return false;
        }

        public override void WriteTo(Utf8JsonWriter writer, JsonSerializerOptions? options = null)
        {
            if (writer == null)
                throw new ArgumentNullException(nameof(writer));
            if (_list == null && _hasElement)
            {
                _element.WriteTo(writer);
                return;
            }
            writer.WriteStartArray();
            foreach (JsonNode? element in List)
            {
                if (element == null)
                    writer.WriteNullValue();
                else
                    element.WriteTo(writer, options);
            }
            writer.WriteEndArray();
        }
    }
}
