---
title: Cache values
index: 3
---

# Cache values

Your program asks a database or another server for the same thing many times, and the answer rarely changes. A cache
keeps the answer in memory for some time, so that only the first question is slow. This page shows how to do that with
`MemoryCache`, the class that .NET programs use for it. It also shows how to use the cache in an HTTP server, where you
have to copy what you store.

## Add the package

You need SDK 0.23.0 or later. Add this to your project file, inside `<Project>`:

```xml
<ItemGroup Condition="'$(ZeroTarget)' != 'dotnet'">
  <PackageReference Include="ZeroCSharp.MemoryCache" Version="$(ZeroSdkVersion)" />
</ItemGroup>
```

[Optional libraries](optional-libraries.html#add-a-package) explains the two parts with `$`. If you also build the project
as a .NET program, add the original package, `Microsoft.Extensions.Caching.Memory`, for that build.

## Compute a value only once

The function `PriceOf` stands for a slow query. It prints a line when it really does the work, so that you can see how
often that happens:

```csharp no-sample
using System;
using Microsoft.Extensions.Caching.Memory;

using var cache = new MemoryCache(new MemoryCacheOptions());
Console.WriteLine(PriceOf(cache, "tea"));
Console.WriteLine(PriceOf(cache, "tea"));

static int PriceOf(MemoryCache cache, string product) =>
    cache.GetOrCreate(product, static entry =>
    {
        string name = (string)entry.Key;    // the product
        entry.SetAbsoluteExpiration(TimeSpan.FromMinutes(10));
        Console.WriteLine($"looking up {name}");
        return name.Length * 100;    // a slow query in real life
    });
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
open System
open Microsoft.Extensions.Caching.Memory

let cache = new MemoryCache(MemoryCacheOptions())

// Made once. It takes the product from the entry.
let lookUp =
    Func<ICacheEntry, int>(fun entry ->
        let product = entry.Key :?> string
        entry.SetAbsoluteExpiration(TimeSpan.FromMinutes(10.0)) |> ignore
        printfn "looking up %s" product
        product.Length * 100)   // a slow query in real life

let priceOf (product: string) = cache.GetOrCreate(product, lookUp)

printfn "%d" (priceOf "tea")
printfn "%d" (priceOf "tea")
```

```text
looking up tea
300
300
```

The first argument of `GetOrCreate` is the **key**, the name under which the value is stored. The cache looks for it. If it
finds a value, you get that value. If not, the cache calls your function, stores the result under the key and returns it.
That is why the second call prints no `looking up` line.

**This `PriceOf` can run a million times.** When the value is in the cache, the call creates no object. That is why the
function takes the product from `entry.Key`. If it used the variable `product` from outside, the program would make a new
function object for each call, also when the value is there already. It is about 70 bytes, and a native Zero program has no
garbage collector to free it. In C#, the word `static` makes the compiler refuse such a use. In F#, `lookUp` is made once,
outside `priceOf`.

The cache itself is made once, at the start of the program, and lives as long as the program does.

`SetAbsoluteExpiration` says how long the value may be used. After ten minutes it counts as gone, and the next call
computes it again. If you set no time, the value stays until you remove it.

If the function has to wait, for example for a database, use `GetOrCreateAsync` with an `async` function in C# or a
`task { }` in F#.

**Two tasks that ask at the same moment can both compute the value.** The cache doesn't make the second one wait for the
first.

## Store and read a value yourself

You can also do the steps one by one:

```csharp no-sample
if (!cache.TryGetValue("coffee", out int price))
    Console.WriteLine("coffee isn't in the cache");
cache.Set("coffee", 550, TimeSpan.FromMinutes(10));
if (cache.TryGetValue("coffee", out price))
    Console.WriteLine($"coffee: {price}");
cache.Remove("coffee");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let show () =
    match cache.TryGetValue<int>("coffee") with
    | true, price -> printfn "coffee: %d" price
    | false, _ -> printfn "coffee isn't in the cache"

show ()
cache.Set("coffee", 550, TimeSpan.FromMinutes(10.0)) |> ignore
show ()
cache.Remove("coffee")
```

```text
coffee isn't in the cache
coffee: 550
```

There is also `cache.Get<int>("coffee")`. If the key isn't there, it returns 0 for a number and `null` for an object. If 0
or `null` can also be a real answer, use `TryGetValue`.

Each timed `Set` above allocates about 96 bytes for the options and 24 bytes to box
the number. Removing the entry leaves those objects in memory. If the cache has
to survive across requests, reuse the options as in the [server below](#use-a-cache-in-an-http-server).

## Free a cache after each batch

If you only need prices for one order, open a [temporary scope](../memory/temporary-scopes.html)
and create the cache inside it. For an order of tea, coffee and tea, the code
below looks up two prices and returns 1200. The next order starts with an empty cache.

This example needs a native SDK build newer than 0.27.0 and the matching
`ZeroCSharp.MemoryCache` package. Import `System` and `Microsoft.Extensions.Caching.Memory`.

<!-- sample: sdk/test/fixtures/temporarycache/Program.cs batch -->
```csharp
static int Total(string[] products)
{
    using var scope = Temporary.Open();
    using var prices = new MemoryCache(new MemoryCacheOptions());
    int total = 0;
    foreach (string product in products)
    {
        if (!prices.TryGetValue(product, out int price))
        {
            price = product.Length * 100;   // a slow lookup in real life
            prices.Set(product, price, TimeSpan.FromMinutes(10));
        }
        total += price;
    }
    return total;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarycache/Program.fs batch -->
```fsharp no-check reason="the temporary_cache SDK test builds and runs it"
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
```

The cache is disposed first. Then the scope reclaims the cache, its entries and
the options. Only the total leaves the function. The product names belong to the caller.

Use fresh default options and string keys. The checker accepts `Set` and `Get`
for numbers of type `int` and for strings. Read any cached string before the
scope ends. For an integer that could be zero, use `TryGetValue` with a local
variable as above. The checker cannot verify a `GetOrCreate` callback here.

## Choose how long a value stays

There are two kinds of time limits, and you can use both together:

- An **absolute** limit counts from the moment when you store the value.
- A **sliding** limit starts again each time somebody reads the value. It removes values that nobody uses.

This value goes away two minutes after it was last read, and at the latest ten minutes after it was stored:

<!-- sample: sdk/test/fixtures/optional/Program.cs cache -->
```csharp no-check reason="Built by the optional_libraries SDK test with the NuGet packages"
using var cache = new MemoryCache(new MemoryCacheOptions());
var options = new MemoryCacheEntryOptions()
    .SetAbsoluteExpiration(TimeSpan.FromMinutes(10))
    .SetSlidingExpiration(TimeSpan.FromMinutes(2));
cache.Set("answer", 42, options);
int answer = cache.Get<int>("answer");
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/optionalfs/Program.fs cache -->
```fsharp no-check reason="Built by the optional_libraries SDK test with the NuGet packages"
use cache = new MemoryCache(MemoryCacheOptions())
let options =
    MemoryCacheEntryOptions()
        .SetAbsoluteExpiration(TimeSpan.FromMinutes(10.0))
        .SetSlidingExpiration(TimeSpan.FromMinutes(2.0))
cache.Set("answer", 42, options) |> ignore
let answer = cache.Get<int>("answer")
```

`answer` is 42. A sliding limit alone can keep an old value for ever, if it is read often enough. So add an absolute limit
if the value can change.

The cache looks at the time only when you use it. At most once a minute, such a call also removes all the other values
that are too old. No timer does this in the background.

## Limit how much the cache holds

Without a limit, a cache with many different keys grows and grows. Set a `SizeLimit`, and say for each value how much it
counts:

```csharp no-sample
using var small = new MemoryCache(
    new MemoryCacheOptions { SizeLimit = 2 });
var one = new MemoryCacheEntryOptions().SetSize(1);
small.Set("a", 1, one);
small.Set("b", 2, one);
small.Set("c", 3, one);
Console.WriteLine(small.TryGetValue("c", out int _));
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let small = new MemoryCache(MemoryCacheOptions(SizeLimit = 2L))
let one = MemoryCacheEntryOptions().SetSize(1L)
for key in [ "a"; "b"; "c" ] do
    small.Set(key, 1, one) |> ignore
printfn "%b" (fst (small.TryGetValue<int>("c")))
```

It prints `False` in C# and `false` in F#. **When the cache is full, a new value isn't stored.** The old ones stay, and
there is no error. To make room, call `small.Compact(0.5)`. It removes about half of the values: first those that are too
old, then those with a low `Priority`, and then those that weren't used for the longest time.

The unit of the size is up to you. Here every value counts as 1, so the limit is a number of values. You could also use the
number of bytes. If there is a limit, each value needs a size. Without one, `Set` throws an exception with the message
`An entry must specify a size when a size limit is set.`

## Use a cache in an HTTP server

In a server, everything that you store in the cache must go into memory that stays. To see why, you need to know how the
[HTTP server](../network/serve-http.html) uses memory. A native Zero program has no garbage collector. So the server puts
everything that a request creates into one block of memory, and frees the whole block after the answer is sent. The cache
lives longer than that. If it kept an object from that block, it would later point to memory that is no longer there.

The program stops at the next request that finds the key, with this message in a Debug build:

```text
Arena.PageProtection: memory was used after Arena.Restore, or the end of a scope, freed it
```

This server stores copies, so it works:

```csharp no-sample
using System;
using System.Runtime;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;

var cache = new MemoryCache(new MemoryCacheOptions());
// Made once and used for every value.
var tenMinutes = new MemoryCacheEntryOptions()
    .SetAbsoluteExpiration(TimeSpan.FromMinutes(10));
using var app = WebApplication.Create();
app.MapGet("/price/{product}", ctx =>
{
    string product = ctx.Request.RouteValues["product"];
    if (!cache.TryGetValue(product, out string text))
    {
        text = $"{product} costs {product.Length * 100}";
        // Copies that stay when this request's memory is freed.
        using (ObjectAllocator.Lasting())
            cache.Set(new string(product.AsSpan()),
                new string(text.AsSpan()), tenMinutes);
    }
    return Results.Text(text);
});
app.Run(5080);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
open System
open System.Runtime
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Http
open Microsoft.Extensions.Caching.Memory

let cache = new MemoryCache(MemoryCacheOptions())
// Made once and used for every value.
let tenMinutes =
    MemoryCacheEntryOptions()
        .SetAbsoluteExpiration(TimeSpan.FromMinutes(10.0))

let remember (key: string) (value: string) =
    // Copies that stay when this request's memory is freed.
    use _ = ObjectAllocator.Lasting()
    cache.Set(String(key.AsSpan()), String(value.AsSpan()), tenMinutes)
    |> ignore

let app = WebApplication.Create()
app.MapGet("/price/{product}", fun (ctx: HttpContext) ->
    let product = ctx.Request.RouteValues["product"]
    match cache.TryGetValue<string>(product) with
    | true, text -> Results.Text(text)
    | false, _ ->
        let text = $"{product} costs {product.Length * 100}"
        remember product text
        Results.Text(text)) |> ignore
app.Run(5080)
```

`http://localhost:5080/price/tea` answers `tea costs 300` each time. The project needs the packages
`ZeroCSharp.HttpServer` and `ZeroCSharp.MemoryCache`.

- Objects that you create between `ObjectAllocator.Lasting()` and the end of its block go into memory that no request
  frees. `new string(text.AsSpan())` creates such an object: a new string with the same characters.
- **The key must be copied too.** It comes from the request, like the value.
- **A number needs `Lasting()` as well.** It needs no copy, but the cache keeps it in a small object, and that object must not
  be in the request's memory either.
- **`tenMinutes` is made once.** If you pass a `TimeSpan` to `Set` instead, it makes a new options object for each value, and
  inside `Lasting()` that object stays too.
- **Don't use `GetOrCreate` in a handler.** It stores the key that you give it, and that key comes from the request. If you make
  a copy first, inside `Lasting()`, every request leaves one more copy behind, even when the value is in the cache already. With
  `TryGetValue` and `Set`, as above, you make copies only when there is something new to store.

<a id="cache-values"></a>

## The cache doesn't free memory

`Remove`, `Compact` and the time limits take a value out of the cache, but the memory of the value isn't freed. The cache
can't know whether another part of the program still uses the object.

In the server above, each copy therefore stays until the program ends. A new product left about 350 bytes, and a request
for a product that is in the cache left none. That is fine for a few hundred products that are looked
up again every ten minutes. It isn't fine for millions of different keys, because the server grows with each of them. For
such data use a [database](databases.html).

Putting a number in the cache creates a small object of about 24 bytes, which also stays. Reading a value
creates nothing.

Create a shared cache when the server starts. A [cache for one batch](#free-a-cache-after-each-batch)
can live inside a handler if the handler finishes using it before the scope ends.

## What is different from .NET

- There are no callbacks when a value is removed (`RegisterPostEvictionCallback`), and no change tokens.
- In .NET, the garbage collector frees a removed value. Here you have to think about it, as described above.

The package also works in a [WASI](../../concepts/glossary.html#wasi) program.

See also: [Serve an HTTP API](../network/serve-http.html) and [Find memory leaks](../memory/find-memory-leaks.html).

## In the zero-csharp repository

This section is for people working on zero-csharp itself. The code is in `sdk/ZeroCSharp.MemoryCache/`, and
`sdk/test/run.sh optional_libraries temporary_cache` tests it. The size checks for the entries are
[proved](../errors/library-proofs.html#prove-the-optional-libraries-size-checks) with DotNetProve.
