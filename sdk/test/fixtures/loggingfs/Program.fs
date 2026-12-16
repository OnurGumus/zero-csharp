module Program

open System
open System.IO
open System.Text
open Zero.Logging

let allocated () =
#if ZERO_DOTNET
    GC.GetAllocatedBytesForCurrentThread()
#else
    GC.GetTotalAllocatedBytes()
#endif

let emit (log: Logger) (i: int) =
    log.Info("Test").Int("i", i).Bool("ok", true).String("s", "ø").Write()

[<EntryPoint>]
let main _ =
    use output = new MemoryStream()
    // docs:order
    let log = Logger(output, LogLevel.Info)
    let written =
        log.Info("OrderCreated")
            .Int("orderId", 42)
            .String("customer", "Alice")
            .Float("amount", 125.50)
            .Write()
    // docs:end
    let expected =
        "{\"level\":\"info\",\"event\":\"OrderCreated\",\"orderId\":42," +
        "\"customer\":\"Alice\",\"amount\":125.5}\n"
    if not written || Encoding.UTF8.GetString(output.ToArray()) <> expected then
        failwith "JSON Lines"
    let discard = Logger(Stream.Null)
    if not (emit discard 0) then failwith "warmup"
    let before = allocated ()
    for i = 1 to 1000 do
        if not (emit discard i) then failwith "write"
        if discard.Debug("ignored").Int("i", i).Write() then failwith "filter"
    if allocated () <> before then failwith "allocated"
    printfn "logging passed"
    0
