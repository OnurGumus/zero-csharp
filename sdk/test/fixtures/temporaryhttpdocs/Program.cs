using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

static class Program
{
    static readonly WebApplication App = WebApplication.Create();
    static readonly Task Server = Start();
    static readonly string Page = "http://127.0.0.1:" + App.Port + "/";
    static readonly HttpClient Client = new HttpClient();

    static Task Start()
    {
        var body = new byte[32771];
        body[0] = 42;
        body[32770] = 99;
        App.MapGet("/big", ctx => Results.Bytes(body));
        App.MapGet("/", () => "hello");
        App.MapGet("/visit", ctx =>
        {
            if (ctx.Request.Cookies["seen"] == "yes") return "welcome back";
            ctx.Response.Cookies.Append("seen", "yes");
            return "first visit";
        });
        App.MapGet("/moved", ctx =>
        {
            ctx.Response.Headers["Location"] = "/hello/Ada";
            return Results.StatusCode(302);
        });
        App.MapGet("/items/7", () => "{\"id\":7,\"name\":\"Tea\"}");
        App.MapGet("/invalid", () => "<html>");
        App.MapGet("/tag", ctx => Results.StatusCode(
            ctx.Request.Headers["X-Tag"] == "shop" ? 200 : 400));
        App.MapPost("/items", ctx => Results.Text(
            ctx.Request.ReadAsString() == "{\"name\":\"Milk\"}" ?
                "{\"id\":8}" : "wrong body"));
        MapNames(App);
        return App.RunAsync(0);
    }

    // docs:names
    static void MapNames(WebApplication app)
    {
        const int limit = 100, width = 64;
        var names = new StringBuilder(limit * (width + 2));
        int count = 0;

        app.MapPost("/names", ctx =>
        {
            string name = ctx.Request.ReadAsString();
            if (name.Length == 0 || name.Length > width)
                return Results.BadRequest();
            if (count >= limit) return Results.StatusCode(409);

            if (count > 0) names.Append(", ");
            names.Append(name);
            count++;
            return Results.NoContent();
        });
        app.MapGet("/names", () => count + ": " + names.ToString());
    }
    // docs:end

    static int PostName(HttpClient client, string url, string name)
    {
        using var scope = Temporary.Open();
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Content = new StringContent(name, Encoding.UTF8, "text/plain");
        if (!client.TrySend(request, out var reply, out _)) return 0;
        return (int)reply.StatusCode;
    }

    static void CheckNames(HttpClient client, string url)
    {
        string longest = new string('x', 64);
        string tooLong = longest + "x";
        if (PostName(client, url, "") != 400 ||
            PostName(client, url, tooLong) != 400 ||
            PostName(client, url, "Ann") != 204 ||
            PostName(client, url, "Bo") != 204 ||
            PostName(client, url, "Cem") != 204 ||
            client.GetStringAsync(url).Result != "3: Ann, Bo, Cem")
            throw new Exception("name validation or copy");
        var expected = new StringBuilder("100: Ann, Bo, Cem");
        for (int i = 3; i < 100; i++)
            expected.Append(", ").Append(longest);
        string full = expected.ToString();
        long before = GC.GetTotalAllocatedBytes();
        for (int i = 3; i < 100; i++)
            if (PostName(client, url, longest) != 204) throw new Exception("early limit");
        for (int i = 0; i < 16; i++)
            if (PostName(client, url, "extra") != 409) throw new Exception("late limit");
        if (GC.GetTotalAllocatedBytes() != before) throw new Exception("name storage grew");
        if (client.GetStringAsync(url).Result != full) throw new Exception("saved names changed");
    }

    // docs:download
    static long Download(HttpClient client, string url, string path)
    {
        using var scope = Temporary.Open();
        using var stream = client.GetStream(url);
        using var file = File.Create(path);
        var buffer = new byte[16384];
        long total = 0;
        int count;
        while ((count = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            file.Write(buffer, 0, count);
            total += count;
        }
        return total;
    }
    // docs:end

    // docs:peek
    static int Peek(HttpClient client, string url)
    {
        using var scope = Temporary.Open();
        using var reply = client.Get(url, HttpCompletionOption.ResponseHeadersRead);
        if (!reply.IsSuccessStatusCode) return -1;
        using var stream = reply.Content.ReadAsStream();
        return stream.ReadByte();
    }
    // docs:end

    // docs:page
    static void ShowPage(HttpClient client, string url)
    {
        using var scope = Temporary.Open();
        string page = client.GetString(url);
        Console.WriteLine(page);
    }
    // docs:end

    // docs:length
    static int PageLength(HttpClient client, string url)
    {
        using var scope = Temporary.Open();
        return client.GetString(url).Length;
    }
    // docs:end

    // docs:location
    static void ShowLocation(HttpClient client, string url)
    {
        using var scope = Temporary.Open();
        using var reply = client.Get(url);
        Console.WriteLine((int)reply.StatusCode);
        if (reply.Headers.TryGetValues("Location", out var values))
            foreach (string value in values)
                Console.WriteLine(value);
    }
    // docs:end

    // docs:try
    static void ShowReply(HttpClient client, string url)
    {
        using var scope = Temporary.Open();
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (!client.TrySend(request, out var reply, out string error))
            Console.WriteLine(error);
        else if (reply.IsSuccessStatusCode)
            Console.WriteLine(reply.Content.ReadAsString());
        else
            Console.WriteLine((int)reply.StatusCode);
    }
    // docs:end

    // docs:json
    static void PrintName(HttpClient client, string url)
    {
        using var scope = Temporary.Open();
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (!client.TrySend(request, out var reply, out _) ||
            !reply.IsSuccessStatusCode ||
            !TryPrintName(reply.Content.ReadAsString()))
            Console.WriteLine("not found");
    }

    static bool TryPrintName(string json)
    {
        return Catch.Run(() =>
        {
            var item = JsonDocument.Parse(json);
            string name = item.RootElement.GetProperty("name").GetString();
            item.Dispose();
            Console.WriteLine(name ?? "not found");
        }) == null;
    }
    // docs:end

    // docs:post
    static int AddItem(HttpClient client, string url, string json)
    {
        using var scope = Temporary.Open();
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Content = new StringContent(
            json, Encoding.UTF8, "application/json");
        if (!client.TrySend(request, out var reply, out _)) return 0;
        Console.WriteLine(reply.Content.ReadAsString());
        return (int)reply.StatusCode;
    }
    // docs:end

    // docs:header
    static int WithTag(HttpClient client, string url, string tag)
    {
        using var scope = Temporary.Open();
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("X-Tag", tag);
        if (!client.TrySend(request, out var reply, out _)) return 0;
        return (int)reply.StatusCode;
    }
    // docs:end

    // docs:async
    static async Task<int> Status(int id)
    {
        var reply = await Client.GetAsync(Page);
        return (int)reply.StatusCode;
    }
    // docs:end

#if REJECT
    static Stream BadStream(HttpClient client, string url)
    {
        using var scope = Temporary.Open();
        using var stream = client.GetStream(url);
        return stream;
    }

    static Stream BadContent(HttpClient client, string url)
    {
        using var scope = Temporary.Open();
        using var reply = client.Get(url, HttpCompletionOption.ResponseHeadersRead);
        return reply.Content.ReadAsStream();
    }

    static int BadReplace(HttpClient client, string url, Stream other)
    {
        using var scope = Temporary.Open();
        var stream = client.GetStream(url);
        try
        {
            stream = other;
            return stream.ReadByte();
        }
        finally { stream?.Dispose(); }
    }

    static int BadDetached(HttpClient client, string url)
    {
        using var scope = Temporary.Open();
        return client.GetStream(url).ReadByte();
    }

    static int BadLease(HttpClient client, string url)
    {
        using var scope = Temporary.Open();
        return (int)client.Get(url, HttpCompletionOption.ResponseHeadersRead).StatusCode;
    }

    static void BadAsync(HttpClient client, string url, Memory<byte> buffer,
                         System.Threading.CancellationToken token)
    {
        using var scope = Temporary.Open();
        using var stream = client.GetStream(url);
        _ = stream.ReadAsync(buffer, token);
    }


    static IEnumerable<string> BadValues(HttpClient client, string url)
    {
        using var scope = Temporary.Open();
        using var reply = client.Get(url);
        reply.Headers.TryGetValues("Location", out var values);
        return values;
    }

    static IEnumerator<string> BadCursor(HttpClient client, string url)
    {
        using var scope = Temporary.Open();
        using var reply = client.Get(url);
        reply.Headers.TryGetValues("Location", out var values);
        return values.GetEnumerator();
    }

    static string BadValue(HttpClient client, string url)
    {
        using var scope = Temporary.Open();
        using var reply = client.Get(url);
        if (reply.Headers.TryGetValues("Location", out var values))
            foreach (var value in values) return value;
        return null;
    }

    static void BadMixed(HttpClient client, string url, IEnumerable<string> other)
    {
        using var scope = Temporary.Open();
        using var reply = client.Get(url);
        if (!reply.Headers.TryGetValues("Location", out var values)) values = other;
        foreach (var value in values) Console.WriteLine(value);
    }

    static IEnumerable<string> stored;
    static void BadOutput(HttpClient client, string url)
    {
        using var scope = Temporary.Open();
        using var reply = client.Get(url);
        reply.Headers.TryGetValues("Location", out stored);
    }

    static string saved;
    static void BadSave(string text)
    {
        using var scope = Temporary.Open();
        Catch.Run(() => saved = text.Trim());
    }

    static Exception BadReturn(string text)
    {
        using var scope = Temporary.Open();
        return Catch.Run(() => Console.WriteLine(text));
    }

    static void BadUnknown(Action body)
    {
        using var scope = Temporary.Open();
        Catch.Run(body);
    }

    static string BadBody(HttpClient client, string url)
    {
        using var scope = Temporary.Open();
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (!client.TrySend(request, out var reply, out _)) return null;
        return reply.Content.ReadAsString();
    }
#endif

    static async Task Main()
    {
        CheckNames(Client, Page + "names");
        string tea = Page + "items/7", missing = Page + "items/8";
        string invalid = Page + "invalid", items = Page + "items";
        string tag = Page + "tag";
        const string refused = "http://127.0.0.1:1/";
        const string milk = "{\"name\":\"Milk\"}";
        // docs:handler
        var check = new Temporary.AsyncHandler(Status);
        int ok = 0;
        for (int i = 0; i < 100; i++)
            if (await check.RunAsync(i) == 200) ok++;
        Console.WriteLine(ok);
        // docs:end
        if (check.Outstanding != 0) throw new Exception("pending request");
        if (WithTag(Client, refused, "shop") != 0 ||
            AddItem(Client, refused, milk) != 0)
            throw new Exception("expected refusal");
        string visit = Page + "visit", moved = Page + "moved";
        using var browser = new HttpClient(new SocketsHttpHandler
        {
            UseCookies = true, AllowAutoRedirect = false
        });
        ShowPage(browser, visit);
        ShowPage(browser, visit);
        string big = Page + "big";
        long before = 0;
        for (int i = 0; i <= 100; i++)
        {
            if (PageLength(browser, visit) != 12) throw new Exception("lost cookie");
            ShowLocation(browser, moved);
            ShowLocation(browser, Page);
            ShowPage(Client, Page);
            ShowReply(Client, Page);
            ShowReply(Client, missing);
            PrintName(Client, tea);
            PrintName(Client, missing);
            PrintName(Client, invalid);
            if (AddItem(Client, items, milk) != 200 ||
                WithTag(Client, tag, "shop") != 200 ||
                WithTag(Client, tag, "other") != 400)
                throw new Exception("request failed");
            if (Peek(Client, big) != 42 || Peek(Client, missing) != -1 ||
                Download(Client, big, "big.bin") != 32771)
                throw new Exception("streaming download");
            if (i == 0) before = GC.GetTotalAllocatedBytes();
        }
        long kept = GC.GetTotalAllocatedBytes() - before;
        if (kept != 0) throw new Exception("kept " + kept + " bytes");
        byte[] bytes = File.ReadAllBytes("big.bin");
        if (bytes.Length != 32771 || bytes[0] != 42 || bytes[32770] != 99)
            throw new Exception("incomplete file");
        File.Delete("big.bin");
        Client.Dispose();
        App.Stop();
        await Server;
    }
}
