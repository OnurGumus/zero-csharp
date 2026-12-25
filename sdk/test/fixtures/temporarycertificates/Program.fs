module Program
open System
open System.Security.Cryptography
open System.IO
open System.Security.Cryptography.X509Certificates

// docs:read
let canRead (data: byte[]) =
    use scope = Temporary.Open()
    let error = Catch.Run(Action(fun () ->
        use certificate = new X509Certificate2(data)
        ()))
    match error with
    | null -> true
    | _ -> false
// docs:end

// docs:check
let isTrusted (pem: string) (issuerPem: string) (host: string) =
    use scope = Temporary.Open()
    let trusted = [| false |]
    let error =
        Catch.Run(Action(fun () ->
            use leaf = X509Certificate2.CreateFromPem(pem)
            use issuer = X509Certificate2.CreateFromPem(issuerPem)
            use chain = new X509Chain()
            chain.ChainPolicy.ExtraStore.Add(issuer) |> ignore
            // Check the server authentication purpose.
            chain.ChainPolicy.ApplicationPolicy.Add(
                Oid("1.3.6.1.5.5.7.3.1")) |> ignore
            chain.ChainPolicy.RevocationMode <- X509RevocationMode.NoCheck
            trusted.[0] <- chain.Build(leaf) && leaf.MatchesHostname(host)))
    match error with
    | null -> trusted.[0]
    | _ -> false
// docs:end

#if REJECT
let badCertificate (pem: string) =
    use scope = Temporary.Open()
    X509Certificate2.CreateFromPem(pem)

let badStore () =
    use scope = Temporary.Open()
    use chain = new X509Chain()
    chain.ChainPolicy.ExtraStore

let badIssuer (store: X509Certificate2Collection) (pem: string) =
    use scope = Temporary.Open()
    store.Add(X509Certificate2.CreateFromPem(pem)) |> ignore

let badPurpose (purposes: OidCollection) =
    use scope = Temporary.Open()
    purposes.Add(Oid("1.3.6.1.5.5.7.3.1")) |> ignore

let badPolicy (policy: X509ChainPolicy) =
    use scope = Temporary.Open()
    use chain = new X509Chain()
    chain.ChainPolicy <- policy

let badError (data: byte[]) =
    use scope = Temporary.Open()
    Catch.Run(Action(fun () ->
        use certificate = new X509Certificate2(data)
        ()))
#endif

[<EntryPoint>]
let main _ =
    let leaf = File.ReadAllText("server.pem")
    let issuer = File.ReadAllText("root.pem")
    let der = File.ReadAllBytes("server.der")
    let garbage = [| 0x30uy; 0x82uy; 0x01uy; 0x00uy; 0x02uy; 0x01uy |]
    let mutable before = 0L
    for i in 0 .. 16 do
        if not (canRead der) || canRead garbage ||
           not (isTrusted leaf issuer "127.0.0.1") ||
           isTrusted leaf issuer "wrong.invalid" ||
           isTrusted "bad" issuer "127.0.0.1" ||
           isTrusted leaf "bad" "127.0.0.1" then
            failwith "unexpected certificate result"
        if i = 0 then before <- GC.GetTotalAllocatedBytes()
    if GC.GetTotalAllocatedBytes() <> before then failwith "heap grew"
    0
