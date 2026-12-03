// Finds instance fields that zerocore and lib/ fill with a new object after
// the object was made: a cache filled on first use, or an array replaced by
// a bigger one. The instance version of the static check in Program.cs.
//
// Why: inside an object scope (lib/Arena.cs: AllocateObjectsHere,
// OpenObjectScope) every `new` goes to the scope's arena. An object made
// outside the scope (a certificate, a socket, a heap collection) that makes
// something the first time it is used inside one, and keeps it in a field,
// is left pointing at memory the scope frees when it ends:
//
//   var cert = ...;                       // on the heap, lives for good
//   using (arena.AllocateObjectsHere())
//       cert.GetRSAPublicKey();           // _rsa = RSA.Create(): in the arena
//   cert.GetRSAPublicKey();               // _rsa points at freed memory
//
// The fix is to make the object where its owner lives: in the constructor,
// or under the owner's home allocator (CollectionMemory.NewArray: the
// allocator noted when the owner was made, zerocore/System/Collections/
// Generic/CollectionMemory.cs), or under ObjectAllocator.Lasting() when the
// owner lives for good.
//
// The rule, on each `stfld` (and stind.ref or stobj through `ldflda`,
// Interlocked.Exchange/CompareExchange, Volatile.Write, an `out` argument)
// in an instance method:
//
//   receiver  `this`; a struct kept inline in it (`_s.f = new X()`, reported
//             as _s.f); or, in an async method's or iterator's state machine
//             or a lambda's display class, the captured `this` (<>4__this),
//             reported under the method it was made for (Socket::ConnectAsync)
//   field     an instance field that can hold a reference, of this assembly
//             or of a base type in the other one read
//   value     newobj of a class, newarr, box, a struct made around a new
//             object (new Memory<byte>(new byte[n])), what a call returned
//             that may be an object (a class, an array, a string, a type
//             parameter: Func<T>.Invoke in a Lazy<object>), or what a call
//             left in a local passed by ref or out
//   method    not a constructor or the creation path (private and assembly
//             methods of the type only constructors call)
//
// Not reported: an object made while a `using (ObjectAllocator.Lasting())`
// or `using (home.Enter())` scope is open (CollectionHome: the owner's home
// allocator), or by a method that opens one (CollectionMemory.NewArray), or
// in a private method only called inside one; property reads (get_*);
// arguments as passed in, null, string literals, values loaded from fields;
// what a method that only returns one of its arguments or `this` returns
// (DateTimeFormatInfo.Text, StringBuilder.Append), which is the caller's.
// ObjectAllocator.Set is no evidence: it also opens arena scopes.
//
//   List.Capacity = n   _items = CollectionMemory.NewArray(n, _home)  fine
//   BitArray.Length = n m_array = new int[count]                      reported
//   cert.Subject        _subject ??= DistinguishedName.Format(...)    reported
//
// The check follows values through the evaluation stack, the locals and
// the parameters within one method, over its basic blocks until nothing
// changes: where two ways meet (`v = b ? new X() : null`), a new object from
// either one is kept. A state machine's fields hold its locals between
// MoveNext calls: one that is ever given a new object is taken to hold it.
// It doesn't follow calls otherwise, so a call result may be an object that
// already existed. It can't tell an owner that lives for one call from one
// that lives for good: allowed-fields.txt says which, one line each, with
// the reason after " # ".

using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

sealed partial class Module
{
    // What a stack slot, a local or a parameter holds, as far as the check
    // knows. Machine: a state machine's or a display class's own `this`,
    // whose <>4__this field is the owner's `this`.
    enum Kind { Other, This, Machine, Arg, Null, Str, New, Call, Routed, Load, FieldAddr, LocalAddr }

    readonly record struct Val(Kind Kind, string What = null, int Token = 0, bool OnThis = false);

    static bool Fresh(Val v) => v.Kind is Kind.New or Kind.Call;

    // The shape of a parameter or return type: an object (a class, an array,
    // a string, a type parameter, which may be any of those), something
    // else, or a ref to either.
    enum Shape : byte { Value, Object, RefObject, RefValue }

    sealed class Shapes : ISignatureTypeProvider<Shape, object>
    {
        public static readonly Shapes Instance = new();
        public Shape GetPrimitiveType(PrimitiveTypeCode code) => code is PrimitiveTypeCode.String or PrimitiveTypeCode.Object ? Shape.Object : Shape.Value;
        public Shape GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => rawTypeKind == 0x12 ? Shape.Object : Shape.Value;
        public Shape GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) => rawTypeKind == 0x12 ? Shape.Object : Shape.Value;
        public Shape GetTypeFromSpecification(MetadataReader reader, object context, TypeSpecificationHandle handle, byte rawTypeKind) => rawTypeKind == 0x12 ? Shape.Object : Shape.Value;
        public Shape GetSZArrayType(Shape element) => Shape.Object;
        public Shape GetArrayType(Shape element, ArrayShape shape) => Shape.Object;
        public Shape GetByReferenceType(Shape element) => element == Shape.Object ? Shape.RefObject : Shape.RefValue;
        public Shape GetPointerType(Shape element) => Shape.Value;
        public Shape GetFunctionPointerType(MethodSignature<Shape> signature) => Shape.Value;
        public Shape GetGenericInstantiation(Shape generic, ImmutableArray<Shape> arguments) => generic;
        public Shape GetGenericMethodParameter(object context, int index) => Shape.Object;
        public Shape GetGenericTypeParameter(object context, int index) => Shape.Object;
        public Shape GetModifiedType(Shape modifier, Shape unmodified, bool isRequired) => unmodified;
        public Shape GetPinnedType(Shape element) => element;
    }

    MethodSignature<Shape>? Signature(EntityHandle handle) => handle.Kind switch
    {
        HandleKind.MethodDefinition => Reader.GetMethodDefinition((MethodDefinitionHandle)handle).DecodeSignature(Shapes.Instance, null),
        HandleKind.MemberReference => Reader.GetMemberReference((MemberReferenceHandle)handle).DecodeMethodSignature(Shapes.Instance, null),
        HandleKind.MethodSpecification => Signature(Reader.GetMethodSpecification((MethodSpecificationHandle)handle).Method),
        HandleKind.StandaloneSignature => Reader.GetStandaloneSignature((StandaloneSignatureHandle)handle).DecodeMethodSignature(Shapes.Instance, null),
        _ => null,
    };

    // The type a method belongs to.
    EntityHandle MethodParent(EntityHandle handle) => handle.Kind switch
    {
        HandleKind.MethodDefinition => Reader.GetMethodDefinition((MethodDefinitionHandle)handle).GetDeclaringType(),
        HandleKind.MemberReference => Reader.GetMemberReference((MemberReferenceHandle)handle).Parent,
        HandleKind.MethodSpecification => MethodParent(Reader.GetMethodSpecification((MethodSpecificationHandle)handle).Method),
        _ => default,
    };

    readonly Dictionary<int, MethodDefinitionHandle> _definitions = new();

    // The method of this assembly a call token names: a definition, or a
    // member reference to a method of one of its generic types (List<T>.Add
    // called from inside the type is one), matched by name and signature.
    MethodDefinitionHandle Definition(int token)
    {
        if (_definitions.TryGetValue(token, out var known))
            return known;
        EntityHandle target = MetadataTokens.EntityHandle(token);
        if (target.Kind == HandleKind.MethodSpecification)
            target = Reader.GetMethodSpecification((MethodSpecificationHandle)target).Method;
        MethodDefinitionHandle result = default;
        if (target.Kind == HandleKind.MethodDefinition)
            result = (MethodDefinitionHandle)target;
        else if (target.Kind == HandleKind.MemberReference)
        {
            MemberReference r = Reader.GetMemberReference((MemberReferenceHandle)target);
            if (r.Parent.Kind == HandleKind.TypeSpecification)
            {
                BlobReader blob = Reader.GetBlobReader(Reader.GetTypeSpecification((TypeSpecificationHandle)r.Parent).Signature);
                if (blob.ReadSignatureTypeCode() == SignatureTypeCode.GenericTypeInstance)
                {
                    blob.ReadSignatureTypeCode();
                    EntityHandle generic = blob.ReadTypeHandle();
                    if (generic.Kind == HandleKind.TypeDefinition)
                    {
                        string name = Reader.GetString(r.Name);
                        byte[] signature = Reader.GetBlobBytes(r.Signature);
                        foreach (MethodDefinitionHandle mh in Reader.GetTypeDefinition((TypeDefinitionHandle)generic).GetMethods())
                        {
                            MethodDefinition m = Reader.GetMethodDefinition(mh);
                            if (Reader.GetString(m.Name) == name && Reader.GetBlobBytes(m.Signature).AsSpan().SequenceEqual(signature))
                                result = mh;
                        }
                    }
                }
            }
        }
        _definitions[token] = result;
        return result;
    }

    // ObjectAllocator.Lasting(), CollectionHome.Enter() and the sockets'
    // ObjectHome.Enter(): until the scope they return is disposed, new objects go for good or to the owner's
    // home. ObjectAllocator.Set isn't counted: it opens arena scopes too.
    bool Routes(Instruction i) => IsCall(i) && Method(i.Token) is
        ("System.Runtime.ObjectAllocator", "Lasting") or ("System.Collections.Generic.CollectionHome", "Enter")
        or ("System.Net.Sockets.ObjectHome", "Enter");

    bool EndsRouting(Instruction i) => IsCall(i) && Method(i.Token) is
        ("System.Runtime.ObjectAllocator/LastingScope", "Dispose") or ("System.Collections.Generic.CollectionHome/Scope", "Dispose")
        or ("System.Net.Sockets.ObjectHome/Scope", "Dispose");

    // A compiler-made type that holds a method's state: an async method's or
    // iterator's state machine (<M>d__N), or a lambda's display class
    // (<>c__DisplayClassN_M). Its stores belong to the method that made it.
    static bool IsMachine(string simpleName) =>
        simpleName.StartsWith('<') && (simpleName.Contains(">d__", StringComparison.Ordinal) || simpleName.StartsWith("<>c__DisplayClass", StringComparison.Ordinal));

    public void CheckFields(Dictionary<string, (Module, TypeDefinitionHandle)> types, SortedDictionary<string, string> found, HashSet<string> seen)
    {
        var bodies = new Dictionary<MethodDefinitionHandle, (List<Instruction> Il, ImmutableArray<ExceptionRegion> Regions)>();
        foreach (MethodDefinitionHandle mh in Reader.MethodDefinitions)
        {
            MethodDefinition method = Reader.GetMethodDefinition(mh);
            if (method.RelativeVirtualAddress != 0)
            {
                MethodBodyBlock body = _pe.GetMethodBody(method.RelativeVirtualAddress);
                bodies[mh] = (Decode(body.GetILBytes()), body.ExceptionRegions);
            }
        }

        // Who calls what (a delegate made from a method counts as a call).
        var callers = new Dictionary<MethodDefinitionHandle, List<MethodDefinitionHandle>>();
        var delegates = new HashSet<MethodDefinitionHandle>();
        var routing = new HashSet<MethodDefinitionHandle>();
        var creating = new HashSet<MethodDefinitionHandle>();
        foreach (var (mh, b) in bodies)
        {
            if (b.Il.Any(Routes))
                routing.Add(mh);
            if (Reader.GetString(Reader.GetMethodDefinition(mh).Name) == ".ctor")
                creating.Add(mh);
            foreach (Instruction i in b.Il)
            {
                if (!IsCall(i) && i.Op != 0xFE06 && i.Op != 0xFE07)
                    continue;
                MethodDefinitionHandle callee = Definition(i.Token);
                if (callee.IsNil)
                    continue;
                if (i.Op is 0xFE06 or 0xFE07)
                    delegates.Add(callee);
                if (!callers.TryGetValue(callee, out var list))
                    callers[callee] = list = new();
                list.Add(mh);
            }
        }
        // The creation path: constructors, then private and assembly instance
        // methods of the same type that only those call.
        Close(creating, callers, delegates, (caller, callee) =>
            creating.Contains(caller) && Reader.GetMethodDefinition(caller).GetDeclaringType() == Reader.GetMethodDefinition(callee).GetDeclaringType(), instanceOnly: true);

        // First pass: which calls happen inside a Lasting()/Enter() scope.
        // Private and assembly methods only called from inside one (or from
        // methods that are) run routed from their start: FindDaylightOnce.
        // Also which methods only ever return one of their arguments, or
        // `this`, or null: a call to one gives back the caller's own value.
        var routedSites = new Dictionary<MethodDefinitionHandle, List<(MethodDefinitionHandle Caller, bool Routed)>>();
        var identities = new Dictionary<MethodDefinitionHandle, int>();
        foreach (var (mh, b) in bodies)
        {
            var returned = new List<Val>();
            Walk(mh, b, routedStart: false, routing, types, routedSites, identities, returned);
            // `this` is argument 0 (StringBuilder.Append returns it).
            var args = returned.Where(v => v.Kind != Kind.Null).Select(v => v.Kind == Kind.This ? new Val(Kind.Arg, Token: 0) : v).ToList();
            if (args.Count > 0 && args.All(v => v.Kind == Kind.Arg && v.Token == args[0].Token))
                identities[mh] = args[0].Token;
        }
        var routedStart = new HashSet<MethodDefinitionHandle>();
        Close(routedStart, callers, delegates, (caller, callee) =>
            routedSites.TryGetValue(callee, out var sites) && sites.Where(s => s.Caller == caller).All(s => s.Routed || routedStart.Contains(caller)),
            instanceOnly: false);

        foreach (var (mh, b) in bodies)
        {
            MethodDefinition method = Reader.GetMethodDefinition(mh);
            if ((method.Attributes & System.Reflection.MethodAttributes.Static) != 0 || creating.Contains(mh))
                continue;
            var (where, _) = Where(mh);
            foreach (var (field, what) in Walk(mh, b, routedStart.Contains(mh), routing, types, null, identities))
            {
                string entry = $"{where} -> {field}";
                seen.Add(entry);
                found.TryAdd(entry, what);
            }
        }
    }

    // The method a store is reported under: the method itself, or, in a
    // state machine or display class, the method of the outer type that the
    // compiler made it for (<ConnectAsync>d__100 -> Socket::ConnectAsync).
    (string Where, bool Machine) Where(MethodDefinitionHandle mh)
    {
        MethodDefinition method = Reader.GetMethodDefinition(mh);
        TypeDefinitionHandle type = method.GetDeclaringType();
        TypeDefinition t = Reader.GetTypeDefinition(type);
        string simple = Reader.GetString(t.Name);
        if (!IsMachine(simple) || !t.IsNested)
            return (FullName(type) + "::" + Reader.GetString(method.Name), false);
        // The outer type: the first one up that isn't compiler-made.
        TypeDefinitionHandle outer = t.GetDeclaringType();
        while (Reader.GetTypeDefinition(outer).IsNested && Reader.GetString(Reader.GetTypeDefinition(outer).Name).StartsWith('<'))
            outer = Reader.GetTypeDefinition(outer).GetDeclaringType();
        string source = simple.StartsWith("<>c__DisplayClass", StringComparison.Ordinal) ? Reader.GetString(method.Name) : simple;
        int close = source.IndexOf('>');
        string name = source.StartsWith('<') && close > 1 ? source[1..close] : source;
        return (FullName(outer) + "::" + name, true);
    }

    // Adds, until nothing changes, the private and assembly methods that
    // aren't virtual (nothing outside can call them) and whose every caller
    // passes the test.
    void Close(HashSet<MethodDefinitionHandle> set, Dictionary<MethodDefinitionHandle, List<MethodDefinitionHandle>> callers,
        HashSet<MethodDefinitionHandle> delegates, Func<MethodDefinitionHandle, MethodDefinitionHandle, bool> callerOk, bool instanceOnly)
    {
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (var (callee, list) in callers)
            {
                if (set.Contains(callee) || delegates.Contains(callee))
                    continue;
                MethodDefinition def = Reader.GetMethodDefinition(callee);
                var access = def.Attributes & System.Reflection.MethodAttributes.MemberAccessMask;
                if ((def.Attributes & System.Reflection.MethodAttributes.Virtual) != 0
                    || (instanceOnly && (def.Attributes & System.Reflection.MethodAttributes.Static) != 0)
                    || (access != System.Reflection.MethodAttributes.Private && access != System.Reflection.MethodAttributes.Assembly))
                    continue;
                if (list.All(c => callerOk(c, callee)))
                {
                    set.Add(callee);
                    changed = true;
                }
            }
        }
    }

    // What the stack, the locals and the parameters hold where a block
    // starts, and how many Lasting()/Enter() scopes are open there.
    // Parameters are kept with the locals, at -(number + 1).
    sealed class State(List<Val> stack, Dictionary<int, Val> locals, int routing)
    {
        public readonly List<Val> Stack = stack;
        public readonly Dictionary<int, Val> Locals = locals;
        public int Routing = routing;

        // Two values reaching the same place: the same one, or a new object
        // from either side (the first by name, so the merge is stable), or
        // something unknown.
        static Val Join(Val a, Val b)
        {
            if (a == b)
                return a;
            if (Fresh(a) && Fresh(b))
                return string.CompareOrdinal(a.What, b.What) <= 0 ? a : b;
            if (Fresh(a))
                return a;
            if (Fresh(b))
                return b;
            return new Val(Kind.Other);
        }

        // Adds another way in; true if what the block starts from changed.
        // A slot set on one way only keeps what it holds there: on the other
        // it holds its starting value (null, or the argument passed).
        public bool Merge(List<Val> stack, Dictionary<int, Val> locals, int routing)
        {
            bool changed = false;
            if (routing < Routing)
            {
                Routing = routing;
                changed = true;
            }
            int depth = Math.Min(Stack.Count, stack.Count); // equal in valid IL
            if (Stack.Count != depth)
            {
                Stack.RemoveRange(depth, Stack.Count - depth);
                changed = true;
            }
            for (int k = 0; k < depth; k++)
            {
                Val v = Join(Stack[k], stack[k]);
                if (v != Stack[k])
                {
                    Stack[k] = v;
                    changed = true;
                }
            }
            foreach (var (slot, value) in locals)
            {
                Val v = Locals.TryGetValue(slot, out Val old) ? Join(old, value) : Join(new Val(Kind.Other), value);
                if (!Locals.TryGetValue(slot, out old) || v != old)
                {
                    Locals[slot] = v;
                    changed = true;
                }
            }
            foreach (int slot in Locals.Keys.ToList())
                if (!locals.ContainsKey(slot))
                {
                    Val v = Join(Locals[slot], new Val(Kind.Other));
                    if (v != Locals[slot])
                    {
                        Locals[slot] = v;
                        changed = true;
                    }
                }
            return changed;
        }
    }

    // Runs the method's IL and returns the new objects it stores in its
    // owner's fields: the field, and what made the object. With sites, also
    // notes for each call to a method of this assembly whether it is made
    // inside a Lasting()/Enter() scope.
    List<(string Field, string What)> Walk(MethodDefinitionHandle mh, (List<Instruction> Il, ImmutableArray<ExceptionRegion> Regions) body,
        bool routedStart, HashSet<MethodDefinitionHandle> routing, Dictionary<string, (Module, TypeDefinitionHandle)> types,
        Dictionary<MethodDefinitionHandle, List<(MethodDefinitionHandle, bool)>> sites,
        Dictionary<MethodDefinitionHandle, int> identities, List<Val> returned = null)
    {
        MethodDefinition method = Reader.GetMethodDefinition(mh);
        bool instance = (method.Attributes & System.Reflection.MethodAttributes.Static) == 0;
        bool machine = instance && Where(mh).Machine;
        Shape[] parameters = method.DecodeSignature(Shapes.Instance, null).ParameterTypes.ToArray();

        // A state machine's fields are the method's locals, kept between
        // MoveNext calls: one that ever holds a new object is taken to hold
        // it wherever it is read. Run until that set doesn't change.
        var machineFields = new Dictionary<int, Val>();
        var result = new List<(string, string)>();
        for (int round = 0; round < 10; round++)
        {
            int before = machineFields.Count;
            result = Run(body.Il, body.Regions, instance, machine, parameters, routedStart, routing, types, machineFields,
                round == 0 ? sites : null, mh, identities, round == 0 ? returned : null);
            if (machineFields.Count == before)
                break;
        }
        return result;
    }

    List<(string Field, string What)> Run(List<Instruction> il, ImmutableArray<ExceptionRegion> regions, bool instance, bool machine,
        Shape[] parameters, bool routedStart, HashSet<MethodDefinitionHandle> routing, Dictionary<string, (Module, TypeDefinitionHandle)> types,
        Dictionary<int, Val> machineFields, Dictionary<MethodDefinitionHandle, List<(MethodDefinitionHandle, bool)>> sites, MethodDefinitionHandle self,
        Dictionary<MethodDefinitionHandle, int> identities, List<Val> returned)
    {
        var result = new List<(string, string)>();
        var reported = new HashSet<string>();

        // A worklist over the basic blocks: each block starts from the merge
        // of the states on every edge into it, and is run again when that
        // merge changes. Merging keeps a new object that comes in from any
        // edge (`v = b ? new X() : null; _f = v;`), so the states only grow
        // and the walk ends.
        var index = new Dictionary<int, int>();
        for (int k = 0; k < il.Count; k++)
            index[il[k].Offset] = k;
        var leaders = new HashSet<int> { 0 };
        foreach (Instruction i in il)
        {
            if (i.Op is 0x2B or 0x38 or 0xDD or 0xDE or (>= 0x2C and <= 0x37) or (>= 0x39 and <= 0x44))
                leaders.Add(i.Next + i.Token);
            if (i.Targets != null)
                foreach (int t in i.Targets)
                    leaders.Add(t);
            if (i.Op is (>= 0x2B and <= 0x45) or 0x2A or 0x7A or 0xFE1A or 0xDC or 0xFE11 or 0xDD or 0xDE or 0x27)
                leaders.Add(i.Next);
        }
        var entry = new Dictionary<int, State>();
        var work = new Queue<int>();
        var queued = new HashSet<int>();
        var visits = new Dictionary<int, int>();
        void Enqueue(int offset)
        {
            if (index.ContainsKey(offset) && queued.Add(offset))
                work.Enqueue(offset);
        }
        void Flow(int offset, List<Val> stackIn, Dictionary<int, Val> localsIn, int routingIn)
        {
            if (!entry.TryGetValue(offset, out State known))
            {
                entry[offset] = new State(new List<Val>(stackIn), new Dictionary<int, Val>(localsIn), routingIn);
                Enqueue(offset);
            }
            else if (known.Merge(stackIn, localsIn, routingIn))
                Enqueue(offset);
        }
        foreach (ExceptionRegion region in regions)
        {
            leaders.Add(region.HandlerOffset);
            leaders.Add(region.TryOffset);
            if (region.Kind == ExceptionRegionKind.Filter)
                leaders.Add(region.FilterOffset);
        }
        Flow(0, [], new(), routedStart ? 1 : 0);
        // The finally blocks that end routing scopes, and how many each ends.
        var finallies = regions.Where(r => r.Kind == ExceptionRegionKind.Finally)
            .Select(r => (Region: r, Ends: il.Count(i => i.Offset >= r.HandlerOffset && i.Offset < r.HandlerOffset + r.HandlerLength && EndsRouting(i))))
            .Where(f => f.Ends > 0).ToList();

        List<Val> stack = null;
        Dictionary<int, Val> locals = null;
        int routed = 0;
        bool reachable = true;

        Val Pop() => stack.Count == 0 ? new Val(Kind.Other) : Pop1();
        Val Pop1()
        {
            Val v = stack[^1];
            stack.RemoveAt(stack.Count - 1);
            return v;
        }
        void PopN(int n) { for (int k = 0; k < n; k++) Pop(); }
        void Push(Val v) => stack.Add(v);
        void Branch(int target) => Flow(target, stack, locals, routed);
        // A handler can start from any point of its try block: what the
        // locals hold there flows into it.
        void IntoHandlers(int offset)
        {
            foreach (ExceptionRegion region in regions)
                if (offset >= region.TryOffset && offset < region.TryOffset + region.TryLength)
                {
                    bool takesException = region.Kind is ExceptionRegionKind.Catch or ExceptionRegionKind.Filter;
                    Flow(region.HandlerOffset, takesException ? [new Val(Kind.Other)] : [], locals, routed);
                    if (region.Kind == ExceptionRegionKind.Filter)
                        Flow(region.FilterOffset, [new Val(Kind.Other)], locals, routed);
                }
        }
        // A new object made here: from the owner's home or for good when a
        // Lasting()/Enter() scope is open.
        Val Made(Kind kind, string what) => routed > 0 ? new Val(Kind.Routed) : new Val(kind, what);

        void Report(int fieldToken, Val value, string suffix = "")
        {
            if (!Fresh(value))
                return;
            var field = Field(fieldToken, types, other: true);
            if (field is { Static: false, References: true } f && reported.Add($"{f.Owner}::{f.Name}{suffix}"))
                result.Add(($"{f.Owner}::{f.Name}{suffix}", value.What));
        }
        // A store into receiver's field: the owner's own, or one of a struct
        // kept inline in the owner (`_s.f = new X()`, reported as _s.f).
        void Store(Val receiver, int fieldToken, Val value)
        {
            if (receiver.Kind == Kind.This)
                Report(fieldToken, value);
            else if (receiver is { Kind: Kind.FieldAddr, OnThis: true })
            {
                var inner = Field(fieldToken, types, other: true);
                Report(receiver.Token, value, inner is { } f ? "." + f.Name : "");
            }
            else if (receiver.Kind == Kind.Machine && Fresh(value))
                machineFields.TryAdd(fieldToken, value);
        }

        while (work.Count > 0)
        {
            int start = work.Dequeue();
            queued.Remove(start);
            visits[start] = visits.GetValueOrDefault(start) + 1;
            if (visits[start] > 1000)
                throw new InvalidOperationException($"the field check didn't settle in {Where(self).Where} at IL_{start:x4}");
            State from = entry[start];
            stack = new List<Val>(from.Stack);
            locals = new Dictionary<int, Val>(from.Locals);
            routed = from.Routing;
            reachable = true;
            for (int n = index[start]; n < il.Count; n++)
            {
                Instruction i = il[n];
                if (n != index[start] && leaders.Contains(i.Offset))
                {
                    Branch(i.Offset); // falls through into the next block
                    break;
                }
                IntoHandlers(i.Offset);
                Step(i);
                if (!reachable)
                    break;
            }
        }
        return result;

        void Step(Instruction i)
        {
            int op = i.Op;
            switch (op)
            {
                case >= 0x02 and <= 0x05: Push(Arg(op - 0x02)); break;            // ldarg.0-3
                case 0x0E: case 0xFE09: Push(Arg(i.Token)); break;               // ldarg(.s)
                case 0x10: case 0xFE0B: locals[-(i.Token + 1)] = Pop(); break;   // starg
                case >= 0x06 and <= 0x09: Push(Local(op - 0x06)); break;          // ldloc.0-3
                case 0x11: case 0xFE0C: Push(Local(i.Token)); break;             // ldloc(.s)
                case >= 0x0A and <= 0x0D: locals[op - 0x0A] = Pop(); break;       // stloc.0-3
                case 0x13: case 0xFE0E: locals[i.Token] = Pop(); break;          // stloc(.s)
                case 0x0F: case 0xFE0A:                                            // ldarga
                    Push(new Val(Kind.LocalAddr, Token: -(i.Token + 1))); break;
                case 0x12: case 0xFE0D:                                            // ldloca
                    Push(new Val(Kind.LocalAddr, Token: i.Token)); break;
                case 0x14: Push(new Val(Kind.Null)); break;                      // ldnull
                case 0x72: Push(new Val(Kind.Str)); break;                       // ldstr
                case >= 0x15 and <= 0x23: Push(new Val(Kind.Other)); break;       // constants
                case 0x25: { Val v = Pop(); Push(v); Push(v); break; }           // dup
                case 0x26: Pop(); break;                                          // pop
                case 0x28: case 0x6F: case 0x29: case 0x73:                       // call, callvirt, calli, newobj
                {
                    EntityHandle target = MetadataTokens.EntityHandle(i.Token);
                    MethodSignature<Shape>? signature = Signature(target);
                    int count = signature?.ParameterTypes.Length ?? 0;
                    bool hasThis = signature?.Header.IsInstance ?? false;
                    if (op == 0x29)
                        Pop(); // the function pointer
                    var args = new List<Val>();
                    int take = count + (hasThis && op != 0x73 ? 1 : 0);
                    for (int k = 0; k < take; k++)
                        args.Insert(0, Pop());
                    MethodDefinitionHandle def = op == 0x29 ? default : Definition(i.Token);
                    if (sites != null && !def.IsNil)
                    {
                        if (!sites.TryGetValue(def, out var list))
                            sites[def] = list = new();
                        list.Add((self, routed > 0));
                    }
                    var (owner, name) = op == 0x29 ? ("?", "calli") : Method(i.Token);
                    if (op == 0x73)
                    {
                        EntityHandle parent = MethodParent(target);
                        bool valueType = IsValueType(parent, types, out _);
                        // A struct is new if it's made around a new object
                        // (new Memory<byte>(new byte[n])).
                        Val made = args.FirstOrDefault(Fresh);
                        Push(!valueType ? Made(Kind.New, "new " + ParentName(parent))
                            : Fresh(made) ? Made(Kind.New, "new " + ParentName(parent) + "(" + made.What + ")")
                            : new Val(Kind.Other));
                        break;
                    }
                    if (Routes(i))
                        routed++;
                    else if (EndsRouting(i) && routed > 0)
                        routed--;
                    bool callRoutes = !def.IsNil && routing.Contains(def);
                    // Writes through the address of one of this object's fields.
                    bool primitive = owner.StartsWith("System.Threading.Interlocked", StringComparison.Ordinal)
                        || owner.StartsWith("System.Threading.Volatile", StringComparison.Ordinal)
                        || owner == "System.Runtime.CompilerServices.Unsafe";
                    if ((owner, name) is ("System.Threading.Interlocked", "Exchange" or "CompareExchange")
                        or ("System.Threading.Volatile", "Write") && args.Count >= 2
                        && args[0] is { Kind: Kind.FieldAddr, OnThis: true } address)
                        Report(address.Token, args[1]);
                    // A local passed by ref or out to a call may come back
                    // holding a new object (TryCreate(key, out var item)).
                    int first = hasThis ? 1 : 0;
                    for (int k = 0; k < count && !primitive && signature is { } sig; k++)
                    {
                        if (sig.ParameterTypes[k] != Shape.RefObject || first + k >= args.Count)
                            continue;
                        Val a = args[first + k];
                        Val back = callRoutes ? new Val(Kind.Routed) : Made(Kind.Call, $"{owner}::{name} (out)");
                        if (a.Kind == Kind.LocalAddr)
                            locals[a.Token] = back;
                        else if (a is { Kind: Kind.FieldAddr, OnThis: true } && IsOut(def, k))
                            Report(a.Token, back);
                    }
                    if (!IsVoid(target) && !def.IsNil && identities.TryGetValue(def, out int same) && same < args.Count)
                    {
                        // A check that returns what it was given
                        // (DateTimeFormatInfo.Text): the caller's own value.
                        Push(args[same]);
                    }
                    else if (!IsVoid(target))
                    {
                        // What a call returns that may be an object: a new one,
                        // as far as the check knows, unless the callee routes
                        // its own allocations or it's a property read.
                        bool fresh = signature?.ReturnType == Shape.Object && !name.StartsWith("get_", StringComparison.Ordinal);
                        Push(callRoutes ? new Val(Kind.Routed) : fresh ? Made(Kind.Call, owner + "::" + name) : new Val(Kind.Other));
                    }
                    break;
                }
                case 0x2A:                                                         // ret
                    if (stack.Count > 0)
                        returned?.Add(stack[^1]);
                    stack.Clear(); reachable = false; break;
                case 0x7A: case 0xFE1A: case 0xDC: case 0xFE11:                  // throw, rethrow, endfinally, endfilter
                    stack.Clear(); reachable = false; break;
                case 0x27: stack.Clear(); reachable = false; break;              // jmp
                case 0x2B: case 0x38:                                             // br
                    Branch(i.Next + i.Token); reachable = false; break;
                case 0xDD: case 0xDE:                                             // leave
                    // Leaving a try block runs its finally: the Dispose of a
                    // `using (Lasting())` is there.
                    stack.Clear();
                    foreach (var (region, ends) in finallies)
                        if (i.Offset >= region.TryOffset && i.Offset < region.TryOffset + region.TryLength
                            && (i.Next + i.Token < region.TryOffset || i.Next + i.Token >= region.TryOffset + region.TryLength))
                            routed = Math.Max(0, routed - ends);
                    Branch(i.Next + i.Token); reachable = false; break;
                case 0x2C: case 0x2D: case 0x39: case 0x3A:                       // brfalse, brtrue
                    Pop(); Branch(i.Next + i.Token); break;
                case >= 0x2E and <= 0x37: case >= 0x3B and <= 0x44:              // compare and branch
                    PopN(2); Branch(i.Next + i.Token); break;
                case 0x45:                                                         // switch
                    Pop(); foreach (int t in i.Targets) Branch(t); break;
                case >= 0x46 and <= 0x50: case 0x71:                              // ldind, ldobj
                {
                    Val address = Pop();
                    Push(address.Kind == Kind.LocalAddr ? Local(address.Token) : new Val(Kind.Load));
                    break;
                }
                case 0x51:                                                         // stind.ref
                case 0x81:                                                         // stobj
                {
                    Val value = Pop();
                    Val address = Pop();
                    if (address is { Kind: Kind.FieldAddr, OnThis: true })
                        Report(address.Token, value);
                    else if (address.Kind == Kind.LocalAddr)
                        locals[address.Token] = value;
                    break;
                }
                case >= 0x52 and <= 0x57: case 0xDF: case 0x70: PopN(2); break;   // stind, cpobj
                case >= 0x58 and <= 0x64: case >= 0xD6 and <= 0xDB:             // binary arithmetic
                case >= 0xFE01 and <= 0xFE05:                                     // comparisons
                case 0x8F: case >= 0x90 and <= 0x9A: case 0xA3:                   // ldelema, ldelem
                    PopN(2); Push(new Val(op is 0x8F ? Kind.Other : Kind.Load)); break;
                case 0x65: case 0x66: case >= 0x67 and <= 0x6E: case 0x76:      // neg, not, conv
                case >= 0x82 and <= 0x8B: case >= 0xB3 and <= 0xBA:
                case 0xC2: case 0xC3: case 0xC6: case >= 0xD1 and <= 0xD5: case 0xE0:
                case 0x79: case 0x8E: case 0xFE0F: case 0xFE1D: case 0xFE07:     // unbox, ldlen, localloc, refanytype, ldvirtftn
                    Pop(); Push(new Val(Kind.Other)); break;
                case 0x74: case 0x75: case 0xA5: break;                           // castclass, isinst, unbox.any: same value
                case 0x7B:                                                         // ldfld
                {
                    Val receiver = Pop();
                    if (receiver.Kind == Kind.Machine)
                    {
                        var f = Field(i.Token, types);
                        Push(f is { Name: "<>4__this" } ? new Val(Kind.This)
                            : machineFields.TryGetValue(i.Token, out Val kept) ? kept : new Val(Kind.Load));
                    }
                    else
                        Push(new Val(Kind.Load));
                    break;
                }
                case 0x7C:                                                         // ldflda
                {
                    Val receiver = Pop();
                    Push(new Val(Kind.FieldAddr, Token: i.Token, OnThis: receiver.Kind == Kind.This));
                    break;
                }
                case 0x7D:                                                         // stfld
                {
                    Val value = Pop();
                    Val receiver = Pop();
                    Store(receiver, i.Token, value);
                    break;
                }
                case 0x7E: Push(new Val(Kind.Load)); break;                       // ldsfld
                case 0x7F: case 0xD0: case 0xFE06: case 0xFE00: case 0xFE1C:      // ldsflda, ldtoken, ldftn, arglist, sizeof
                    Push(new Val(Kind.Other)); break;
                case 0x80: Pop(); break;                                           // stsfld
                case 0x8C: Pop(); Push(Made(Kind.New, "box")); break;              // box
                case 0x8D: Pop(); Push(Made(Kind.New, "new array")); break;        // newarr
                case >= 0x9B and <= 0xA2: case 0xA4: PopN(3); break;              // stelem
                case 0xFE15:                                                       // initobj
                {
                    Val address = Pop();
                    if (address.Kind == Kind.LocalAddr)
                        locals[address.Token] = new Val(Kind.Other);
                    break;
                }
                case 0xFE17: case 0xFE18: PopN(3); break;                         // cpblk, initblk
                default: break;                                                    // nop, prefixes
            }
        }

        // `this` (a state machine's own, in one), or a parameter: one that
        // can hold an object was passed in, unless the method set it since.
        Val Arg(int n)
        {
            if (locals.TryGetValue(-(n + 1), out Val set))
                return set;
            if (instance && n == 0)
                return new Val(machine ? Kind.Machine : Kind.This);
            int p = instance ? n - 1 : n;
            return p >= 0 && p < parameters.Length && parameters[p] == Shape.Object ? new Val(Kind.Arg, Token: n) : new Val(Kind.Other);
        }
        Val Local(int n) => locals.TryGetValue(n, out Val v) ? v : new Val(Kind.Other);
    }

    bool IsVoid(EntityHandle target)
    {
        BlobHandle blob = target.Kind switch
        {
            HandleKind.MethodDefinition => Reader.GetMethodDefinition((MethodDefinitionHandle)target).Signature,
            HandleKind.MemberReference => Reader.GetMemberReference((MemberReferenceHandle)target).Signature,
            HandleKind.MethodSpecification => default,
            HandleKind.StandaloneSignature => Reader.GetStandaloneSignature((StandaloneSignatureHandle)target).Signature,
            _ => default,
        };
        if (target.Kind == HandleKind.MethodSpecification)
            return IsVoid(Reader.GetMethodSpecification((MethodSpecificationHandle)target).Method);
        if (blob.IsNil)
            return true;
        BlobReader r = Reader.GetBlobReader(blob);
        SignatureHeader header = r.ReadSignatureHeader();
        if (header.IsGeneric)
            r.ReadCompressedInteger();
        r.ReadCompressedInteger();
        var code = r.ReadSignatureTypeCode();
        while (code is SignatureTypeCode.RequiredModifier or SignatureTypeCode.OptionalModifier)
        {
            r.ReadTypeHandle();
            code = r.ReadSignatureTypeCode();
        }
        return code == SignatureTypeCode.Void;
    }

    // Whether parameter k of a method of this assembly is `out`.
    bool IsOut(MethodDefinitionHandle def, int k)
    {
        if (def.IsNil)
            return false;
        foreach (ParameterHandle ph in Reader.GetMethodDefinition(def).GetParameters())
        {
            Parameter p = Reader.GetParameter(ph);
            if (p.SequenceNumber == k + 1)
                return (p.Attributes & System.Reflection.ParameterAttributes.Out) != 0;
        }
        return false;
    }
}
