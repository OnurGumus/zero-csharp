module Program
open System
open System.Net.Http
open Microsoft.AspNetCore.Builder
open ZeroScript

// docs:lookup
let price (client: HttpClient) (url: string) (id: int) =
    if id <= 0 then -1
    else
        use scope = Temporary.Open()
        use request =
            new HttpRequestMessage(HttpMethod.Get, url + id.ToString())
        match client.TrySend(request) with
        | true, reply, _ when reply.IsSuccessStatusCode ->
            let text = reply.Content.ReadAsString()
            let mutable cents = 0
            if Int32.TryParse(text, &cents) && cents >= 0 then cents else -1
        | _ -> -1
// docs:end

// docs:bind
let prepare (client: HttpClient) (url: string) =
    let host = ScriptHost()
    let api = host.Bind("api", client)
    if not (api.TryAdd("price", 1u, 10, fun http id -> price http url id)) then
        failwith "Could not register price"
    let vm = ScriptEngine(host)
    if vm.Compile("return api.price(input);".AsSpan())
       <> ScriptStatus.Ready then
        failwith "Invalid rule"
    vm

let quote (vm: ScriptEngine) (item: int) =
    if vm.Start(item, fuel = 12, permissions = 1u) = ScriptStatus.Running
       && vm.Run() = ScriptStatus.Completed then vm.Value
    else -1
// docs:end

#if REJECT
let mutable saved = 0

let badOutput (text: string) =
    use scope = Temporary.Open()
    Int32.TryParse(text, &saved)

let badText (digits: string) =
    use scope = Temporary.Open()
    let text = "1" + digits
    let mutable cents = 0
    if Int32.TryParse(text, &cents) then text else null

let badAsync (vm: ScriptEngine) =
    use scope = Temporary.Open()
    vm.RunAsync() |> ignore
#endif

[<EntryPoint>]
let main _ =
    use app = WebApplication.Create()
    app.MapGet("/price/21", fun () -> "42") |> ignore
    app.MapGet("/price/22", fun () -> "sold out") |> ignore
    app.MapGet("/price/23", fun () -> "-5") |> ignore
    app.MapGet("/price/24", fun () -> "2147483648") |> ignore
    app.MapGet("/price/25", fun () -> "0") |> ignore
    let server = app.RunAsync(0)
    let url = "http://127.0.0.1:" + string app.Port + "/price/"
    use client = new HttpClient(Timeout = TimeSpan.FromSeconds(2.0),
                                MaxResponseContentBufferSize = 32L)
    let vm = prepare client url
    if vm.Start(21) <> ScriptStatus.PermissionDenied then
        failwith "missing permission check"
    let mutable before = 0L
    for i = 0 to 100 do
        if quote vm 21 <> 42 || quote vm 22 <> -1 ||
           quote vm 23 <> -1 || quote vm 24 <> -1 ||
           quote vm 25 <> 0 || quote vm 26 <> -1 || quote vm 0 <> -1 then
            failwith "wrong price"
        if i = 0 then before <- GC.GetTotalAllocatedBytes()
    if GC.GetTotalAllocatedBytes() <> before then failwith "heap grew"
    app.Stop()
    server.Wait()
    Console.WriteLine("prices passed")
    0
