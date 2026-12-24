module Program

open System
open System.Net.Http
open System.Text
open System.Text.Json
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Http

let app = WebApplication.Create()
let server =
    app.MapGet("/", fun () -> "hello") |> ignore
    app.MapGet("/items/7", fun () -> """{"id":7,"name":"Tea"}""") |> ignore
    app.MapGet("/invalid", fun () -> "<html>") |> ignore
    app.MapGet("/tag", fun (ctx: HttpContext) ->
        Results.StatusCode(if ctx.Request.Headers.["X-Tag"] = "shop" then 200 else 400))
    |> ignore
    app.MapPost("/items", fun (ctx: HttpContext) ->
        if ctx.Request.ReadAsString() = """{"name":"Milk"}""" then Results.Text("""{"id":8}""")
        else Results.Text("wrong body"))
    |> ignore
    app.RunAsync(0)
let page = "http://127.0.0.1:" + string app.Port + "/"
let client = new HttpClient()

// docs:page
let showPage (client: HttpClient) (url: string) =
    use scope = Temporary.Open()
    let page = client.GetString(url)
    Console.WriteLine(page)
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
    let mutable before = 0L
    for i in 0 .. 100 do
        showPage client page
        showReply client page
        showReply client missing
        printName client tea
        printName client missing
        printName client invalid
        if addItem client items milk <> 200 || withTag client tag "shop" <> 200 ||
           withTag client tag "other" <> 400 then failwith "request failed"
        if i = 0 then before <- GC.GetTotalAllocatedBytes()
    let kept = GC.GetTotalAllocatedBytes() - before
    if kept <> 0L then failwith ("kept " + string kept + " bytes")
    client.Dispose()
    app.Stop()
    server.Wait()
    0
