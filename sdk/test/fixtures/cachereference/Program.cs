using System;
using Microsoft.Extensions.Caching.Memory;

using var cache = new MemoryCache(new MemoryCacheOptions());
for (int i = 0; i < 2; i++)
    Console.WriteLine(cache.GetOrCreate("price", static entry =>
    {
        Console.WriteLine("looking up");
        return 300;
    }));
