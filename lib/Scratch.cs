// Arena.Scratch: temporary memory whose lifetime the compiler checks.
//
//   int sum = Arena.Scratch(static (scoped ScratchScope s) =>
//   {
//       Span<int> buffer = s.AllocSpan<int>(1000);
//       ...
//       return total;
//   });                    // buffer's memory is reused from here on
//
// Everything allocated through the scope is freed when the callback returns,
// and the compiler makes sure nothing from it is still reachable then: the
// scope is a ref struct passed as a scoped parameter, so a span or ref it
// gives out can't be returned, stored in a field or a static, put in the
// state, or kept in a variable that outlives the callback. Each of those is a
// compile error, not a dangling pointer. No unsafe block is needed anywhere.
// The one case the compiler can't see, an outer scope allocating inside a
// nested Arena.Scratch, stops the program instead (see below).
//
// The memory comes from a scratch arena of the thread's own, not from one of
// yours, so an ArenaList or StrBuilder of yours that grows during the callback grows
// in its own arena and is unaffected (with Arena.OpenScope it would grow into
// memory the scope then frees). Scratch calls nest. Each thread keeps its
// scratch arena for its whole life, but only the arena's first block (16 KB,
// or 2 KB on a small machine): what a callback needs beyond that comes from
// malloc and goes back when the callback returns. Arena.ScratchSize sets the
// first block's size and Arena.ScratchMaxCapacity a limit, for the scratch
// arenas made afterwards.
//
// The overloads that take a Span<byte> first use that memory instead, for one
// call: an arena in the buffer stands in for the thread's scratch arena until
// the callback returns, nested Scratch calls included. Nothing comes from
// malloc, and a callback that needs more than the buffer holds throws an
// OutOfMemoryException (as one over ScratchMaxCapacity does): a Catch.Run
// gets it, and with none the program stops. They are unsafe: nothing may use the buffer during the call.
// Arena.ScratchOnStack does the same in memory on its own stack frame, of a
// size you give: safe, since nothing but the scope sees that memory.
//
// To pass data in and out without a closure (which would allocate), use the
// overloads with a state passed by ref; it may be a ref struct holding spans
// of the caller's. For data that only goes in, or spans the callback fills,
// there are overloads with an input passed by value.
//
// Besides spans, the scope makes growable lists and text, dictionaries and
// sets, and pools (items found by a Handle<T>, removed one by one), that live
// as long:
//
//   ScratchList<int> evens = s.List<int>();
//   ScratchText line = s.Text();
//   line.Append($"{evens.Count} evens");
//
// They are ref structs too, so the same compile-time rules keep them inside
// the callback. One rule the compiler can't check: a scope, and the lists and
// text it made, allocate only while their callback is the innermost one
// running. Inside a nested Arena.Scratch (reached through a state passed by
// ref, or an input) the outer ones can still be read and written, but allocating from the
// scope, adding to a list or appending to text stops the program: that
// memory would be freed when the inner callback returns.

#nullable enable annotations
using System;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

// Lives on the receiving stack. A child scratch call saves its opening
// mark here, so an unwind keeps allocations its parent made inside try.
internal struct ScratchCheckpoint
{
    public void* Key;
    public ScratchThread* Buffer;
    public ScratchCheckpoint* Previous;
    public unsafe delegate*<ScratchCheckpoint*, int, ref Arena.Mark, void> OnEnter;
    public Arena.Mark Mark;
    public int Depth;
}

// Each thread's scratch state: its arena and how many Arena.Scratch calls are
// running on it. It is the arena's first allocation, which no Restore frees.
//
// The thread's scratch key holds its own (from malloc), with Buffer set
// while an Arena.Scratch with a buffer or ScratchOnStack runs over it; on a
// thread with none of its own, such a call's (in the buffer) with its lowest
// bit set. So after a throw jumped out of such a call, Catch.Run can put
// back what the key held without reading memory that may be a stack frame
// that is gone.
internal struct ScratchThread
{
    public Arena Arena;
    public int Depth;
    public ScratchCheckpoint* Checkpoint;
    public ScratchThread* Buffer; // the running buffer call's, in place of this one (own only)

    // Stops the program unless the callback at depth is the innermost one
    // running, the only one allowed to allocate from the scratch arena.
    public static void CheckInnermost(ScratchThread* thread, int depth, string what)
    {
        if (thread == null)
            Environment.FailFast("Arena.Scratch: a ScratchScope, ScratchList or ScratchText not from Arena.Scratch");
        unsafe
        {
            // SAFETY: a non-null thread is the live scratch state of this
            // thread: scopes, lists and text can't leave its callback, and ref
            // structs can't reach another thread.
            if (thread->Depth != depth)
                Environment.FailFast(what);
        }
    }
}

/// <summary>Allocates memory that lives until the Arena.Scratch callback it was given to returns.</summary>
public ref struct ScratchScope
{
    readonly ScratchThread* _thread;
    readonly int _depth;

    internal ScratchScope(ScratchThread* thread)
    {
        _thread = thread;
        unsafe { _depth = thread->Depth; } // SAFETY: the live scratch state of this thread.
    }

    Arena Allocator()
    {
        ScratchThread.CheckInnermost(_thread, _depth,
            "Arena.Scratch: a scope allocated inside a nested Arena.Scratch, which would free the memory early");
        unsafe { return _thread->Arena; } // SAFETY: checked above.
    }

    /// <summary>A zeroed span of <paramref name="count"/> items, valid until the callback returns.</summary>
    public Span<T> AllocSpan<T>(int count) where T : unmanaged
    {
        Arena arena = Allocator();
        // SAFETY: the span points into the scratch arena, which Arena.Scratch
        // restores only after the callback returns; the compiler keeps the
        // span from outliving the callback (this scope is a scoped parameter),
        // and Allocator checked that no nested callback will free it sooner.
        unsafe { return arena.AllocSpan<T>(count); }
    }

    /// <summary>A zeroed T, valid until the callback returns.</summary>
    public ref T Alloc<T>() where T : unmanaged
    {
        Arena arena = Allocator();
        unsafe
        {
            // SAFETY: as in AllocSpan. The scratch arena throws rather than
            // return null.
            T* item = arena.Alloc<T>();
            return ref *item;
        }
    }

    /// <summary>An empty list whose items live until the callback returns.</summary>
    public ScratchList<T> List<T>(int initialCapacity = 16) where T : unmanaged
        => new ScratchList<T>(global::ArenaList<T>.Create(Allocator(), initialCapacity), _thread, _depth);

    /// <summary>
    /// An empty list of references whose memory lives until the callback
    /// returns. The objects it holds must outlive its use of them, as in
    /// RefList.
    /// </summary>
    public ScratchRefList<T> RefList<T>(int initialCapacity = 16) where T : class?
        => new ScratchRefList<T>(global::RefList<T>.Create(Allocator(), initialCapacity), _thread, _depth);

    /// <summary>An empty dictionary whose entries live until the callback returns.</summary>
    public ScratchDict<TKey, TValue> Dict<TKey, TValue>(int capacity = 32)
        where TKey : unmanaged
        where TValue : unmanaged
        => new ScratchDict<TKey, TValue>(global::Dict<TKey, TValue>.Create(Allocator(), capacity), _thread, _depth);

    /// <summary>An empty set whose items live until the callback returns.</summary>
    public ScratchHashSet<T> HashSet<T>(int capacity = 32) where T : unmanaged
        => new ScratchHashSet<T>(global::ArenaHashSet<T>.Create(Allocator(), capacity), _thread, _depth);

    /// <summary>An empty pool whose items live until the callback returns.</summary>
    public ScratchPool<T> Pool<T>(int chunkSize = 64) where T : unmanaged
        => new ScratchPool<T>(global::Pool<T>.Create(Allocator(), chunkSize), _thread, _depth);

    /// <summary>Empty text, for building a string that lives until the callback returns.</summary>
    public ScratchText Text(int initialCapacity = 64)
        => new ScratchText(StrBuilder.Create(Allocator(), initialCapacity), _thread, _depth);
}

/// <summary>
/// A growable list from <see cref="ScratchScope.List{T}"/>, freed when the
/// Arena.Scratch callback returns. Clone copies it into an arena you keep.
/// Copies share the same items.
/// </summary>
public ref struct ScratchList<T> where T : unmanaged
{
    readonly ArenaList<T> _list;
    readonly ScratchThread* _thread;
    readonly int _depth;

    internal ScratchList(ArenaList<T> list, ScratchThread* thread, int depth)
    {
        _list = list;
        _thread = thread;
        _depth = depth;
    }

    /// <summary>How many items the list holds.</summary>
    public int Count => _list.Count;

    /// <summary>The item at <paramref name="index"/>; out of range stops the program.</summary>
    public ref T this[int index]
    {
        [StorageView]
        get
        {
            // SAFETY: GetPtr checks the index. The items stay allocated until
            // the callback returns, even after growth moves them: the old
            // buffer is freed only with the rest of the scratch memory.
            unsafe { return ref *_list.GetPtr(index); }
        }
    }

    /// <summary>Appends an item, growing the list if it is full.</summary>
    public void Add(T item)
    {
        CheckInnermost();
        _list.Add(item); // the scratch arena throws rather than fail
    }

    /// <summary>Appends each of <paramref name="items"/>.</summary>
    public void AddRange(ReadOnlySpan<T> items)
    {
        CheckInnermost();
        _list.AddRange(items); // the scratch arena throws rather than fail
    }

    /// <summary>Removes the item at <paramref name="index"/>, moving the later ones down. False if out of range.</summary>
    public bool RemoveAt(int index) => _list.RemoveAt(index);

    /// <summary>Removes every item; the memory stays the list's.</summary>
    public void Clear() => _list.Clear();

    /// <summary>
    /// The items, valid until the callback returns. After Add, RemoveAt or
    /// Clear it may show the items as they were, but its memory stays valid.
    /// </summary>
    [StorageView]
    public Span<T> AsSpan()
    {
        // SAFETY: as in the indexer; the compiler keeps the span inside the
        // callback, since this list can't leave it.
        unsafe { return _list.AsSpan(); }
    }

    /// <summary>For foreach: the items, as AsSpan shows them.</summary>
    public Span<T>.Enumerator GetEnumerator() => AsSpan().GetEnumerator();

    /// <summary>A copy in <paramref name="target"/>, an arena you keep: how the result leaves the callback.</summary>
    public ArenaList<T> Clone(Arena target) => _list.Clone(target);

    internal ArenaList<T> List => _list; // for AsQuery and AsParallel

    void CheckInnermost() => ScratchThread.CheckInnermost(_thread, _depth,
        "Arena.Scratch: a ScratchList added to inside a nested Arena.Scratch, which would free its memory early");
}

/// <summary>
/// A list of references from <see cref="ScratchScope.RefList{T}"/>, freed when
/// the Arena.Scratch callback returns: a RefList whose memory is the
/// callback's. The objects it holds stay wherever they were allocated and must
/// outlive its use of them. Copies share the same items.
/// </summary>
public ref struct ScratchRefList<T> where T : class?
{
    readonly RefList<T> _list;
    readonly ScratchThread* _thread;
    readonly int _depth;

    internal ScratchRefList(RefList<T> list, ScratchThread* thread, int depth)
    {
        _list = list;
        _thread = thread;
        _depth = depth;
    }

    /// <summary>How many references the list holds.</summary>
    public int Count => _list.Count;

    /// <summary>The reference at <paramref name="index"/>; out of range stops the program.</summary>
    public T this[int index]
    {
        get => _list.Get(index);
        set => _list.Set(index, value);
    }

    /// <summary>The reference at <paramref name="index"/>; out of range stops the program.</summary>
    public T Get(int index) => _list.Get(index);

    /// <summary>Replaces the reference at <paramref name="index"/>; out of range stops the program.</summary>
    public void Set(int index, T value) => _list.Set(index, value);

    /// <summary>Appends a reference, growing the list if it is full.</summary>
    public void Add(T item)
    {
        ScratchThread.CheckInnermost(_thread, _depth,
            "Arena.Scratch: a ScratchRefList added to inside a nested Arena.Scratch, which would free its memory early");
        _list.Add(item); // the scratch arena throws rather than fail
    }

    /// <summary>Removes the reference at <paramref name="index"/>, moving the later ones down. False if out of range.</summary>
    public bool RemoveAt(int index) => _list.RemoveAt(index);

    /// <summary>Removes every reference; the memory stays the list's.</summary>
    public void Clear() => _list.Clear();

    /// <summary>For foreach: the references, in order.</summary>
    public RefList<T>.Enumerator GetEnumerator() => _list.GetEnumerator();

    /// <summary>A copy in <paramref name="target"/>, an arena you keep: how the result leaves the callback.</summary>
    public RefList<T> Clone(Arena target) => _list.Clone(target);

    internal RefList<T> List => _list; // for AsQuery and AsParallel
}

/// <summary>
/// A dictionary from <see cref="ScratchScope.Dict{TKey, TValue}"/>, freed when
/// the Arena.Scratch callback returns; keys are compared as Dict's are. Clone
/// copies it into an arena you keep. Copies share the same entries.
/// </summary>
public ref struct ScratchDict<TKey, TValue>
    where TKey : unmanaged
    where TValue : unmanaged
{
    readonly Dict<TKey, TValue> _map;
    readonly ScratchThread* _thread;
    readonly int _depth;

    internal ScratchDict(Dict<TKey, TValue> map, ScratchThread* thread, int depth)
    {
        _map = map;
        _thread = thread;
        _depth = depth;
    }

    /// <summary>How many keys it holds.</summary>
    public int Count => _map.Count;

    /// <summary>Adds the key or changes its value.</summary>
    public void Set(TKey key, TValue value)
    {
        CheckCanAdd(key);
        _map.Set(key, value); // the scratch arena throws rather than fail
    }

    /// <summary>Adds the key if it isn't there. False if it was.</summary>
    public bool TryAdd(TKey key, TValue value)
    {
        CheckCanAdd(key);
        return _map.TryAdd(key, value);
    }

    /// <summary>The key's value, if it is there.</summary>
    public bool TryGet(TKey key, out TValue value) => _map.TryGet(key, out value);

    /// <summary>Whether the key is there.</summary>
    public bool ContainsKey(TKey key) => _map.ContainsKey(key);

    /// <summary>Removes the key. False if it wasn't there.</summary>
    public bool Remove(TKey key) => _map.Remove(key);

    /// <summary>Removes every key.</summary>
    public void Clear() => _map.Clear();

    /// <summary>For foreach: every key and value, in the order .NET's Dictionary gives (see Dict).</summary>
    public Dict<TKey, TValue>.Enumerator GetEnumerator() => _map.GetEnumerator();

    /// <summary>The keys, for foreach and queries; like the dictionary, they can't outlive the callback.</summary>
    public ScratchDictKeys<TKey, TValue> Keys => new(_map.Keys);

    /// <summary>The values, for foreach and queries; like the dictionary, they can't outlive the callback.</summary>
    public ScratchDictValues<TKey, TValue> Values => new(_map.Values);

    internal Dict<TKey, TValue> Map => _map; // for AsQuery and AsParallel

    /// <summary>A copy in <paramref name="target"/>, an arena you keep: how the result leaves the callback.</summary>
    public Dict<TKey, TValue> Clone(Arena target) => _map.Clone(target);

    // A new key may grow the table, which only the innermost callback may do;
    // changing a key that is there allocates nothing.
    void CheckCanAdd(TKey key)
    {
        unsafe
        {
            // SAFETY: as in ScratchThread.CheckInnermost, which this falls back on.
            if (_thread != null && _thread->Depth == _depth)
                return;
        }
        if (_thread == null || !_map.ContainsKey(key))
            ScratchThread.CheckInnermost(_thread, _depth,
                "Arena.Scratch: a ScratchDict added to inside a nested Arena.Scratch, which would free its memory early");
    }
}

/// <summary>
/// A ScratchDict's keys, as its Dict's Keys: a ref struct, so neither they
/// nor a query over them outlive the Arena.Scratch callback that frees them.
/// </summary>
public ref struct ScratchDictKeys<TKey, TValue>
    where TKey : unmanaged
    where TValue : unmanaged
{
    internal readonly DictKeys<TKey, TValue, DefaultEqualityComparer<TKey>> Keys;

    internal ScratchDictKeys(DictKeys<TKey, TValue, DefaultEqualityComparer<TKey>> keys) => Keys = keys;

    /// <summary>How many keys there are.</summary>
    public int Count => Keys.Count;

    /// <summary>For foreach: every key.</summary>
    public DictKeys<TKey, TValue, DefaultEqualityComparer<TKey>>.Enumerator GetEnumerator() => Keys.GetEnumerator();
}

/// <summary>A ScratchDict's values, as its Dict's Values, which can't outlive the callback either.</summary>
public ref struct ScratchDictValues<TKey, TValue>
    where TKey : unmanaged
    where TValue : unmanaged
{
    internal readonly DictValues<TKey, TValue, DefaultEqualityComparer<TKey>> Values;

    internal ScratchDictValues(DictValues<TKey, TValue, DefaultEqualityComparer<TKey>> values) => Values = values;

    /// <summary>How many values there are.</summary>
    public int Count => Values.Count;

    /// <summary>For foreach: every value.</summary>
    public DictValues<TKey, TValue, DefaultEqualityComparer<TKey>>.Enumerator GetEnumerator() => Values.GetEnumerator();
}

/// <summary>
/// A set from <see cref="ScratchScope.HashSet{T}"/>, freed when the
/// Arena.Scratch callback returns; items are compared as ArenaHashSet's are. Clone
/// copies it into an arena you keep. Copies share the same items.
/// </summary>
public ref struct ScratchHashSet<T> where T : unmanaged
{
    readonly ArenaHashSet<T> _set;
    readonly ScratchThread* _thread;
    readonly int _depth;

    internal ScratchHashSet(ArenaHashSet<T> set, ScratchThread* thread, int depth)
    {
        _set = set;
        _thread = thread;
        _depth = depth;
    }

    /// <summary>How many items it holds.</summary>
    public int Count => _set.Count;

    /// <summary>Adds the item. False if it was already there.</summary>
    public bool Add(T item)
    {
        unsafe
        {
            // SAFETY: as in ScratchDict.CheckCanAdd.
            bool innermost = _thread != null && _thread->Depth == _depth;
            if (!innermost && (_thread == null || !_set.Contains(item)))
                ScratchThread.CheckInnermost(_thread, _depth,
                    "Arena.Scratch: a ScratchHashSet added to inside a nested Arena.Scratch, which would free its memory early");
        }
        return _set.Add(item); // the scratch arena throws rather than fail
    }

    /// <summary>Whether the item is there.</summary>
    public bool Contains(T item) => _set.Contains(item);

    /// <summary>Removes the item. False if it wasn't there.</summary>
    public bool Remove(T item) => _set.Remove(item);

    /// <summary>Removes every item.</summary>
    public void Clear() => _set.Clear();

    /// <summary>For foreach: every item, in the order .NET's HashSet gives (see ArenaHashSet).</summary>
    public ArenaHashSet<T, DefaultEqualityComparer<T>>.Enumerator GetEnumerator() => _set.GetEnumerator();

    internal ArenaHashSet<T> Set => _set; // for AsQuery and AsParallel

    /// <summary>A copy in <paramref name="target"/>, an arena you keep: how the result leaves the callback.</summary>
    public ArenaHashSet<T> Clone(Arena target) => _set.Clone(target);
}

/// <summary>
/// A pool from <see cref="ScratchScope.Pool{T}"/>, freed when the Arena.Scratch
/// callback returns: items found by a Handle&lt;T&gt;, removed one by one, and
/// moved out with MoveTo into a pool you keep. Copies share the same items.
/// </summary>
/// <remarks>
/// A handle is a plain struct and can outlive the callback, but it finds
/// nothing without its pool, which can't.
/// </remarks>
public ref struct ScratchPool<T> where T : unmanaged
{
    readonly Pool<T> _pool;
    readonly ScratchThread* _thread;
    readonly int _depth;

    internal ScratchPool(Pool<T> pool, ScratchThread* thread, int depth)
    {
        _pool = pool;
        _thread = thread;
        _depth = depth;
    }

    /// <summary>How many items the pool holds.</summary>
    public int Count => _pool.Count;

    /// <summary>Adds an item and returns its handle.</summary>
    public Handle<T> Add(T item)
    {
        ScratchThread.CheckInnermost(_thread, _depth,
            "Arena.Scratch: a ScratchPool added to inside a nested Arena.Scratch, which would free its memory early");
        return _pool.Add(item); // the scratch arena throws rather than fail
    }

    /// <summary>The item the handle finds; one removed or moved stops the program.</summary>
    public ref T this[Handle<T> handle] => ref _pool[handle];

    /// <summary>Whether the handle finds an item.</summary>
    public bool Contains(Handle<T> handle) => _pool.Contains(handle);

    /// <summary>The item the handle finds, if it finds one.</summary>
    public bool TryGet(Handle<T> handle, out T item) => _pool.TryGet(handle, out item);

    /// <summary>Removes the item the handle finds. False if it finds none.</summary>
    public bool Remove(Handle<T> handle) => _pool.Remove(handle);

    /// <summary>Gives the item a new handle; the old one and its copies are refused from then on.</summary>
    public Handle<T> Move(ref Handle<T> handle) => _pool.Move(ref handle);

    /// <summary>
    /// Moves the item into <paramref name="target"/>, a pool you keep, and
    /// returns its handle there: how a result leaves the callback.
    /// </summary>
    public Handle<T> MoveTo(Pool<T> target, ref Handle<T> handle) => _pool.MoveTo(target, ref handle);

    /// <summary>Removes every item.</summary>
    public void Clear() => _pool.Clear();

    /// <summary>For foreach: the handle of each item.</summary>
    public Pool<T>.Enumerator GetEnumerator() => _pool.GetEnumerator();

    /// <summary>
    /// The handles of the items, for queries: Handles.AsQuery() gives what
    /// foreach gives, and AsQuery() the items themselves.
    /// </summary>
    public PoolHandles<T> Handles => new(_pool);

    internal Pool<T> Pool => _pool; // for AsQuery and AsParallel
}

/// <summary>
/// Growable text from <see cref="ScratchScope.Text"/>, with $"..." support,
/// freed when the Arena.Scratch callback returns. Copies share the same text.
/// </summary>
public ref struct ScratchText
{
    readonly StrBuilder _builder;
    readonly ScratchThread* _thread;
    readonly int _depth;

    internal ScratchText(StrBuilder builder, ScratchThread* thread, int depth)
    {
        _builder = builder;
        _thread = thread;
        _depth = depth;
    }

    /// <summary>How many chars the text holds.</summary>
    public int Length => _builder.Length;

    /// <summary>The text so far, valid until the callback returns.</summary>
    [StorageView]
    public ReadOnlySpan<char> AsSpan() => _builder.AsSpan();

    /// <summary>Appends <paramref name="text"/>.</summary>
    public void Append(ReadOnlySpan<char> text)
    {
        CheckInnermost();
        _builder.Append(text); // the scratch arena throws rather than fail
    }

    /// <summary>Appends one char.</summary>
    public void Append(char value)
    {
        CheckInnermost();
        _builder.Append(value);
    }

    /// <summary>Appends a number in decimal.</summary>
    public void Append(long value)
    {
        CheckInnermost();
        _builder.Append(value);
    }

    /// <summary>Appends a number in decimal.</summary>
    public void Append(int value) => Append((long)value);

    /// <summary>Appends a number as $"{value}" writes it.</summary>
    public void Append(double value)
    {
        CheckInnermost();
        _builder.Append(value);
    }

    /// <summary>Appends True or False.</summary>
    public void Append(bool value)
    {
        CheckInnermost();
        _builder.Append(value);
    }

    /// <summary>Appends $"..." directly, without an intermediate string.</summary>
    public void Append([InterpolatedStringHandlerArgument("")] ref StrBuilder.InterpolatedHandler handler)
    {
    }

    /// <summary>The char at <paramref name="index"/>; stops the program if it is out of range.</summary>
    public char this[int index]
    {
        get => _builder[index];
        set { var builder = _builder; builder[index] = value; }
    }

    /// <summary>Puts <paramref name="text"/> before the char at <paramref name="index"/> (at the end when it is Length).</summary>
    public void Insert(int index, ReadOnlySpan<char> text)
    {
        CheckInnermostToEdit();
        _builder.Insert(index, text);
    }

    /// <summary>Puts one char before the char at <paramref name="index"/>.</summary>
    public void Insert(int index, char value)
    {
        CheckInnermostToEdit();
        _builder.Insert(index, value);
    }

    /// <summary>Puts a number, in decimal, before the char at <paramref name="index"/>.</summary>
    public void Insert(int index, long value)
    {
        CheckInnermostToEdit();
        _builder.Insert(index, value);
    }

    /// <summary>Puts a number, in decimal, before the char at <paramref name="index"/>.</summary>
    public void Insert(int index, int value) => Insert(index, (long)value);

    /// <summary>Removes <paramref name="length"/> chars from <paramref name="startIndex"/>.</summary>
    public void Remove(int startIndex, int length) => _builder.Remove(startIndex, length);

    /// <summary>Replaces every <paramref name="oldChar"/> with <paramref name="newChar"/>.</summary>
    public void Replace(char oldChar, char newChar) => _builder.Replace(oldChar, newChar);

    /// <summary>Replaces <paramref name="oldChar"/> with <paramref name="newChar"/> in the <paramref name="count"/> chars from <paramref name="startIndex"/>.</summary>
    public void Replace(char oldChar, char newChar, int startIndex, int count)
        => _builder.Replace(oldChar, newChar, startIndex, count);

    /// <summary>Replaces every <paramref name="oldValue"/> with <paramref name="newValue"/>, left to right.</summary>
    public void Replace(ReadOnlySpan<char> oldValue, ReadOnlySpan<char> newValue)
    {
        CheckInnermostToEdit();
        _builder.Replace(oldValue, newValue);
    }

    /// <summary>Replaces the <paramref name="oldValue"/>s that lie wholly within the <paramref name="count"/> chars from <paramref name="startIndex"/>.</summary>
    public void Replace(ReadOnlySpan<char> oldValue, ReadOnlySpan<char> newValue, int startIndex, int count)
    {
        CheckInnermostToEdit();
        _builder.Replace(oldValue, newValue, startIndex, count);
    }

    /// <summary>Empties the text; the memory stays the text's.</summary>
    public void Clear() => _builder.Clear();

    /// <summary>
    /// Copies the text into a new string in <paramref name="target"/>, to keep
    /// after the callback returns. Returns null if the target is out of memory.
    /// </summary>
    public string? ToArenaString(Arena target) => _builder.ToArenaString(target);

    // For StrBuilder.InterpolatedHandler: the builder to append to.
    internal StrBuilder BuilderToAppendTo()
    {
        CheckInnermost();
        return _builder;
    }

    void CheckInnermost() => ScratchThread.CheckInnermost(_thread, _depth,
        "Arena.Scratch: a ScratchText appended to inside a nested Arena.Scratch, which would free its memory early");

    // Insert and Replace may need a bigger buffer, so they follow Append's rule.
    void CheckInnermostToEdit() => ScratchThread.CheckInnermost(_thread, _depth,
        "Arena.Scratch: a ScratchText changed by Insert or Replace inside a nested Arena.Scratch, which would free its memory early");
}

public delegate void ScratchAction(scoped ScratchScope scratch);

public delegate void ScratchAction<TState>(scoped ScratchScope scratch, scoped ref TState state)
    where TState : allows ref struct;

public delegate TResult ScratchFunc<TResult>(scoped ScratchScope scratch);

public delegate TResult ScratchFunc<TState, TResult>(scoped ScratchScope scratch, scoped ref TState state)
    where TState : allows ref struct;

// The same with an input passed by value: the callback gets a copy, so nothing
// it puts in the copy reaches the caller. That makes a ref struct input (a span
// of the caller's, or a struct of several) safe in F# too, which doesn't know
// `scoped` (the SDK refuses a ref struct as the by-ref state there: ZERO006).
public delegate void ScratchActionIn<TInput>(scoped ScratchScope scratch, TInput input)
    where TInput : allows ref struct;

public delegate TResult ScratchFuncIn<TInput, TResult>(scoped ScratchScope scratch, TInput input)
    where TInput : allows ref struct;

public partial struct Arena
{
    // Each thread's ScratchThread, behind a pthread key, whose destructor frees
    // its arena when the thread ends. Not [ThreadStatic]: that has no hook for
    // the end of a thread, so each thread's arena would leak (Parallel.For
    // starts new threads every call), and it is a pthread key underneath
    // anyway, so it wouldn't be faster.
    static nuint s_scratchKey;
    static int s_scratchKeyState; // 0 none, 1 being created, 2 ready

    [DllImport("libc")] static safe extern int getpagesize();

    /// <summary>
    /// The size in bytes of a scratch arena's first block, which is the memory
    /// each thread, and each fiber, that calls Scratch keeps until it ends.
    /// 0, the default, means 16 KB, or 2 KB on a microcontroller or a
    /// Commodore 64. A callback that needs more gets it from malloc and gives
    /// it back when it returns, on every call: set this to what your
    /// callbacks need at once and that stops. Set it lower where many fibers
    /// need a little scratch memory each. The arena keeps a few bytes of the
    /// block for itself. The setting applies to the scratch arenas made
    /// afterwards, and a thread or fiber makes its own on its first Scratch
    /// call, so set it first thing in Main.
    /// </summary>
    public static nuint ScratchSize;

    /// <summary>
    /// The most bytes a scratch arena may hold, its first block included: a
    /// callback that needs more throws an OutOfMemoryException, which a
    /// Catch.Run gets back; with none, the program ends with a message. 0, the
    /// default, means no limit. Set to the same as ScratchSize, each scratch
    /// arena is one block that never calls malloc again. It applies to the
    /// scratch arenas made afterwards, as ScratchSize does.
    /// </summary>
    public static nuint ScratchMaxCapacity;

    // A scratch arena's first block, unless ScratchSize says otherwise.
    // Scratch frees with Restore, so a scope that goes past the first block
    // mallocs and frees a block each time: 16 KB keeps that rare where memory
    // is plentiful. On a microcontroller or a C64 (whose runtimes report
    // pages of 1 KB and 256 bytes, as Fibers relies on too) 16 KB is most of
    // the heap, and every fiber has a scratch arena of its own, so the first
    // block is 2 KB and grows from there.
    static nuint ScratchBlockSize
        => ScratchSize != 0 ? ScratchSize : getpagesize() <= 1024 ? (nuint)(2 * 1024) : 16 * 1024;

    /// <summary>
    /// Runs <paramref name="action"/> with a scope to allocate temporary memory
    /// from, and frees it all when the action returns. The compiler stops
    /// anything allocated from the scope from escaping the action.
    /// </summary>
    public static void Scratch(ScratchAction action)
    {
        ScratchThread* thread = EnterScratch(out Mark mark);
        try { action(new ScratchScope(thread)); }
        finally { LeaveScratch(thread, mark); }
    }

    /// <summary>The same, with a state the action can read and change, passed by ref.</summary>
    public static void Scratch<TState>(ref TState state, ScratchAction<TState> action)
        where TState : allows ref struct
    {
        ScratchThread* thread = EnterScratch(out Mark mark);
        try { action(new ScratchScope(thread), ref state); }
        finally { LeaveScratch(thread, mark); }
    }

    /// <summary>The same, returning the action's result, which can't come from the scope's memory.</summary>
    public static TResult Scratch<TResult>(ScratchFunc<TResult> func)
    {
        ScratchThread* thread = EnterScratch(out Mark mark);
        try { return func(new ScratchScope(thread)); }
        finally { LeaveScratch(thread, mark); }
    }

    /// <summary>The same, with a state and a result.</summary>
    public static TResult Scratch<TState, TResult>(ref TState state, ScratchFunc<TState, TResult> func)
        where TState : allows ref struct
    {
        ScratchThread* thread = EnterScratch(out Mark mark);
        try { return func(new ScratchScope(thread), ref state); }
        finally { LeaveScratch(thread, mark); }
    }

    /// <summary>
    /// The same, with an input the action gets a copy of: for a span of yours,
    /// or a ref struct of several, that the action reads or fills. What it
    /// writes into a span's items the caller sees; a change to the copy itself
    /// it doesn't.
    /// </summary>
    public static void Scratch<TInput>(TInput input, ScratchActionIn<TInput> action)
        where TInput : allows ref struct
    {
        ScratchThread* thread = EnterScratch(out Mark mark);
        try { action(new ScratchScope(thread), input); }
        finally { LeaveScratch(thread, mark); }
    }

    /// <summary>The same, returning the action's result.</summary>
    public static TResult Scratch<TInput, TResult>(TInput input, ScratchFuncIn<TInput, TResult> func)
        where TInput : allows ref struct
    {
        ScratchThread* thread = EnterScratch(out Mark mark);
        try { return func(new ScratchScope(thread), input); }
        finally { LeaveScratch(thread, mark); }
    }

    static ScratchThread* EnterScratch(out Mark mark)
    {
        if (Volatile.Read(ref s_scratchKeyState) != 2)
            CreateScratchKey();
        unsafe
        {
            // SAFETY: the key holds null, the ScratchThread of an arena this
            // thread created below and hasn't destroyed, or a running buffer
            // call's (see ScratchThread).
            void* key = Platform.pthread_getspecific(s_scratchKey);
            ScratchThread* thread = InPlace(key);
            if (thread == null)
                thread = CreateOwnScratch();
            mark = thread->Arena.Save();
            ScratchCheckpoint* checkpoint = thread->Checkpoint;
            if (checkpoint != null)
                checkpoint->OnEnter(checkpoint, thread->Depth, ref mark);
            thread->Depth++;
            return thread;
        }
    }

    // The ScratchThread Scratch calls use, from what the key holds (see
    // ScratchThread). Reads only the thread's own, which is alive.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static ScratchThread* InPlace(void* key)
    {
        if (((nint)key & 1) != 0)
            return (ScratchThread*)((nint)key - 1);
        ScratchThread* own = (ScratchThread*)key;
        unsafe
        {
            // SAFETY: an untagged key is null or the thread's own live state.
            if (own != null && own->Buffer != null)
                return own->Buffer;
        }
        return own;
    }

    // A new scratch arena of the thread's own, in the key.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static ScratchThread* CreateOwnScratch()
    {
        Arena arena = Create(ScratchBlockSize, "scratch", throwOnOutOfMemory: true,
            maxCapacity: ScratchMaxCapacity, member: null, line: 0);
        ScratchThread* thread = NewScratchThread(arena);
        KeptForGood(arena);
        // For Catch.Run: see ScratchForCatch.
        ScratchForCatch.s_instance = ArenaScratchForCatch.Instance;
        unsafe
        {
            // SAFETY: the key is created; thread is this thread's new state.
            if (Platform.pthread_setspecific(s_scratchKey, thread) != 0)
                Environment.FailFast("Arena.Scratch: can't keep the thread's scratch arena");
        }
#if ZERO_DOTNET
        Platform.Holds(ScratchBlockSize);
#endif
        return thread;
    }

    // Alloc<T> aligns to at least 2 (16, or T's own alignment under
    // Overruns), so the key can tag the address's lowest bit.
    static ScratchThread* NewScratchThread(Arena arena)
    {
        // A tiny budget or buffer may fit the arena but not its first
        // allocation. Destroy before throwing, even when Catch.Run jumps
        // past cleanup and the caller never gets a ScratchThread.
        unsafe
        {
            // SAFETY: a fresh arena, still private to this call.
            ScratchThread* thread;
#if !ZERO_DOTNET
            // Without Catch.Run an allocation failure always stops the
            // program. Keep the cleanup path out of small programs.
            if (System.Runtime.CatchFrames.s_outOfMemory == null)
                thread = arena.Alloc<ScratchThread>();
            else
#endif
            {
                arena._state->ThrowOnOutOfMemory = false;
                thread = arena.Alloc<ScratchThread>();
                if (thread == null)
                {
                    string? name = arena.Name;
                    bool buffer = arena._state->InBuffer;
                    bool capped = arena._state->MaxCapacity != 0;
                    arena.Destroy();
                    System.Runtime.RuntimeExports.ThrowOutOfMemoryIfCaught();
                    FailNamed(name, buffer ? "Arena: out of memory (its buffer is full)" :
                        capped ? "Arena: out of memory (it reached its maxCapacity)" : "Arena: out of memory");
                }
                arena._state->ThrowOnOutOfMemory = true;
            }
            thread->Arena = arena;
            return thread;
        }
    }

    static void CreateScratchKey()
    {
        if (Interlocked.CompareExchange(ref s_scratchKeyState, 1, 0) == 0)
        {

            nuint key = 0;
            unsafe
            {
                // SAFETY: DestroyScratch has the signature a pthread key destructor needs.
                if (Platform.pthread_key_create(&key, (void*)(delegate* unmanaged<void*, void>)&DestroyScratch) != 0)
                    Environment.FailFast("Arena.Scratch: no thread-local key");
            }
            s_scratchKey = key;
            Volatile.Write(ref s_scratchKeyState, 2);
        }
        while (Volatile.Read(ref s_scratchKeyState) != 2)
        {
            // another thread is creating it
        }
    }

    // Fibers (Fibers.cs) each have a scratch arena of their own: a fiber that
    // waits inside Scratch would otherwise share the thread's, and whichever
    // scope closed first would free the other's memory. The scheduler swaps
    // the thread's scratch state on every switch: this puts thread (null:
    // none yet, made on first use), a value the key held, in place and
    // returns what was there.
    internal static void* SwapScratch(void* thread)
    {
        if (Volatile.Read(ref s_scratchKeyState) != 2)
        {
            if (thread == null)
                return null; // nobody has used Scratch yet: nothing to swap
            CreateScratchKey();
        }
        unsafe
        {
            // SAFETY: only passes the key's value on (see ScratchThread).
            void* previous = Platform.pthread_getspecific(s_scratchKey);
            if (previous != thread && Platform.pthread_setspecific(s_scratchKey, thread) != 0)
                Environment.FailFast("Arena.Scratch: can't keep the thread's scratch arena");
            return previous;
        }
    }

    // A fiber's scratch arena, once the fiber has ended.
    // (A buffer call's state, tagged, owns no memory: nothing to free.)
    internal static void FreeScratch(void* thread)
    {
        if (thread != null && ((nint)thread & 1) == 0)
            DestroyArenaOf(thread);
    }

    // Called by the system when a thread with a scratch arena ends.
    [UnmanagedCallersOnly]
    static void DestroyScratch(void* thread)
    {
        FreeScratch(thread);
    }

    // The ScratchThread lives in its own arena's first block, and Destroy
    // clears the Arena it's called on after freeing the blocks: called on
    // thread->Arena, that write lands in freed memory (Windows' heap noticed
    // and stopped Fibers.exe; glibc's and macOS's let it pass). So it's
    // called on a copy.
    static void DestroyArenaOf(void* thread)
    {
        // SAFETY: the fiber or thread has ended; nothing of it uses its
        // scratch memory, the ScratchThread included.
        unsafe
        {
            Arena arena = ((ScratchThread*)thread)->Arena;
            arena.Destroy();
        }
    }

    // Catch.Run (Catch.cs) notes what the thread's scratch key holds when it
    // starts, the own state's Buffer, and where the Scratch calls in use
    // are. After a throw jumps past some of them, it puts those back (the
    // buffer calls it jumped out of can't) and frees what the calls
    // allocated, as their return would have. It makes no scratch arena: a
    // thread without one has none until its first Scratch call. It calls the
    // two through ScratchForCatch, at the end of this file, which only a
    // program that uses Scratch has set.
    internal static void ScratchBeforeCatch(ScratchCheckpoint* saved)
    {
        if (Volatile.Read(ref s_scratchKeyState) != 2)
            return;
        unsafe
        {
            // SAFETY: the receiver owns saved until it unlinks it on
            // either return path. A nested buffer has its own thread.
            void* key = Platform.pthread_getspecific(s_scratchKey);
            saved->Key = key;
            if (key != null && ((nint)key & 1) == 0)
                saved->Buffer = ((ScratchThread*)key)->Buffer;
            ScratchThread* thread = InPlace(key);
            if (thread != null)
            {
                saved->OnEnter = &SaveChildMark;
                saved->Depth = thread->Depth;
                saved->Previous = thread->Checkpoint;
                thread->Checkpoint = saved;
            }
        }
    }

    // Only ScratchBeforeCatch takes this address. Programs with no
    // recovery points do not need the code that copies the mark.
    static void SaveChildMark(ScratchCheckpoint* saved, int depth, ref Mark mark)
    {
        unsafe
        {
            // SAFETY: the enclosing recovery point owns saved until it returns.
            if (saved->Depth == depth)
                saved->Mark = mark;
        }
    }

    internal static void ScratchAfterCatch(ScratchCheckpoint* saved, bool failed)
    {
        if (Volatile.Read(ref s_scratchKeyState) != 2)
            return;
        unsafe
        {
            // SAFETY: read only the saved state, even when the current
            // buffer was on an abandoned stack frame.
            void* before = saved->Key;
            if (before != null && ((nint)before & 1) == 0)
                ((ScratchThread*)before)->Buffer = saved->Buffer;
            ScratchThread* thread = InPlace(before);
            if (thread != null)
                thread->Checkpoint = saved->Previous;
            if (!failed) return;
            // SAFETY: as above. The callbacks the throw jumped out of are
            // gone, and with them everything that could point into what
            // this frees (the compiler kept it inside them). A buffer call's
            // state is never read: its memory may be a stack frame the
            // throw left.
            void* key = Platform.pthread_getspecific(s_scratchKey);
            if (key != before)
            {
                // The thread's own, made inside the Catch.Run (before was
                // null: only then can one be made): it stays the thread's,
                // emptied, as the calls' returns would have left it.
                if (before == null && ((nint)key & 1) == 0)
                {
                    EmptyOwnScratch((ScratchThread*)key);
                    return;
                }
                if (Platform.pthread_setspecific(s_scratchKey, before) != 0)
                    Environment.FailFast("Arena.Scratch: can't keep the thread's scratch arena");
            }
            if (thread != null && thread->Depth > saved->Depth)
            {
                thread->Arena.Restore(saved->Mark);
                thread->Depth = saved->Depth;
            }
        }
    }

    // Frees everything in the thread's own scratch arena, the ScratchThread
    // too, and puts a new ScratchThread, its first allocation, in the key.
    static void EmptyOwnScratch(ScratchThread* own)
    {
        unsafe
        {
            // SAFETY: nothing uses the arena's memory any more (see
            // ScratchAfterCatch); the copy of Arena outlives the ScratchThread.
            Arena arena = own->Arena;
            // Reset invalidates own. If rebuilding the record throws,
            // a later call must see an empty key.
            SwapScratch(null);
            arena.Reset();
            ScratchThread* thread = NewScratchThread(arena);
            if (Platform.pthread_setspecific(s_scratchKey, thread) != 0)
                Environment.FailFast("Arena.Scratch: can't keep the thread's scratch arena");
        }
    }

    /// <summary>
    /// Arena.Scratch in your memory: the scope, and every Scratch call nested
    /// inside the action, allocate from <paramref name="buffer"/> instead of
    /// the thread's scratch arena, for this call only. Nothing comes from
    /// malloc, and an allocation that doesn't fit in what is left of the
    /// buffer ends the program (the arena keeps about 150 bytes of the buffer
    /// for itself on 64-bit targets, 100 on 32-bit ones).
    /// </summary>
    /// <safety>
    /// Nothing may read or write <paramref name="buffer"/> until the action
    /// returns: not the caller, and not the action through a state or input
    /// that holds the same memory. The arena's bookkeeping lives in it. The
    /// compiler still keeps what the scope gives out inside the action.
    /// </safety>
    public static unsafe void Scratch(Span<byte> buffer, ScratchAction action)
    {
#if ZERO_DOTNET
        fixed (byte* pinned = buffer) // real .NET: its GC moves arrays; not this one while the call uses it
#endif
        {
            ScratchThread* thread = EnterBuffer(buffer, out void* previous);
            try { action(new ScratchScope(thread)); }
            finally { LeaveBuffer(thread, previous); }
        }
    }

    /// <summary>The same, with a state the action can read and change, passed by ref.</summary>
    /// <safety>As for Scratch(Span&lt;byte&gt;, ScratchAction).</safety>
    public static unsafe void Scratch<TState>(Span<byte> buffer, ref TState state, ScratchAction<TState> action)
        where TState : allows ref struct
    {
#if ZERO_DOTNET
        fixed (byte* pinned = buffer) // real .NET: its GC moves arrays; not this one while the call uses it
#endif
        {
            ScratchThread* thread = EnterBuffer(buffer, out void* previous);
            try { action(new ScratchScope(thread), ref state); }
            finally { LeaveBuffer(thread, previous); }
        }
    }

    /// <summary>The same, returning the action's result, which can't come from the scope's memory.</summary>
    /// <safety>As for Scratch(Span&lt;byte&gt;, ScratchAction).</safety>
    public static unsafe TResult Scratch<TResult>(Span<byte> buffer, ScratchFunc<TResult> func)
    {
#if ZERO_DOTNET
        fixed (byte* pinned = buffer) // real .NET: its GC moves arrays; not this one while the call uses it
#endif
        {
            ScratchThread* thread = EnterBuffer(buffer, out void* previous);
            try { return func(new ScratchScope(thread)); }
            finally { LeaveBuffer(thread, previous); }
        }
    }

    /// <summary>The same, with a state and a result.</summary>
    /// <safety>As for Scratch(Span&lt;byte&gt;, ScratchAction).</safety>
    public static unsafe TResult Scratch<TState, TResult>(Span<byte> buffer, ref TState state, ScratchFunc<TState, TResult> func)
        where TState : allows ref struct
    {
#if ZERO_DOTNET
        fixed (byte* pinned = buffer) // real .NET: its GC moves arrays; not this one while the call uses it
#endif
        {
            ScratchThread* thread = EnterBuffer(buffer, out void* previous);
            try { return func(new ScratchScope(thread), ref state); }
            finally { LeaveBuffer(thread, previous); }
        }
    }

    /// <summary>The same, with an input the action gets a copy of.</summary>
    /// <safety>As for Scratch(Span&lt;byte&gt;, ScratchAction).</safety>
    public static unsafe void Scratch<TInput>(Span<byte> buffer, TInput input, ScratchActionIn<TInput> action)
        where TInput : allows ref struct
    {
#if ZERO_DOTNET
        fixed (byte* pinned = buffer) // real .NET: its GC moves arrays; not this one while the call uses it
#endif
        {
            ScratchThread* thread = EnterBuffer(buffer, out void* previous);
            try { action(new ScratchScope(thread), input); }
            finally { LeaveBuffer(thread, previous); }
        }
    }

    /// <summary>The same, returning the action's result.</summary>
    /// <safety>As for Scratch(Span&lt;byte&gt;, ScratchAction).</safety>
    public static unsafe TResult Scratch<TInput, TResult>(Span<byte> buffer, TInput input, ScratchFuncIn<TInput, TResult> func)
        where TInput : allows ref struct
    {
#if ZERO_DOTNET
        fixed (byte* pinned = buffer) // real .NET: its GC moves arrays; not this one while the call uses it
#endif
        {
            ScratchThread* thread = EnterBuffer(buffer, out void* previous);
            try { return func(new ScratchScope(thread), input); }
            finally { LeaveBuffer(thread, previous); }
        }
    }

    /// <summary>
    /// Arena.Scratch in <paramref name="bytes"/> of stack: the scope, and
    /// every Scratch call nested inside the action, allocate from memory on
    /// this call's own stack frame instead of the thread's scratch arena.
    /// Nothing comes from malloc, and an allocation that doesn't fit ends the
    /// program (the arena keeps about 150 bytes for itself on 64-bit
    /// targets, 100 on 32-bit ones). Unlike Scratch with a buffer of yours,
    /// it is safe: nothing but the scope ever sees the memory.
    /// The bytes come out of the thread's or fiber's stack, so keep them well
    /// under its size: a fiber's stack is 256 KB by default, but 32 KB on
    /// DOS, 4 KB on a microcontroller and 2 KB on a C64. Too many overflow
    /// the stack.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void ScratchOnStack(int bytes, ScratchAction action)
    {
        Span<byte> buffer = stackalloc byte[StackBytes(bytes)];
#if ZERO_DOTNET
        fixed (byte* pinned = buffer) // real .NET: its GC moves arrays; not this one while the call uses it
#endif
        {
            ScratchThread* thread = EnterBuffer(buffer, out void* previous);
            try { action(new ScratchScope(thread)); }
            finally { LeaveBuffer(thread, previous); }
        }
    }

    /// <summary>The same, with a state the action can read and change, passed by ref.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void ScratchOnStack<TState>(int bytes, ref TState state, ScratchAction<TState> action)
        where TState : allows ref struct
    {
        Span<byte> buffer = stackalloc byte[StackBytes(bytes)];
#if ZERO_DOTNET
        fixed (byte* pinned = buffer) // real .NET: its GC moves arrays; not this one while the call uses it
#endif
        {
            ScratchThread* thread = EnterBuffer(buffer, out void* previous);
            try { action(new ScratchScope(thread), ref state); }
            finally { LeaveBuffer(thread, previous); }
        }
    }

    /// <summary>The same, returning the action's result, which can't come from the scope's memory.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static TResult ScratchOnStack<TResult>(int bytes, ScratchFunc<TResult> func)
    {
        Span<byte> buffer = stackalloc byte[StackBytes(bytes)];
#if ZERO_DOTNET
        fixed (byte* pinned = buffer) // real .NET: its GC moves arrays; not this one while the call uses it
#endif
        {
            ScratchThread* thread = EnterBuffer(buffer, out void* previous);
            try { return func(new ScratchScope(thread)); }
            finally { LeaveBuffer(thread, previous); }
        }
    }

    /// <summary>The same, with a state and a result.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static TResult ScratchOnStack<TState, TResult>(int bytes, ref TState state, ScratchFunc<TState, TResult> func)
        where TState : allows ref struct
    {
        Span<byte> buffer = stackalloc byte[StackBytes(bytes)];
#if ZERO_DOTNET
        fixed (byte* pinned = buffer) // real .NET: its GC moves arrays; not this one while the call uses it
#endif
        {
            ScratchThread* thread = EnterBuffer(buffer, out void* previous);
            try { return func(new ScratchScope(thread), ref state); }
            finally { LeaveBuffer(thread, previous); }
        }
    }

    /// <summary>The same, with an input the action gets a copy of.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void ScratchOnStack<TInput>(int bytes, TInput input, ScratchActionIn<TInput> action)
        where TInput : allows ref struct
    {
        Span<byte> buffer = stackalloc byte[StackBytes(bytes)];
#if ZERO_DOTNET
        fixed (byte* pinned = buffer) // real .NET: its GC moves arrays; not this one while the call uses it
#endif
        {
            ScratchThread* thread = EnterBuffer(buffer, out void* previous);
            try { action(new ScratchScope(thread), input); }
            finally { LeaveBuffer(thread, previous); }
        }
    }

    /// <summary>The same, returning the action's result.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static TResult ScratchOnStack<TInput, TResult>(int bytes, TInput input, ScratchFuncIn<TInput, TResult> func)
        where TInput : allows ref struct
    {
        Span<byte> buffer = stackalloc byte[StackBytes(bytes)];
#if ZERO_DOTNET
        fixed (byte* pinned = buffer) // real .NET: its GC moves arrays; not this one while the call uses it
#endif
        {
            ScratchThread* thread = EnterBuffer(buffer, out void* previous);
            try { return func(new ScratchScope(thread), input); }
            finally { LeaveBuffer(thread, previous); }
        }
    }

    // ScratchOnStack's size, checked: a negative one would be a stackalloc
    // error, and one too small for the arena's bookkeeping stops the program
    // in FromBuffer. The overloads aren't inlined, so each stackalloc is in
    // a frame of its own, freed when the call returns, even in a loop.
    static int StackBytes(int bytes)
    {
        if (bytes <= 0)
            Environment.FailFast("Arena.ScratchOnStack: the size must be positive");
        return bytes;
    }

    // An arena in the buffer, with its ScratchThread as its first allocation,
    // made the thread's scratch state for the call (see ScratchThread):
    // nested Scratch calls find it as EnterScratch finds the thread's own. A
    // fiber switch saves and puts back whichever is in place (SwapScratch),
    // so a fiber can wait inside the call. previous is what to put back when
    // it returns. Not inlined: on a C64 it is 3 KB, which each overload used
    // would copy.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static ScratchThread* EnterBuffer(Span<byte> buffer, out void* previous)
    {
        // For Catch.Run, which puts the thread's state back after a throw
        // out of the call: see ScratchForCatch.
        ScratchForCatch.s_instance = ArenaScratchForCatch.Instance;
        unsafe
        {
            // SAFETY: the caller promised the buffer to this call alone, and
            // the arena is used only until LeaveBuffer, before the call
            // returns. The key holds null or this thread's live state.
            Arena arena = FromBuffer(buffer, "scratch buffer", throwOnOutOfMemory: true);
            ScratchThread* thread = NewScratchThread(arena);
            thread->Depth = 1;
            void* key = Volatile.Read(ref s_scratchKeyState) == 2 ? Platform.pthread_getspecific(s_scratchKey) : null;
            if (key != null && ((nint)key & 1) == 0)
            {
                // Over the thread's own: see ScratchThread.
                previous = ((ScratchThread*)key)->Buffer;
                ((ScratchThread*)key)->Buffer = thread;
            }
            else
                previous = SwapScratch((void*)((nint)thread + 1));
            return thread;
        }
    }

    // Real .NET runs finally blocks even on a throw. Release the handles
    // while the stack frame (or the pin on a caller's buffer) is still live.
    // Zero-mode throws skip finally and use ScratchAfterCatch instead.
    static void LeaveBuffer(ScratchThread* thread, void* previous)
    {
        unsafe
        {
            // SAFETY: thread lives in the buffer, which the call still holds;
            // the key holds what EnterBuffer left (a fiber switch puts it
            // back), and previous was in its place, null or still alive.
            thread->Depth = 0;
            void* key = Platform.pthread_getspecific(s_scratchKey);
            if (((nint)key & 1) == 0)
                ((ScratchThread*)key)->Buffer = (ScratchThread*)previous;
            else
                SwapScratch(previous);
#if ZERO_DOTNET
            // The buffer belongs to the caller, the GC handles and their
            // backing storage to the arena. Destroy through a local copy.
            Arena arena = thread->Arena;
            arena.Destroy();
#endif
        }
    }

    // Share the restore code across callbacks on small targets.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void LeaveScratch(ScratchThread* thread, Mark mark)
    {
        // SAFETY: only the scope and its lists and text allocate from the
        // scratch arena, each only while its callback is the innermost one;
        // the compiler kept everything they gave out inside the callback,
        // which has returned. Nested Scratch calls restore in reverse order.
        unsafe
        {
            thread->Depth--;
            thread->Arena.Restore(mark);
        }
    }

    // ---- For F#'s printf (fsharp/printf/Printf.fs) ----

    // Each thread's format buffer (OpenFormatScope): objects are bumped in
    // [Start, End); Outer is where they went before the scope, for a
    // ToString of the program's and for what doesn't fit. Made on a thread's
    // (or fiber's) first printf and released at thread or fiber exit,
    // unless a throw left a scope open (see FormatBuffers.Free).
    internal struct FormatBuffer
    {
        internal byte* Start;
        internal byte* Ptr;
        internal byte* End;
        internal AllocatorSetting Outer;
        internal int Depth;
    }


    // Fibers (Fibers.cs) each have a buffer of their own, made on their
    // first printf: a fiber can wait inside a format scope (in a value's
    // ToString), and another's scope on the same buffer would end in the
    // middle of its objects. The scheduler swaps the thread's buffer on every
    // switch through Swap, which the first format scope sets: programs
    // without printf don't link Swap, and programs without fibers never call
    // it (the pointer, in a class of its own, is laid out wherever printf
    // or fibers are).
    internal static class FormatBuffers
    {
        internal static delegate*<void*, void*> s_swap;

        // Threaded targets need a key with a destructor. A single-threaded
        // target only switches this pointer when switching fibers.
        static FormatBuffer* s_single;
        static nuint s_key;
        static int s_ready;

        [UnmanagedCallersOnly]
        static void Destroy(void* buffer) => Free(buffer);

        internal static FormatBuffer* Current()
        {
            if (!ThreadsChecked)
                return s_single;
            unsafe
            {
                if (Volatile.Read(ref s_ready) != 2)
                {
                    if (Interlocked.CompareExchange(ref s_ready, 1, 0) == 0)
                    {
                        nuint key = 0;
                        // SAFETY: the key holds only a live FormatBuffer or null.
                        if (Platform.pthread_key_create(&key, (void*)(delegate* unmanaged<void*, void>)&Destroy) != 0)
                            Environment.FailFast("Arena.OpenFormatScope: no thread-local key");
                        s_key = key;
                        Volatile.Write(ref s_ready, 2);
                    }
                    while (Volatile.Read(ref s_ready) != 2) { }
                }
                return (FormatBuffer*)Platform.pthread_getspecific(s_key);
            }
        }

        // A fiber's buffer once the fiber has ended: freed, unless a throw
        // jumped out of a scope in it (Depth above 0). Objects made there
        // may still be in use (an exception Catch.Run handed back, passed on
        // to another fiber), so it stays.
        internal static void Free(void* buffer)
        {
            unsafe
            {
                // SAFETY: the ended fiber's buffer, or null; nothing else uses it.
                if (buffer != null && ((FormatBuffer*)buffer)->Depth == 0)
                {
                    // Under DebugChecks, as an arena's freed memory: an
                    // object left in it reads as garbage.
                    FormatBuffer* b = (FormatBuffer*)buffer;
                    if (DebugChecks)
                        System.Runtime.InteropServices.NativeMemory.Fill(b->Start, (nuint)(b->End - b->Start), PoisonByte);
                    System.Runtime.InteropServices.NativeMemory.Free(buffer);
                }
            }
        }

        // Puts buffer (null: none yet) in place, and returns what was there.
        internal static void* Swap(void* buffer)
        {
            void* previous = Current();
            if (!ThreadsChecked)
                s_single = (FormatBuffer*)buffer;
            else
            {
                // SAFETY: Current initialized the key. The scheduler owns
                // switched-out buffers, the key owns the current one.
                unsafe
                {
                    if (Platform.pthread_setspecific(s_key, buffer) != 0)
                        Environment.FailFast("Arena.OpenFormatScope: can't keep the thread's buffer");
                }
            }
            return previous;
        }
    }

    // 4 KB holds what a line of printf makes; 1 KB on a microcontroller or a
    // Commodore 64 (page sizes of 1 KB and 256 bytes, as ScratchBlockSize).
    static nuint FormatBufferSize => getpagesize() <= 1024 ? (nuint)1024 : 4096;

    // ObjectAllocator's function inside a format scope: zeroed and 8-byte
    // aligned, as every object. What doesn't fit goes where objects went
    // before: it outlives the scope, as it would have without one.
    static unsafe void* AllocateFormatObject(void* context, nuint size)
    {
        unsafe
        {
            // SAFETY: OpenFormatScope set this thread's live buffer as the
            // context; Ptr stays within [Start, End).
            FormatBuffer* buffer = (FormatBuffer*)context;
            // Size first: rounding a size near the top of the address space
            // up would wrap it to a few bytes, which would fit.
            nuint left = (nuint)(buffer->End - buffer->Ptr);
            nuint rounded = (size + 7) & ~(nuint)7;
            if (size <= left && left >= rounded)
            {
                byte* at = buffer->Ptr;
                buffer->Ptr = at + rounded;
                System.Runtime.InteropServices.NativeMemory.Clear(at, size);
                return at;
            }
            // Outside any object scope, objects went to calloc (a null
            // function in the setting).
            if (buffer->Outer.Allocate == null)
                return System.Runtime.ObjectAllocator.AllocateFromHeap(size);
            return buffer->Outer.Allocate(buffer->Outer.Context, size);
        }
    }

    /// <summary>
    /// For F#'s printf: until the returned scope is disposed, the objects the
    /// program creates go in a small buffer of this thread's, and disposing
    /// the scope takes them all back. printf boxes its values, formats and
    /// writes inside one, so a printfn leaves nothing behind but what its call
    /// site made. Text that must outlive the scope (sprintf's) leaves it
    /// through CopyOut. Code of the program's that printf calls, a value's
    /// ToString, runs outside it, through ToStringOutsideFormatScope, so
    /// whatever that code keeps stays. What doesn't fit in the buffer goes
    /// where objects went before, and stays.
    /// </summary>
    /// <safety>
    /// Nothing created inside may outlive the scope: not in a static field,
    /// not in an object from outside. Only printf's own code runs inside.
    /// </safety>
    public static unsafe FormatScope OpenFormatScope()
    {
        FormatScope scope = default;
        unsafe
        {
            // SAFETY: the buffer is this thread's alone; scopes open and close
            // in reverse order, each putting back what it found.
            FormatBuffer* buffer = FormatBuffers.Current();
            if (buffer == null)
            {
                nuint size = FormatBufferSize;
                buffer = (FormatBuffer*)System.Runtime.InteropServices.NativeMemory.Alloc((nuint)sizeof(FormatBuffer) + size);
                if (buffer == null)
                    Environment.FailFast("Arena.OpenFormatScope: out of memory");
                KeptForGood(buffer);
                buffer->Start = (byte*)(buffer + 1);
                buffer->Ptr = buffer->Start;
                buffer->End = buffer->Start + size;
                buffer->Depth = 0;
                FormatBuffers.Swap(buffer);
                FormatBuffers.s_swap = &FormatBuffers.Swap;
            }
            // The outermost scope starts from an empty buffer. (After a throw
            // that jumped out of a scope, Depth stays above 0: objects then
            // pile up, and go where they went before once the buffer is full.)
            if (buffer->Depth == 0)
                buffer->Ptr = buffer->Start;
            buffer->Depth++;
            scope.Buffer = buffer;
            scope.Mark = buffer->Ptr;
            scope.Outer = buffer->Outer;
            scope.Before = CurrentAllocator();
            // Opened inside another (not from a ToString, which runs outside):
            // what doesn't fit still goes where it went before them both.
            delegate*<void*, nuint, void*> format = &AllocateFormatObject;
            if (scope.Before.Allocate != format)
                buffer->Outer = scope.Before;
#if !ZERO_DOTNET
            System.Runtime.CompilerCache.ScopeOpened();
#endif
            System.Runtime.ObjectAllocator.Set(format, buffer);
        }
        scope.Open = true;
        return scope;
    }

    /// <summary>
    /// value.ToString(), with the objects it creates allocated where they
    /// went before the innermost format scope: a ToString is the program's
    /// code, and may keep what it makes (a cache in a field, a static).
    /// Outside a format scope, the same as value.ToString().
    /// </summary>
    public static string? ToStringOutsideFormatScope(object value)
    {
        if (value == null)
            return null;
        AllocatorSetting inside = CurrentAllocator();
        unsafe
        {
            delegate*<void*, nuint, void*> format = &AllocateFormatObject;
            if (inside.Allocate != format)
                return value.ToString();
            // SAFETY: inside a format scope, the context is this thread's buffer.
            SetAllocator(((FormatBuffer*)inside.Context)->Outer);
        }
        string? text = value.ToString();
        SetAllocator(inside);
        return text;
    }

    /// <summary>From OpenFormatScope, for a using block (F#'s use).</summary>
    public ref struct FormatScope : System.IDisposable
    {
        internal FormatBuffer* Buffer;
        internal byte* Mark;
        internal AllocatorSetting Outer;
        internal AllocatorSetting Before;
        internal bool Open;

        /// <summary>
        /// A copy of <paramref name="text"/> made where objects went before
        /// the scope, so it outlives it. Null stays null.
        /// </summary>
        public readonly string? CopyOut(string text)
        {
            if (!Open)
                Environment.FailFast("Arena.FormatScope.CopyOut: the scope is closed");
            return CopyStringWith(Before, text);
        }

        /// <summary>
        /// Puts back where objects went before, and takes back everything made
        /// inside. A second Dispose does nothing.
        /// </summary>
        public void Dispose()
        {
            if (!Open)
                return;
            Open = false;
            SetAllocator(Before);
            unsafe
            {
                // SAFETY: the buffer is this thread's, and this the innermost
                // scope: nothing made after Mark is used again.
                Buffer->Ptr = Mark;
                Buffer->Outer = Outer;
                Buffer->Depth--;
            }
        }
    }
}

// What Catch.Run (Catch.cs) asks of Arena.Scratch, as virtual methods of an
// object that exists once a thread has called Scratch. Virtual on purpose:
// the compiler leaves a virtual method out of a program unless something
// creates its class and something calls it, so Arena.ScratchBeforeCatch and
// ScratchAfterCatch (5 KB on a C64) are only in programs that use both
// Catch.Run and Arena.Scratch. A direct call from Catch.Run would bring them
// into every program that catches, and a pointer to them set here, into
// every program that uses Scratch.
internal abstract class ScratchForCatch
{
    // Null until a thread calls Arena.Scratch.
    internal static ScratchForCatch? s_instance;

    internal abstract unsafe void Before(ScratchCheckpoint* saved);
    internal abstract unsafe void After(ScratchCheckpoint* saved, bool failed);
}

internal sealed class ArenaScratchForCatch : ScratchForCatch
{
    // Made by the static constructor, so with calloc, whatever arena objects
    // are going to at the time.
    internal static readonly ArenaScratchForCatch Instance = new ArenaScratchForCatch();

    internal override unsafe void Before(ScratchCheckpoint* saved)
    {
        unsafe { Arena.ScratchBeforeCatch(saved); } // SAFETY: receiver's stack
    }

    internal override unsafe void After(ScratchCheckpoint* saved, bool failed)
    {
        unsafe { Arena.ScratchAfterCatch(saved, failed); } // SAFETY: paired with Before
    }
}
