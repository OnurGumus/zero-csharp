module Program
open System
open System.IO
open System.Security.Cryptography
open System.Text

// docs:check
let checkMessage (key: byte[]) (message: byte[]) (sent: byte[]) =
    use scope = Temporary.Open()
    let expected = HMACSHA256.HashData(key, message)
    CryptographicOperations.FixedTimeEquals(
        ReadOnlySpan<byte>(sent), ReadOnlySpan<byte>(expected))
// docs:end

// docs:id
let printRequestId () =
    use scope = Temporary.Open()
    let id = RandomNumberGenerator.GetBytes(16)
    Console.WriteLine(Convert.ToHexString(id))
// docs:end

// docs:message
let showMessage (key: byte[]) (plaintext: byte[]) =
    use scope = Temporary.Open()
    let nonce = RandomNumberGenerator.GetBytes(12)
    let ciphertext: byte[] = Array.zeroCreate plaintext.Length
    let tag: byte[] = Array.zeroCreate 16
    use cipher = new ChaCha20Poly1305(key)
    cipher.Encrypt(nonce, plaintext, ciphertext, tag)

    let back: byte[] = Array.zeroCreate ciphertext.Length
    cipher.Decrypt(nonce, ciphertext, tag, back)
    Console.WriteLine(Encoding.UTF8.GetString(back))
// docs:end

// docs:verify
let verifyFile (path: string) (signaturePath: string) (keyPath: string) =
    use scope = Temporary.Open()
    let data = File.ReadAllBytes(path)
    let signature = File.ReadAllBytes(signaturePath)
    let publicKey = File.ReadAllBytes(keyPath)
    use rsa = RSA.Create()
    let mutable read = 0
    rsa.ImportSubjectPublicKeyInfo(ReadOnlySpan<byte>(publicKey), &read)
    rsa.VerifyData(data, signature,
                   HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
// docs:end

#if REJECT
let badMac (key: byte[]) (data: byte[]) =
    use scope = Temporary.Open()
    HMACSHA256.HashData(key, data)

let badRandom () =
    use scope = Temporary.Open()
    RandomNumberGenerator.GetBytes(16)

let badHex (data: byte[]) =
    use scope = Temporary.Open()
    Convert.ToHexString(data)

let badFile (path: string) =
    use scope = Temporary.Open()
    File.ReadAllBytes(path)

let badRsa () =
    use scope = Temporary.Open()
    RSA.Create()

let badCipher (key: byte[]) =
    use scope = Temporary.Open()
    new ChaCha20Poly1305(key)

let badImport (rsa: RSA) (publicKey: byte[]) =
    use scope = Temporary.Open()
    let mutable read = 0
    rsa.ImportSubjectPublicKeyInfo(ReadOnlySpan<byte>(publicKey), &read)

let badOuter (cipher: ChaCha20Poly1305) (nonce: byte[]) (data: byte[]) =
    use scope = Temporary.Open()
    let ciphertext: byte[] = Array.zeroCreate data.Length
    let tag: byte[] = Array.zeroCreate 16
    cipher.Encrypt(nonce, data, ciphertext, tag)
#endif

[<EntryPoint>]
let main _ =
    let key = RandomNumberGenerator.GetBytes(32)
    let message = "pay 10 to Ada"B
    let changed = "pay 90 to Ada"B
    let sent = HMACSHA256.HashData(key, message)
    let text = "meet at noon"B
    let mutable before = 0L
    for i in 0 .. 16 do
        if not (checkMessage key message sent) || checkMessage key changed sent then
            failwith "unexpected HMAC result"
        printRequestId ()
        showMessage key text
        if not (verifyFile "data.txt" "data.sig" "public.der") ||
           verifyFile "changed.txt" "data.sig" "public.der" then
            failwith "unexpected signature result"
        if i = 0 then before <- GC.GetTotalAllocatedBytes()
    if GC.GetTotalAllocatedBytes() <> before then failwith "heap grew"
    0
