// Example: the mistakes lib/ ends the program for, and `throw`, which is a
// panic in zero mode: one per run.
// Build: ./build.sh Guards        Run: ./run.sh Guards <case>
//
// Zero mode has no exceptions, so a guard can only stop the program: a message
// on stderr and a non-zero exit code. Each case below makes one such mistake
// on purpose. test.sh runs them all and checks the message of each against
// tests/expected/Guards.fail, so a guard that stops working is noticed.
// The random-* cases run in RandomApi.cs and temporary-order runs in
// SmallTemporary.cs to keep Guards within the R4 flash budget.
//
// Debug.Assert and Debug.Fail only exist where DEBUG is defined (the SDK
// defines it in Debug builds); build.sh doesn't, so this file does. The same
// goes for Contract.Requires and CONTRACTS_FULL.
#define DEBUG
#define CONTRACTS_FULL

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace GuardsSample;

public static class Program
{
    public static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            // The Uno R4 has 256 KB of flash. Store the case list once
            // as UTF-8 and send it straight to the output buffer.
            Out.WriteUtf8("""
                Usage: Guards <case>, where the case is one of:
                  restore-order        an older mark restored before a newer one
                  restore-other-arena  a mark restored in another arena
                  restore-after-reset  a mark from before a Reset()
                  list-after-reset     a list used after its arena was reset (DebugChecks)
                  list-grew-in-scope   an older list that grew inside a scope, used after it (DebugChecks)
                  shadow-overflow      recursion past the shadow stack's end (microcontrollers only)
                  map-query-grew-in-scope a query over a map that grew inside a scope, made after it (DebugChecks)
                  list-grew-in-place   an older list that grew in place inside a scope, used after it (DebugChecks)
                  builder-grew-in-place  the same for a StrBuilder (DebugChecks)
                  array-index          an array index out of range
                  reverse-null         a null array
                  reverse-index        a negative start index
                  reverse-length       a negative length
                  reverse-range        a range past the end of the array
                  reverse-pointer      swapping pointer elements
                  span-index           a span index out of range
                  span-slice           a span slice that ends past the span
                  copy-too-short       a span copied into a shorter one
                  out-of-memory        an allocation the system can't satisfy (throwOnOutOfMemory)
                  arena-limit          an allocation past an arena's maxCapacity (throwOnOutOfMemory)
                  buffer-full          an allocation that doesn't fit in a FromBuffer arena (throwOnOutOfMemory)
                  copy-out-root-outside  Arena.CopyOut of a heap object that holds an arena's objects
                  copy-out-heap-list  Arena.CopyOut of a heap List whose items are an arena's objects
                  copy-out-same-arena  Arena.CopyOut while objects go into the same arena
                  lambda-in-scope      a lambda first run inside AllocateObjectsHere, cached in the arena, then Reset (DebugChecks)
                  lambda-in-open-scope the same inside OpenObjectScope, which frees it when the block ends (DebugChecks)
                  cache-in-scope       a static's cache first filled inside AllocateObjectsHere without Lasting(), then Reset (DebugChecks)
                  culture-in-scope     a CurrentCulture left pointing into a reset arena (DebugChecks)
                  ui-culture-in-scope  a CurrentUICulture left pointing into a closing object scope (DebugChecks)
                  async-local-in-scope an AsyncLocal value in a reset arena (DebugChecks)
                  scope-not-created    AllocateObjectsHere on an arena that was never created
                  destroy-in-scope     an arena destroyed inside its own object scope
                  copyout-after-close  CopyOut on an object scope's variable after `using` closed it
                  throw                a throw, inside a try with a matching catch
                  throw-null           throw null
                  fault-null           a null dereference after a Catch.Run, outside it
                  fault-divide         an integer division by zero after a Catch.Run, outside it
                  signal-sent          a SIGSEGV sent with raise after a Catch.Run (Linux, macOS)
                  signal-handlers-full a failed check in a 65th thread's SIGSEGV handler, 64 others in theirs (Linux, macOS)
                  throw-in-static-constructor  a throw out of a static constructor, inside Catch.Run
                  throw-in-parallel-for  a throw in a Parallel.For iteration, inside Catch.Run
                  threads-list         one List added to from every thread of a Parallel.For (DebugChecks)
                  threads-arena        one arena allocated from by every thread of a Parallel.For (DebugChecks)
                  threads-dict         one Dict added to from every thread of a Parallel.For (DebugChecks)
                  threads-claims-deep  17 Dict.Set calls inside each other, through a comparer, in a Catch.Run (DebugChecks)
                  union-no-case        a switch on a union that holds none of its cases
                  debug-assert         a Debug.Assert whose condition is false
                  contract-requires    a Contract.Requires whose condition is false
                  contract-assert      a Contract.Assert whose condition is false
                  contract-assume      a Contract.Assume whose condition is false
                  debug-fail           a Debug.Fail
                  range-too-long       an array range that ends past the array
                  array-variance-cast  an IEnumerable<string>[] tested as an IEnumerable<object>[] (generic variance)
                  delegate-variance    a Func<string> cast to a Func<object>
                  array-as-ilist       a string[] tested as an IList<object>
                  list-as-enumerable   an IEnumerable<string> class tested as an IEnumerable<object>
                  sum-overflow         a query Sum that doesn't fit in an int
                  seq-range-negative   Seq.Range with a negative count
                  min-of-none          a query Min with no items
                  sum-one-by-one       a Sum that overflows item by item, after Skip: not in lanes
                  sum-short            the same, straight over a span too short for lanes
                  abs-min-value        Math.Abs of int.MinValue, which has no positive twin
                  parallel-min-of-none an AsParallel Min with no items
                  distinct-full        a Distinct whose arena runs out of memory
                  order-full           an OrderBy whose arena runs out of memory
                  join-full            a Join whose arena runs out of memory for its lookup
                  order-after-reset    an ordered query read after its arena was reset (DebugChecks)
                  top-after-end        OrderBy(...).Take(n)'s Current read after its last item
                  top-after-reset      OrderBy(...).Take(n) read after its arena was reset (DebugChecks)
                  list-changed         a List changed while a query over it runs
                  set-changed          a HashSet changed while a query over it runs
                  set-grew-in-predicate  a HashSet grown by the predicate of its own RemoveWhere
                  null-string-query    a query over a null string
                  arena-list-removed   RemoveAt while AsParallel reads a list
                  arena-list-cleared   Clear while AsParallel reads a list
                  arena-queue-moved    dequeue and enqueue while AsParallel reads a queue
                  arena-queue-compacted dequeue until the queue moves items to the front
                  list-parallel-grown  a List grown by a lambda of AsParallel over it
                  list-parallel-moved  a List moved to a bigger array by a lambda of AsParallel over it
                  dict-parallel-changed a Dictionary changed by a lambda of AsParallel over it
                  string-builder-range a StringBuilder.Remove past the end
                  scratch-outer-scope  an Arena.Scratch scope allocating inside a nested one
                  scratch-outer-list   a ScratchList added to inside a nested Arena.Scratch
                  scratch-outer-refs   a ScratchRefList added to inside a nested Arena.Scratch
                  scratch-outer-text   a ScratchText appended to inside a nested Arena.Scratch
                  ptr-null             the Value of a null Ptr
                  ptr-after-reset      a Ptr used after its arena was reset (DebugChecks)
                  pool-removed         a Pool handle used after its item was removed
                  pool-moved           a copy of a Pool handle used after Move
                  scratch-pool-outer   a ScratchPool added to inside a nested Arena.Scratch
                  pool-other           a Pool handle used with another pool
                  scratch-dict-outer   a new key in a ScratchDict inside a nested Arena.Scratch
                  scratch-set-outer    a new item in a ScratchHashSet inside a nested Arena.Scratch
                  builder-index        a StrBuilder index out of range
                  builder-replace-empty  a StrBuilder Replace of an empty string
                  scratch-outer-edit   a ScratchText inserted into inside a nested Arena.Scratch
                  scratch-limit        an Arena.Scratch callback allocating past Arena.ScratchMaxCapacity
                  scratch-buffer-full  an Arena.Scratch callback allocating past the end of its buffer
                  scratch-stack-full   an Arena.ScratchOnStack callback allocating more than it asked for
                  scratch-stack-size   Arena.ScratchOnStack with a size that isn't positive
                  native-out-of-memory NativeMemory.Alloc of more than the system can give
                  pages-invalid-mode         an invalid page protection mode
                  pages-pointer-after-reset  a pointer used after its arena was reset (UseAfterFree)
                  pages-exception-after-reset  a caught exception used after its arena was reset (UseAfterFree)
                  pages-deferred       a pending Catch.Defer at arena reset (DebugChecks and UseAfterFree)
                  pages-object-after-scope   an object made in an object scope, used after it (UseAfterFree)
                  pages-field-after-scope    the same, kept in a field of an older object (UseAfterFree)
                  pages-span-after-scope     a span allocated in a scope, read after it (UseAfterFree)
                  pages-scratch-pointer      a pointer into Arena.Scratch's memory, used after the callback (UseAfterFree)
                  pages-after-destroy        memory used after its arena was destroyed (UseAfterFree)
                  pages-arena-after-destroy  a copy of an arena's handle used after Destroy (UseAfterFree)
                  pages-overrun-pointer      a pointer one element past the end of an array (Overruns)
                  pages-overrun-span         a byte written past a 10-byte span, through a pointer (Overruns)
                  pages-overrun-copy         a copy one byte longer than the buffer it goes to (Overruns)
                  pages-underrun             a byte written before a buffer (Underruns)
                  arena-leak                 an arena left alive at a leak checkpoint
                  heap-allocation            an object allocated inside GuardHeapAllocations
                  format-overflow            a format buffer falling back to the heap
                  arena-growth               an arena growing inside AssertNoGrowth
                  capacity-growth            capacity kept by Reset inside AssertNoGrowth
                  heap-growth                the heap growing inside AssertNoGrowth
                  array-too-long             an array longer than Array.MaxLength
                  string-builder-too-long    a StringBuilder with a capacity longer than Array.MaxLength
                  wrap32-array-size          an array whose size in bytes is past 4 GB (32-bit targets)
                  wrap32-format-scope-array  an array of nearly 4 GB inside a format scope (32-bit targets)
                  big-concat-too-long        a string.Concat whose length is past 2^32 characters
                  big-format-too-long        a number formatted to more than int.MaxValue characters
                  big-date-too-long          a date formatted to more than int.MaxValue characters
                  byte-count-too-large       Encoding.Unicode.GetByteCount of more bytes than an int holds

                """u8);
            Out.Flush();
            return 0;
        }

        switch (args[0])
        {
            case "restore-order": RestoreOrder(); break;
            case "restore-other-arena": RestoreOtherArena(); break;
            case "restore-after-reset": RestoreAfterReset(); break;
            case "list-after-reset": ListAfterReset(); break;
            case "list-grew-in-scope": ListGrewInScope(); break;
            case "shadow-overflow":
                SixteenRefs refs = default;
                refs.A = refs.H = refs.P = s_word;
                Console.WriteLine(Deeper(0, refs));
                break;
            case "map-query-grew-in-scope": MapQueryGrewInScope(); break;
            case "list-grew-in-place": ListGrewInPlace(); break;
            case "builder-grew-in-place": BuilderGrewInPlace(); break;
            case "array-index": ArrayIndex(Opaque(3)); break;
            case "reverse-null": Array.Reverse<int>(null!); break;
            case "reverse-index": Array.Reverse(new int[2], Opaque(-1), 0); break;
            case "reverse-length": Array.Reverse((Array)new int[2], 0, Opaque(-1)); break;
            case "reverse-range": Array.Reverse(new int[2], 1, Opaque(int.MaxValue)); break;
            case "reverse-pointer": unsafe { Array.Reverse((Array)new int*[2]); } break;
            case "span-index": SpanIndex(Opaque(3)); break;
            case "vector-element": VectorElement(Opaque(4)); break;
            case "vector-type": VectorType(Opaque(1)); break;
            case "span-slice": SpanSlice(Opaque(2)); break;
            case "copy-too-short": CopyTooShort(Opaque(2)); break;
#if ZERO_TEST_HOOKS
            case "hooks-catch-record": CatchRecord(); break;
            // WebAssembly has no fibers: calling them there wouldn't link.
            case "hooks-fiber-poll-error" when !OperatingSystem.IsWasi(): System.Net.Sockets.SocketTestHooks.FailedCompletionPipe(); break;
            case "hooks-fiber-woken-twice" when !OperatingSystem.IsWasi(): FiberTestHooks.WakeTwice(); break;
            case "hooks-fiber-woken-asleep" when !OperatingSystem.IsWasi(): FiberTestHooks.WakeSleeping(); break;
            case "hooks-fiber-woken-running" when !OperatingSystem.IsWasi(): FiberTestHooks.WakeItself(); break;
            case "hooks-fiber-ended-waiting" when !OperatingSystem.IsWasi(): FiberTestHooks.EndListed(); break;
#endif
            case "out-of-memory": OutOfMemory(); break;
            case "arena-limit": ArenaLimit(); break;
            case "buffer-full": BufferFull(); break;
            case "copy-out-root-outside": CopyOutRootOutside(); break;
            case "copy-out-heap-list": CopyOutHeapList(); break;
            case "copy-out-same-arena": CopyOutSameArena(); break;
            case "lambda-in-scope": LambdaInScope(); break;
            case "lambda-in-open-scope": LambdaInOpenScope(); break;
            case "cache-in-scope": CacheInScope(); break;
            case "culture-in-scope": CultureInScope(); break;
            case "async-local-in-scope": AsyncLocalInScope(); break;
            case "ui-culture-in-scope": UICultureInScope(); break;
            case "scope-not-created": ScopeNotCreated(); break;
            case "destroy-in-scope": DestroyInScope(); break;
            case "copyout-after-close": CopyOutAfterClose(); break;
            case "throw": Throw(); break;
            case "throw-null": ThrowNull(); break;
            case "fault-null": FaultNull(); break;
            case "fault-divide": FaultDivide(Opaque(0)); break;
            case "signal-sent": SignalSent(); break;
            case "signal-handlers-full": SignalHandlersFull(); break;
            case "throw-in-static-constructor": ThrowInStaticConstructor(); break;
            case "throw-in-parallel-for": ThrowInParallelFor(); break;
            case "threads-list": ThreadsList(); break;
            case "threads-arena": ThreadsArena(); break;
            case "threads-dict": ThreadsDict(); break;
            case "threads-claims-deep": ThreadsClaimsDeep(); break;
            case "union-no-case": UnionNoCase(); break;
            case "debug-assert": DebugAssert(Opaque(0)); break;
            case "contract-requires": ContractRequires(Opaque(0)); break;
            case "contract-assert": ContractAssert(Opaque(0)); break;
            case "contract-assume": ContractAssume(Opaque(0)); break;
            case "debug-fail": DebugFail(); break;
            case "range-too-long": RangeTooLong(Opaque(10)); break;
            case "array-variance-cast": Console.WriteLine(Boxed(new IEnumerable<string>[1]) is IEnumerable<object>[]); break;
            case "delegate-variance": Console.WriteLine((Func<object>)Boxed((Func<string>)(() => "x")) != null); break;
            case "array-as-ilist": Console.WriteLine(Boxed(new string[1]) is IList<object>); break;
            case "list-as-enumerable": Console.WriteLine(Boxed(new Names()) is IEnumerable<object>); break;
            case "sum-overflow": new int[] { int.MaxValue, Opaque(1) }.AsQuery().Sum(); break;
            case "seq-range-negative": Seq.Range(1, Opaque(-1)); break;
            case "abs-min-value": Math.Abs(Opaque(int.MinValue)); break;
            case "min-of-none": new int[Opaque(0)].AsQuery().Min(); break;
            case "distinct-full": Seq.Range(0, Opaque(100_000)).Distinct(Arena.Create(256, maxCapacity: 256)).Count(); break;
            // Sum reads the items, so the query sorts (a Count would take the range's count).
            case "order-full": Seq.Range(0, Opaque(100_000)).OrderByDescending(Arena.Create(256, maxCapacity: 256), static x => x).Sum(); break;
            case "order-after-reset": OrderAfterReset(); break;
            case "top-after-end": TopAfterEnd(); break;
            case "top-after-reset": TopAfterReset(); break;
            // Sum reads the results, so the lookup is made.
            case "join-full": Seq.Range(0, Opaque(10)).Join(Arena.Create(256, maxCapacity: 256), Seq.Range(0, Opaque(100_000)),
                static x => x, static y => y, static (x, y) => x + y).Sum(); break;
            case "sum-one-by-one": LaneSum(32).AsQuery().Skip(0).Sum(); break;
            case "sum-short": LaneSum(10).AsQuery().Sum(); break;
            case "parallel-min-of-none":
                // Multiple workers need 2048 items per chunk. On one core
                // a single rejected item takes the same path and saves
                // nearly 8 KB of the Uno R4's 32 KB of RAM.
                int workers = Math.Min(Environment.ProcessorCount, 4);
                int length = workers == 1 ? 1 : 2048 * workers;
                new int[Opaque(length)].AsQuery().AsParallel()
                    .Where(static x => x > 0).Min();
                break;
            case "list-changed":
                List<int> items = new() { 1, Opaque(2), 3 };
                foreach (int item in items.AsQuery().Where(static x => x > 1))
                    items.Add(item);
                break;
            case "null-string-query": NullText()!.AsQuery().Where(static c => c == 'a').Count(); break;
            case "set-changed":
                HashSet<int> seen = new() { 1, Opaque(2), 3 };
                foreach (int item in seen.AsQuery().Where(static x => x > 1))
                    seen.Add(item * 10);
                break;
            case "set-grew-in-predicate":
                // Full at 3: the Add moves the items to a new array, and
                // RemoveWhere reads on in the old one, as .NET's does, until
                // its index runs past the end: .NET throws this too.
                HashSet<int> full = new() { 1, Opaque(2), 3 };
                full.RemoveWhere(x => { if (x == 3) full.Add(103); return false; });
                break;
            case "arena-list-removed":
            case "arena-list-cleared":
                ArenaList<int> changing = ArenaList<int>.Create(Arena.Create(1024));
                changing.Add(1);
                changing.Add(Opaque(2));
                changing.AsParallel().Select(x =>
                {
                    if (x == 1)
                    {
                        if (args[0] == "arena-list-removed") changing.RemoveAt(0);
                        else changing.Clear();
                    }
                    return x;
                }).Sum();
                break;
            case "arena-queue-moved":
            case "arena-queue-compacted":
                ArenaQueue<int> line = ArenaQueue<int>.Create(Arena.Create(1024), 32);
                for (int i = 0; i < 32; i++) line.Enqueue(i);
                line.AsParallel().Select(x =>
                {
                    if (x == 0)
                    {
                        if (args[0] == "arena-queue-moved")
                        {
                            line.TryDequeue(out _);
                            line.Enqueue(32); // same Count, different Head
                        }
                        else
                            for (int i = 0; i < 16; i++) line.TryDequeue(out _);
                    }
                    return x;
                }).Sum();
                break;
            case "list-parallel-grown":
                List<int> grown = new() { 1, Opaque(2), 3 };
                // One Add: the list stays in its array of 4, so nothing is freed
                // under the chunk; the check after the run sees the new Count.
                grown.AsQuery().AsParallel().Where(x => { if (x == 1) grown.Add(x); return true; }).Count();
                break;
            case "list-parallel-moved":
                List<int> moved = new() { 1, Opaque(2), 3 };
                int movedSum = 0;
                // The first item moves the list to a bigger array; the run goes
                // on reading the old one, which the list keeps until it ends
                // (List.StartRead), so the sum is the items' own: 6. Freed, as
                // it once was, it could read anything (macOS: MallocScribble=1).
                moved.AsQuery().AsParallel().Where(x =>
                {
                    if (x == 1)
                        for (int i = 0; i < 100; i++)
                            moved.Add(0);
                    movedSum += x;
                    if (x == 3)
                        Console.WriteLine($"seen {movedSum}");
                    return true;
                }).Count();
                break;
            case "dict-parallel-changed":
                Dictionary<int, int> squares = new() { [1] = 1, [Opaque(2)] = 4 };
                squares.AsQuery().AsParallel().Where(p => { squares[p.Key + 10] = 0; return true; }).Count();
                break;
            case "string-builder-range": new System.Text.StringBuilder("abc").Remove(2, 2); break;
            case "scratch-outer-scope": ScratchOuterScope(); break;
            case "scratch-outer-list": ScratchOuterList(); break;
            case "scratch-outer-refs": ScratchOuterRefs(); break;
            case "scratch-outer-text": ScratchOuterText(); break;
            case "ptr-null": PtrNull(); break;
            case "ptr-after-reset": PtrAfterReset(); break;
            case "register-index": RegisterIndexOutOfRange(); break;
            case "custom-format": Console.WriteLine(Opaque(1.5).ToString("0.00")); break;
            case "bad-format-item": Console.WriteLine(string.Format("{0:F2", Opaque(1.5))); break;
            case "pool-removed": PoolRemoved(); break;
            case "pool-moved": PoolMoved(); break;
            case "scratch-pool-outer": ScratchPoolOuter(); break;
            case "pool-other": PoolOther(); break;
            case "scratch-dict-outer": ScratchDictOuter(); break;
            case "scratch-set-outer": ScratchSetOuter(); break;
            case "builder-index": BuilderIndex(); break;
            case "builder-replace-empty": BuilderReplaceEmpty(); break;
            case "scratch-outer-edit": ScratchOuterEdit(); break;
            case "scratch-limit": ScratchLimit(); break;
            case "scratch-buffer-full": ScratchBufferFull(); break;
            case "scratch-stack-full": ScratchStackFull(); break;
            case "scratch-stack-size": ScratchStackSize(Opaque(0) - 1); break;
            case "native-out-of-memory": NativeOutOfMemory(); break;
            case "arena-leak": ArenaLeak(); break;
            case "heap-allocation": HeapAllocation(); break;
            case "format-overflow": FormatOverflow(); break;
            case "arena-growth": ArenaGrowth(false); break;
            case "capacity-growth": CapacityGrowth(); break;
            case "heap-growth": ArenaGrowth(true); break;
            case "array-too-long": ArrayTooLong(Opaque(0x7FFFFFFA)); break;
            case "string-builder-too-long": StringBuilderTooLong(Opaque(0x7FFFFFFA)); break;
            case "wrap32-array-size": ArraySizeWraps(Opaque(0x20000001)); break;
            case "wrap32-format-scope-array": FormatScopeArray(Opaque(0x3FFFFFFC)); break;
            case "big-concat-too-long": ConcatTooLong(Opaque(1 << 17)); break;
            case "big-format-too-long": FormatTooLong(Opaque(4_000_000)); break;
            case "big-date-too-long": DateTooLong(Opaque(1 << 19)); break;
            case "byte-count-too-large": ByteCountTooLarge(Opaque(0x40000000)); break;
            default:
                // Guard pages need a 64-bit address space. Smaller targets
                // such as the Uno R4 can leave all these cases out of flash.
                if (IntPtr.Size == 8 && RunGuardPageCase(args[0]))
                    break;
                Console.WriteLine("Unknown case");
                return 0;
        }

        // Every case above should have ended the program.
        Console.WriteLine("NOT STOPPED");
        return 0;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static double Opaque(double value) => value;

    // The unsafe blocks below break their promises on purpose: that is the test.

    static void RestoreOrder()
    {
        // docs:restore-order
        Arena arena = Arena.Create(256, "order");
        Arena.Mark outer = arena.Save();
        arena.AllocArray<byte>(64);
        Arena.Mark inner = arena.Save();
        arena.AllocArray<byte>(64);
        unsafe
        {
            arena.Restore(outer); // also ends `inner`
            arena.Restore(inner);
        }
        // docs:end
    }

    static void RestoreOtherArena()
    {
        Arena first = Arena.Create(256, "first");
        Arena second = Arena.Create(256, "second");
        Arena.Mark mark = first.Save();
        unsafe { second.Restore(mark); }
    }

    static void RestoreAfterReset()
    {
        Arena arena = Arena.Create(256, "reset");
        Arena.Mark mark = arena.Save();
        unsafe
        {
            arena.Reset();
            arena.Restore(mark);
        }
    }

    // The query's sorted items are in the arena: read after a Reset, they
    // are freed memory.
    static void OrderAfterReset()
    {
        Arena.DebugChecks = true;
        Arena arena = Arena.Create(1024);
        var ordered = Seq.Range(0, Opaque(10)).OrderByDescending(arena, static x => x);
        ordered.MoveNext();
        unsafe { arena.Reset(); }
        Console.WriteLine(ordered.Current);
    }

    // Its positions in order are only as many as it takes: Current after
    // the last one has no position to read.
    static void TopAfterEnd()
    {
        Arena arena = Arena.Create(1024);
        var top = Seq.Range(0, Opaque(10)).OrderByDescending(arena, static x => x).Take(2);
        while (top.MoveNext()) { }
        Console.WriteLine(top.Current);
    }

    // As OrderAfterReset, through Take's source: its positions are freed too.
    static void TopAfterReset()
    {
        Arena.DebugChecks = true;
        Arena arena = Arena.Create(1024);
        var top = Seq.Range(0, Opaque(10)).OrderByDescending(arena, static x => x).Take(2);
        top.MoveNext();
        unsafe { arena.Reset(); }
        Console.WriteLine(top.Current);
    }

    static void ListAfterReset()
    {
        // docs:list-after-reset
        Arena.DebugChecks = true;
        Arena arena = Arena.Create(256);
        ArenaList<int> list = ArenaList<int>.Create(arena);
        list.Add(1);
        unsafe { arena.Reset(); }
        list.Add(2);
        // docs:end
    }

    // Sixteen references, passed on and used after the call: they must be
    // kept across it, on the shadow stack (where locals that hold
    // references live on the microcontrollers), and each frame there is
    // bigger than its machine stack frame, so the shadow stack runs out
    // first. test.sh runs this only there; elsewhere there's no shadow
    // stack, and the machine stack's own overflow ends the program
    // differently.
    struct SixteenRefs
    {
        public string A, B, C, D, E, F, G, H, I, J, K, L, M, N, O, P;
    }

    static string s_word = "deep";

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static int Deeper(int depth, SixteenRefs refs)
    {
        SixteenRefs next = refs;
        next.A = refs.P;
        next.P = refs.A;
        int below = Deeper(depth + 1, next);
        return below + refs.A.Length + refs.H.Length + refs.P.Length;
    }

    // The map's entries moved into the scope's memory as it grew; a query
    // made after the scope ends must stop, not read them.
    static void MapQueryGrewInScope()
    {
        Arena.DebugChecks = true;
        Arena arena = Arena.Create(4096, "maps");
        Dict<int, int> map = Dict<int, int>.Create(arena, 8);

        Arena.Scope temp;
        unsafe { temp = arena.OpenScope(); }
        using (temp)
        {
            for (int i = 0; i < 20; i++)
                map.Set(i, i); // grows twice, inside the scope
        }
        int sum = 0;
        foreach (var pair in map.AsQuery())
            sum += pair.Value;
        Console.WriteLine(sum);
    }

    static void ListGrewInScope()
    {
        Arena.DebugChecks = true;
        Arena arena = Arena.Create(256, "lists");
        ArenaList<int> list = ArenaList<int>.Create(arena, 4);

        Arena.Scope temp;
        unsafe { temp = arena.OpenScope(); }
        using (temp)
        {
            arena.AllocArray<byte>(8); // the list is no longer last, so it can't grow in place
            for (int i = 0; i < 10; i++)
                list.Add(i);           // its new buffer is allocated inside the scope
        }
        list.Get(0);
    }

    static void ListGrewInPlace()
    {
        // docs:grew-in-place
        Arena.DebugChecks = true;
        Arena arena = Arena.Create(256, "in place");
        ArenaList<int> list = ArenaList<int>.Create(arena, 4);

        Arena.Scope temp;
        unsafe { temp = arena.OpenScope(); }
        using (temp)
        {
            // The list is still the arena's newest allocation, so its buffer
            // is made longer where it is: it starts before the scope's mark
            // and now ends after it.
            for (int i = 0; i < 10; i++)
                list.Add(i);
        }
        list.Get(0);
        // docs:end
    }

    static void BuilderGrewInPlace()
    {
        Arena.DebugChecks = true;
        Arena arena = Arena.Create(256, "builder");
        StrBuilder text = StrBuilder.Create(arena, 4);

        Arena.Scope temp;
        unsafe { temp = arena.OpenScope(); }
        using (temp)
        {
            text.Append("longer than four characters");
        }
        text.Append("x");
    }

    static int ArrayIndex(int index) { int[] numbers = new int[3]; return numbers[index]; }

    static int SpanIndex(int index) { Span<int> numbers = stackalloc int[3]; return numbers[index]; }

    static int VectorElement(int index)
        => System.Runtime.Intrinsics.Vector128.GetElement(System.Runtime.Intrinsics.Vector128.Create(1, 2, 3, 4), index);

    // A vector of an element type .NET's vectors don't take: it would read
    // and write past the vector, so it's NotSupportedException, as on .NET.
    struct ThreeBytes { public byte A, B, C; }

    static int VectorType(int value)
        => System.Runtime.Intrinsics.Vector128.ToScalar(System.Runtime.Intrinsics.Vector128.CreateScalar(new ThreeBytes { A = (byte)value })).A;

    static int SpanSlice(int start) { Span<int> numbers = stackalloc int[3]; return numbers.Slice(start, 2).Length; }

    static void CopyTooShort(int length) { Span<int> numbers = stackalloc int[3]; numbers.CopyTo(stackalloc int[length]); }

#if ZERO_TEST_HOOKS
    // A scope opened under Catch.Run needs a cleanup record even if the
    // arena itself has plenty of room. A catchable failure would return.
    static void CatchRecord()
    {
        Arena arena = Arena.Create();
        Catch.Run(ref arena, static (ref Arena a) =>
        {
            CatchTestHooks.FailRecordAllocation = true;
            unsafe { using var scope = a.AllocateObjectsHere(); }
        });
        unsafe { arena.Destroy(); } // SAFETY: nothing escaped the scope.
    }
#endif

    static void OutOfMemory()
    {
        // docs:out-of-memory
        Arena arena = Arena.Create(256, "small", throwOnOutOfMemory: true);
        // Half the address space: no system has that much to give.
        arena.Alloc(~(nuint)0 / 2);
        // docs:end
    }

    // The holder is made on the heap, its item in the arena: copying the
    // holder copies nothing (it isn't in the arena), and once the arena is
    // emptied the item would be freed memory.
    static void CopyOutRootOutside()
    {
        Arena arena = Arena.Create(512, "copied");
        Arena fresh = Arena.Create(512, "fresh");
        object[]? holder = new object[1];
        Arena.ObjectScope objects;
        unsafe { objects = arena.AllocateObjectsHere(); } // SAFETY: the guard stops the program first.
        using (objects)
            holder[0] = new int[4];
        unsafe { objects = fresh.AllocateObjectsHere(); } // SAFETY: as above.
        using (objects)
            holder = arena.CopyOut(holder);
        Console.WriteLine(holder.Length);
    }

    // The arena's object is two steps away from the root: List -> its
    // array (both on the heap, made before the scope) -> the item.
    static void CopyOutHeapList()
    {
        Arena arena = Arena.Create(512, "copied");
        Arena fresh = Arena.Create(512, "fresh");
        List<object>? holder = new(4);
        Arena.ObjectScope objects;
        unsafe { objects = arena.AllocateObjectsHere(); } // SAFETY: the guard stops the program first.
        using (objects)
            holder.Add(new int[4]);
        unsafe { objects = fresh.AllocateObjectsHere(); } // SAFETY: as above.
        using (objects)
            holder = arena.CopyOut(holder);
        Console.WriteLine(holder.Count);
    }

    static void CopyOutSameArena()
    {
        Arena arena = Arena.Create(512, "same");
        Arena.ObjectScope objects;
        unsafe { objects = arena.AllocateObjectsHere(); } // SAFETY: the guard stops the program first.
        using (objects)
        {
            int[]? numbers = new int[4];
            numbers = arena.CopyOut(numbers);
            Console.WriteLine(numbers.Length);
        }
    }

    static void ArenaLimit()
    {
        // docs:arena-limit
        Arena arena = Arena.Create(256, "budget", throwOnOutOfMemory: true,
            maxCapacity: 1024);
        arena.Alloc(600);  // fits
        arena.Alloc(600);  // 1200 bytes in all: past the limit
        // docs:end
    }

    static void BufferFull()
    {
        Span<byte> memory = stackalloc byte[512];
        Arena arena;
        // SAFETY: the arena isn't used after this method returns.
        unsafe { arena = Arena.FromBuffer(memory, "buffer", throwOnOutOfMemory: true); }
        arena.Alloc(1000);
    }

    static void LambdaInScope()
    {
        // docs:lambda-in-scope
        Arena.DebugChecks = true;
        Arena frame = Arena.Create(1024, "frame");
        Arena.ObjectScope objects;
        unsafe { objects = frame.AllocateObjectsHere(); }
        using (objects)
        {
            // The first run of a lambda that captures nothing creates it and
            // caches it in a static field: here, inside the arena.
            System.Func<int, int> twice = static x => x * 2;
            twice(21);
        }
        // The check runs here, before the lambda's memory is freed.
        unsafe { frame.Reset(); }
        // docs:end
    }

    static string[]? s_cache;

    static void CacheInScope()
    {
        // docs:cache-in-scope
        Arena.DebugChecks = true;
        Arena frame = Arena.Create(1024, "frame");
        Arena.ObjectScope objects;
        unsafe { objects = frame.AllocateObjectsHere(); }
        using (objects)
        {
            // Filled on first use, inside the scope: the array is in the
            // arena (ObjectAllocator.Lasting() would put it outside).
            if (s_cache == null)
                s_cache = new string[] { "B", "KB" };
        }
        unsafe { frame.Reset(); }
        // docs:end
    }

    static void LambdaInOpenScope()
    {
        Arena.DebugChecks = true;
        Arena frame = Arena.Create(1024, "frame");
        Arena.ObjectScope objects;
        unsafe { objects = frame.OpenObjectScope(); }
        using (objects)
        {
            System.Func<int, int> thrice = static x => x * 3;
            thrice(7);
        }   // Restore: the cached lambda is about to be freed
    }

    static void ScopeNotCreated()
    {
        Arena never = default;
        Arena.ObjectScope objects;
        unsafe { objects = never.AllocateObjectsHere(); }
        using (objects)
            Opaque(new int[4].Length);
    }

    static void CultureInScope()
    {
        Arena.DebugChecks = true;
        Arena frame = Arena.Create(1024, "culture");
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        Arena.ObjectScope objects;
        unsafe { objects = frame.OpenObjectScope(); }
        using (objects)
        {
            System.Globalization.CultureInfo.CurrentCulture = (System.Globalization.CultureInfo)System.Globalization.CultureInfo.InvariantCulture.Clone();
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
        unsafe { objects = frame.AllocateObjectsHere(); }
        using (objects)
            System.Globalization.CultureInfo.CurrentCulture = (System.Globalization.CultureInfo)System.Globalization.CultureInfo.InvariantCulture.Clone();
        unsafe { frame.Reset(); }
    }

    static void AsyncLocalInScope()
    {
        Arena.DebugChecks = true;
        Arena frame = Arena.Create(1024, "local");
        var local = new System.Threading.AsyncLocal<object>();
        Arena.ObjectScope objects;
        unsafe { objects = frame.AllocateObjectsHere(); }
        using (objects)
            local.Value = new object();
        unsafe { frame.Reset(); }
    }

    static void UICultureInScope()
    {
        Arena.DebugChecks = true;
        Arena frame = Arena.Create(1024, "UI culture");
        Arena.ObjectScope objects;
        unsafe { objects = frame.OpenObjectScope(); }
        using (objects)
            System.Globalization.CultureInfo.CurrentUICulture = (System.Globalization.CultureInfo)System.Globalization.CultureInfo.InvariantCulture.Clone();
    }

    static void DestroyInScope()
    {
        Arena frame = Arena.Create(1024, "frame");
        Arena.ObjectScope objects;
        unsafe { objects = frame.AllocateObjectsHere(); }
        using (objects)
        {
            unsafe { frame.Destroy(); }
            Opaque(new int[4].Length);
        }
    }

    // `using (objects)` closes a copy: the variable's own copy still says
    // open, but its scope isn't, and CopyOut would allocate with what was in
    // effect before it.
    static void CopyOutAfterClose()
    {
        Arena frame = Arena.Create(1024, "frame");
        Arena.ObjectScope objects;
        unsafe { objects = frame.OpenObjectScope(); }
        using (objects)
            Opaque(new int[4].Length);
        Opaque(objects.CopyOut("kept").Length);
    }

    static void Throw()
    {
        // docs:throw-panic
        try
        {
            throw new System.InvalidOperationException("the queue is empty");
        }
        catch (System.InvalidOperationException)
        {
            // Never runs: the throw has already ended the program.
            Console.WriteLine("caught");
        }
        // docs:end
    }

    static void ThrowNull()
    {
        throw null!;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static string? NoText() => null;

    static int s_faultSink;

    // A Catch.Run sets the fault handler (zerocore/Runtime/Faults.cs). A
    // fault outside any then ends the program with the exception's name,
    // where without the handler it would end with a signal and no message.
    static void FaultNull()
    {
        Catch.Run(static () => { });
        s_faultSink = NoText()!.Length;
    }

    static void FaultDivide(int zero)
    {
        Catch.Run(static () => { });
        s_faultSink = 7 / zero;
    }

    // A SIGSEGV sent, not made by the processor, after a Catch.Run set its
    // handler: it still ends the program, as without one, instead of being
    // lost.
    static void SignalSent()
    {
        Catch.Run(static () => { });
        Console.WriteLine("Sending SIGSEGV");
        raise(11);
        Console.WriteLine("The signal was lost");
    }

    [DllImport("*")]
    static safe extern int raise(int signal);

    // zerocore marks a thread inside a fault's signal handler, in 64 slots,
    // so that a failed check there ends the program instead of making its
    // exception (malloc may be in the middle of an update). The program's
    // own SIGSEGV handler, which Catch.Run's passes sent signals on to, holds
    // 64 threads in it; then a 65th thread gets no slot, and a failed check
    // in its handler, inside a Catch.Run, must still stop the program.
    static int s_inHandlers;

    static void SignalHandlersFull()
    {
        // Constant false on the one-thread builds (-d WASM: microcontrollers,
        // WebAssembly, DOS, the C64), so 64 threads cost them no flash.
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS() && !OperatingSystem.IsAndroid())
            return;
        unsafe
        {
            // SAFETY: a whole struct sigaction, in this system's layout, with
            // a handler that takes the signal number alone (no SA_SIGINFO).
            byte* action = stackalloc byte[256];
            new Span<byte>(action, 256).Clear();
            delegate* unmanaged<int, void> handler = &OnSignalHeld;
            *(void**)(action + (OperatingSystem.IsAndroid() ? 8 : 0)) = handler;
            sigaction(11, action, null);
        }
        // Catch.Run's handler goes in front of it.
        Catch.Run(static () => { });
        // RunOnThread's 64 workers, then this thread.
        for (int i = 0; i < 64; i++)
            System.Threading.Tasks.Task.RunOnThread(static () => { raise(11); });
        while (System.Threading.Volatile.Read(ref s_inHandlers) < 64)
            usleep(1000);
        raise(11);
        Console.WriteLine("The failed check was caught in an unmarked handler");
    }

    [UnmanagedCallersOnly]
    static void OnSignalHeld(int signal)
    {
        if (System.Threading.Interlocked.Increment(ref s_inHandlers) <= 64)
        {
            while (true)
                usleep(100_000);
        }
        Catch.Run(static () => { int[] two = new int[2]; s_faultSink = two[Opaque(5)]; });
    }

    [DllImport("*")]
    static unsafe extern int sigaction(int signal, void* action, void* previous);

    [DllImport("*")]
    static safe extern int usleep(uint microseconds);

    // A type whose static constructor throws.
    static class Settings
    {
        public static readonly int Port = Load();

        static int Load() => throw new System.InvalidOperationException("the settings are missing");
    }

    // Catch.Run gets a throw back, but not one out of a static constructor:
    // jumping out of it would leave the type half made for good.
    static void ThrowInStaticConstructor()
    {
        Exception? error = Catch.Run(static () => Console.WriteLine(Settings.Port));
        Console.WriteLine(error == null ? "returned" : "caught");
    }

    // Nor one out of a Parallel.For iteration: the loop's other threads
    // would go on working for a loop that is gone. (One iteration, so that
    // it's the calling thread's, the one with the Catch.Run.)
    static void ThrowInParallelFor()
    {
        Exception? error = Catch.Run(static () => Parallel.For(0, 1, 0,
            static (_, i) => throw new System.InvalidOperationException("thrown in a Parallel.For")));
        Console.WriteLine(error == null ? "returned" : "caught");
    }

    // A list and an arena aren't thread-safe: these share one between the
    // threads of a Parallel.For. Without DebugChecks, items go missing and
    // allocations overlap, unnoticed. The check stops the program as soon as
    // two threads are inside at once, which a loop this hot does early.
    static void ThreadsList()
    {
        // docs:threads-list
        Arena.DebugChecks = true;
        Arena shared = Arena.Create(4096, "shared");
        ArenaList<int> results = ArenaList<int>.Create(shared);
        Parallel.For(0, 1_000_000, results, static (list, i) => list.Add(i));
        // docs:end
        Console.WriteLine($"not caught: {results.Count} items");
    }

    static void ThreadsArena()
    {
        Arena.DebugChecks = true;
        Arena shared = Arena.Create(4096, "shared");
        Parallel.For(0, 1_000_000, shared, static (arena, i) => arena.Alloc(16));
        Console.WriteLine("not caught");
    }

    static void ThreadsDict()
    {
        Arena.DebugChecks = true;
        Arena shared = Arena.Create(4096, "shared");
        Dict<int, int> squares = Dict<int, int>.Create(shared);
        Parallel.For(0, 1_000_000, squares, static (map, i) => map.Set(i & 1023, i));
        Console.WriteLine("not caught");
    }

    // Under DebugChecks, inside a Catch.Run, each thread lists the claims
    // it holds (a throw gives them back); 17 at once is more than it lists.
    // A comparer that adds to the next Dict makes them.
    internal static Dict<int, int, NestedSet>[]? s_nested;

    internal struct NestedSet : IEqualityComparer<int>
    {
        public bool Equals(int a, int b) => a == b;
        public int GetHashCode(int depth)
        {
            if (depth + 1 < s_nested!.Length)
                s_nested[depth + 1].Set(depth + 1, 0);
            return depth;
        }
    }

    static void ThreadsClaimsDeep()
    {
        Arena.DebugChecks = true;
        Arena arena = Arena.Create(4096, "nested");
        s_nested = new Dict<int, int, NestedSet>[17];
        for (int i = 0; i < s_nested.Length; i++)
            s_nested[i] = Dict<int, int, NestedSet>.Create(arena);
        Catch.Run(static () => s_nested[0].Set(0, 0));
        Console.WriteLine("not caught");
    }

    static int UnionNoCase()
    {
        // docs:union-no-case
        Choice choice = default;  // holds neither a Left nor a Right
        return choice switch
        {
            Left l => l.Value,
            Right r => r.Value,
        };
        // docs:end
    }

    static int ContractRequires(int count)
    {
        System.Diagnostics.Contracts.Contract.Requires(count > 0, "the queue is empty");
        return count;
    }

    // Assert and Assume carry two [Conditional]s (DEBUG, CONTRACTS_FULL): a
    // call stays when either is defined.
    static int ContractAssert(int count)
    {
        System.Diagnostics.Contracts.Contract.Assert(count > 0, "the queue is empty");
        return count;
    }

    static int ContractAssume(int count)
    {
        System.Diagnostics.Contracts.Contract.Assume(count > 0, "the queue is empty");
        return count;
    }

    // docs:debug-assert
    static int DebugAssert(int count)
    {
        System.Diagnostics.Debug.Assert(count > 0, "the queue is empty");
        return count - 1;
    }
    // docs:end

    static void DebugFail()
    {
        System.Diagnostics.Debug.Fail("unreachable state");
    }

    static int RangeTooLong(int end)
    {
        int[] numbers = { 1, 2, 3 };
        return numbers[1..end].Length;
    }

    // The compiler accepts these, as the state passed by ref may hold the outer
    // scope, list or text; what they allocate would be freed with the inner
    // call's memory, so it stops the program instead.
    static void ScratchOuterScope()
    {
        Arena.Scratch(static (scoped ScratchScope scratch) =>
        {
            var outer = new OuterScratch { Scope = scratch };
            Arena.Scratch(ref outer, static (scoped ScratchScope inner, scoped ref OuterScratch state) =>
            {
                state.Scope.AllocSpan<int>(4);
            });
        });
    }

    static void ScratchOuterList()
    {
        Arena.Scratch(static (scoped ScratchScope scratch) =>
        {
            var outer = new OuterScratch { Items = scratch.List<int>() };
            Arena.Scratch(ref outer, static (scoped ScratchScope inner, scoped ref OuterScratch state) =>
            {
                state.Items.Add(1);
            });
        });
    }

    static void ScratchOuterRefs()
    {
        Arena.Scratch(static (scoped ScratchScope scratch) =>
        {
            var outer = new OuterScratch { Refs = scratch.RefList<string>() };
            Arena.Scratch(ref outer, static (scoped ScratchScope inner, scoped ref OuterScratch state) =>
            {
                state.Refs.Add("kept too long");
            });
        });
    }

    static void ScratchOuterText()
    {
        Arena.Scratch(static (scoped ScratchScope scratch) =>
        {
            var outer = new OuterScratch { Text = scratch.Text() };
            Arena.Scratch(ref outer, static (scoped ScratchScope inner, scoped ref OuterScratch state) =>
            {
                state.Text.Append($"{42}");
            });
        });
    }

    static void BuilderIndex()
    {
        StrBuilder text = StrBuilder.Create(Arena.Create(256));
        text.Append("abc");
        text.Insert(4, "d");
    }

    static void BuilderReplaceEmpty()
    {
        StrBuilder text = StrBuilder.Create(Arena.Create(256));
        text.Append("abc");
        text.Replace("", "x");
    }

    static void ScratchOuterEdit()
    {
        Arena.Scratch(static (scoped ScratchScope scratch) =>
        {
            var outer = new OuterScratch { Text = scratch.Text() };
            outer.Text.Append("bc");
            Arena.Scratch(ref outer, static (scoped ScratchScope inner, scoped ref OuterScratch state) =>
            {
                state.Text.Insert(0, 'a');
            });
        });
    }

    static void ScratchLimit()
    {
        // docs:scratch-limit
        // First thing in Main, before anything calls Arena.Scratch:
        Arena.ScratchSize = 1024;         // a scratch arena's first block,
        Arena.ScratchMaxCapacity = 1024;  // and the most it may grow to

        Arena.Scratch(static (scoped ScratchScope scratch) =>
        {
            scratch.AllocSpan<byte>(600);  // fits
            scratch.AllocSpan<byte>(600);  // past the limit
        });
        // docs:end
    }

    static void ScratchBufferFull()
    {
        Span<byte> memory = stackalloc byte[512];
        // SAFETY: nothing else uses memory until the call returns.
        unsafe
        {
            Arena.Scratch(memory, static (scoped ScratchScope scratch) =>
            {
                scratch.AllocSpan<byte>(1000);
            });
        }
    }

    static void ScratchStackFull()
    {
        Arena.ScratchOnStack(512, static (scoped ScratchScope scratch) =>
        {
            scratch.AllocSpan<byte>(1000);
        });
    }

    static void ScratchStackSize(int bytes)
    {
        Arena.ScratchOnStack(bytes, static (scoped ScratchScope scratch) =>
        {
            scratch.AllocSpan<byte>(10);
        });
    }

    // A register set has as many as the chip: GPIO0_CTRL to GPIO47_CTRL.
    // The address is worked out (and refused) before any access, so this
    // runs on every target.
    static void RegisterIndexOutOfRange()
    {
        var bank = new Rp2350.IoBank0Block(0);
        Console.WriteLine((ulong)bank.GpioCtrl(Opaque(48)).Address);
    }

    static void PtrNull()
    {
        Ptr<int> nothing = default;
        nothing.Value = 1;
    }

    static void PtrAfterReset()
    {
        Arena.DebugChecks = true;
        Arena arena = Arena.Create(256, "links");
        Ptr<int> item = arena.New(7);
        unsafe { arena.Reset(); } // SAFETY: none, on purpose: item is used below.
        item.Value = 8;
    }

    static void PoolRemoved()
    {
        var pool = Pool<int>.Create(Arena.Create(4096));
        Handle<int> item = pool.Add(1);
        pool.Remove(item);
        pool.Add(2); // the same slot, a new generation
        pool[item] = 3;
    }

    static void PoolMoved()
    {
        var pool = Pool<int>.Create(Arena.Create(4096));
        Handle<int> item = pool.Add(1);
        Handle<int> copy = item;
        pool.Move(ref item);
        pool[copy] = 2;
    }

    static void PoolOther()
    {
        Arena arena = Arena.Create(4096);
        var first = Pool<int>.Create(arena);
        var second = Pool<int>.Create(arena);
        second.Add(0);
        Handle<int> item = first.Add(1); // slot 0, generation 1, as second's item
        second[item] = 2;
    }

    static void ScratchDictOuter()
    {
        Arena.Scratch(static (scoped ScratchScope scratch) =>
        {
            var outer = new OuterScratch { Dict = scratch.Dict<int, int>() };
            outer.Dict.Set(1, 1);
            Arena.Scratch(ref outer, static (scoped ScratchScope inner, scoped ref OuterScratch state) =>
            {
                state.Dict.Set(1, 2); // allowed: the key is there
                state.Dict.Set(2, 2); // a new key: stops
            });
        });
    }

    static void NativeOutOfMemory()
    {
        // More than half the address space: no system has that much to give.
        unsafe { System.Runtime.InteropServices.NativeMemory.Alloc((nuint)nint.MaxValue + 1); }
    }

    // .NET throws OutOfMemoryException for these three. The array ones write
    // to the last element: with a size that wrapped, that lands past the
    // small block the program got.
    static void ArrayTooLong(int length)
    {
        char[] chars = new char[length];
        chars[length - 1] = 'x';
        Console.WriteLine("got " + chars.Length.ToString() + " characters");
    }

    static void StringBuilderTooLong(int capacity)
    {
        var builder = new System.Text.StringBuilder(capacity);
        builder.Append('x', 64);
        Console.WriteLine("got a capacity of " + builder.Capacity.ToString());
    }

    // 0x20000001 longs: 0x1_0000_0008 bytes, which a 32-bit size wraps to 8.
    // A 64-bit target can give that much, so test.sh runs this on the
    // 32-bit ones only.
    static void ArraySizeWraps(int length)
    {
        long[] numbers = new long[length];
        numbers[length - 1] = 1;
        Console.WriteLine("got " + numbers.Length.ToString() + " longs");
    }

    // 0x3FFFFFFC ints: 0xFFFFFFFC bytes with the header, which fit a 32-bit
    // size, but the format scope's allocator rounds sizes up to 8 bytes,
    // which wrapped this one to 0: it "fitted", and zeroing it cleared all
    // memory. 32-bit targets now refuse arrays past 2 GB.
    static void FormatScopeArray(int length)
    {
        unsafe
        {
            using var scope = Arena.OpenFormatScope(); // SAFETY: nothing made inside is kept
            int[] numbers = new int[length];
            numbers[length - 1] = 1;
            Console.WriteLine("got " + numbers.Length.ToString() + " ints");
        }
    }

    // 32769 times one string of 2^17 characters: 2^32 + 2^17 in all, which
    // an int wraps to 2^17. Takes about 400 KB, so not on microcontrollers.
    static void ConcatTooLong(int length)
    {
        string part = new string('x', length);
        string[] parts = new string[32769];
        for (int i = 0; i < parts.Length; i++)
            parts[i] = part;
        Console.WriteLine("got " + string.Concat(parts).Length.ToString() + " characters");
    }

    // A group separator after every digit of double.MaxValue's 309, 4
    // million characters each, and 999,999,999 zeros after the point: more
    // characters than an int counts. .NET throws ArgumentOutOfRangeException.
    // Takes 8 MB, so not on DOS or microcontrollers.
    static void FormatTooLong(int separator)
    {
        var info = new System.Globalization.NumberFormatInfo
        {
            NumberGroupSizes = [1],
            NumberGroupSeparator = new string(',', separator),
        };
        Console.WriteLine("got " + double.MaxValue.ToString("N999999999", info).Length.ToString() + " characters");
    }

    // A month name of 2^19 characters, 4097 times ("MMMM MMMM ...": run
    // together, MMMMMMMM is one month name): past 2^31 characters in all.
    // .NET throws ArgumentException ("Destination is too short.").
    // Takes about 1 MB, so not on DOS or microcontrollers.
    static void DateTooLong(int length)
    {
        string name = new string('m', length);
        var info = new System.Globalization.DateTimeFormatInfo
        {
            MonthNames = [name, name, name, name, name, name, name, name, name, name, name, name, ""],
        };
        var format = new System.Text.StringBuilder();
        for (int i = 0; i < 4097; i++)
            format.Append("MMMM ");
        Console.WriteLine("got " + new DateTime(2026, 12, 2).ToString(format.ToString(), info).Length.ToString() + " characters");
    }

    // 0x40000000 UTF-16 characters are 2^31 bytes, one more than an int
    // holds: .NET throws ArgumentOutOfRangeException. The count is known
    // without reading them, so one character of memory is enough.
    static void ByteCountTooLarge(int count)
    {
        unsafe
        {
            char one = 'x';
            Console.WriteLine("counted " + System.Text.Encoding.Unicode.GetByteCount(&one, count).ToString() + " bytes");
        }
    }

    // The UseAfterFree cases use freed memory in ways nothing else notices:
    // without guard pages each of them reads its old data and carries on.

    static bool RunGuardPageCase(string name)
    {
        switch (name)
        {
            case "pages-invalid-mode": Arena.PageProtection = (PageProtection)Opaque(99); break;
            case "pages-pointer-after-reset": PagesPointerAfterReset(); break;
            case "pages-exception-after-reset": PagesExceptionAfterReset(); break;
            case "pages-deferred": PagesDeferred(); break;
            case "pages-object-after-scope": PagesObjectAfterScope(); break;
            case "pages-field-after-scope": PagesFieldAfterScope(); break;
            case "pages-span-after-scope": PagesSpanAfterScope(); break;
            case "pages-scratch-pointer": PagesScratchPointer(); break;
            case "pages-after-destroy": PagesAfterDestroy(); break;
            case "pages-arena-after-destroy": PagesArenaAfterDestroy(); break;
            case "pages-overrun-pointer": PagesOverrunPointer(Opaque(5)); break;
            case "pages-overrun-span": PagesOverrunSpan(Opaque(10)); break;
            case "pages-overrun-copy": PagesOverrunCopy(Opaque(16)); break;
            case "pages-underrun": PagesUnderrun(); break;
            default: return false;
        }
        return true;
    }

    static void PagesPointerAfterReset()
    {
        // docs:pages-pointer-after-reset
        Arena.PageProtection = PageProtection.UseAfterFree;
        Arena frame = Arena.Create(4096, "frame");
        unsafe
        {
            int* count = frame.Alloc<int>();
            *count = 7;
            frame.Reset();
            Console.WriteLine(*count);   // stops here
        }
        // docs:end
    }

    sealed class Player
    {
        public string? Name;
        public int Score;
    }

    static void PagesDeferred()
    {
        Arena.Diagnostics = ArenaDiagnostics.Standard;
        Arena frame = Arena.Create(4096, "cleanup");
        Catch.Run(ref frame, static (ref Arena a) =>
        {
            unsafe
            {
                using (a.AllocateObjectsHere())
                {
                    var player = new Player();
                    Catch.Defer(() => player.Score++);
                }
                a.Reset(); // DebugChecks must stop here, before the callback.
            }
        });
    }

    static void PagesExceptionAfterReset()
    {
        Arena.PageProtection = PageProtection.UseAfterFree;
        Arena frame = Arena.Create(4096, "errors");
        Exception? error = Catch.Run(ref frame, static (ref Arena a) =>
        {
            unsafe
            {
                using var scope = a.AllocateObjectsHere();
                throw new Exception("expired");
            }
        });
        unsafe { frame.Reset(); }
        Console.WriteLine(error!.Message); // the exception lived in frame
    }

    static void PagesObjectAfterScope()
    {
        // docs:pages-object-after-scope
        Arena.Diagnostics = ArenaDiagnostics.Standard;
        Arena frame = Arena.Create(4096, "frame");
        Player best;
        Arena.ObjectScope objects;
        unsafe { objects = frame.OpenObjectScope(); }
        using (objects)
        {
            best = new Player { Name = "Ada", Score = Opaque(90) };
        }   // best's memory is freed here
        Console.WriteLine(ScoreOf(best));   // stops here
        // docs:end
    }

    // A call the compiler can't see through: reading best.Score in place, it
    // may still have the 90 at hand and never look at the freed memory.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static int ScoreOf(Player player) => player.Score;

    sealed class Team
    {
        public Player? Captain;
    }

    static void PagesFieldAfterScope()
    {
        Arena.PageProtection = PageProtection.UseAfterFree;
        Arena frame = Arena.Create(4096, "frame");
        var team = new Team();
        Arena.ObjectScope objects;
        unsafe { objects = frame.OpenObjectScope(); }
        using (objects)
        {
            team.Captain = new Player { Name = "Ada", Score = Opaque(90) };
        }
        Console.WriteLine(ScoreOf(team.Captain));
    }

    static void PagesSpanAfterScope()
    {
        Arena.PageProtection = PageProtection.UseAfterFree;
        Arena arena = Arena.Create(4096, "spans");
        Span<int> numbers;
        Arena.Scope temp;
        unsafe
        {
            temp = arena.OpenScope();
            using (temp)
            {
                numbers = arena.AllocSpan<int>(8);
                numbers[3] = Opaque(5);
            }
        }
        Console.WriteLine(numbers[3]);
    }

    static void PagesScratchPointer()
    {
        Arena.PageProtection = PageProtection.UseAfterFree;
        nint kept = 0;
        Arena.Scratch(ref kept, static (scoped ScratchScope scratch, scoped ref nint state) =>
        {
            Span<int> numbers = scratch.AllocSpan<int>(8);
            numbers[0] = Opaque(5);
            unsafe
            {
                fixed (int* first = numbers)
                    state = (nint)first;
            }
        });
        unsafe { Console.WriteLine(*(int*)kept); }
    }

    static void PagesAfterDestroy()
    {
        Arena.PageProtection = PageProtection.UseAfterFree;
        Arena arena = Arena.Create(4096, "short-lived");
        unsafe
        {
            int* count = arena.Alloc<int>();
            *count = 7;
            arena.Destroy();
            Console.WriteLine(*count);
        }
    }

    // The Overruns cases write just past the end of an allocation,
    // which without it lands in the next allocation, or padding: nothing
    // notices.

    static void PagesOverrunPointer(int count)
    {
        // docs:pages-overrun-pointer
        Arena.Diagnostics = ArenaDiagnostics.Overruns;
        Arena frame = Arena.Create(4096, "frame");
        int* totals = frame.AllocArray<int>(count);
        unsafe
        {
            for (int i = 0; i <= count; i++)   // <= : one too many
                totals[i] = i;                 // stops at i == count
        }
        // docs:end
    }

    static void PagesOverrunSpan(int length)
    {
        Arena.Diagnostics = ArenaDiagnostics.Overruns;
        Arena buffers = Arena.Create(4096, "buffers");
        unsafe
        {
            Span<byte> name = buffers.AllocSpan<byte>(length);
            // The span checks its own indexes; a pointer from it doesn't.
            fixed (byte* p = name)
                p[length] = 0;
        }
    }

    static void PagesOverrunCopy(int length)
    {
        Arena.Diagnostics = ArenaDiagnostics.Overruns;
        Arena buffers = Arena.Create(4096, "buffers");
        byte* source = buffers.AllocArray<byte>(length + 1);
        byte* target = buffers.AllocArray<byte>(length);
        // C's memcpy, one byte too many: the fault comes from inside it.
        unsafe { System.Runtime.InteropServices.NativeMemory.Copy(source, target, (nuint)length + 1); }
    }

    static void PagesUnderrun()
    {
        Arena.Diagnostics = ArenaDiagnostics.Underruns;
        Arena arena = Arena.Create(256, "prefix");
        byte* bytes = (byte*)arena.Alloc(13, align: 65536);
        unsafe { bytes[Opaque(-1)] = 1; }
    }

    static void ArenaLeak()
    {
        // docs:forgotten
        Arena.LeakChecks = true;
        Arena forgotten = Arena.Create(256, "forgotten");
        forgotten.Alloc<int>();
        Arena.AssertNoLeaks();
        // docs:end
    }

    static void HeapAllocation()
    {
        // docs:heap-allocation
        using (Arena.GuardHeapAllocations())
            Boxed(new int[Opaque(4)]);
        // docs:end
    }

    static void FormatOverflow()
    {
        using var guard = Arena.GuardHeapAllocations();
        unsafe
        {
            using var format = Arena.OpenFormatScope();
            Boxed(new byte[Opaque(8192)]);
        }
    }

    static void CapacityGrowth()
    {
        // docs:capacity-growth
        Arena arena = Arena.Create(256, "loop");
        using (arena.AssertNoGrowth())
        {
            // Force a second block, then return Used to zero.
            arena.Alloc(arena.Capacity + 1);
            unsafe { arena.Reset(keepCapacity: true); } // SAFETY: no pointers retained.
        }
        // docs:end
    }

    static void ArenaGrowth(bool heap)
    {
        // docs:growth
        Arena arena = Arena.Create(256, "loop");
        using (arena.AssertNoGrowth())
        {
            if (heap)
                Boxed(new int[Opaque(4)]);
            else
                arena.Alloc<int>();
        }
        // docs:end
    }

    static void PagesArenaAfterDestroy()
    {
        Arena.PageProtection = PageProtection.UseAfterFree;
        Arena arena = Arena.Create(4096, "short-lived");
        Arena copy = arena;
        unsafe { arena.Destroy(); }
        Console.WriteLine((long)copy.Used);
    }

    static void ScratchSetOuter()
    {
        Arena.Scratch(static (scoped ScratchScope scratch) =>
        {
            var outer = new OuterScratch { Set = scratch.HashSet<int>() };
            outer.Set.Add(1);
            Arena.Scratch(ref outer, static (scoped ScratchScope inner, scoped ref OuterScratch state) =>
            {
                state.Set.Add(1); // allowed: already there
                state.Set.Add(2); // a new item: stops
            });
        });
    }

    static void ScratchPoolOuter()
    {
        Arena.Scratch(static (scoped ScratchScope scratch) =>
        {
            var outer = new OuterScratch { Pool = scratch.Pool<int>() };
            Arena.Scratch(ref outer, static (scoped ScratchScope inner, scoped ref OuterScratch state) =>
            {
                state.Pool.Add(1);
            });
        });
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static int Opaque(int value) => value;
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static object Boxed(object value) => value;

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static string? NullText() => null;

    // int.MaxValue, 1, 0 ..., -1 at 9: only a running total overflows, which
    // Sum in vector lanes doesn't see (Queries checks that side).
    static int[] LaneSum(int length)
    {
        int[] items = new int[length];
        items[0] = int.MaxValue;
        items[1] = Opaque(1);
        items[9] = -1;
        return items;
    }
}

public ref struct OuterScratch
{
    public ScratchScope Scope;
    public ScratchList<int> Items;
    public ScratchRefList<string> Refs;
    public ScratchText Text;
    public ScratchPool<int> Pool;
    public ScratchDict<int, int> Dict;
    public ScratchHashSet<int> Set;
}

public struct Left { public int Value; }
public struct Right { public int Value; }
public union Choice(Left, Right);

// A class with a variant interface, for list-as-enumerable: smaller than a
// List<string>, whose type tables would take the R4's heap room.
sealed class Names : IEnumerable<string>
{
    public IEnumerator<string> GetEnumerator() => null!;
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => null!;
}
