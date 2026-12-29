// Arena.CopyOut: a copy of everything a value reaches in an arena, made
// somewhere else, so the arena can be emptied.
//
// Immutable data makes a new version on every change: an F# record updated
// with `with`, a list with an item added in front, a persistent map. The old
// version is left behind, and with no collector nothing frees it, so an arena
// that holds such a value for long grows for as long as the program runs.
//
// A copying collector's answer works here too: copy what is still reachable
// into a fresh arena, then empty the old one.
//
//   before                          after CopyOut, then old.Reset()
//
//   old arena                       old arena (empty)
//   [model v1][list][v2][garbage]   [                               ]
//   [model v3][list][closure] ...
//                                   fresh arena
//   static data (shared)            [model v3][list]
//   ["title"]                         -> ["title"] still in static data
//
// Only what lives in this arena is copied. Anything else the graph points to
// (string literals, static data, objects in other arenas or on the heap) is
// shared, because it outlives the arena anyway; the copy doesn't look inside
// it. An object reached twice is
// copied once, so shared structure stays shared (fifty undo boards that share
// most of their cards copy as one set of cards) and cycles are fine.
//
// It works for any type without code for it: the compiler writes for every
// type with references where they are (zerocore/Runtime/MethodTable.cs), as
// .NET's collector needs, and zero mode has that too. On .NET (ZERO_DOTNET)
// objects aren't in arenas, the collector frees what nothing reaches, and
// CopyOut returns the value itself.

#nullable enable annotations
#if !ZERO_DOTNET
using System;
using Internal.Runtime;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
#endif

public partial struct Arena
{
    /// <summary>
    /// A copy of <paramref name="root"/> and of every object it reaches that
    /// lives in this arena, allocated where objects are going now: open
    /// AllocateObjectsHere() on another arena first. Objects outside this
    /// arena are shared, not copied; an object reached twice is copied once.
    /// The original is left as it was, so after the copy this arena can be
    /// emptied with Reset() while the copy lives on.
    /// An object outside the arena is shared as it is, references and all:
    /// one that points back into the arena (a heap object given an arena
    /// object later) still points there after the copy, so keep the value's
    /// objects in the arena, root included. A root outside the arena that
    /// reaches the arena's objects is refused (FailFast).
    /// Only object references are followed: a pointer or handle into the
    /// arena's raw memory (a field of pointer type, or lib's ArenaList and
    /// the like, which keep their items there) is copied as a number and
    /// goes stale once the arena is emptied; DebugChecks catches a later
    /// use of a stale arena block. .NET's collections (List, Dictionary,
    /// HashSet, Queue, Stack, BitArray) are objects and are copied, and the
    /// copies grow in the arena they were copied to.
    /// <code>
    /// using (fresh.AllocateObjectsHere()) // SAFETY: see AllocateObjectsHere
    ///     model = old.CopyOut(model);
    /// old.Reset();
    /// </code>
    /// On .NET, where objects aren't in arenas, it returns
    /// <paramref name="root"/>.
    /// </summary>
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(root))]
    public T? CopyOut<T>(T? root) where T : class
    {
#if ZERO_DOTNET
        return root;
#else
        if (root == null)
            return null;
        unsafe
        {
            if (_state == null)
                Environment.FailFast("Arena.CopyOut: the arena was not created");
            if (CurrentAllocator().Context == _state)
                Environment.FailFast("Arena.CopyOut: objects are being allocated in this arena; open AllocateObjectsHere on another one first");

            // SAFETY: root is a live object; GraphCopy reads objects through
            // their method tables' sizes and reference maps, and writes only
            // into the copies it allocates.
            GraphCopy copy = new GraphCopy(this);
            nint address = Unsafe.As<T, nint>(ref root);
            // A root made outside the arena (on the heap, before the scope
            // opened) is copied as it is, which is nothing: if it reaches the
            // arena's objects, directly or through other outside objects (a
            // heap List's array), it would keep pointing into the arena once
            // it is emptied. So such a root is walked, outside objects and
            // all, and refused if anything in it points in.
            if (!IsLive((void*)address) && copy.OutsideReachesSource(address))
            {
                copy.Dispose();
                Environment.FailFast("Arena.CopyOut: the value lives outside the arena but holds objects from it; make it in the arena too");
            }
            nint result = copy.Translate(address);
            copy.Run();
            copy.Finish();
            copy.Dispose();
            return Unsafe.As<nint, T>(ref result);
        }
#endif
    }

#if !ZERO_DOTNET
    // Temporary.Run only returns strings or flat arrays here. Nothing
    // reachable from an older result can point into the new tail.
    internal readonly bool CreatedSince(object? value, Mark mark)
    {
        unsafe
        {
            // SAFETY: compare the object's address without reading it.
            return value != null && InTail(_state, (Block*)mark.Block, mark.Ptr,
                Unsafe.As<object?, nint>(ref value));
        }
    }

    static bool InTail(State* state, Block* first, byte* from, nint address)
    {
        unsafe
        {
            // SAFETY: walk the live chain rather than dereferencing a
            // potentially expired mark. Only compare addresses.
            Block* block = state->First;
            while (block != null && block != first) block = block->Next;
            for (; block != null; block = block->Next)
            {
                byte* start = block == first ? from : block->Start;
                byte* end = block == state->Current ? state->Ptr : block->End;
                if ((byte*)address >= start && (byte*)address < end) return true;
            }
            return false;
        }
    }

    internal static bool IsBox(object value)
    {
        unsafe { return value.m_pEEType->IsValueType; } // SAFETY: a live object's type
    }

    /// <summary>
    /// A new box, wherever the old one is, with new copies of the texts in the
    /// struct, whatever memory those are in, of the boxes in it, and of this
    /// arena's objects. Boxes in boxes are followed eight deep: a box can be
    /// made to hold itself.
    /// </summary>
    internal object CopyBox(object box, int depth = 0)
    {
        unsafe
        {
            // SAFETY: a live object's type, address and bytes.
            MethodTable* type = box.m_pEEType;
            object copy = type->HasPointers && IsLive((void*)Unsafe.As<object, nint>(ref box)) ? CopyOut(box)!
                : RuntimeExports.RhBox(type, ref Unsafe.As<RawData>(box).Data)!; // a box is never of an int?
            CopyFields(copy, box, depth);
            return copy;
        }
    }

    void CopyFields(object copy, object box, int depth)
    {
        unsafe
        {
            // SAFETY: only the reference fields of the copy are written, which
            // nobody else has: the map is the compiler's, and a box is no array.
            MethodTable* type = copy.m_pEEType;
            if (!type->HasPointers)
                return;
            nint address = Unsafe.As<object, nint>(ref copy), from = Unsafe.As<object, nint>(ref box);
            nint size = (nint)GraphCopy.SizeOf(address, type);
            for (int series = 0; series < (int)type->GCSeriesCount; series++)
            {
                nint* field = (nint*)(address + type->GCSeriesOffset(series));
                nint* end = (nint*)((byte*)field + type->GCSeriesSize(series) + size);
                for (; field < end; field++)
                {
                    ref object? value = ref Unsafe.AsRef<object?>(field);
                    if (value == null)
                        continue;
                    bool isBox = depth < 8 && IsBox(value);
                    ref object old = ref Unsafe.AsRef<object>((void*)(from + ((nint)field - address)));
                    if (!ReferenceEquals(value, old))
                    {
                        // CopyOut has copied it, but not a text of another arena in it.
                        if (isBox)
                            CopyFields(value, old, depth + 1);
                    }
                    else if (value is string text)
                        value = new string(text.AsSpan());
                    else if (isBox)
                        value = CopyBox(value, depth + 1);
                    else if (IsLive((void*)*field))
                        value = CopyOut(value);
                }
            }
        }
    }

    // CopyOut for an exception that leaves a dependency injection scope.
    // Nobody can be told to make it in the scope: one outside this arena
    // isn't refused, but gets the copies of the arena's objects it points at.
    // So does what it holds, as far as that is safe to look at:
    //
    //   in the arena the exception goes to    everything: that arena serves
    //                                         this thread only
    //   elsewhere (the heap)                  exceptions, their arrays and
    //                                         collections, and other objects,
    //                                         three deep. A linked list's or
    //                                         tree's cells count as one
    //
    // Never a collection inside such another object. It may be a cache that
    // another thread adds to, and a collection on the heap frees the array
    // it outgrows.
    //
    // Apart from CopyOut, so that only programs with scopes have it.
#if ZERO_SDK
    internal Exception CopyOutError(Exception error, Mark since = default)
#else
    internal Exception CopyOutError(Exception error)
#endif
    {
        unsafe
        {
            if (CurrentAllocator().Context == _state)
                Environment.FailFast("Arena.CopyOut: objects are being allocated in this arena; open AllocateObjectsHere on another one first");
            // SAFETY: as in CopyOut. An outside object's fields get copies
            // of what they pointed at, so of the same type.
            GraphCopy copy = new GraphCopy(this);
            copy._t->Home = Of(CurrentAllocator());
#if ZERO_SDK
            // Restore releases only the tail of the marked block and
            // subsequent blocks. Older objects keep their identity, even
            // when one of their fields needs to be pointed at a copy.
            copy._t->Since = (Block*)since.Block;
            copy._t->Start = since.Ptr;
#endif
            nint address = Unsafe.As<Exception, nint>(ref error);
            if (!copy.InSource(address))
                copy.Follow(address);
            nint result = copy.Translate(address);
            copy.RunMending();
            copy.FinishMending();
            copy.Dispose();
            return Unsafe.As<nint, Exception>(ref result);
        }
    }

    // The copy's bookkeeping, in one block of memory of its own (not in
    // either arena): which objects are copied already, the copies whose
    // references still point into the old arena (a list, not recursion, so
    // a list of a million items doesn't need a million frames of stack),
    // and the collections copied. A throw out of the copy (an allocation
    // failing under Catch.Run, a key's GetHashCode) skips Dispose: the
    // block is registered with Catch, whose Run frees it then.
    struct Tables
    {
        public nint* Slots;   // open addressing: Slots[i] == 0 is empty; the copy at Slots[capacity + i]
        public nuint Mask;    // capacity - 1, a power of two
        public nuint Count;
        public nint* Pending; // copies whose fields to translate
        public nuint PendingCount, PendingCapacity;
        public nint* Collections; // copies implementing IHasCollectionHome
        public nuint CollectionCount, CollectionCapacity;
        public nint* Later;   // when mending: outside objects one step further away
        public nuint LaterCount, LaterCapacity;
        public unsafe delegate*<ref GraphCopy, nint*, void> Mend; // CopyOutError's: translates a field, and says what to follow
        public nint Outside;  // when mending: the outside object being translated, or the collection or exception it is part of; 0 for a copy
        public bool Changed;  // that collection knows
        public nint Current;  // the object being translated
        public nint Holder;   // Outside, or the copy
        public bool Direct;   // the holder is an exception, or a collection one holds
        public Arena Home;    // where the exception goes, or none
#if ZERO_SDK
        public Block* Since;  // null for a whole arena
        public byte* Start;
#endif
    }

    struct GraphCopy
    {
        readonly Arena _source;
        internal readonly Tables* _t;
        readonly Catch.Ticket _ticket;

        public GraphCopy(Arena source)
        {
            unsafe
            {
                // SAFETY: the block and its tables are this copy's own, sized
                // as allocated; each pointer is stored as soon as it exists,
                // so Free finds whatever was made before a failure.
                _source = source;
                _t = (Tables*)NativeMemory.AllocZeroed((nuint)sizeof(Tables));
                _ticket = Catch.Opened((nint)_t, &Free);
                _t->Mask = 63;
                _t->Slots = (nint*)NativeMemory.AllocZeroed(2 * (_t->Mask + 1) * (nuint)sizeof(nint));
                _t->PendingCapacity = 64;
                _t->Pending = (nint*)NativeMemory.Alloc(_t->PendingCapacity * (nuint)sizeof(nint));
            }
        }

        static void Free(nint block)
        {
            unsafe
            {
                // SAFETY: block is a Tables from the constructor, freed once
                // (by Dispose, or by the Catch.Run a throw reached).
                Tables* t = (Tables*)block;
                NativeMemory.Free(t->Slots);
                NativeMemory.Free(t->Pending);
                NativeMemory.Free(t->Later);
                NativeMemory.Free(t->Collections);
                NativeMemory.Free(t);
            }
        }

        public void Dispose()
        {
            unsafe
            {
                // SAFETY: Closing says whether the block is still ours to free.
                if (Catch.Closing(_ticket))
                    Free((nint)_t);
            }
        }

        // Fibonacci hashing of the address; objects are 4-byte aligned at
        // least, so the low bits say little.
        readonly nuint Slot(nint address)
        {
            unsafe
            {
                // SAFETY: _t is this copy's block.
                return (nuint)(((ulong)address >> 2) * 0x9E3779B97F4A7C15UL >> 32) & _t->Mask;
            }
        }

        internal bool InSource(nint address)
        {
            unsafe
            {
                // SAFETY: compare addresses only, walking the live chain
                // rather than dereferencing a potentially expired mark.
#if ZERO_SDK
                if (_t->Since != null)
                    return InTail(_source._state, _t->Since, _t->Start, address);
#endif
                return _source.IsLive((void*)address);
            }
        }

        // The copy of the object at address: made now if it is in the source
        // arena and not copied yet, the object itself if it isn't there.
        public nint Translate(nint address)
        {
            unsafe
            {
                // SAFETY: addresses are live objects or zero; the tables are this copy's own.
                if (address == 0 || !InSource(address))
                    return address;
                nint* slots = _t->Slots;
                nuint mask = _t->Mask;
                nuint slot = Slot(address);
                while (slots[slot] != 0)
                {
                    if (slots[slot] == address)
                        return slots[mask + 1 + slot];
                    slot = (slot + 1) & mask;
                }

                nint copy = CopyObject(address);
                Remember(address, copy);
                MethodTable* type = *(MethodTable**)copy;
                if (type->HasPointers)
                    Append(&_t->Pending, &_t->PendingCount, &_t->PendingCapacity, copy);
                if (Unsafe.As<nint, object>(ref copy) is System.Collections.Generic.IHasCollectionHome)
                    Append(&_t->Collections, &_t->CollectionCount, &_t->CollectionCapacity, copy);
                return copy;
            }
        }

        // Whether address is in the table.
        bool Seen(nint address)
        {
            unsafe
            {
                // SAFETY: the tables are this copy's own, sized as allocated.
                nint* slots = _t->Slots;
                for (nuint slot = Slot(address); slots[slot] != 0; slot = (slot + 1) & _t->Mask)
                    if (slots[slot] == address)
                        return true;
                return false;
            }
        }

        // Puts from -> to in the table (from is not in it yet).
        void Remember(nint from, nint to)
        {
            unsafe
            {
                // SAFETY: the tables are this copy's own, sized as allocated;
                // at most half full, so a free slot is always found.
                nint* slots = _t->Slots;
                nuint mask = _t->Mask;
                nuint slot = Slot(from);
                while (slots[slot] != 0)
                    slot = (slot + 1) & mask;
                slots[slot] = from;
                slots[mask + 1 + slot] = to;
                if (++_t->Count * 2 > mask)
                    Grow();
            }
        }

        // One more entry in a list of the block's, grown as needed.
        static unsafe void Append(nint** list, nuint* count, nuint* capacity, nint value)
        {
            unsafe
            {
                // SAFETY: the list is the block's own; the new pointer is
                // stored before anything else can fail.
                if (*count == *capacity)
                {
                    *capacity = *capacity == 0 ? 16 : *capacity * 2;
                    *list = (nint*)NativeMemory.Realloc(*list, *capacity * (nuint)sizeof(nint));
                }
                (*list)[(*count)++] = value;
            }
        }

        // The copies' references, until none points into the source.
        public void Run()
        {
            unsafe
            {
                // SAFETY: PendingCount counts the entries written.
                while (_t->PendingCount > 0)
                    Fields(_t->Pending[--_t->PendingCount], translate: true);
            }
        }

        // What the table has for address, or 0. For CopyOutError.
        nint Find(nint address)
        {
            unsafe
            {
                // SAFETY: the tables are this copy's own, sized as allocated.
                nint* slots = _t->Slots;
                for (nuint slot = Slot(address); slots[slot] != 0; slot = (slot + 1) & _t->Mask)
                    if (slots[slot] == address)
                        return slots[_t->Mask + 1 + slot];
                return 0;
            }
        }

        // Run for CopyOutError, which goes on into outside objects.
        public void RunMending()
        {
            unsafe
            {
                // SAFETY: the counts are of the entries written.
                _t->Mend = &Mended;
                for (int away = 0; ; away++)
                {
                    while (_t->PendingCount > 0)
                    {
                        nint next = _t->Pending[--_t->PendingCount];
                        // Copies aren't in the table.
                        _t->Outside = Find(next);
                        _t->Changed = false;
                        _t->Current = next;
                        _t->Holder = _t->Outside != 0 ? _t->Outside : next;
                        _t->Direct = Unsafe.As<nint, object>(ref _t->Holder) is Exception ||
                            _t->Outside != 0 && IsCollection(_t->Outside) && !_t->Home.IsLive((void*)_t->Outside);
                        Fields(next, translate: true);
                    }
                    if (_t->LaterCount == 0 || away == 3)
                        return;
                    while (_t->LaterCount > 0)
                        Append(&_t->Pending, &_t->PendingCount, &_t->PendingCapacity, _t->Later[--_t->LaterCount]);
                }
            }
        }

        // Finish for CopyOutError. An immutable collection builds a new tree
        // to hash its keys again. If it is outside the arena the exception
        // goes to, it may outlive that arena: its tree is made on the heap.
        public void FinishMending()
        {
            unsafe
            {
                nint source = (nint)_source._state;
                AllocatorSetting current = CurrentAllocator();
                // SAFETY: the list holds live collections, copies or not.
                for (nuint i = 0; i < _t->CollectionCount; i++)
                {
                    nint address = _t->Collections[i];
                    bool outlives = _t->Home._state != null && !_t->Home.IsLive((void*)address);
                    SetAllocator(outlives ? default : current);
                    ((System.Collections.Generic.IHasCollectionHome)Unsafe.As<nint, object>(ref address)).Copied(source);
                }
                SetAllocator(current);
            }
        }

        // Once every reference is translated: each copied collection grows
        // in its new arena from now on, and Dictionary and HashSet hash
        // their copied keys again (an object's default hash is its address).
        public void Finish()
        {
            unsafe
            {
                nint source = (nint)_source._state;
                // SAFETY: the list holds copies of collections, made above.
                for (nuint i = 0; i < _t->CollectionCount; i++)
                {
                    nint copy = _t->Collections[i];
                    ((System.Collections.Generic.IHasCollectionHome)Unsafe.As<nint, object>(ref copy)).Copied(source);
                }
            }
        }

        // Whether the object at address, outside the source, or any outside
        // object it reaches, points into the source (CopyOut's check of a
        // root outside it). Nothing is copied: the table only marks what was
        // seen, so each object is looked at once and cycles end.
        public bool OutsideReachesSource(nint address)
        {
            unsafe
            {
                // SAFETY: PendingCount counts the entries written.
                Remember(address, address);
                Append(&_t->Pending, &_t->PendingCount, &_t->PendingCapacity, address);
                while (_t->PendingCount > 0)
                    if (Fields(_t->Pending[--_t->PendingCount], translate: false))
                        return true;
                return false;
            }
        }

        // For CopyOutError: an object outside the source, to look at its
        // fields once.
        public void Follow(nint address)
        {
            unsafe
            {
                // SAFETY: the tables are this copy's own.
                if (Seen(address))
                    return;
                Remember(address, address);
                Append(&_t->Pending, &_t->PendingCount, &_t->PendingCapacity, address);
            }
        }

        // The outside collection being translated, if it is one, gets Copied
        // in Finish. Once for all of a tree's nodes: noted in the table under
        // an address that no object has.
        void HashAgain()
        {
            unsafe
            {
                // SAFETY: the tables are this copy's own.
                if (!_t->Changed && _t->Outside != 0 && IsCollection(_t->Outside) && !Seen(_t->Outside | 1))
                {
                    Remember(_t->Outside | 1, 1);
                    Append(&_t->Collections, &_t->CollectionCount, &_t->CollectionCapacity, _t->Outside);
                }
                _t->Changed = true;
            }
        }

        static bool IsCollection(nint address) =>
            Unsafe.As<nint, object>(ref address) is System.Collections.Generic.IHasCollectionHome;

        // Points the field at the copy. If there was none to make, the
        // object is outside: CopyOutError says when to mend it too.
        static unsafe void Mended(ref GraphCopy graph, nint* field)
        {
            unsafe
            {
                // SAFETY: a field of an exception, or of what it reaches in
                // the source, points at a live object.
                Tables* t = graph._t;
                nint address, copy;
                // Another thread may be writing to an object outside: what it
                // stored meanwhile stays, and is looked at instead.
                do
                {
                    address = *field;
                    copy = graph.Translate(address);
                }
                while (copy != address && System.Threading.Interlocked.CompareExchange(ref *field, copy, address) != address);
                if (address == 0)
                    return;
                if (copy != address)
                {
                    // Maybe a dictionary's key. Collections that didn't
                    // change keep the buckets they have, which may be in
                    // use on other threads.
                    graph.HashAgain();
                    return;
                }
                if (!(*(MethodTable**)address)->HasPointers)
                    return;
                object value = Unsafe.As<nint, object>(ref address);
                nint holder = graph.Find(address);
                if (holder != 0)
                {
                    // Immutable dictionaries and sets share nodes. This one
                    // was looked at for another of them, which alone knows of
                    // a key that changed. (One with no such key keeps its
                    // tree. A dictionary of a linked list's nodes has them
                    // as values, and isn't touched.)
                    if (holder != t->Outside && value is System.Collections.Generic.ISharedNode)
                        graph.HashAgain();
                    return;
                }
                bool home = t->Home.IsLive((void*)address);
#if ZERO_SDK
                // An object before the mark belongs to this thread too.
                // Follow all its fields, even when the copy goes to the
                // heap and the usual limit for shared objects would apply.
                if (t->Since != null && graph._source.IsLive((void*)address))
                    home = true;
#endif
                if (value is Exception)
                    graph.Follow(address);
                else if (!home && !t->Direct && t->Outside == 0)
                    return; // held by an object of the scope's: not the exception's data
                else if (value is Array or System.Collections.Generic.ICollectionNode)
                {
                    // Under its collection or exception, if that is whose it is.
                    graph.Remember(address, t->Direct || t->Outside != 0 && IsCollection(t->Outside) ? t->Holder : address);
                    Append(&t->Pending, &t->PendingCount, &t->PendingCapacity, address);
                }
                else if (home || t->Direct && IsCollection(address) || *(nint*)address == *(nint*)t->Current)
                    graph.Follow(address);
                else if (!IsCollection(address))
                {
                    graph.Remember(address, address);
                    Append(&t->Later, &t->LaterCount, &t->LaterCapacity, address);
                }
            }
        }

        // Each reference field of the object at address: translated to its
        // copy, or only looked at, to say whether one points into the source.
        bool Fields(nint address, bool translate)
        {
            unsafe
            {
                // SAFETY: address is a whole live object (one of the copies, or
                // CopyOut's root); the reference map is the compiler's for its
                // type, and only its reference fields are written.
                MethodTable* type = *(MethodTable**)address;
                if (!type->HasPointers)
                    return false;
                nuint size = SizeOf(address, type);
                nint count = type->GCSeriesCount;
                if (count > 0)
                {
                    for (int series = 0; series < (int)count; series++)
                    {
                        nint* field = (nint*)(address + type->GCSeriesOffset(series));
                        nint* end = (nint*)((byte*)field + type->GCSeriesSize(series) + (nint)size);
                        for (; field < end; field++)
                            if (Field(field, translate))
                                return true;
                    }
                    return false;
                }

                // Structs in an array: the pattern from the first element's
                // place to the end of the object (which ends a pointer before
                // size: size counts a header slot zero mode doesn't have).
                nint* at = (nint*)(address + type->GCSeriesOffset(0));
                nint* stop = (nint*)(address + (nint)size - sizeof(nint));
                while (at < stop)
                {
                    for (int pair = 0; pair < (int)-count && at < stop; pair++)
                    {
                        nint* run = at + type->GCPatternPointers(pair);
                        for (; at < run; at++)
                            if (Field(at, translate))
                                return true;
                        at = (nint*)((byte*)at + type->GCPatternSkip(pair));
                    }
                }
                return false;
            }
        }

        unsafe bool Field(nint* field, bool translate)
        {
            unsafe
            {
                // SAFETY: field is a reference field of a whole live object.
                if (translate)
                {
                    if (_t->Mend != null)
                        _t->Mend(ref this, field);
                    else
                        *field = Translate(*field);
                    return false;
                }
                nint value = *field;
                if (value == 0)
                    return false;
                if (_source.IsLive((void*)value))
                    return true;
                if (!Seen(value))
                {
                    Remember(value, value);
                    Append(&_t->Pending, &_t->PendingCount, &_t->PendingCapacity, value);
                }
                return false;
            }
        }

        void Grow()
        {
            unsafe
            {
                // SAFETY: the tables are this copy's own, sized as allocated;
                // the new one is a single block, stored before the old is freed.
                nint* old = _t->Slots;
                nuint oldCapacity = _t->Mask + 1;
                nuint mask = oldCapacity * 2 - 1;
                nint* slots = (nint*)NativeMemory.AllocZeroed(2 * (mask + 1) * (nuint)sizeof(nint));
                for (nuint i = 0; i < oldCapacity; i++)
                {
                    if (old[i] == 0)
                        continue;
                    nuint slot = (nuint)(((ulong)old[i] >> 2) * 0x9E3779B97F4A7C15UL >> 32) & mask;
                    while (slots[slot] != 0)
                        slot = (slot + 1) & mask;
                    slots[slot] = old[i];
                    slots[mask + 1 + slot] = old[oldCapacity + i];
                }
                _t->Slots = slots;
                _t->Mask = mask;
                NativeMemory.Free(old);
            }
        }

        // The object's size as the allocator counted it: BaseSize, which
        // includes a header slot zero mode puts at the end, plus the elements
        // of an array or a string.
        internal static unsafe nuint SizeOf(nint address, MethodTable* type)
        {
            unsafe
            {
                // SAFETY: address is a live object of type.
                nuint size = type->BaseSize;
                uint component = type->ComponentSize;
                if (component != 0)
                    size += (nuint)(uint)*(int*)(address + sizeof(nint)) * component;
                return size;
            }
        }

        // A new object of the same type, allocated as the compiler would have
        // (so a boxed long stays aligned on 32-bit targets), with the same
        // bytes after the method table pointer: fields, or length and
        // elements, and an exception's recorded stack trace, which crash
        // tracing keeps after its fields (ExceptionTrace.AllocationSize).
        static nint CopyObject(nint address)
        {
            unsafe
            {
                // SAFETY: address is a live object; the copy is allocated as large and filled after its method table.
                MethodTable* type = *(MethodTable**)address;
                object made = type->ComponentSize != 0
                    ? RuntimeExports.RhpNewArray(type, *(int*)(address + sizeof(nint)))
                    : sizeof(nint) == 4 && type->RequiresAlign8 && type->IsValueType
                        ? RuntimeExports.RhpNewFastMisalign(type)
                        : RuntimeExports.RhpNewFast(type);
                nint copy = Unsafe.As<object, nint>(ref made);
                // The fields end a pointer before SizeOf (its header slot);
                // an exception's trace starts at BaseSize and fills the rest
                // of what AllocationSize made room for.
                nuint traced = type->ComponentSize == 0 && ExceptionTrace.Supported
                    ? ExceptionTrace.AllocationSize(type) : type->BaseSize;
                nuint bytes = traced != type->BaseSize
                    ? traced - (nuint)sizeof(nint)
                    : SizeOf(address, type) - 2 * (nuint)sizeof(nint);
                NativeMemory.Copy((void*)(address + sizeof(nint)), (void*)(copy + sizeof(nint)), bytes);
                return copy;
            }
        }
    }
#endif
}
