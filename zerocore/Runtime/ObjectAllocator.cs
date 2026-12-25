#nullable enable annotations
using System.Runtime.CompilerServices;
using System.Threading;

namespace System.Runtime
{
    // Where objects come from. By default every object (new, boxing, closures,
    // delegates, arrays, string concatenation) is calloc'd and never freed.
    // Set lets a library send them somewhere else for a while, typically an
    // arena that is later reset all at once (lib/Arena.cs: AllocateObjectsHere).
    //
    // The function gets the context it was set with and a size, and returns
    // that many zeroed bytes, aligned to 8 bytes, or null (out of memory: an
    // OutOfMemoryException into a waiting Catch.Run, or with none, the end of
    // the program with "Out of memory").
    //
    // The setting belongs to the thread that makes it: each thread allocates
    // with its own, and threads that never set one use calloc. It lives in a
    // pthread key, read only while some thread has a setting, so a program
    // that never sets one pays a single check per allocation.
    public static unsafe class ObjectAllocator
    {
#if ZERO_SDK
        // An allocator scope can end inside a try before a later throw.
        // Update all snapshots taken during that scope on this stack.
        // The opening order distinguishes repeated uses of the same arena
        // and heap overrides. Do not keep pointers to disposed scopes.
        internal struct Snapshot
        {
            private static ulong s_sequence;
            private ulong _openedThrough;
            private delegate*<void*, nuint, void*> _allocate;
            private void* _context;
            private bool _guarded;

            internal static ulong Open() => Interlocked.Increment(ref s_sequence);
            internal static ulong Current => Interlocked.Read(in s_sequence);

            internal void Capture()
            {
                Get(out _allocate, out _context);
                _guarded = HeapGuard.Enabled && HeapGuard.Active;
                _openedThrough = Current;
            }

            internal void Restore()
            {
                Get(out var current, out var context);
                if (current != _allocate || context != _context)
                    Set(_allocate, _context);
                if (HeapGuard.Enabled) HeapGuard.Active = _guarded;
            }

            internal static void Close(ulong opened, delegate*<void*, nuint, void*> allocate,
                void* context, delegate*<void*, nuint, void*> parent, void* parentContext)
            {
                if (CatchFrames.s_throw == null || CatchFrames.InInterrupt) return;
                for (var mark = CatchFrames.Innermost; mark != null; mark = mark->Outer)
                {
                    if (mark->Kind == CatchKind.Cleanup) continue;
                    ref Snapshot saved = ref mark->Allocator;
                    if (opened > saved._openedThrough) break;
                    if (saved._allocate == allocate && saved._context == context)
                    {
                        saved._allocate = parent;
                        saved._context = parentContext;
                    }
                }
            }

            internal static void CloseGuard(ulong opened, bool previous)
            {
                if (CatchFrames.s_throw == null || CatchFrames.InInterrupt) return;
                for (var mark = CatchFrames.Innermost; mark != null; mark = mark->Outer)
                {
                    if (mark->Kind == CatchKind.Cleanup) continue;
                    if (opened > mark->Allocator._openedThrough) break;
                    mark->Allocator._guarded = previous;
                }
            }
        }
#endif

        // One record per thread that ever needs one: its allocator setting,
        // and, for static constructors (ClassConstructorRunner), the
        // constructor it's waiting for. Its address identifies the thread.
        private struct Setting
        {
            public delegate*<void*, nuint, void*> Allocate;
            public void* Context;
            public nint WaitingFor;
#if ZERO_SDK && !WASM
            public CatchFrame* Innermost;
#endif
            public void* Claims;     // lib/Arena.cs's, under DebugChecks: the claims this thread holds
            public bool NextOnHeap;  // MakeNextOnHeap waits for its object
        }

        private static nuint s_key;      // pthread_key_t, once s_keyState is Ready
        private static int s_keyState;   // NoKey, Creating or Ready
        private const int NoKey = 0, Creating = 1, Ready = 2;
        internal static int s_threadsWithSetting;
        internal static delegate*<nuint, nuint, string?> s_flowReferInto;

        // This thread's setting, or null if it has never set one.
        internal static void* CurrentSetting()
        {
            if (System.Threading.Volatile.Read(ref s_keyState) != Ready)
                return null;
            return Platform.pthread_getspecific(s_key);
        }

        internal static void* Allocate(void* setting, nuint size)
        {
            Setting* current = (Setting*)setting;
            return current->Allocate(current->Context, size);
        }

        internal static bool HasAllocate(void* setting)
            => setting != null && ((Setting*)setting)->Allocate != null;

        /// <summary>
        /// <paramref name="size"/> zeroed bytes from calloc, as an object made
        /// with no allocator set gets (GC.GetTotalAllocatedBytes counts them),
        /// whatever allocator is set: for an allocator that sends what it can't
        /// hold where objects would have gone without it. Null if out of memory.
        /// </summary>
        public static void* AllocateFromHeap(nuint size)
        {
            HeapGuard.Check();
            System.Threading.Interlocked.Add(ref RuntimeExports.s_allocatedBytes, (long)size);
            if (AllocationReport.Enabled)
                return AllocationReport.Allocate(size);
            return Platform.calloc(1, size);
        }

        // ILC lays out a type's statics together. Keep even the switch off
        // ObjectAllocator so programs that never begin a guard can drop it.
        internal static class HeapGuard
        {
#if WASM
            // Only one allocating thread. Keep the same property signatures
            // as the desktop core library that lib/ is compiled against.
            internal static bool Enabled { get; private set; }
            internal static bool Active { get; set; }
#else
            // A [ThreadStatic] would itself allocate on first access. Avoid
            // a static constructor too: running one can set up fiber state.
            // ILC can drop a switch that nobody writes. Passing it by
            // reference to Interlocked would keep it in every program.
            private static volatile bool s_enabled;
            private static int s_initializerClaimed;
            private static nuint s_guardKey;

            internal static bool Enabled
            {
                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                get => s_enabled;
            }

            private static void Initialize()
            {
                if (Interlocked.CompareExchange(ref s_initializerClaimed, 1, 0) == 0)
                {
                    nuint key = 0;
                    if (Platform.pthread_key_create(&key, (delegate* unmanaged<void*, void>)&Discard) != 0)
                        Environment.FailFast("Arena.GuardHeapAllocations: no thread-local key");
                    s_guardKey = key;
                    s_enabled = true;
                }
                while (!Enabled) { }
            }

            // ThreadKeys.Delete frees values without a destructor. This
            // key holds only a marker, with no memory to release.
            [System.Runtime.InteropServices.UnmanagedCallersOnly]
            private static void Discard(void* marker) { }

            internal static bool Active
            {
                get => Platform.pthread_getspecific(s_guardKey) != null;
                set
                {
                    if (Platform.pthread_setspecific(s_guardKey, value ? (void*)1 : null) != 0)
                        Environment.FailFast("Arena.GuardHeapAllocations: cannot set the thread-local guard");
                }
            }
#endif

            internal static bool Begin()
            {
#if WASM
                Enabled = true;
#else
                if (!Enabled)
                    Initialize();
#endif
                bool previous = Active;
                Active = true;
                return previous;
            }

            // Inline at each heap entry point so a program that never
            // enables the guard links neither the test nor its message.
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            internal static void Check()
            {
                if (Enabled && Active)
                    Environment.FailFast("Arena.GuardHeapAllocations: an object would be allocated on the heap");
            }
        }

        // Gives back an object that came from calloc (made with no allocator
        // set). Nothing may use it afterwards: the collections free the arrays
        // they outgrow with it (System/Collections/Generic/CollectionMemory.cs).
        internal static void FreeFromHeap(object? obj)
        {
            if (obj != null)
                FreeHeapMemory((void*)System.Runtime.CompilerServices.Unsafe.As<object, nint>(ref obj));
        }

        // Gives back memory from AllocateFromHeap or RuntimeExports'
        // AllocateCalloc: with the allocation report on, it starts past the
        // report's header, so it can't go to free as it is.
        internal static void FreeHeapMemory(void* memory)
        {
            if (AllocationReport.Enabled)
                AllocationReport.Free(memory);
            else
                Platform.free(memory);
        }

        // A thread can end with an allocator still installed. Drop both
        // its fast-path count and the record owned by this key.
        [System.Runtime.InteropServices.UnmanagedCallersOnly]
        private static void FreeSetting(void* value)
        {
            if (((Setting*)value)->Allocate != null)
                System.Threading.Interlocked.Decrement(ref s_threadsWithSetting);
            // A fiber hands the thread its own list back before exit.
            // The current list came from calloc in Arena.Held.
            if (((Setting*)value)->Claims != null)
                Platform.free(((Setting*)value)->Claims);
            Platform.free(value);
        }

        private static void CreateKey()
        {
            if (System.Threading.Interlocked.CompareExchange(ref s_keyState, Creating, NoKey) == NoKey)
            {
                nuint key = 0;
                void* destructor = null;
#if !WASM
                destructor = (delegate* unmanaged<void*, void>)&FreeSetting;
#endif
                if (Platform.pthread_key_create(&key, destructor) != 0)
                    Environment.FailFast("ObjectAllocator: no thread-local key");
                s_key = key;
                System.Threading.Volatile.Write(ref s_keyState, Ready);
            }
            while (System.Threading.Volatile.Read(ref s_keyState) != Ready)
            {
                // another thread is creating it
            }
        }

        // This thread's record, made on first use. Making one doesn't set an
        // allocator: Allocate stays null.
        [System.Runtime.CompilerServices.AllocatesOnce] // one per thread, kept behind s_key
        internal static void* CurrentThreadRecord()
        {
            CreateKey();
            Setting* record = (Setting*)Platform.pthread_getspecific(s_key);
            if (record == null)
            {
                record = (Setting*)Platform.calloc(1, (nuint)sizeof(Setting));
                if (record == null || Platform.pthread_setspecific(s_key, record) != 0)
                    Environment.FailFast("ObjectAllocator: out of memory");
            }
            return record;
        }

#if ZERO_SDK && !WASM
        // A using inside an arena worker can be its first recovery point.
        // A [ThreadStatic] would allocate a managed object on that worker.
        internal static CatchFrame* Innermost
        {
            get
            {
                Setting* record = (Setting*)CurrentSetting();
                return record == null ? null : record->Innermost;
            }
            set
            {
                Setting* record = (Setting*)CurrentSetting();
                if (record == null)
                {
                    if (value == null) return;
                    record = (Setting*)CurrentThreadRecord();
                }
                record->Innermost = value;
            }
        }
#endif

        internal static nint* ThreadWaitSlot() => &((Setting*)CurrentThreadRecord())->WaitingFor;

        // Where lib/Arena.cs keeps the list of claims the thread whose record
        // this is holds (see Arena.Held).
        internal static void** ClaimsOf(void* record) => &((Setting*)record)->Claims;

        /// <summary>Sends this thread's allocations to <paramref name="allocate"/> (null: back to calloc). Get gives the previous setting.</summary>
        public static void Set(delegate*<void*, nuint, void*> allocate, void* context)
        {
            Setting* setting = (Setting*)CurrentThreadRecord();
            bool had = setting->Allocate != null;
            setting->Allocate = allocate;
            setting->Context = context;
            if (!had && allocate != null)
                System.Threading.Interlocked.Increment(ref s_threadsWithSetting);
            else if (had && allocate == null)
                System.Threading.Interlocked.Decrement(ref s_threadsWithSetting);
        }

        // The next object this thread makes goes to the heap, whatever
        // allocator is set, and the one after it to that allocator again.
        // See CompilerCache. A static constructor that runs in between, or
        // that a fiber waits for, doesn't use this up: RunStaticConstructor
        // and FiberExecution.Wait put it aside.
        internal static void MakeNextOnHeap()
        {
            void* setting = CurrentSetting();
            if (!HasAllocate(setting))
                return;
            ((Setting*)setting)->NextOnHeap = true;
            CompilerCache.s_asked = true;
        }

        // Whether MakeNextOnHeap was meant for the object that is being made
        // now, for a thread with an allocator.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool TakeNextOnHeap(void* setting)
        {
            if (!CompilerCache.Asked || !((Setting*)setting)->NextOnHeap)
                return false;
            ((Setting*)setting)->NextOnHeap = false;
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool TakeNextOnHeap()
        {
            if (!CompilerCache.Asked)
                return false;
            void* setting = CurrentSetting();
            return setting != null && TakeNextOnHeap(setting);
        }

        // After TakeNextOnHeap gave true. Doesn't set s_asked, which is set
        // already: a write here would keep the marks in programs that open
        // scopes but never call MakeNextOnHeap.
        internal static void PutBackNextOnHeap()
        {
            void* setting = CurrentSetting();
            if (HasAllocate(setting))
                ((Setting*)setting)->NextOnHeap = true;
        }

        /// <summary>
        /// Makes objects that last for the whole program, even inside an object
        /// scope: until the returned scope is disposed, this thread's
        /// <c>new</c> allocates with calloc instead of in the scope's arena,
        /// as a static constructor's does.
        /// </summary>
        /// <remarks>
        /// Use it for a cache a static field fills the first time it's used.
        /// Whoever uses it first decides where the cache goes: inside an
        /// object scope (Arena.AllocateObjectsHere, OpenObjectScope) it would
        /// go in the scope's arena, which frees it, and the static field would
        /// point at freed memory.
        /// <code>
        /// if (s_cache == null)
        ///     using (ObjectAllocator.Lasting())
        ///         s_cache = new Thing();
        /// </code>
        /// Outside every object scope it changes nothing. It covers this
        /// thread only. With Arena.DebugChecks on, an arena's Reset, Restore
        /// and Destroy stop the program if a static field points into what
        /// they free; scripts/static-stores finds statics filled outside a
        /// static constructor without it.
        /// </remarks>
        public static LastingScope Lasting()
        {
            LastingScope scope = default;
            Setting* setting = (Setting*)CurrentSetting();
            if (setting != null && setting->Allocate != null)
            {
                scope.Allocate = setting->Allocate;
                scope.Context = setting->Context;
#if ZERO_SDK
                scope.Opened = Snapshot.Open();
#endif
                Set(null, null);
            }
            return scope;
        }

        /// <summary>What <see cref="Lasting"/> returns: disposing it puts back the allocator that was in effect.</summary>
        public ref struct LastingScope : System.IDisposable
        {
            internal delegate*<void*, nuint, void*> Allocate;
            internal void* Context;
#if ZERO_SDK
            internal ulong Opened;
#endif

            /// <summary>Puts back the allocator that was in effect (an object scope's, if any).</summary>
            public void Dispose()
            {
                if (Allocate != null)
                {
#if ZERO_SDK
                    Snapshot.Close(Opened, null, null, Allocate, Context);
#endif
                    Set(Allocate, Context);
                }
            }
        }

        // Runs a static constructor with this thread's allocations going to
        // calloc. What a static constructor creates is kept in static fields,
        // for the rest of the program, so it mustn't land in an arena an
        // AllocateObjectsHere scope will free: F# caches every lambda that
        // captures nothing, and each union case without fields, this way.
        //
        // And with no Catch.Run to come back to (Runtime/Catch.cs): a throw
        // out of a static constructor ends the program, wherever it runs. A
        // jump out of one would leave its type half made for good, and other
        // threads waiting for it for ever.
        //
        // keepSetting: leave the allocator setting alone (the RP2350's core 1,
        // whose setting is core 0's: Startup.cs).
        internal static void RunStaticConstructor(nint constructor, bool keepSetting = false)
        {
            delegate*<void*, void*> swapMarks = CatchFrames.s_swap;
            void* marks = swapMarks != null ? swapMarks(null) : null;
            Setting* setting = keepSetting ? null : (Setting*)CurrentSetting();
            if (setting == null || setting->Allocate == null)
            {
                ((delegate*<void>)constructor)();
            }
            else
            {
                delegate*<void*, nuint, void*> allocate = setting->Allocate;
                void* context = setting->Context;
                // Not for an object of the constructor's, nor of a fiber that
                // runs while the constructor pauses.
                bool next = TakeNextOnHeap(setting);
                Set(null, null);
                ((delegate*<void>)constructor)();
                Set(allocate, context);
                if (next)
                    setting->NextOnHeap = true;
            }
            if (swapMarks != null)
                swapMarks(marks);
        }

        /// <summary>
        /// Whether any static field holds a reference into [start, end): for
        /// checking that nothing static was left pointing at objects about to
        /// be freed. Slow (it reads every static); for debug checks.
        /// </summary>
        public static bool StaticsReferInto(void* start, void* end)
            => Internal.Runtime.CompilerHelpers.StartupCodeHelpers.StaticsReferInto((byte*)start, (byte*)end);

        /// <summary>The async-local key or value holding a reference into [start, end), or null.</summary>
        public static string? FlowReferInto(void* start, void* end)
        {
            var check = s_flowReferInto;
            return check == null ? null : check((nuint)start, (nuint)end);
        }

        /// <summary>This thread's current setting, so it can be put back.</summary>
        public static void Get(out delegate*<void*, nuint, void*> allocate, out void* context)
        {
            Setting* setting = (Setting*)CurrentSetting();
            allocate = setting == null ? null : setting->Allocate;
            context = setting == null ? null : setting->Context;
        }
    }
}
