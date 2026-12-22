module Program

open System
open System.Net.Http
open System.Net.WebSockets
open System.Net.ServerSentEvents
open System.Threading.Channels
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
    // docs:cookie
    app.Use(fun (ctx: HttpContext) (next: RequestDelegate) ->
        ctx.Response.Headers.["X-Example"] <- "theme"
        next.Invoke(ctx))
    |> ignore
    app.MapPost("/theme", fun (ctx: HttpContext) ->
        let options = CookieOptions(Secure = true, HttpOnly = true,
                                    SameSite = SameSiteMode.None,
                                    Partitioned = true)
        ctx.Response.Cookies.Append("__Host-theme", "dark", options)
        Results.NoContent())
    |> ignore
    // docs:end
    // docs:sse
    app.MapGet("/events", fun () ->
        let updates = Channel.CreateBounded<SseItem<string>>(1)
        let item = SseItem<string>("ready", "progress",
                                   EventId = "1",
                                   ReconnectionInterval =
                                       Nullable(TimeSpan.FromSeconds(1.0)))
        updates.Writer.TryWrite(item) |> ignore
        updates.Writer.Complete()
        Results.ServerSentEvents(updates.Reader.ReadAllAsync()))
    |> ignore
    // docs:end
    // docs:websocket
    app.MapGet("/ws", fun (ctx: HttpContext) ->
        if not ctx.WebSockets.IsWebSocketRequest then Results.BadRequest()
        else
            let offers = ctx.WebSockets.WebSocketRequestedProtocols
            let selected = if offers.Contains("echo.v1") then "echo.v1" else null
            use socket = ctx.WebSockets.AcceptWebSocketAsync(selected).Result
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
        app.MapGet("/token", fun (ctx: HttpContext) ->
            Results.Text(if ctx.RequestAborted.CanBeCanceled then "ok" else "bad"))
        |> ignore
        app.MapGet("/optional", fun (ctx: HttpContext) ->
            let missing = isNull ctx.Request.Query.["q"] && isNull ctx.Request.Headers.["X-Missing"]
            Results.Text(if missing then "missing" else "sent"))
        |> ignore
        let running = app.RunAsync(0)
        use client = new HttpClient()
        let url = "http://127.0.0.1:" + string app.Port
        if client.GetStringAsync(url + "/token").Result <> "ok" then failwith "request token"
        if client.GetStringAsync(url + "/optional").Result <> "missing" then failwith "missing values"
        if client.GetStringAsync(url + "/hello/F%23").Result <> "Hello F#" then
            failwith "route"
        use theme = client.PostAsync(url + "/theme", new StringContent("")).Result
        if not (theme.Headers.Contains("Set-Cookie") && theme.Headers.Contains("X-Example")) then
            failwith "cookie middleware"
        let events = client.GetStringAsync(url + "/events").Result
        if events <> "event: progress\ndata: ready\nid: 1\nretry: 1000\n\n" then
            failwith "server-sent events"
        do
            let url = url + "/events"
            // docs:sseclient
            use client = new HttpClient()
            use stream = client.GetStreamAsync(url).Result
            let parser = SseParser.Create(stream)
            for item in parser.Enumerate() do
                Console.WriteLine(item.EventType + " " + item.Data)
            // docs:end
            if parser.LastEventId <> "1" then failwith "event ID"
        let endpoint = "ws://127.0.0.1:" + string app.Port + "/ws"
        // docs:wsclient
        use socket = new ClientWebSocket()
        socket.Options.AddSubProtocol("echo.v2")
        socket.Options.AddSubProtocol("echo.v1")
        socket.ConnectAsync(endpoint).Wait()
        if socket.SubProtocol = null then failwith "No echo protocol selected."
        let message = Text.Encoding.UTF8.GetBytes("hello")
        socket.SendAsync(ReadOnlyMemory<byte>(message),
                         WebSocketMessageType.Text, true).GetAwaiter().GetResult()
        let buffer = Array.zeroCreate<byte> 128
        let mutable used = 0
        let mutable reading = true
        while reading do
            let part = socket.ReceiveAsync(Memory<byte>(buffer).Slice(used)).Result
            if part.MessageType <> WebSocketMessageType.Text then
                failwith "Expected a text reply."
            used <- used + part.Count
            reading <- not part.EndOfMessage
            if reading && used = buffer.Length then failwith "Reply too long."
        let reply = Text.Encoding.UTF8.GetString(buffer, 0, used)
        socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye").Wait()
        // docs:end
        if socket.SubProtocol <> "echo.v1" then failwith "selected second offer"
        if reply <> "hello" then failwith "client echo"
        app.Stop()
        running.Wait()
        Console.WriteLine("F# server passed")
    0
