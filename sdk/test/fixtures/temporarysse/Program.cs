using System;
using System.Net.Http;
using System.Net.ServerSentEvents;
using Microsoft.AspNetCore.Builder;

static class Program
{
    // docs:event
    static bool PrintNext(SseReader reader)
    {
        using var scope = Temporary.Open();
        var item = reader.Read();
        if (item.Data == null) return false;
        Console.WriteLine(item.EventType + " " + item.Data);
        return true;
    }
    // docs:end

    // docs:feed
    static int Listen(HttpClient client, string url)
    {
        using var scope = Temporary.Open();
        using var reply = client.Get(url, HttpCompletionOption.ResponseHeadersRead);
        if (!reply.IsSuccessStatusCode) return -1;
        var reader = new SseReader(reply);
        int count = 0;
        while (PrintNext(reader)) count++;
        return count;
    }
    // docs:end

    static int Size(SseReader reader)
    {
        using var scope = Temporary.Open();
        var item = reader.Read();
        if (item.Data == null) return -1;
        if (item.EventId != "42" || item.EventType != "tick") return -2;
        return item.Data.Length;
    }

#if REJECT
    static string BadText(SseReader reader)
    {
        using var scope = Temporary.Open();
        return reader.Read().Data;
    }

    static SseItem<string> BadItem(SseReader reader)
    {
        using var scope = Temporary.Open();
        return reader.Read();
    }

    static SseReader BadReader(HttpClient client, string url)
    {
        using var scope = Temporary.Open();
        using var reply = client.Get(url, HttpCompletionOption.ResponseHeadersRead);
        return new SseReader(reply);
    }

    static bool BadCursor(System.Collections.Generic.IEnumerator<SseItem<string>> cursor)
    {
        using var scope = Temporary.Open();
        return cursor.MoveNext();
    }

    static SseReader saved;
    static bool Save(SseReader reader)
    {
        using var scope = Temporary.Open();
        saved = reader;
        return true;
    }

    static bool BadSave(HttpClient client, string url)
    {
        using var scope = Temporary.Open();
        using var reply = client.Get(url, HttpCompletionOption.ResponseHeadersRead);
        return Save(new SseReader(reply));
    }
#endif

    static void Main()
    {
        var app = WebApplication.Create();
        app.MapGet("/", () => "event: tick\ndata: 3\n\nevent: tick\ndata: 2\n\n" +
            "event: tick\ndata: 1\n\ndata:\n\ndata: one\ndata: two\n\ndata: unfinished");
        string row = "id: 42\nevent: tick\ndata: " + new string('a', 5000) + "\n\n";
        var text = new System.Text.StringBuilder();
        for (int i = 0; i < 101; i++) text.Append(row);
        string body = text.ToString();
        app.MapGet("/long", () => body);
        var running = app.RunAsync(0);
        string url = "http://127.0.0.1:" + app.Port + "/";
        using var client = new HttpClient();
        string missing = url + "missing";
        long before = 0;
        for (int i = 0; i < 11; i++)
        {
            if (Listen(client, url) != 5 || Listen(client, missing) != -1)
                throw new Exception("wrong event count");
            if (i == 0) before = GC.GetTotalAllocatedBytes();
        }
        if (GC.GetTotalAllocatedBytes() != before) throw new Exception("kept a connection");
        using var reply = client.Get(url + "long", HttpCompletionOption.ResponseHeadersRead);
        var reader = new SseReader(reply);
        for (int i = 0; i < 101; i++)
        {
            if (Size(reader) != 5000) throw new Exception("bad event");
            if (i == 0) before = GC.GetTotalAllocatedBytes();
        }
        if (Size(reader) != -1 || GC.GetTotalAllocatedBytes() != before)
            throw new Exception("kept an event");
        app.Stop();
        running.Wait();
    }
}
