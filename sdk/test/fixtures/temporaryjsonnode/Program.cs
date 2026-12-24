using System;
using System.Text.Json;
using System.Text.Json.Nodes;

static class Program
{
    // docs:edit
    static void PrintChanges(string json)
    {
        using var scope = Temporary.Open();
        JsonNode root = JsonNode.Parse(json)!;
        root["born"] = 1816;
        root["tags"]!.AsArray().Add("poetry");
        root["home"]!["street"] = "St James's Square";
        root.AsObject().Remove("name");
        root["name"] = "Ada Lovelace";
        Console.WriteLine(root.ToJsonString());
    }
    // docs:end

    // docs:read
    static int PrintDetails(string json)
    {
        using var scope = Temporary.Open();
        JsonNode root = JsonNode.Parse(json)!;
        Console.WriteLine((string)root["home"]!["city"]!);
        Console.WriteLine((int)root["born"]!);
        Console.WriteLine(root["missing"] is null);
        Console.WriteLine(root["tags"]![1]!.GetPath());
        Console.WriteLine(root["home"]!["street"]!.GetPath());
        return root["tags"]!.AsArray().Count;
    }
    // docs:end

    // docs:build
    static void PrintBook(string title)
    {
        using var scope = Temporary.Open();
        var tags = new JsonArray();
        tags.Add("sf");
        tags.Add("classic");
        var book = new JsonObject
        {
            ["title"] = title,
            ["year"] = 1965,
            ["price"] = 9.5,
            ["tags"] = tags,
            ["sequel"] = null
        };
        tags.Insert(0, "novel");
        var options = new JsonSerializerOptions { WriteIndented = true };
        Console.WriteLine(book.ToJsonString(options));
    }
    // docs:end

    // docs:move
    static void PrintMoved(string json)
    {
        using var scope = Temporary.Open();
        var book = JsonNode.Parse(json)!.AsObject();
        var title = book["title"];
        book.Remove("title");
        book["name"] = title;
        Console.WriteLine(book.ToJsonString());
    }
    // docs:end

#if REJECT
    static JsonNode saved = null!;

    static void BadSave()
    {
        using var scope = Temporary.Open();
        saved = JsonNode.Parse("{}");
    }

    static JsonNode BadChild(string json)
    {
        using var scope = Temporary.Open();
        return JsonNode.Parse(json)!["x"]!;
    }

    static string BadText(string json)
    {
        using var scope = Temporary.Open();
        return JsonNode.Parse(json)!.ToJsonString();
    }

    static string BadPath(string json)
    {
        using var scope = Temporary.Open();
        return JsonNode.Parse(json)!["x"]!.GetPath();
    }

    static string BadValue(string json)
    {
        using var scope = Temporary.Open();
        return JsonNode.Parse(json)!.GetValue<string>();
    }

    static void BadParent(JsonObject older)
    {
        using var scope = Temporary.Open();
        older["x"] = new JsonArray();
    }

    static void BadAttach(JsonNode older)
    {
        using var scope = Temporary.Open();
        new JsonObject()["x"] = older;
    }

    static void BadAppend(JsonNode older)
    {
        using var scope = Temporary.Open();
        new JsonArray().Add(older);
    }

    static void BadInsert(JsonNode older)
    {
        using var scope = Temporary.Open();
        new JsonArray().Insert(0, older);
    }

    static string BadOptions(JsonSerializerOptions options)
    {
        using var scope = Temporary.Open();
        return new JsonObject().ToJsonString(options);
    }

    static void BadGeneric(object older)
    {
        using var scope = Temporary.Open();
        new JsonArray().Add<object>(older);
    }

    static void BadMerged(JsonNode older, bool flag)
    {
        using var scope = Temporary.Open();
        JsonNode item = flag ? new JsonObject() : older;
        new JsonArray().Add(item);
    }

    static JsonArray BadItems(JsonNode[] older)
    {
        using var scope = Temporary.Open();
        return new JsonArray(older);
    }

    static void BadElement(JsonNode older)
    {
        using var scope = Temporary.Open();
        new JsonArray()[0] = older;
    }
#endif

    static void Run(string title)
    {
        PrintChanges("""{"name":"Ada","born":1815,"tags":["math"],"home":{"city":"London"}}""");
        const string edited = """{"born":1816,"tags":["math","poetry"],"home":{"city":"London","street":"St James's Square"},"name":"Ada Lovelace"}""";
        if (PrintDetails(edited) != 2) Environment.Exit(1);
        PrintBook(title);
        PrintMoved("""{"title":"Dune"}""");
    }

    static int Main()
    {
        Run("Dune");
        long before = GC.GetTotalAllocatedBytes();
        for (int i = 0; i < 10; i++) Run("Emma");
        return GC.GetTotalAllocatedBytes() == before ? 0 : 2;
    }
}
