// Test: JsonSerializer with a source-generated JsonSerializerContext, as
// .NET's System.Text.Json: [JsonSerializable] on a partial class, and the
// generator (sdk/ZeroCSharp.Json) writes the code that turns each type into
// JSON and back. No reflection: what isn't named there, or reached from
// what is, isn't in the program. Classes, structs, records with
// constructors, nullable values, enums, arrays, List<T> and
// Dictionary<string, T>; the attributes that rename, leave out and order
// members; options from [JsonSourceGenerationOptions] or JsonSerializerOptions.
// The expected output is .NET 11's, with its own generator.
// Build: ./build.sh JsonSerialization

using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace JsonSerializationSample;

// docs:person
public class Person
{
    public string? Name { get; set; }
    public int Age { get; set; }
    public string? Email { get; set; }
    public bool Active { get; set; } = true;
}
// docs:end

public class Employee : Person
{
    public string? Company { get; set; }
}

public record Point(int X, int Y);

public record struct Size(double Width, double Height);

public enum Color { Red, Green, Blue = 10 }

public class Shape
{
    public string? Kind { get; set; }
    public Point[]? Corners { get; set; }
    public Color Fill { get; set; }
    public Color? Stroke { get; set; }
    public Size Bounds { get; set; }
    public List<string>? Tags { get; set; }
    public Dictionary<string, int>? Counts { get; set; }
}

// docs:book
public class Book
{
    [JsonPropertyName("book_title")]
    public string? Title { get; set; }

    [JsonPropertyOrder(-1)]
    public int Id { get; set; }

    [JsonIgnore]
    public string Secret { get; set; } = "hidden";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Subtitle { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Pages { get; set; }

    [JsonInclude]
    public double Price;

    public int Ignored;

    public string Isbn { get; private set; } = "none";

    public int Length => Title?.Length ?? 0;
}
// docs:end

public class Numbers
{
    public byte B { get; set; }
    public sbyte Sb { get; set; }
    public short S { get; set; }
    public ushort Us { get; set; }
    public uint Ui { get; set; }
    public long L { get; set; }
    public ulong Ul { get; set; }
    public float F { get; set; }
    public double D { get; set; }
    public decimal M { get; set; }
    public char C { get; set; }
    public int? Maybe { get; set; }
    public int? Nothing { get; set; }
    public long[]? Values { get; set; }
}

public class Inventory
{
    public string? Owner { get; init; }
    public required int Version { get; set; }
    public List<Shape> Shapes { get; set; } = new List<Shape>();
    public Dictionary<string, Person>? People { get; set; }
}

public class Settings
{
    public int Level { get; init; } = 3;
    public string Mode { get; init; } = "auto";
    public bool Verbose { get; set; } = true;
}

// docs:context
[JsonSerializable(typeof(Person))]
[JsonSerializable(typeof(Employee))]
[JsonSerializable(typeof(Settings))]
[JsonSerializable(typeof(Shape))]
[JsonSerializable(typeof(Book))]
[JsonSerializable(typeof(Numbers))]
[JsonSerializable(typeof(Inventory))]
[JsonSerializable(typeof(List<Person>))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(string))]
internal partial class AppJson : JsonSerializerContext
{
}
// docs:end

// docs:camel
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(Person))]
[JsonSerializable(typeof(Shape))]
internal partial class CamelJson : JsonSerializerContext
{
}
// docs:end

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(Employee))]
internal partial class SnakeJson : JsonSerializerContext
{
}

public static class Program
{
    static void Show(string what, string? json) => Console.WriteLine($"{what}: {json}");

    static string Describe(Person? p) =>
        p == null ? "null" : $"Person {p.Name ?? "(null)"}, {p.Age}, {p.Email ?? "(null)"}, {p.Active}";

    // docs:free
    static void Greet(Arena work, string json)
    {
        Arena.ObjectScope scope;
        // SAFETY: nothing made in the block is used after it.
        unsafe { scope = work.OpenObjectScope(); }
        using (scope)
        {
            Person person = JsonSerializer.Deserialize(
                json, AppJson.Default.Person)!;
            Console.WriteLine($"Hello {person.Name}, {person.Age}");
        }   // the person and the name are freed here
    }
    // docs:end

    public static void Main()
    {
        // A class: every public property with a getter, in declaration order.
        // docs:roundtrip
        var ada = new Person { Name = "Ada", Age = 36 };
        string json = JsonSerializer.Serialize(ada, AppJson.Default.Person);
        Show("person", json);
        Person? back = JsonSerializer.Deserialize(json, AppJson.Default.Person);
        Show("back", Describe(back));
        // docs:end

        // docs:free-use
        Arena work = Arena.Create(16 * 1024);
        Greet(work, "{\"Name\":\"Ada\",\"Age\":36}");
        Greet(work, "{\"Name\":\"Alan\",\"Age\":41}");
        // docs:end

        // A derived class.
        var grace = new Employee { Name = "Grace", Age = 45, Company = "Navy" };
        Show("employee", JsonSerializer.Serialize(grace, AppJson.Default.Employee));

        // Reading: names match exactly, others are skipped, missing ones keep
        // what the constructor set, null is null.
        Show("read", Describe(JsonSerializer.Deserialize(
            "{\"name\":\"lower\",\"Name\":\"Exact\",\"Extra\":[1,{\"a\":2}],\"Email\":null,\"Age\":7}",
            AppJson.Default.Person)));
        Show("read null", Describe(JsonSerializer.Deserialize("null", AppJson.Default.Person)));
        Show("read spaces", Describe(JsonSerializer.Deserialize(
            " \n { \"Age\" : 1 , \"Active\" : false } \n ", AppJson.Default.Person)));

        // Records with constructors, enums, nullable, arrays, lists, dictionaries.
        var shape = new Shape
        {
            Kind = "square",
            Corners = new[] { new Point(0, 0), new Point(0, 2), new Point(2, 2), new Point(2, 0) },
            Fill = Color.Blue,
            Stroke = null,
            Bounds = new Size(2, 2.5),
            Tags = new List<string> { "flat", "four \"sides\"", "é ✓" },
            Counts = new Dictionary<string, int> { ["edges"] = 4, ["faces"] = 1 },
        };
        json = JsonSerializer.Serialize(shape, AppJson.Default.Shape);
        Show("shape", json);
        Shape shape2 = JsonSerializer.Deserialize(json, AppJson.Default.Shape)!;
        Show("shape again", JsonSerializer.Serialize(shape2, AppJson.Default.Shape));
        Show("corner", $"{shape2.Corners![2]}, {shape2.Corners.Length} corners, {JsonSerializer.Serialize(shape2.Bounds, AppJson.Default.Size)}");
        Show("record", JsonSerializer.Serialize(
            JsonSerializer.Deserialize("{\"Y\":5,\"x\":9,\"X\":3}", AppJson.Default.Point), AppJson.Default.Point));

        // Attributes: renamed, ordered, ignored, ignored when null or default,
        // a field taken in; private setters and getter-only properties are
        // written but not read.
        var book = new Book { Title = "Dune", Id = 7, Price = 9.5 };
        json = JsonSerializer.Serialize(book, AppJson.Default.Book);
        Show("book", json);
        book = new Book { Title = "Emma", Subtitle = "A Novel", Pages = 474, Secret = "x" };
        Show("book 2", JsonSerializer.Serialize(book, AppJson.Default.Book));
        Book book3 = JsonSerializer.Deserialize(
            "{\"book_title\":\"It\",\"Title\":\"no\",\"Secret\":\"s\",\"Price\":1.25,\"Ignored\":5,\"Isbn\":\"x\",\"Length\":99,\"Id\":3}",
            AppJson.Default.Book)!;
        Show("book 3", $"{book3.Title} {book3.Id} {book3.Secret} {book3.Price * 100} {book3.Ignored} {book3.Isbn} {book3.Length}");

        // Every number type, char, nullable.
        var numbers = new Numbers
        {
            B = 255, Sb = -128, S = -32768, Us = 65535, Ui = 4294967295, L = long.MinValue,
            Ul = ulong.MaxValue, F = 1.1f, D = 0.1 + 0.2, M = 79228162514264337593543950335m,
            C = 'é', Maybe = 42, Values = new long[] { 1, -2, 3000000000 },
        };
        json = JsonSerializer.Serialize(numbers, AppJson.Default.Numbers);
        Show("numbers", json);
        Show("numbers again", JsonSerializer.Serialize(
            JsonSerializer.Deserialize(json, AppJson.Default.Numbers), AppJson.Default.Numbers));

        // init and required properties; a list of objects; a dictionary of objects.
        var inventory = new Inventory
        {
            Owner = "Lin",
            Version = 2,
            People = new Dictionary<string, Person> { ["ada"] = ada, ["none"] = null! },
        };
        inventory.Shapes.Add(new Shape { Kind = "dot", Bounds = new Size(0, 0) });
        json = JsonSerializer.Serialize(inventory, AppJson.Default.Inventory);
        Show("inventory", json);
        Inventory inventory2 = JsonSerializer.Deserialize(json, AppJson.Default.Inventory)!;
        Show("inventory again", JsonSerializer.Serialize(inventory2, AppJson.Default.Inventory));

        // init properties the JSON lacks keep what the class gives them.
        Show("settings", JsonSerializer.Serialize(JsonSerializer.Deserialize("{}", AppJson.Default.Settings), AppJson.Default.Settings));
        Show("settings 2", JsonSerializer.Serialize(
            JsonSerializer.Deserialize("{\"Mode\":\"fast\",\"Verbose\":false}", AppJson.Default.Settings), AppJson.Default.Settings));

        // Top-level lists, numbers and strings.
        var people = new List<Person> { ada, null!, new Person() };
        json = JsonSerializer.Serialize(people, AppJson.Default.ListPerson);
        Show("list", json);
        Show("list count", JsonSerializer.Deserialize(json, AppJson.Default.ListPerson)!.Count.ToString());
        Show("int", JsonSerializer.Serialize(-17, AppJson.Default.Int32));
        Show("int back", (JsonSerializer.Deserialize("  12 ", AppJson.Default.Int32) + 1).ToString());
        Show("string", JsonSerializer.Serialize("tab\there <b>", AppJson.Default.String));
        Show("string back", JsonSerializer.Deserialize("\"\\u0041\\n\"", AppJson.Default.String));

        // Options from the attribute: camelCase names, indented, nulls left out.
        Show("camel", JsonSerializer.Serialize(ada, CamelJson.Default.Person));
        Show("camel shape", JsonSerializer.Serialize(new Shape { Kind = "x", Fill = Color.Green }, CamelJson.Default.Shape));
        Show("camel read", Describe(JsonSerializer.Deserialize("{\"name\":\"C\",\"Name\":\"no\",\"age\":3}", CamelJson.Default.Person)));
        Show("snake", JsonSerializer.Serialize(grace, SnakeJson.Default.Employee));

        // Options given at run time: a context made with them.
        // docs:runtime-options
        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            WriteIndented = true,
            IndentSize = 4,
            AllowTrailingCommas = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
        };
        var custom = new AppJson(options);
        Show("insensitive", Describe(JsonSerializer.Deserialize(
            "{\"NAME\":\"Up\",/*c*/\"age\":5,}", custom.Person)));
        Show("indented", JsonSerializer.Serialize(new Point(1, 2), custom.Point));
        // docs:end
        var web = new AppJson(new JsonSerializerOptions(JsonSerializerOptions.Web));
        Show("web", JsonSerializer.Serialize(new Point(1, 2), web.Point));
        Show("web read", Describe(JsonSerializer.Deserialize("{\"NAME\":\"W\",\"age\":2}", web.Person)));

        // Bytes, and inside a writer or a reader of a larger document.
        byte[] utf8 = JsonSerializer.SerializeToUtf8Bytes(new Point(4, 5), AppJson.Default.Point);
        Show("bytes", $"{utf8.Length} {Encoding.UTF8.GetString(utf8)}");
        Show("from bytes", JsonSerializer.Deserialize(utf8, AppJson.Default.Point)!.ToString());

        var output = new System.Buffers.ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(output))
        {
            writer.WriteStartObject();
            writer.WritePropertyName("first");
            JsonSerializer.Serialize(writer, ada, AppJson.Default.Person);
            writer.WritePropertyName("second");
            JsonSerializer.Serialize(writer, new Point(7, 8), AppJson.Default.Point);
            writer.WriteEndObject();
        }
        Show("writer", Encoding.UTF8.GetString(output.WrittenSpan));

        var reader = new Utf8JsonReader(output.WrittenSpan);
        reader.Read();
        reader.Read();
        reader.Read();
        Person? first = JsonSerializer.Deserialize(ref reader, AppJson.Default.Person);
        Show("reader", $"{Describe(first)}, at its end: {reader.TokenType == JsonTokenType.EndObject}");
        reader.Read();
        reader.Read();
        Show("reader 2", JsonSerializer.Deserialize(ref reader, AppJson.Default.Point)!.ToString());
    }
}
