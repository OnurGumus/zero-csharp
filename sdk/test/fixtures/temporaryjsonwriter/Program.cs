using System;
using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

static class Program
{
    // docs:person
    static void PrintPerson(string name, int born)
    {
        using var scope = Temporary.Open();
        var output = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(output))
        {
            json.WriteStartObject();
            json.WriteString("name", name);
            json.WriteNumber("born", born);
            json.WriteEndObject();
        }
        Console.WriteLine(Encoding.UTF8.GetString(output.WrittenSpan));
    }
    // docs:end

    // docs:note
    static void PrintNote(bool relaxed)
    {
        using var scope = Temporary.Open();
        var options = new JsonWriterOptions();
        if (relaxed)
            options.Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
        else
        {
            options.Indented = true;
            options.NewLine = "\n";
        }
        var output = new ArrayBufferWriter<byte>();
        using var json = new Utf8JsonWriter(output, options);
        json.WriteStartObject();
        json.WriteString("note", "say \"hi\" <b>");
        json.WriteNumber("ratio", 0.5);
        json.WriteEndObject();
        json.Flush();
        Console.WriteLine(Encoding.UTF8.GetString(output.WrittenSpan));
    }
    // docs:end

    // docs:dates
    static void PrintDates(DateTime utc, DateTimeOffset there)
    {
        using var scope = Temporary.Open();
        var output = new ArrayBufferWriter<byte>();
        using var json = new Utf8JsonWriter(output);
        json.WriteStartObject();
        json.WriteString("utc", utc);
        json.WriteString("istanbul", there);
        json.WriteEndObject();
        json.Flush();
        Console.WriteLine(Encoding.UTF8.GetString(output.WrittenSpan));
    }
    // docs:end

    // docs:id
    static void PrintId(Guid id)
    {
        using var scope = Temporary.Open();
        var output = new ArrayBufferWriter<byte>();
        using var json = new Utf8JsonWriter(output);
        json.WriteStartObject();
        json.WriteString("id", id);
        json.WriteEndObject();
        json.Flush();
        Console.WriteLine(Encoding.UTF8.GetString(output.WrittenSpan));
    }
    // docs:end

    static int RoundTrip(string word)
    {
        using var scope = Temporary.Open();
        var output = new ArrayBufferWriter<byte>(1);
        using var writer = new Utf8JsonWriter(output);
        writer.WriteStartObject();
        writer.WriteNumber("id", 7);
        writer.Flush();
        writer.WriteStartArray("tags");
        writer.WriteStringValue(word);
        writer.WriteEndArray();
        writer.WriteBoolean("ok", true);
        writer.WriteNull("other");
        writer.WriteEndObject();
        writer.Flush();
        string text = Encoding.UTF8.GetString(output.WrittenSpan);
        if (text.Length != output.WrittenCount) return -1;
        using var document = JsonDocument.Parse(text);
        return document.RootElement.GetProperty("tags")[0].GetString().Length;
    }

#if OUTER || MERGE
    static void Outside(IBufferWriter<byte> other, bool local)
    {
        using var scope = Temporary.Open();
#if MERGE
        IBufferWriter<byte> output = local ? new ArrayBufferWriter<byte>() : other;
#else
        var output = other;
#endif
        using var writer = new Utf8JsonWriter(output);
        writer.WriteNullValue();
    }
#elif OPTIONS
    static void Unknown(JsonWriterOptions options)
    {
        using var scope = Temporary.Open();
        var output = new ArrayBufferWriter<byte>();
        using var writer = new Utf8JsonWriter(output, options);
    }
#elif RESET
    static void Redirect(IBufferWriter<byte> other)
    {
        using var scope = Temporary.Open();
        using var writer = new Utf8JsonWriter(new ArrayBufferWriter<byte>());
        writer.Reset(other);
    }
#elif WRITER
    static Utf8JsonWriter saved;
    static void Save()
    {
        using var scope = Temporary.Open();
        saved = new Utf8JsonWriter(new ArrayBufferWriter<byte>());
    }
#elif BUFFER
    static ArrayBufferWriter<byte> saved;
    static void Save()
    {
        using var scope = Temporary.Open();
        saved = new ArrayBufferWriter<byte>();
    }
#elif TEXT
    static string saved;
    static void Save()
    {
        using var scope = Temporary.Open();
        var output = new ArrayBufferWriter<byte>();
        saved = Encoding.UTF8.GetString(output.WrittenSpan);
    }
#elif LATE
    static ReadOnlySpan<byte> Late()
    {
        using var scope = Temporary.Open();
        var output = new ArrayBufferWriter<byte>();
        return output.WrittenSpan;
    }
#elif OLDER
    static void Write(Utf8JsonWriter writer)
    {
        using var scope = Temporary.Open();
        writer.WriteStringValue("abc");
    }
#elif ENCODING
    static void Decode(Encoding encoding)
    {
        using var scope = Temporary.Open();
        var output = new ArrayBufferWriter<byte>();
        encoding.GetString(output.WrittenSpan);
    }
#endif

    static int Main()
    {
        var utc = new DateTime(2026, 12, 1, 9, 30, 0, DateTimeKind.Utc);
        var there = new DateTimeOffset(2026, 12, 1, 12, 30, 0, 500,
            TimeSpan.FromHours(3));
        var id = new Guid("ca761232-ed42-11ce-bacd-00aa0057b223");
        string word = new string('a', 600) + "☃";
        PrintNote(false);
        PrintNote(true);
        PrintPerson("Ada", 1815);
        PrintDates(utc, there);
        PrintId(id);
        if (RoundTrip(word) != 601) return 1;
        long before = GC.GetTotalAllocatedBytes();
        for (int i = 0; i < 10; i++)
        {
            PrintNote(false);
            PrintNote(true);
            PrintPerson("Alan", 1912);
            PrintDates(utc, there);
            PrintId(id);
            if (RoundTrip(word) != 601) return 2;
        }
        return GC.GetTotalAllocatedBytes() == before ? 0 : 3;
    }
}
