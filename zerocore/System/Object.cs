#nullable enable annotations
using Internal.Runtime.CompilerHelpers;
using System.Runtime;
using System.Runtime.CompilerServices;
using Internal.Runtime;
using System.Runtime.InteropServices;

namespace System
{
    // Every object starts with a pointer to its type's method table. The
    // compiler finds the field by this name, .NET's: the thunk it makes to call
    // a shared generic struct's method on a boxed one reads it.
    public unsafe class Object
    {
        internal MethodTable* m_pEEType;

        public Object() { }

        // What records, anonymous types and EqualityComparer<T> build on.
        // An object is equal only to itself, its hash is its address (objects
        // never move), and with no type names there is nothing better to
        // print than "object".
        public virtual bool Equals(object? obj) => (object)this == obj;

        public virtual int GetHashCode() => RuntimeHelpers.GetHashCode(this);

        public virtual string ToString() => "object";

        public Type GetType() => Type.Of(m_pEEType);

        public static bool ReferenceEquals(object? a, object? b) => a == b;

        public static bool Equals(object? a, object? b) => a == b || (a != null && b != null && a.Equals(b));
    }

    // A struct is equal to another of the same type whose fields are equal, as
    // in .NET. Where the bytes decide that (numbers, bools, nested structs of
    // them, no gaps between fields) the bytes are compared. Otherwise the
    // compiler overrides __GetFieldHelper in the struct (.NET's NativeAOT
    // contract) to list its fields, and each is compared where it is, by its
    // own rule: a reference by its Equals (two equal strings at different
    // addresses are equal), a float or double as float.Equals and
    // double.Equals do (0.0 equals -0.0, NaN equals NaN), a nested struct or
    // Nullable field likewise, field by field, or by its own Equals if it
    // has one. The same for GetHashCode.
    //
    // The walk allocates nothing. A struct's own Equals, GetHashCode,
    // ToString or CompareTo(object) is called on a copy boxed on the stack;
    // only a program's own struct that overrides Equals(object) gets a real
    // box as the argument, as in .NET (see Boxes, which says when exactly).
    public abstract unsafe class ValueType
    {
        // What __GetFieldHelper returns for a struct compared by its bytes,
        // and the index that asks it for the number of fields.
        private const int UseFastHelper = -1;
        private const int GetNumFields = -1;

        // The compiler overrides this in every struct whose bytes don't decide
        // its equality (the name and signature are its contract). Given
        // GetNumFields it returns the number of fields; given a field's index,
        // that field's offset, and its type in type: object's for every
        // reference, an enum's underlying type for an enum.
        internal virtual int __GetFieldHelper(int index, out MethodTable* type)
        {
            type = null;
            return UseFastHelper;
        }

        public override bool Equals(object? obj)
        {
            if (obj == null || obj.m_pEEType != m_pEEType)
                return false;
            return FieldsEqual(m_pEEType, ref Unsafe.As<RawData>(this).Data, ref Unsafe.As<RawData>(obj).Data);
        }

        public override int GetHashCode() => FieldsHash(m_pEEType, ref Unsafe.As<RawData>(this).Data);

        // A type's __GetFieldHelper, without one of its objects: the
        // compiler's override only works out field addresses from `this`,
        // never reading them, so an object that is just the method table
        // pointer will do.
        private static int FieldHelper(MethodTable* type, int index, out MethodTable* fieldType)
        {
            nint* header = stackalloc nint[2];
            header[0] = (nint)type;
            header[1] = 0;
            nint address = (nint)header;
            return Unsafe.As<nint, ValueType>(ref address).__GetFieldHelper(index, out fieldType);
        }

        // Equal by ValueType's rule, for a struct of the given type at a and b.
        internal static bool FieldsEqual(MethodTable* type, ref byte a, ref byte b)
        {
            int fields = FieldHelper(type, GetNumFields, out _);
            if (fields == UseFastHelper)
                return BytesEqual(ref a, ref b, type->ValueTypeSize);
            for (int i = 0; i < fields; i++)
            {
                int offset = FieldHelper(type, i, out MethodTable* fieldType);
                if (!FieldEquals(fieldType, ref Unsafe.Add(ref a, offset), ref Unsafe.Add(ref b, offset)))
                    return false;
            }
            return true;
        }

        internal static int FieldsHash(MethodTable* type, ref byte data)
        {
            int fields = FieldHelper(type, GetNumFields, out _);
            if (fields == UseFastHelper)
                return Number.HashBytes((byte*)Unsafe.AsPointer(ref data), (int)type->ValueTypeSize);
            uint hash = 2166136261;
            for (int i = 0; i < fields; i++)
            {
                int offset = FieldHelper(type, i, out MethodTable* fieldType);
                hash = (hash ^ (uint)FieldHash(fieldType, ref Unsafe.Add(ref data, offset))) * 16777619;
            }
            return (int)hash;
        }

        // Equals and GetHashCode of a struct field: its own, if it has them, or
        // ValueType's, field by field where the struct is.
        internal static bool StructEquals(MethodTable* type, ref byte a, ref byte b)
        {
            if (type->ElementTypeKind != NullableKind && OverridesEquals(type))
                return Boxes.Equal(type, ref a, ref b);
            return FieldsEqual(type, ref a, ref b);
        }

        internal static int StructHash(MethodTable* type, ref byte data)
        {
            if (type->ElementTypeKind != NullableKind && OverridesHash(type))
                return Boxes.Hash(type, ref data);
            return FieldsHash(type, ref data);
        }

        // Whether a struct has its own Equals or GetHashCode: its method
        // table's entry for it differs from that of a struct without. The
        // entry is the first one where a struct that has its own differs. A
        // struct has no virtual methods of its own, so the entries line up.
        // (Worked out on each call: a static would need a static constructor,
        // which costs every program that compares a struct.)
        internal static bool OverridesEquals(MethodTable* type) => Overrides(type, MethodTable.Of<OwnEquals>());

        internal static bool OverridesHash(MethodTable* type) => Overrides(type, MethodTable.Of<OwnHash>());

        private static bool Overrides(MethodTable* type, MethodTable* reference) => Own(type, reference) != 0;

        // The struct's own method in the entry, or 0.
        private static nint Own(MethodTable* type, MethodTable* reference)
        {
            MethodTable* plain = MethodTable.Of<NoOverrides>();
            for (int i = 0; i < plain->NumVtableSlots && i < reference->NumVtableSlots; i++)
            {
                if (reference->VTable[i] != plain->VTable[i])
                    return type->VTable[i] != plain->VTable[i] ? type->VTable[i] : 0;
            }
            return 0;
        }

        // A struct's own GetHashCode (a method that takes its box as `this`),
        // or 0. For EqualityComparer<T>, which hashes the bytes of a struct
        // the compiler says compare by them (it looks at Equals only) unless
        // the struct has its own. Called through this pointer rather than the
        // method table, so a program that hashes such structs doesn't get
        // ValueType's field walk, and with it the compiler's __GetFieldHelper
        // in every struct it has.
        internal static nint OwnHashCode(MethodTable* type) => Own(type, MethodTable.Of<OwnHash>());

        private struct NoOverrides { public int Value; }

#pragma warning disable CS0659 // Equals without GetHashCode: on purpose, see Overrides
        private struct OwnEquals
        {
            public int Value;
            public override bool Equals(object? obj) => obj is OwnEquals other && other.Value == Value;
        }
#pragma warning restore CS0659

        private struct OwnHash
        {
            public int Value;
            public override int GetHashCode() => Value;
        }

        // .NET's EETypeElementType of a field's type.
        private const uint SingleKind = 14, DoubleKind = 15, StructKind = 16, NullableKind = 18, ClassKind = 20;

        private static bool FieldEquals(MethodTable* type, ref byte a, ref byte b)
        {
            uint kind = type->ElementTypeKind;
            // float.Equals and double.Equals, on the bits: equal bits, two
            // zeros of either sign, or two NaNs. (Without floating-point
            // math, which a 6502 would need a library for.)
            if (kind == SingleKind)
            {
                uint x = Unsafe.As<byte, uint>(ref a), y = Unsafe.As<byte, uint>(ref b);
                return x == y || ((x | y) << 1) == 0
                    || ((x & 0x7FFFFFFF) > 0x7F800000 && (y & 0x7FFFFFFF) > 0x7F800000);
            }
            if (kind == DoubleKind)
            {
                ulong x = Unsafe.As<byte, ulong>(ref a), y = Unsafe.As<byte, ulong>(ref b);
                return x == y || ((x | y) << 1) == 0
                    || ((x & 0x7FFFFFFFFFFFFFFF) > 0x7FF0000000000000 && (y & 0x7FFFFFFFFFFFFFFF) > 0x7FF0000000000000);
            }
            if (kind == StructKind || kind == NullableKind)
                return StructEquals(type, ref a, ref b);
            if (kind >= ClassKind)
            {
                object x = Unsafe.As<byte, object>(ref a);
                object y = Unsafe.As<byte, object>(ref b);
                return x == null ? y == null : x.Equals(y);
            }
            return BytesEqual(ref a, ref b, type->ValueTypeSize);
        }

        // float.GetHashCode and double.GetHashCode, on the bits likewise.
        private static int FieldHash(MethodTable* type, ref byte data)
        {
            uint kind = type->ElementTypeKind;
            if (kind == SingleKind)
            {
                uint bits = Unsafe.As<byte, uint>(ref data);
                if (((bits - 1) & 0x7FFFFFFF) >= 0x7F800000)
                    bits &= 0x7F800000;
                return (int)bits;
            }
            if (kind == DoubleKind)
            {
                ulong bits = Unsafe.As<byte, ulong>(ref data);
                if (((bits - 1) & 0x7FFFFFFFFFFFFFFF) >= 0x7FF0000000000000)
                    bits &= 0x7FF0000000000000;
                return unchecked((int)bits ^ (int)(bits >> 32));
            }
            if (kind == StructKind || kind == NullableKind)
                return StructHash(type, ref data);
            if (kind >= ClassKind)
            {
                object x = Unsafe.As<byte, object>(ref data);
                return x == null ? 0 : x.GetHashCode();
            }
            return Number.HashBytes((byte*)Unsafe.AsPointer(ref data), (int)type->ValueTypeSize);
        }

        internal static bool BytesEqual(ref byte a, ref byte b, uint size)
        {
            for (uint i = 0; i < size; i++)
            {
                if (Unsafe.Add(ref a, (nint)i) != Unsafe.Add(ref b, (nint)i))
                    return false;
            }
            return true;
        }

        // .NET's Comparer.Default, for two objects that aren't null.
        internal static int CompareObjects(object a, object b)
        {
            if (a == b)
                return 0;
            if (a is IComparable first)
                return first.CompareTo(b);
            if (b is IComparable second)
                return -second.CompareTo(a);
            ThrowHelpers.Fail(RuntimeFailure.Argument, "At least one object must implement IComparable.");
            return 0;
        }
    }

    // A struct's own virtual methods (Equals, GetHashCode, ToString,
    // CompareTo(object)), called on a copy of it boxed on the stack: a method
    // table pointer, then the bytes, as a boxed struct is laid out, with the
    // bytes 8-byte aligned (as a boxed long's are on a 32-bit target). Only as
    // `this`, which a struct's method sees as a reference to the bytes and
    // can't keep. The argument of a struct's own Equals(object) or
    // CompareTo(object) is a copy on the stack too when the struct is one of
    // zerocore's (IKeepsNoArgument: decimal, DateTime, TimeSpan, Guid,
    // tuples...) or the method is ValueType's; for any other struct, whose
    // method could keep its argument, it is a real box from the current
    // allocator, as .NET boxes it. That is the one case that allocates: a
    // struct of the program's own that overrides Equals(object) (or has
    // only the non-generic IComparable) and doesn't implement IEquatable<T>
    // (IComparable<T>), compared by EqualityComparer<T>.Default
    // (Comparer<T>.Default) or as a field of a struct compared by
    // ValueType's rules. A struct too big for a small stack (a C64's, a
    // fiber's) is copied to held memory, freed on return or a caught throw.
    internal static unsafe class Boxes
    {
        private const int OnStack = 48;

        // Room for the method table pointer, the bytes, and moving them to
        // an 8-byte boundary.
        private static int Size(MethodTable* type) => sizeof(nint) + (int)type->ValueTypeSize + 7;

        // Only calls under a catch mark need cleanup on a throw. Remember
        // the choice across the call: it could install the first mark.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static byte* Allocate(byte* small, int count, int size, out bool held)
        {
            held = false;
            if (size <= OnStack) return small;
            held = CatchFrames.s_throw != null;
            return held ? (byte*)HeldMemory.Alloc(count, size)
                : (byte*)NativeMemory.Alloc(checked((nuint)count * (nuint)size));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Release(byte* small, byte* memory, bool held)
        {
            if (memory == small) return;
            if (held) HeldMemory.Free(memory);
            else NativeMemory.Free(memory);
        }

        private static object Box(byte* memory, MethodTable* type, ref byte data)
        {
            byte* box = memory + ((8 - (int)(((nint)memory + sizeof(nint)) & 7)) & 7);
            *(MethodTable**)box = type;
            byte* target = box + sizeof(nint);
            for (uint i = 0; i < type->ValueTypeSize; i++)
                target[i] = Unsafe.Add(ref data, (nint)i);
            nint address = (nint)box;
            return Unsafe.As<nint, object>(ref address);
        }

        // A box that can outlive the call (RhBox, with a long's alignment on a
        // 32-bit target).
        private static object Kept(MethodTable* type, ref byte data)
        {
            object box = sizeof(nint) == 4 ? RuntimeExports.RhpNewFastMisalign(type) : RuntimeExports.RhpNewFast(type);
            ref byte target = ref Unsafe.As<RawData>(box).Data;
            for (uint i = 0; i < type->ValueTypeSize; i++)
                Unsafe.Add(ref target, (nint)i) = Unsafe.Add(ref data, (nint)i);
            return box;
        }

        // Equals of two structs, called on a: with b boxed on the stack too
        // where the method keeps nothing (ValueType's, zerocore's), with a
        // real box of b otherwise.
        // Called through the method table, not FieldsEqual directly, so a
        // program whose structs all have their own Equals doesn't get the
        // field walk and the compiler's __GetFieldHelper for every struct.
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool Equal(MethodTable* type, ref byte a, ref byte b)
        {
            if (ValueType.OverridesEquals(type) && !KeepsNoArgument(type))
                return Equal(type, ref a, Kept(type, ref b));
            int size = Size(type);
            byte* small = stackalloc byte[2 * OnStack];
            byte* memory = Allocate(small, 2, size, out bool held);
            bool equal = Box(memory, type, ref a).Equals(Box(memory + size, type, ref b));
            Release(small, memory, held);
            return equal;
        }

        // The struct's Equals(object), with any object.
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool Equal(MethodTable* type, ref byte data, object other)
        {
            byte* small = stackalloc byte[OnStack];
            byte* memory = Allocate(small, 1, Size(type), out bool held);
            bool equal = Box(memory, type, ref data).Equals(other);
            Release(small, memory, held);
            return equal;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static int Hash(MethodTable* type, ref byte data)
        {
            byte* small = stackalloc byte[OnStack];
            byte* memory = Allocate(small, 1, Size(type), out bool held);
            int hash = Box(memory, type, ref data).GetHashCode();
            Release(small, memory, held);
            return hash;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static int Hash(MethodTable* type, ref byte data, nint method)
        {
            byte* small = stackalloc byte[OnStack];
            byte* memory = Allocate(small, 1, Size(type), out bool held);
            int hash = ((delegate*<object, int>)method)(Box(memory, type, ref data));
            Release(small, memory, held);
            return hash;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string Text(MethodTable* type, ref byte data)
        {
            byte* small = stackalloc byte[OnStack];
            byte* memory = Allocate(small, 1, Size(type), out bool held);
            string text = Box(memory, type, ref data).ToString();
            Release(small, memory, held);
            return text;
        }

        // Comparer<T>.Default for a struct without IComparable<T>: its
        // non-generic IComparable, as .NET's (both sides are the same type,
        // so if a has none, neither has b).
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static int Compare(MethodTable* type, ref byte a, ref byte b)
        {
            if (!TypeCast.Implements(type, MethodTable.Of<IComparable>()))
            {
                ThrowHelpers.Fail(RuntimeFailure.Argument, "At least one object must implement IComparable.");
                return 0;
            }
            int size = Size(type);
            bool kept = !KeepsNoArgument(type);
            byte* small = stackalloc byte[2 * OnStack];
            byte* memory = Allocate(small, 2, size, out bool held);
            object other = kept ? Kept(type, ref b) : Box(memory + size, type, ref b);
            int order = ((IComparable)Box(memory, type, ref a)).CompareTo(other);
            Release(small, memory, held);
            return order;
        }

        // A struct whose Equals(object) and CompareTo(object) keep nothing.
        private static bool KeepsNoArgument(MethodTable* type)
            => TypeCast.Implements(type, MethodTable.Of<IKeepsNoArgument>());
    }

    // Says a struct's Equals(object) and CompareTo(object) don't keep their
    // argument: zerocore's own, which Boxes then hands a copy on the stack.
    internal interface IKeepsNoArgument
    {
    }

    // With no names registered (Enum.cs), an enum prints its number.
    public abstract unsafe partial class Enum : ValueType
    {
        public override string ToString() => s_format == null ? DecimalText() : s_format(this);

        private string DecimalText()
        {
            ref byte data = ref Unsafe.As<RawData>(this).Data;
            switch (m_pEEType->ElementTypeKind)
            {
                case 3: // Char (IL)
                case 7: return Number.FormatUInt64(Unsafe.As<byte, ushort>(ref data));
                case 4: return Number.FormatInt64(Unsafe.As<byte, sbyte>(ref data));
                case 5: return Number.FormatUInt64(data);
                case 6: return Number.FormatInt64(Unsafe.As<byte, short>(ref data));
                case 8: return Number.FormatInt64(Unsafe.As<byte, int>(ref data));
                case 9: return Number.FormatUInt64(Unsafe.As<byte, uint>(ref data));
                case 10: return Number.FormatInt64(Unsafe.As<byte, long>(ref data));
                case 11: return Number.FormatUInt64(Unsafe.As<byte, ulong>(ref data));
                case 12: return Number.FormatInt64(Unsafe.As<byte, nint>(ref data));
                case 13: return Number.FormatUInt64(Unsafe.As<byte, nuint>(ref data));
                default: return Number.FormatUInt64(data); // Boolean (IL)
            }
        }
    }

    // The fields have .NET's names: the compiler looks up "value" to lay out
    // a boxed Nullable<T>'s method table.
    public struct Nullable<T> where T : struct
    {
        private readonly bool hasValue;
        private T value;

        public Nullable(T value)
        {
            hasValue = true;
            this.value = value;
        }

        public readonly bool HasValue => hasValue;

        public readonly T Value
        {
            get
            {
                if (!hasValue)
                    Environment.FailFast("Nullable object must have a value");
                return value;
            }
        }

        public readonly T GetValueOrDefault() => value;

        public readonly T GetValueOrDefault(T defaultValue) => hasValue ? value : defaultValue;

        public static implicit operator T?(T value) => new T?(value);

        public static explicit operator T(T? value) => value!.Value;

        // .NET's overrides. Without them, calling one would box the Nullable
        // itself, which zero mode refuses. These call T's, on a copy of the
        // value boxed on the stack (Boxes), where .NET boxes it on the heap.
        public override bool Equals(object? other)
        {
            if (!hasValue)
                return other == null;
            unsafe { return other != null && Boxes.Equal(MethodTable.Of<T>(), ref Unsafe.As<T, byte>(ref value), other); }
        }

        public override int GetHashCode()
        {
            unsafe { return hasValue ? Boxes.Hash(MethodTable.Of<T>(), ref Unsafe.As<T, byte>(ref value)) : 0; }
        }

        public override string ToString()
        {
            unsafe { return hasValue ? Boxes.Text(MethodTable.Of<T>(), ref Unsafe.As<T, byte>(ref value)) : ""; }
        }
    }

    public struct RuntimeTypeHandle
    {
        internal nint _value; // the type's MethodTable*
    }

    public struct RuntimeMethodHandle
    {
        private nint _value;
    }

    public struct RuntimeFieldHandle
    {
        private nint _value;
    }

    public interface IDisposable
    {
        void Dispose();
    }

    // The fields and the Initialize methods are the compiler's contract for
    // creating and invoking delegates.
    public abstract partial class Delegate
    {
        private object? _firstParameter;
        private object? _helperObject;
        private nint _extraFunctionPointerOrData;
        private nint _functionPointer;

        /// <summary>The object an instance method is called on, or the first
        /// argument a closed static delegate binds; null for a static method
        /// (as .NET).</summary>
        public object? Target => _firstParameter is Invocation list ? list.Items[list.Items.Length - 1].Target :
            _firstParameter == (object)this ? _helperObject : _firstParameter;

        // A delegate to an instance method: call _functionPointer with _firstParameter as `this`.
        private void InitializeClosedInstance(object firstParameter, nint functionPointer)
        {
            if (firstParameter == null)
                Environment.FailFast("Delegate to an instance method needs a non-null target");
            _functionPointer = functionPointer;
            _firstParameter = firstParameter;
        }

        // A delegate to a static method: the thunk receives the delegate as `this`
        // and calls the real method, stored in _extraFunctionPointerOrData.
        private void InitializeOpenStaticThunk(object firstParameter, nint functionPointer, nint functionPointerThunk)
        {
            _firstParameter = this;
            _functionPointer = functionPointerThunk;
            _extraFunctionPointerOrData = functionPointer;
        }

        // A delegate to a static method with its first argument bound (F#'s
        // `fun () -> f x` as an Action, C#'s `obj.ExtensionMethod` as a
        // delegate): the thunk receives the delegate as `this`, and calls the
        // method, in _extraFunctionPointerOrData, with _helperObject first.
        private void InitializeClosedStaticThunk(object firstParameter, nint functionPointer, nint functionPointerThunk)
        {
            _extraFunctionPointerOrData = functionPointer;
            _helperObject = firstParameter;
            _functionPointer = functionPointerThunk;
            _firstParameter = this;
        }
    }

    public abstract class MulticastDelegate : Delegate { }

    public delegate void Action();
    public delegate void Action<in T>(T arg);
    public delegate void Action<in T1, in T2>(T1 arg1, T2 arg2);
    public delegate TResult Func<out TResult>();
    public delegate TResult Func<in T, out TResult>(T arg);
    public delegate TResult Func<in T1, in T2, out TResult>(T1 arg1, T2 arg2)
        where T1 : allows ref struct where T2 : allows ref struct where TResult : allows ref struct;
    public delegate TResult Func<in T1, in T2, in T3, out TResult>(T1 arg1, T2 arg2, T3 arg3)
        where T1 : allows ref struct where T2 : allows ref struct where T3 : allows ref struct
        where TResult : allows ref struct;
}
