using System;

namespace Microsoft.Extensions.Caching.Memory;

// Only the CopyStrings setter references the implementation. Ordinary
// caches need neither per-slot arena handles nor the native cleanup code.
internal abstract class CacheStorage
{
    internal abstract void CheckKey(object key);
    internal abstract void CheckValue(object value);
    internal abstract object Copy(MemoryCache owner, ref object key, object value);
    internal abstract object Read(object value);
    internal abstract void Release(object value);
}

internal sealed class StringStorage : CacheStorage
{
    internal static readonly StringStorage Instance = new();

    sealed class Entry(Arena storage, string text)
    {
        internal readonly Arena Storage = storage;
        internal readonly string Text = text;
    }

    struct CopyState
    {
        internal Arena Storage;
        internal string Key, Text;
        internal Entry Result;
    }

    static readonly CatchAction<CopyState> s_copy = static (ref CopyState p) =>
    {
        p.Key = new string(p.Key.AsSpan());
        p.Result = new Entry(p.Storage, p.Text == null ? null : new string(p.Text.AsSpan()));
    };

    internal override void CheckKey(object key)
    {
        if (key is not string)
            throw new ArgumentException("CopyStrings requires a string key.", nameof(key));
    }

    internal override void CheckValue(object value)
    {
        if (value != null && value is not string)
            throw new ArgumentException("CopyStrings requires a string or null value.", nameof(value));
    }

    internal override object Copy(MemoryCache owner, ref object key, object value)
    {
        // Grow in the dictionary's home before acquiring entry storage.
        owner.ReserveSlot();
        var state = new CopyState { Key = (string)key, Text = (string)value };
        state.Storage = Arena.Create(128, throwOnOutOfMemory: true);
        Exception error;
        unsafe
        {
            // SAFETY: the dictionary alone sees these copies. A failed copy
            // leaves this scope before its arena is destroyed.
            using (state.Storage.AllocateObjectsHere())
                error = Catch.Run(ref state, s_copy);
        }
        if (error != null)
        {
            unsafe { state.Storage.Destroy(); } // SAFETY: neither copy was published.
            throw error;
        }
        key = state.Key;
        return state.Result;
    }

    internal override object Read(object value)
    {
        string text = ((Entry)value).Text;
        return text == null ? null : new string(text.AsSpan());
    }

    internal override void Release(object value)
    {
        // SAFETY: detached under the cache lock. Readers have their own copies.
        Arena storage = ((Entry)value).Storage;
        unsafe { storage.Destroy(); }
    }
}
