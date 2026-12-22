module Program

open System
open System.Net
open System.Net.Http
open System.Text
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Http

let app = WebApplication.Create()
let client = new HttpClient(new SocketsHttpHandler(AutomaticDecompression = DecompressionMethods.Deflate))
let running =
    app.MapGet("/", fun (ctx: HttpContext) ->
        ctx.Response.Headers.["Location"] <- "/final"
        Results.StatusCode(302)) |> ignore
    app.MapGet("/final", fun (ctx: HttpContext) ->
        ctx.Response.Headers.["Content-Encoding"] <- "deflate"
        // zlib stream containing "hello".
        Results.Bytes([|120uy;156uy;203uy;72uy;205uy;201uy;201uy;7uy;0uy;6uy;44uy;2uy;21uy|]))
    |> ignore
    app.MapPost("/ask", fun (_: HttpContext) -> Results.Text("hello")) |> ignore
    app.RunAsync(0)
let url = "http://127.0.0.1:" + string app.Port + "/"

#if ESCAPE || ASYNC_ESCAPE || TRY_ESCAPE
let mutable saved : HttpResponseMessage = null
#endif

let status (http: HttpClient) (address: string) =
    use scope = Temporary.Open()
#if ESCAPE
    saved <- http.Get(address)
#endif
    int (http.Get(address).StatusCode)

// docs:try-send
let showMessage (client: HttpClient) (url: string) =
    use scope = Temporary.Open()
    use request = new HttpRequestMessage(HttpMethod.Get, url)
    match client.TrySend(request) with
    | true, reply, _ -> Console.WriteLine(reply.Content.ReadAsString())
    | false, _, error -> Console.WriteLine(error)
// docs:end

// The length of the text, the status of a refusal, or -1 without a reply.
let ask (http: HttpClient) (address: string) (body: string) =
    use scope = Temporary.Open()
    use request = new HttpRequestMessage(HttpMethod.Post, address)
    request.Headers.Add("X-Tag", body.Trim())
    request.Content <- new StringContent(body, Encoding.UTF8, "text/plain")
    for name in [| "X-First"; "X-Second" |] do request.Headers.Add(name, body)
    match http.TrySend(request) with
    | true, response, _ ->
#if TRY_ESCAPE
        saved <- response
#endif
        use reply = response
        if not reply.IsSuccessStatusCode then int reply.StatusCode
        else
            let text = reply.Content.ReadAsString()
            if text = "stop" then 0 else text.Length
    | false, _, error -> if String.IsNullOrEmpty error then -2 else -1

let fetch (id: int) = task {
#if DETACH
    client.GetAsync(url) |> ignore
#endif
    let! (response: HttpResponseMessage) = client.GetAsync(url)
#if ASYNC_ESCAPE
    saved <- response
#endif
    let! (text: string) = client.GetStringAsync(url)
    return int response.StatusCode + id + text.Length
}

let handle (id: int) = task {
    let! result = fetch id
    return result
}

[<EntryPoint>]
let main _ =
#if HELPER_OOM
    let handler = Temporary.AsyncHandler(fun id -> fetch id)
    let waiting = handler.RunAsync(1)
    if waiting.IsCompleted || handler.Outstanding <> 1 then failwith "early HTTP cleanup"
    let failure = Catch.Run(Action(fun () -> waiting.Result |> ignore))
    if not (failure :? OutOfMemoryException) || handler.Outstanding <> 0 ||
       handler.LiveCapacity <> 0un then failwith "HTTP join failure"
#else
    let handler = Temporary.AsyncHandler(fun id -> handle id)
    for i in 1..4 do
        if status client url <> 200 then failwith "GET"
        let result = handler.RunAsync(i).AsTask().Result
        if result <> 205 + i || handler.Outstanding <> 0 then failwith "GET round"
    for _ in 1 .. 50 do
        if ask client (url + "ask") " a " <> 5 || ask client (url + "none") "b" <> 404 then
            failwith "TrySend round"
    // Once: Windows takes up to two seconds to refuse a connection.
    if ask client "http://127.0.0.1:1/" "c" <> -1 then failwith "refused TrySend"
#endif
    showMessage client "http://127.0.0.1:1/"
    client.Dispose()
    app.Stop()
    running.Wait()
    Console.WriteLine("F# temporary HTTP passed")
    0
