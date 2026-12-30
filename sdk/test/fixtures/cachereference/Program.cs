using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Caching.Memory;

using var cache = new MemoryCache(new MemoryCacheOptions());
for (int i = 0; i < 2; i++)
    Console.WriteLine(cache.GetOrCreate("price", static entry =>
    {
        Console.WriteLine("looking up");
        return 300;
    }));
for (int i = 0; i < 2; i++)
#if !ZERO_DOTNET || ZERO_DOTNET_BCL // Microsoft's method takes .NET's Task
    Console.WriteLine(await cache.GetOrCreateAsync("weight", static async entry =>
    {
        await Task.Delay(1);
#else
    Console.WriteLine(cache.GetOrCreate("weight", static entry =>
    {
#endif
        Console.WriteLine("weighing");
        return 7;
    }));
