module TodoMvc.Program

open System
open System.Buffers
open System.Collections.Generic
open System.Diagnostics.Contracts
open System.IO
open System.Text.Json
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Http
open Microsoft.Data.Sqlite
open TodoMvc.Rules
#if REFERENCE
open System.Text
open System.Threading.Tasks
open Microsoft.AspNetCore.Hosting
#endif

let private openDb () =
    let db = new SqliteConnection("Data Source=todos.db")
    db.Open()
    db

let private initialize () =
    use db = openDb ()
    use cmd = db.CreateCommand()
    cmd.CommandText <- """
        CREATE TABLE IF NOT EXISTS todos (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            title TEXT NOT NULL,
            done INTEGER NOT NULL DEFAULT 0 CHECK(done IN (0,1))
        )"""
    cmd.ExecuteNonQuery() |> ignore

let private read (cmd: SqliteCommand) =
    cmd.CommandText <- "SELECT id,title,done FROM todos ORDER BY id"
    use reader = cmd.ExecuteReader()
    let rows = ResizeArray<Item>()
    while reader.Read() do
        rows.Add { Id = reader.GetInt64(0); Title = reader.GetString(1)
                   Completed = reader.GetBoolean(2) }
    rows

let private snapshot (rows: ResizeArray<Item>) count =
    let output = ArrayBufferWriter<byte>()
    use json = new Utf8JsonWriter(output)
    json.WriteStartArray()
    for i = 0 to count - 1 do
        let row = rows[i]
        json.WriteStartObject()
        json.WriteString("id", row.Id.ToString())
        json.WriteString("title", row.Title)
        json.WriteBoolean("done", row.Completed)
        json.WriteEndObject()
    json.WriteEndArray()
    json.Flush()
    Results.Bytes(output.WrittenSpan.ToArray(), "application/json")

[<Pure>]
let private updatedCount target found kept =
    Contract.Requires(target >= 0L && kept >= 0 && kept <= Capacity)
    Contract.Ensures(target = 0L || found || Contract.Result<int>() = -1)
    Contract.Ensures((target > 0L && not found) || Contract.Result<int>() = kept)
    if target = 0L || found then kept else -1

// Compact the sorted snapshot in place. Prepare one statement per
// request, including bulk operations, and write only changed rows.
let private update (cmd: SqliteCommand) (rows: ResizeArray<Item>) target change =
    cmd.CommandText <-
        match change with
        | Delete | ClearCompleted -> "DELETE FROM todos WHERE id=@id"
        | Rename _ -> "UPDATE todos SET title=@value WHERE id=@id"
        | _ -> "UPDATE todos SET done=@value WHERE id=@id"
    let key = cmd.Parameters.AddWithValue("@id", box target)
    match change with
    | Rename title -> cmd.Parameters.AddWithValue("@value", box title) |> ignore
    | SetDone value | SetAll value ->
        cmd.Parameters.AddWithValue("@value", box value) |> ignore
    | _ -> ()
    cmd.Prepare()
    let mutable kept = 0
    let mutable found = false
    for i = 0 to rows.Count - 1 do
        let old = rows[i]
        if old.Id = target then found <- true
        let changed =
            match apply target change old with
            | ValueNone -> true
            | ValueSome next ->
                rows[kept] <- next
                kept <- kept + 1
                next.Completed <> old.Completed || next.Title <> old.Title
        if changed then
            key.Value <- box old.Id
            if cmd.ExecuteNonQuery() <> 1 then
                raise (InvalidOperationException("Expected one changed task."))
    updatedCount target found kept

// docs:transaction
let private write target change =
    use db = openDb ()
    // Acquire the SQLite writer before checking the last free slot.
    use tx = db.BeginTransaction()
    use cmd = db.CreateCommand()
    cmd.Transaction <- tx
    let rows = read cmd
    let count =
        match change with
        | Add title ->
            let next = appendCount rows.Count
            if next = rows.Count then -2
            else
                cmd.CommandText <-
                    "INSERT INTO todos(title) VALUES (@title) RETURNING id"
                cmd.Parameters.AddWithValue("@title", box title) |> ignore
                let added = unbox<int64> (cmd.ExecuteScalar())
                rows.Add { Id = added; Title = title; Completed = false }
                next
        | _ -> update cmd rows target change
    match count with
    | -2 -> Results.Text("List full. Delete a task first.", statusCode = 409)
    | -1 -> Results.NotFound()
    | _ ->
        tx.Commit()
        snapshot rows count
// docs:end

[<Pure>]
let private target hasId parsed id =
    Contract.Ensures(hasId || Contract.Result<int64>() = 0L)
    Contract.Ensures(not hasId || not parsed || id <= 0L || Contract.Result<int64>() = id)
    Contract.Ensures(not hasId || (parsed && id > 0L) || Contract.Result<int64>() = -1L)
    if not hasId then 0L elif parsed && id > 0L then id else -1L

let private handle (request: HttpRequest) (body: string) =
    let id =
        match request.RouteValues.TryGetValue("id") with
        | false, _ -> target false false 0L
        | true, raw ->
            let parsed, value = Int64.TryParse(raw.ToString())
            target true parsed value
    match request.Headers.TryGetValue("X-Todo") with
    | true, header when header.ToString() = "1" && id >= 0L ->
        match request.Method with
        | "POST" | "PUT" -> titleChange (id <> 0L) (body.Trim())
        | "PATCH" when body.Length = 1 -> completion (id = 0L) (int body[0] - int '0')
        | "DELETE" when id = 0L -> ClearCompleted
        | "DELETE" -> Delete
        | _ -> Reject
        |> function Reject -> Results.BadRequest() | change -> write id change
    | _ -> Results.BadRequest()

let private mapWrite (app: WebApplication) (method: string) (route: string) =
#if REFERENCE
    let handler = Func<HttpContext, Task<IResult>>(fun ctx -> task {
        // Preserve a leading U+FEFF, as ReadAsString does on the native host.
        use reader = new StreamReader(ctx.Request.Body, UTF8Encoding(false), false)
        let! body = reader.ReadToEndAsync()
        return handle ctx.Request body
    })
    app.MapMethods(route, [| method |], handler) |> ignore
#else
    app.Map(method, route, Func<HttpContext, IResult>(fun ctx ->
        handle ctx.Request (ctx.Request.ReadAsString()))) |> ignore
#endif

let private getList (ctx: HttpContext) =
#if REFERENCE
    ctx.Response.Headers.CacheControl <- "no-store"
#else
    ctx.Response.Headers["Cache-Control"] <- "no-store"
#endif
    use db = openDb ()
    use cmd = db.CreateCommand()
    let rows = read cmd
    snapshot rows rows.Count

[<EntryPoint>]
let main (args: string[]) =
    let port = if args.Length = 0 then 5080 else Int32.Parse(args[0])
    initialize ()
#if REFERENCE
    let builder = WebApplication.CreateBuilder()
    builder.WebHost.ConfigureKestrel(fun options ->
        options.Limits.MaxRequestBodySize <- Nullable 4096L) |> ignore
    let app = builder.Build()
#else
    use app = WebApplication.Create()
    app.MaxRequestBodySize <- 4096
    app.MaxConcurrentRequests <- 12
#endif
    let root =
        if args.Length > 1 && args[1] = "--debug-page" then "Client/bin/Debug/zero03/wasm/"
        else "Client/bin/Release/zero03/wasm/"
    // Allowlist assets. The SQLite database stays outside the site.
    let asset name (mime: string) =
        let bytes = File.ReadAllBytes(root + name)
        let path = if name = "index.html" then "/" else "/" + name
        app.MapGet(path, Func<IResult>(fun () -> Results.Bytes(bytes, mime))) |> ignore
    asset "index.html" "text/html; charset=utf-8"
    asset "app.css" "text/css"
    asset "app.js" "text/javascript"
    asset "zero-dom.js" "text/javascript"
    asset "zero-http.js" "text/javascript"
    asset "TodoMvc.wasm" "application/wasm"
    let list = "/api/todos"
    let item = list + "/{id}"
    app.MapGet(list, Func<HttpContext, IResult>(getList)) |> ignore
    mapWrite app "POST" list
    mapWrite app "PUT" item
    mapWrite app "PATCH" item
    mapWrite app "PATCH" list
    mapWrite app "DELETE" item
    mapWrite app "DELETE" list
    let url = "http://127.0.0.1:" + port.ToString()
    Console.WriteLine(url)
#if REFERENCE
    app.Run(url)
#else
    app.Run(port)
#endif
    0
