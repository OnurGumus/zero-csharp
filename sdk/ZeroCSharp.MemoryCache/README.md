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

By default the cache holds references. Keep keys and values alive until the
cache and all readers have finished with them. Eviction drops references.

For a native HTTP server with string keys and string or null values, use
the Zero-specific option `new MemoryCacheOptions { CopyStrings = true }`.
Pass request strings directly to `Set`. Each entry owns an arena with its
copies. A hit copies the value into the caller's current scope, so eviction
can free the entry while a response is in progress. Use a request or other
temporary scope for reads to reclaim these copies. Avoid `Lasting()`.
Dispose the cache to free all remaining entries.

Inside `Temporary.Open()`, use `cache.CheckedStrings.Get<string>(key)` or
`cache.CheckedStrings.TryGetValue(key, out string value)`. The property checks
that string copying is enabled and the clock is `TimeProvider.System`. A
custom clock or a user-defined key comparison could retain temporary data.
