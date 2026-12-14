#nullable enable annotations
using System.Runtime.CompilerServices;
using System.Threading;

namespace System.Runtime
{
    // What a program made and never gave back, reported when Main returns:
    // arenas never destroyed, object scopes never disposed (lib/Arena.cs) and
    // NativeMemory blocks never freed. A list of what is alive, with where
    // each was made (the return addresses of the calls it was made in).
    //
    // Only places that made more than one of a kind still alive are reported:
    // a program's one arena, or a buffer it keeps until it ends, is alive when
    // Main returns on purpose, and the C library hands all of it back then.
    // What a loop or a function called again and again makes and drops piles
    // up: that is the leak. One lost arena from a function called once goes
    // unreported.
    //
    // The switch: off, nothing here is linked (the callers' tests are a
    // constant false). The SDK turns it on in Debug builds (ZeroLeakReport),
    // build.sh with ZERO_LEAK_REPORT=1 or for the Leaks sample. Targets
    // without a stack walk (-d WASM: WebAssembly, the C64, DOS, the
    // microcontrollers) don't have it. Bookkeeping comes from the C library,
    // not from arenas or objects, and never makes an allocation fail: if the
    // list can't grow, tracking stops and the report says so.
    //
    // The growth watch, for listed arenas while the program runs: an arena
    // that keeps going back to a higher level after Restore (an object
    // scope's end, OpenScope's) has something allocated outside the scope on
    // each pass of a loop, which is a leak that never ends in a server or a
    // game whose Main never returns. Restores are counted in rounds of
    // Round; when the lowest level of each of Rising rounds in a row was
    // higher than the round before's, a line on stderr says so, with where
    // the Restore was called, then again each time the count of rounds
    // doubles. The lowest level of a round, not each Restore's: with nested
    // scopes in a loop, Restores go back to an inner level, then the outer
    // one, so the level falls on every pass even when it leaks. Reset goes
    // back to 0. An arena that is Reset, or goes back to the same level,
    // never warns, however big it is.
    internal static unsafe class LeakReport
    {
#if WASM
        internal static bool Enabled => false;
#else
        [System.Diagnostics.CodeAnalysis.FeatureSwitchDefinition("Zero.LeakReport")]
        internal static bool Enabled => false;
#endif

        internal const int Arena = 0, Scope = 1, Native = 2;

        // Return addresses kept per entry, innermost first: the walk's import
        // stub when unoptimized, Add's own, the library's way in (3 at most),
        // then the program's, for the report: the place and two callers. No
        // more, as on x64 and Windows each frame costs a lookup in the
        // unwind tables (Platform.ZeroFrameWalk).
        private const int Depth = 8;

        // An arena's name is copied when it is listed: the string may be
        // freed before Main returns (one made in a scope).
        private const int NameCapacity = 40;

        // The growth watch: Restores per round, and the rounds in a row
        // whose lowest level rose before the first warning (1024 Restores).
        private const int Round = 64;
        private const int Rising = 16;

        private struct Entry
        {
            public nint Key;      // 0: free
            public nuint Size;    // bytes, for NativeMemory
            public fixed byte Name[NameCapacity]; // an arena's name, ASCII ('?' for the rest)
            public int NameLength;  // -1: none
            public int Kind;
            public int FrameCount;
            public int KeyFrames; // the frames that say where it was made
            public fixed long Frames[Depth];
        }

        // Stored after the arena's State when reporting is enabled. Only the
        // arena's owner updates it, even when another thread grows the table.
        internal struct Growth
        {
            // The growth watch (arenas): this round's Restores and lowest
            // level, the last round's lowest, the rounds in a row whose lowest
            // rose and the level before the first of them, and the count of
            // such rounds that warns next (0: Rising).
            public int Restores;
            public int RisingRounds;
            public nuint Low;
            public nuint LastLow;
            public nuint RiseStart;
            public int NextWarning;
        }

        private static Entry* s_entries;
        private static int s_capacity;  // a power of two, or 0
        private static int s_count;
        private static int s_lock;
        private static bool s_incomplete;
        private static int s_installed;
        private static delegate*<void> s_nextAtMainReturn;

        private static void Enter()
        {
            while (Interlocked.CompareExchange(ref s_lock, 1, 0) != 0) { }
        }

        private static void Leave() => Volatile.Write(ref s_lock, 0);

        private static int Slot(nint key, int capacity)
        {
            ulong h = (ulong)key * 0x9E3779B97F4A7C15UL;
            return (int)(h >> 40) & (capacity - 1);
        }

        // key made here: an arena's state, a scope's record, a block.
        // libraryFrames: the calls from the program's code to here, not
        // counting Add (Arena.Create's 1: Create itself). The callers keep
        // them out of line ([MethodImpl(NoInlining)]), so the count is the
        // same in every build, -O0 too. Entries are the same place when
        // those frames and the program's frame that called the library
        // match; the frames further out don't count, so a helper called
        // from several places is one place. (A loop the compiler unrolled
        // in that frame, calling the library itself, is several.)
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool Add(void* key, int kind, nuint size, string? name, int libraryFrames)
        {
#if !WASM
            if (key == null)
                return false;
            if (s_installed == 0 && Interlocked.CompareExchange(ref s_installed, 1, 0) == 0)
                s_nextAtMainReturn = Environment.AddAtMainReturn(&AtMainReturn);
            void** frames = stackalloc void*[Depth];
            int count = Platform.ZeroFrameWalk(frames, Depth);
            // No stack walk (UEFI's finds none; glibc's when its unwinder
            // won't load): no place to tell entries apart by, so none listed.
            if (count <= 0)
                return false;
            if (count > Depth)
                count = Depth;
            // Add's own frame first: unoptimized (-O0), the walk's import
            // stub is a frame of its own before it. Add's is the one a few
            // bytes past Add's start.
            nint start = (nint)(delegate*<void*, int, nuint, string, int, bool>)&Add;
            int skip = 0;
            for (int i = 0; i < count && i < 3; i++)
                if ((nuint)((nint)frames[i] - start) < 0x1000)
                {
                    skip = i;
                    break;
                }
            frames += skip;
            count -= skip;
            Entry entry = default;
            entry.Key = (nint)key;
            entry.Size = size;
            entry.NameLength = -1;
            if (name != null)
            {
                int length = name.Length < NameCapacity ? name.Length : NameCapacity;
                for (int i = 0; i < length; i++)
                {
                    char c = name[i];
                    entry.Name[i] = c >= 0x20 && c < 0x7F ? (byte)c : (byte)'?';
                }
                entry.NameLength = length;
            }
            entry.Kind = kind;
            entry.FrameCount = count;
            entry.KeyFrames = 1 + libraryFrames + 1;
            if (entry.KeyFrames > entry.FrameCount)
                entry.KeyFrames = entry.FrameCount;
            for (int i = 0; i < entry.FrameCount; i++)
                entry.Frames[i] = (long)frames[i];
            Enter();
            bool listed = Insert(&entry);
            Leave();
            return listed;
#else
            return false;
#endif
        }

        // key is given back: no longer reported. One never added is ignored.
        internal static void Remove(void* key)
        {
            if (key == null)
                return;
            Enter();
            Take((nint)key, null);
            Leave();
        }

        // A block realloc moved: same place of making, new address and size.
        internal static void Move(void* from, void* to, nuint size)
        {
            Entry entry;
            Enter();
            if (Take((nint)from, &entry))
            {
                entry.Key = (nint)to;
                entry.Size = size;
                Insert(&entry);
            }
            Leave();
        }

        // An arena went back to level (bytes in use) by Restore, or to 0 by
        // Reset. Only listed arenas: Arena keeps the call out of the others'
        // Restores. Out of line, for the frames of the warning's trace.
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Restored(void* key, Growth* watch, nuint level)
        {
#if !WASM
            if (watch->Restores == 0 || level < watch->Low)
                watch->Low = level;
            if (++watch->Restores != Round)
                return;

            watch->Restores = 0;
            // The first round sets the baseline, even when it starts above zero.
            if (watch->NextWarning == 0)
                watch->NextWarning = Rising;
            else if (watch->Low > watch->LastLow)
            {
                if (watch->RisingRounds == 0)
                    watch->RiseStart = watch->LastLow;
                if (watch->RisingRounds < int.MaxValue)
                    watch->RisingRounds++;
            }
            else
                watch->RisingRounds = 0;
            watch->LastLow = watch->Low;
            if (watch->RisingRounds < watch->NextWarning)
                return;

            // Only a warning needs the shared name and serialized output.
            Enter();
            Entry* entry = Find((nint)key);
            if (entry != null && entry->Kind == Arena)
                WriteGrowth(entry, watch->RisingRounds, watch->RiseStart, watch->Low);
            Leave();
            watch->NextWarning = watch->NextWarning > int.MaxValue / 2 ? int.MaxValue : watch->NextWarning * 2;
#endif
        }

        private static Entry* Find(nint key)
        {
            if (s_capacity == 0)
                return null;
            int i = Slot(key, s_capacity);
            while (s_entries[i].Key != key)
            {
                if (s_entries[i].Key == 0)
                    return null;
                i = (i + 1) & (s_capacity - 1);
            }
            return s_entries + i;
        }

        private static bool Insert(Entry* entry)
        {
            if (s_incomplete)
                return false;
            if ((s_count + 1) * 2 > s_capacity && !Grow())
            {
                s_incomplete = true;
                return false;
            }
            int i = Slot(entry->Key, s_capacity);
            while (s_entries[i].Key != 0 && s_entries[i].Key != entry->Key)
                i = (i + 1) & (s_capacity - 1);
            if (s_entries[i].Key == 0)
                s_count++;
            s_entries[i] = *entry;
            return true;
        }

        private static bool Grow()
        {
            int capacity = s_capacity == 0 ? 64 : s_capacity * 2;
            Entry* entries = (Entry*)Platform.calloc((nuint)capacity, (nuint)sizeof(Entry));
            if (entries == null)
                return false;
            for (int j = 0; j < s_capacity; j++)
            {
                if (s_entries[j].Key == 0)
                    continue;
                int i = Slot(s_entries[j].Key, capacity);
                while (entries[i].Key != 0)
                    i = (i + 1) & (capacity - 1);
                entries[i] = s_entries[j];
            }
            if (s_entries != null)
                Platform.free(s_entries);
            s_entries = entries;
            s_capacity = capacity;
            return true;
        }

        // Takes key's entry out (into taken, if not null); false if none.
        // Linear probing: the entries after it that belong at or before
        // its slot move back into the gap.
        private static bool Take(nint key, Entry* taken)
        {
            if (s_capacity == 0)
                return false;
            int mask = s_capacity - 1;
            int i = Slot(key, s_capacity);
            while (s_entries[i].Key != key)
            {
                if (s_entries[i].Key == 0)
                    return false;
                i = (i + 1) & mask;
            }
            if (taken != null)
                *taken = s_entries[i];
            s_count--;
            int gap = i;
            for (int j = (i + 1) & mask; s_entries[j].Key != 0; j = (j + 1) & mask)
            {
                int home = Slot(s_entries[j].Key, s_capacity);
                // j's entry may fill the gap if its home isn't in (gap, j].
                bool between = gap <= j ? home > gap && home <= j : home > gap || home <= j;
                if (!between)
                {
                    s_entries[gap] = s_entries[j];
                    gap = j;
                }
            }
            s_entries[gap].Key = 0;
            return true;
        }

        private static void AtMainReturn()
        {
            Write();
            // SAFETY: the check this one replaced, a static method.
            if (s_nextAtMainReturn != null)
                s_nextAtMainReturn();
        }

        // A group: entries of one kind made at the same place.
        private struct Group
        {
            public int First;   // an entry's index
            public int Count;
            public nuint Bytes;
        }

        private static bool SamePlace(Entry* a, Entry* b)
        {
            if (a->Kind != b->Kind || a->KeyFrames != b->KeyFrames)
                return false;
            for (int i = 0; i < a->KeyFrames; i++)
                if (a->Frames[i] != b->Frames[i])
                    return false;
            return true;
        }

        private static void Write()
        {
#if !WASM
            Enter();
            Group* groups = s_count == 0 ? null : (Group*)Platform.calloc((nuint)s_count, (nuint)sizeof(Group));
            int groupCount = 0;
            if (groups != null)
            {
                for (int i = 0; i < s_capacity; i++)
                {
                    Entry* entry = s_entries + i;
                    if (entry->Key == 0)
                        continue;
                    int g = 0;
                    while (g < groupCount && !SamePlace(s_entries + groups[g].First, entry))
                        g++;
                    if (g == groupCount)
                        groups[groupCount++].First = i;
                    groups[g].Count++;
                    groups[g].Bytes += entry->Size;
                }
                // The same order every run (the table's isn't: it follows
                // addresses): by kind, then most first.
                for (int i = 1; i < groupCount; i++)
                {
                    Group moving = groups[i];
                    int j = i - 1;
                    while (j >= 0 && Before(&moving, groups + j))
                    {
                        groups[j + 1] = groups[j];
                        j--;
                    }
                    groups[j + 1] = moving;
                }
                for (int g = 0; g < groupCount; g++)
                    if (groups[g].Count > 1)
                        WriteGroup(groups + g);
                Platform.free(groups);
            }
            if (s_incomplete || (s_count != 0 && groups == null))
                Text("leak report: out of memory for its list, so it may have missed some\n"u8);
            Leave();
#endif
        }

        private static bool Before(Group* a, Group* b)
        {
            int ka = s_entries[a->First].Kind, kb = s_entries[b->First].Kind;
            if (ka != kb)
                return ka < kb;
            if (a->Count != b->Count)
                return a->Count > b->Count;
            return a->Bytes > b->Bytes;
        }

        private static void WriteGroup(Group* group)
        {
#if !WASM
            Entry* entry = s_entries + group->First;
            Text("leak: "u8);
            Number((ulong)group->Count);
            if (entry->Kind == Arena)
            {
                Text(" arenas never destroyed"u8);
                if (entry->NameLength >= 0)
                {
                    Text(" (\""u8);
                    Platform.write(2, entry->Name, (nuint)entry->NameLength);
                    Text("\")"u8);
                }
                Text(", made at:\n"u8);
            }
            else if (entry->Kind == Scope)
                Text(" object scopes never disposed, opened at:\n"u8);
            else
            {
                Text(" NativeMemory blocks never freed ("u8);
                Number(group->Bytes);
                Text(" bytes), allocated at:\n"u8);
            }
            void** frames = stackalloc void*[Depth];
            for (int i = 0; i < entry->FrameCount; i++)
                frames[i] = (void*)entry->Frames[i];
            Environment.WriteFrames(frames, entry->FrameCount, true);
#endif
        }

        // growth: arena "frame" rose from 0 to 8192 bytes over 1024
        // Restores, restored at: (bytes in use it went back to: first, now)
        private static void WriteGrowth(Entry* entry, int rounds, nuint from, nuint level)
        {
#if !WASM
            Text("growth: arena"u8);
            if (entry->NameLength >= 0)
            {
                Text(" \""u8);
                Platform.write(2, entry->Name, (nuint)entry->NameLength);
                Text("\""u8);
            }
            Text(" rose from "u8);
            Number(from);
            Text(" to "u8);
            Number(level);
            Text(" bytes over "u8);
            Number((ulong)rounds * Round);
            Text(" Restores, restored at:\n"u8);
            // More frames than a listed place keeps: in a Debug build the
            // library's own (Restored, Restore, a scope's Dispose and the
            // import stub) take most of 8, before the program's.
            const int Frames = 16;
            void** frames = stackalloc void*[Frames];
            int count = Platform.ZeroFrameWalk(frames, Frames);
            Environment.WriteFrames(frames, count < 0 ? 0 : count, true);
#endif
        }

        private static void Number(ulong number)
        {
            byte* buffer = stackalloc byte[20];
            int at = 20;
            do
            {
                buffer[--at] = (byte)('0' + number % 10);
                number /= 10;
            }
            while (number != 0);
            Platform.write(2, buffer + at, (nuint)(20 - at));
        }

        private static void Text(ReadOnlySpan<byte> text)
        {
            fixed (byte* p = text)
                Platform.write(2, p, (nuint)text.Length);
        }
    }
}
