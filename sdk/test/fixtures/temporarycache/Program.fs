module Program
open System
open Microsoft.Extensions.Caching.Memory

// docs:batch
let total (products: string[]) =
    use scope = Temporary.Open()
    use prices = new MemoryCache(MemoryCacheOptions())
    let mutable sum = 0
    for product in products do
        let mutable price = 0
        if not (prices.TryGetValue<int>(product, &price)) then
            price <- product.Length * 100   // a slow lookup in real life
            prices.Set(product, price, TimeSpan.FromMinutes(10.0)) |> ignore
        sum <- sum + price
    sum
// docs:end

let store (product: string) =
    use scope = Temporary.Open()
    use cache = new MemoryCache(MemoryCacheOptions())
    let key = "price:" + product
    cache.Set(key, 550, TimeSpan.FromMinutes(10.0)) |> ignore
    let result = cache.Get<int>(key)
    cache.Remove(key)
    result

let readText (product: string) =
    use scope = Temporary.Open()
    use cache = new MemoryCache(MemoryCacheOptions())
    cache.Set("label", "item:" + product) |> ignore
    cache.Get<string>("label").Length

#if REJECT
let badText (product: string) =
    use scope = Temporary.Open()
    use cache = new MemoryCache(MemoryCacheOptions())
    cache.Set("label", "item:" + product) |> ignore
    cache.Get<string>("label")

let badCache () =
    use scope = Temporary.Open()
    new MemoryCache(MemoryCacheOptions())

let badOuter (cache: MemoryCache) (product: string) =
    use scope = Temporary.Open()
    cache.Set("price:" + product, 10) |> ignore

let badMixed (other: MemoryCache) useOther =
    use scope = Temporary.Open()
    use cache = new MemoryCache(MemoryCacheOptions())
    let target = if useOther then other else cache
    target.Set("coffee", 10) |> ignore

let badKey (key: obj) =
    use scope = Temporary.Open()
    use cache = new MemoryCache(MemoryCacheOptions())
    cache.Set(key, 10) |> ignore

let badLookup (cache: MemoryCache) (product: string) =
    use scope = Temporary.Open()
    let mutable price = 0
    cache.TryGetValue<int>("price:" + product, &price)

let badOptions (options: MemoryCacheOptions) =
    use scope = Temporary.Open()
    use cache = new MemoryCache(options)
    cache.Get<int>("coffee")
#endif

[<EntryPoint>]
let main _ =
    let products = [| "tea"; "coffee"; "tea" |]
    let mutable before = 0L
    for i = 0 to 100 do
        if total products <> 1200 || store "coffee" <> 550 || readText "tea" <> 8 then
            failwith "wrong cache result"
        if i = 0 then before <- GC.GetTotalAllocatedBytes()
    if GC.GetTotalAllocatedBytes() <> before then failwith "heap grew"
    Console.WriteLine("cache passed")
    0
