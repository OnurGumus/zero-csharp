using System;
using System.Text.Json;

static class Program
{
    // docs:read
    static int PrintCity(string json)
    {
        using var scope = Temporary.Open();
        using var order = JsonDocument.Parse(json);
        JsonElement root = order.RootElement;
        JsonElement address = root.GetProperty("address");
        Console.WriteLine(address.GetProperty("city").GetString());
        return root.GetProperty("id").GetInt32();
    }
    // docs:end

    // docs:keep
    static int SecondNumber(string json)
    {
        using var scope = Temporary.Open();
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement[1].GetProperty("a")[1].GetInt32();
    }
    // docs:end

    static int Inspect(string json, string key)
    {
        using var scope = Temporary.Open();
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (!root.GetProperty("ok").GetBoolean()) return -1;
        if (root.GetProperty("id").GetRawText() != "7") return -2;
        if (root.GetPropertyCount() != 3) return -3;
        var tags = root.GetProperty(key);
        int count = 0;
        for (int i = 0; i < tags.GetArrayLength(); i++)
            count += tags[i].GetString().Length;
        return count;
    }

#if SAVE
    static JsonElement saved;
    static void Save(string json)
    {
        using var scope = Temporary.Open();
        using var doc = JsonDocument.Parse(json);
        saved = doc.RootElement.GetProperty("tags")[0];
    }
#elif MERGE
    static JsonElement saved;
    static void Save(string json, JsonElement previous, bool replace)
    {
        using var scope = Temporary.Open();
        using var doc = JsonDocument.Parse(json);
        JsonElement item = replace ? doc.RootElement[0] : previous;
        saved = item;
    }
#elif TEXT
    static string saved;
    static void Save(JsonElement outside)
    {
        using var scope = Temporary.Open();
        saved = outside.GetString();
    }
#elif DOC
    static JsonDocument saved;
    static void Save(string json)
    {
        using var scope = Temporary.Open();
        saved = JsonDocument.Parse(json);
    }
#elif LATE
    static JsonElement Late(string json)
    {
        using var scope = Temporary.Open();
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement;
    }
#elif STREAM
    static void ParseStream(System.IO.Stream input)
    {
        using var scope = Temporary.Open();
        using var doc = JsonDocument.Parse(input);
    }
#endif

    // docs:check
    static bool CheckJson(string json)
    {
        using var scope = Temporary.Open();
        Exception error = Parse(json);
        if (error == null) return true;
        if (error is JsonException problem)
        {
            var line = problem.LineNumber;
            var offset = problem.BytePositionInLine;
            if (line.HasValue && offset.HasValue)
            {
                Console.Write("Invalid JSON at line ");
                Console.Write(line.Value);
                Console.Write(", byte ");
                Console.WriteLine(offset.Value);
                return false;
            }
        }
        Console.WriteLine("Could not read JSON");
        return false;
    }

    static Exception Parse(string json)
    {
        return Catch.Run(() => JsonDocument.Parse(json).Dispose());
    }
    // docs:end

    static bool CheckInputs()
    {
        // docs:bad-input
        bool valid = CheckJson("[1,\n 2,\n x]");
        // docs:end
        return !valid && !CheckJson("[\"é\",x]") &&
            CheckJson("null") && CheckJson("[1,2,3]");
    }

#if REJECT
    static string savedPath;
    static void BadPath(string json)
    {
        using var scope = Temporary.Open();
        if (Parse(json) is JsonException problem) savedPath = problem.Path;
    }

    static Exception BadException(string json)
    {
        using var scope = Temporary.Open();
        return Parse(json);
    }

    static void BadMessage(string json)
    {
        using var scope = Temporary.Open();
        if (Parse(json) is JsonException problem)
            Console.WriteLine(problem.Message);
    }
#endif

    static int Main()
    {
        const string order = """{"id":7,"address":{"city":"Oslo"}}""";
        const string other = """{"id":8,"address":{"city":"Rome"}}""";
        const string data = """{"id":7,"ok":true,"tags":["a","b"]}""";
        const string array = """[1, {"a": [2, 3]}]""";
        if (PrintCity(order) != 7 || SecondNumber(array) != 3 ||
            Inspect(data, "tags") != 2) return 1;
        if (!CheckInputs()) return 4;
        long before = GC.GetTotalAllocatedBytes();
        for (int i = 0; i < 10; i++)
            if (PrintCity(other) != 8 || SecondNumber(array) != 3 ||
                Inspect(data, "tags") != 2) return 2;
        for (int i = 0; i < 100; i++)
            if (!CheckInputs()) return 4;
        return GC.GetTotalAllocatedBytes() == before ? 0 : 3;
    }
}
