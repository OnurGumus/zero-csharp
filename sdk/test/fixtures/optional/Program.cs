using System;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using Microsoft.Extensions.Caching.Memory;

sealed class TestClock : TimeProvider
{
    public int Seconds;
    public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddSeconds(Seconds);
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

    static void Main()
    {
        Cache();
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
