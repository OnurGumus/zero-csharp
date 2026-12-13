// The native representation of the subset that needs no marshaller. Compute
// it for ILP32, LP64 and LLP64: even a zero library built on a 64-bit host can
// end up in a 32-bit program. No host Marshal or runtime metadata involved.
using Microsoft.CodeAnalysis;

namespace ZeroCSharp.Layouts;

internal sealed class Layout(int pointerSize, int longSize)
{
    const string Interop = "System.Runtime.InteropServices.";
    public static AttributeData? Attribute(ISymbol symbol, string name)
        => symbol.GetAttributes().FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == Interop + name + "Attribute");

    public static int Argument(AttributeData? attribute)
        => attribute is { ConstructorArguments.Length: 1 } && attribute.ConstructorArguments[0].Value is int n ? n : -1;

    internal record struct Shape(int Size, int Alignment);
    sealed record Structure(Shape Shape, Dictionary<string, int> Offsets);
    readonly Dictionary<ITypeSymbol, Structure> cache = new(SymbolEqualityComparer.Default);

    public int OffsetOf(ITypeSymbol type, string field)
    {
        if (Measure(type).Offsets.TryGetValue(field, out int offset)) return offset;
        throw new ArgumentException($"{type} has no instance field named '{field}'");
    }

    Structure Measure(ITypeSymbol type)
    {
        if (cache.TryGetValue(type, out var cached)) return cached;
        if (type is not INamedTypeSymbol { TypeKind: TypeKind.Struct } t || t.IsGenericType)
            throw new ArgumentException($"{type} must be a non-generic struct");
        if (!t.IsUnmanagedType) throw new ArgumentException($"{type} contains managed fields");
        if (t.DeclaringSyntaxReferences.Length == 0)
            throw new ArgumentException($"the declaration of {type} is needed to read its layout");
        if (t.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == "System.Runtime.CompilerServices.InlineArrayAttribute"))
            throw new ArgumentException($"inline array {type} is not supported");

        AttributeData? layout = Attribute(t, "StructLayout");
        AttributeData? extended = Attribute(t, "ExtendedLayout");
        int kind = layout == null ? 0 : Argument(layout);
        if (kind is not (0 or 2) || extended != null && Argument(extended) is not (0 or 1))
            throw new ArgumentException($"{type} has no supported fixed layout");
        int pack = 0, size = 0;
        if (layout != null)
            foreach (var arg in layout.NamedArguments)
            {
                if (arg.Key == "Pack") pack = (int)arg.Value.Value!;
                if (arg.Key == "Size") size = (int)arg.Value.Value!;
            }
        if (pack == 0) pack = 8;
        if (pack < 1 || (pack & (pack - 1)) != 0 || size < 0)
            throw new ArgumentException($"invalid Pack or Size on {type}");
        var offsets = new Dictionary<string, int>(StringComparer.Ordinal);
        int end = 0, alignment = 1;
        foreach (var f in t.GetMembers().OfType<IFieldSymbol>().Where(f => !f.IsStatic))
        {
            if (f.IsFixedSizeBuffer || f.RefKind != RefKind.None || Attribute(f, "MarshalAs") != null)
                throw new ArgumentException($"{f} needs special marshalling");
            var part = Field(f.Type);
            int align = Math.Min(part.Alignment, pack);
            alignment = Math.Max(alignment, align);
            int start = kind == 2 ? Argument(Attribute(f, "FieldOffset"))
                : Argument(extended) == 1 ? 0 : Alignment.RoundUp(end, align);
            if (start < 0 || start > int.MaxValue - part.Size)
                throw new ArgumentException($"invalid or overflowing offset of {f}");
            offsets[f.Name] = start;
            end = Math.Max(end, start + part.Size);
        }
        int bytes = size == 0 ? Alignment.RoundUp(end, alignment) : Math.Max(size, end);
        if (bytes < 0) throw new ArgumentException($"size of {type} overflows");
        return cache[t] = new Structure(new Shape(Math.Max(1, bytes), alignment), offsets);
    }

    public Shape Field(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol { EnumUnderlyingType: {} underlying }) type = underlying;
        int size = type.SpecialType switch
        {
            SpecialType.System_Byte or SpecialType.System_SByte => 1,
            SpecialType.System_Int16 or SpecialType.System_UInt16 => 2,
            SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Single => 4,
            SpecialType.System_Int64 or SpecialType.System_UInt64 or SpecialType.System_Double => 8,
            SpecialType.System_IntPtr or SpecialType.System_UIntPtr => pointerSize,
            _ when type.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer => pointerSize,
            _ => 0
        };
        if (size != 0) return new Shape(size, size);
        if (type.SpecialType != SpecialType.None || !type.IsUnmanagedType)
            throw new ArgumentException($"{type} is not a supported blittable field");
        // SDK references expose the neutral core. The final native build
        // substitutes the LLP64 core on Windows and UEFI.
        if (type.ToDisplayString() is Interop + "CLong" or Interop + "CULong")
            return new Shape(longSize, longSize);
        return Measure(type).Shape;
    }
}
