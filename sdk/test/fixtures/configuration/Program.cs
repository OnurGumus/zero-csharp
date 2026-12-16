using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Microsoft.Extensions.Configuration;

static class Program
{
    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
    }

    static Exception Error(Action action)
    {
#if NET11_0_OR_GREATER
        try { action(); }
        catch (Exception e) { return e; }
        return null;
#else
        return Catch.Run(action);
#endif
    }

    static MemoryStream Json(string text) => new MemoryStream(Encoding.UTF8.GetBytes(text));

    static void Scalars()
    {
        var values = new ConfigurationBuilder().AddInMemoryCollection().Build();
        values["flag"] = "true\0";
        Check(values.GetValue<bool>("flag"), "bool trailing NUL");
        values["flag"] = "\0 \tFaLsE\0\u2003\0";
        Check(!values.GetValue<bool>("flag", true), "bool mixed whitespace and NULs");
        values["flag"] = "tr\0ue";
        Check(Error(() => values.GetValue<bool>("flag")) is InvalidOperationException,
            "bool embedded NUL");
        values["positive"] = "42";
        values["negative"] = "-8";
        values["decimal"] = "1.25";
        values["text"] = "  value  ";
        values["time"] = "00:02:00";
        values["id"] = "00112233-4455-6677-8899-aabbccddeeff";
        Check(values.GetValue<byte>("positive") == 42 &&
            values.GetValue<ushort>("positive") == 42 &&
            values.GetValue<uint>("positive") == 42 &&
            values.GetValue<ulong>("positive") == 42, "unsigned integers");
        Check(values.GetValue<sbyte>("negative") == -8 &&
            values.GetValue<short>("negative") == -8 &&
            values.GetValue<long>("negative") == -8, "signed integers");
        Check(values.GetValue<decimal>("decimal") == 1.25m &&
            values.GetValue<float>("decimal") == 1.25f, "fractional values");
        Check(values.GetValue<string>("text") == "  value  ", "string whitespace");
        Check(values.GetValue<TimeSpan>("time") == TimeSpan.FromMinutes(2), "time span");
        Check(values.GetValue<Guid>("id") == Guid.Parse(values["id"]), "guid");
        Check(Error(() => values.GetValue<uint>("negative")) is InvalidOperationException,
            "unsigned overflow");
    }

    static void Hex()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        config["n"] = "0x+1";
        Check(config.GetValue<int>("n") == 1, "hex plus sign");
        config["n"] = " #+0xFF ";
        Check(config.GetValue<sbyte>("n") == -1, "hex sign and second prefix");
        config["n"] = "&h+ff";
        Check(config.GetValue<byte>("n") == 255, "hex ampersand");
        foreach (string text in new[] { "0x 1", "# 1", "&H 1", "0x+ 1", "0x-1", "0x1\0", "0x+" })
        {
            config["n"] = text;
            Check(Error(() => config.GetValue<int>("n")) is InvalidOperationException,
                "invalid hex " + text);
        }
    }

    static void Casing()
    {
        var defaults = new Dictionary<string, string> { ["server:port"] = "1" };
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(defaults)
            .AddInMemoryCollection(new Dictionary<string, string> { ["SERVER:PORT"] = "2" })
            .Build();
        string paths = "";
        foreach (var parent in config.GetChildren())
        {
            paths += parent.Key;
            foreach (var child in parent.GetChildren())
                paths += "/" + child.Path + "=" + child.Value;
        }
        Check(paths == "SERVER/SERVER:PORT=2", "winning key spelling");

        config = new ConfigurationBuilder().AddInMemoryCollection(defaults)
            .AddCommandLine(new[] { "Server:Name=demo", "SERVER:NAME=last" }).Build();
        paths = "";
        foreach (var parent in config.GetChildren())
            foreach (var child in parent.GetChildren())
                paths += child.Path + "=" + child.Value + ",";
        Check(paths == "Server:Name=last,Server:port=1,", "winning parent spelling");
    }

    sealed class BrokenStream : MemoryStream
    {
        public int Closes;
        public override int Read(byte[] buffer, int offset, int count) => throw new IOException("read");
        public override int Read(Span<byte> buffer) => throw new IOException("read");
        protected override void Dispose(bool disposing)
        {
            Closes++;
            base.Dispose(disposing);
        }
    }

    static void StreamCleanup()
    {
        var input = new BrokenStream();
        var builder = new ConfigurationBuilder().AddJsonStream(input);
        Check(Error(() => builder.Build()) is IOException, "read failure");
        Check(!input.CanRead && input.Closes == 1, "close failed stream once");
    }

#if !NET11_0_OR_GREATER
    static void Lifetimes()
    {
        var root = new ConfigurationBuilder().AddInMemoryCollection().Build();
        var server = root.GetSection("Server");
        var builder = new ConfigurationBuilder();
        var empty = new ConfigurationBuilder();
        var stream = Json("""{"FromStream":"yes"}""");
        var temporary = Arena.Create();
        File.WriteAllText("scoped.json", """{"FromFile":"yes"}""");
        unsafe
        {
            // SAFETY: the stream lives outside the scope. Each owner must
            // retain its own copies of the temporary strings and sources.
            using (temporary.AllocateObjectsHere())
            {
                server["Name"] = "demo";
                root[new string("Key".AsSpan())] = new string("initial".AsSpan());
                root["Key"] = new string("updated".AsSpan());
                root.GetSection("Server:Value").Value = new string("value".AsSpan());
                empty.AddInMemoryCollection();
                builder.SetBasePath(Directory.GetCurrentDirectory())
                    .AddInMemoryCollection(new Dictionary<string, string>
                    {
                        [new string("FromMemory".AsSpan())] = new string("yes".AsSpan())
                    })
                    .AddJsonFile(new string("scoped.json".AsSpan()))
                    .AddJsonStream(stream)
                    .AddEnvironmentVariables(new string("ZERO_CONFIG_TEST_".AsSpan()))
                    .AddCommandLine(new[] { new string("--FromArgs=yes".AsSpan()) });
            }
            temporary.Destroy();
        }
        Check(root["Server:Name"] == "demo" && root["Key"] == "updated" &&
            root["Server:Value"] == "value", "root owns keys and values");
        Check(empty.Build()["missing"] == null, "empty source lifetime");
        var result = builder.Build();
        File.Delete("scoped.json");
        Check(result["FromMemory"] == "yes" && result["FromFile"] == "yes" &&
            result["FromStream"] == "yes" && result["Server:Port"] == "3000" &&
            result["FromArgs"] == "yes", "builder owns sources");
    }
#endif

    static void Main()
    {
        Scalars();
        Hex();
        Casing();
        StreamCleanup();
        OptionalFiles.Check();
#if !NET11_0_OR_GREATER
        Lifetimes();
#endif
        var defaults = new Dictionary<string, string>
        {
            ["server:port"] = "1000", ["Null"] = "old", ["Keep"] = "default"
        };
        var stream = Json("""
            { // comments and trailing commas are accepted
              "Server": { "Port": 2000, "Host": "localhost", "Tls": true },
              "Null": null, "Empty": [], "Object": {}, "Rates": [0.5, 1.50],
              "Items": { "10": "ten", "2": "two", "Label": "x" },
            }
            """);
        var builder = new ConfigurationBuilder()
            .AddInMemoryCollection(defaults)
            .AddJsonStream(stream)
            .AddEnvironmentVariables("ZERO_CONFIG_TEST_");
        Check(stream.CanRead, "sources are deferred");
        IConfigurationRoot config = builder.Build();
        Check(!stream.CanRead, "stream closed");
        Check(config["keep"] == "default" && config["null"] == null, "null masks default");
        Check(config["Empty"] == "" && config["Object"] == null, "empty containers");
        Check(config["Rates:1"] == "1.50" && config.GetValue<double>("Rates:0") == 0.5,
            "arrays and number text");
        var server = config.GetRequiredSection("Server");
        Check(server.Path == "Server" && server.Key == "Server" && server.Value == null,
            "parent section");
        Check(server.GetSection("Host").Path == "Server:Host" &&
            server["HOST"] == "localhost" && server.GetValue<bool>("tls"), "section");
        Check(server.GetValue<int>("port") == 3000, "environment overrides JSON");
        Check(config["ZERO_CONFIG_TEST_Server:Port"] == null &&
            config["Nested:Value"] == "a=b", "prefix and equals");
        Check(!config.GetSection("missing").Exists() &&
            config.GetValue<int>("missing", 123) == 123, "missing");
        string order = "";
        foreach (var child in config.GetSection("Items").GetChildren())
            order += child.Key + ",";
        Check(order == "2,10,Label,", "numeric child order");
        server["host"] = "new";
        Check(config["server:host"] == "new", "section writes");

        File.WriteAllText("settings.json", """{"Server":{"Port":2000,"Name":"demo"}}""");
        string[] args = { "--Server:Port=4000", "--retry", "-2", "x=a=b",
            "/count", "3", "--COUNT=4", "--hex=0x20", "--dangling" };
        // docs:configuration
        var settings = new ConfigurationBuilder()
            .SetBasePath(Directory.GetCurrentDirectory())
            .AddJsonFile("settings.json")
            .AddJsonFile("local.json", optional: true)
            .AddEnvironmentVariables("ZERO_CONFIG_TEST_")
            .AddCommandLine(args)
            .Build();
        int port = settings.GetValue<int>("Server:Port", 8080);
        // docs:end
        File.Delete("settings.json");
        Check(port == 4000 && settings["Server:Name"] == "demo", "file and argument precedence");
        Check(settings["x"] == "a=b" && settings.GetValue<int>("retry") == -2 &&
            settings.GetValue<int>("count") == 4 && settings["dangling"] == null,
            "argument forms");
        Check(settings.GetValue<int>("hex") == 32, "hexadecimal");
        Check(Error(() => settings.GetValue<int>("x", 42)) is InvalidOperationException,
            "invalid number must not use default");
        Check(Error(() => settings.GetRequiredSection("missing")) is InvalidOperationException,
            "required section");
        Check(Error(() => new ConfigurationBuilder().AddJsonFile("missing.json").Build())
            is FileNotFoundException, "required file");
        Check(Error(() => new ConfigurationBuilder().AddJsonStream(Json("[]")).Build())
            is FormatException, "JSON root");
        Check(Error(() => new ConfigurationBuilder()
            .AddJsonStream(Json("""{"a:b":1,"A":{"B":2}}""")).Build()) is FormatException,
            "duplicate JSON path");
        Console.WriteLine("configuration passed");
    }
}
