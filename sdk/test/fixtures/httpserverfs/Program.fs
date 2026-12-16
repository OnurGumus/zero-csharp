module Program

open System
open System.Net.Http
open System.Net.WebSockets
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Http

[<EntryPoint>]
let main (args: string[]) =
    // docs:server
    use app = WebApplication.Create()
    app.MapGet("/", fun () -> "Hello!") |> ignore
    app.MapGet("/hello/{name}", fun (ctx: HttpContext) ->
        Results.Text("Hello " + ctx.Request.RouteValues.["name"]))
    |> ignore
    // docs:end
    // docs:websocket
    app.MapGet("/ws", fun (ctx: HttpContext) ->
        if not ctx.WebSockets.IsWebSocketRequest then Results.BadRequest()
        else
            use socket = ctx.WebSockets.AcceptWebSocketAsync().Result
            let buffer = Array.zeroCreate<byte> 1023
            let mutable reading = true
            while reading do
                let part = socket.ReceiveAsync(Memory<byte>(buffer)).Result
                if part.MessageType = WebSocketMessageType.Close then
                    reading <- false
                else
                    let data = ReadOnlyMemory<byte>(buffer, 0, part.Count)
                    socket.SendAsync(data, part.MessageType, part.EndOfMessage)
                        .GetAwaiter().GetResult()
            Results.Ok())
    |> ignore
    // docs:end
    if args.Length > 0 then app.Run(int args.[0])
    else
        let running = app.RunAsync(0)
        use client = new HttpClient()
        let url = "http://127.0.0.1:" + string app.Port
        if client.GetStringAsync(url + "/hello/F%23").Result <> "Hello F#" then
            failwith "route"
        app.Stop()
        running.Wait()
        Console.WriteLine("F# server passed")
    0
