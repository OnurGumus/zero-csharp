// zero-bitcode debug-statics PROGRAM.elf OUT.elf ASSEMBLY.dll... [--arm DIR]:
// a symbol file that tells a debugger where a program's static fields are.
//
// NativeAOT-LLVM's debug information (ILC -g) describes methods, lines,
// locals and parameters, but not static fields, so a debugger can't show
// `s_ticks`. This writes them out from what is known: the program's
// symbols say where each class's statics start, the assemblies' metadata
// say which fields there are, of which types, in which order.
//
// Where ILC puts statics, per class:
//
//   numbers, pointers, structs without references
//       __NonGCStaticBase_<class>  -> field, field, ...    (fixed addresses)
//   references, structs with references
//       __GCStaticBase_<class>     -> a slot holding the address of a block,
//                                     made at startup: [type][field, ...]
//
// The layout is ILC's, redone here: MetadataFieldLayoutAlgorithm.
// ComputeStaticFieldLayout takes the fields in declaration order, each at
// the next offset its alignment allows; the reference block starts after its
// type pointer (CompilerMetadataFieldLayoutAlgorithm). A field whose type
// isn't worked out here (a generic struct, a struct ILC reorders) ends what's
// described of its region: the fields after it would be guesses. If ILC's
// rules change, these files must follow, or the debugger shows wrong values.
//
// The output is a separate ELF file, only for the debugger (GDB's
// add-symbol-file, Cortex-Debug's symbolFiles): nothing of it goes into the
// program. It names each field Namespace::Class::field, as C++ does, and the
// debugger reads references through their slot (DW_OP_deref).
using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;

namespace ZeroBitcode;

static class DebugStatics
{
    static ToolFailure Fail(string message) => new("debug-statics", message);

    public static void Run(string[] args)
    {
        string? armFolder = null;
        var rest = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--arm" && i + 1 < args.Length)
                armFolder = args[++i];
            else
                rest.Add(args[i]);
        }
        if (rest.Count < 3)
            throw Fail("usage: zero-bitcode debug-statics PROGRAM.elf OUT.elf ASSEMBLY.dll... [--arm DIR]");
        string program = rest[0], output = rest[1];

        ElfSymbols elf = ElfSymbols.Read(program);
        if (elf.Machine != 40)
            throw Fail($"{program} isn't an Arm program (only Cortex-M programs are supported)");
        var world = new Assemblies(rest.Skip(2));
        var writer = new IrWriter(elf.PointerSize);
        foreach (StaticsClass type in world.ClassesWithStatics(elf))
            writer.Add(type);

        string work = Path.Combine(Path.GetTempPath(), "zero-statics-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            string ll = Path.Combine(work, "statics.ll"), ld = Path.Combine(work, "statics.ld"), obj = Path.Combine(work, "statics.o");
            Files.WriteText(ll, writer.Ir());
            Files.WriteText(ld, writer.LinkerScript());
            string bin = Path.Combine(Path.GetFullPath(armFolder ?? Tools.ArmFolder()), "bin");
            string exe = OperatingSystem.IsWindows() ? ".exe" : "";
            Tools.Run(Path.Combine(bin, "clang" + exe), ["--target=thumbv7m-none-eabi", "-c", ll, "-o", obj], "compiling the statics' debug information");
            Tools.Run(Path.Combine(bin, "ld.lld" + exe), ["-T", ld, obj, "-o", Path.GetFullPath(output)], "linking the statics' symbol file");
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }
}

/// <summary>An ELF file's symbols (name to address), and its machine.</summary>
sealed class ElfSymbols
{
    public required Dictionary<string, ulong> Addresses { get; init; }
    public required int Machine { get; init; }
    public required int PointerSize { get; init; }

    public static ElfSymbols Read(string path)
    {
        byte[] f = File.ReadAllBytes(path);
        if (f.Length < 52 || f[0] != 0x7f || f[1] != 'E' || f[2] != 'L' || f[3] != 'F')
            throw new ToolFailure("debug-statics", $"{path} isn't an ELF file");
        bool is64 = f[4] == 2;
        if (f[5] != 1)
            throw new ToolFailure("debug-statics", $"{path} is big-endian");
        int machine = U16(f, 18);
        long shoff = is64 ? (long)U64(f, 40) : U32(f, 32);
        int shentsize = U16(f, is64 ? 58 : 46), shnum = U16(f, is64 ? 60 : 48);
        var addresses = new Dictionary<string, ulong>(StringComparer.Ordinal);
        for (int i = 0; i < shnum; i++)
        {
            long sh = shoff + (long)i * shentsize;
            if (U32(f, sh + 4) != 2) // SHT_SYMTAB
                continue;
            long offset = is64 ? (long)U64(f, sh + 24) : U32(f, sh + 16);
            long size = is64 ? (long)U64(f, sh + 32) : U32(f, sh + 20);
            int link = (int)U32(f, sh + (is64 ? 40 : 24));
            long entsize = is64 ? (long)U64(f, sh + 56) : U32(f, sh + 36);
            long strtab = shoff + (long)link * shentsize;
            long strings = is64 ? (long)U64(f, strtab + 24) : U32(f, strtab + 16);
            for (long s = offset; s + entsize <= offset + size; s += entsize)
            {
                long name = strings + U32(f, s);
                ulong value = is64 ? U64(f, s + 8) : U32(f, s + 4);
                int end = Array.IndexOf(f, (byte)0, (int)name);
                if (end > name)
                    addresses.TryAdd(Encoding.ASCII.GetString(f, (int)name, end - (int)name), value);
            }
        }
        return new ElfSymbols { Addresses = addresses, Machine = machine, PointerSize = is64 ? 8 : 4 };
    }

    static int U16(byte[] f, long at) => f[at] | f[at + 1] << 8;
    static uint U32(byte[] f, long at) => (uint)(f[at] | f[at + 1] << 8 | f[at + 2] << 16 | f[at + 3] << 24);
    static ulong U64(byte[] f, long at) => U32(f, at) | (ulong)U32(f, at + 4) << 32;
}

enum TyKind { Primitive, Pointer, Reference, Struct, Enum }

/// <summary>A field's type, as far as the debugger needs it. Size -1: a struct
/// whose layout isn't worked out here.</summary>
sealed class Ty
{
    public required TyKind Kind { get; init; }
    public required string Name { get; init; }
    public int Size { get; init; }
    public int Align { get; init; }
    public bool HasReferences { get; init; }
    public string Encoding { get; init; } = "";       // primitives: DW_ATE_...
    public Ty? Target { get; init; }                  // pointers: what they point to; arrays: the element
    public bool IsArray { get; init; }                // references
    public bool IsString { get; init; }               // references
    public List<(string Name, Ty Type, int Offset, int Count)> Members { get; init; } = [];   // structs
    public List<(string Name, long Value)> Values { get; init; } = [];                       // enums
}

sealed record StaticsField(string Name, Ty Type, int Offset);

/// <summary>A class's statics: Scope is its namespace, enclosing classes and
/// itself, for Namespace::Class::field.</summary>
sealed record StaticsClass(string[] Scope, ulong? Numbers, List<StaticsField> NumberFields, ulong? Slot, List<StaticsField> ReferenceFields);

sealed class Assemblies
{
    readonly List<(string Path, MetadataReader Reader, string Module)> _modules = [];
    readonly Dictionary<string, (MetadataReader Reader, TypeDefinitionHandle Handle)> _byName = new(StringComparer.Ordinal);
    readonly Dictionary<(MetadataReader, TypeDefinitionHandle), Ty?> _resolved = [];
    readonly HashSet<(MetadataReader, TypeDefinitionHandle)> _resolving = [];
    int _pointerSize = 4;

    public Assemblies(IEnumerable<string> paths)
    {
        foreach (string path in paths)
        {
            var pe = new PEReader(File.OpenRead(path));   // kept open: the readers point into it
            if (!pe.HasMetadata)
                continue;
            MetadataReader md = pe.GetMetadataReader();
            string assembly = md.IsAssembly ? md.GetString(md.GetAssemblyDefinition().Name) : Path.GetFileNameWithoutExtension(path);
            _modules.Add((path, md, ModuleName(assembly)));
            foreach (TypeDefinitionHandle handle in md.TypeDefinitions)
                _byName.TryAdd(FullName(md, handle), (md, handle));
        }
    }

    // ILC's symbol prefix for an assembly: System.Private.CoreLib is S_P_CoreLib.
    internal static string ModuleName(string assembly)
    {
        if (assembly.StartsWith("System.Private.", StringComparison.Ordinal))
            assembly = "S_P_" + assembly["System.Private.".Length..];
        return Sanitize(assembly);
    }

    static string Sanitize(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (char c in name)
            sb.Append(char.IsAsciiLetterOrDigit(c) || c == '_' ? c : '_');
        return sb.ToString();
    }

    static string FullName(MetadataReader md, TypeDefinitionHandle handle)
    {
        TypeDefinition type = md.GetTypeDefinition(handle);
        TypeDefinitionHandle outer = type.GetDeclaringType();
        if (!outer.IsNil)
            return FullName(md, outer) + "/" + md.GetString(type.Name);
        string ns = md.GetString(type.Namespace);
        return ns.Length == 0 ? md.GetString(type.Name) : ns + "." + md.GetString(type.Name);
    }

    static string FullName(MetadataReader md, TypeReferenceHandle handle)
    {
        TypeReference type = md.GetTypeReference(handle);
        if (type.ResolutionScope.Kind == HandleKind.TypeReference)
            return FullName(md, (TypeReferenceHandle)type.ResolutionScope) + "/" + md.GetString(type.Name);
        string ns = md.GetString(type.Namespace);
        return ns.Length == 0 ? md.GetString(type.Name) : ns + "." + md.GetString(type.Name);
    }

    // ILC's symbol name for a class: the module, then the namespace and the
    // classes it's nested in, anything but letters and digits made _.
    internal static string Mangled(MetadataReader md, TypeDefinitionHandle handle, string module)
    {
        TypeDefinition type = md.GetTypeDefinition(handle);
        TypeDefinitionHandle outer = type.GetDeclaringType();
        if (!outer.IsNil)
            return Mangled(md, outer, module) + "_" + Sanitize(md.GetString(type.Name));
        string ns = md.GetString(type.Namespace);
        return module + "_" + Sanitize(ns.Length == 0 ? md.GetString(type.Name) : ns + "." + md.GetString(type.Name));
    }

    static string[] Scope(MetadataReader md, TypeDefinitionHandle handle)
    {
        TypeDefinition type = md.GetTypeDefinition(handle);
        TypeDefinitionHandle outer = type.GetDeclaringType();
        string name = md.GetString(type.Name);
        if (!outer.IsNil)
            return [.. Scope(md, outer), name];
        string ns = md.GetString(type.Namespace);
        return ns.Length == 0 ? [name] : [.. ns.Split('.'), name];
    }

    public IEnumerable<StaticsClass> ClassesWithStatics(ElfSymbols elf)
    {
        _pointerSize = elf.PointerSize;
        // Where each class's numbers start: one class's must end before the next's.
        ulong[] starts = [.. elf.Addresses.Where(s => s.Key.StartsWith("__NonGCStaticBase_", StringComparison.Ordinal))
            .Select(s => s.Value).Distinct().Order()];
        foreach (var (_, md, module) in _modules)
        {
            foreach (TypeDefinitionHandle handle in md.TypeDefinitions)
            {
                TypeDefinition type = md.GetTypeDefinition(handle);
                // Generic classes have statics per instantiation, named otherwise;
                // compiler-made classes (<>c) aren't anything to look at.
                if (type.GetGenericParameters().Count > 0 || md.GetString(type.Name).Contains('<'))
                    continue;
                string mangled = Mangled(md, handle, module);
                ulong? numbers = elf.Addresses.TryGetValue("__NonGCStaticBase_" + mangled, out ulong n) ? n : null;
                ulong? slot = elf.Addresses.TryGetValue("__GCStaticBase_" + mangled, out ulong g) ? g : null;
                if (numbers == null && slot == null)
                    continue;
                var (numberFields, referenceFields) = Layout(md, type);
                if (numbers == null)
                    numberFields.Clear();
                else if (numberFields.Count > 0)
                {
                    int next = Array.BinarySearch(starts, numbers.Value) + 1;
                    ulong end = numbers.Value + (ulong)numberFields.Max(f => f.Offset + f.Type.Size);
                    if (next < starts.Length && end > starts[next])
                    {
                        Console.Error.WriteLine($"debug-statics: warning: {string.Join(".", Scope(md, handle))}'s statics would run into the next class's: left out");
                        numberFields.Clear();
                    }
                }
                if (slot == null)
                    referenceFields.Clear();
                if (numberFields.Count + referenceFields.Count > 0)
                    yield return new StaticsClass(Scope(md, handle), numbers, numberFields, slot, referenceFields);
            }
        }
    }

    // ILC's static layout: in declaration order, each field at the next offset
    // its alignment allows, numbers in one region and references in the other.
    (List<StaticsField>, List<StaticsField>) Layout(MetadataReader md, TypeDefinition type)
    {
        var numbers = new List<StaticsField>();
        var references = new List<StaticsField>();
        // The block references are in starts with its type pointer (ILC's
        // GetGCStaticFieldOffset), and alignment counts from the block's start.
        int numbersAt = 0, referencesAt = _pointerSize;
        bool numbersKnown = true, referencesKnown = true;
        foreach (FieldDefinitionHandle handle in type.GetFields())
        {
            FieldDefinition field = md.GetFieldDefinition(handle);
            FieldAttributes attributes = field.Attributes;
            if ((attributes & FieldAttributes.Static) == 0 || (attributes & (FieldAttributes.Literal | FieldAttributes.HasFieldRVA)) != 0)
                continue;
            if (HasAttribute(md, field.GetCustomAttributes(), "System", "ThreadStaticAttribute"))
                continue;
            Ty? ty = field.DecodeSignature(new Provider(this), md);
            if (ty == null)
                break; // not known which region it's in: nothing after it is placed for sure
            bool inReferences = ty.Kind == TyKind.Reference || ty.HasReferences;
            ref int at = ref inReferences ? ref referencesAt : ref numbersAt;
            ref bool known = ref inReferences ? ref referencesKnown : ref numbersKnown;
            if (!known)
                continue;
            if (ty.Size < 0)
            {
                known = false;
                continue;
            }
            at = AlignUp(at, ty.Align);
            (inReferences ? references : numbers).Add(new StaticsField(md.GetString(field.Name), ty, at));
            at += ty.Size;
        }
        return (numbers, references);
    }

    static int AlignUp(int value, int align) => align <= 1 ? value : (value + align - 1) / align * align;

    static bool HasAttribute(MetadataReader md, CustomAttributeHandleCollection attributes, string ns, string name)
    {
        foreach (CustomAttributeHandle handle in attributes)
            if (AttributeType(md, handle) == ns + "." + name)
                return true;
        return false;
    }

    static string AttributeType(MetadataReader md, CustomAttributeHandle handle)
    {
        CustomAttribute attribute = md.GetCustomAttribute(handle);
        EntityHandle owner = attribute.Constructor.Kind switch
        {
            HandleKind.MemberReference => md.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent,
            HandleKind.MethodDefinition => md.GetMethodDefinition((MethodDefinitionHandle)attribute.Constructor).GetDeclaringType(),
            _ => default,
        };
        return owner.Kind switch
        {
            HandleKind.TypeReference => FullName(md, (TypeReferenceHandle)owner),
            HandleKind.TypeDefinition => FullName(md, (TypeDefinitionHandle)owner),
            _ => "",
        };
    }

    static int? InlineArrayLength(MetadataReader md, TypeDefinition type)
    {
        foreach (CustomAttributeHandle handle in type.GetCustomAttributes())
        {
            if (AttributeType(md, handle) != "System.Runtime.CompilerServices.InlineArrayAttribute")
                continue;
            BlobReader blob = md.GetBlobReader(md.GetCustomAttribute(handle).Value);
            blob.ReadUInt16(); // prolog
            return blob.ReadInt32();
        }
        return null;
    }

    public Ty Primitive(PrimitiveTypeCode code) => code switch
    {
        PrimitiveTypeCode.Boolean => Prim("bool", 1, "DW_ATE_boolean"),
        PrimitiveTypeCode.Char => Prim("char16_t", 2, "DW_ATE_UTF"), // GDB reads UTF-16 only under this name
        PrimitiveTypeCode.SByte => Prim("sbyte", 1, "DW_ATE_signed"),
        PrimitiveTypeCode.Byte => Prim("byte", 1, "DW_ATE_unsigned"),
        PrimitiveTypeCode.Int16 => Prim("short", 2, "DW_ATE_signed"),
        PrimitiveTypeCode.UInt16 => Prim("ushort", 2, "DW_ATE_unsigned"),
        PrimitiveTypeCode.Int32 => Prim("int", 4, "DW_ATE_signed"),
        PrimitiveTypeCode.UInt32 => Prim("uint", 4, "DW_ATE_unsigned"),
        PrimitiveTypeCode.Int64 => Prim("long", 8, "DW_ATE_signed"),
        PrimitiveTypeCode.UInt64 => Prim("ulong", 8, "DW_ATE_unsigned"),
        PrimitiveTypeCode.Single => Prim("float", 4, "DW_ATE_float"),
        PrimitiveTypeCode.Double => Prim("double", 8, "DW_ATE_float"),
        PrimitiveTypeCode.IntPtr => Prim("nint", _pointerSize, "DW_ATE_signed"),
        PrimitiveTypeCode.UIntPtr => Prim("nuint", _pointerSize, "DW_ATE_unsigned"),
        PrimitiveTypeCode.String => Reference("string", isString: true),
        PrimitiveTypeCode.Object => Reference("object"),
        PrimitiveTypeCode.Void => Prim("void", 0, ""),
        _ => Prim("?", 0, ""),
    };

    static Ty Prim(string name, int size, string encoding) =>
        new() { Kind = TyKind.Primitive, Name = name, Size = size, Align = Math.Max(size, 1), Encoding = encoding };

    public Ty Reference(string name, bool isString = false, Ty? element = null, bool isArray = false) =>
        new() { Kind = TyKind.Reference, Name = name, Size = _pointerSize, Align = _pointerSize, HasReferences = true, IsString = isString, Target = element, IsArray = isArray };

    public Ty Pointer(Ty? target) =>
        new() { Kind = TyKind.Pointer, Name = (target?.Name ?? "void") + "*", Size = _pointerSize, Align = _pointerSize, Target = target?.Kind == TyKind.Primitive && target.Size == 0 ? null : target };

    public Ty? Definition(MetadataReader md, TypeDefinitionHandle handle, byte rawTypeKind)
    {
        TypeDefinition type = md.GetTypeDefinition(handle);
        string name = FullName(md, handle).Replace('/', '.');
        if (!IsValueType(md, type, rawTypeKind))
            return Reference(name);
        if (_resolved.TryGetValue((md, handle), out Ty? done))
            return done;
        if (!_resolving.Add((md, handle)))
            return null; // a struct that contains itself (through a pointer): left opaque
        try
        {
            Ty? ty = IsEnum(md, type) ? Enum(md, type, name) : Struct(md, type, name);
            _resolved[(md, handle)] = ty;
            return ty;
        }
        finally
        {
            _resolving.Remove((md, handle));
        }
    }

    public Ty? Reference(MetadataReader md, TypeReferenceHandle handle, byte rawTypeKind)
    {
        string full = FullName(md, handle);
        if (_byName.TryGetValue(full, out var found))
            return Definition(found.Reader, found.Handle, rawTypeKind);
        return rawTypeKind == (byte)SignatureTypeKind.ValueType ? null : Reference(full.Replace('/', '.'));
    }

    string BaseName(MetadataReader md, TypeDefinition type) => type.BaseType.Kind switch
    {
        HandleKind.TypeReference => FullName(md, (TypeReferenceHandle)type.BaseType),
        HandleKind.TypeDefinition => FullName(md, (TypeDefinitionHandle)type.BaseType),
        _ => "",
    };

    bool IsEnum(MetadataReader md, TypeDefinition type) => BaseName(md, type) == "System.Enum";

    bool IsValueType(MetadataReader md, TypeDefinition type, byte rawTypeKind)
    {
        if (rawTypeKind == (byte)SignatureTypeKind.ValueType)
            return true;
        if (rawTypeKind == (byte)SignatureTypeKind.Class)
            return false;
        string baseName = BaseName(md, type);
        return baseName is "System.ValueType" or "System.Enum";
    }

    Ty? Enum(MetadataReader md, TypeDefinition type, string name)
    {
        Ty? underlying = null;
        var values = new List<(string, long)>();
        foreach (FieldDefinitionHandle handle in type.GetFields())
        {
            FieldDefinition field = md.GetFieldDefinition(handle);
            if ((field.Attributes & FieldAttributes.Static) == 0)
                underlying = field.DecodeSignature(new Provider(this), md);
            else if ((field.Attributes & FieldAttributes.Literal) != 0 && !field.GetDefaultValue().IsNil)
            {
                Constant constant = md.GetConstant(field.GetDefaultValue());
                BlobReader blob = md.GetBlobReader(constant.Value);
                long? value = constant.TypeCode switch
                {
                    ConstantTypeCode.SByte => blob.ReadSByte(),
                    ConstantTypeCode.Byte => blob.ReadByte(),
                    ConstantTypeCode.Int16 => blob.ReadInt16(),
                    ConstantTypeCode.UInt16 => blob.ReadUInt16(),
                    ConstantTypeCode.Int32 => blob.ReadInt32(),
                    ConstantTypeCode.UInt32 => blob.ReadUInt32(),
                    ConstantTypeCode.Int64 => blob.ReadInt64(),
                    ConstantTypeCode.UInt64 => (long)blob.ReadUInt64(),
                    ConstantTypeCode.Boolean => blob.ReadBoolean() ? 1 : 0,
                    ConstantTypeCode.Char => blob.ReadChar(),
                    _ => null,
                };
                if (value != null)
                    values.Add((md.GetString(field.Name), value.Value));
            }
        }
        if (underlying == null || underlying.Kind != TyKind.Primitive)
            return null;
        return new Ty { Kind = TyKind.Enum, Name = name, Size = underlying.Size, Align = underlying.Align, Encoding = underlying.Encoding, Target = underlying, Values = values };
    }

    // A struct's fields, as ILC places them: sequential or explicit layout,
    // for structs without references. Those with references ILC lays out as
    // it likes (auto), and so do [StructLayout(Auto)] ones: size unknown.
    Ty? Struct(MetadataReader md, TypeDefinition type, string name)
    {
        if (name.StartsWith("System.Runtime.Intrinsics.", StringComparison.Ordinal) || name.StartsWith("System.Numerics.Vector", StringComparison.Ordinal)
            || name is "System.Int128" or "System.UInt128")
            return new Ty { Kind = TyKind.Struct, Name = name, Size = -1, Align = 1 }; // ILC aligns these its own way
        var fields = new List<(string Name, Ty Type, int Offset)>();
        bool hasReferences = false;
        foreach (FieldDefinitionHandle handle in type.GetFields())
        {
            FieldDefinition field = md.GetFieldDefinition(handle);
            if ((field.Attributes & FieldAttributes.Static) != 0)
                continue;
            Ty? ty = field.DecodeSignature(new Provider(this), md);
            if (ty == null)
                return null;
            hasReferences |= ty.Kind == TyKind.Reference || ty.HasReferences;
            fields.Add((md.GetString(field.Name), ty, field.GetOffset()));
        }
        TypeAttributes layoutKind = type.Attributes & TypeAttributes.LayoutMask;
        // ILC's rules (CompilerMetadataFieldLayoutAlgorithm): explicit as declared,
        // sequential for structs without references; the rest (auto, and the
        // extended layouts) aren't worked out here.
        if (hasReferences || layoutKind is not (TypeAttributes.SequentialLayout or TypeAttributes.ExplicitLayout))
            return new Ty { Kind = TyKind.Struct, Name = name, Size = -1, Align = 1, HasReferences = hasReferences };
        if (fields.Any(f => f.Type.Size < 0))
            return new Ty { Kind = TyKind.Struct, Name = name, Size = -1, Align = 1 };

        TypeLayout layout = type.GetLayout();
        int pack = layout.PackingSize == 0 ? 8 : layout.PackingSize;
        var members = new List<(string, Ty, int, int)>();
        int size = 0, align = 1;
        int? inline = InlineArrayLength(md, type);
        if (inline is int count && fields.Count == 1)
        {
            Ty element = fields[0].Type;
            align = Math.Min(element.Align, pack);
            members.Add((fields[0].Name, element, 0, count));
            size = element.Size * count;
        }
        else if (layoutKind == TypeAttributes.ExplicitLayout)
        {
            foreach (var (fieldName, ty, offset) in fields)
            {
                members.Add((fieldName, ty, offset, 1));
                size = Math.Max(size, offset + ty.Size);
                align = Math.Max(align, Math.Min(ty.Align, pack));
            }
        }
        else
        {
            foreach (var (fieldName, ty, _) in fields)
            {
                int a = Math.Min(ty.Align, pack);
                size = AlignUp(size, a);
                members.Add((fieldName, ty, size, 1));
                size += ty.Size;
                align = Math.Max(align, a);
            }
        }
        // As ILC's ComputeInstanceSize: a declared size (StructLayout.Size) is
        // kept as it is, unless the fields need more; only a struct without
        // one is rounded up to its alignment. (A struct with references, which
        // ILC would round to the pointer size, isn't described.)
        size = layout.Size != 0 ? Math.Max(layout.Size, Math.Max(size, 1)) : AlignUp(Math.Max(size, 1), align);
        return new Ty { Kind = TyKind.Struct, Name = name, Size = size, Align = align, Members = members };
    }

    sealed class Provider(Assemblies world) : ISignatureTypeProvider<Ty?, MetadataReader>
    {
        public Ty? GetPrimitiveType(PrimitiveTypeCode typeCode) => world.Primitive(typeCode);
        public Ty? GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => world.Definition(reader, handle, rawTypeKind);
        public Ty? GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) => world.Reference(reader, handle, rawTypeKind);
        public Ty? GetTypeFromSpecification(MetadataReader reader, MetadataReader context, TypeSpecificationHandle handle, byte rawTypeKind) =>
            reader.GetTypeSpecification(handle).DecodeSignature(this, context);
        public Ty? GetSZArrayType(Ty? elementType) => world.Reference((elementType?.Name ?? "?") + "[]", element: elementType, isArray: true);
        public Ty? GetArrayType(Ty? elementType, ArrayShape shape) => world.Reference((elementType?.Name ?? "?") + "[" + new string(',', shape.Rank - 1) + "]");
        public Ty? GetPointerType(Ty? elementType) => world.Pointer(elementType);
        public Ty? GetByReferenceType(Ty? elementType) => world.Pointer(elementType);
        public Ty? GetFunctionPointerType(MethodSignature<Ty?> signature) => world.Pointer(null);
        public Ty? GetGenericInstantiation(Ty? genericType, ImmutableArray<Ty?> typeArguments) =>
            genericType?.Kind == TyKind.Reference ? world.Reference(genericType.Name) : null;
        public Ty? GetGenericMethodParameter(MetadataReader genericContext, int index) => null;
        public Ty? GetGenericTypeParameter(MetadataReader genericContext, int index) => null;
        public Ty? GetModifiedType(Ty? modifier, Ty? unmodifiedType, bool isRequired) => unmodifiedType;
        public Ty? GetPinnedType(Ty? elementType) => elementType;
    }
}

/// <summary>Writes the statics as LLVM IR with debug information, and the
/// linker script that puts each class's region at its address.</summary>
sealed class IrWriter(int pointerSize)
{
    readonly StringBuilder _globals = new();
    readonly StringBuilder _metadata = new();
    readonly StringBuilder _sections = new();
    readonly List<int> _variables = [];
    readonly Dictionary<Ty, int> _types = new(ReferenceEqualityComparer.Instance);
    readonly Dictionary<string, int> _namespaces = new(StringComparer.Ordinal);
    int _next = 10, _regions;

    int Node(string text)
    {
        int id = _next++;
        _metadata.Append('!').Append(id).Append(" = ").Append(text).Append('\n');
        return id;
    }

    // LLVM's strings: printable ASCII as it is, any other byte as \XX (UTF-8).
    static string Quote(string s)
    {
        var sb = new StringBuilder("\"");
        foreach (byte b in Encoding.UTF8.GetBytes(s))
        {
            if (b is (byte)'"' or (byte)'\\' || b < ' ' || b > '~')
                sb.Append('\\').Append(b.ToString("X2"));
            else
                sb.Append((char)b);
        }
        return sb.Append('"').ToString();
    }

    int Namespace(string[] scope, int depth)
    {
        string key = string.Join("::", scope, 0, depth);
        if (_namespaces.TryGetValue(key, out int id))
            return id;
        string parent = depth > 1 ? "!" + Namespace(scope, depth - 1) : "null";
        id = Node($"!DINamespace(name: {Quote(scope[depth - 1])}, scope: {parent})");
        _namespaces[key] = id;
        return id;
    }

    string TypeRef(Ty? ty) => ty == null ? "null" : "!" + Type(ty);

    int Type(Ty ty)
    {
        if (_types.TryGetValue(ty, out int id))
            return id;
        int bits = pointerSize * 8;
        switch (ty.Kind)
        {
            case TyKind.Primitive:
                id = Node($"!DIBasicType(name: {Quote(ty.Name)}, size: {ty.Size * 8}, encoding: {ty.Encoding})");
                break;
            case TyKind.Pointer:
                id = Node($"!DIDerivedType(tag: DW_TAG_pointer_type, baseType: {TypeRef(ty.Target)}, size: {bits})");
                break;
            case TyKind.Enum:
            {
                var values = ty.Values.Select(v => Node($"!DIEnumerator(name: {Quote(v.Name)}, value: {v.Value}{(ty.Encoding == "DW_ATE_unsigned" ? ", isUnsigned: true" : "")})")).ToList();
                int elements = Node("!{" + string.Join(", ", values.Select(v => "!" + v)) + "}");
                id = Node($"!DICompositeType(tag: DW_TAG_enumeration_type, name: {Quote(ty.Name)}, size: {ty.Size * 8}, baseType: !{Type(ty.Target!)}, elements: !{elements})");
                break;
            }
            case TyKind.Struct when ty.Size < 0: // layout not worked out: a name only
                id = Node($"!DICompositeType(tag: DW_TAG_structure_type, name: {Quote(ty.Name)}, flags: DIFlagFwdDecl)");
                break;
            case TyKind.Struct:
            {
                var members = new List<int>();
                foreach (var (name, member, offset, count) in ty.Members)
                {
                    string memberType = count > 1 ? "!" + ArrayType(member, count) : "!" + Type(member);
                    members.Add(Node($"!DIDerivedType(tag: DW_TAG_member, name: {Quote(name)}, baseType: {memberType}, size: {member.Size * count * 8}, offset: {offset * 8})"));
                }
                int elements = Node("!{" + string.Join(", ", members.Select(m => "!" + m)) + "}");
                id = Node($"!DICompositeType(tag: DW_TAG_structure_type, name: {Quote(ty.Name)}, size: {ty.Size * 8}, elements: !{elements})");
                break;
            }
            default: // a reference: a pointer to what the object holds
                id = Node($"!DIDerivedType(tag: DW_TAG_pointer_type, baseType: !{ObjectType(ty)}, size: {bits})");
                break;
        }
        _types[ty] = id;
        return id;
    }

    int ArrayType(Ty element, int count)
    {
        int range = Node($"!DISubrange(count: {count})");
        return Node($"!DICompositeType(tag: DW_TAG_array_type, baseType: !{Type(element)}, size: {element.Size * count * 8}, elements: !{{!{range}}})");
    }

    // What a reference points to: strings and arrays have their length after
    // the type pointer, then the characters or the items.
    int ObjectType(Ty ty)
    {
        int bits = pointerSize * 8;
        int typePointer = Node($"!DIDerivedType(tag: DW_TAG_member, name: \"type\", baseType: !{Node($"!DIDerivedType(tag: DW_TAG_pointer_type, baseType: null, size: {bits})")}, size: {bits}, offset: 0)");
        if (ty.IsString || (ty.IsArray && ty.Target != null))
        {
            int length = Node($"!DIDerivedType(tag: DW_TAG_member, name: \"Length\", baseType: !{Node("!DIBasicType(name: \"int\", size: 32, encoding: DW_ATE_signed)")}, size: 32, offset: {bits})");
            Ty element = ty.IsString ? new Ty { Kind = TyKind.Primitive, Name = "char16_t", Size = 2, Align = 2, Encoding = "DW_ATE_UTF" } : ty.Target!;
            int range = Node("!DISubrange(count: -1)");
            int items = Node($"!DICompositeType(tag: DW_TAG_array_type, baseType: !{Type(element)}, elements: !{{!{range}}})");
            int itemsAt = ty.IsString ? bits + 32 : 2 * bits;
            int itemsMember = Node($"!DIDerivedType(tag: DW_TAG_member, name: {Quote(ty.IsString ? "Chars" : "Items")}, baseType: !{items}, offset: {itemsAt})");
            int elements = Node($"!{{!{typePointer}, !{length}, !{itemsMember}}}");
            return Node($"!DICompositeType(tag: DW_TAG_structure_type, name: {Quote(ty.Name)}, size: {itemsAt}, elements: !{elements})");
        }
        return Node($"!DICompositeType(tag: DW_TAG_structure_type, name: {Quote(ty.Name)}, size: {bits}, elements: !{{!{typePointer}}})");
    }

    readonly List<(ulong Address, string Initializer, List<(StaticsField Field, int Scope, string Expression)> Fields)> _pending = [];
    bool _built;

    public void Add(StaticsClass type)
    {
        int scope = Namespace(type.Scope, type.Scope.Length);
        if (type.Numbers is ulong numbers && type.NumberFields.Count > 0)
        {
            int size = type.NumberFields.Max(f => f.Offset + f.Type.Size);
            _pending.Add((numbers, $"[{Math.Max(size, 1)} x i8] zeroinitializer",
                [.. type.NumberFields.Select(f => (f, scope, $"!DIExpression(DW_OP_plus_uconst, {f.Offset})"))]));
        }
        if (type.Slot is ulong slot && type.ReferenceFields.Count > 0)
        {
            // The slot holds the block's address; offsets count from its start.
            _pending.Add((slot, "ptr null",
                [.. type.ReferenceFields.Select(f => (f, scope, $"!DIExpression(DW_OP_deref, DW_OP_plus_uconst, {f.Offset})"))]));
        }
    }

    // Each field as Namespace::Class::field, and as plain `field` too when no
    // other class has one of that name: what an editor asks for when the
    // mouse is over it.
    void Build()
    {
        if (_built)
            return;
        _built = true;
        var counts = _pending.SelectMany(r => r.Fields).GroupBy(f => f.Field.Name).ToDictionary(g => g.Key, g => g.Count());
        foreach (var (address, initializer, fields) in _pending)
        {
            var attached = new List<int>();
            foreach (var (field, scope, expression) in fields)
            {
                attached.Add(Variable(field, "!" + scope, expression));
                if (counts[field.Name] == 1)
                    attached.Add(Variable(field, "null", expression));
            }
            int n = _regions++;
            string attachments = string.Join("", attached.Select(v => $", !dbg !{v}"));
            _globals.Append($"@zs.{n} = global {initializer}, section \".zs.{n}\", align 1{attachments}\n");
            _sections.Append($"  .zs.{n} 0x{address:x} (NOLOAD) : {{ KEEP(*(.zs.{n})) }}\n");
        }
    }

    int Variable(StaticsField field, string scope, string expression)
    {
        int variable = Node($"distinct !DIGlobalVariable(name: {Quote(field.Name)}, scope: {scope}, file: !1, line: 0, type: !{Type(field.Type)}, isLocal: false, isDefinition: true)");
        int located = Node($"!DIGlobalVariableExpression(var: !{variable}, expr: {expression})");
        _variables.Add(located);
        return located;
    }

    public string Ir()
    {
        Build();
        return "target triple = \"thumbv7m-none-unknown-eabi\"\n\n"
        + _globals
        + "\n!llvm.dbg.cu = !{!0}\n"
        + "!llvm.module.flags = !{!2, !3}\n"
        + "!0 = distinct !DICompileUnit(language: DW_LANG_C_plus_plus, file: !1, producer: \"zero-bitcode debug-statics\", isOptimized: false, runtimeVersion: 0, emissionKind: FullDebug, globals: !4)\n"
        + "!1 = !DIFile(filename: \"statics\", directory: \"\")\n"
        + "!2 = !{i32 7, !\"Dwarf Version\", i32 4}\n"
        + "!3 = !{i32 2, !\"Debug Info Version\", i32 3}\n"
        + "!4 = !{" + string.Join(", ", _variables.Select(v => "!" + v)) + "}\n"
        + _metadata;
    }

    public string LinkerScript()
    {
        Build();
        return "SECTIONS {\n" + _sections + "}\n";
    }
}
