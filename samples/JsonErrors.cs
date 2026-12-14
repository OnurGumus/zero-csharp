// Test: what lib/Json.cs throws, caught with Catch.Run: text that isn't JSON
// (JsonException, with .NET's message and where: line and byte position),
// values asked for as what they aren't, and writer calls that would make
// the output not JSON. Every expected message is .NET 10's (on .NET the
// reader's exception is JsonReaderException, an internal subclass of
// JsonException). Not on WebAssembly: Catch.Run can't jump back there.
// Exit code = number of failed checks.
// Build: ./build.sh JsonErrors

using System;
using System.Buffers;
using System.Text;
using System.Text.Json;

namespace JsonErrorsSample;

public static class Program
{
    static int s_failures;
    static int s_sectionChecks;
    static int s_sectionFailures;

    static void Section(string section)
    {
        Console.WriteLine($"{(s_sectionFailures == 0 ? "PASS" : "FAIL")} {section} ({s_sectionChecks} checks)");
        s_sectionChecks = 0;
        s_sectionFailures = 0;
    }

    static void Check(string name, bool ok)
    {
        s_sectionChecks++;
        if (!ok)
        {
            s_failures++;
            s_sectionFailures++;
            Console.WriteLine($"  FAIL: {name}");
        }
    }

    // Reads all of text; the JsonException's message, or "ok".
    static string ReadAll(string text, JsonReaderOptions options = default)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        Exception? error = Catch.Run(() =>
        {
            var reader = new Utf8JsonReader(bytes, options);
            while (reader.Read()) { }
        });
        return error == null ? "ok" : error is JsonException ? error.Message : "not a JsonException: " + error.Message;
    }

    static void Reads(string text, string expected, JsonReaderOptions options = default)
    {
        string got = ReadAll(text, options);
        Check($"{text}: expected {expected}, got {got}", got == expected);
    }

    // Reads text's first token and does something with it: the exception's
    // type and message.
    static string First(string text, Action<byte[]> act)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        Exception? error = Catch.Run(() => act(bytes));
        return error == null ? "ok" : Kind(error) + ": " + error.Message;
    }

    // The exception's type, by name (zero mode has no reflection). On .NET a
    // reader's JsonException is a JsonReaderException, which this names as its base.
    static string Kind(Exception e) =>
        e is JsonException ? "JsonException"
        : e is FormatException ? "FormatException"
        : e is System.Collections.Generic.KeyNotFoundException ? "KeyNotFoundException"
        : e is IndexOutOfRangeException ? "IndexOutOfRangeException"
        : e is ObjectDisposedException ? "ObjectDisposedException"
        : e is ArgumentOutOfRangeException ? "ArgumentOutOfRangeException"
        : e is ArgumentException ? "ArgumentException"
        : e is InvalidOperationException ? "InvalidOperationException"
        : "Exception";

    static void Same(string name, string expected, string got) =>
        Check($"{name}: expected {expected}, got {got}", expected == got);

    // A writer's call: the exception's type and message.
    static string Writes(Action<Utf8JsonWriter> calls, JsonWriterOptions options = default)
    {
        var output = new ArrayBufferWriter<byte>();
        var writer = new Utf8JsonWriter(output, options);
        Exception? error = Catch.Run(() => calls(writer));
        return error == null ? "ok" : Kind(error) + ": " + error.Message;
    }

    public static int Main()
    {
        Example();
        Reader();
        Values();
        Writer();
        Documents();
        Nodes();
        return s_failures;
    }

    // What a JsonDocument throws: text it can't read, and values asked for as what they aren't.
    static string Doc(string text, Action<JsonElement> act)
    {
        Exception? error = Catch.Run(() =>
        {
            using JsonDocument document = JsonDocument.Parse(text);
            act(document.RootElement);
        });
        return error == null ? "ok" : Kind(error) + ": " + error.Message;
    }

    // What JsonNode throws: values asked for as what they aren't, a node put in two places, duplicate names.
    static string Node(Action act)
    {
        Exception? error = Catch.Run(act);
        return error == null ? "ok" : Kind(error) + ": " + error.Message;
    }

    static void Nodes()
    {
        Same("parsed number as a string", "InvalidOperationException: An element of type 'Number' cannot be converted to a 'System.String'.",
            Node(() => System.Text.Json.Nodes.JsonNode.Parse("5")!.GetValue<string>()));
        Same("made int as a long", "InvalidOperationException: A value of type 'System.Int32' cannot be converted to a 'System.Int64'.",
            Node(() => System.Text.Json.Nodes.JsonValue.Create(5).GetValue<long>()));
        Same("object as a value", "InvalidOperationException: The node must be of type 'JsonValue'.",
            Node(() => System.Text.Json.Nodes.JsonNode.Parse("{}")!.GetValue<int>()));
        Same("array as an object", "InvalidOperationException: The node must be of type 'JsonObject'.",
            Node(() => System.Text.Json.Nodes.JsonNode.Parse("[]")!["a"] = 1));
        Same("value by index", "InvalidOperationException: The node must be of type 'JsonArray, JsonObject'.",
            Node(() => { var n = System.Text.Json.Nodes.JsonNode.Parse("1")![0]; }));
        Same("two parents", "InvalidOperationException: The node already has a parent.",
            Node(() =>
            {
                var shared = System.Text.Json.Nodes.JsonValue.Create(1);
                var a = new System.Text.Json.Nodes.JsonArray(shared);
                var b = new System.Text.Json.Nodes.JsonArray(shared);
            }));
        Same("a cycle", "InvalidOperationException: A node cycle was detected.",
            Node(() => { var a = new System.Text.Json.Nodes.JsonArray(); a.Add(a); }));
        Same("duplicate name", "ArgumentException: An item with the same key has already been added. Key: a (Parameter 'key')",
            Node(() => new System.Text.Json.Nodes.JsonObject { ["a"] = 1 }.Add("a", 2)));
        Same("duplicate name in the text", "ArgumentException: An item with the same key has already been added. Key: a (Parameter 'key')",
            Node(() => { var n = System.Text.Json.Nodes.JsonNode.Parse("{\"a\":1,\"a\":2}")!["a"]; }));
        Same("past the end", "ArgumentOutOfRangeException: Index was out of range. Must be non-negative and less than the size of the collection. (Parameter 'index')",
            Node(() => { var n = new System.Text.Json.Nodes.JsonArray(1)[3]; }));
        Same("no parent object", "InvalidOperationException: The node must have a parent node of type 'JsonObject'.",
            Node(() => System.Text.Json.Nodes.JsonValue.Create(1).GetPropertyName()));
        Same("text that isn't JSON", "JsonException: '}' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 6.",
            Node(() => System.Text.Json.Nodes.JsonNode.Parse("{\"a\": }")));
        Section("nodes");
    }

    static void Documents()
    {
        Same("trailing comma", "JsonException: The JSON object contains a trailing comma at the end which is not supported in this mode. Change the reader options. LineNumber: 0 | BytePositionInLine: 7.",
            Doc("{\"a\":1,}", _ => { }));
        Same("nothing", "JsonException: The input does not contain any JSON tokens. Expected the input to start with a valid JSON token, when isFinalBlock is true. LineNumber: 0 | BytePositionInLine: 0.",
            Doc("", _ => { }));
        Same("two values", "JsonException: '2' is invalid after a single JSON value. Expected end of data. LineNumber: 0 | BytePositionInLine: 2.",
            Doc("1 2", _ => { }));
        Same("no such property", "KeyNotFoundException: The given key 'x' was not present in the dictionary.",
            Doc("{\"a\":1}", e => e.GetProperty("x")));
        Same("an object as a string", "InvalidOperationException: The requested operation requires an element of type 'String', but the target element has type 'Object'.",
            Doc("{}", e => e.GetString()));
        Same("a number as an array", "InvalidOperationException: The requested operation requires an element of type 'Array', but the target element has type 'Number'.",
            Doc("5", e => e.GetArrayLength()));
        Same("past the end", "IndexOutOfRangeException: Index was outside the bounds of the array.",
            Doc("[1,2]", e => { JsonElement third = e[2]; }));
        Same("not an int", "FormatException: One of the identified items was in an invalid format.",
            Doc("1.5", e => e.GetInt32()));
        Same("a default element", "InvalidOperationException: Operation is not valid due to the current state of the object.",
            Doc("1", e => default(JsonElement).GetRawText()));
        JsonElement stale = default;
        Same("after Dispose", "ObjectDisposedException: Cannot access a disposed object.\nObject name: 'JsonDocument'.",
            Doc("[1]", e => { stale = e; }) == "ok" ? Doc("2", _ => stale.GetArrayLength()) : "the first Parse failed");
        Same("comments kept", "ArgumentOutOfRangeException: Comments cannot be stored in a JsonDocument, only the Skip and Disallow comment handling modes are supported. (Parameter 'value')",
            Doc("1", _ => new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Allow }));
        Section("documents");
    }

    // The example of docs/how-to/text/read-and-write-json.md.
    static void Example()
    {
        // docs:catch
        byte[] broken = Encoding.UTF8.GetBytes("[1,\n 2,\n x]");
        Exception? error = Catch.Run(() =>
        {
            var reader = new Utf8JsonReader(broken);
            while (reader.Read()) { }
        });
        if (error is JsonException json)
            Console.WriteLine(json.Message);
        // docs:end
    }

    static void Reader()
    {
        Reads("{\"a\":1,}", "The JSON object contains a trailing comma at the end which is not supported in this mode. Change the reader options. LineNumber: 0 | BytePositionInLine: 7.");
        Reads("[1,]", "The JSON array contains a trailing comma at the end which is not supported in this mode. Change the reader options. LineNumber: 0 | BytePositionInLine: 3.");
        Reads("[1,2", "'2' is an invalid end of a number. Expected a delimiter. LineNumber: 0 | BytePositionInLine: 4.");
        Reads("[true", "Expected depth to be zero at the end of the JSON payload. There is an open JSON object or array that should be closed. LineNumber: 0 | BytePositionInLine: 5.");
        Reads("tru", "'tru' is an invalid JSON literal. Expected the literal 'true'. LineNumber: 0 | BytePositionInLine: 3.");
        Reads("{\"a\" 1}", "'1' is invalid after a property name. Expected a ':'. LineNumber: 0 | BytePositionInLine: 5.");
        Reads("[01]", "Invalid leading zero before '1'. LineNumber: 0 | BytePositionInLine: 2.");
        Reads("\"ab\\x\"", "'x' is an invalid escapable character within a JSON string. The string should be correctly escaped. LineNumber: 0 | BytePositionInLine: 4.");
        Reads("\"\\u12g4\"", "'g' is not a hex digit following '\\u' within a JSON string. The string should be correctly escaped. LineNumber: 0 | BytePositionInLine: 5.");
        Reads("\"a\u0001\"", "'0x01' is invalid within a JSON string. The string should be correctly escaped. LineNumber: 0 | BytePositionInLine: 2.");
        Reads("\"abc", "Expected end of string, but instead reached end of data. LineNumber: 0 | BytePositionInLine: 4.");
        Reads("  ", "The input does not contain any JSON tokens. Expected the input to start with a valid JSON token, when isFinalBlock is true. LineNumber: 0 | BytePositionInLine: 2.");
        Reads("[1]x", "'x' is invalid after a single JSON value. Expected end of data. LineNumber: 0 | BytePositionInLine: 3.");
        Reads("[1.]", "']' is invalid within a number, immediately after a decimal point ('.'). Expected a digit ('0'-'9'). LineNumber: 0 | BytePositionInLine: 3.");
        Reads("1.5x", "'x' is an invalid end of a number. Expected 'E' or 'e'. LineNumber: 0 | BytePositionInLine: 3.");
        Reads("-x", "'x' is invalid within a number, immediately after a sign character ('+' or '-'). Expected a digit ('0'-'9'). LineNumber: 0 | BytePositionInLine: 1.");
        Reads("{,}", "',' is an invalid start of a property name. Expected a '\"'. LineNumber: 0 | BytePositionInLine: 1.");
        Reads("{\"a\":}", "'}' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 5.");
        Reads("[1}", "'}' is invalid without a matching open. LineNumber: 0 | BytePositionInLine: 2.");
        Reads("[1 2]", "'2' is invalid after a value. Expected either ',', '}', or ']'. LineNumber: 0 | BytePositionInLine: 3.");
        Reads("[1,\n 2,\n x]", "'x' is an invalid start of a value. LineNumber: 2 | BytePositionInLine: 1.");
        Reads("{\"a\"", "Expected a value, but instead reached end of data. LineNumber: 0 | BytePositionInLine: 4.");
        Reads("[1, ", "Expected start of a property name or value, but instead reached end of data. LineNumber: 0 | BytePositionInLine: 4.");
        Reads("\uFEFF[1]", "'0xEF' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 0.");
        Reads("[1]//c", "'/' is invalid after a single JSON value. Expected end of data. LineNumber: 0 | BytePositionInLine: 3.");
        Reads("[1]/*c", "Expected end of comment, but instead reached end of data. LineNumber: 0 | BytePositionInLine: 3.", new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip });
        // A second comma after a comment: the usual message, not the one for a
        // comma right after a comment.
        var allow = new JsonReaderOptions { CommentHandling = JsonCommentHandling.Allow };
        Reads("[{}/*c*/,,1]", "',' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 9.", allow);
        Reads("{\"a\":1/*c*/,,\"b\":2}", "',' is an invalid start of a property name. Expected a '\"'. LineNumber: 0 | BytePositionInLine: 12.", allow);
        Reads(new string('[', 65), "The maximum configured depth of 64 has been exceeded. Cannot read next JSON array. LineNumber: 0 | BytePositionInLine: 64.");
        Reads("[{}]", "The maximum configured depth of 1 has been exceeded. Cannot read next JSON object. LineNumber: 0 | BytePositionInLine: 1.", new JsonReaderOptions { MaxDepth = 1 });

        string where = First("[\n  1,\n  x]", bytes =>
        {
            Exception? error = Catch.Run(() => { var r = new Utf8JsonReader(bytes); while (r.Read()) { } });
            var json = (JsonException)error!;
            throw new InvalidOperationException(json.LineNumber!.Value.ToString() + " " + json.BytePositionInLine!.Value.ToString() + " " + (json.Path == null ? "True" : "False"));
        });
        Same("LineNumber and BytePositionInLine", "InvalidOperationException: 2 2 True", where);
        Section("reading text that isn't JSON");
    }

    static void Values()
    {
        Same("a string as a number", "InvalidOperationException: Cannot get the value of a token type 'String' as a number.",
            First("\"x\"", b => { var r = new Utf8JsonReader(b); r.Read(); r.GetInt32(); }));
        Same("1.5 as an int", "FormatException: Either the JSON value is not in a supported format, or is out of bounds for the Int32 type.",
            First("1.5", b => { var r = new Utf8JsonReader(b); r.Read(); r.GetInt32(); }));
        Same("too big for a byte", "FormatException: Either the JSON value is not in a supported format, or is out of bounds for the Byte type.",
            First("256", b => { var r = new Utf8JsonReader(b); r.Read(); r.GetByte(); }));
        Same("a number as a string", "InvalidOperationException: Cannot get the value of a token type 'Number' as a string.",
            First("1", b => { var r = new Utf8JsonReader(b); r.Read(); r.GetString(); }));
        Same("a number as a boolean", "InvalidOperationException: Cannot get the value of a token type 'Number' as a boolean.",
            First("1", b => { var r = new Utf8JsonReader(b); r.Read(); r.GetBoolean(); }));
        Same("true compared to text", "InvalidOperationException: Cannot compare the value of a token type 'True' to text.",
            First("true", b => { var r = new Utf8JsonReader(b); r.Read(); r.ValueTextEquals("true"); }));
        Same("not Base64", "FormatException: Cannot decode JSON text that is not encoded as valid Base64 to bytes.",
            First("\"*\"", b => { var r = new Utf8JsonReader(b); r.Read(); r.GetBytesFromBase64(); }));
        Same("not a Guid", "FormatException: The JSON value is not in a supported Guid format.",
            First("\"{ca761232-ed42-11ce-bacd-00aa0057b223}\"", b => { var r = new Utf8JsonReader(b); r.Read(); r.GetGuid(); }));
        Same("not a date", "FormatException: The JSON value is not in a supported DateTime format.",
            First("\"2026-02-30\"", b => { var r = new Utf8JsonReader(b); r.Read(); r.GetDateTime(); }));
        Same("not a date with an offset", "FormatException: The JSON value is not in a supported DateTimeOffset format.",
            First("\"2026-12-01T09:30+15:00\"", b => { var r = new Utf8JsonReader(b); r.Read(); r.GetDateTimeOffset(); }));
        Same("a number as a Guid", "InvalidOperationException: Cannot get the value of a token type 'Number' as a string.",
            First("1", b => { var r = new Utf8JsonReader(b); r.Read(); r.GetGuid(); }));
        Same("a lone escaped surrogate", "InvalidOperationException: Cannot read incomplete UTF-16 JSON text as string with missing low surrogate.",
            First("\"\\ud800\"", b => { var r = new Utf8JsonReader(b); r.Read(); r.GetString(); }));
        Same("a lone low surrogate", "InvalidOperationException: Cannot read invalid UTF-16 JSON text as string. Invalid surrogate value: '0xDC00'.",
            First("\"\\udc00\"", b => { var r = new Utf8JsonReader(b); r.Read(); r.GetString(); }));
        Same("bytes that aren't UTF-8", "InvalidOperationException: Cannot transcode invalid UTF-8 JSON text to UTF-16 string.",
            First("\"a\u00FF\"", b => { b[2] = 0xFF; b[3] = (byte)'"'; var r = new Utf8JsonReader(new ReadOnlySpan<byte>(b, 0, 4)); r.Read(); r.GetString(); }));
        Same("too little room", "ArgumentException: The output char buffer is too small to contain the decoded characters, encoding codepage '65001' and fallback 'System.Text.DecoderExceptionFallback'. (Parameter 'chars')",
            First("\"abcdef\"", b => { var r = new Utf8JsonReader(b); r.Read(); Span<char> two = stackalloc char[2]; r.CopyString(two); }));
        Section("values asked for as what they aren't");
    }

    static void Writer()
    {
        Same("a value in an object with no name", "InvalidOperationException: Cannot write a JSON value within an object without a property name. Current token type is 'StartObject'.",
            Writes(w => { w.WriteStartObject(); w.WriteNumberValue(1); }));
        Same("an object in an object with no name", "InvalidOperationException: Cannot write the start of an object or array without a property name. Current token type is 'StartObject'.",
            Writes(w => { w.WriteStartObject(); w.WriteStartArray(); }));
        Same("a second value", "InvalidOperationException: Cannot write a JSON value after a single JSON value or outside of an existing closed object/array. Current token type is 'Number'.",
            Writes(w => { w.WriteNumberValue(1); w.WriteNumberValue(2); }));
        Same("a second object", "InvalidOperationException: Cannot write the start of an object/array after a single JSON value or outside of an existing closed object/array. Current token type is 'EndObject'.",
            Writes(w => { w.WriteStartObject(); w.WriteEndObject(); w.WriteStartObject(); }));
        Same("an unmatched end", "InvalidOperationException: ']' is invalid without a matching open.",
            Writes(w => { w.WriteStartObject(); w.WriteEndArray(); }));
        Same("an end after a name", "InvalidOperationException: '}' is invalid following a property name.",
            Writes(w => { w.WriteStartObject(); w.WritePropertyName("x"); w.WriteEndObject(); }));
        Same("a name in an array", "InvalidOperationException: Cannot write a JSON property within an array or as the first JSON token. Current token type is 'StartArray'.",
            Writes(w => { w.WriteStartArray(); w.WritePropertyName("x"); }));
        Same("two names", "InvalidOperationException: Cannot write a JSON property name following another property name. A JSON value is missing.",
            Writes(w => { w.WriteStartObject(); w.WritePropertyName("x"); w.WritePropertyName("y"); }));
        Same("too deep", "InvalidOperationException: CurrentDepth (2) is equal to or larger than the maximum allowed depth of 2. Cannot write the next JSON object or array.",
            Writes(w => { w.WriteStartArray(); w.WriteStartArray(); w.WriteStartArray(); }, new JsonWriterOptions { MaxDepth = 2 }));
        Same("infinity", "ArgumentException: .NET number values such as positive and negative infinity cannot be written as valid JSON. To make it work when using 'JsonSerializer', consider specifying 'JsonNumberHandling.AllowNamedFloatingPointLiterals' (see https://learn.microsoft.com/dotnet/api/system.text.json.serialization.jsonnumberhandling).",
            Writes(w => w.WriteNumberValue(double.PositiveInfinity)));
        Same("raw text that isn't JSON", "JsonException: '}' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 0.",
            Writes(w => w.WriteRawValue("}")));
        Same("a comment that ends itself", "ArgumentException: Cannot write a comment value which contains the end of comment delimiter.",
            Writes(w => w.WriteCommentValue("a */ b")));
        Section("writing what wouldn't be JSON");
    }
}
