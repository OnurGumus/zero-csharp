using System;
using System.Text;
using System.Text.Json;

static class Program
{
    // docs:read
    static void ReadFields(byte[] document)
    {
        var reader = new Utf8JsonReader(document);
        while (reader.Read())
        {
            if (reader.TokenType != JsonTokenType.PropertyName)
                continue;
            if (reader.ValueTextEquals("name"))
            {
                reader.Read();
                Console.Write("name: ");
                Console.WriteLine(reader.GetString());
            }
            else if (reader.ValueTextEquals("born"))
            {
                reader.Read();
                Console.Write("born: ");
                Console.WriteLine(reader.GetInt32());
            }
            else
                reader.Skip();
        }
    }
    // docs:end

    // docs:show
    static void Show(string json)
    {
        using var scope = Temporary.Open();
        ReadFields(Encoding.UTF8.GetBytes(json));
    }

    static void ShowBytes(byte[] document)
    {
        using var scope = Temporary.Open();
        ReadFields(document);
    }
    // docs:end

    // docs:validate
    static bool Check(string json)
    {
        using var scope = Temporary.Open();
        return TryRead(Encoding.UTF8.GetBytes(json)) == null;
    }

    static Exception TryRead(byte[] document)
    {
        return Catch.Run(() =>
        {
            var reader = new Utf8JsonReader(document);
            while (reader.Read()) { }
        });
    }
    // docs:end

    static int First(byte[] document)
    {
        using var scope = Temporary.Open();
        var reader = new Utf8JsonReader(document);
        reader.Read();
        return reader.GetInt32();
    }

#if REJECT
    static string saved;
    static void BadSave(byte[] document)
    {
        using var scope = Temporary.Open();
        var reader = new Utf8JsonReader(document);
        reader.Read();
        saved = reader.GetString();
    }

    static string BadReturn(byte[] document)
    {
        using var scope = Temporary.Open();
        var reader = new Utf8JsonReader(document);
        reader.Read();
        return reader.GetString();
    }

    static byte[] BadBytes(string json)
    {
        using var scope = Temporary.Open();
        return Encoding.UTF8.GetBytes(json);
    }

    static bool BadReader(byte[] document)
    {
        var reader = new Utf8JsonReader(document);
        using var scope = Temporary.Open();
        return reader.Read();
    }

    static bool BadMixedReader(
        byte[] document, Utf8JsonReader outer, bool replace)
    {
        using var scope = Temporary.Open();
        var reader = new Utf8JsonReader(document);
        if (replace) reader = outer;
        return reader.Read();
    }

    static bool BadLate(byte[] document)
    {
        Utf8JsonReader reader;
        using (var scope = Temporary.Open())
            reader = new Utf8JsonReader(document);
        return reader.Read();
    }

    static bool BadOptions(byte[] document, JsonReaderOptions options)
    {
        using var scope = Temporary.Open();
        var reader = new Utf8JsonReader(document, options);
        return reader.Read();
    }

    static void BadEncoding(Encoding encoding, string json)
    {
        using var scope = Temporary.Open();
        ReadFields(encoding.GetBytes(json));
    }
#endif

    static int Main()
    {
        byte[] other = Encoding.UTF8.GetBytes(
            """{"born":1918,"other":{"name":"skip"},"na\u006de":"Jo\u00e3o"}""");
        byte[] number = Encoding.UTF8.GetBytes("-42");
        long before = 0;
        for (int i = 0; i <= 100; i++)
        {
            // docs:input
            Show("""{"name":"Ada","born":1815,"tags":["math","poetry"]}""");
            // docs:end
            ShowBytes(other);
            if (First(number) != -42 || !Check("[1,2]") || Check("[1,x]"))
                return 1;
            if (i == 0) before = GC.GetTotalAllocatedBytes();
        }
        return GC.GetTotalAllocatedBytes() == before ? 0 : 2;
    }
}
