// Where List<T>, Dictionary<TKey, TValue>, HashSet<T>, Queue<T>, Stack<T> and
// BitArray keep their items.
//
// A collection notes, when it is made, where objects come from at that moment
// (its home): the heap (calloc), or an arena while a scope sends objects
// there (Arena.AllocateObjectsHere). Every array it makes later comes from
// the same place, whatever scope is open when it grows, so its arrays live
// exactly as long as it does:
//
//   heap list, grows inside an arena scope   ->  new array from the heap,
//                                                 not the arena (which would
//                                                 leave the list pointing
//                                                 into freed memory)
//   list made in an arena, grows later       ->  new array from that arena
//
// There is no garbage collector, so an array a collection outgrows would stay
// allocated for good. A collection is its arrays' only holder: one whose home
// is the heap gives back each array it replaces (when it grows, or
// TrimExcess shrinks it). In an arena, the old arrays go when the arena does.

#nullable enable annotations
namespace System.Collections.Generic
{
    // Where a collection's arrays come from: the allocator set when it was made.
    internal readonly unsafe struct CollectionHome
    {
        private readonly delegate*<void*, nuint, void*> _allocate;
        private readonly void* _context;

        private CollectionHome(delegate*<void*, nuint, void*> allocate, void* context)
        {
            _allocate = allocate;
            _context = context;
        }

        // Where objects made now on this thread come from.
        internal static CollectionHome Here()
        {
            System.Runtime.ObjectAllocator.Get(out delegate*<void*, nuint, void*> allocate, out void* context);
            return new CollectionHome(allocate, context);
        }

        internal bool IsHeap => _allocate == null;

        // For Arena.CopyOut (lib/ArenaCopy.cs), which copies a collection out
        // of an arena: if that arena (its state's address) was the home, the
        // copy's home is where objects go now, where the copy was made.
        internal CollectionHome MovedFrom(nint arena) => (nint)_context == arena ? Here() : this;

        // From now on, this thread's objects come from here. Not for an
        // interrupt (see Enter), which has none of its own to put back.
        internal void Use()
        {
#if WASM && INTERRUPTS
            if (System.Runtime.CatchFrames.InInterrupt)
                return;
#endif
            System.Runtime.ObjectAllocator.Set(_allocate, _context);
        }

        // Until Dispose, this thread's objects come from here.
        internal Scope Enter()
        {
#if WASM && INTERRUPTS
            // An interrupt can run a Lazy factory, but cannot allocate.
            // Its core may share the main program's allocator while that
            // program changes it. Never switch or restore it here.
            if (System.Runtime.CatchFrames.InInterrupt)
                return default;
#endif
            System.Runtime.ObjectAllocator.Get(out delegate*<void*, nuint, void*> allocate, out void* context);
            if (allocate == _allocate && context == _context)
                return default;
            System.Runtime.ObjectAllocator.Set(_allocate, _context);
            return new Scope(allocate, context);
        }

        internal ref struct Scope
        {
            private readonly delegate*<void*, nuint, void*> _allocate;
            private readonly void* _context;
            private readonly bool _restore;

            internal Scope(delegate*<void*, nuint, void*> allocate, void* context)
            {
                _allocate = allocate;
                _context = context;
                _restore = true;
            }

            // When the caller uses a different allocator, copy any
            // strings the owner will retain into its own storage.
            internal bool Changed => _restore;

            // Puts back the allocator that was in effect.
            public void Dispose()
            {
                if (_restore)
                    System.Runtime.ObjectAllocator.Set(_allocate, _context);
            }
        }
    }

    // A collection Arena.CopyOut tells, once the whole copy is done, that it
    // is a copy of one in the arena given. Its home moves out of that arena,
    // so the copy grows where it lives now and not in an arena about to be
    // emptied (a home is two pointers that aren't object references, so the
    // copy can't find it on its own). Dictionary and HashSet also hash their
    // keys again: the copies are new objects, and an object's default hash
    // is its address.
    internal interface IHasCollectionHome
    {
        void Copied(nint arena);
    }

    // An object a collection is made of, such as a tree's node: a changed key
    // in one is the collection's. Or one around a collection, which isn't
    // reached another way.
    internal interface ICollectionNode { }

    // One that several collections can have at once: the immutable ones'.
    internal interface ISharedNode : ICollectionNode { }

    // For CollectionMemory.CallUnderMark: a call it can make, whatever the
    // collection's type parameters are.
    internal unsafe interface ICallUnderMark
    {
        void Call(void* state);
    }

    internal static unsafe class CollectionMemory
    {
        // Runs target.Call(state), and gives back what it threw, or null, for
        // a collection that must put its state back before the throw goes on.
        // A throw jumps straight to lib's Catch.Run, skipping finally blocks
        // (Runtime/Catch.cs), so this runs it under a mark of its own, as
        // Lazy does. In a program that never called Catch.Run a throw ends
        // it, and the call is a plain one.
        internal static Exception? CallUnderMark(ICallUnderMark target, void* state)
        {
            if (System.Runtime.CatchFrames.s_throw == null)
            {
                target.Call(state);
                return null;
            }
            MarkedCall call;
            call.Target = target;
            call.State = state;
            return Run(&RunMarked, System.Runtime.CompilerServices.Unsafe.AsPointer(ref call));
        }

        // Nothing outside the constructor can reach the collection yet.
        // A mark lets it free just the storage it owns at the time of a
        // throw, even after many resizes. No bookkeeping in Add or Resize.
        internal static bool NeedsMark(CollectionHome home) =>
            home.IsHeap && System.Runtime.CatchFrames.s_throw != null;

        // The instance method group makes a private delegate on the heap.
        // Release it on both paths. The entry point passed to Run must be
        // non-generic (a shared generic method needs its context as well).
        internal static Exception? Fill(Action<object> populate, object source)
        {
            var call = new Construction { Populate = populate, Source = source };
            Exception? error = Run(&Populate, System.Runtime.CompilerServices.Unsafe.AsPointer(ref call));
            System.Runtime.ObjectAllocator.FreeFromHeap(populate);
            return error;
        }

        private struct Construction
        {
            internal Action<object> Populate;
            internal object Source;
        }

        private static void Populate(void* state)
        {
            ref var call = ref System.Runtime.CompilerServices.Unsafe.AsRef<Construction>(state);
            call.Populate(call.Source);
        }

        private static Exception? Run(delegate*<void*, void> body, void* argument)
        {
            System.Runtime.CatchFrame mark;
            System.Runtime.CatchFrames.BeginInner(&mark, CollectionHome.Here());
            System.Runtime.CatchFrames.RunInner(&mark, body, argument);
            return mark.Exception;
        }

        private struct MarkedCall
        {
            public ICallUnderMark Target;
            public void* State;
        }

        private static void RunMarked(void* argument)
        {
            ref MarkedCall call = ref System.Runtime.CompilerServices.Unsafe.AsRef<MarkedCall>(argument);
            call.Target.Call(call.State);
        }

        // A new array of length items, from home.
        internal static T[] NewArray<T>(int length, CollectionHome home)
        {
            using (home.Enter())
                return new T[length];
        }

        // Gives back an array the collection no longer uses, if it came from the heap.
        internal static void Free(object? array, CollectionHome home)
        {
            if (home.IsHeap)
                System.Runtime.ObjectAllocator.FreeFromHeap(array);
        }

    }
}
