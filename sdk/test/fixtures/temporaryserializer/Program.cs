using System;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

public class Person
{
#if SETTER
    public static string saved;
    public string Name { get => saved; set => saved = value; }
#else
    public string Name { get; set; }
#endif
    public int Age { get; set; }
#if CTOR
    public static Person saved;
    public Person() { saved = this; }
#endif
}

#if GETTER
public class Point(int x, int y)
{
    public virtual int X { get; set; } = x;
    public int Y { get; set; } = y;
}
#else
public record Point(int X, int Y);
#endif

[JsonSerializable(typeof(Person))]
[JsonSerializable(typeof(Point))]
internal partial class AppJson : JsonSerializerContext
{
#if READ_HOOK || WRITE_HOOK
    private sealed class OtherInfo() : JsonTypeInfo<Person>(new JsonSerializerOptions())
    {
        public static object saved;
        public override Person Read(ref Utf8JsonReader reader, JsonReadState state)
        {
            saved = state;
            return null;
        }
        public override void Write(Utf8JsonWriter writer, Person person)
        {
            saved = writer;
        }
    }

    private readonly OtherInfo other = new OtherInfo();
    public JsonTypeInfo<Person> Other => other;
#endif
}

static class Program
{
    // docs:round-trip
    static int PrintPerson(string json)
    {
        using var scope = Temporary.Open();
        Person person = JsonSerializer.Deserialize(json, AppJson.Default.Person);
        if (person == null) return -1;
        string text = JsonSerializer.Serialize(person, AppJson.Default.Person);
        Console.WriteLine(text);
        return person.Age;
    }
    // docs:end

    // docs:custom
    static void PrintWithOptions(AppJson custom, string json)
    {
        using var scope = Temporary.Open();
        Person person = JsonSerializer.Deserialize(json, custom.Person);
        if (person != null) Console.WriteLine(person.Name);
        var point = new Point(1, 2);
        Console.WriteLine(JsonSerializer.Serialize(point, custom.Point));
    }
    // docs:end

#if READ_HOOK || WRITE_HOOK
    static void Hook(string json, Person person)
    {
        using var scope = Temporary.Open();
#if READ_HOOK
        JsonSerializer.Deserialize(json, AppJson.Default.Other);
#else
        JsonSerializer.Serialize(person, AppJson.Default.Other);
#endif
    }
#elif SAVE
    static Person saved;
    static void Save(string json)
    {
        using var scope = Temporary.Open();
        saved = JsonSerializer.Deserialize(json, AppJson.Default.Person);
    }
#elif NAME
    static string Name(string json)
    {
        using var scope = Temporary.Open();
        return JsonSerializer.Deserialize(json, AppJson.Default.Person).Name;
    }
#elif TEXT
    static string Text(Person person)
    {
        using var scope = Temporary.Open();
        return JsonSerializer.Serialize(person, AppJson.Default.Person);
    }
#elif INFORMATION
    static void Read(string json, JsonTypeInfo<Person> info)
    {
        using var scope = Temporary.Open();
        JsonSerializer.Deserialize(json, info);
    }
#elif MERGE
    static void Write(Person person, JsonTypeInfo<Person> info, bool other)
    {
        using var scope = Temporary.Open();
        JsonSerializer.Serialize(person, other ? info : AppJson.Default.Person);
    }
#elif OUTER
    static void Fill(Person other, string json)
    {
        using var scope = Temporary.Open();
        var p = JsonSerializer.Deserialize(json, AppJson.Default.Person);
        other.Name = p.Name;
    }
#endif

    static void Run(AppJson custom)
    {
        if (PrintPerson("{\"Name\":\"Ada\",\"Age\":36}") != 36 ||
            PrintPerson("{\"Other\":[{}],\"Age\":41,\"Name\":\"Alan\"}") != 41 ||
            PrintPerson("null") != -1) Environment.Exit(1);
        PrintWithOptions(custom, "{\"NAME\":\"Up\",/*c*/\"age\":5,}");
    }

    static int Main()
    {
        var custom = new AppJson(new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            WriteIndented = true,
            IndentSize = 4,
            AllowTrailingCommas = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
        });
        Run(custom);
        long before = GC.GetTotalAllocatedBytes();
        for (int i = 0; i < 10; i++) Run(custom);
        return GC.GetTotalAllocatedBytes() == before ? 0 : 2;
    }
}
