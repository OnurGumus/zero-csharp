// The IL reading the checks in scripts/ share (scripts/exclusivity,
// scripts/no-alloc, scripts/thread-capture): assemblies (Module), the
// methods a call may reach and their signatures (Callee), which methods may
// run code of the caller's, directly or through what they call
// (World.RunsCallerCode), decoded IL (Instruction), and an abstract run
// over every path of a method (IlFlow). Each check's check.sh copies this
// file next to its own.

// (Also compiled into the SDK's zero-bitcode, whose project has nullable on.)
#nullable disable

using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

// A method by module and handle.
readonly record struct MethodRef(Module Module, MethodDefinitionHandle Handle);

// What a call site calls: the definitions it may reach (an overload set when
// only the name and parameter count are known), its signature, and its name
// for reports.
sealed class Callee
{
    public string Name;
    public List<MethodRef> Targets = new();
    public bool HasThis;
    public int ParameterCount;
    public bool ReturnsValue;
    public bool ReturnsSpan;
    public bool ReturnsRef;
    public bool[] SpanByRef = Array.Empty<bool>(); // per parameter: a ref/out span
    public bool DeclaredOnSpan;                    // a member of Span<T> or ReadOnlySpan<T>
}

sealed class World
{
    public readonly List<Module> Modules;
    readonly Dictionary<string, (Module Module, TypeDefinitionHandle Handle)> _types = new(StringComparer.Ordinal);
    public readonly Dictionary<MethodRef, string> RunsCallerCode = new(); // why, for those that do

    public World(List<Module> modules)
    {
        Modules = modules;
        foreach (Module m in modules)
        {
            m.World = this;
            foreach (TypeDefinitionHandle h in m.Reader.TypeDefinitions)
                _types.TryAdd(m.FullName(h), (m, h));
        }
    }

    Dictionary<string, List<MethodRef>> _hooks;

    // Every static field any module stores to, by "Type::field", with the
    // methods stored in it; null when anything but ldftn of a method (or a
    // null pointer) is stored, its address is taken, or it is public or
    // protected, so a program could set it.
    public List<MethodRef> HookTargets(string field)
    {
        if (_hooks is null)
        {
            _hooks = new Dictionary<string, List<MethodRef>>(StringComparer.Ordinal);
            foreach (Module m in Modules)
                m.AddHookStores(_hooks);
        }
        return _hooks.TryGetValue(field, out var targets) ? targets : null;
    }

    public (Module Module, TypeDefinitionHandle Handle)? Type(string name)
        => _types.TryGetValue(name, out var t) ? t : null;

    // Whether a method runs caller code, directly or through what it calls:
    // a fixed point over every method's call sites.
    public void ComputeSummaries()
    {
        var calls = new Dictionary<MethodRef, List<(Callee Callee, string Direct)>>();
        foreach (Module m in Modules)
            foreach (MethodDefinitionHandle h in m.Reader.MethodDefinitions)
                calls[new MethodRef(m, h)] = m.CallSites(h);

        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (var (method, sites) in calls)
            {
                if (RunsCallerCode.ContainsKey(method))
                    continue;
                foreach (var (callee, direct) in sites)
                {
                    string why = direct;
                    if (why is null)
                        foreach (MethodRef target in callee.Targets)
                            if (RunsCallerCode.ContainsKey(target))
                            {
                                why = callee.Name;
                                break;
                            }
                    if (why is not null)
                    {
                        RunsCallerCode[method] = why;
                        changed = true;
                        break;
                    }
                }
            }
        }
    }

    // The calls from method to code of the caller's, for EXCLUSIVITY_WHY.
    public List<string> Chain(MethodRef method)
    {
        var chain = new List<string>();
        var seen = new HashSet<MethodRef>();
        while (seen.Add(method))
        {
            chain.Add(method.Module.MethodName(method.Handle) + "  [" + RunsCallerCode[method] + "]");
            MethodRef? next = null;
            foreach (var (callee, direct) in method.Module.CallSites(method.Handle))
            {
                if (direct is not null)
                    return chain;
                foreach (MethodRef target in callee.Targets)
                    if (RunsCallerCode.ContainsKey(target) && !seen.Contains(target))
                    {
                        next = target;
                        break;
                    }
                if (next is not null)
                    break;
            }
            if (next is null)
                break;
            method = next.Value;
        }
        return chain;
    }

    // Whether this call may run caller code, and if so a name for it.
    public string RunsCaller(Callee callee, string direct)
    {
        if (direct is not null)
            return direct;
        foreach (MethodRef target in callee.Targets)
            if (RunsCallerCode.ContainsKey(target))
                return callee.Name;
        return null;
    }
}

sealed partial class Module
{
    public readonly MetadataReader Reader;
    readonly PEReader _pe;
    public World World;
    readonly Dictionary<MethodDefinitionHandle, Instruction[]> _bodies = new();

    public Module(string path)
    {
        _pe = new PEReader(File.OpenRead(path));
        Reader = _pe.GetMetadataReader();
    }

    public string FullName(TypeDefinitionHandle handle)
    {
        TypeDefinition t = Reader.GetTypeDefinition(handle);
        string name = Reader.GetString(t.Name);
        if (t.IsNested)
            return FullName(t.GetDeclaringType()) + "/" + name;
        string ns = Reader.GetString(t.Namespace);
        return ns.Length == 0 ? name : ns + "." + name;
    }

    string TypeRefName(TypeReferenceHandle handle)
    {
        TypeReference t = Reader.GetTypeReference(handle);
        string name = Reader.GetString(t.Name);
        if (t.ResolutionScope.Kind == HandleKind.TypeReference)
            return TypeRefName((TypeReferenceHandle)t.ResolutionScope) + "/" + name;
        string ns = Reader.GetString(t.Namespace);
        return ns.Length == 0 ? name : ns + "." + name;
    }

    // A type handle's name; for a generic instance, its generic type's.
    public string TypeName(EntityHandle handle)
    {
        switch (handle.Kind)
        {
            case HandleKind.TypeDefinition:
                return FullName((TypeDefinitionHandle)handle);
            case HandleKind.TypeReference:
                return TypeRefName((TypeReferenceHandle)handle);
            case HandleKind.TypeSpecification:
                BlobReader blob = Reader.GetBlobReader(Reader.GetTypeSpecification((TypeSpecificationHandle)handle).Signature);
                if (blob.ReadSignatureTypeCode() == SignatureTypeCode.GenericTypeInstance)
                {
                    blob.ReadSignatureTypeCode();
                    return TypeName(blob.ReadTypeHandle());
                }
                return "?";
            default:
                return "?";
        }
    }

    // Whether a type token names a generic parameter (!0 or !!0).
    public bool IsGenericParameter(int token)
    {
        EntityHandle handle = MetadataTokens.EntityHandle(token);
        if (handle.Kind != HandleKind.TypeSpecification)
            return false;
        BlobReader blob = Reader.GetBlobReader(Reader.GetTypeSpecification((TypeSpecificationHandle)handle).Signature);
        var code = blob.ReadSignatureTypeCode();
        return code is SignatureTypeCode.GenericTypeParameter or SignatureTypeCode.GenericMethodParameter;
    }

    public Instruction[] Body(MethodDefinitionHandle handle)
    {
        if (_bodies.TryGetValue(handle, out var body))
            return body;
        MethodDefinition method = Reader.GetMethodDefinition(handle);
        body = method.RelativeVirtualAddress == 0
            ? null
            : Instruction.Decode(_pe.GetMethodBody(method.RelativeVirtualAddress).GetILBytes());
        _bodies[handle] = body;
        return body;
    }

    public MethodBodyBlock BodyBlock(MethodDefinitionHandle handle)
    {
        MethodDefinition method = Reader.GetMethodDefinition(handle);
        return _pe.GetMethodBody(method.RelativeVirtualAddress);
    }

    public string MethodName(MethodDefinitionHandle handle)
    {
        MethodDefinition method = Reader.GetMethodDefinition(handle);
        return FullName(method.GetDeclaringType()) + "::" + Reader.GetString(method.Name);
    }

    public bool HasAttribute(MethodDefinitionHandle handle, string name)
    {
        foreach (CustomAttributeHandle ah in Reader.GetMethodDefinition(handle).GetCustomAttributes())
        {
            CustomAttribute a = Reader.GetCustomAttribute(ah);
            EntityHandle type = a.Constructor.Kind switch
            {
                HandleKind.MethodDefinition => Reader.GetMethodDefinition((MethodDefinitionHandle)a.Constructor).GetDeclaringType(),
                HandleKind.MemberReference => Reader.GetMemberReference((MemberReferenceHandle)a.Constructor).Parent,
                _ => default,
            };
            if (!type.IsNil && TypeName(type).EndsWith(name, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    // Each call site of a method, with the reason it runs caller code
    // directly (null if only its callees may).
    public List<(Callee Callee, string Direct)> CallSites(MethodDefinitionHandle handle)
    {
        var sites = new List<(Callee, string)>();
        Instruction[] il = Body(handle);
        if (il is null)
            return sites;
        for (int n = 0; n < il.Length; n++)
        {
            Instruction i = il[n];
            if (i.Op == 0x29) // calli
            {
                Callee hook = HookCallee(il, n);
                sites.Add(hook is null
                    ? (new Callee { Name = "a function pointer" }, "a function pointer")
                    : (hook, null));
                continue;
            }
            if (i.Op is not (0x28 or 0x6F or 0x73)) // call, callvirt, newobj
                continue;
            // Making the exception a throw throws: that path doesn't return.
            if (n + 1 < il.Length && il[n + 1].Op == 0x7A)
                continue;
            int constrained = n > 0 && il[n - 1].Op == 0xFE16 ? il[n - 1].Token : 0;
            Callee callee = ResolveCallee(i.Token);
            if (callee.Targets.Count > 0 && callee.Targets.All(t => t.Module.NeverReturns(t.Handle)))
                continue;
            sites.Add((callee, DirectReason(i.Op, callee, constrained)));
        }
        return sites;
    }

    // A calli whose pointer was just read from a static field of this
    // module that it only ever fills with ldftn of its own methods (a hook
    // such as Arena's s_guardMap, set when a feature is first used) calls
    // one of those methods, not code of the caller's. Null otherwise.
    public Callee HookCallee(Instruction[] il, int calli)
    {
        if (calli == 0)
            return null;
        Instruction load = il[calli - 1];
        // C# reads the pointer before the arguments, into a temporary:
        // ldsfld; stloc t; the arguments; ldloc t; calli.
        // (Maybe through copies from local to local.)
        int at = calli - 1;
        for (int local = LocalLoaded(load); local >= 0; local = LocalLoaded(load))
        {
            int n = at - 1;
            while (n > 0 && LocalStored(il[n]) != local)
                n--;
            if (n <= 0)
                return null;
            at = n - 1;
            load = il[at];
        }
        if (load.Op != 0x7E) // ldsfld
            return null;
        string field = FieldName(load.Token);
        List<MethodRef> targets = field is null ? null : World.HookTargets(field);
        if (targets is null)
            return null;
        var callee = new Callee { Name = field[(field.IndexOf("::") + 2)..] + "'s function pointer" };
        callee.Targets.AddRange(targets);
        return callee;
    }

    // "Type::field" of a field token, or null.
    string FieldName(int token)
    {
        EntityHandle fh = MetadataTokens.EntityHandle(token);
        if (fh.Kind == HandleKind.FieldDefinition)
        {
            FieldDefinition f = Reader.GetFieldDefinition((FieldDefinitionHandle)fh);
            return FullName(f.GetDeclaringType()) + "::" + Reader.GetString(f.Name);
        }
        if (fh.Kind == HandleKind.MemberReference)
        {
            MemberReference member = Reader.GetMemberReference((MemberReferenceHandle)fh);
            return TypeName(member.Parent) + "::" + Reader.GetString(member.Name);
        }
        return null;
    }

    // This module's stores to static fields, into World.HookTargets' table.
    public void AddHookStores(Dictionary<string, List<MethodRef>> hooks)
    {
        foreach (MethodDefinitionHandle h in Reader.MethodDefinitions)
        {
            Instruction[] il = Body(h);
            if (il is null)
                continue;
            for (int n = 0; n < il.Length; n++)
            {
                if (il[n].Op is not (0x80 or 0x7F)) // stsfld, ldsflda
                    continue;
                string field = FieldName(il[n].Token);
                if (field is null)
                    continue;
                if (!hooks.TryGetValue(field, out var targets))
                    hooks[field] = targets = HiddenFromPrograms(il[n].Token) ? new List<MethodRef>() : null;
                if (targets is null)
                    continue;
                EntityHandle stored = il[n].Op == 0x80 && n > 0 && il[n - 1].Op == 0xFE06 // ldftn
                    ? MetadataTokens.EntityHandle(il[n - 1].Token) : default;
                if (!stored.IsNil && stored.Kind == HandleKind.MethodDefinition)
                    targets.Add(new MethodRef(this, (MethodDefinitionHandle)stored));
                else if (!(il[n].Op == 0x80 && StoresNull(il, n)))
                    hooks[field] = null;
            }
        }
    }

    // Whether a field is private or internal, so only the analyzed modules
    // (and those InternalsVisibleTo names, which are analyzed too) can
    // store to it.
    bool HiddenFromPrograms(int token)
    {
        EntityHandle fh = MetadataTokens.EntityHandle(token);
        Module owner = this;
        FieldDefinition field;
        if (fh.Kind == HandleKind.FieldDefinition)
            field = Reader.GetFieldDefinition((FieldDefinitionHandle)fh);
        else
        {
            MemberReference member = Reader.GetMemberReference((MemberReferenceHandle)fh);
            var type = World.Type(TypeName(member.Parent));
            if (type is null)
                return false;
            owner = type.Value.Module;
            string name = Reader.GetString(member.Name);
            FieldDefinitionHandle found = default;
            foreach (FieldDefinitionHandle f in owner.Reader.GetTypeDefinition(type.Value.Handle).GetFields())
                if (owner.Reader.GetString(owner.Reader.GetFieldDefinition(f).Name) == name)
                    found = f;
            if (found.IsNil)
                return false;
            field = owner.Reader.GetFieldDefinition(found);
        }
        return (field.Attributes & FieldAttributes.FieldAccessMask)
            is FieldAttributes.Private or FieldAttributes.Assembly or FieldAttributes.FamANDAssem;
    }

    static int LocalLoaded(Instruction i) => i.Op switch
    {
        >= 0x06 and <= 0x09 => i.Op - 0x06, // ldloc.0-3
        0x11 or 0xFE0C => i.Operand,         // ldloc.s, ldloc
        _ => -1,
    };

    static int LocalStored(Instruction i) => i.Op switch
    {
        >= 0x0A and <= 0x0D => i.Op - 0x0A, // stloc.0-3
        0x13 or 0xFE0E => i.Operand,         // stloc.s, stloc
        _ => -1,
    };

    // Whether the value stored at n is null: ldnull, or ldc.i4.0 conv.u
    // (a null function pointer).
    static bool StoresNull(Instruction[] il, int n)
        => n > 0 && il[n - 1].Op == 0x14
        || n > 1 && il[n - 1].Op == 0xE0 && il[n - 2].Op == 0x16;

    // Why this call runs caller code by itself, or null.
    public string DirectReason(int op, Callee callee, int constrainedToken)
    {
        if (constrainedToken != 0 && IsGenericParameter(constrainedToken))
            return callee.Name + " on a type parameter";
        if (callee.Targets.Count == 0)
            return callee.Name + ", which the check can't find";
        foreach (MethodRef target in callee.Targets)
        {
            MetadataReader r = target.Module.Reader;
            MethodDefinition method = r.GetMethodDefinition(target.Handle);
            TypeDefinition type = r.GetTypeDefinition(method.GetDeclaringType());
            if ((type.Attributes & TypeAttributes.Interface) != 0)
                return callee.Name + ", an interface member";
            if (r.GetString(method.Name) == "Invoke" && !type.BaseType.IsNil
                && target.Module.TypeName(type.BaseType) == "System.MulticastDelegate")
                return callee.Name + ", a delegate";
            bool overridable = (method.Attributes & MethodAttributes.Virtual) != 0
                && (method.Attributes & MethodAttributes.Final) == 0
                && (type.Attributes & TypeAttributes.Sealed) == 0;
            if (op == 0x6F && overridable)
                return callee.Name + ", overridable";
        }
        return null;
    }

    // The definitions a call token may reach, and its signature.
    public Callee ResolveCallee(int token)
    {
        EntityHandle handle = MetadataTokens.EntityHandle(token);
        if (handle.Kind == HandleKind.MethodSpecification)
            handle = Reader.GetMethodSpecification((MethodSpecificationHandle)handle).Method;

        var callee = new Callee();
        string typeName, name;
        BlobHandle signature;
        if (handle.Kind == HandleKind.MethodDefinition)
        {
            var mh = (MethodDefinitionHandle)handle;
            MethodDefinition method = Reader.GetMethodDefinition(mh);
            typeName = FullName(method.GetDeclaringType());
            name = Reader.GetString(method.Name);
            signature = method.Signature;
            callee.Targets.Add(new MethodRef(this, mh));
        }
        else if (handle.Kind == HandleKind.MemberReference)
        {
            MemberReference member = Reader.GetMemberReference((MemberReferenceHandle)handle);
            typeName = TypeName(member.Parent);
            name = Reader.GetString(member.Name);
            signature = member.Signature;
        }
        else
        {
            callee.Name = "?";
            return callee;
        }
        callee.Name = Short(typeName) + "::" + name;
        callee.DeclaredOnSpan = typeName is "System.Span`1" or "System.ReadOnlySpan`1";
        ReadSignature(this, signature, callee);

        if (callee.Targets.Count == 0 && World.Type(typeName) is var (m, th))
        {
            // By name and parameter count: every overload that matches.
            foreach (MethodDefinitionHandle mh in m.Reader.GetTypeDefinition(th).GetMethods())
            {
                MethodDefinition method = m.Reader.GetMethodDefinition(mh);
                if (m.Reader.GetString(method.Name) != name)
                    continue;
                if (m.SignatureText(method.Signature) == SignatureText(signature))
                    callee.Targets.Add(new MethodRef(m, mh));
            }
        }
        return callee;
    }

    // A signature as text, with types by name, to match a member reference
    // with its definition in another module.
    public string SignatureText(BlobHandle handle)
    {
        BlobReader blob = Reader.GetBlobReader(handle);
        SignatureHeader header = blob.ReadSignatureHeader();
        var text = new System.Text.StringBuilder();
        text.Append(header.IsInstance ? "instance " : "static ");
        if (header.IsGeneric)
            text.Append('<').Append(blob.ReadCompressedInteger()).Append('>');
        int count = blob.ReadCompressedInteger();
        TypeText(ref blob, text);
        text.Append('(');
        for (int p = 0; p < count; p++)
        {
            if (p > 0)
                text.Append(',');
            TypeText(ref blob, text);
        }
        return text.Append(')').ToString();
    }

    void TypeText(ref BlobReader blob, System.Text.StringBuilder text)
    {
        var code = blob.ReadSignatureTypeCode();
        switch (code)
        {
            case SignatureTypeCode.RequiredModifier:
            case SignatureTypeCode.OptionalModifier:
                blob.ReadTypeHandle();
                TypeText(ref blob, text);
                return;
            case SignatureTypeCode.ByReference:
                text.Append('&');
                TypeText(ref blob, text);
                return;
            case SignatureTypeCode.Pinned:
            case SignatureTypeCode.Sentinel:
                TypeText(ref blob, text);
                return;
            case SignatureTypeCode.GenericTypeInstance:
            {
                blob.ReadSignatureTypeCode();
                text.Append(TypeName(blob.ReadTypeHandle())).Append('<');
                int args = blob.ReadCompressedInteger();
                for (int a = 0; a < args; a++)
                {
                    if (a > 0)
                        text.Append(',');
                    TypeText(ref blob, text);
                }
                text.Append('>');
                return;
            }
            case SignatureTypeCode.TypeHandle:
                text.Append(TypeName(blob.ReadTypeHandle()));
                return;
            case SignatureTypeCode.GenericTypeParameter:
                text.Append('!').Append(blob.ReadCompressedInteger());
                return;
            case SignatureTypeCode.GenericMethodParameter:
                text.Append("!!").Append(blob.ReadCompressedInteger());
                return;
            case SignatureTypeCode.SZArray:
                TypeText(ref blob, text);
                text.Append("[]");
                return;
            case SignatureTypeCode.Pointer:
                TypeText(ref blob, text);
                text.Append('*');
                return;
            case SignatureTypeCode.Array:
            {
                TypeText(ref blob, text);
                int rank = blob.ReadCompressedInteger();
                int sizes = blob.ReadCompressedInteger();
                for (int k = 0; k < sizes; k++)
                    blob.ReadCompressedInteger();
                int bounds = blob.ReadCompressedInteger();
                for (int b = 0; b < bounds; b++)
                    blob.ReadCompressedSignedInteger();
                text.Append('[').Append(rank).Append(']');
                return;
            }
            case SignatureTypeCode.FunctionPointer:
            {
                SignatureHeader header = blob.ReadSignatureHeader();
                if (header.IsGeneric)
                    blob.ReadCompressedInteger();
                int count = blob.ReadCompressedInteger();
                text.Append("method ");
                TypeText(ref blob, text);
                text.Append('(');
                for (int p = 0; p < count; p++)
                {
                    if (p > 0)
                        text.Append(',');
                    TypeText(ref blob, text);
                }
                text.Append(')');
                return;
            }
            default:
                text.Append(code);
                return;
        }
    }

    // Whether a method never returns: [DoesNotReturn], or no ret in its
    // body. Caller code it runs can't reach a view its caller still reads.
    // Which instructions are on a throw's path: in a basic block that ends
    // in a throw, a rethrow or a call that never returns (endsInThrow), so
    // what builds the exception (its message, a formatted argument) is on
    // it as well as the newobj. A block starts at the method's start, at a
    // branch's target, and after a branch, return, throw, leave or
    // endfinally.
    public static bool[] ThrowPaths(Instruction[] il, Func<int, bool> endsInThrow,
        IReadOnlyList<(int Start, int End)> caught = null)
    {
        var starts = new HashSet<int> { 0 };
        foreach (Instruction i in il)
        {
            if (i.Op is (>= 0x2B and <= 0x44) or 0xDD or 0xDE)
            {
                starts.Add(i.Operand);
                starts.Add(i.Next);
            }
            else if (i.Op == 0x45)
            {
                foreach (int target in i.Targets)
                    starts.Add(target);
                starts.Add(i.Next);
            }
            else if (i.Op is 0x2A or 0x7A or 0xDC or 0xFE1A)
                starts.Add(i.Next);
        }
        // Not a throw inside a try that has a catch (caught: the try ranges,
        // end exclusive): the method may catch it and go on, so what runs
        // before it isn't on the way out.
        bool Caught(int offset)
        {
            if (caught is null)
                return false;
            foreach (var (start, end) in caught)
                if (offset >= start && offset < end)
                    return true;
            return false;
        }
        var on = new bool[il.Length];
        for (int n = 0; n < il.Length; n++)
        {
            if (!endsInThrow(n) || Caught(il[n].Offset))
                continue;
            for (int k = n; k >= 0 && !on[k]; k--)
            {
                on[k] = true;
                if (starts.Contains(il[k].Offset))
                    break;
            }
        }
        // A block whose every way on leads to a throw is on its path too:
        // `string m = "0x" + x.ToString(); throw new IOException(m switch
        // ...)` builds its message over several blocks before the one that
        // throws. Not one that returns, leaves a finally or loops back
        // forever. Only a throw or rethrow starts it, not a call that never
        // returns: a method with no ret may be an endless loop, and the
        // code before it runs every time; so not a block with such a call
        // before its throw either (`Spin(); throw ...`). And not inside a
        // try that has a catch: the method may catch the throw and go on,
        // so such a block starts nothing either, or a block before the try
        // that only leads into it would count as a throw's.
        var blocks = new List<(int First, int Last)>();
        for (int n = 0; n < il.Length; n++)
            if (n == 0 || starts.Contains(il[n].Offset))
                blocks.Add((n, n));
            else
                blocks[^1] = (blocks[^1].First, n);
        var blockAt = new Dictionary<int, int>(blocks.Count);
        for (int b = 0; b < blocks.Count; b++)
            blockAt[il[blocks[b].First].Offset] = b;
        bool InCatchingTry(int b)
        {
            if (caught is null)
                return false;
            foreach (var (start, end) in caught)
                if (il[blocks[b].First].Offset < end && il[blocks[b].Last].Offset >= start)
                    return true;
            return false;
        }
        // A call in the block that never returns, which may loop forever.
        bool Stops(int b)
        {
            for (int k = blocks[b].First; k <= blocks[b].Last; k++)
                if (il[k].Op is not (0x7A or 0xFE1A) && endsInThrow(k))
                    return true;
            return false;
        }
        var thrown = new bool[blocks.Count];
        var excluded = new bool[blocks.Count];
        for (int b = 0; b < blocks.Count; b++)
        {
            excluded[b] = InCatchingTry(b) || Stops(b);
            thrown[b] = !excluded[b] && il[blocks[b].Last].Op is 0x7A or 0xFE1A;
        }
        List<int> Successors(int b)
        {
            Instruction last = il[blocks[b].Last];
            var next = new List<int>();
            void To(int offset)
            {
                if (blockAt.TryGetValue(offset, out int target))
                    next.Add(target);
            }
            if (last.Op is 0x2A or 0xDC or 0xDD or 0xDE)
                return null;                                    // ret, endfinally, leave: not a throw's
            if (last.Op is 0x7A or 0xFE1A)
                return next;                                    // already marked
            if (last.Op is 0x2B or 0x38)
                To(last.Operand);                               // br
            else if (last.Op is (>= 0x2C and <= 0x37) or (>= 0x39 and <= 0x44))
            {
                To(last.Operand);
                To(last.Next);
            }
            else if (last.Op == 0x45)
            {
                foreach (int target in last.Targets)
                    To(target);
                To(last.Next);
            }
            else
                To(last.Next);
            return next;
        }
        for (bool changed = true; changed;)
        {
            changed = false;
            for (int b = 0; b < blocks.Count; b++)
            {
                if (thrown[b] || excluded[b])
                    continue;
                List<int> next = Successors(b);
                if (next is null || next.Count == 0 || !next.All(t => thrown[t]))
                    continue;
                for (int k = blocks[b].First; k <= blocks[b].Last; k++)
                    on[k] = true;
                thrown[b] = true;
                changed = true;
            }
        }
        return on;
    }

    public bool NeverReturns(MethodDefinitionHandle handle)
    {
        if (HasAttribute(handle, "DoesNotReturnAttribute"))
            return true;
        Instruction[] il = Body(handle);
        return il is not null && il.Length > 0 && !il.Any(i => i.Op == 0x2A);
    }

    static string Short(string typeName)
    {
        int dot = typeName.LastIndexOf('.', typeName.IndexOf('/') is var slash and >= 0 ? slash : typeName.Length - 1);
        return dot >= 0 ? typeName[(dot + 1)..] : typeName;
    }

    static void ReadSignature(Module m, BlobHandle handle, Callee callee)
    {
        BlobReader blob = m.Reader.GetBlobReader(handle);
        SignatureHeader header = blob.ReadSignatureHeader();
        callee.HasThis = header.IsInstance;
        if (header.IsGeneric)
            blob.ReadCompressedInteger();
        int count = blob.ReadCompressedInteger();
        callee.ParameterCount = count;
        var ret = ReadType(m, ref blob);
        callee.ReturnsValue = !ret.Void;
        callee.ReturnsSpan = ret.Span && !ret.ByRef;
        callee.ReturnsRef = ret.ByRef;
        callee.SpanByRef = new bool[count];
        for (int p = 0; p < count; p++)
        {
            var t = ReadType(m, ref blob);
            callee.SpanByRef[p] = t.Span && t.ByRef;
        }
    }

    // Reads one type of a signature: whether it is Span<T> or
    // ReadOnlySpan<T>, behind a ref or not, or void.
    static (bool Span, bool ByRef, bool Void) ReadType(Module m, ref BlobReader blob)
    {
        bool byRef = false;
        while (true)
        {
            var code = blob.ReadSignatureTypeCode();
            switch (code)
            {
                case SignatureTypeCode.RequiredModifier:
                case SignatureTypeCode.OptionalModifier:
                    blob.ReadTypeHandle();
                    continue;
                case SignatureTypeCode.ByReference:
                    byRef = true;
                    continue;
                case SignatureTypeCode.Pinned:
                case SignatureTypeCode.Sentinel:
                    continue;
                case SignatureTypeCode.Void:
                    return (false, byRef, true);
                case SignatureTypeCode.GenericTypeInstance:
                {
                    blob.ReadSignatureTypeCode();
                    string name = m.TypeName(blob.ReadTypeHandle());
                    int args = blob.ReadCompressedInteger();
                    for (int a = 0; a < args; a++)
                        ReadType(m, ref blob);
                    return (name is "System.Span`1" or "System.ReadOnlySpan`1", byRef, false);
                }
                case SignatureTypeCode.TypeHandle:
                    blob.ReadTypeHandle();
                    return (false, byRef, false);
                case SignatureTypeCode.GenericTypeParameter:
                case SignatureTypeCode.GenericMethodParameter:
                    blob.ReadCompressedInteger();
                    return (false, byRef, false);
                case SignatureTypeCode.SZArray:
                case SignatureTypeCode.Pointer:
                    ReadType(m, ref blob);
                    return (false, byRef, false);
                case SignatureTypeCode.Array:
                {
                    ReadType(m, ref blob);
                    blob.ReadCompressedInteger(); // rank
                    int sizes = blob.ReadCompressedInteger();
                    for (int s = 0; s < sizes; s++)
                        blob.ReadCompressedInteger();
                    int bounds = blob.ReadCompressedInteger();
                    for (int b = 0; b < bounds; b++)
                        blob.ReadCompressedSignedInteger();
                    return (false, byRef, false);
                }
                case SignatureTypeCode.FunctionPointer:
                {
                    SignatureHeader header = blob.ReadSignatureHeader();
                    if (header.IsGeneric)
                        blob.ReadCompressedInteger();
                    int count = blob.ReadCompressedInteger();
                    ReadType(m, ref blob);
                    for (int p = 0; p < count; p++)
                        ReadType(m, ref blob);
                    return (false, byRef, false);
                }
                default:
                    return (false, byRef, false); // a primitive, object, string, TypedReference
            }
        }
    }
}

// Op, its operand (a token, a local's or an argument's number, a branch's
// target) and where it is.
readonly record struct Instruction(int Op, int Operand, int Offset, int Next, int[] Targets)
{
    public int Token => Operand;

    public static Instruction[] Decode(byte[] code)
    {
        var list = new List<Instruction>();
        int p = 0;
        while (p < code.Length)
        {
            int start = p;
            int op = code[p++];
            if (op == 0xFE)
                op = 0xFE00 | code[p++];
            int size = OperandSize(op);
            long operand = size switch
            {
                8 => 0,
                4 => BitConverter.ToInt32(code, p),
                2 => BitConverter.ToUInt16(code, p),
                1 => op is (>= 0x2B and <= 0x37) or 0xDE ? (sbyte)code[p] : code[p],
                _ => 0,
            };
            int[] targets = null;
            if (op == 0x45) // switch: a count, then that many targets
            {
                int count = BitConverter.ToInt32(code, p);
                size = 4 + 4 * count;
                targets = new int[count];
                for (int t = 0; t < count; t++)
                    targets[t] = p + size + BitConverter.ToInt32(code, p + 4 + 4 * t);
            }
            int next = p + size;
            if (op is (>= 0x2B and <= 0x44) or 0xDD or 0xDE) // branches and leave: the target
                operand = next + operand;
            list.Add(new Instruction(op, (int)operand, start, next, targets));
            p = next;
        }
        return list.ToArray();
    }

    static int OperandSize(int op) => op switch
    {
        >= 0x0E and <= 0x13 => 1,             // ldarg.s ... stloc.s
        0x1F => 1, 0x20 => 4, 0x21 => 8, 0x22 => 4, 0x23 => 8,
        0x27 or 0x28 or 0x29 => 4,             // jmp, call, calli
        >= 0x2B and <= 0x37 => 1,             // short branches
        >= 0x38 and <= 0x44 => 4,             // branches
        0x45 => 0,                             // switch (handled above)
        >= 0x6F and <= 0x75 => 4,             // callvirt ... isinst
        0x79 => 4,                             // unbox
        >= 0x7B and <= 0x81 => 4,             // fields, stobj
        0x8C or 0x8D or 0x8F => 4,             // box, newarr, ldelema
        0xA3 or 0xA4 or 0xA5 => 4,             // ldelem, stelem, unbox.any
        0xC2 or 0xC6 or 0xD0 => 4,             // refanyval, mkrefany, ldtoken
        0xDD => 4, 0xDE => 1,                  // leave, leave.s
        0xFE06 or 0xFE07 => 4,                 // ldftn, ldvirtftn
        >= 0xFE09 and <= 0xFE0E => 2,         // ldarg ... stloc
        0xFE12 or 0xFE19 => 1,                 // unaligned., no.
        0xFE15 or 0xFE16 or 0xFE1C => 4,       // initobj, constrained., sizeof
        _ => 0,
    };
}

// The state of an abstract run over a method's IL (IlFlow.Run): what each
// local and stack slot holds, as the check sees it.
interface IFlowState<TSelf> where TSelf : class, IFlowState<TSelf>
{
    TSelf Copy();
    // Joins other into this; whether this changed.
    bool Join(TSelf other);
    // The same locals, an empty stack: where a leave goes, a finally
    // starts, or (with the exception on it) a catch or filter starts.
    TSelf EmptyStack(bool withException);
}

static class IlFlow
{
    // Runs step over every path of a method's IL until the states stop
    // changing. step(n, state) changes state as instruction n does and
    // returns whether it falls through to the next one; the branches,
    // switch, leave (through the finally blocks it leaves) and endfinally
    // are followed here, and what a try block holds reaches its handlers.
    public static void Run<TState>(Module module, MethodDefinitionHandle handle, Instruction[] il, TState start,
        Func<int, TState, bool> step) where TState : class, IFlowState<TState>
    {
        var index = new Dictionary<int, int>();
        for (int n = 0; n < il.Length; n++)
            index[il[n].Offset] = n;
        MethodBodyBlock block = module.BodyBlock(handle);

        var entry = new TState[il.Length];
        var work = new Stack<int>();
        entry[0] = start;
        work.Push(0);

        void Flow(int target, TState state)
        {
            if (!index.TryGetValue(target, out int t))
                return;
            if (entry[t] is null)
            {
                entry[t] = state.Copy();
                work.Push(t);
            }
            else if (entry[t].Join(state))
                work.Push(t);
        }

        // A leave out of a try runs its finally first, and the finally's
        // endfinally goes on to where the leave was going.
        var finallies = block.ExceptionRegions.Where(r => r.Kind == ExceptionRegionKind.Finally).ToArray();
        static bool InTry(ExceptionRegion r, int offset) => offset >= r.TryOffset && offset < r.TryOffset + r.TryLength;
        var leaveTargets = new Dictionary<int, HashSet<int>>(); // finally handler offset -> leave targets
        foreach (Instruction leave in il)
            if (leave.Op is 0xDD or 0xDE)
                foreach (ExceptionRegion r in finallies)
                    if (InTry(r, leave.Offset) && !InTry(r, leave.Operand))
                        (leaveTargets.TryGetValue(r.HandlerOffset, out var set) ? set : leaveTargets[r.HandlerOffset] = new HashSet<int>()).Add(leave.Operand);

        void Leave(int from, int target, TState state)
        {
            ExceptionRegion? inner = null;
            foreach (ExceptionRegion r in finallies)
                if (InTry(r, from) && !InTry(r, target) && (inner is null || r.TryLength < inner.Value.TryLength))
                    inner = r;
            Flow(inner?.HandlerOffset ?? target, state.EmptyStack(false));
        }

        while (work.Count > 0)
        {
            int n = work.Pop();
            TState before = entry[n];
            foreach (ExceptionRegion region in block.ExceptionRegions)
            {
                if (!InTry(region, il[n].Offset))
                    continue;
                TState handlerState = before.EmptyStack(region.Kind is ExceptionRegionKind.Catch or ExceptionRegionKind.Filter);
                Flow(region.HandlerOffset, handlerState);
                if (region.Kind == ExceptionRegionKind.Filter)
                    Flow(region.FilterOffset, handlerState);
            }
            TState state = before.Copy();
            bool fallsThrough = step(n, state);
            Instruction i = il[n];
            if (fallsThrough)
                Flow(i.Next, state);
            if (i.Op is (>= 0x2B and <= 0x44))
                Flow(i.Operand, state);
            else if (i.Op is 0xDD or 0xDE)
                Leave(i.Offset, i.Operand, state);
            else if (i.Op == 0xDC)
            {
                ExceptionRegion? handler = null;
                foreach (ExceptionRegion r in finallies)
                    if (i.Offset >= r.HandlerOffset && i.Offset < r.HandlerOffset + r.HandlerLength
                        && (handler is null || r.HandlerLength < handler.Value.HandlerLength))
                        handler = r;
                if (handler is { } h && leaveTargets.TryGetValue(h.HandlerOffset, out var targets))
                    foreach (int t in targets)
                        Leave(h.HandlerOffset, t, state);
            }
            else if (i.Op == 0x45)
                foreach (int t in i.Targets)
                    Flow(t, state);
        }
    }

    // The number of locals a method's body declares.
    public static int LocalCount(Module module, MethodDefinitionHandle handle)
    {
        MethodBodyBlock block = module.BodyBlock(handle);
        if (block.LocalSignature.IsNil)
            return 0;
        BlobReader sig = module.Reader.GetBlobReader(module.Reader.GetStandaloneSignature(block.LocalSignature).Signature);
        sig.ReadSignatureHeader();
        return sig.ReadCompressedInteger();
    }

    // Pops and pushes of the instructions a check's step doesn't handle
    // itself (not loads and stores of locals and arguments, branches,
    // calls, ret).
    public static (int Pops, int Pushes) Effect(int op) => op switch
    {
        0x00 or 0x01 => (0, 0),                               // nop, break
        >= 0x14 and <= 0x23 => (0, 1),                        // ldnull, ldc.*
        >= 0x46 and <= 0x50 => (1, 1),                        // ldind.*
        >= 0x51 and <= 0x57 => (2, 0),                        // stind.*
        >= 0x58 and <= 0x64 => (2, 1),                        // arithmetic, shifts
        0x65 or 0x66 => (1, 1),                               // neg, not
        >= 0x67 and <= 0x6E => (1, 1),                        // conv.*
        0x70 => (2, 0),                                       // cpobj
        0x71 => (1, 1),                                       // ldobj
        0x72 => (0, 1),                                       // ldstr
        0x74 or 0x75 or 0x76 or 0x79 => (1, 1),               // castclass, isinst, conv.r.un, unbox
        0x7B or 0x7C => (1, 1),                               // ldfld, ldflda
        0x7D => (2, 0),                                       // stfld
        0x7E or 0x7F => (0, 1),                               // ldsfld, ldsflda
        0x80 => (1, 0),                                       // stsfld
        0x81 => (2, 0),                                       // stobj
        >= 0x82 and <= 0x8B => (1, 1),                        // conv.ovf.*.un
        0x8C or 0x8D or 0x8E => (1, 1),                       // box, newarr, ldlen
        0x8F => (2, 1),                                       // ldelema
        >= 0x90 and <= 0x9A => (2, 1),                        // ldelem.*
        >= 0x9B and <= 0xA2 => (3, 0),                        // stelem.*
        0xA3 => (2, 1), 0xA4 => (3, 0), 0xA5 => (1, 1),       // ldelem, stelem, unbox.any
        >= 0xB3 and <= 0xBA => (1, 1),                        // conv.ovf.*
        0xC2 or 0xC3 or 0xC6 => (1, 1),                       // refanyval, ckfinite, mkrefany
        0xD0 => (0, 1),                                       // ldtoken
        >= 0xD1 and <= 0xD5 => (1, 1),                        // conv.*
        >= 0xD6 and <= 0xDB => (2, 1),                        // add.ovf ... sub.ovf.un
        0xDF => (2, 0), 0xE0 => (1, 1),                       // stind.i, conv.u
        0xFE00 => (0, 1),                                     // arglist
        >= 0xFE01 and <= 0xFE05 => (2, 1),                    // ceq ... clt.un
        0xFE06 => (0, 1), 0xFE07 => (1, 1),                   // ldftn, ldvirtftn
        0xFE0F => (1, 1),                                     // localloc
        0xFE12 or 0xFE13 or 0xFE14 or 0xFE16 or 0xFE19 or 0xFE1E => (0, 0), // prefixes
        0xFE15 => (1, 0),                                     // initobj
        0xFE17 or 0xFE18 => (3, 0),                           // cpblk, initblk
        0xFE1C => (0, 1), 0xFE1D => (1, 1),                   // sizeof, refanytype
        _ => throw new InvalidOperationException($"unknown IL op 0x{op:X}"),
    };
}
