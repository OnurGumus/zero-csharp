# ZeroCSharp.MemoryCache

Cache values in a zero03 program using the common
`Microsoft.Extensions.Caching.Memory` APIs. Use the package version matching
ZeroCSharp.Sdk. For a .NET build reference Microsoft.Extensions.Caching.Memory.

    using var cache = new MemoryCache(new MemoryCacheOptions());
    string title = cache.GetOrCreate("title", entry =>
    {
        entry.SetSlidingExpiration(TimeSpan.FromMinutes(2));
        entry.SetAbsoluteExpiration(TimeSpan.FromHours(1));
        return "Home";
    });

A hit restarts the idle timeout. The one-hour deadline stays fixed. Use
`TryGetValue` to distinguish a cached null from a miss. Entries made with
`CreateEntry` commit on disposal after you assign a value.

The cache checks expiration on access. There is no timer. With a `SizeLimit`,
set a size on every entry in consistent units. Entries that would exceed
the limit are rejected. `Compact` removes expired entries, then evicts by
priority and least recent use. Use `GetOrCreateAsync` for a task-returning factory.
Factories can run more than once on a concurrent miss. Change tokens and eviction callbacks are unsupported.

The cache holds references. Allocate keys and values in a scope that stays
alive while they are cached. Eviction drops references. Reclaim the storage
by ending the owning scope when all users of the data have finished.
