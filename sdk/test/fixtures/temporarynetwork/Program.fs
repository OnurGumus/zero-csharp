module Program

open System
open System.IO
open System.Net
open System.Net.Sockets
open System.Text

// docs:ask
let ask (port: int) =
    use scope = Temporary.Open()
    use client = new TcpClient()
    let server = IPEndPoint(IPAddress.Loopback, port)
    match client.Client.TryConnect(server) with
    | false, _ -> Console.WriteLine("no connection")
    | true, _ ->
        client.ReceiveTimeout <- 5000
        let stream = client.GetStream()
        stream.Write(ReadOnlySpan<byte>("hello"B))
        let reply: byte[] = Array.zeroCreate 5
        stream.ReadExactly(Span<byte>(reply))
        Console.WriteLine(Encoding.UTF8.GetString(reply))
// docs:end

// docs:connect
let connectOnce (port: int) =
    use scope = Temporary.Open()
    use socket = new Socket(AddressFamily.InterNetwork,
                            SocketType.Stream, ProtocolType.Tcp)
    let server = IPEndPoint(IPAddress.Loopback, port)
    let _, error = socket.TryConnect(server)
    error
// docs:end

// docs:deadline
let connectWithin (address: IPAddress) (port: int) (milliseconds: int) =
    use scope = Temporary.Open()
    use socket = new Socket(address.AddressFamily,
                            SocketType.Stream, ProtocolType.Tcp)
    let server = IPEndPoint(address, port)
    let _, error = socket.TryConnect(server, milliseconds)
    error
// docs:end

// docs:catch
let connected (port: int) =
    use scope = Temporary.Open()
    let error = Catch.Run(Action(fun () ->
        use socket = new Socket(AddressFamily.InterNetwork,
                                SocketType.Stream, ProtocolType.Tcp)
        socket.Connect(IPEndPoint(IPAddress.Loopback, port))))
    match error with null -> true | _ -> false
// docs:end

// docs:serve
let serveOne (listener: TcpListener) =
    use scope = Temporary.Open()
    let error = Catch.Run(Action(fun () ->
        use client = listener.AcceptTcpClient()
        let stream = client.GetStream()
        let buffer: byte[] = Array.zeroCreate 512
        let mutable n = stream.Read(buffer, 0, buffer.Length)
        while n > 0 do
            if buffer.[0] = byte '!' then
                raise (IOException("a bad request"))
            stream.Write(buffer, 0, n)
            n <- stream.Read(buffer, 0, buffer.Length)))
    match error with null -> true | _ -> false
// docs:end

// docs:dns
let showAddresses (host: string) =
    use scope = Temporary.Open()
    for address in Dns.GetHostAddresses(host) do
        Console.WriteLine(address.ToString())
// docs:end

let countAddresses (host: string) =
    use scope = Temporary.Open()
    Dns.GetHostAddresses(host).Length

let checkServer listener (port: int) bad =
    use peer = new TcpClient()
    peer.Client.Connect(IPEndPoint(IPAddress.Loopback, port))
    peer.ReceiveTimeout <- 5000
    let stream = peer.GetStream()
    let message = if bad then "!"B else "hello"B
    stream.Write(ReadOnlySpan<byte>(message))
    peer.Client.Shutdown(SocketShutdown.Send)
    let before = GC.GetTotalAllocatedBytes()
    if serveOne listener = bad then failwith "serve status"
    if GC.GetTotalAllocatedBytes() <> before then failwith "server heap grew"
    let reply: byte[] = Array.zeroCreate 5
    if not bad then
        stream.ReadExactly(Span<byte>(reply))
        if Encoding.UTF8.GetString(reply) <> "hello" then failwith "echo"
    if stream.Read(Span<byte>(reply)) <> 0 || stream.Error <> SocketError.Success then
        failwith "server did not close"

#if REJECT
let badClient (listener: TcpListener) =
    use scope = Temporary.Open()
    listener.AcceptTcpClient()

let badError (listener: TcpListener) =
    use scope = Temporary.Open()
    Catch.Run(Action(fun () ->
        use client = listener.AcceptTcpClient()
        raise (IOException("a bad request"))))

// Only the runtime's own exceptions are copied out of the scope.
type Refused(host: string) =
    inherit Exception()
    member _.Host = host

let badThrow (host: string) =
    use scope = Temporary.Open()
    if host.Length > 5 then raise (Refused(host.Trim()))

let badAddress (host: string) =
    use scope = Temporary.Open()
    (Dns.GetHostAddresses(host)).[0]

let badText (host: string) =
    use scope = Temporary.Open()
    (Dns.GetHostAddresses(host)).[0].ToString()

let badAlias (host: string) (other: IPAddress) =
    use scope = Temporary.Open()
    let addresses = Dns.GetHostAddresses(host)
    addresses.[0] <- other
    Console.WriteLine(addresses.[0].ToString())

let badSocket () =
    use scope = Temporary.Open()
    use client = new TcpClient()
    client.Client

let badStream () =
    use scope = Temporary.Open()
    use client = new TcpClient()
    client.GetStream()

let badEndpoint (endpoint: EndPoint) =
    use scope = Temporary.Open()
    use client = new TcpClient()
    let ok, _ = client.Client.TryConnect(endpoint)
    ok

let badTimedEndpoint (endpoint: EndPoint) =
    use scope = Temporary.Open()
    use client = new TcpClient()
    let ok, _ = client.Client.TryConnect(endpoint, 200)
    ok

let badTimedSocket (socket: Socket) =
    use scope = Temporary.Open()
    let server = IPEndPoint(IPAddress.Loopback, 80)
    let ok, _ = socket.TryConnect(server, 200)
    ok

let badOuter (client: TcpClient) =
    use scope = Temporary.Open()
    client.GetStream().Write(ReadOnlySpan<byte>("hello"B))

let badAsync (port: int) =
    use scope = Temporary.Open()
    use client = new TcpClient()
    client.ConnectAsync(IPAddress.Loopback, port) |> ignore
#endif

[<EntryPoint>]
let main _ =
    let listener = new TcpListener(IPAddress.Loopback, 0)
    listener.Start()
    let port = (listener.LocalEndpoint :?> IPEndPoint).Port
    if connectOnce port <> SocketError.Success then failwith "connect"
    listener.AcceptTcpClient().Dispose()
    if connectWithin IPAddress.Loopback port 5000 <> SocketError.Success then
        failwith "timed connect"
    listener.AcceptTcpClient().Dispose()
    if not (connected port) then failwith "callback"
    listener.AcceptTcpClient().Dispose()
    Fiber.Spawn(listener, fun (server: TcpListener) ->
        use peer = server.AcceptTcpClient()
        let stream = peer.GetStream()
        let bytes: byte[] = Array.zeroCreate 5
        stream.ReadExactly(Span<byte>(bytes))
        stream.Write(ReadOnlySpan<byte>(bytes))) |> ignore
    Fiber.Spawn(port, fun p ->
        if countAddresses "localhost" = 0 then failwith "resolve"
        ask p) |> ignore
    Fiber.Run()
    for _ in 1 .. 32 do
        checkServer listener port true
        checkServer listener port false
    listener.Stop()
    if serveOne listener then failwith "stopped listener"
    ask port
    showAddresses "127.0.0.1"
    showAddresses "::1"
    // Windows retries refused loopback connections. Keep a warm-up and
    // two measured rounds of all three refusals within the 45 s limit.
    let refusalRounds = if OperatingSystem.IsWindows() then 2 else 32
    let mutable before = 0L
    for i in 0 .. 32 do
        if connectWithin IPAddress.Loopback port 0 <> SocketError.TimedOut then
            failwith "connect deadline"
        if i <= refusalRounds then
            if connectWithin IPAddress.Loopback port 5000 <> SocketError.ConnectionRefused then
                failwith "timed refusal"
            if connectOnce port <> SocketError.ConnectionRefused || connected port then
                failwith "expected refusal"
        if countAddresses "localhost" = 0 then failwith "resolve"
        if i = 0 then before <- GC.GetTotalAllocatedBytes()
    if GC.GetTotalAllocatedBytes() <> before then failwith "heap grew"
    0
