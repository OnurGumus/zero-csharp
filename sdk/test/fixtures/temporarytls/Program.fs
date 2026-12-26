module Program

open System
open System.IO
open System.Net
open System.Net.Security
open System.Net.Sockets

// docs:fetch
let fetch (address: IPAddress) (port: int) (host: string) (request: byte[]) =
    use scope = Temporary.Open()
    use tcp = new TcpClient()
    let server = IPEndPoint(address, port)
    match tcp.Client.TryConnect(server) with
    | false, _ -> false
    | true, _ ->
        use tls = new SslStream(tcp.GetStream())
        let options = SslClientAuthenticationOptions(TargetHost = host)
        let mutable error: string = null
        if not (tls.TryAuthenticateAsClient(options, &error)) then
            Console.WriteLine(error)
            false
        else
            tls.Write(request, 0, request.Length)
            use reader = new StreamReader(tls)
            match reader.ReadLine() with
            | null -> false
            | line ->
                Console.WriteLine(line)
                true
// docs:end

#if REJECT
let badError () =
    use scope = Temporary.Open()
    use tcp = new TcpClient()
    use tls = new SslStream(tcp.GetStream())
    let mutable error: string = null
    tls.TryAuthenticateAsClient(SslClientAuthenticationOptions(), &error) |> ignore
    error

let badLine () =
    use scope = Temporary.Open()
    use tcp = new TcpClient()
    use tls = new SslStream(tcp.GetStream())
    use reader = new StreamReader(tls)
    reader.ReadLine()

let badStream (inner: Stream) =
    use scope = Temporary.Open()
    use tls = new SslStream(inner)
    ()

let badOptions (options: SslClientAuthenticationOptions) =
    use scope = Temporary.Open()
    use tcp = new TcpClient()
    use tls = new SslStream(tcp.GetStream())
    let mutable error: string = null
    tls.TryAuthenticateAsClient(options, &error)

let badCallback (callback: RemoteCertificateValidationCallback) =
    use scope = Temporary.Open()
    let options = SslClientAuthenticationOptions()
    options.RemoteCertificateValidationCallback <- callback
#endif

[<EntryPoint>]
let main (args: string[]) =
    let port = Int32.Parse(args.[0])
    let address = IPAddress.Loopback
    let request = "GET / HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n\r\n"B
    let mutable before = 0L
    for i in 0 .. 10 do
        if not (fetch address port "127.0.0.1" request) ||
           fetch address port "wrong.invalid" request then
            failwith "unexpected TLS result"
        if i = 0 then before <- GC.GetTotalAllocatedBytes()
    if GC.GetTotalAllocatedBytes() <> before then failwith "heap grew"
    0
