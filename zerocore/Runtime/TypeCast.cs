#nullable enable annotations
using Internal.Runtime.CompilerHelpers;
using System.Runtime.CompilerServices;
using Internal.Runtime;

namespace System.Runtime
{
    // The compiler calls these for `is`, `as`, casts, and for storing into
    // arrays of reference types. IsInstanceOf* return the object or null;
    // CheckCast* throw InvalidCastException, as .NET does.
    //
    // Supported: casts to classes and to interfaces, and to array types: an
    // array's exact type, and by covariance an array of classes (string[] as
    // object[], string[][] as object[][]). Not supported, and reported as such
    // instead of giving a wrong answer: generic variance (IEnumerable<string>
    // as IEnumerable<object>, a Func<string> cast to a Func<object>) and the
    // generic interfaces of arrays (a string[] as an IList<object>). The
    // compiler answers `is` and `as` for a sealed class (a delegate type)
    // itself, with an exact comparison: those say no, with no stop.
    internal static unsafe class TypeCast
    {
        private static object? IsInstanceOfClass(MethodTable* target, object? obj)
        {
            if (obj == null || IsDerivedFrom(obj.m_pEEType, target))
                return obj;
            // A generic delegate type is a class that can be variant (a
            // Func<string> is a Func<object>); no other class is. The program
            // stops saying so, instead of an answer .NET wouldn't give. (The
            // compiler answers `is` and `as` for a sealed delegate type
            // itself, so only a cast gets here.)
            if (target->HasGenericVariance)
                ThrowHelpers.Fail(RuntimeFailure.InvalidCast, "Casts that need generic variance aren't supported");
            return null;
        }

        private static object? IsInstanceOfInterface(MethodTable* target, object? obj)
        {
            if (obj == null || ImplementsOrFails(obj.m_pEEType, target))
                return obj;
            return null;
        }

        private static object? IsInstanceOfAny(MethodTable* target, object? obj)
        {
            if (obj == null)
                return null;
            if (target->IsInterface)
                return IsInstanceOfInterface(target, obj);
            if (!target->IsParameterized)
                return IsInstanceOfClass(target, obj);

            if (ArrayFits(obj.m_pEEType, target))
                return obj;
            ArrayMayVary(obj.m_pEEType, target);
            return null;
        }

        // A string[,] is no object[]. An array's base size grows with its rank.
        private static bool SameArrayShape(MethodTable* type, MethodTable* target)
            => type->IsParameterized && type->ElementTypeKind == target->ElementTypeKind
                && type->BaseSize == target->BaseSize
                && (type->ElementTypeKind == SzArrayKind || type->ElementTypeKind == ArrayKind);

        // Whether an object of array type `type` is a `target`, an array
        // type: the same type, or by covariance, as in .NET, an array of
        // classes as an array of their base class or interface (a string[] is
        // an object[] and an IComparable[]), and an array of arrays as an
        // array of arrays they are (a string[][] is an object[][]). Storing
        // into one checks each element (StelemRef), and a Span or Memory over
        // one checks the array's type (ArrayTypeCheck), so that stays safe.
        private static bool ArrayFits(MethodTable* type, MethodTable* target)
        {
            if (type == target)
                return true;
            if (!SameArrayShape(type, target))
                return false;
            MethodTable* from = type->ElementType, to = target->ElementType;
            // An array of structs matches no other array type (.NET also lets
            // int[] pass as uint[], and an enum's array as its underlying
            // type's; not here), nor does an array of pointers.
            if (from == to || !IsReference(from) || !IsReference(to))
                return false;
            if (to->IsInterface)
                return Implements(from, to);
            if (to->IsParameterized)
                return ArrayFits(from, to);
            // An array of interfaces is an object[] (an interface's method
            // table has no base type to follow).
            if (from->IsInterface)
                return to->BaseType == null;
            return IsDerivedFrom(from, to);
        }

        // type is no array of target's kind by ArrayFits: stop where generic
        // variance, which it doesn't follow, could make it one (an
        // IEnumerable<string>[] is an IEnumerable<object>[]). Not part of
        // ArrayFits, so the variance code is only linked by casts.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ArrayMayVary(MethodTable* type, MethodTable* target)
        {
            // One-dimensional arrays of an interface and of a class (not of
            // arrays of them: those are answered no).
            if (type->ElementTypeKind != SzArrayKind || target->ElementTypeKind != SzArrayKind)
                return;
            MethodTable* from = type->ElementType, to = target->ElementType;
            if (to->IsInterface && !from->IsParameterized && IsReference(from))
                ImplementsOrFails(from, to);
        }

        private static bool IsInstanceOfException(MethodTable* target, object? obj)
            => IsInstanceOfClass(target, obj) != null;

        private static object? CheckCastClass(MethodTable* target, object? obj)
            => Checked(IsInstanceOfClass(target, obj), obj);

        private static object? CheckCastClassSpecial(MethodTable* target, object? obj)
            => Checked(IsInstanceOfClass(target, obj), obj);

        private static object? CheckCastInterface(MethodTable* target, object? obj)
            => Checked(IsInstanceOfInterface(target, obj), obj);

        private static object? CheckCastAny(MethodTable* target, object? obj)
            => Checked(IsInstanceOfAny(target, obj), obj);

        private static object? Checked(object? result, object? obj)
        {
            if (result == null && obj != null)
                ThrowInvalidCast();
            return obj;
        }

        internal static void ThrowInvalidCast()
            => ThrowHelpers.Fail(RuntimeFailure.InvalidCast, "InvalidCastException");

        private static bool IsDerivedFrom(MethodTable* type, MethodTable* target)
        {
            // An array's MethodTable holds its element type where others hold
            // their base type: every array derives from Array (and object).
            // Without this, `obj is Array` was false for every array.
            // (Array is told by its element type kind, SystemArray: taking
            // its MethodTable would make every program need Array's vtable.)
            if (type->IsParameterized)
                return target->ElementTypeKind == SystemArrayKind
                    || (target->BaseType == null && !target->IsInterface && !target->IsParameterized); // object
            for (; type != null; type = type->BaseType)
            {
                if (type == target)
                    return true;
            }
            return false;
        }

        // .NET's EETypeElementType for System.Array, a multi-dimensional
        // array and a one-dimensional one.
        private const int SystemArrayKind = 0x16;
        private const int ArrayKind = 0x17;
        private const int SzArrayKind = 0x18;

        // A type an object can be, or an element of an array of references:
        // not a struct, a pointer or a byref.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsReference(MethodTable* type)
            => !IsValueType(type) && !type->IsByRefOrPointer;

        // Contravariance can lead back to the same conversion, e.g. when
        // C implements I<I<C>> and I<object>. Reject only that search path.
        private struct Conversion
        {
            internal MethodTable* From;
            internal MethodTable* To;
            internal Conversion* Previous;
        }

        // Dispatch through an implicit variant conversion, e.g. a List<string>
        // seen as IEnumerable<object>. Only reference arguments can vary.
        internal static bool DispatchMatch(MethodTable* receiver, MethodTable* from, MethodTable* to)
            => VariantMatch(from, to, null, receiver->IsParameterized && receiver->ElementTypeKind == SzArrayKind);

        private static bool VariantMatch(MethodTable* from, MethodTable* to, Conversion* path, bool vector = false)
        {
            if (!from->HasGenericVariance || !from->IsGeneric || !to->IsGeneric)
                return false;
            MethodTable* definition = to->GenericDefinition;
            if (from->GenericDefinition != definition)
                return false;
            byte* variance = definition->GenericVariance;
            if (variance == null)
                return false;
            uint arity = definition->BaseSize;
            for (int i = 0; i < arity; i++)
            {
                MethodTable* a = from->GenericArgument(arity, i);
                MethodTable* b = to->GenericArgument(arity, i);
                if (a == b)
                    continue;
                // Only a vector receiver varies through IList<T> or ICollection<T>.
                if ((variance[i] == 1 || (vector && IsArrayOnlyVariant(definition))) && ReferenceConversion(a, b, path))
                    continue;
                if (variance[i] == 2 && ReferenceConversion(b, a, path))
                    continue;
                return false;
            }
            return true;
        }

        private static bool ReferenceConversion(MethodTable* from, MethodTable* to, Conversion* path)
        {
            return IsReference(from) && IsReference(to) && Assignable(from, to, path);
        }

        // Array interface arguments are already objects, so boxed values can
        // implement the element interface. Generic arguments still have to be
        // references. Neither path uses the fail-fast runtime cast helpers.
        internal static void StoreInterfaceElement(object[] array, int index, object? value)
        {
            ref object? element = ref ElementAt(array, index);
            if (value != null && !Assignable(value.m_pEEType, array.m_pEEType->ElementType, null))
                ThrowHelpers.Fail(RuntimeFailure.ArrayTypeMismatch, "ArrayTypeMismatchException");
            element = value;
        }

        // The caller has checked the bounds and ruled out identical array
        // types. Unrelated classes fail even for an empty source. For a
        // downcast or an interface, check each element as Array.Copy does.
        internal static void CopyInterfaceElements(object[] source, object[] destination, int index)
        {
            MethodTable* from = source.m_pEEType->ElementType;
            MethodTable* to = destination.m_pEEType->ElementType;
            bool upcast = Assignable(from, to, null);
            if (!upcast && !from->IsInterface && !to->IsInterface && !Assignable(to, from, null))
                ThrowHelpers.Fail(RuntimeFailure.ArrayTypeMismatch, "ArrayTypeMismatchException");
            for (int i = 0; i < source.Length; i++)
            {
                object item = source[i];
                if (!upcast && item != null && !Assignable(item.m_pEEType, to, null))
                    ThrowInvalidCast();
                ElementAt(destination, index + i) = item;
            }
        }

        private static bool Assignable(MethodTable* from, MethodTable* to, Conversion* path)
        {
            if (from == to)
                return true;
            for (Conversion* step = path; step != null; step = step->Previous)
                if (step->From == from && step->To == to)
                    return false;
            Conversion current = new Conversion { From = from, To = to, Previous = path };
            if (to->IsParameterized)
                return SameArrayShape(from, to) && ReferenceConversion(from->ElementType, to->ElementType, &current);
            if (!to->IsInterface)
            {
                // A delegate can itself be a variant type argument.
                if (to->HasGenericVariance && VariantMatch(from, to, &current))
                    return true;
                return from->IsInterface ? to->BaseType == null : IsDerivedFrom(from, to);
            }
            if (Implements(from, to))
                return true;
            if (!to->HasGenericVariance)
                return false;
            // Only vectors can supply IList<T> and ICollection<T> for a
            // reference supertype of their element. Ordinary lists cannot.
            if (from->IsParameterized && from->ElementTypeKind == SzArrayKind
                && to->IsGeneric && IsArrayOnlyVariant(to->GenericDefinition))
                return ReferenceConversion(from->ElementType, to->FirstGenericArgument, &current);
            if (VariantMatch(from, to, &current))
                return true;
            for (int i = 0; i < from->NumInterfaces; i++)
                if (VariantMatch(from->InterfaceMap[i], to, &current))
                    return true;
            return false;
        }

        // A collection probing for a comparer needs a yes or no even for
        // a variant interface. Use the same conversions as interface dispatch
        // without adding them to every program that uses an ordinary cast.
        internal static T? AsInterface<T>(object value) where T : class =>
            Assignable(value.m_pEEType, MethodTable.Of<T>(), null) ? Unsafe.As<T>(value) : null;

        // The same for a package that looks after objects by their Type. A
        // struct has to be unboxed: the ordinary cast does that.
        internal static bool Is<T>(object value)
        {
            MethodTable* type = MethodTable.Of<T>();
            if (type->IsValueType || type->IsNullable)
                return value is T;
            // Where calls don't know variance, the ordinary cast says so.
            return Assignable(value.m_pEEType, type, null) && (WorksWithoutVariantCalls(value.m_pEEType, type) || value is T);
        }

        internal static T To<T>(object? value)
        {
            MethodTable* type = MethodTable.Of<T>();
            return value != null && !type->IsValueType && !type->IsNullable && Assignable(value.m_pEEType, type, null)
                && WorksWithoutVariantCalls(value.m_pEEType, type) ? Unsafe.As<object, T>(ref value) : (T)value!;
        }

        // Of a conversion that Assignable allows. A Func<string> can always be
        // called as a Func<object>. But a List<string> as an IEnumerable<object>,
        // or a Func of one, needs interface calls that know variance, which a
        // program can turn off (ZeroVariantDispatch).
        private static bool WorksWithoutVariantCalls(MethodTable* from, MethodTable* to)
        {
            if (InterfaceDispatch.VariantDispatch || from == to)
                return true;
            if (to->IsParameterized)
                return WorksWithoutVariantCalls(from->ElementType, to->ElementType);
            if (to->IsInterface)
                return Implements(from, to);
            if (!to->HasGenericVariance)
                return true;
            MethodTable* definition = to->GenericDefinition;
            uint arity = definition->BaseSize;
            for (int i = 0; i < arity; i++)
            {
                MethodTable* a = from->GenericArgument(arity, i);
                MethodTable* b = to->GenericArgument(arity, i);
                if (!(definition->GenericVariance[i] == 2 ? WorksWithoutVariantCalls(b, a) : WorksWithoutVariantCalls(a, b)))
                    return false;
            }
            return true;
        }

        // Runtime casts still stop where variance could change the answer.
        // Implicit interface calls take the separate dispatch path above.
        private static bool ImplementsOrFails(MethodTable* type, MethodTable* target)
        {
            if (Implements(type, target))
                return true;
            // An array of classes implements the generic interfaces of its
            // element's base types too, as .NET does (a string[] is an
            // IList<object>, though IList<T> isn't variant).
            if ((target->HasGenericVariance || (type->IsParameterized && target->IsGeneric)) && MayVary(type, target))
                StopForVariance();
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void StopForVariance()
            => Environment.FailFast("Casts that need generic variance aren't supported");

        // Whether variance might turn type into target, told cheaply (a
        // program with interface casts carries this). Variance never applies
        // to structs, so an IEnumerable<int> (one type parameter, a struct
        // for it) is never reached by variance. Otherwise, as in .NET's
        // ImplementsInterface, it can only make type a target through
        // another instantiation of target's own generic definition that type
        // implements (an IEnumerable<string> as an IEnumerable<object>): an
        // object with no such interface isn't a target whatever the variance.
        // That matters for ICollection<T> and IList<T>, which aren't variant
        // but carry the variance flag (arrays are variant through them): an
        // iterator, an IEnumerable<string>, tested as an ICollection<string>
        // (new List<string>(iterator), LINQ's ToArray) is simply not one.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool MayVary(MethodTable* type, MethodTable* target)
        {
            MethodTable* definition = target->GenericDefinition;
            if (definition->BaseSize == 1 && !IsReference(target->FirstGenericArgument))
                return false;
            // ICollection<T> and IList<T> carry the flag only because an
            // array is variant through them: no other type is (a List<string>
            // is no ICollection<object>, in .NET either).
            if (!type->IsParameterized && IsArrayOnlyVariant(definition))
                return false;
            // Only an instantiation that may vary carries the variance flag.
            if (type->HasGenericVariance && type->GenericDefinition == definition)
                return true;
            MethodTable** map = type->InterfaceMap;
            for (int i = 0; i < type->NumInterfaces; i++)
            {
                if (map[i]->HasGenericVariance && map[i]->GenericDefinition == definition)
                    return true;
            }
            return false;
        }

        // IList<T> and ICollection<T> have one type parameter, neither in
        // nor out.
        private static bool IsArrayOnlyVariant(MethodTable* definition)
        {
            byte* variance = definition->GenericVariance;
            return variance != null && definition->BaseSize == 1 && (*variance & 3) == 0;
        }

        private static bool IsValueType(MethodTable* type) => type->IsValueType;

        // A type's interface map lists everything it implements, including what
        // its base types and its interfaces bring in, so one pass is enough.
        internal static bool Implements(MethodTable* type, MethodTable* target)
        {
            MethodTable** map = type->InterfaceMap;
            for (int i = 0; i < type->NumInterfaces; i++)
            {
                if (map[i] == target)
                    return true;
            }
            return false;
        }

        // array[index] = obj, for arrays of reference types. The element type
        // check is what lets a string[] be passed as an object[] safely.
        private static void StelemRef(object[] array, nint index, object? obj)
        {
            if (!TryStore(array, index, obj))
                ThrowHelpers.Fail(RuntimeFailure.ArrayTypeMismatch, "ArrayTypeMismatchException");
        }

        // array[index] = obj as .NET's Array.Copy stores between arrays of
        // reference types: an object that isn't of the element type throws
        // InvalidCastException. Not through the virtual Array.SetItem, which
        // would be compiled for every array type in the program.
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void StoreCast(object[] array, int index, object? obj)
        {
            if (!TryStore(array, index, obj))
                ThrowInvalidCast();
        }

        // Stores obj if it's of the array's element type: exactly, or derived
        // from it, or implementing it; into an array of arrays (object[][])
        // an array that is one by covariance too (a string[]), as in .NET.
        // Not by generic variance.
        private static bool TryStore(object[] array, nint index, object? obj)
        {
            ref object? element = ref ElementAt(array, index);
            if (obj != null)
            {
                MethodTable* elementType = array.m_pEEType->ElementType;
                MethodTable* type = obj.m_pEEType;
                if (type != elementType
                    && !(elementType->IsInterface ? Implements(type, elementType)
                        : elementType->IsParameterized ? ArrayFits(type, elementType)
                            : IsDerivedFrom(type, elementType)))
                    return false;
            }
            element = obj;
            return true;
        }

        // ref array[index], for arrays of reference types.
        private static ref object? LdelemaRef(object[] array, nint index, MethodTable* elementType)
        {
            if (array.m_pEEType->ElementType != elementType)
                ThrowHelpers.Fail(RuntimeFailure.ArrayTypeMismatch, "ArrayTypeMismatchException");
            return ref ElementAt(array, index);
        }

        private static ref object? ElementAt(object[] array, nint index)
        {
            if ((nuint)index >= (nuint)(uint)array.Length)
                ThrowHelpers.Fail(RuntimeFailure.IndexOutOfRange, "IndexOutOfRangeException");
            ref byte first = ref Unsafe.AddByteOffset(ref Unsafe.As<RawData>(array).Data, (nint)sizeof(nint));
            return ref Unsafe.Add(ref Unsafe.As<byte, object?>(ref first), index);
        }
    }
}
