using System;
using System.Buffers;
using System.Text;
using System.Text.Json;

static class Program
{
    // docs:walk
    static void PrintSummary(string json)
    {
        using var scope = Temporary.Open();
        using var doc = JsonDocument.Parse(json);
        foreach (JsonProperty property in doc.RootElement.EnumerateObject())
        {
            Console.Write(property.Name);
            Console.Write(": ");
            JsonElement value = property.Value;
            switch (value.ValueKind)
            {
                case JsonValueKind.Object:
                    Console.WriteLine("object");
                    break;
                case JsonValueKind.Array:
                    Console.Write("array of ");
                    Console.WriteLine(value.GetArrayLength());
                    break;
                case JsonValueKind.String:
                    Console.Write("string ");
                    Console.WriteLine(value.GetRawText());
                    break;
                case JsonValueKind.Number:
                    Console.Write("number ");
                    Console.WriteLine(value.GetRawText());
                    break;
                case JsonValueKind.True:
                case JsonValueKind.False:
                    Console.WriteLine("bool");
                    break;
                default:
                    Console.WriteLine("null");
                    break;
            }
        }
    }
    // docs:end

    // docs:array
    static void PrintTags(string json)
    {
        using var scope = Temporary.Open();
        using var doc = JsonDocument.Parse(json);
        var tags = doc.RootElement.GetProperty("tags");
        foreach (JsonElement tag in tags.EnumerateArray())
            Console.WriteLine(tag.GetString());
    }
    // docs:end

    // docs:write
    static void PrintParents(string json)
    {
        using var scope = Temporary.Open();
        using var doc = JsonDocument.Parse(json);
        var parents = doc.RootElement.GetProperty("parents");
        var output = new ArrayBufferWriter<byte>();
        using var writer = new Utf8JsonWriter(output);
        parents.WriteTo(writer);
        writer.Flush();
        Console.WriteLine(Encoding.UTF8.GetString(output.WrittenSpan));
    }
    // docs:end

    // docs:compare
    static bool SameJson(string left, string right)
    {
        using var scope = Temporary.Open();
        using var one = JsonDocument.Parse(left);
        using var two = JsonDocument.Parse(right);
        return JsonElement.DeepEquals(one.RootElement, two.RootElement);
    }
    // docs:end

#if REJECT
    static JsonElement.ObjectEnumerator saved;

    static void BadSave()
    {
        using var scope = Temporary.Open();
        using var doc = JsonDocument.Parse("{}");
        saved = doc.RootElement.EnumerateObject();
    }

    static JsonElement.ObjectEnumerator BadObject()
    {
        using var scope = Temporary.Open();
        using var doc = JsonDocument.Parse("{}");
        return doc.RootElement.EnumerateObject();
    }

    static JsonElement.ArrayEnumerator BadArray()
    {
        using var scope = Temporary.Open();
        using var doc = JsonDocument.Parse("[1]");
        return doc.RootElement.EnumerateArray();
    }

    static JsonProperty BadProperty()
    {
        using var scope = Temporary.Open();
        using var doc = JsonDocument.Parse("""{"x":1}""");
        var items = doc.RootElement.EnumerateObject();
        items.MoveNext();
        return items.Current;
    }

    static string BadName()
    {
        using var scope = Temporary.Open();
        using var doc = JsonDocument.Parse("""{"x":1}""");
        var items = doc.RootElement.EnumerateObject();
        items.MoveNext();
        return items.Current.Name;
    }

    static JsonElement BadChild()
    {
        using var scope = Temporary.Open();
        using var doc = JsonDocument.Parse("""{"x":1}""");
        var items = doc.RootElement.EnumerateObject();
        items.MoveNext();
        return items.Current.Value;
    }

    static JsonElement BadItem()
    {
        using var scope = Temporary.Open();
        using var doc = JsonDocument.Parse("[1]");
        var items = doc.RootElement.EnumerateArray();
        items.MoveNext();
        return items.Current;
    }

    static void BadOutput(Utf8JsonWriter other)
    {
        using var scope = Temporary.Open();
        using var doc = JsonDocument.Parse("{}");
        doc.RootElement.WriteTo(other);
    }

    static void BadMerged(Utf8JsonWriter other, bool flag)
    {
        using var scope = Temporary.Open();
        using var doc = JsonDocument.Parse("{}");
        using var local = new Utf8JsonWriter(new ArrayBufferWriter<byte>());
        var writer = flag ? local : other;
        doc.RootElement.WriteTo(writer);
    }

    static string BadBytes()
    {
        using var scope = Temporary.Open();
        using var doc = JsonDocument.Parse("{}");
        var output = new ArrayBufferWriter<byte>();
        using var writer = new Utf8JsonWriter(output);
        doc.RootElement.WriteTo(writer);
        writer.Flush();
        return Encoding.UTF8.GetString(output.WrittenSpan);
    }
#endif

    static void Run(string json)
    {
        PrintSummary(json);
        PrintTags(json);
        PrintParents(json);
        const string left = """{"x": 1, "y": [10, 0.5]}""";
        if (!SameJson(left, """{"y": [1e1, 5E-1], "x": 1.0}""") ||
            SameJson(left, """{"x": 1, "y": [0.5, 10]}"""))
            Environment.Exit(1);
    }

    static int Main()
    {
        const string person = """{"name":"Ada","born":1815,"ratio":0.5,"poet":false,"tags":["math","poetry"],"parents":{ "father": "Byron", "mother": null }}""";
        Run(person);
        long before = GC.GetTotalAllocatedBytes();
        for (int i = 0; i < 10; i++) Run(person);
        return GC.GetTotalAllocatedBytes() == before ? 0 : 2;
    }
}
