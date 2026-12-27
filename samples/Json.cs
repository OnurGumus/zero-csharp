// Test: JSON with .NET's System.Text.Json reader and writer (lib/Json.cs):
// what Utf8JsonWriter writes (minified and indented, the two encoders'
// escaping, numbers, Base64, comments, raw values, to a Stream), and what
// Utf8JsonReader reads (tokens, depths and positions, strings with escapes,
// numbers of every type, Skip, comments, trailing commas). Every expected
// value is what .NET 10 gives; scripts/json-check compares the code with
// .NET's over millions of random calls and documents, and this checks it
// compiled into a program, on each target. JsonErrors checks the exceptions.
// Exit code = number of failed checks.
// Build: ./build.sh Json

using System;
using System.Buffers;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace JsonSample;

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

    static void Same(string name, string expected, string? actual) =>
        Check($"{name}: expected {expected}, got {actual}", expected == actual);

    // What a writer wrote, as text.
    static string Written(ArrayBufferWriter<byte> output) => Encoding.UTF8.GetString(output.WrittenSpan);

    public static int Main()
    {
        Examples();
        Writing();
        Escaping();
        Numbers();
        Extras();
        Reading();
        ReadingValues();
        ReadingOptions();
        RoundTrip();
        Guids();
        Dates();
        return s_failures;
    }

    // docs:free
    static void PrintPerson(Arena work, string name, int born)
    {
        Arena.ObjectScope scope;
        // SAFETY: nothing made in the block is used after it.
        unsafe { scope = work.OpenObjectScope(); }
        using (scope)
        {
            var output = new ArrayBufferWriter<byte>();
            using (var json = new Utf8JsonWriter(output))
            {
                json.WriteStartObject();
                json.WriteString("name", name);
                json.WriteNumber("born", born);
                json.WriteEndObject();
            }
            Console.WriteLine(Encoding.UTF8.GetString(output.WrittenSpan));
        }   // the buffer, the writer and the text are freed here
    }
    // docs:end

    // docs:born
    static int BornIn(ReadOnlySpan<byte> document)
    {
        var reader = new Utf8JsonReader(document);
        while (reader.Read())
        {
            if (reader.TokenType != JsonTokenType.PropertyName)
                continue;
            if (reader.ValueTextEquals("born"))
            {
                reader.Read();
                return reader.GetInt32();
            }
            reader.Skip();  // another property: not into its value
        }
        return 0;
    }
    // docs:end

    // The examples of docs/guides/formats/read-and-write-json.md.
    static void Examples()
    {
        // docs:write
        var output = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(output))
        {
            json.WriteStartObject();
            json.WriteString("name", "Ada");
            json.WriteNumber("born", 1815);
            json.WriteStartArray("tags");
            json.WriteStringValue("math");
            json.WriteStringValue("poetry");
            json.WriteEndArray();
            json.WriteEndObject();
        } // Dispose hands the text to output
        Console.WriteLine(Encoding.UTF8.GetString(output.WrittenSpan));
        // docs:end

        // docs:free-use
        Arena work = Arena.Create(4096);
        PrintPerson(work, "Ada", 1815);
        PrintPerson(work, "Alan", 1912);
        // docs:end

        // docs:options
        var pretty = new JsonWriterOptions { Indented = true, NewLine = "\n" };
        var relaxed = new JsonWriterOptions
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
        foreach (JsonWriterOptions options in new[] { pretty, relaxed })
        {
            var text = new ArrayBufferWriter<byte>();
            using (var json = new Utf8JsonWriter(text, options))
            {
                json.WriteStartObject();
                json.WriteString("note", "say \"hi\" <b>");
                json.WriteNumber("ratio", 0.5);
                json.WriteEndObject();
            }
            Console.WriteLine(Encoding.UTF8.GetString(text.WrittenSpan));
        }
        // docs:end

        // docs:read
        byte[] document = Encoding.UTF8.GetBytes(
            "{\"name\":\"Ada\",\"born\":1815,\"tags\":[\"math\",\"poetry\"]}");
        var reader = new Utf8JsonReader(document);
        while (reader.Read())
        {
            if (reader.TokenType != JsonTokenType.PropertyName)
                continue;
            if (reader.ValueTextEquals("name"))
            {
                reader.Read();
                Console.WriteLine($"name: {reader.GetString()}");
            }
            else if (reader.ValueTextEquals("born"))
            {
                reader.Read();
                Console.WriteLine($"born: {reader.GetInt32()}");
            }
            else
            {
                reader.Skip(); // to the end of the value: here, the array
            }
        }
        // docs:end

        // docs:born-use
        Console.WriteLine(BornIn("{\"name\":\"Alan\",\"born\":1912}"u8));
        // docs:end
        Console.WriteLine(BornIn("{\"father\":{\"born\":1788},\"born\":1815}"u8));
    }

    static void Writing()
    {
        var output = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(output))
        {
            json.WriteStartObject();
            json.WriteString("name", "Ada");
            json.WriteNumber("born", 1815);
            json.WriteStartArray("tags");
            json.WriteStringValue("math");
            json.WriteStringValue("poet"u8);
            json.WriteEndArray();
            json.WriteBoolean("alive", false);
            json.WriteNull("spouse");
            json.WriteNumber("ratio", 0.5);
            json.WriteStartObject("empty");
            json.WriteEndObject();
            json.WriteEndObject();
            Check("nothing reaches the output before Flush", output.WrittenCount == 0 && json.BytesPending > 0);
            Check("depth 0 at the end", json.CurrentDepth == 0);
        }
        Same("minified", "{\"name\":\"Ada\",\"born\":1815,\"tags\":[\"math\",\"poet\"],\"alive\":false,\"spouse\":null,\"ratio\":0.5,\"empty\":{}}", Written(output));

        output = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(output, new JsonWriterOptions { Indented = true, NewLine = "\n" }))
        {
            json.WriteStartObject();
            json.WriteString("a", "x");
            json.WriteStartArray("list");
            json.WriteNumberValue(1);
            json.WriteStartObject();
            json.WriteEndObject();
            json.WriteStartArray();
            json.WriteEndArray();
            json.WriteStartObject();
            json.WriteNumber("z", 2);
            json.WriteEndObject();
            json.WriteEndArray();
            json.WriteEndObject();
        }
        Same("indented", "{\n  \"a\": \"x\",\n  \"list\": [\n    1,\n    {},\n    [],\n    {\n      \"z\": 2\n    }\n  ]\n}", Written(output));

        output = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(output, new JsonWriterOptions { Indented = true, NewLine = "\r\n", IndentCharacter = '\t', IndentSize = 1 }))
        {
            json.WriteStartArray();
            json.WriteNumberValue(1);
            json.WriteNumberValue(2);
            json.WriteEndArray();
        }
        Same("tabs and CRLF", "[\r\n\t1,\r\n\t2\r\n]", Written(output));

        // Depth, and the writer's checks with SkipValidation off (the default)
        // are in JsonErrors; with it on, what's asked is written.
        output = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(output, new JsonWriterOptions { SkipValidation = true }))
        {
            json.WritePropertyName("a");
            json.WriteNumberValue(1);
            json.WriteNumberValue(2);
            json.WriteEndArray();
        }
        Same("SkipValidation", "\"a\":1,2]", Written(output));
        Section("Utf8JsonWriter");
    }

    static void Escaping()
    {
        string text = "a\"<>&'+`\\/\n\t\u0001\u007F \u00E9\u2028\U0001F600";

        var output = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(output))
            json.WriteStringValue(text);
        Same("default encoder", "\"a\\u0022\\u003C\\u003E\\u0026\\u0027\\u002B\\u0060\\\\/\\n\\t\\u0001\\u007F \\u00E9\\u2028\\uD83D\\uDE00\"", Written(output));

        output = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(output, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            json.WriteStringValue(text);
        Same("relaxed encoder", "\"a\\\"<>&'+`\\\\/\\n\\t\\u0001\\u007F \u00E9\\u2028\\uD83D\\uDE00\"", Written(output));

        output = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(output))
        {
            json.WriteStartObject();
            json.WriteString("lone \uD800 surrogate", "x\uDC00y");
            json.WriteString("utf8 name"u8, "\u00E9"u8);
            json.WriteEndObject();
        }
        Same("lone surrogates, UTF-8 input", "{\"lone \\uFFFD surrogate\":\"x\\uFFFDy\",\"utf8 name\":\"\\u00E9\"}", Written(output));

        output = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(output))
        {
            json.WriteStartObject();
            json.WriteString(new byte[] { 0xE2, 0x82 }, new byte[] { 0xE0, 0x80, 0x80 });
            json.WriteEndObject();
        }
        Same("invalid UTF-8", "{\"\\uFFFD\":\"\\uFFFD\\uFFFD\\uFFFD\"}", Written(output));
        Section("escaping");
    }

    static void Numbers()
    {
        var output = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(output))
        {
            json.WriteStartArray();
            json.WriteNumberValue(1.0);
            json.WriteNumberValue(1e20);
            json.WriteNumberValue(1e-5);
            json.WriteNumberValue(1.23456789012345678e-7);
            json.WriteNumberValue(123456789012345680000.0);
            json.WriteNumberValue(5e-324);
            json.WriteNumberValue(-0.0);
            json.WriteNumberValue(0.1);
            json.WriteNumberValue(0.1f);
            json.WriteNumberValue(float.MaxValue);
            json.WriteNumberValue(ulong.MaxValue);
            json.WriteNumberValue(long.MinValue);
            json.WriteNumberValue(uint.MaxValue);
            json.WriteNumberValue(int.MinValue);
            json.WriteNumberValue(1.50m);
            json.WriteNumberValue(-1.0m);
            json.WriteNumberValue(0.000m);
            json.WriteEndArray();
        }
        Same("numbers", "[1,1E+20,1E-05,1.2345678901234568E-07,1.2345678901234568E+20,5E-324,-0,0.1,0.1,3.4028235E+38,18446744073709551615,-9223372036854775808,4294967295,-2147483648,1.50,-1.0,0.000]", Written(output));
        Section("numbers written");
    }

    static void Extras()
    {
        var output = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(output))
        {
            json.WriteStartObject();
            json.WriteBase64String("bytes", new byte[] { 1, 2, 3, 250, 251 });
            json.WriteCommentValue("note");
            json.WritePropertyName("raw");
            json.WriteRawValue("{ \"x\" : [1, 2] }");
            json.WriteEndObject();
        }
        Same("Base64, comment, raw", "{\"bytes\":\"AQID+vs=\"/*note*/,\"raw\":{ \"x\" : [1, 2] }}", Written(output));

        output = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(output, new JsonWriterOptions { Indented = true, NewLine = "\n" }))
        {
            json.WriteStartObject();
            json.WritePropertyName("a");
            json.WriteCommentValue("c");
            json.WriteNumberValue(1);
            json.WriteCommentValue("d");
            json.WriteEndObject();
        }
        Same("comments indented", "{\n  \"a\": \n  /*c*/1\n  /*d*/\n}", Written(output));

        var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream))
        {
            json.WriteStartArray();
            json.WriteStringValue("to a stream");
            json.Flush();
            Check("Flush hands it to the stream", stream.Length == 14 && json.BytesCommitted == 14 && json.BytesPending == 0);
            json.WriteEndArray();
        }
        Same("Stream", "[\"to a stream\"]", Encoding.UTF8.GetString(stream.ToArray()));

        output = new ArrayBufferWriter<byte>();
        var writer = new Utf8JsonWriter(output);
        writer.WriteNumberValue(1);
        writer.Reset();
        writer.WriteNumberValue(2);
        writer.Flush();
        Same("Reset drops what wasn't flushed", "2", Written(output));
        var second = new ArrayBufferWriter<byte>();
        writer.Reset(second);
        writer.WriteBooleanValue(true);
        writer.Dispose();
        Same("Reset to another output", "true", Written(second));
        Section("Base64, comments, raw, streams");
    }

    // A token type's name (an enum's ToString gives its number in zero mode,
    // which has no reflection).
    static string Name(JsonTokenType type) => type switch
    {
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
        JsonTokenType.Null => "Null",
        _ => "None",
    };

    static string Tokens(ReadOnlySpan<byte> text, JsonReaderOptions options = default)
    {
        var reader = new Utf8JsonReader(text, options);
        var b = new StringBuilder();
        while (reader.Read())
        {
            if (b.Length > 0)
                b.Append(' ');
            b.Append(Name(reader.TokenType)).Append('@').Append(reader.CurrentDepth.ToString());
        }
        return b.ToString();
    }

    static void Reading()
    {
        byte[] text = Encoding.UTF8.GetBytes("{\"a\": [1, {\"b\": true}], \"c\": null, \"d\": \"x\"}");
        Same("tokens", "StartObject@0 PropertyName@1 StartArray@1 Number@2 StartObject@2 PropertyName@3 True@3 EndObject@2 EndArray@1 PropertyName@1 Null@1 PropertyName@1 String@1 EndObject@0", Tokens(text));

        var reader = new Utf8JsonReader(text);
        reader.Read(); // {
        reader.Read(); // "a":
        Check("a property name", reader.TokenType == JsonTokenType.PropertyName && reader.ValueTextEquals("a") && reader.ValueTextEquals("a"u8) && !reader.ValueTextEquals("b"));
        Check("its colon is read with it", reader.TokenStartIndex == 1 && reader.BytesConsumed == 5);
        reader.Read(); // [
        reader.Skip();
        Check("Skip goes to the array's end", reader.TokenType == JsonTokenType.EndArray && reader.CurrentDepth == 1 && reader.BytesConsumed == 22);
        reader.Read();
        Same("then the next name", "c", reader.GetString());
        reader.Read();
        Check("null as a string is null", reader.GetString() == null);
        reader.Read();
        reader.Skip(); // on a property name: to its value
        Check("Skip on a name goes to its value", reader.TokenType == JsonTokenType.String && reader.GetString() == "x");
        Check("end", reader.Read() && reader.TokenType == JsonTokenType.EndObject && !reader.Read() && reader.BytesConsumed == text.Length);

        reader = new Utf8JsonReader("\"\\u00e9\\ud83d\\ude00\\/\\n\""u8);
        reader.Read();
        Check("escaped string: raw value span", reader.ValueIsEscaped && reader.ValueSpan.Length == 22);
        Same("escaped string", "\u00E9\U0001F600/\n", reader.GetString());
        Check("ValueTextEquals unescapes", reader.ValueTextEquals("\u00E9\U0001F600/\n"));
        Span<char> chars = stackalloc char[8];
        int count = reader.CopyString(chars);
        Check("CopyString to chars", count == 5 && chars.Slice(0, count).SequenceEqual("\u00E9\U0001F600/\n"));
        Span<byte> bytes = stackalloc byte[16];
        count = reader.CopyString(bytes);
        Check("CopyString to UTF-8", count == 8 && bytes.Slice(0, count).SequenceEqual("\u00E9\U0001F600/\n"u8));

        reader = new Utf8JsonReader("[\"AQID+vs=\", \"x y\"]"u8);
        reader.Read();
        reader.Read();
        byte[] decoded = reader.GetBytesFromBase64();
        Check("Base64", decoded.Length == 5 && decoded[3] == 250);
        reader.Read();
        Check("not Base64", !reader.TryGetBytesFromBase64(out _));

        reader = new Utf8JsonReader("{\"a\":1}"u8);
        int[] depths = new int[4];
        for (int i = 0; i < 4; i++)
        {
            reader.Read();
            depths[i] = reader.CurrentDepth;
        }
        Check("CurrentDepth of {, name, value, }", depths[0] == 0 && depths[1] == 1 && depths[2] == 1 && depths[3] == 0);
        Section("Utf8JsonReader");
    }

    static void ReadingValues()
    {
        var reader = new Utf8JsonReader("[42, -0, 1.5, 1e2, 99999999999, 18446744073709551615, 1e400, 1.50, 255, 256, -129, 0.1]"u8);
        reader.Read();
        reader.Read();
        Check("42", reader.GetInt32() == 42 && reader.GetByte() == 42 && reader.GetDouble() == 42 && reader.GetDecimal() == 42m);
        reader.Read();
        Check("-0: 0 as an int, -0 as a double, not unsigned", reader.GetInt32() == 0 && BitConverter.DoubleToInt64Bits(reader.GetDouble()) == long.MinValue && !reader.TryGetUInt64(out _) && !reader.TryGetByte(out _));
        reader.Read();
        Check("1.5: not an integer", !reader.TryGetInt32(out _) && !reader.TryGetInt64(out _) && reader.GetDouble() == 1.5 && reader.GetSingle() == 1.5f);
        reader.Read();
        Check("1e2: a decimal, not an integer", !reader.TryGetInt32(out _) && reader.GetDecimal() == 100m && reader.GetDouble() == 100);
        reader.Read();
        Check("99999999999: a long, not an int", !reader.TryGetInt32(out _) && reader.GetInt64() == 99999999999L && !reader.TryGetUInt32(out _));
        reader.Read();
        Check("ulong.MaxValue", reader.GetUInt64() == ulong.MaxValue && !reader.TryGetInt64(out _));
        reader.Read();
        Check("1e400: infinity", double.IsPositiveInfinity(reader.GetDouble()) && float.IsPositiveInfinity(reader.GetSingle()) && !reader.TryGetDecimal(out _));
        reader.Read();
        Same("1.50 keeps its scale", "1.50", reader.GetDecimal().ToString(System.Globalization.CultureInfo.InvariantCulture));
        reader.Read();
        Check("255 fits a byte", reader.GetByte() == 255 && !reader.TryGetSByte(out _));
        reader.Read();
        Check("256 doesn't", !reader.TryGetByte(out _) && reader.GetInt16() == 256 && reader.GetUInt16() == 256);
        reader.Read();
        Check("-129 isn't an sbyte", !reader.TryGetSByte(out _) && reader.GetInt16() == -129);
        reader.Read();
        Check("0.1", reader.GetDouble() == 0.1 && reader.GetSingle() == 0.1f && reader.GetDecimal() == 0.1m);

        reader = new Utf8JsonReader("[true, false]"u8);
        reader.Read();
        reader.Read();
        Check("true", reader.GetBoolean() && reader.ValueSpan.Length == 4);
        reader.Read();
        Check("false", !reader.GetBoolean());
        Section("values read");
    }

    static void ReadingOptions()
    {
        Same("comments skipped", "StartArray@0 Number@1 Number@1 EndArray@0",
            Tokens("/*x*/[1,/*y*/2]//z"u8, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip }));
        Same("comments as tokens", "Comment@0 StartArray@0 Number@1 Comment@1 Number@1 EndArray@0 Comment@0",
            Tokens("/*x*/[1,/*y*/2]//z"u8, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Allow }));

        var reader = new Utf8JsonReader("[1, // to the end\n2]"u8, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Allow });
        reader.Read();
        reader.Read();
        reader.Read();
        Check("a comment's text", reader.TokenType == JsonTokenType.Comment && reader.ValueSpan.SequenceEqual(" to the end"u8) && reader.BytesConsumed == 18);

        Same("trailing commas", "StartObject@0 PropertyName@1 StartArray@1 Number@2 EndArray@1 EndObject@0",
            Tokens("{\"a\": [1,],}"u8, new JsonReaderOptions { AllowTrailingCommas = true }));
        // After a property name, a comment, a comma and a comment, .NET takes
        // a value where a name would be, a string too.
        Same("a string after a comma and comments", "StartObject@0 PropertyName@1 Comment@1 Comment@1 String@1 PropertyName@1 Number@1 EndObject@0",
            Tokens("{\"a\":/*c*/,/*d*/\"b\",\"c\":1}"u8, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Allow }));
        Same("several values", "Number@0 StartArray@0 EndArray@0 String@0",
            Tokens("1 [] \"x\""u8, new JsonReaderOptions { AllowMultipleValues = true }));
        Same("deep within MaxDepth", "StartArray@0 StartArray@1 EndArray@1 EndArray@0",
            Tokens("[[]]"u8, new JsonReaderOptions { MaxDepth = 2 }));
        Section("reader options");
    }

    // What the writer writes, the reader reads back.
    static void RoundTrip()
    {
        var output = new ArrayBufferWriter<byte>();
        string[] strings = { "", "plain", "quote \" and \\", "\u00E9\u4E2D\U0001F600", "\u0000\u001F", "<script>" };
        using (var json = new Utf8JsonWriter(output))
        {
            json.WriteStartArray();
            foreach (string s in strings)
                json.WriteStringValue(s);
            json.WriteNumberValue(0.1 + 0.2);
            json.WriteNumberValue(-1.7976931348623157e308);
            json.WriteNumberValue(79228162514264337593543950335m);
            json.WriteEndArray();
        }
        var reader = new Utf8JsonReader(output.WrittenSpan);
        reader.Read();
        bool same = true;
        foreach (string s in strings)
        {
            reader.Read();
            same &= reader.GetString() == s;
        }
        Check("strings read back", same);
        reader.Read();
        Check("0.1 + 0.2 read back", reader.GetDouble() == 0.1 + 0.2);
        reader.Read();
        Check("-double.MaxValue read back", reader.GetDouble() == -1.7976931348623157e308);
        reader.Read();
        Check("decimal.MaxValue read back", reader.GetDecimal() == decimal.MaxValue);
        Check("the end", reader.Read() && reader.TokenType == JsonTokenType.EndArray && !reader.Read());
        Section("round trip");
    }

    // Guids as .NET writes and reads them: strings in the "D" format.
    static void Guids()
    {
        var id = new Guid("ca761232-ed42-11ce-bacd-00aa0057b223");
        var output = new ArrayBufferWriter<byte>();
        // docs:guids
        using (var json = new Utf8JsonWriter(output))
        {
            json.WriteStartObject();
            json.WriteString("id", id);
            json.WriteEndObject();
        }
        // {"id":"ca761232-ed42-11ce-bacd-00aa0057b223"}
        var reader = new Utf8JsonReader(output.WrittenSpan);
        reader.Read();
        reader.Read();
        reader.Read();
        Guid back = reader.GetGuid();
        // docs:end
        Same("written", "{\"id\":\"ca761232-ed42-11ce-bacd-00aa0057b223\"}", Encoding.UTF8.GetString(output.WrittenSpan));
        Check("read back", back == id);

        reader = new Utf8JsonReader("[\"CA761232-ED42-11CE-BACD-00AA0057B223\", "u8
            + "\"\\u0063a761232-ed42-11ce-bacd-00aa0057b223\", "u8
            + "\"{ca761232-ed42-11ce-bacd-00aa0057b223}\", \"ca761232ed4211cebacd00aa0057b223\"]"u8);
        reader.Read();
        reader.Read();
        Check("upper case", reader.GetGuid() == id);
        reader.Read();
        Check("escaped", reader.ValueIsEscaped && reader.GetGuid() == id);
        reader.Read();
        Check("only D: not B", !reader.TryGetGuid(out Guid none) && none == Guid.Empty);
        reader.Read();
        Check("only D: not N", !reader.TryGetGuid(out _));
        Section("Guids");
    }

    // Dates as .NET writes and reads them: ISO 8601 strings.
    static void Dates()
    {
        var output = new ArrayBufferWriter<byte>();
        // docs:dates
        using (var json = new Utf8JsonWriter(output))
        {
            json.WriteStartObject();
            json.WriteString("utc",
                new DateTime(2026, 12, 1, 9, 30, 0, DateTimeKind.Utc));
            json.WriteString("istanbul", new DateTimeOffset(
                2026, 12, 1, 12, 30, 0, 500, TimeSpan.FromHours(3)));
            json.WriteEndObject();
        }
        // {"utc":"2026-12-01T09:30:00Z",
        //  "istanbul":"2026-12-01T12:30:00.5+03:00"}
        var reader = new Utf8JsonReader(output.WrittenSpan);
        reader.Read();
        reader.Read();
        reader.Read();
        DateTime utc = reader.GetDateTime();             // Kind: Utc
        reader.Read();
        reader.Read();
        DateTimeOffset there = reader.GetDateTimeOffset(); // +03:00
        // docs:end
        Same("written", "{\"utc\":\"2026-12-01T09:30:00Z\",\"istanbul\":\"2026-12-01T12:30:00.5+03:00\"}",
            Encoding.UTF8.GetString(output.WrittenSpan));
        Check("read back", utc == new DateTime(2026, 12, 1, 9, 30, 0) && utc.Kind == DateTimeKind.Utc
            && there.Offset == TimeSpan.FromHours(3) && there.UtcDateTime == utc.AddMilliseconds(500));

        output = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(output))
        {
            json.WriteStartArray();
            json.WriteStringValue(new DateTime(638_000_000_001_234_567));
            json.WriteStringValue(new DateTime(2026, 12, 1));
            json.WriteEndArray();
        }
        Same("no kind, the fraction trimmed", "[\"2022-09-28T22:13:20.1234567\",\"2026-12-01T00:00:00\"]",
            Encoding.UTF8.GetString(output.WrittenSpan));

        reader = new Utf8JsonReader(Encoding.UTF8.GetBytes("[\"2026-12-01\", \"2026-12-01T09:30\", "
            + "\"2026-12-01T09:30:15.123456789Z\", \"2026-12-01T24:00\", \"2026-12-01T09:30:00-02:30\", "
            + "\"2026-02-29\", \"2026-12-01 09:30\"]"));
        reader.Read();
        reader.Read();
        Check("a date alone", reader.GetDateTime() == new DateTime(2026, 12, 1) && reader.GetDateTime().Kind == DateTimeKind.Unspecified);
        reader.Read();
        Check("no seconds", reader.GetDateTime() == new DateTime(2026, 12, 1, 9, 30, 0));
        reader.Read();
        Check("seven fraction digits kept", reader.GetDateTime().Ticks == new DateTime(2026, 12, 1, 9, 30, 15).Ticks + 1_234_567);
        reader.Read();
        Check("24:00 is the next day", reader.GetDateTime() == new DateTime(2026, 12, 2));
        reader.Read();
        // With an offset, a DateTime is that moment in local time.
        Check("an offset, as local time", reader.GetDateTime().Kind == DateTimeKind.Local
            && reader.GetDateTime().ToUniversalTime() == new DateTime(2026, 12, 1, 12, 0, 0)
            && reader.GetDateTimeOffset().Offset == new TimeSpan(-2, -30, 0));
        reader.Read();
        Check("no February 29th in 2026", !reader.TryGetDateTime(out DateTime none) && none == default && !reader.TryGetDateTimeOffset(out _));
        reader.Read();
        Check("a space isn't a T", !reader.TryGetDateTime(out _));

        // JSON preserves the UTC kind of an ISO timestamp ending in Z.
        string iso = "2026-12-01T09:30:00Z";
        var quoted = new Utf8JsonReader(
            Encoding.UTF8.GetBytes("\"" + iso + "\""));
        quoted.Read();
        bool ok = quoted.TryGetDateTime(out DateTime parsed); // 09:30 UTC
        Check("parsed through JSON", ok && parsed == new DateTime(2026, 12, 1, 9, 30, 0)
            && parsed.Kind == DateTimeKind.Utc);
        Section("dates");
    }
}
