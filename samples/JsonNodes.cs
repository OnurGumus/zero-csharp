// Test: JsonNode, JsonObject, JsonArray and JsonValue, as .NET's
// System.Text.Json.Nodes has them: a document parsed into nodes that can be
// changed, nodes made in code, paths, conversions, copies and comparisons.
// The expected output is .NET 11's; scripts/json-check compares far more
// against .NET over random documents and random changes.
// Build: ./build.sh JsonNodes

using System;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace JsonNodesSample;

public static class Program
{
    public static void Main()
    {
        // docs:parse
        JsonNode root = JsonNode.Parse("""
            {"name": "Ada", "born": 1815, "tags": ["math"],
             "home": {"city": "London"}}
            """)!;
        root["born"] = 1816;
        root["tags"]!.AsArray().Add("poetry");
        root["home"]!["street"] = "St James's Square";
        root.AsObject().Remove("name");
        root["name"] = "Ada Lovelace";
        Console.WriteLine(root.ToJsonString());
        // docs:end

        // docs:read
        string? city = (string?)root["home"]!["city"];
        int born = (int)root["born"]!;
        int tags = root["tags"]!.AsArray().Count;
        Console.WriteLine($"{city} {born} {tags}");
        Console.WriteLine(root["missing"] is null);
        Console.WriteLine(root["tags"]![1]!.GetPath());
        Console.WriteLine(root["home"]!["street"]!.GetPath());
        // docs:end

        // docs:build
        var book = new JsonObject
        {
            ["title"] = "Dune",
            ["year"] = 1965,
            ["price"] = 9.5,
            ["tags"] = new JsonArray("sf", "classic"),
            ["sequel"] = null,
        };
        book["tags"]!.AsArray().Insert(0, "novel");
        var indented = new JsonSerializerOptions { WriteIndented = true };
        Console.WriteLine(book.ToJsonString(indented));
        // docs:end

        // Values: parsed ones convert to any number type that holds them,
        // made ones only to their own type.
        JsonNode parsed = JsonNode.Parse("5")!;
        JsonNode made = JsonValue.Create(5);
        Console.WriteLine($"{parsed.GetValue<long>()} {parsed.GetValue<double>()} {made.GetValue<int>()}");
        Console.WriteLine($"{made.AsValue().TryGetValue(out long asLong)} {parsed.AsValue().TryGetValue(out long parsedLong)} {parsedLong}");
        Console.WriteLine($"{(int)parsed.GetValueKind()} {(int)book["tags"]!.GetValueKind()} {(int)JsonValue.Create(true).GetValueKind()}");
        Console.WriteLine($"{(char)JsonNode.Parse("\"x\"")!} {(bool)JsonNode.Parse("false")!} {(decimal)JsonNode.Parse("1.50")!}");

        // ToString: a string's text; anything else as indented JSON.
        Console.WriteLine(JsonNode.Parse("\"tab\\there\"")!.ToString());
        Console.WriteLine(JsonNode.Parse("[1,{\"a\":null}]")!.ToString());

        // Parents, names, indexes; moving a node means taking it out first.
        JsonNode street = root["home"]!["street"]!;
        Console.WriteLine($"{street.GetPropertyName()} {root["tags"]![1]!.GetElementIndex()} {street.Root == root} {street.Parent == root["home"]}");
        JsonArray tagsArray = root["tags"]!.AsArray();
        JsonNode first = tagsArray[0]!;
        tagsArray.RemoveAt(0);
        book["first tag"] = first;
        Console.WriteLine($"{book["first tag"]!.GetPath()} {tagsArray.Count}");

        // Copies and comparisons.
        JsonNode copy = root.DeepClone();
        Console.WriteLine($"{JsonNode.DeepEquals(root, copy)} {copy.Parent is null}");
        copy["born"] = 1815;
        Console.WriteLine($"{JsonNode.DeepEquals(root, copy)}");
        Console.WriteLine(JsonNode.DeepEquals(JsonNode.Parse("{\"a\":[1.0,2]}"), JsonNode.Parse("{\"a\":[1,2e0]}")));

        // An object keeps the order properties were added in, and has positions.
        var ordered = new JsonObject { ["b"] = 1, ["a"] = 2 };
        ordered.Insert(0, "c", 3);
        ordered.SetAt(2, "z", 4);
        Console.WriteLine($"{ordered.ToJsonString()} {ordered.IndexOf("a")} {ordered.GetAt(1).Key}");
        foreach (var property in ordered)
            Console.WriteLine($"  {property.Key} = {property.Value?.ToString()}");

        // Names without regard to case, when asked for.
        JsonNode loose = JsonNode.Parse("{\"Name\":\"x\"}", new JsonNodeOptions { PropertyNameCaseInsensitive = true })!;
        Console.WriteLine((string?)loose["NAME"]);
        var supplementary = new JsonObject(new JsonNodeOptions { PropertyNameCaseInsensitive = true });
        supplementary["\U00010400"] = 1;
        if (supplementary["\U00010428"] == null || (int)supplementary["\U00010428"]! != 1)
            throw new Exception("Case-insensitive supplementary property lookup failed.");

        // Arrays: values of one type, removing some.
        var numbers = new JsonArray(1, 2, 3, 4, 5, 6);
        int sum = 0;
        foreach (int n in numbers.GetValues<int>())
            sum += n;
        numbers.RemoveAll(n => (int)n! % 2 == 0);
        numbers.RemoveRange(0, 1);
        Console.WriteLine($"{sum} {numbers.ToJsonString()}");

        // Replacing a node where it is.
        root["born"]!.ReplaceWith(1852);
        Console.WriteLine(root["born"]!.ToJsonString());

        // From a reader, and written by a writer.
        var reader = new Utf8JsonReader("[{\"k\":1},2]"u8);
        reader.Read();
        reader.Read();
        JsonNode inner = JsonNode.Parse(ref reader)!;
        Console.WriteLine($"{inner.ToJsonString()} then {reader.TokenType == JsonTokenType.EndObject}");
    }
}
