module Program

open System
open System.Net.WebSockets

// docs:ask
let ask (url: string) (text: string) timeout =
    use scope = Temporary.Open()
    let error = Catch.Run(Action(fun () ->
        let reply = ClientWebSocket.ExchangeText(url, text, 128, timeout)
        Console.WriteLine(reply)))
    match error with
    | null -> ()
    | :? OperationCanceledException -> Console.WriteLine("No answer in time.")
    | _ -> Console.WriteLine("WebSocket exchange failed.")
// docs:end

#if REJECT
let badReply (url: string) =
    use scope = Temporary.Open()
    ClientWebSocket.ExchangeText(url, "hello", 128, 5000)

let badSocket (url: string) =
    use scope = Temporary.Open()
    (new ClientWebSocket()).ConnectAsync(url) |> ignore
#endif

[<EntryPoint>]
let main (args: string[]) =
    let url = args.[0]
    let mutable before = 0L
    for i = 0 to 14 do
        ask url "hello" (if i % 7 = 6 then 1000 else 5000)
        if i = 6 then before <- GC.GetTotalAllocatedBytes()
    if GC.GetTotalAllocatedBytes() <> before then
        failwith "Kept a WebSocket conversation."
    0
