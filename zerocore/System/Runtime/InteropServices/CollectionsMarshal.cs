#nullable enable annotations
namespace System.Runtime.InteropServices
{
    using System.Collections.Generic;

    /// <summary>Direct access to the memory inside collections, as .NET's.</summary>
    public static class CollectionsMarshal
    {
        /// <summary>
        /// The items of <paramref name="list"/>, in its own array: empty for
        /// null. When the list grows it moves to a new array and frees this
        /// one (if it came from the heap), so the span must not be used after
        /// that; nothing checks that the list isn't changed while it's in
        /// use. The list's own AddRange and InsertRange take it as their
        /// source safely.
        /// </summary>
        [System.Runtime.CompilerServices.StorageView]
        public static Span<T> AsSpan<T>(List<T> list)
            => list == null ? default : ArrayTypeCheck.Own(list._items, 0, list._size);

        /// <summary>
        /// The value of <paramref name="key"/> in <paramref name="dictionary"/>,
        /// to read or change in place, or a null ref if the key isn't there
        /// (Unsafe.IsNullRef tells). The ref points into the dictionary's own
        /// entries: adding a key may move them to new memory and free these,
        /// so it must not be used after the dictionary changes.
        /// </summary>
        [System.Runtime.CompilerServices.StorageView]
        public static ref TValue GetValueRefOrNullRef<TKey, TValue>(Dictionary<TKey, TValue> dictionary, TKey key)
        {
            int i = dictionary.FindEntry(key);
            if (i < 0)
                return ref System.Runtime.CompilerServices.Unsafe.NullRef<TValue>();
            return ref dictionary._entries![i].value;
        }

        /// <summary>
        /// The value of <paramref name="key"/> in <paramref name="dictionary"/>,
        /// to read or change in place, adding the key with a default value
        /// first if it isn't there (<paramref name="exists"/> says which). The
        /// ref points into the dictionary's own entries: adding another key may
        /// move them to new memory and free these, so it must not be used
        /// after the dictionary changes.
        /// </summary>
        [System.Runtime.CompilerServices.StorageView]
        public static ref TValue GetValueRefOrAddDefault<TKey, TValue>(Dictionary<TKey, TValue> dictionary, TKey key, out bool exists)
        {
            exists = !dictionary.TryInsert(key, default!, Dictionary<TKey, TValue>.InsertionBehavior.None, out int at);
            // The entry in the dictionary's entries now: a comparer that grew
            // the dictionary meanwhile left at's entry where it was, in new ones.
            return ref dictionary._entries![at].value;
        }

        /// <summary>
        /// Probe the alternate key without creating a stored key. Test the
        /// result with Unsafe.IsNullRef before reading or writing through it.
        /// Finish using the ref before changing the dictionary's structure
        /// or reclaiming its storage.
        /// </summary>
        [System.Runtime.CompilerServices.StorageView]
        public static ref TValue GetValueRefOrNullRef<TKey, TValue, TAlternateKey>(
            Dictionary<TKey, TValue>.AlternateLookup<TAlternateKey> dictionary, TAlternateKey key)
            where TKey : notnull where TAlternateKey : notnull, allows ref struct
        {
            int at = dictionary.Find(key, out _, out _);
            if (at < 0)
                return ref System.Runtime.CompilerServices.Unsafe.NullRef<TValue>();
            return ref dictionary.Dictionary._entries![at].value;
        }

        /// <summary>
        /// Return the existing value by reference, or insert the default
        /// value and set <paramref name="exists"/> to false. The dictionary
        /// owns the slot. Reacquire the ref after a structural change and
        /// finish using it before the dictionary's storage is reclaimed.
        /// </summary>
        [System.Runtime.CompilerServices.StorageView]
        public static ref TValue? GetValueRefOrAddDefault<TKey, TValue, TAlternateKey>(
            Dictionary<TKey, TValue>.AlternateLookup<TAlternateKey> dictionary, TAlternateKey key,
            out bool exists)
            where TKey : notnull where TAlternateKey : notnull, allows ref struct
        {
            exists = !dictionary.Insert(key, default!, false, out int at);
            // Insertion can grow the table. Use the array that owns the slot now.
            return ref dictionary.Dictionary._entries![at].value!;
        }
    }
}
