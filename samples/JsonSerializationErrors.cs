// Test: what JsonSerializer throws, caught with Catch.Run: values of the
// wrong kind (with the JSONPath of where, and the line and position), text
// that isn't JSON, required members missing, numbers JSON can't hold, and
// options set to what they can't be. The expected output is .NET 11's, with
// its own generator. Not on WebAssembly: Catch.Run can't jump back there.
// Build: ./build.sh JsonSerializationErrors

using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace JsonSerializationErrorsSample;

public class Person
{
    public string? Name { get; set; }
    public int Age { get; set; }
    public char Initial { get; set; }
    public int? Rank { get; set; }
    public Color Favorite { get; set; }
}

public enum Color { Red, Green }

public record Point(int X, int Y);

public struct Size
{
    public double Width { get; set; }
    public double Height { get; set; }
}

public class Shape
{
    public Point[]? Corners { get; set; }
    public Size Bounds { get; set; }
    public Dictionary<string, int>? Counts { get; set; }
    public List<List<byte>>? Grid { get; set; }
    public double Area { get; set; }
}

public class Order
{
    public required string Id { get; set; }
    [JsonRequired]
    public int Count { get; set; }
    public required List<Shape> Shapes { get; set; }
    [JsonPropertyName("the note")]
    public string? Note { get; set; }
}

// Made with a constructor: .NET reads its other members after the object,
// so their errors are at the object's end.
public record Line(Point From, Point To)
{
    public string? Label { get; set; }
    public int Width { get; init; } = 1;
}

[JsonSerializable(typeof(Person))]
[JsonSerializable(typeof(Line))]
[JsonSerializable(typeof(Shape))]
[JsonSerializable(typeof(Order))]
[JsonSerializable(typeof(int))]
internal partial class ErrorsJson : JsonSerializerContext
{
}

public static class Program
{
    static string Kind(Exception e) =>
        e is JsonException ? "JsonException" :
        e is ArgumentNullException ? "ArgumentNullException" :
        e is ArgumentOutOfRangeException ? "ArgumentOutOfRangeException" :
        e is ArgumentException ? "ArgumentException" :
        e is NotSupportedException ? "NotSupportedException" :
        e is InvalidOperationException ? "InvalidOperationException" : "another exception";

    static void Try(string what, Action action)
    {
        Exception? error = Catch.Run(action);
        Console.WriteLine(error == null ? $"{what}: no exception" : $"{what}: {Kind(error)}: {error.Message}");
    }

    static void Read<T>(string json, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> info)
    {
        var shown = new StringBuilder();
        foreach (char c in json)
            shown.Append(c == '\n' ? "\\n" : c.ToString());
        Try(shown.ToString(), () => JsonSerializer.Deserialize(json, info));
    }

    public static void Main()
    {
        // Values of the wrong kind, at the top and deep down.
        byte[] bad = Encoding.UTF8.GetBytes("{\"Name\":\"x\"}");
        bad[9] = 0xff;
        Try("bad UTF-8", () => JsonSerializer.Deserialize(bad.AsSpan(), ErrorsJson.Default.Person));
        Read("{\"Name\":\"\\uD800\"}", ErrorsJson.Default.Person);
        Read("{\"Name\":1}", ErrorsJson.Default.Person);
        Read("{\"Age\":\"7\"}", ErrorsJson.Default.Person);
        Read("{\"Age\":7.5}", ErrorsJson.Default.Person);
        Read("{\"Age\":2147483648}", ErrorsJson.Default.Person);
        Read("{\"Age\":null}", ErrorsJson.Default.Person);
        Read("{\"Initial\":\"ab\"}", ErrorsJson.Default.Person);
        Read("{\"Initial\":\"\"}", ErrorsJson.Default.Person);
        Read("{\"Rank\":\"x\"}", ErrorsJson.Default.Person);
        Read("{\"Rank\":true}", ErrorsJson.Default.Person);
        Read("{\"Favorite\":\"Red\"}", ErrorsJson.Default.Person);
        Read("{\"Name\":\"A\",\n  \"Age\": []}", ErrorsJson.Default.Person);
        Read("[]", ErrorsJson.Default.Person);
        Read("\"text\"", ErrorsJson.Default.Person);
        Read("null", ErrorsJson.Default.Int32);
        Read("\"5\"", ErrorsJson.Default.Int32);
        Read("{\"Corners\":{}}", ErrorsJson.Default.Shape);
        Read("{\"Corners\":[{\"X\":1},{\"X\":\"a\"}]}", ErrorsJson.Default.Shape);
        Read("{\"Corners\":[1]}", ErrorsJson.Default.Shape);
        Read("{\"Bounds\":null}", ErrorsJson.Default.Shape);
        Read("{\"Bounds\":{\"Width\":false}}", ErrorsJson.Default.Shape);
        Read("{\"Counts\":{\"edges\":\"four\"}}", ErrorsJson.Default.Shape);
        Read("{\"Counts\":{\"a.b\":null}}", ErrorsJson.Default.Shape);
        Read("{\"Counts\":[]}", ErrorsJson.Default.Shape);
        Read("{\"Counts\":{\"a$b\":true}}", ErrorsJson.Default.Shape);
        Read("{\"Counts\":{\"x/y\":true}}", ErrorsJson.Default.Shape);
        Read("{\"Counts\":{\"q\\\"r\":true}}", ErrorsJson.Default.Shape);
        Read("{\"Counts\":{\"it's\":true}}", ErrorsJson.Default.Shape);
        Read("{\"Counts\":{\"back\\\\slash\":true}}", ErrorsJson.Default.Shape);
        Read("{\"Grid\":[[1,2],[3,256]]}", ErrorsJson.Default.Shape);
        Read("{\"Area\":\"NaN\"}", ErrorsJson.Default.Shape);
        Read("{\"Area\":1e400}", ErrorsJson.Default.Shape);
        Read("{\"Id\":\"a\",\"Count\":1,\"Shapes\":[{\"Area\":{}}],\"the note\":2}", ErrorsJson.Default.Order);
        Read("{\"Id\":\"a\",\"Count\":1,\"Shapes\":null,\"the note\":2}", ErrorsJson.Default.Order);

        // docs:catch
        Exception? error = Catch.Run(() => JsonSerializer.Deserialize(
            "{\"Corners\":[{\"X\":1,\"Y\":2},\n {\"X\":\"3\"}]}",
            ErrorsJson.Default.Shape));
        Console.WriteLine(error?.Message);
        // docs:end

        // Members read after their object's end.
        Read("{\"From\":{\"X\":\"a\"},\"Label\":1}", ErrorsJson.Default.Line);
        Read("{\"Label\":1,\"From\":{\"X\":1},\n\"Width\":\"w\"\n }", ErrorsJson.Default.Line);
        Read("{\"Width\":[],\"Label\":2}", ErrorsJson.Default.Line);
        Read("{\"Label\":\"a\",\"To\":{\"Y\":{}}}", ErrorsJson.Default.Line);
        Read("{\"Label\":\"a\",\"Label\":3}", ErrorsJson.Default.Line);
        Read("{\"Label\":[1,],\"To\":null}", ErrorsJson.Default.Line);
        Read("{\"Shapes\":[],\"the note\":1}", ErrorsJson.Default.Order);

        // Required members missing.
        Read("{\"Id\":\"a\",\"Count\":1}", ErrorsJson.Default.Order);
        Read("{}", ErrorsJson.Default.Order);
        Read("{\"Id\":null,\"Count\":0,\"Shapes\":[]}", ErrorsJson.Default.Order);

        // Text that isn't JSON.
        Read("", ErrorsJson.Default.Person);
        Read("   ", ErrorsJson.Default.Person);
        Read("{\"Age\":1", ErrorsJson.Default.Person);
        Read("{\"Age\":1} x", ErrorsJson.Default.Person);
        Read("{\"Age\":1}{}", ErrorsJson.Default.Person);
        Read("{\"Age\":1,}", ErrorsJson.Default.Person);
        Read("{/* c */\"Age\":1}", ErrorsJson.Default.Person);
        Read("{\"Age\":01}", ErrorsJson.Default.Person);
        Read("{\"Corners\":[{\"X\":1}}", ErrorsJson.Default.Shape);
        Read("12 // c", ErrorsJson.Default.Int32);

        // Too deep.
        var shallow = new ErrorsJson(new JsonSerializerOptions { MaxDepth = 2 });
        Try("max depth", () => JsonSerializer.Deserialize("{\"Grid\":[[1]]}", shallow.Shape));
        Try("max depth writing", () => JsonSerializer.Serialize(
            new Shape { Grid = new List<List<byte>> { new List<byte> { 1 } } }, shallow.Shape));

        // Numbers JSON can't hold.
        Try("NaN", () => JsonSerializer.Serialize(new Shape { Area = double.NaN }, ErrorsJson.Default.Shape));
        Try("infinity", () => JsonSerializer.Serialize(new Shape { Area = double.PositiveInfinity }, ErrorsJson.Default.Shape));

        // Arguments.
        Try("null text", () => JsonSerializer.Deserialize((string)null!, ErrorsJson.Default.Person));
        Try("null type info", () => JsonSerializer.Serialize(new Person(), (System.Text.Json.Serialization.Metadata.JsonTypeInfo<Person>)null!));
        Try("null writer", () => JsonSerializer.Serialize((Utf8JsonWriter)null!, new Person(), ErrorsJson.Default.Person));

        // Options that can't be.
        var options = new JsonSerializerOptions();
        Try("indent size", () => options.IndentSize = 128);
        Try("indent character", () => options.IndentCharacter = 'x');
        Try("new line", () => options.NewLine = "\r");
        Try("max depth", () => options.MaxDepth = -1);
        Try("ignore always", () => options.DefaultIgnoreCondition = JsonIgnoreCondition.Always);
        Try("comments kept", () => options.ReadCommentHandling = JsonCommentHandling.Allow);
        Try("defaults", () => new JsonSerializerOptions((JsonSerializerDefaults)7));
        Try("naming null", () => JsonNamingPolicy.SnakeCaseLower.ConvertName(null!));
        Console.WriteLine($"camel null: {JsonNamingPolicy.CamelCase.ConvertName(null!) == null}");
    }
}
