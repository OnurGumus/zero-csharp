using System;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using Microsoft.Extensions.Caching.Memory;

sealed class TestClock : TimeProvider
{
    public int Seconds;
    public int Calls;
    public override DateTimeOffset GetUtcNow()
    {
        Calls++;
        return DateTimeOffset.UnixEpoch.AddSeconds(Seconds);
    }
}

static class Program
{
    static void Check(bool result, string name)
    {
        if (!result) throw new Exception(name);
    }

    static void Cache()
    {
        var time = new TestClock();
        using var cache = new MemoryCache(new MemoryCacheOptions { TimeProvider = time });
        var options = new MemoryCacheEntryOptions()
            .SetAbsoluteExpiration(TimeSpan.FromSeconds(10))
            .SetSlidingExpiration(TimeSpan.FromSeconds(4));
        cache.Set("key", 41, options);
        options.SlidingExpiration = TimeSpan.FromSeconds(1);
        for (int t = 3; t < 10; t += 3)
        {
            time.Seconds = t;
            Check(cache.Get<int>("key") == 41, "sliding refresh");
        }
        time.Seconds = 10;
        Check(cache.Get("key") == null, "absolute cap");
        cache.Set("key", 12, options);
        time.Seconds++;
        Check(!cache.TryGetValue("key", out _), "idle expiration");
        cache.Set(7, (string)null);
        Check(cache.TryGetValue(7, out object empty) && empty == null, "cached null");
        int calls = 0;
        for (int i = 0; i < 2; i++)
            Check(cache.GetOrCreate("factory", entry => ++calls) == 1, "cached factory");
        Check(!cache.TryGetValue("factory", out string wrong), "wrong type");
        cache.Remove("factory");
        using (var entry = cache.CreateEntry("pending"))
            Check(cache.Count == 1, "uncommitted");
        cache.Clear();
        Check(cache.Count == 0, "clear");
        string original = new string("original".AsSpan());
        cache.Set("reference", original);
        Check(ReferenceEquals(cache.Get("reference"), original), "default keeps references");
        cache.Remove("reference");
        for (int i = 0; i < 2; i++)
            Check(cache.GetOrCreateAsync("async", _ => Task.FromResult(++calls), options).Result == 2,
                "async factory");
        cache.Set("another", 1, options);
        time.Seconds += 61;
        cache.Set("live", 2);
        Check(cache.Count == 1, "expiration scan");

        var unit = new MemoryCacheEntryOptions().SetSize(1);
        using var large = new MemoryCache(new MemoryCacheOptions { SizeLimit = long.MaxValue });
        large.Set("base", 1, new MemoryCacheEntryOptions().SetSize(long.MaxValue - 1));
        large.Set("last", 2, unit);
        large.Set("overflow", 3, unit);
        Check(large.Get<int>("last") == 2 && large.Get("overflow") == null, "cache size overflow");

        using var small = new MemoryCache(new MemoryCacheOptions { SizeLimit = 2 });
        small.Set("first", "a", unit);
        small.Set("second", "b", unit);
        small.Set("third", "c", unit);
        Check(small.Get("third") == null && small.Count == 2, "size limit");
        small.Get("first");
        small.Compact(0.5);
        Check(small.Get("second") == null && small.Count == 1, "least recently used");
        small.Set("pinned", 3, unit.SetPriority(CacheItemPriority.NeverRemove));
        small.Compact(1);
        Check(small.Count == 1 && small.Get<int>("pinned") == 3, "never remove");
    }

    // docs:temporary-cache
    static int CachedLength(MemoryCache cache, string key)
    {
        using var scope = Temporary.Open();
        string text = cache.CheckedStrings.Get<string>(key);
        return text == null ? 0 : text.Length;
    }
    // docs:end

    static int LookupLength(MemoryCache cache)
    {
        using var scope = Temporary.Open();
        return cache.CheckedStrings.TryGetValue("tea", out string text) ? text.Length : 0;
    }

#if CACHE_ESCAPE
    static string escaped;
    static void Escape(MemoryCache cache)
    {
        using var scope = Temporary.Open();
        escaped = cache.CheckedStrings.Get<string>("tea");
    }
    static void EscapeLookup(MemoryCache cache)
    {
        using var scope = Temporary.Open();
        if (cache.CheckedStrings.TryGetValue("tea", out string text)) escaped = text;
    }
    static int UncheckedGet(MemoryCache cache)
    {
        using var scope = Temporary.Open();
        return cache.Get<string>("tea").Length;
    }
    static bool UncheckedLookup(MemoryCache cache)
    {
        using var scope = Temporary.Open();
        return cache.TryGetValue("tea", out string text);
    }
    static int UnverifiedCache(IMemoryCache cache)
    {
        using var scope = Temporary.Open();
        return cache.Get<string>("tea").Length;
    }
#endif

    static void CachedStrings()
    {
        var clock = new TestClock();
        var cache = new MemoryCache(new MemoryCacheOptions
        {
            CopyStrings = true, SizeLimit = 1, TimeProvider = clock
        });
        var options = new MemoryCacheEntryOptions().SetSize(1)
            .SetAbsoluteExpiration(TimeSpan.FromMinutes(10));
        Check(Catch.Run(() => cache.Set(1, "bad", options)) is ArgumentException, "reject non-string key");
        Check(Catch.Run(() => cache.Set("bad", 1, options)) is ArgumentException, "reject non-string value");
        Func<ICacheEntry, string> factory = _ => "factory";
        Arena request = Arena.Create();
        Arena.LeakChecks = true;
        // SAFETY: the cache must copy both inputs before the request ends.
        Arena.ObjectScope first, second;
        unsafe { first = request.OpenObjectScope(); }
        using (first)
            cache.Set(new string("tea".AsSpan()), new string("tea costs 300".AsSpan()), options);
        int calls = clock.Calls;
        Check(Catch.Run(() => CachedLength(cache, "tea")) is InvalidOperationException &&
            clock.Calls == calls, "reject callbacks before reading custom clock");
        using (var plain = new MemoryCache(new MemoryCacheOptions()))
        {
            plain.Set(42, "other");
            Check(Catch.Run(() => LookupLength(plain)) is InvalidOperationException,
                "reject user key comparisons");
        }
        using (var strings = new MemoryCache(new MemoryCacheOptions { CopyStrings = true }))
        {
            strings.Set("tea", "tea costs 300");
            Check(CachedLength(strings, "tea") == 13 && LookupLength(strings) == 13, "checked cache hit");
            Check(CachedLength(strings, "other") == 0, "checked cache miss");
        }
        unsafe { second = request.OpenObjectScope(); }
        using (second)
        {
            string reply = cache.Get<string>("tea");
            clock.Seconds = 600;
            Check(!cache.TryGetValue("tea", out _), "ten minute deadline");
            Arena.AssertNoLeaks();
            Check(reply == "tea costs 300", "reader survives expiration");
            using (Arena.GuardHeapAllocations())
            {
                for (int i = 0; i < 32; i++)
                {
                    cache.Set("tea", "old", options);
                    cache.Set("tea", "fresh", options);
                    cache.Set("other", "rejected", options);
                    Check(cache.Get<string>("tea") == "fresh" && cache.Count == 1, "replacement");
                    if (i % 2 == 0) cache.Remove("tea");
                    else
                    {
                        clock.Seconds += 600;
                        Check(!cache.TryGetValue("tea", out _), "expire and refill");
                    }
                }
            }
            Arena.AssertNoLeaks();
            cache.Set("tea", (string)null, options);
            Check(cache.TryGetValue("tea", out string none) && none == null, "copied null");
            clock.Seconds += 600;
            cache.Set("other", "new", options);
            Check(cache.Count == 1 && cache.Get<string>("other") == "new", "scan frees space");
            cache.Compact(1);
            Arena.AssertNoLeaks();
            cache.GetOrCreate("tea", factory, options);
            cache.Clear();
            Arena.AssertNoLeaks();
            cache.Set("tea", "last", options);
            string last = cache.Get<string>("tea");
            cache.Dispose();
            cache.Dispose();
            Arena.AssertNoLeaks();
            Check(last == "last", "reader survives disposal");
            using var many = new MemoryCache(new MemoryCacheOptions { CopyStrings = true });
            string large = new string('é', 512);
            for (int i = 0; i < 12; i++) many.Set(i.ToString(), large);
            string saved = many.Get<string>("5");
            many.Compact(0.5);
            Check(many.Count == 6, "compact copied entries");
            many.Clear();
            Arena.AssertNoLeaks();
            Check(saved == large, "reader survives clear");
        }
        Arena.LeakChecks = false;
        unsafe { request.Destroy(); } // SAFETY: both requests have finished.
    }

    static void Main()
    {
        Cache();
        CachedStrings();
        // docs:cache
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var options = new MemoryCacheEntryOptions()
            .SetAbsoluteExpiration(TimeSpan.FromMinutes(10))
            .SetSlidingExpiration(TimeSpan.FromMinutes(2));
        cache.Set("answer", 42, options);
        int answer = cache.Get<int>("answer");
        // docs:end
        Check(answer == 42, "typed cache");
        using (var file = new FileStream("item.txt", FileMode.CreateNew, FileAccess.Write))
            file.Write("zip me"u8);
        // docs:archive
        using (var file = ZipFile.Open("test.zip", ZipArchiveMode.Create))
            file.CreateEntryFromFile("item.txt", "item");
        using (var file = ZipFile.OpenRead("test.zip"))
            file.GetEntry("item").ExtractToFile("copy.txt");
        // docs:end
        Check(File.ReadAllBytes("copy.txt").AsSpan().SequenceEqual("zip me"u8), "zip files");
        File.Delete("test.zip");
        File.Delete("item.txt");
        File.Delete("copy.txt");
        var data = new byte[70000];
        for (int i = 0; i < data.Length; i++) data[i] = (byte)(i % 251);
        using var packed = new MemoryStream();
        using (var gzip = new GZipStream(packed, CompressionMode.Compress, true))
        {
            gzip.Write(data, 0, 500);
            gzip.Flush();
            gzip.Write(data.AsSpan(500));
        }
        Check(packed.Length < data.Length / 4, "compression");
        packed.Position = 0;
        using (var gzip = new GZipStream(packed, CompressionMode.Decompress))
        {
            var decoded = new MemoryStream();
            gzip.CopyTo(decoded, 137);
            Check(decoded.AsSpan().SequenceEqual(data), "round trip");
        }
        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, true))
        {
            // The archive and its output outlive the caller's arena.
            Arena scratch = Arena.Create(4096);
            unsafe
            {
                // SAFETY: both the name and the input are copied by the archive.
                using (scratch.AllocateObjectsHere())
                {
                    string name = new string("héllo/a.txt".AsSpan());
                    nuint start = scratch.Used;
                    var entry = archive.CreateEntry(name);
                    Check(scratch.Used == start && !ReferenceEquals(name, entry.FullName), "entry home");
                    using var first = entry.Open();
                    first.Write(data);
                }
                scratch.Destroy();
            }
            using (var next = archive.CreateEntry("other", CompressionLevel.NoCompression).Open()) next.WriteByte(42);
            archive.CreateEntry("empty");
        }
        zip.Position = 0;
        using var input = new ZipArchive(zip);
        Check(input.Entries.Count == 3 && input.Entries[0].Name == "a.txt", "directory");
        using var a = input.GetEntry("héllo/a.txt").Open();
        using var b = input.GetEntry("other").Open();
        Check(a.ReadByte() == 0 && b.ReadByte() == 42 && b.ReadByte() == -1, "interleave");
        var copy = new MemoryStream();
        a.CopyTo(copy);
        Check(copy.AsSpan().SequenceEqual(data.AsSpan(1)), "entry data");
        Console.WriteLine("cache and compression passed");
    }
}
