module Program

open System
open System.Net
open System.Net.Http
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
    app.RunAsync(0)
let url = "http://127.0.0.1:" + string app.Port + "/"

#if ESCAPE || ASYNC_ESCAPE
let mutable saved : HttpResponseMessage = null
#endif

let status (http: HttpClient) (address: string) =
    use scope = Temporary.Open()
#if ESCAPE
    saved <- http.Get(address)
#endif
    int (http.Get(address).StatusCode)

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
#endif
    client.Dispose()
    app.Stop()
    running.Wait()
    Console.WriteLine("F# temporary HTTP passed")
    0
