// Test: JsonDocument, as .NET's System.Text.Json has it: a document read
// once, then looked at in any order. Properties by name, elements by index,
// objects and arrays one item at a time, values of every kind, the text as
// written, writing it out again, copies that outlive the document, and
// comparing two documents by what they mean. The expected output is .NET
// 11's; scripts/json-check compares far more against .NET over random
// documents. Build: ./build.sh JsonDocuments

using System;
using System.Buffers;
using System.Text;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace JsonDocumentsSample;

public static class Program
{
    // docs:kind
    static string Kind(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => "object",
        JsonValueKind.Array => $"array of {value.GetArrayLength()}",
        JsonValueKind.String => $"string \"{value.GetString()}\"",
        JsonValueKind.Number => $"number {value.GetRawText()}",
        JsonValueKind.True or JsonValueKind.False => "bool",
        _ => "null",
    };
    // docs:end

    // docs:free
    static string City(Arena work, string json)
    {
        Arena.ObjectScope scope;
        // SAFETY: only the copied string leaves the block.
        unsafe { scope = work.OpenObjectScope(); }
        using (scope)
        {
            using JsonDocument order = JsonDocument.Parse(json);
            JsonElement address = order.RootElement.GetProperty("address");
            return scope.CopyOut(address.GetProperty("city").GetString()!);
        }   // the document and its strings are freed here
    }
    // docs:end

    public static void Main()
    {
        // docs:parse
        string text = """
            {
              "name": "Ada",
              "born": 1815,
              "ratio": 0.5,
              "poet": false,
              "tags": ["math", "poetry"],
              "parents": { "father": "Byron", "mother": null }
            }
            """;
        using JsonDocument document = JsonDocument.Parse(text);
        JsonElement root = document.RootElement;
        Console.WriteLine(root.GetProperty("name").GetString());
        Console.WriteLine(root.GetProperty("born").GetInt32() + 1);
        Console.WriteLine(root.GetProperty("tags")[1].GetString());
        JsonElement parents = root.GetProperty("parents");
        Console.WriteLine(parents.GetProperty("father").GetString());
        // docs:end

        // docs:walk
        foreach (JsonProperty property in root.EnumerateObject())
            Console.WriteLine($"{property.Name}: {Kind(property.Value)}");
        // docs:end

        Console.WriteLine($"kinds: {(int)root.ValueKind} {(int)root.GetProperty("tags").ValueKind} {(int)parents.GetProperty("mother").ValueKind}");
        Console.WriteLine($"poet: {root.GetProperty("poet").GetBoolean()}, ratio {root.GetProperty("ratio").GetDouble() * 4}");
        Console.WriteLine($"tags: {root.GetProperty("tags").GetArrayLength()}, properties: {root.GetPropertyCount()}");
        foreach (JsonElement tag in root.GetProperty("tags").EnumerateArray())
            Console.WriteLine($"  tag {tag.GetString()} = math? {tag.ValueEquals("math")}");

        // docs:try
        if (root.TryGetProperty("died", out JsonElement died))
            Console.WriteLine($"died {died.GetInt32()}");
        else
            Console.WriteLine("no date of death");
        bool small = root.GetProperty("born").TryGetByte(out byte _);
        Console.WriteLine($"born fits a byte: {small}");
        // docs:end

        // The text as written, and ToString: a string's value, else the text.
        Console.WriteLine(root.GetProperty("tags").GetRawText());
        Console.WriteLine(root.GetProperty("name").GetRawText() + " " + root.GetProperty("name"));
        Console.WriteLine(parents.GetProperty("mother").ToString().Length);
        foreach (JsonProperty property in parents.EnumerateObject())
            Console.WriteLine(property.ToString());

        // docs:write
        var output = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(output))
            parents.WriteTo(writer);
        Console.WriteLine(Encoding.UTF8.GetString(output.WrittenSpan));
        // docs:end

        // Escapes are read as what they stand for.
        using (JsonDocument escaped = JsonDocument.Parse("{\"caf\\u00E9\":\"tab\\there\",\"dup\":1,\"dup\":2}"))
        {
            JsonElement e = escaped.RootElement;
            Console.WriteLine(e.GetProperty("café").GetString());
            Console.WriteLine(e.GetProperty("dup").GetInt32());
            foreach (JsonProperty p in e.EnumerateObject())
                Console.WriteLine($"  {p.Name} {p.NameEquals("café")}");
        }

        // Names without escapes are compared as UTF-8 bytes, the others
        // unescaped; a name longer than 256 bytes is compared as UTF-16.
        string longName = new string('n', 300);
        using (JsonDocument names = JsonDocument.Parse("{\"ab\":1,\"abc\":2,\"\u00fcber\":3,\"\\u0041\":4,\"" + longName + "\":5,\""
            + longName + "\u00fc\":6,\"" + longName + "\\u0041\":7,\"\U0001F600\":8}"))
        {
            JsonElement e = names.RootElement;
            Console.WriteLine($"{e.GetProperty("abc").GetInt32()} {e.GetProperty("ab").GetInt32()} {e.TryGetProperty("a", out _)} {e.TryGetProperty("abcd", out _)}");
            Console.WriteLine($"{e.GetProperty("\u00fcber").GetInt32()} {e.GetProperty("A").GetInt32()} {e.GetProperty("A"u8).GetInt32()} {e.GetProperty(longName).GetInt32()} {e.TryGetProperty(longName + "n", out _)}");
            Console.WriteLine(Encoding.UTF8.GetString(JsonMarshal.GetRawUtf8Value(e.GetProperty("abc"))) + " " + JsonMarshal.GetRawUtf8Value(e).Length);
            JsonProperty first = default, escapedName = default, emoji = default;
            foreach (JsonProperty p in e.EnumerateObject())
            {
                int v = p.Value.GetInt32();
                if (v == 1) first = p;
                if (v == 4) escapedName = p;
                if (v == 8) emoji = p;
            }
            Console.WriteLine($"{e.GetProperty(longName + "\u00fc").GetInt32()} {e.GetProperty(longName + "A").GetInt32()} {e.TryGetProperty(longName + "B", out _)} {e.GetProperty("\U0001F600").GetInt32()}");
            Console.WriteLine($"{Encoding.UTF8.GetString(JsonMarshal.GetRawUtf8PropertyName(escapedName))} {JsonMarshal.GetRawUtf8PropertyName(first).Length} {escapedName.NameEquals("A")} {first.NameEquals("ab")} {first.NameEquals("a")} {first.NameEquals("\ud800")} {emoji.NameEquals("\U0001F600")}");
        }

        // docs:clone
        JsonElement kept;
        using (JsonDocument temporary = JsonDocument.Parse("[1, {\"a\": [2, 3]}]"))
            kept = temporary.RootElement[1].Clone();
        Console.WriteLine(kept.GetProperty("a")[1].GetInt32());
        // docs:end

        // docs:deep
        using JsonDocument one = JsonDocument.Parse("{\"x\": 1, \"y\": [10, 0.5]}");
        using JsonDocument two = JsonDocument.Parse("{\"y\": [1e1, 5E-1], \"x\": 1.0}");
        Console.WriteLine(JsonElement.DeepEquals(one.RootElement, two.RootElement));
        // docs:end

        // An exponent's leading zeros count for nothing, however many there are.
        using (JsonDocument zeros = JsonDocument.Parse("[1e0000000000000000000000000000000000000001, 1e-00000000000000000002]"))
        using (JsonDocument plain = JsonDocument.Parse("[10, 0.01]"))
            Console.WriteLine(JsonElement.DeepEquals(zeros.RootElement, plain.RootElement));

        // Options: comments skipped, a comma after the last item.
        var options = new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };
        using (JsonDocument lenient = JsonDocument.Parse("[1, /* two */ 2,]", options))
            Console.WriteLine($"{lenient.RootElement.GetArrayLength()} {lenient.RootElement.GetRawText()}");

        // From a reader, in the middle of a larger document.
        byte[] stream = Encoding.UTF8.GetBytes("{\"head\":1,\"body\":{\"n\":[true,null]},\"tail\":2}");
        var reader = new Utf8JsonReader(stream);
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.PropertyName && reader.ValueTextEquals("body"))
            {
                using JsonDocument body = JsonDocument.ParseValue(ref reader);
                Console.WriteLine($"body {body.RootElement.GetRawText()}, then {reader.TokenType == JsonTokenType.EndObject}");
            }
        }

        // Guids and dates in strings.
        using (JsonDocument typed = JsonDocument.Parse("[\"58bd4436-7583-40e2-bd3c-aa3c5d0b4286\",\"2026-12-01T09:30:00Z\",\"2026-12-01T09:30:00+03:00\"]"))
        {
            JsonElement t = typed.RootElement;
            DateTime utc = t[1].GetDateTime();
            DateTimeOffset offset = t[2].GetDateTimeOffset();
            Console.WriteLine($"{t[0].GetGuid() == new Guid("58bd4436-7583-40e2-bd3c-aa3c5d0b4286")} {utc.Year} {utc.Hour} {(int)utc.Kind} {offset.Offset.Hours} {t[0].TryGetDateTime(out DateTime _)}");
        }

        // docs:free-use
        Arena work = Arena.Create(16 * 1024);
        string[] orders =
        {
            "{\"id\":7,\"address\":{\"city\":\"Oslo\"}}",
            "{\"id\":8,\"address\":{\"city\":\"Rome\"}}",
        };
        foreach (string order in orders)
            Console.WriteLine(City(work, order));
        // docs:end

        // A default JsonElement is Undefined.
        JsonElement none = default;
        Console.WriteLine($"{(int)none.ValueKind} [{none}]");
    }
}
