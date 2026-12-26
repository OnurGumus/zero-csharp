module Program

open System
open System.Collections.Generic
open System.IO
open System.Net.Http
open System.Text
open System.Text.Json
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Http

// docs:names
let mapNames (app: WebApplication) =
    let limit, width = 100, 64
    let names = StringBuilder(limit * (width + 2))
    let mutable count = 0

    app.MapPost("/names", fun (ctx: HttpContext) ->
        let name = ctx.Request.ReadAsString()
        if name.Length = 0 || name.Length > width then Results.BadRequest()
        elif count >= limit then Results.StatusCode(409)
        else
            if count > 0 then names.Append(", ") |> ignore
            names.Append(name) |> ignore
            count <- count + 1
            Results.NoContent())
    |> ignore
    app.MapGet("/names", fun () -> string count + ": " + names.ToString())
    |> ignore
// docs:end

let postName (client: HttpClient) (url: string) (name: string) =
    use scope = Temporary.Open()
    use request = new HttpRequestMessage(HttpMethod.Post, url)
    request.Content <- new StringContent(name, Encoding.UTF8, "text/plain")
    match client.TrySend(request) with
    | true, reply, _ -> int reply.StatusCode
    | _ -> 0

let checkNames (client: HttpClient) (url: string) =
    let longest = String('x', 64)
    let tooLong = longest + "x"
    if postName client url "" <> 400 ||
       postName client url tooLong <> 400 ||
       postName client url "Ann" <> 204 ||
       postName client url "Bo" <> 204 ||
       postName client url "Cem" <> 204 ||
       client.GetStringAsync(url).Result <> "3: Ann, Bo, Cem" then
        failwith "name validation or copy"
    let expected = StringBuilder("100: Ann, Bo, Cem")
    for _ in 4 .. 100 do
        expected.Append(", ").Append(longest) |> ignore
    let full = expected.ToString()
    let before = GC.GetTotalAllocatedBytes()
    for _ in 4 .. 100 do
        if postName client url longest <> 204 then failwith "early limit"
    for _ in 1 .. 16 do
        if postName client url "extra" <> 409 then failwith "late limit"
    if GC.GetTotalAllocatedBytes() <> before then failwith "name storage grew"
    if client.GetStringAsync(url).Result <> full then failwith "saved names changed"

let app = WebApplication.Create()
let server =
    let body: byte[] = Array.zeroCreate 32771
    body.[0] <- 42uy
    body.[32770] <- 99uy
    app.MapGet("/big", fun (_: HttpContext) -> Results.Bytes(body)) |> ignore
    app.MapGet("/", fun () -> "hello") |> ignore
    app.MapGet("/visit", fun (ctx: HttpContext) ->
        if ctx.Request.Cookies.["seen"] = "yes" then "welcome back"
        else
            ctx.Response.Cookies.Append("seen", "yes")
            "first visit") |> ignore
    app.MapGet("/moved", fun (ctx: HttpContext) ->
        ctx.Response.Headers.["Location"] <- "/hello/Ada"
        Results.StatusCode(302)) |> ignore
    app.MapGet("/items/7", fun () -> """{"id":7,"name":"Tea"}""") |> ignore
    app.MapGet("/invalid", fun () -> "<html>") |> ignore
    app.MapGet("/tag", fun (ctx: HttpContext) ->
        Results.StatusCode(if ctx.Request.Headers.["X-Tag"] = "shop" then 200 else 400))
    |> ignore
    app.MapPost("/items", fun (ctx: HttpContext) ->
        if ctx.Request.ReadAsString() = """{"name":"Milk"}""" then Results.Text("""{"id":8}""")
        else Results.Text("wrong body"))
    |> ignore
    mapNames app
    app.RunAsync(0)
let page = "http://127.0.0.1:" + string app.Port + "/"
let client = new HttpClient()

// docs:download
let download (client: HttpClient) (url: string) (path: string) =
    use scope = Temporary.Open()
    use stream = client.GetStream(url)
    use file = File.Create(path)
    let buffer: byte[] = Array.zeroCreate 16384
    let mutable total = 0L
    let mutable count = stream.Read(buffer, 0, buffer.Length)
    while count > 0 do
        file.Write(buffer, 0, count)
        total <- total + int64 count
        count <- stream.Read(buffer, 0, buffer.Length)
    total
// docs:end

// docs:peek
let peek (client: HttpClient) (url: string) =
    use scope = Temporary.Open()
    use reply = client.Get(url, HttpCompletionOption.ResponseHeadersRead)
    if not reply.IsSuccessStatusCode then -1
    else
        use stream = reply.Content.ReadAsStream()
        stream.ReadByte()
// docs:end

// docs:page
let showPage (client: HttpClient) (url: string) =
    use scope = Temporary.Open()
    let page = client.GetString(url)
    Console.WriteLine(page)
// docs:end

// docs:length
let pageLength (client: HttpClient) (url: string) =
    use scope = Temporary.Open()
    client.GetString(url).Length
// docs:end

// docs:location
let showLocation (client: HttpClient) (url: string) =
    use scope = Temporary.Open()
    use reply = client.Get(url)
    Console.WriteLine(int reply.StatusCode)
    match reply.Headers.TryGetValues("Location") with
    | true, values -> for value in values do Console.WriteLine(value)
    | false, _ -> ()
// docs:end

// docs:try
let showReply (client: HttpClient) (url: string) =
    use scope = Temporary.Open()
    use request = new HttpRequestMessage(HttpMethod.Get, url)
    match client.TrySend(request) with
    | true, reply, _ when reply.IsSuccessStatusCode ->
        Console.WriteLine(reply.Content.ReadAsString())
    | true, reply, _ -> Console.WriteLine(int reply.StatusCode)
    | false, _, error -> Console.WriteLine(error)
// docs:end

// docs:json
let tryPrintName (json: string) =
    let error = Catch.Run(Action(fun () ->
        let item = JsonDocument.Parse(json)
        let name = item.RootElement.GetProperty("name").GetString()
        item.Dispose()
        Console.WriteLine(if isNull name then "not found" else name)))
    match error with null -> true | _ -> false

let printName (client: HttpClient) (url: string) =
    use scope = Temporary.Open()
    use request = new HttpRequestMessage(HttpMethod.Get, url)
    match client.TrySend(request) with
    | true, reply, _ when reply.IsSuccessStatusCode &&
                          tryPrintName (reply.Content.ReadAsString()) -> ()
    | _ -> Console.WriteLine("not found")
// docs:end

// docs:post
let addItem (client: HttpClient) (url: string) (json: string) =
    use scope = Temporary.Open()
    use request = new HttpRequestMessage(HttpMethod.Post, url)
    request.Content <-
        new StringContent(json, Encoding.UTF8, "application/json")
    match client.TrySend(request) with
    | true, reply, _ ->
        Console.WriteLine(reply.Content.ReadAsString())
        int reply.StatusCode
    | _ -> 0
// docs:end

// docs:header
let withTag (client: HttpClient) (url: string) (tag: string) =
    use scope = Temporary.Open()
    use request = new HttpRequestMessage(HttpMethod.Get, url)
    request.Headers.Add("X-Tag", tag)
    match client.TrySend(request) with
    | true, reply, _ -> int reply.StatusCode
    | _ -> 0
// docs:end

// docs:async
let status (id: int) = task {
    let! (reply: HttpResponseMessage) = client.GetAsync(page)
    return int reply.StatusCode
}
// docs:end

#if REJECT
let badStream (client: HttpClient) (url: string) =
    use scope = Temporary.Open()
    use stream = client.GetStream(url)
    stream

let badContent (client: HttpClient) (url: string) =
    use scope = Temporary.Open()
    use reply = client.Get(url, HttpCompletionOption.ResponseHeadersRead)
    reply.Content.ReadAsStream()

let badDetached (client: HttpClient) (url: string) =
    use scope = Temporary.Open()
    client.GetStream(url).ReadByte()

let badLease (client: HttpClient) (url: string) =
    use scope = Temporary.Open()
    int (client.Get(url, HttpCompletionOption.ResponseHeadersRead).StatusCode)

let badAsync (client: HttpClient) (url: string) (buffer: Memory<byte>) =
    use scope = Temporary.Open()
    use stream = client.GetStream(url)
    stream.ReadAsync(buffer) |> ignore


let badValues (client: HttpClient) (url: string) =
    use scope = Temporary.Open()
    use reply = client.Get(url)
    match reply.Headers.TryGetValues("Location") with
    | true, values -> values
    | _ -> null

let badCursor (client: HttpClient) (url: string) =
    use scope = Temporary.Open()
    use reply = client.Get(url)
    match reply.Headers.TryGetValues("Location") with
    | true, values -> values.GetEnumerator()
    | _ -> null

let badValue (client: HttpClient) (url: string) =
    use scope = Temporary.Open()
    use reply = client.Get(url)
    let mutable result = null
    match reply.Headers.TryGetValues("Location") with
    | true, values -> for value in values do result <- value
    | _ -> ()
    result

let badMixed (client: HttpClient) (url: string) (other: IEnumerable<string>) =
    use scope = Temporary.Open()
    use reply = client.Get(url)
    let items =
        match reply.Headers.TryGetValues("Location") with
        | true, values -> values
        | _ -> other
    for value in items do Console.WriteLine(value)

let badTuple (other: IEnumerable<string>) =
    use scope = Temporary.Open()
    let pair = true, other
    let _, values = pair
    for value in values do Console.WriteLine(value)

let mutable saved: string = null
let badSave (text: string) =
    use scope = Temporary.Open()
    Catch.Run(Action(fun () -> saved <- text.Trim())) |> ignore

let badReturn (text: string) =
    use scope = Temporary.Open()
    Catch.Run(Action(fun () -> Console.WriteLine(text.Trim())))

let badUnknown (body: Action) =
    use scope = Temporary.Open()
    Catch.Run(body) |> ignore

let badBody (client: HttpClient) (url: string) =
    use scope = Temporary.Open()
    use request = new HttpRequestMessage(HttpMethod.Get, url)
    match client.TrySend(request) with
    | true, reply, _ -> reply.Content.ReadAsString()
    | _ -> null
#endif

// docs:handler
let poll (check: Temporary.AsyncHandler) = task {
    let mutable ok = 0
    for i in 0 .. 99 do
        let! code = check.RunAsync(i)
        if code = 200 then ok <- ok + 1
    return ok
}

let check = Temporary.AsyncHandler(fun id -> status id)
// docs:end

[<EntryPoint>]
let main _ =
    checkNames client (page + "names")
    let tea, missing = page + "items/7", page + "items/8"
    let invalid, items, tag = page + "invalid", page + "items", page + "tag"
    let refused = "http://127.0.0.1:1/"
    let milk = """{"name":"Milk"}"""
    // docs:poll
    Console.WriteLine((poll check).Result)
    // docs:end
    if check.Outstanding <> 0 then failwith "pending request"
    if withTag client refused "shop" <> 0 || addItem client refused milk <> 0 then
        failwith "expected refusal"
    let visit, moved = page + "visit", page + "moved"
    use browser = new HttpClient(
        new SocketsHttpHandler(UseCookies = true, AllowAutoRedirect = false))
    showPage browser visit
    showPage browser visit
    let big = page + "big"
    let mutable before = 0L
    for i in 0 .. 100 do
        if pageLength browser visit <> 12 then failwith "lost cookie"
        showLocation browser moved
        showLocation browser page
        showPage client page
        showReply client page
        showReply client missing
        printName client tea
        printName client missing
        printName client invalid
        if addItem client items milk <> 200 || withTag client tag "shop" <> 200 ||
           withTag client tag "other" <> 400 then failwith "request failed"
        if peek client big <> 42 || peek client missing <> -1 ||
           download client big "big.bin" <> 32771L then failwith "streaming download"
        if i = 0 then before <- GC.GetTotalAllocatedBytes()
    let kept = GC.GetTotalAllocatedBytes() - before
    if kept <> 0L then failwith ("kept " + string kept + " bytes")
    let bytes = File.ReadAllBytes("big.bin")
    if bytes.Length <> 32771 || bytes.[0] <> 42uy || bytes.[32770] <> 99uy then
        failwith "incomplete file"
    File.Delete("big.bin")
    client.Dispose()
    app.Stop()
    server.Wait()
    0
