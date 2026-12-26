module Program

open System
open System.Net.Http
open System.Net.ServerSentEvents
open Microsoft.AspNetCore.Builder

// docs:event
let printNext (reader: SseReader) =
    use scope = Temporary.Open()
    let item = reader.Read()
    if isNull item.Data then false
    else
        Console.WriteLine(item.EventType + " " + item.Data)
        true
// docs:end

// docs:feed
let listen (client: HttpClient) (url: string) =
    use scope = Temporary.Open()
    use reply = client.Get(url, HttpCompletionOption.ResponseHeadersRead)
    if not reply.IsSuccessStatusCode then -1
    else
        let reader = new SseReader(reply)
        let mutable count = 0
        while printNext reader do count <- count + 1
        count
// docs:end

let size (reader: SseReader) =
    use scope = Temporary.Open()
    let item = reader.Read()
    if isNull item.Data then -1
    elif item.EventId <> "42" || item.EventType <> "tick" then -2
    else item.Data.Length

#if REJECT
let badText (reader: SseReader) =
    use scope = Temporary.Open()
    reader.Read().Data

let badItem (reader: SseReader) =
    use scope = Temporary.Open()
    reader.Read()

let badReader (client: HttpClient) (url: string) =
    use scope = Temporary.Open()
    use reply = client.Get(url, HttpCompletionOption.ResponseHeadersRead)
    new SseReader(reply)

let badCursor (cursor: System.Collections.Generic.IEnumerator<SseItem<string>>) =
    use scope = Temporary.Open()
    cursor.MoveNext()

let mutable saved: SseReader = null
let save (reader: SseReader) =
    use scope = Temporary.Open()
    saved <- reader
    true

let badSave (client: HttpClient) (url: string) =
    use scope = Temporary.Open()
    use reply = client.Get(url, HttpCompletionOption.ResponseHeadersRead)
    save (new SseReader(reply))
#endif

[<EntryPoint>]
let main _ =
    let app = WebApplication.Create()
    app.MapGet("/", fun () ->
        "event: tick\ndata: 3\n\nevent: tick\ndata: 2\n\n" +
        "event: tick\ndata: 1\n\ndata:\n\ndata: one\ndata: two\n\ndata: unfinished") |> ignore
    let row = "id: 42\nevent: tick\ndata: " + String('a', 5000) + "\n\n"
    let text = System.Text.StringBuilder()
    for i in 0 .. 100 do text.Append(row) |> ignore
    let body = text.ToString()
    app.MapGet("/long", fun () -> body) |> ignore
    let running = app.RunAsync(0)
    let url = "http://127.0.0.1:" + string app.Port + "/"
    use client = new HttpClient()
    let missing = url + "missing"
    let mutable before = 0L
    for i in 0 .. 10 do
        if listen client url <> 5 || listen client missing <> -1 then
            failwith "wrong event count"
        if i = 0 then before <- GC.GetTotalAllocatedBytes()
    if GC.GetTotalAllocatedBytes() <> before then failwith "kept a connection"
    use reply = client.Get(url + "long", HttpCompletionOption.ResponseHeadersRead)
    let reader = new SseReader(reply)
    for i in 0 .. 100 do
        if size reader <> 5000 then failwith "bad event"
        if i = 0 then before <- GC.GetTotalAllocatedBytes()
    if size reader <> -1 || GC.GetTotalAllocatedBytes() <> before then
        failwith "kept an event"
    app.Stop()
    running.Wait()
    0
