using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Internal.Runtime
{
    // What the compiler emits for every type, and what an object's first field
    // points to. The layout is the compiler's:
    //
    //   [this struct] [virtual method slots: pointers] [interface map: MethodTable*]
    //   [optional fields: type manager, writable data, dispatch map, finalizer,
    //    sealed virtual slots, ...]
    //
    // An optional field is a 32-bit relative pointer where the compiler uses
    // those (Linux), a full pointer otherwise (WebAssembly).
    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct MethodTable
    {
        private const uint KindMask = 0x00030000;
        private const uint ParameterizedKind = 0x00020000; // arrays, pointers, byrefs
        private const uint GenericDefinitionKind = 0x00030000; // typeof(List<>)
        private const uint HasDispatchMapFlag = 0x00040000;
        private const uint HasFinalizerFlag = 0x00100000;
        private const uint HasSealedVTableEntriesFlag = 0x00400000;
        private const uint GenericVarianceFlag = 0x00800000;
        private const uint IsGenericFlag = 0x02000000;
        private const uint ElementTypeMask = 0x7C000000;
        private const int ElementTypeShift = 26;
        private const uint ElementTypeNullable = 0x12;
        private const uint ElementTypeInterface = 0x15;
        private const uint ElementTypeByRef = 0x19;
        private const uint ValueTypePaddingMask = 0x00E0; // in the low 16 bits, for types without a component size
        private const int ValueTypePaddingShift = 5;
        private const uint NullableOffsetMask = 0x0700; // as a power of two, for a nullable
        private const int NullableOffsetShift = 8;
        private const uint HasComponentSizeFlag = 0x80000000;

        private uint _flags; // the low 16 bits are the component size, for arrays and strings
        private uint _baseSize;
        private MethodTable* _relatedType; // base type; for an array, its element type
        private ushort _numVtableSlots;
        private ushort _numInterfaces;
        private uint _hashCode;

        // The method table of T, resolved by the compiler.
        [Intrinsic]
        internal static MethodTable* Of<T>() => Of<T>();

        // Whether the compiler emitted 32-bit relative pointers in its data
        // structures (Linux) or full ones (WebAssembly).
        internal static bool SupportsRelativePointers
        {
            [Intrinsic]
            get => SupportsRelativePointers;
        }

        internal uint BaseSize => _baseSize;

        internal uint ComponentSize => (_flags & HasComponentSizeFlag) != 0 ? (ushort)_flags : 0u;

        internal bool IsParameterized => (_flags & KindMask) == ParameterizedKind;

        internal bool IsInterface => !IsParameterized && ((_flags & ElementTypeMask) >> ElementTypeShift) == ElementTypeInterface;

        // For an enum, its underlying type's: 4 sbyte, 5 byte, 6 short,
        // 7 ushort, 8 int, 9 uint, 10 long, 11 ulong (.NET's EETypeElementType).
        internal uint ElementTypeKind => (_flags & ElementTypeMask) >> ElementTypeShift;

        // EETypeElementType ends with byref, pointer and function pointer.
        internal bool IsByRefOrPointer => ElementTypeKind >= ElementTypeByRef;

        internal bool IsNullable => !IsParameterized && ((_flags & ElementTypeMask) >> ElementTypeShift) == ElementTypeNullable;

        // Of an int?: where the value is, after HasValue.
        internal uint NullableValueOffset => 1u << (int)((_flags & NullableOffsetMask) >> NullableOffsetShift);

        // The size of a struct's fields: its boxed size without the object
        // header, the method table pointer and the padding added for boxing.
        internal uint ValueTypeSize => _baseSize - (uint)(2 * sizeof(nint)) - ((_flags & ValueTypePaddingMask) >> ValueTypePaddingShift);

        internal bool HasGenericVariance => (_flags & GenericVarianceFlag) != 0;

        // ---- where an object's references are (lib/ArenaCopy.cs) ----
        //
        // For a type whose objects hold references, the compiler writes their
        // places just before the method table, in the form CoreCLR's collector
        // reads (gcdesc.h), even though zero mode has no collector:
        //
        //   [series k-1] ... [series 0] [count] [this struct]
        //
        // count > 0: each series is (size, offset), a run of references from
        // offset (counted from the object's start, where the method table
        // pointer is) whose length in bytes is size + the object's size.
        // count < 0: an array of structs holding references. One series:
        // offset, the first element's place, and -count (pointer count, skip
        // bytes) pairs, half a pointer each, that repeat to the end.
        private const uint HasPointersFlag = 0x01000000;
        private const uint RequiresAlign8Flag = 0x00001000; // low bits, types without a component size

        internal bool HasPointers => (_flags & HasPointersFlag) != 0;

        // On 32-bit targets: a field needs 8-byte alignment (a long or a
        // double). A boxed struct with one is allocated misaligned by 4
        // (RuntimeExports.RhpNewFastMisalign), so its value is aligned.
        internal bool RequiresAlign8 => (_flags & (HasComponentSizeFlag | RequiresAlign8Flag)) == RequiresAlign8Flag;

        // .NET's EETypeElementType: Boolean (2) up to Nullable (18) are structs.
        internal bool IsValueType => !IsParameterized && ElementTypeKind >= 2 && ElementTypeKind <= 18;

        // Only for HasPointers types: there is nothing before the others.
        internal nint GCSeriesCount => ((nint*)Start)[-1];

        internal nint GCSeriesSize(int series) => ((nint*)Start)[-3 - 2 * series];

        internal nint GCSeriesOffset(int series) => ((nint*)Start)[-2 - 2 * series];

        // count < 0: pair i (0, 1, ...) of the repeating pattern, which goes
        // down from where series 0's size would be.
        internal nuint GCPatternPointers(int pair) => sizeof(nint) == 8
            ? ((uint*)Start)[-6 - 2 * pair] : ((ushort*)Start)[-6 - 2 * pair];

        internal nuint GCPatternSkip(int pair) => sizeof(nint) == 8
            ? ((uint*)Start)[-5 - 2 * pair] : ((ushort*)Start)[-5 - 2 * pair];

        internal MethodTable* BaseType => IsParameterized ? null : _relatedType;

        internal MethodTable* ElementType => _relatedType;

        internal int NumInterfaces => _numInterfaces;

        internal int NumVtableSlots => _numVtableSlots;

        private byte* Start => (byte*)Unsafe.AsPointer(ref this);

        // The addresses of the type's virtual methods.
        internal nint* VTable => (nint*)(Start + sizeof(MethodTable));

        // Every interface the type implements, inherited ones included.
        internal MethodTable** InterfaceMap => (MethodTable**)(VTable + _numVtableSlots);

        private static int OptionalFieldSize => SupportsRelativePointers ? sizeof(int) : sizeof(nint);

        private static byte* ReadOptionalField(byte* field)
            => SupportsRelativePointers ? field + *(int*)field : *(byte**)field;

        // Where the address of the type's Type is, or 0 if it has none yet
        // (see Type.Of). The writable data comes second, after the type manager.
        internal nint* RuntimeTypeSlot
            => (nint*)ReadOptionalField((byte*)(InterfaceMap + _numInterfaces) + OptionalFieldSize);

        // The dispatch map comes third, after the type manager and writable data.
        private byte* DispatchMapField => (byte*)(InterfaceMap + _numInterfaces) + 2 * OptionalFieldSize;

        // Which of the type's methods implements which interface method; null
        // if the type itself implements none.
        internal DispatchMap* DispatchMap
            => (_flags & HasDispatchMapFlag) != 0 ? (DispatchMap*)ReadOptionalField(DispatchMapField) : null;

        // An instantiated generic type (IEnumerable<string>) has two more
        // optional fields after the sealed virtual slots: its generic
        // definition (IEnumerable<T>) and its type arguments.
        internal bool IsGeneric => (_flags & IsGenericFlag) != 0;

        internal bool IsGenericDefinition => (_flags & KindMask) == GenericDefinitionKind;

        private byte* GenericDefinitionField
        {
            get
            {
                byte* at = DispatchMapField;
                if ((_flags & HasDispatchMapFlag) != 0)
                    at += OptionalFieldSize;
                if ((_flags & HasFinalizerFlag) != 0)
                    at += OptionalFieldSize;
                if ((_flags & HasSealedVTableEntriesFlag) != 0)
                    at += OptionalFieldSize;
                return at;
            }
        }

        internal MethodTable* GenericDefinition
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            get => (MethodTable*)ReadOptionalField(GenericDefinitionField);
        }

        // A generic definition with the variance flag has, where an
        // instantiation has its definition, a byte per type parameter saying
        // how it varies: 1 covariant (out T), 2 contravariant (in T), 0x20
        // only for arrays (IList<T> and ICollection<T>: a string[] is an
        // IList<object>, a List<string> isn't).
        // (The same slot GenericDefinition reads, so it shares that code.)
        internal byte* GenericVariance
            => (_flags & GenericVarianceFlag) != 0 && !IsGeneric ? (byte*)GenericDefinition : null;

        // A generic definition's base size is its number of type parameters.
        // With one, the field after the definition is the argument itself;
        // with several, it points to a list of them.
        internal MethodTable* FirstGenericArgument
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            get => (MethodTable*)ReadOptionalField(GenericDefinitionField + OptionalFieldSize);
        }

        internal MethodTable* GenericArgument(uint arity, int index)
            => arity == 1 ? FirstGenericArgument
                : (MethodTable*)ReadOptionalField((byte*)FirstGenericArgument + index * OptionalFieldSize);

        // Virtual methods that can't be overridden any further aren't in the
        // vtable; they're in a table of their own, of relative or full pointers
        // like the optional fields.
        internal nint SealedVirtualSlot(int index)
        {
            if ((_flags & HasSealedVTableEntriesFlag) == 0)
                return 0;
            byte* field = DispatchMapField;
            if ((_flags & HasDispatchMapFlag) != 0)
                field += OptionalFieldSize;
            if ((_flags & HasFinalizerFlag) != 0)
                field += OptionalFieldSize;
            byte* table = ReadOptionalField(field);
            return (nint)ReadOptionalField(table + index * OptionalFieldSize);
        }
    }

    // Layout defined by the compiler: four counts, then the entries, standard
    // ones first.
    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct DispatchMap
    {
        internal struct Entry
        {
            public ushort InterfaceIndex;      // into the type's interface map
            public ushort InterfaceMethodSlot; // which method of that interface
            public ushort ImplMethodSlot;      // the implementing method's slot on the type
        }

        public ushort StandardEntryCount;      // methods implemented by the class
        public ushort DefaultEntryCount;       // default implementations from interfaces
        public ushort StandardStaticEntryCount;
        public ushort DefaultStaticEntryCount;

        internal Entry* Entries => (Entry*)((byte*)Unsafe.AsPointer(ref this) + 4 * sizeof(ushort));
    }

}

namespace System.Runtime.CompilerServices
{
    // Gives access to an object's memory after its method table pointer. The
    // compiler finds it by this name (in its thunks for boxed generic structs).
    internal class RawData
    {
        public byte Data;
    }
}
