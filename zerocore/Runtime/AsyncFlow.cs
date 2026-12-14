#nullable enable annotations
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace System.Threading
{
    /// <summary>A value inherited by child async operations. Assigning a new
    /// value affects only the current flow. Objects themselves are shared.</summary>
    public sealed class AsyncLocal<T>
    {
        public T? Value
        {
            get => Runtime.AsyncFlow.Get<T>(Key);
            set => Runtime.AsyncFlow.Set(Key, value);
        }

        // Objects never move in zero mode. Arena checks visit keys too.
        private nint Key
        {
            get
            {
                var key = this;
                return Unsafe.As<AsyncLocal<T>, nint>(ref key);
            }
        }
    }
}

namespace System.Runtime
{
    // A map belongs to one scheduler thread. Switching stacks transfers
    // ownership. Starting a method or saving a wait takes another share.
    // Only a write to a shared map copies it. Native storage keeps these
    // records independent of the current object allocator.
    internal static unsafe class AsyncFlow
    {
        internal const nint Culture = -1, UICulture = -2;

        private struct Map
        {
            // Many siblings may finish in the same order they started.
            // Unlink in constant time even when the oldest finishes first.
            internal Map* Previous;
            internal Map* Next;
            internal Slot* Head;
            internal int Owners;
        }

        private struct Slot
        {
            internal Slot* Next;
            internal nint Key;
            internal nuint Size;
            internal bool References;
            // Followed by Size bytes of T, unboxed.
        }

        private static nuint s_key;
        private static int s_ready;
        private static Map* s_maps;
#if !WASM
        private static int s_lock;
#endif

        // Only the arena debugger looks across threads. Protect the list
        // and published values, never holding the lock over user code.
        private static void Lock()
        {
#if !WASM
            while (Interlocked.CompareExchange(ref s_lock, 1, 0) != 0) { }
#endif
        }

        private static void Unlock()
        {
#if !WASM
            Volatile.Write(ref s_lock, 0);
#endif
        }

        private static Map* Current => Volatile.Read(ref s_ready) == 2
            ? (Map*)Platform.pthread_getspecific(s_key) : null;

        private static void Initialize()
        {
            if (Interlocked.CompareExchange(ref s_ready, 1, 0) == 0)
            {
                nuint key = 0;
#if WASM
                void* destructor = null;
#else
                void* destructor = (void*)(delegate* unmanaged<void*, void>)&AtThreadExit;
#endif
                if (Platform.pthread_key_create(&key, destructor) != 0)
                    Environment.FailFast("AsyncLocal: no thread key");
                s_key = key;
                ObjectAllocator.s_flowReferInto = &ReferInto;
                s_capture = &Share;
                s_swap = &Exchange;
                s_release = &Drop;
                Volatile.Write(ref s_ready, 2);
            }
            while (Volatile.Read(ref s_ready) != 2) { }
        }

#if !WASM
        [UnmanagedCallersOnly]
        private static void AtThreadExit(void* value) => Release((nint)value);
#endif

        // Keep map management out of programs that only switch fibers.
        // Read the hooks again on return: a step may set the first value.
        private static delegate*<nint> s_capture;
        private static delegate*<nint, nint> s_swap;
        private static delegate*<nint, void> s_release;

        internal static nint Capture() => s_capture == null ? 0 : s_capture();
        internal static nint Swap(nint next) => s_swap == null ? 0 : s_swap(next);
        internal static void Release(nint saved)
        {
            if (saved != 0)
                s_release(saved);
        }

        private static nint Share()
        {
            Map* map = Current;
            if (map != null)
            {
                int owners = AsyncFlowRules.Capture(map->Owners);
                if (owners == 0)
                    Environment.FailFast("AsyncLocal: too many captures");
                map->Owners = owners;
            }
            return (nint)map;
        }

        // Both the argument and result are owned shares, even if equal.
        private static nint Exchange(nint next)
        {
            nint previous = (nint)Current;
            if (next != previous && Platform.pthread_setspecific(s_key, (void*)next) != 0)
                Environment.FailFast("AsyncLocal: cannot install context");
            return previous;
        }

        internal static void Restore(nint previous) => Release(Swap(previous));

        private static void Drop(nint saved)
        {
            Map* map = (Map*)saved;
            if (map == null || --map->Owners != 0)
                return;
            Lock();
            if (map->Previous == null)
                s_maps = map->Next;
            else
                map->Previous->Next = map->Next;
            if (map->Next != null)
                map->Next->Previous = map->Previous;
            Unlock();
            while (map->Head != null)
            {
                Slot* slot = map->Head;
                map->Head = slot->Next;
                Platform.free(slot);
            }
            Platform.free(map);
        }

        private static Slot* NewSlot(nint key, nuint size, bool references)
        {
            nuint bytes = AsyncFlowRules.SlotBytes((nuint)sizeof(Slot), size);
            Slot* slot = bytes == 0 ? null : (Slot*)Platform.calloc(1, bytes);
            if (slot == null)
                Environment.FailFast("AsyncLocal: out of memory");
            slot->Key = key;
            slot->Size = size;
            slot->References = references;
            return slot;
        }

        private static Map* Writable(Map* old)
        {
            if (old != null && !AsyncFlowRules.MustCopy(old->Owners))
                return old;
            Map* map = (Map*)Platform.calloc(1, (nuint)sizeof(Map));
            if (map == null)
                Environment.FailFast("AsyncLocal: out of memory");
            map->Owners = 1;
            if (old != null)
            {
                for (Slot* p = old->Head; p != null; p = p->Next)
                {
                    Slot* copy = NewSlot(p->Key, p->Size, p->References);
                    Platform.memmove(copy + 1, p + 1, p->Size);
                    copy->Next = map->Head;
                    map->Head = copy;
                }
                old->Owners--;
            }
            Lock();
            if (s_maps != null)
                s_maps->Previous = map;
            map->Next = s_maps;
            s_maps = map;
            Unlock();
            Exchange((nint)map);
            return map;
        }

        internal static T? Get<T>(nint key)
        {
            Map* map = Current;
            if (map != null)
                for (Slot* p = map->Head; p != null; p = p->Next)
                    if (p->Key == key)
                        return Unsafe.ReadUnaligned<T>(ref *(byte*)(p + 1));
            return default;
        }

        internal static void Set<T>(nint key, T value)
        {
            bool references = RuntimeHelpers.IsReferenceOrContainsReferences<T>();
            bool clear = references && Unsafe.SizeOf<T>() == sizeof(nint) && Unsafe.As<T, nint>(ref value) == 0;
            Map* old = Current;
            if (old == null && clear)
                return;
            if (Volatile.Read(ref s_ready) != 2)
                Initialize();
            Map* map = Writable(old);
            Slot** link = &map->Head;
            while (*link != null && (*link)->Key != key)
                link = &(*link)->Next;
            Slot* slot = *link;
            if (clear)
            {
                if (slot != null)
                {
                    Lock();
                    *link = slot->Next;
                    Unlock();
                    Platform.free(slot);
                    if (map->Head == null)
                        Restore(0);
                }
                return;
            }
            if (slot == null)
                slot = NewSlot(key, (nuint)Unsafe.SizeOf<T>(), references);
            Lock();
            Unsafe.WriteUnaligned(ref *(byte*)(slot + 1), value);
            *link = slot;
            Unlock();
        }

        private static string? ReferInto(nuint start, nuint end)
        {
            Lock();
            string? result = null;
            for (Map* map = s_maps; map != null && result == null; map = map->Next)
                for (Slot* p = map->Head; p != null && result == null; p = p->Next)
                {
                    if ((nuint)p->Key >= start && (nuint)p->Key < end)
                        result = "an AsyncLocal key";
                    if (!p->References)
                        continue;
                    // Conservatively scan pointer-sized words in structs
                    // with references as well as plain object values.
                    for (nuint i = 0; i + (nuint)sizeof(nuint) <= p->Size; i += (nuint)sizeof(nuint))
                    {
                        nuint address = Unsafe.ReadUnaligned<nuint>(ref ((byte*)(p + 1))[i]);
                        if (address >= start && address < end)
                            result = p->Key == Culture ? "CultureInfo.CurrentCulture"
                                : p->Key == UICulture ? "CultureInfo.CurrentUICulture" : "AsyncLocal.Value";
                    }
                }
            Unlock();
            return result;
        }
    }
}
