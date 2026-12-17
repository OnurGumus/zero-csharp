using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics.Contracts;
using System.IO;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using static TodoMvc.Rules;
#if REFERENCE
using System.Text;
using Microsoft.AspNetCore.Hosting;
#endif

namespace TodoMvc;

static class Program
{
    const string List = "/api/todos";
    const string ItemRoute = List + "/{id}";
    const int BodyLimit = 4096;

    public static void Main(string[] args)
    {
        int port = args.Length == 0 ? 5080 : int.Parse(args[0]);
        using (var db = Open())
        using (var create = db.CreateCommand())
        {
            create.CommandText = """
                CREATE TABLE IF NOT EXISTS todos (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    title TEXT NOT NULL,
                    done INTEGER NOT NULL DEFAULT 0 CHECK(done IN (0,1))
                )
                """;
            create.ExecuteNonQuery();
        }

#if REFERENCE
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.ConfigureKestrel(o =>
            o.Limits.MaxRequestBodySize = BodyLimit);
        var app = builder.Build();
#else
        using var app = WebApplication.Create();
        app.MaxRequestBodySize = BodyLimit;
        app.MaxConcurrentRequests = 12;
#endif
        // Only these files are served. The database stays outside the page.
        string root = args.Length > 1 && args[1] == "--debug-page"
            ? "Client/bin/Debug/zero03/wasm/"
            : "Client/bin/Release/zero03/wasm/";
        Asset(app, root, "index.html", "text/html; charset=utf-8");
        Asset(app, root, "app.css", "text/css");
        Asset(app, root, "app.js", "text/javascript");
        Asset(app, root, "zero-dom.js", "text/javascript");
        Asset(app, root, "zero-http.js", "text/javascript");
        Asset(app, root, "TodoMvc.wasm", "application/wasm");

        // docs:routes
        app.MapGet(List, (HttpContext ctx) =>
        {
            ctx.Response.Headers["Cache-Control"] = "no-store";
            using var db = Open();
            using var cmd = db.CreateCommand();
            var rows = Read(cmd);
            return Snapshot(rows, rows.Count);
        });
        Write(app, "POST", List);
        Write(app, "PUT", ItemRoute);
        Write(app, "PATCH", ItemRoute);
        Write(app, "PATCH", List);
        Write(app, "DELETE", ItemRoute);
        Write(app, "DELETE", List);
        // docs:end

        string url = $"http://127.0.0.1:{port}";
        Console.WriteLine(url);
#if REFERENCE
        app.Run(url);
#else
        app.Run(port);
#endif
    }

    static void Asset(WebApplication app, string root, string name, string mime)
    {
        byte[] bytes = File.ReadAllBytes(root + name);
        app.MapGet(name == "index.html" ? "/" : "/" + name,
            () => Results.Bytes(bytes, mime));
    }

    static void Write(WebApplication app, string method, string route)
    {
#if REFERENCE
        app.MapMethods(route, new[] { method }, async (HttpContext ctx) =>
        {
            // Match ReadAsString on the native host. A leading U+FEFF
            // is title data, even when it is the only character.
            using var reader = new StreamReader(ctx.Request.Body,
                new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false);
            return Apply(ctx.Request, await reader.ReadToEndAsync());
        });
#else
        app.Map(method, route, ctx =>
            Apply(ctx.Request, ctx.Request.ReadAsString()));
#endif
    }

    static SqliteConnection Open()
    {
        var db = new SqliteConnection("Data Source=todos.db");
        db.Open();
        return db;
    }

    // Zero means the collection. A bad item ID must never select it.
    [Pure, NoAlloc]
    static long Target(bool hasId, bool parsed, long id)
    {
        Contract.Ensures((Contract.Result<long>() == 0) == !hasId);
        Contract.Ensures(Contract.Result<long>() ==
            (!hasId ? 0 : parsed && id > 0 ? id : -1));

        if (!hasId) return 0;
        return parsed && id > 0 ? id : -1;
    }

    [Pure, NoAlloc]
    static Operation TitleWrite(long target, int length, bool hasNul)
    {
        Contract.Requires(target >= 0 && length >= 0);
        Contract.Ensures(Contract.Result<Operation>() ==
            (hasNul || length > MaxTitle ? Operation.Reject :
             length == 0 ? (target == 0 ? Operation.Reject : Operation.Delete) :
             target == 0 ? Operation.Add : Operation.Rename));

        return hasNul ? Operation.Reject : Rules.Title(length, target != 0);
    }

    [Pure, NoAlloc]
    static CompletionChange Patch(long target, string body)
    {
        Contract.Requires(target >= 0 && body is not null);
        Contract.Ensures(Contract.Result<CompletionChange>().Op ==
            (body.Length == 1 && (body[0] == '0' || body[0] == '1')
                ? (target == 0 ? Operation.SetAll : Operation.SetDone)
                : Operation.Reject));
        Contract.Ensures(Contract.Result<CompletionChange>().Done ==
            (body.Length == 1 && body[0] == '1'));

        int value = body.Length == 1 ? body[0] - '0' : -1;
        return Rules.Completion(value, target == 0);
    }

    static IResult Apply(HttpRequest request, string body)
    {
        // Require a custom header so an unrelated page cannot post a form.
        if (!request.Headers.TryGetValue("X-Todo", out var header) ||
            header != "1") return Results.BadRequest();

        long parsedId = 0;
        bool hasId = request.RouteValues.TryGetValue("id", out var raw);
        bool parsed = hasId && long.TryParse(raw.ToString(), out parsedId);
        long id = Target(hasId, parsed, parsedId);
        if (id < 0) return Results.BadRequest();

        string title = "";
        bool done = false;
        Operation op;
        switch (request.Method)
        {
            case "POST":
            case "PUT":
                title = body.Trim();
                op = TitleWrite(id, title.Length, title.Contains('\0'));
                break;
            case "PATCH":
                var change = Patch(id, body);
                op = change.Op;
                done = change.Done;
                break;
            case "DELETE":
                op = id != 0 ? Operation.Delete : Operation.ClearCompleted;
                break;
            default:
                return Results.BadRequest();
        }
        if (op == Operation.Reject) return Results.BadRequest();

        // docs:transaction
        // Acquire the SQLite writer before reading the list. A concurrent
        // add cannot take the last slot between the check and the insert.
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        var rows = Read(cmd);
        int count;
        if (op == Operation.Add)
        {
            count = Rules.AppendCount(rows.Count, title.Length);
            if (count == rows.Count)
                return Results.Text("List full. Delete a task first.",
                    statusCode: 409);
            cmd.CommandText =
                "INSERT INTO todos(title) VALUES (@title) RETURNING id";
            cmd.Parameters.AddWithValue("@title", title);
            rows.Add(Rules.Create((long)cmd.ExecuteScalar(), title));
        }
        else
        {
            count = Update(cmd, rows, op, id, title, done);
            if (count < 0) return Results.NotFound();
        }
        Contract.Assert(count >= 0 && count <= rows.Count && count <= Capacity);
        tx.Commit();
        return Snapshot(rows, count);
        // docs:end
    }

    static List<Item> Read(SqliteCommand cmd)
    {
        cmd.CommandText = "SELECT id,title,done FROM todos ORDER BY id";
        using var reader = cmd.ExecuteReader();
        var rows = new List<Item>();
        while (reader.Read())
            rows.Add(new Item(reader.GetInt64(0), reader.GetString(1),
                reader.GetBoolean(2)));
        return rows;
    }

    // Zero skips SQL. A deletion must still use the original key.
    [Pure, NoAlloc]
    static long WriteKey(Item old, Item next)
    {
        Contract.Requires(old.Id > 0);
        Contract.Requires(next.Id == 0 || next.Id == old.Id);
        Contract.Ensures(Contract.Result<long>() ==
            (next.Id == 0 || old.Done != next.Done || old.Title != next.Title
                ? old.Id : 0));

        if (next.Id == old.Id && next.Done == old.Done &&
            next.Title == old.Title) return 0;
        return old.Id;
    }

    [Pure, NoAlloc]
    static int UpdatedCount(long target, bool found, int kept)
    {
        Contract.Requires(target >= 0 && kept >= 0 && kept <= Capacity);
        Contract.Ensures((Contract.Result<int>() == -1) ==
            (target > 0 && !found));
        Contract.Ensures(Contract.Result<int>() == -1 ||
            Contract.Result<int>() == kept);

        return target == 0 || found ? kept : -1;
    }

    // Compact survivors in their original order. Reuse a prepared command
    // for bulk changes and leave unchanged rows untouched.
    static int Update(SqliteCommand cmd, List<Item> rows, Operation op,
        long target, string title, bool done)
    {
        bool remove = op == Operation.Delete || op == Operation.ClearCompleted;
        cmd.CommandText = remove ? "DELETE FROM todos WHERE id=@id" :
            op == Operation.Rename ? "UPDATE todos SET title=@value WHERE id=@id" :
            "UPDATE todos SET done=@value WHERE id=@id";
        var key = cmd.Parameters.AddWithValue("@id", target);
        var value = remove ? null : cmd.Parameters.AddWithValue("@value", 0);
        cmd.Prepare();
        bool found = false;
        int kept = 0;
        for (int i = 0; i < rows.Count; i++)
        {
            Contract.Assert(kept >= 0 && kept <= i && i < Capacity);
            Item old = rows[i];
            if (old.Id == target) found = true;
            Item next = Rules.Apply(old, op, target, title, done);
            int count = Rules.Survivors(kept, next);
            if (count != kept) rows[kept] = next;
            kept = count;

            long writeId = WriteKey(old, next);
            if (writeId == 0) continue;
            key.Value = writeId;
            if (!remove)
                value.Value = op == Operation.Rename ? next.Title : next.Done;
            if (cmd.ExecuteNonQuery() != 1)
                throw new InvalidOperationException("Expected one changed task.");
        }
        return UpdatedCount(target, found, kept);
    }

    static IResult Snapshot(List<Item> rows, int count)
    {
        var output = new ArrayBufferWriter<byte>();
        using var json = new Utf8JsonWriter(output);
        json.WriteStartArray();
        for (int i = 0; i < count; i++)
        {
            Item row = rows[i];
            json.WriteStartObject();
            json.WriteString("id", row.Id.ToString());
            json.WriteString("title", row.Title);
            json.WriteBoolean("done", row.Done);
            json.WriteEndObject();
        }
        json.WriteEndArray();
        json.Flush();
        return Results.Bytes(output.WrittenSpan.ToArray(), "application/json");
    }
}
