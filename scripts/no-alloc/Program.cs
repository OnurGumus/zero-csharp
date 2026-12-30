// Finds code in zerocore, lib/ and libs/ that must not allocate or wait for
// a lock, and does, directly or through what it calls.
//
// Why: an interrupt handler (Interrupts.Attach, Board.StartTicks) runs
// between any two instructions of the program, and a signal handler between
// any two of the thread it stops. If what it interrupted was inside malloc,
// a malloc in the handler corrupts the heap; if it held a lock, a handler
// waiting for that lock waits forever. lib/Interrupts.cs states the rules;
// this checks them.
//
// Which code: every method whose address lib/ passes to Interrupts.Attach or
// Board.StartTicks, and every method marked [NoAlloc] or [NoLock] (internal
// attributes, once in zerocore and once in lib/, matched by name). Through
// everything they call:
//
//   allocates      newobj of a class, newarr, box, zerocore's allocators
//                  (RuntimeExports.RhpNew*, NewArray), malloc, calloc,
//                  realloc, free; Windows' HeapAlloc, LocalAlloc,
//                  CoTaskMemAlloc, ... and their frees
//   waits          Monitor, Lock, SemaphoreSlim, Thread.Sleep, Join, ...;
//                  lib's lock internals (LockOwner, MonitorTable); a spin
//                  lock (a loop back to Interlocked.CompareExchange(ref x,
//                  _, 0)); a fiber switch; the C library's and Windows'
//                  waits (pthread_mutex_lock, usleep, WaitForSingleObject...)
//   can't be seen  a delegate, a function pointer the check can't resolve
//                  (Catch.Run's included), an interface or overridable
//                  member, a type parameter's member, a call the check
//                  can't find: code that might do either (both reports)
//
// A static constructor runs where its type is first used: a static field
// read or written, a static method called, an object made. Those count as
// calls to it, as ILC may not have run it at build time.
//
// A throw's path (the basic block that ends in `throw` or in a call that
// never returns: `throw new X($"bad {x}")`, message and all) doesn't
// count as allocating: an exception that leaves a handler ends the
// program, and the only way to catch it, Catch.Run, calls a delegate,
// which is reported. But what it allocates counts as a wait: malloc takes
// a lock in glibc (and a Pico's on two cores), so a throw in a handler
// that interrupted a malloc would hang instead of ending the program.
//
// Usage: dotnet run -- <allowed.txt> <assembly.dll> ...
//        dotnet run -- --summary <out.txt> <assembly.dll> ...   (Summary.cs)
// Exit code 1 if something is reported or allowed.txt has a line that no
// longer matches. Lines: `report # why`; a report ending in "..." matches
// every report that starts with the rest.

using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

if (args.Length < 2)
{
    Console.Error.WriteLine("usage: <allowed.txt> <assembly.dll> ...");
    Console.Error.WriteLine("       --summary <out.txt> <assembly.dll> ...   (the SDK's, see Summary.cs)");
    return 2;
}
if (args[0] == "--summary")
{
    var summaryWorld = new World(args.Skip(2).Select(path => new Module(path)).ToList());
    summaryWorld.ComputeSummaries();
    List<string> lines = new NoAlloc(summaryWorld, strictThrows: false, closedWorld: false).Summary();
    File.WriteAllLines(args[1], lines);
    Console.WriteLine($"{lines.Count} methods, {lines.Count(l => l.Split('\t')[1] != "-")} that allocate, wait or can't be seen: {args[1]}");
    return 0;
}
var allowed = ReadAllowed(args[0]);
if (allowed is null)
    return 2;

var world = new World(args.Skip(1).Select(path => new Module(path)).ToList());
world.ComputeSummaries();
var found = new NoAlloc(world).Run();

int failures = 0;
// A line ending in "..." allows every report that starts with what's before
// it (the chain through zerocore differs between its builds). A line
// starting with "? " is about code only some of zerocore's builds have (the
// desktops', not the microcontrollers'): a build without the report is fine.
bool Allows(string line, string report)
{
    if (line.StartsWith("? ", StringComparison.Ordinal))
        line = line[2..];
    return line.EndsWith("...", StringComparison.Ordinal) ? report.StartsWith(line[..^3], StringComparison.Ordinal) : line == report;
}
foreach (string report in found)
{
    if (allowed.Keys.Any(line => Allows(line, report)))
        continue;
    Console.WriteLine(report);
    failures++;
}
foreach (string line in allowed.Keys)
    if (!line.StartsWith("? ", StringComparison.Ordinal) && !found.Any(report => Allows(line, report)))
    {
        Console.WriteLine($"allowed.txt lists a report that no longer happens: {line}");
        failures++;
    }
if (failures > 0)
{
    Console.WriteLine();
    Console.WriteLine($"{failures} problem(s). Keep handlers to fixed memory, Volatile and Interlocked;");
    Console.WriteLine("or, if that path can't run in a handler, add the line to allowed.txt with the reason.");
    return 1;
}
Console.WriteLine($"ok: nothing that must not allocate or wait does, but the {found.Count} allowed.txt explains");
return 0;

static Dictionary<string, string> ReadAllowed(string path)
{
    var allowed = new Dictionary<string, string>(StringComparer.Ordinal);
    foreach (string raw in File.ReadAllLines(path))
    {
        string line = raw.Trim();
        if (line.Length == 0 || line.StartsWith('#'))
            continue;
        int hash = line.IndexOf(" # ", StringComparison.Ordinal);
        if (hash < 0)
        {
            Console.Error.WriteLine($"{path}: no reason (\" # why\") on: {line}");
            return null;
        }
        allowed[line[..hash].Trim()] = line[(hash + 3)..].Trim();
    }
    return allowed;
}

// What a method does that it must not, directly or through a callee.
sealed partial class NoAlloc
{
    readonly World _world;
    // Per method: the first direct reason of each kind, and its callees.
    readonly Dictionary<MethodRef, Direct> _direct = new();

    // What a method does itself, and what it calls; on a throw's path, only
    // for waits.
    sealed class Direct
    {
        public string Alloc, Wait, Unseen, ThrowUnseen, ThrowAlloc;
        // A static constructor, or [AllocatesOnce]: what it allocates, and
        // what reaches it, allocates on the first use only.
        public bool Once;
        public List<MethodRef> Callees = new(), ThrowCallees = new();
        // For the SDK's summary: static members called on a type parameter
        // (FromRaw), which a program's own type argument implements.
        public HashSet<string> TypeParameterMembers;
    }
    // Per method and kind: why (a direct reason, or the callee that does it).
    readonly Dictionary<MethodRef, (string Why, MethodRef? Via)> _allocates = new(), _waits = new();
    // The allocations on every call: not in a static constructor or an
    // [AllocatesOnce] method, nor what they call, which is taken on trust;
    // but a delegate or virtual call in one still counts (it may run code
    // that allocates each time).
    readonly Dictionary<MethodRef, (string Why, MethodRef? Via)> _allocatesEach = new();

    static readonly HashSet<string> Allocators = new(StringComparer.Ordinal)
    {
        "malloc", "calloc", "realloc", "strdup", "strndup", "mmap", "free", "posix_memalign", "aligned_alloc",
        // Windows' heaps, which take the process heap's lock as malloc does.
        "HeapAlloc", "HeapReAlloc", "HeapFree", "RtlAllocateHeap", "RtlReAllocateHeap", "RtlFreeHeap",
        "LocalAlloc", "LocalReAlloc", "LocalFree", "GlobalAlloc", "GlobalReAlloc", "GlobalFree",
        "CoTaskMemAlloc", "CoTaskMemRealloc", "CoTaskMemFree", "SysAllocString", "SysAllocStringLen",
        "SysAllocStringByteLen", "SysReAllocString", "SysReAllocStringLen", "SysFreeString",
        "_aligned_malloc", "_aligned_realloc", "_aligned_free", "_aligned_offset_malloc", "_aligned_offset_realloc",
    };
    static readonly HashSet<string> Waits = new(StringComparer.Ordinal)
    {
        "Monitor::Enter", "Monitor::TryEnter", "Monitor::Wait", "Monitor::ReliableEnter",
        "Lock::Enter", "Lock::EnterScope", "Lock::TryEnter",
        "SemaphoreSlim::Wait", "SemaphoreSlim::WaitAsync",
        "Thread::Sleep", "Thread::Join", "WaitHandle::WaitOne", "ManualResetEventSlim::Wait",
        "SpinWait::SpinUntil", "Task::Wait", "Task`1::get_Result",
        "LockOwner::Enter", "LockOwner::WaitATurn", "MonitorTable::Enter",
    };
    // Native functions that block (by import name).
    static readonly HashSet<string> NativeWaits = new(StringComparer.Ordinal)
    {
        "pthread_mutex_lock", "pthread_cond_wait", "pthread_cond_timedwait", "pthread_join",
        "pthread_rwlock_rdlock", "pthread_rwlock_wrlock", "sem_wait", "sem_timedwait",
        "usleep", "nanosleep", "sleep", "poll", "ppoll", "select", "epoll_wait", "kevent", "futex",
        "Sleep", "SleepEx", "WaitForSingleObject", "WaitForSingleObjectEx", "WaitForMultipleObjects",
        "EnterCriticalSection", "AcquireSRWLockExclusive", "AcquireSRWLockShared",
        "SleepConditionVariableSRW", "SleepConditionVariableCS", "WaitOnAddress",
        "ZeroFiberSwitch",
    };

    // Whether a throw's path counts what it allocates, or code it can't
    // see, as a wait. The check does; the SDK's summary (ZERO027) doesn't:
    // lib/'s argument checks (`throw new ArgumentException`) would make
    // nearly every method of it "may wait". (A failed bounds or null check
    // isn't such a path: see ThrowHelpers::Fail below.)
    readonly bool _strictThrows;

    // Whether every type a type parameter can be is in the analyzed
    // assemblies: true when checking zerocore and lib/ themselves; not for
    // the SDK's summary, where a program's own type can be the type
    // argument, with implementations of its own.
    readonly bool _closedWorld;

    public NoAlloc(World world, bool strictThrows = true, bool closedWorld = true)
    {
        _world = world;
        _strictThrows = strictThrows;
        _closedWorld = closedWorld;
    }

    void ScanMethods()
    {
        foreach (Module m in _world.Modules)
            foreach (MethodDefinitionHandle h in m.Reader.MethodDefinitions)
                _direct[new MethodRef(m, h)] = Scan(m, h);
    }

    void Analyze()
    {
        ScanMethods();
        Close(_allocates, d => d.Alloc ?? d.Unseen, throws: false);
        Close(_allocatesEach, d => d.Once ? d.Unseen : d.Alloc ?? d.Unseen, throws: false, takes: d => !d.Once);
        Close(_waits, d => d.Wait ?? d.Unseen ?? (_strictThrows ? d.ThrowUnseen ?? d.ThrowAlloc : null), throws: true);
    }

    public SortedSet<string> Run()
    {
        Analyze();

        var found = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var (root, (noAlloc, noLock)) in Roots())
        {
            string name = root.Module.MethodName(root.Handle);
            if (noAlloc && _allocatesEach.ContainsKey(root))
                found.Add($"{name}: allocates: {Chain(_allocatesEach, root)}");
            else if (noAlloc && _allocates.ContainsKey(root))
                found.Add($"{name}: allocates on its first use: {Chain(_allocates, root)}");
            if (noLock && _waits.ContainsKey(root))
                found.Add($"{name}: may wait: {Chain(_waits, root)}");
        }
        return found;
    }

    // Whether box of this type keeps the reference it has: a type parameter
    // with the class constraint, or one constrained to a class.
    bool BoxesReference(Module m, MethodDefinitionHandle h, int token)
    {
        EntityHandle handle = MetadataTokens.EntityHandle(token);
        if (handle.Kind != HandleKind.TypeSpecification)
            return false;
        MetadataReader r = m.Reader;
        BlobReader blob = r.GetBlobReader(r.GetTypeSpecification((TypeSpecificationHandle)handle).Signature);
        SignatureTypeCode code = blob.ReadSignatureTypeCode();
        if (code is not (SignatureTypeCode.GenericTypeParameter or SignatureTypeCode.GenericMethodParameter))
            return false;
        int number = blob.ReadCompressedInteger();
        MethodDefinition method = r.GetMethodDefinition(h);
        GenericParameterHandleCollection parameters = code == SignatureTypeCode.GenericMethodParameter
            ? method.GetGenericParameters()
            : r.GetTypeDefinition(method.GetDeclaringType()).GetGenericParameters();
        if (number >= parameters.Count)
            return false;
        GenericParameter parameter = r.GetGenericParameter(parameters[number]);
        if ((parameter.Attributes & GenericParameterAttributes.ReferenceTypeConstraint) != 0)
            return true;
        if ((parameter.Attributes & GenericParameterAttributes.NotNullableValueTypeConstraint) != 0)
            return false;
        foreach (GenericParameterConstraintHandle c in parameter.GetConstraints())
            if (IsClass(m, r.GetGenericParameterConstraint(c).Type) == true)
                return true;
        return false;
    }

    // Whether a type is a class (not an interface, a struct, an enum,
    // System.ValueType or System.Enum), from its definition in any module;
    // null when it is neither found nor a plain definition or reference.
    bool? IsClass(Module m, EntityHandle type)
    {
        if (type.Kind is not (HandleKind.TypeDefinition or HandleKind.TypeReference))
            return null;
        string name = m.TypeName(type);
        Module owner = m;
        TypeDefinitionHandle handle;
        if (type.Kind == HandleKind.TypeDefinition)
            handle = (TypeDefinitionHandle)type;
        else if (_world.Type(name) is var (tm, th))
            (owner, handle) = (tm, th);
        else
            return null;
        if (name is "System.ValueType" or "System.Enum")
            return false;
        TypeDefinition definition = owner.Reader.GetTypeDefinition(handle);
        if ((definition.Attributes & TypeAttributes.Interface) != 0)
            return false;
        if (definition.BaseType.IsNil)
            return name == "System.Object";
        return owner.TypeName(definition.BaseType) is not ("System.ValueType" or "System.Enum");
    }

    // Whether a type is a struct or an enum, from its definition in any
    // module; false when not found (not proven).
    bool IsValueType(Module m, EntityHandle type)
    {
        if (type.Kind is not (HandleKind.TypeDefinition or HandleKind.TypeReference))
            return false;
        string name = m.TypeName(type);
        Module owner = m;
        TypeDefinitionHandle handle;
        if (type.Kind == HandleKind.TypeDefinition)
            handle = (TypeDefinitionHandle)type;
        else if (_world.Type(name) is var (tm, th))
            (owner, handle) = (tm, th);
        else
            return false;
        if (name is "System.ValueType" or "System.Enum")
            return false;
        TypeDefinition definition = owner.Reader.GetTypeDefinition(handle);
        return (definition.Attributes & TypeAttributes.Interface) == 0 && !definition.BaseType.IsNil
            && owner.TypeName(definition.BaseType) is "System.ValueType" or "System.Enum";
    }

    // A fixed point: a method does it if it does directly, or a callee does.
    void Close(Dictionary<MethodRef, (string Why, MethodRef? Via)> does, Func<Direct, string> direct, bool throws, Func<Direct, bool> takes = null)
    {
        foreach (var (m, d) in _direct)
            if (direct(d) is { } why)
                does[m] = (why, null);
        for (bool changed = true; changed;)
        {
            changed = false;
            foreach (var (m, d) in _direct)
            {
                if (does.ContainsKey(m) || takes is not null && !takes(d))
                    continue;
                foreach (MethodRef callee in throws ? d.Callees.Concat(d.ThrowCallees) : d.Callees)
                    if (does.ContainsKey(callee) || (throws && _strictThrows && d.ThrowCallees.Contains(callee) && _allocates.ContainsKey(callee)))
                    {
                        does[m] = (null, callee);
                        changed = true;
                        break;
                    }
            }
        }
    }

    // B::g -> C::h: new Foo
    string Chain(Dictionary<MethodRef, (string Why, MethodRef? Via)> does, MethodRef from)
    {
        var path = new List<string>();
        var seen = new HashSet<MethodRef>();
        MethodRef at = from;
        // A wait's chain may go on into what a throw's path allocates.
        while (seen.Add(at) && (does.TryGetValue(at, out var step) || _allocates.TryGetValue(at, out step)))
        {
            if (step.Why is not null)
                return path.Count == 0 ? step.Why : string.Join(" -> ", path) + ": " + step.Why;
            at = step.Via.Value;
            path.Add(at.Module.MethodName(at.Handle));
        }
        return string.Join(" -> ", path);
    }

    // Methods marked [NoAlloc] or [NoLock], and lib's interrupt handlers
    // (both): an ldftn shortly before a call to Interrupts.Attach or
    // Board.StartTicks.
    Dictionary<MethodRef, (bool NoAlloc, bool NoLock)> Roots()
    {
        var roots = new Dictionary<MethodRef, (bool NoAlloc, bool NoLock)>();
        // A handler marked with one attribute is still checked for both.
        void Add(MethodRef root, bool noAlloc, bool noLock)
            => roots[root] = roots.TryGetValue(root, out var had) ? (had.NoAlloc | noAlloc, had.NoLock | noLock) : (noAlloc, noLock);
        foreach (Module m in _world.Modules)
            foreach (MethodDefinitionHandle h in m.Reader.MethodDefinitions)
            {
                bool noAlloc = m.HasAttribute(h, "NoAllocAttribute"), noLock = m.HasAttribute(h, "NoLockAttribute");
                if (noAlloc || noLock)
                    Add(new MethodRef(m, h), noAlloc, noLock);
                Instruction[] il = m.Body(h);
                if (il is null)
                    continue;
                for (int n = 0; n < il.Length; n++)
                {
                    if (il[n].Op != 0xFE06) // ldftn
                        continue;
                    // The handler may be another analyzed assembly's (a
                    // MemberRef): resolved as a call to it would be.
                    List<MethodRef> targets = m.ResolveCallee(il[n].Token).Targets;
                    for (int k = n + 1; k < il.Length && k <= n + 4; k++)
                        if (il[k].Op is 0x28 or 0x6F && m.ResolveCallee(il[k].Token).Name is "Interrupts::Attach" or "Board::StartTicks")
                        {
                            foreach (MethodRef target in targets)
                                Add(target, true, true);
                            break;
                        }
                }
            }
        return roots;
    }

    Direct Scan(Module m, MethodDefinitionHandle h, bool intComparisons = false)
    {
        var d = new Direct();
        Instruction[] il = m.Body(h);
        MethodDefinition method = m.Reader.GetMethodDefinition(h);
        if (il is null)
        {
            // A P/Invoke: malloc and its kind allocate; the waits wait.
            if ((method.Attributes & MethodAttributes.PinvokeImpl) != 0)
            {
                string entry = m.Reader.GetString(method.GetImport().Name);
                if (entry.Length == 0)
                    entry = m.Reader.GetString(method.Name);
                if (Allocators.Contains(entry))
                    d.Alloc = entry;
                if (NativeWaits.Contains(entry))
                    d.Wait = entry;
            }
            return d;
        }
        bool isCctor = m.Reader.GetString(method.Name) == ".cctor";
        d.Once = isCctor || m.HasAttribute(h, "AllocatesOnceAttribute");
        TypeDefinitionHandle own = method.GetDeclaringType();
        bool[] throwPaths = Module.ThrowPaths(il, n => il[n].Op is 0x7A or 0xFE1A
            || il[n].Op is 0x28 or 0x6F && m.ResolveCallee(il[n].Token) is { Targets.Count: > 0 } c && c.Targets.All(t => t.Module.NeverReturns(t.Handle)),
            m.BodyBlock(h).ExceptionRegions
                .Where(r => r.Kind is ExceptionRegionKind.Catch or ExceptionRegionKind.Filter)
                .Select(r => (r.TryOffset, r.TryOffset + r.TryLength)).ToList());
        for (int n = 0; n < il.Length; n++)
        {
            Instruction i = il[n];
            bool throws = throwPaths[n];
            switch (i.Op)
            {
                case 0x8D: // newarr
                    if (throws)
                        d.ThrowAlloc ??= $"new {m.TypeName(MetadataTokens.EntityHandle(i.Token))}[] on a throw's path (malloc may wait for a lock)";
                    else
                        d.Alloc ??= $"new {m.TypeName(MetadataTokens.EntityHandle(i.Token))}[]";
                    continue;
                case 0x8C: // box
                    // Compared with null and dropped (`default(T) == null`):
                    // the compilers never make that box.
                    if (n + 1 < il.Length && (il[n + 1].Op is 0x2C or 0x2D or 0x39 or 0x3A
                        || il[n + 1].Op == 0x14 && n + 2 < il.Length && il[n + 2].Op is 0xFE01 or 0xFE03 or 0x3B or 0x40 or 0x2E or 0x33))
                        continue;
                    // Unboxed straight back, or tested and dropped
                    // (`default(T) is int`: isinst, then only a branch or a
                    // compare with null): the compiler folds the box away.
                    // Not `value is IFormattable f`, which keeps the box.
                    // unbox.any only to the boxed type or a value type: to
                    // a class, an interface, System.ValueType or System.Enum
                    // it is castclass and keeps the box (`(T)(object)x` with
                    // T object, `(IComparable)(object)x`).
                    bool Unboxes(Instruction unbox) => unbox.Op == 0xA5
                        && (unbox.Token == i.Token || IsValueType(m, MetadataTokens.EntityHandle(unbox.Token)));
                    if (n + 1 < il.Length && (Unboxes(il[n + 1])
                        || il[n + 1].Op == 0x75 && n + 2 < il.Length && (il[n + 2].Op is 0x2C or 0x2D or 0x39 or 0x3A
                            || Unboxes(il[n + 2])
                            || il[n + 2].Op == 0x14 && n + 3 < il.Length && il[n + 3].Op is 0xFE01 or 0xFE03)))
                        continue;
                    // A type parameter that is always a class (`where T :
                    // class`): C# boxes it before a call on it, and boxing a
                    // reference is the reference.
                    if (BoxesReference(m, h, i.Token))
                        continue;
                    if (throws)
                        d.ThrowAlloc ??= $"box {m.TypeName(MetadataTokens.EntityHandle(i.Token))} on a throw's path (malloc may wait for a lock)";
                    else
                        d.Alloc ??= $"box {m.TypeName(MetadataTokens.EntityHandle(i.Token))}";
                    continue;
                case 0x29: // calli
                {
                    // SignalChain.PassOn calls the handler there was before
                    // for this signal: the system's, the program's or
                    // zerocore's Faults.OnSignal (checked itself), which the
                    // system would have run in the signal anyway. Not a
                    // reason here: as a method keeps one report of each
                    // kind, an allowed line for it would hide everything
                    // else a handler that passes faults on does.
                    if (m.MethodName(h) == "System.Runtime.SignalChain::PassOn")
                        continue;
                    // ThrowHelpers.Fail calls CatchFrames.Fail, which makes
                    // the exception for a failed check (an index out of
                    // range, a null). In a handler it uses reserved space
                    // for an interrupt's own Catch.Run or returns for
                    // FailFast. Neither path allocates or waits (#450, #512).
                    // "A handler" there is an interrupt's or a fault
                    // signal's: every handler lib/ and zerocore set. A
                    // program's own handler for another signal isn't one,
                    // and this misses its failed checks (lib/NoAlloc.cs
                    // says so).
                    if (m.MethodName(h) == "Internal.Runtime.CompilerHelpers.ThrowHelpers::Fail")
                        continue;
                    Callee hook = m.HookCallee(il, n);
                    if (hook is null)
                        d.Unseen ??= "calls a function pointer, code the check can't see";
                    else
                        d.Callees.AddRange(hook.Targets);
                    continue;
                }
                case 0x7E or 0x7F or 0x80: // ldsfld, ldsflda, stsfld
                    if (StaticConstructor(m, MetadataTokens.EntityHandle(i.Token)) is { } fieldCctor && !(isCctor && fieldCctor.Module == m && OwnType(fieldCctor, own)))
                        d.Callees.Add(fieldCctor);
                    continue;
                case 0x28 or 0x6F or 0x73: // call, callvirt, newobj
                    break;
                default:
                    continue;
            }
            Callee callee = m.ResolveCallee(i.Token);
            bool throwPath = throws;
            List<MethodRef> callees = throwPath ? d.ThrowCallees : d.Callees;
            string name = callee.Name;
            // An exception only disposes enumerators registered by the
            // surrounding loops. Their ordinary finally blocks already
            // account for those same Dispose calls. Attributing them to
            // Jump would charge every possible throw for an unknown call.
            if (m.MethodName(h) == "System.Runtime.CatchFrames::Jump" &&
                name == "Enumeration::Unwind")
                continue;
            if (Waits.Contains(name))
                d.Wait ??= name;
            if (i.Op is 0x28 or 0x6F && IsSpinLock(m, il, n, name))
                d.Wait ??= $"spins on a lock ({m.MethodName(h)} loops back to {name})";
            if (i.Op == 0x73 && !IsValueType(m, callee))
            {
                if (throwPath)
                    d.ThrowAlloc ??= $"new {name.Split("::")[0]} on a throw's path (malloc may wait for a lock)";
                else
                    d.Alloc ??= $"new {name.Split("::")[0]}";
            }
            // zerocore's allocator entries allocate, and that is all they
            // are counted for: not followed into the allocator a program
            // set, which a throw's path may use.
            if (name.StartsWith("RuntimeExports::RhpNew", StringComparison.Ordinal) || name.StartsWith("RuntimeExports::NewArray", StringComparison.Ordinal))
            {
                if (throwPath)
                    d.ThrowAlloc ??= name + " on a throw's path (malloc may wait for a lock)";
                else
                    d.Alloc ??= name;
                continue;
            }
            // A static method or a new object: its type's static constructor.
            if (i.Op != 0x6F)
                foreach (MethodRef t in callee.Targets)
                    if ((i.Op == 0x73 || (t.Module.Reader.GetMethodDefinition(t.Handle).Attributes & MethodAttributes.Static) != 0)
                        && Cctor(t.Module, t.Module.Reader.GetMethodDefinition(t.Handle).GetDeclaringType()) is { } cctor
                        && !(isCctor && cctor.Module == m && OwnType(cctor, own)))
                        callees.Add(cctor);
            int constrained = n > 0 && il[n - 1].Op == 0xFE16 ? il[n - 1].Token : 0;
            if (m.DirectReason(i.Op, callee, constrained) is { } why)
            {
                if (intComparisons && IntComparison(m.MethodName(h), name) is { } target)
                {
                    callees.Add(target);
                    continue;
                }
                // A type parameter's static interface member (a register's
                // FromRaw): one of the analyzed assemblies' implementations.
                // In the SDK's summary, a program's own type can be the type
                // argument too: the member's name goes in the summary, and
                // the SDK follows the program's implementation.
                bool onTypeParameter = constrained != 0 && m.IsGenericParameter(constrained);
                List<MethodRef> implementations = onTypeParameter ? Implementations(callee) : null;
                if (onTypeParameter && !_closedWorld)
                    (d.TypeParameterMembers ??= new()).Add(callee.Name[(callee.Name.LastIndexOf("::", StringComparison.Ordinal) + 2)..]);
                if (implementations is { Count: > 0 })
                    callees.AddRange(implementations);
                else if (onTypeParameter && !_closedWorld)
                {
                    // the program's own implementation: the SDK's to follow
                }
                else if (throwPath)
                    d.ThrowUnseen ??= "calls " + why + ", code the check can't see";
                else
                    d.Unseen ??= "calls " + why + ", code the check can't see";
                continue;
            }
            callees.AddRange(callee.Targets);
        }
        return d;
    }

    static bool OwnType(MethodRef cctor, TypeDefinitionHandle own)
        => cctor.Module.Reader.GetMethodDefinition(cctor.Handle).GetDeclaringType() == own;

    // A spin lock: Interlocked.CompareExchange(ref x, _, 0) with a branch
    // back to before it within the next few instructions.
    static bool IsSpinLock(Module m, Instruction[] il, int n, string name)
    {
        if (name != "Interlocked::CompareExchange" || n == 0 || !(il[n - 1].Op == 0x16 || (il[n - 1].Op == 0x6A && n > 1 && il[n - 2].Op == 0x16)))
            return false; // the comparand isn't 0 (ldc.i4.0, or ldc.i4.0 conv.i8)
        for (int k = n + 1; k < il.Length && k <= n + 6; k++)
            if (il[k].Op is (>= 0x2B and <= 0x44) && il[k].Operand <= il[n].Offset)
                return true;
        return false;
    }

    // The static constructor a static field's use may run.
    MethodRef? StaticConstructor(Module m, EntityHandle field)
    {
        MetadataReader r = m.Reader;
        if (field.Kind == HandleKind.FieldDefinition)
            return Cctor(m, r.GetFieldDefinition((FieldDefinitionHandle)field).GetDeclaringType());
        if (field.Kind == HandleKind.MemberReference && _world.Type(m.TypeName(r.GetMemberReference((MemberReferenceHandle)field).Parent)) is var (tm, th))
            return Cctor(tm, th);
        return null;
    }

    static MethodRef? Cctor(Module m, TypeDefinitionHandle type)
    {
        foreach (MethodDefinitionHandle mh in m.Reader.GetTypeDefinition(type).GetMethods())
            if (m.Reader.GetString(m.Reader.GetMethodDefinition(mh).Name) == ".cctor")
                return new MethodRef(m, mh);
        return null;
    }

    readonly Dictionary<string, List<MethodRef>> _implementations = new(StringComparer.Ordinal);

    // The static methods implementing an interface's static member, by name:
    // in each type that implements the interface, the method of that name
    // (or the explicit one, Interface<T>.Name).
    List<MethodRef> Implementations(Callee member)
    {
        if (_implementations.TryGetValue(member.Name, out var found))
            return found;
        found = new List<MethodRef>();
        string[] parts = member.Name.Split("::");
        string iface = parts[0], name = parts[1];
        string ifaceShort = iface.Split('`')[0].Split('.')[^1];
        foreach (Module m in _world.Modules)
            foreach (TypeDefinitionHandle th in m.Reader.TypeDefinitions)
            {
                TypeDefinition type = m.Reader.GetTypeDefinition(th);
                bool implements = false;
                foreach (InterfaceImplementationHandle ih in type.GetInterfaceImplementations())
                {
                    string implemented = m.TypeName(m.Reader.GetInterfaceImplementation(ih).Interface);
                    if (implemented.Split('<')[0].Split('`')[0].Split('.')[^1] == ifaceShort)
                        implements = true;
                }
                if (!implements)
                    continue;
                foreach (MethodDefinitionHandle mh in type.GetMethods())
                {
                    string method = m.Reader.GetString(m.Reader.GetMethodDefinition(mh).Name);
                    if (method == name || method.EndsWith("." + name, StringComparison.Ordinal))
                        found.Add(new MethodRef(m, mh));
                }
            }
        _implementations[member.Name] = found;
        return found;
    }

    // Whether a constructor is a value type's (newobj of a struct allocates nothing).
    static bool IsValueType(Module m, Callee ctor)
    {
        foreach (MethodRef t in ctor.Targets)
        {
            MetadataReader r = t.Module.Reader;
            TypeDefinition type = r.GetTypeDefinition(r.GetMethodDefinition(t.Handle).GetDeclaringType());
            if (type.BaseType.IsNil)
                return false;
            string baseName = t.Module.TypeName(type.BaseType);
            return baseName is "System.ValueType" or "System.Enum";
        }
        return false;
    }
}
