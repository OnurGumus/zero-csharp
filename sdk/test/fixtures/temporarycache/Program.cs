using System;
using Microsoft.Extensions.Caching.Memory;

static class Program
{
    // docs:batch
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
    // docs:end

    static int Store(string product)
    {
        using var scope = Temporary.Open();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        string key = "price:" + product;
        cache.Set(key, 550, TimeSpan.FromMinutes(10));
        int result = cache.Get<int>(key);
        cache.Remove(key);
        return result;
    }

    static int ReadText(string product)
    {
        using var scope = Temporary.Open();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        cache.Set("label", "item:" + product);
        return cache.Get<string>("label").Length;
    }

#if REJECT
    static string BadText(string product)
    {
        using var scope = Temporary.Open();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        cache.Set("label", "item:" + product);
        return cache.Get<string>("label");
    }

    static MemoryCache BadCache()
    {
        using var scope = Temporary.Open();
        return new MemoryCache(new MemoryCacheOptions());
    }

    static void BadOuter(MemoryCache cache, string product)
    {
        using var scope = Temporary.Open();
        cache.Set("price:" + product, 10);
    }

    static void BadMixed(MemoryCache other, bool useOther)
    {
        using var scope = Temporary.Open();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var target = useOther ? other : cache;
        target.Set("coffee", 10);
    }

    static void BadKey(object key)
    {
        using var scope = Temporary.Open();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        cache.Set(key, 10);
    }

    static bool BadLookup(MemoryCache cache, string product)
    {
        using var scope = Temporary.Open();
        return cache.TryGetValue("price:" + product, out int price);
    }

    static int BadOptions(MemoryCacheOptions options)
    {
        using var scope = Temporary.Open();
        using var cache = new MemoryCache(options);
        return cache.Get<int>("coffee");
    }
#endif

    static void Main()
    {
        string[] products = { "tea", "coffee", "tea" };
        long before = 0;
        for (int i = 0; i <= 100; i++)
        {
            if (Total(products) != 1200 || Store("coffee") != 550 || ReadText("tea") != 8)
                throw new Exception("wrong cache result");
            if (i == 0) before = GC.GetTotalAllocatedBytes();
        }
        if (GC.GetTotalAllocatedBytes() != before) throw new Exception("heap grew");
        Console.WriteLine("cache passed");
    }
}
