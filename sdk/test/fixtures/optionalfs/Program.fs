module Program

open System
open System.IO
open System.IO.Compression
open System.Net
open System.Net.Http
open Microsoft.Extensions.Caching.Memory

// docs:temporary-cache
let cachedLength (cache: MemoryCache) (key: string) =
    use scope = Temporary.Open()
    let text = cache.CheckedStrings.Get<string>(key)
    if isNull text then 0 else text.Length
// docs:end

[<EntryPoint>]
let main (args: string[]) =
    // docs:cache
    use cache = new MemoryCache(MemoryCacheOptions())
    let options =
        MemoryCacheEntryOptions()
            .SetAbsoluteExpiration(TimeSpan.FromMinutes(10.0))
            .SetSlidingExpiration(TimeSpan.FromMinutes(2.0))
    cache.Set("answer", 42, options) |> ignore
    let answer = cache.Get<int>("answer")
    // docs:end
    if answer <> 42 then failwith "cache"
    use strings = new MemoryCache(MemoryCacheOptions(CopyStrings = true))
    strings.Set("tea", "tea costs 300") |> ignore
    if cachedLength strings "tea" <> 13 || cachedLength strings "coffee" <> 0 then
        failwith "temporary cache read"
    do
        use file = new FileStream("item.txt", FileMode.CreateNew, FileAccess.Write)
        file.WriteByte(42uy)
    // docs:archive
    do
        use file = ZipFile.Open("test.zip", ZipArchiveMode.Create)
        file.CreateEntryFromFile("item.txt", "item") |> ignore
    do
        use file = ZipFile.OpenRead("test.zip")
        file.GetEntry("item").ExtractToFile("copy.txt")
    // docs:end
    if File.ReadAllBytes("copy.txt").[0] <> 42uy then failwith "archive"
    File.Delete("copy.txt") |> ignore
    File.Delete("test.zip") |> ignore
    File.Delete("item.txt") |> ignore
    // docs:decompression
    let handler = new SocketsHttpHandler()
    handler.AutomaticDecompression <-
        DecompressionMethods.GZip ||| DecompressionMethods.Deflate
    use http = new HttpClient(handler)
    // docs:end
    let canceled = System.Threading.CancellationToken(true)
    if not (http.GetAsync("http://localhost/", canceled).IsCanceled) then
        failwith "canceled HTTP request"
    if args.Length = 1 then
        let url = args.[0]
        // docs:http
        use client = new HttpClient()
        use request = new HttpRequestMessage(HttpMethod.Get, url)
        match client.TrySend(request) with
        | true, reply, _ when reply.IsSuccessStatusCode ->
            Console.WriteLine(reply.Content.ReadAsString())
        | true, reply, _ -> Console.WriteLine(int reply.StatusCode)
        | false, _, error -> Console.WriteLine(error)
        // docs:end
    Console.WriteLine("F# packages passed")
    0
