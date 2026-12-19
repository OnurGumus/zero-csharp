// The summary the SDK's warning ZERO027 reads (build.sh --sdk-payload writes
// it into the package): for each method a program can call in zerocore,
// lib/ and the F# libraries, whether it may allocate, may wait for a lock,
// or is a member whose code a call can't know (an interface's, an
// overridable one, a delegate's Invoke), with the chain that shows why.
//
// Six tab-separated fields: key, flags, allocation chain, wait chain,
// type parameter members and indirect call chain. Sdk/ZeroFSharpNative.cs.txt
// computes the same key for a member reference:
//
//   Namespace.Outer/Inner::Name(shape)
//
// and shape its Shape(): "g<count>" for a generic method, then the return
// type and each parameter's, classes and structs by namespace and name
// ("System.String"), type parameters as !0 and !!0, pointers, refs and
// arrays as their element code in hex and the type, generic instances as
// <type args>, anything else as its element code. flags: A allocates,
// F allocates only on first use, W may wait, I reaches an indirect call
// (chain in column six), U can't be seen through a callvirt, S a struct's member
// (newobj of its constructor allocates nothing), - none. Then, comma
// separated, the static members it calls on a type parameter, here or in
// what it calls (FromRaw): the SDK follows a program's own type
// argument's implementation of each.

using System.Reflection;
using System.Reflection.Metadata;
using System.Text;

sealed partial class NoAlloc
{
    public List<string> Summary()
    {
        ScanMethods();
        var lines = new List<string>();
        Collect(lines, false);

        // The open generic summary follows every possible comparer, including
        // unrelated user types. Recompute just the default int operations with
        // concrete comparison edges. Retain the rest of the actual IL, including
        // the first use of Comparer<int>.Default and arena debug checks.
        foreach (MethodRef method in _direct.Keys.ToArray())
        {
            string name = method.Module.MethodName(method.Handle);
            if (name.StartsWith("System.MemoryExtensions::") || name.StartsWith("System.Collections.Generic.Sorting::")
                || name.StartsWith("Dict`3::") || name.StartsWith("DefaultComparer`1::") || name.StartsWith("DefaultEqualityComparer`1::"))
                _direct[method] = Scan(method.Module, method.Handle, intComparisons: true);
        }
        Collect(lines, true);
        lines.Sort(StringComparer.Ordinal);
        return lines;
    }

    // Only these entry points use the substitutions below. In particular,
    // Dictionary takes a caller-supplied comparer even when its key is int.
    static bool IntEntry(string key) => key is
        ".Dict`2::TryGet(02,!0,10 !1)" or
        "System.MemoryExtensions::Sortg1(01,<System.Span`1 !!0>)" or
        "System.MemoryExtensions::BinarySearchg2(08,<System.Span`1 !!0>,!!1)" or
        "System.MemoryExtensions::BinarySearchg2(08,<System.ReadOnlySpan`1 !!0>,!!1)"
        || key.StartsWith("System.MemoryExtensions::IndexOfg1(")
        || key.StartsWith("System.MemoryExtensions::SequenceEqualg1(");

    MethodRef? IntComparison(string caller, string member)
    {
        string target = (caller, member) switch
        {
            ("System.MemoryExtensions::Same" or "System.MemoryExtensions::SequenceEqual", "IEquatable`1::Equals") => "System.Int32::Equals(02,08)",
            ("System.MemoryExtensions::BinarySearch", "IComparable`1::CompareTo") => "System.Int32::CompareTo(08,08)",
            ("System.Collections.Generic.Sorting::SiftDown", "IComparer`1::Compare") => "DefaultComparer`1::Compare(08,!0,!0)",
            ("DefaultComparer`1::Compare", "Comparer`1::Compare") => "System.Int32::CompareTo(08,08)",
            ("Dict`3::Hash", "IEqualityComparer`1::GetHashCode") => "DefaultEqualityComparer`1::GetHashCode(08,!0)",
            ("Dict`3::Find", "IEqualityComparer`1::Equals") => "DefaultEqualityComparer`1::Equals(02,!0,!0)",
            ("DefaultEqualityComparer`1::GetHashCode", "EqualityComparer`1::GetHashCode") => "System.Int32::GetHashCode(08)",
            ("DefaultEqualityComparer`1::Equals", "EqualityComparer`1::Equals") => "System.Int32::Equals(02,08)",
            _ => null,
        };
        if (target is null || _world.Type(target.Split("::")[0]) is not { } t) return null;
        MetadataReader reader = t.Module.Reader;
        foreach (var h in reader.GetTypeDefinition(t.Handle).GetMethods())
            if (t.Module.MethodName(h) + Shape(reader, reader.GetMethodDefinition(h).Signature) == target)
                return new MethodRef(t.Module, h);
        return null;
    }

    void Collect(List<string> lines, bool intComparisons)
    {
        // Keep unknown dispatch separate from a known allocation or wait.
        // Accepting one indirect call must never hide either effect.
        var allocations = new Dictionary<MethodRef, (string Why, MethodRef? Via)>();
        var repeated = new Dictionary<MethodRef, (string Why, MethodRef? Via)>();
        var waitsForLock = new Dictionary<MethodRef, (string Why, MethodRef? Via)>();
        var indirect = new Dictionary<MethodRef, (string Why, MethodRef? Via)>();
        Close(allocations, d => d.Alloc, throws: false);
        Close(repeated, d => d.Once ? null : d.Alloc, throws: false, takes: d => !d.Once);
        Close(waitsForLock, d => d.Wait, throws: true);
        Close(indirect, d => d.Unseen, throws: true);
        // The type parameter members each method reaches.
        var members = new Dictionary<MethodRef, HashSet<string>>();
        foreach (var (at, d) in _direct)
            if (d.TypeParameterMembers is not null)
                members[at] = new HashSet<string>(d.TypeParameterMembers, StringComparer.Ordinal);
        for (bool changed = true; changed;)
        {
            changed = false;
            foreach (var (at, d) in _direct)
                foreach (MethodRef c in d.Callees.Concat(d.ThrowCallees))
                    if (!c.Equals(at) && members.TryGetValue(c, out HashSet<string> theirs))
                    {
                        if (!members.TryGetValue(at, out HashSet<string> mine))
                            members[at] = mine = new HashSet<string>(StringComparer.Ordinal);
                        foreach (string name in theirs)
                            changed |= mine.Add(name);
                    }
        }
        foreach (Module m in _world.Modules)
            foreach (TypeDefinitionHandle th in m.Reader.TypeDefinitions)
            {
                if (!Visible(m.Reader, th))
                    continue;
                string type = TypeKey(m.Reader, th);
                if (intComparisons && type is not ("System.MemoryExtensions" or ".Dict`2")) continue;
                TypeDefinition definition = m.Reader.GetTypeDefinition(th);
                bool isStruct = !definition.BaseType.IsNil && m.TypeName(definition.BaseType) is "System.ValueType" or "System.Enum";
                foreach (MethodDefinitionHandle mh in m.Reader.GetTypeDefinition(th).GetMethods())
                {
                    MethodDefinition method = m.Reader.GetMethodDefinition(mh);
                    var access = method.Attributes & MethodAttributes.MemberAccessMask;
                    if (access is not (MethodAttributes.Public or MethodAttributes.Family or MethodAttributes.FamORAssem))
                        continue;
                    string key = type + "::" + m.Reader.GetString(method.Name) + Shape(m.Reader, method.Signature);
                    if (intComparisons && !IntEntry(key)) continue;
                    var at = new MethodRef(m, mh);
                    bool allocates = allocations.ContainsKey(at), waits = waitsForLock.ContainsKey(at);
                    bool first = allocates && !repeated.ContainsKey(at), opaque = indirect.ContainsKey(at);
                    var callee = new Callee { Name = m.MethodName(mh) };
                    callee.Targets.Add(at);
                    bool unseen = m.DirectReason(0x6F, callee, 0) is not null;
                    string flags = (first ? "F" : allocates ? "A" : "") + (waits ? "W" : "") + (opaque ? "I" : "") + (unseen ? "U" : "") + (isStruct ? "S" : "");
                    lines.Add(string.Join('\t',
                        intComparisons ? key + "#int" : key,
                        flags.Length == 0 ? "-" : flags,
                        allocates ? Chain(first ? allocations : repeated, at) : "",
                        waits ? Chain(waitsForLock, at) : "",
                        members.TryGetValue(at, out HashSet<string> reached) ? string.Join(',', reached.Order(StringComparer.Ordinal)) : "",
                        opaque ? Chain(indirect, at) : ""));
                }
            }
    }

    // Public, or nested in public types as public or protected.
    static bool Visible(MetadataReader r, TypeDefinitionHandle th)
    {
        TypeDefinition t = r.GetTypeDefinition(th);
        var visibility = t.Attributes & TypeAttributes.VisibilityMask;
        if (!t.IsNested)
            return visibility == TypeAttributes.Public;
        return visibility is TypeAttributes.NestedPublic or TypeAttributes.NestedFamily or TypeAttributes.NestedFamORAssem
            && Visible(r, t.GetDeclaringType());
    }

    // Namespace.Outer/Inner: the namespace is the outermost type's.
    static string TypeKey(MetadataReader r, TypeDefinitionHandle th)
    {
        var path = new List<string>();
        TypeDefinition t = r.GetTypeDefinition(th);
        while (true)
        {
            path.Insert(0, r.GetString(t.Name));
            if (!t.IsNested)
                break;
            t = r.GetTypeDefinition(t.GetDeclaringType());
        }
        return r.GetString(t.Namespace) + "." + string.Join("/", path);
    }

    // As Shape in Sdk/ZeroFSharpNative.cs.txt, byte for byte.
    static string Shape(MetadataReader r, BlobHandle signature)
    {
        BlobReader blob = r.GetBlobReader(signature);
        int convention = blob.ReadByte();
        var shape = new StringBuilder();
        if ((convention & 0x10) != 0)
            shape.Append('g').Append(blob.ReadCompressedInteger());
        int parameters = blob.ReadCompressedInteger();
        for (int i = 0; i <= parameters; i++)
        {
            shape.Append(i == 0 ? "(" : ",");
            TypeShape(r, ref blob, shape);
        }
        return shape.Append(')').ToString();
    }

    static void TypeShape(MetadataReader r, ref BlobReader blob, StringBuilder shape)
    {
        int element = blob.ReadByte();
        switch (element)
        {
            case 0x11: case 0x12: // VALUETYPE, CLASS
                shape.Append(TypeName(r, blob.ReadTypeHandle()));
                return;
            case 0x13: case 0x1E: // VAR, MVAR
                shape.Append(element == 0x13 ? "!" : "!!").Append(blob.ReadCompressedInteger());
                return;
            case 0x0F: case 0x10: case 0x1D: case 0x45: // PTR, BYREF, SZARRAY, PINNED
                shape.Append(element.ToString("x2")).Append(' ');
                TypeShape(r, ref blob, shape);
                return;
            case 0x1F: case 0x20: // a custom modifier: not part of the shape
                blob.ReadTypeHandle();
                TypeShape(r, ref blob, shape);
                return;
            case 0x15: // GENERICINST: the type, then its arguments
            {
                shape.Append('<');
                TypeShape(r, ref blob, shape);
                int count = blob.ReadCompressedInteger();
                for (int i = 0; i < count; i++)
                {
                    shape.Append(' ');
                    TypeShape(r, ref blob, shape);
                }
                shape.Append('>');
                return;
            }
            default: // a primitive, or an array or function pointer: its kind
                SkipRest(ref blob, element);
                shape.Append(element.ToString("x2"));
                return;
        }
    }

    // What follows an element code already read (II.23.2.12).
    static void SkipRest(ref BlobReader blob, int element)
    {
        switch (element)
        {
            case 0x14: // ARRAY: type, rank, sizes, lower bounds
            {
                SkipType(ref blob);
                blob.ReadCompressedInteger();
                int sizes = blob.ReadCompressedInteger();
                for (int k = 0; k < sizes; k++)
                    blob.ReadCompressedInteger();
                int bounds = blob.ReadCompressedInteger();
                for (int k = 0; k < bounds; k++)
                    blob.ReadCompressedSignedInteger();
                return;
            }
            case 0x1B: // FNPTR: a method signature
            {
                int header = blob.ReadByte();
                if ((header & 0x10) != 0)
                    blob.ReadCompressedInteger();
                int parameters = blob.ReadCompressedInteger();
                SkipType(ref blob);
                for (int k = 0; k < parameters; k++)
                {
                    if (blob.RemainingBytes > 0 && blob.ReadByte() is var b && b != 0x41)
                        blob.Offset--;
                    SkipType(ref blob);
                }
                return;
            }
        }
    }

    static void SkipType(ref BlobReader blob)
    {
        int element = blob.ReadByte();
        switch (element)
        {
            case 0x11: case 0x12: case 0x1F: case 0x20:
                blob.ReadTypeHandle();
                if (element is 0x1F or 0x20)
                    SkipType(ref blob);
                return;
            case 0x13: case 0x1E:
                blob.ReadCompressedInteger();
                return;
            case 0x0F: case 0x10: case 0x1D: case 0x45:
                SkipType(ref blob);
                return;
            case 0x15:
            {
                SkipType(ref blob);
                int count = blob.ReadCompressedInteger();
                for (int k = 0; k < count; k++)
                    SkipType(ref blob);
                return;
            }
            default:
                SkipRest(ref blob, element);
                return;
        }
    }

    // A TypeDef's or TypeRef's namespace and name, as TypeDefOrRefName does.
    static string TypeName(MetadataReader r, EntityHandle handle) => handle.Kind switch
    {
        HandleKind.TypeDefinition => r.GetString(r.GetTypeDefinition((TypeDefinitionHandle)handle).Namespace) + "." + r.GetString(r.GetTypeDefinition((TypeDefinitionHandle)handle).Name),
        HandleKind.TypeReference => r.GetString(r.GetTypeReference((TypeReferenceHandle)handle).Namespace) + "." + r.GetString(r.GetTypeReference((TypeReferenceHandle)handle).Name),
        _ => "?",
    };
}
