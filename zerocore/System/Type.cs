#nullable enable annotations
using System.Runtime;
using Internal.Runtime;

namespace System
{
    // typeof(T) and GetType(), for comparing types: records compare their
    // EqualityContract this way. With no reflection a Type knows nothing but
    // which type it is: no name, no members.
    //
    // Each type has one Type, whose address is in the method table's writable
    // data. For a typeof(T) in the program the compiler makes it, and writes
    // its address there; otherwise it's made the first time it's asked for.
    // Such an object comes straight from calloc, never from an arena's object
    // scope, so a record compared inside a scope can't leave a pointer into
    // the arena.
    //
    // There must never be two, as == compares the objects' addresses. Only
    // pointers and function pointers can have two (see ==).
    public abstract unsafe class Type
    {
        private protected MethodTable* _type; // first: the compiler fills it in

        // Intrinsic: the compiler then has the object while it compiles. So it
        // knows whether typeof(T) == typeof(int), and leaves out what only the
        // other types need.
        [System.Runtime.CompilerServices.Intrinsic]
        public static Type? GetTypeFromHandle(RuntimeTypeHandle handle)
            => handle._value == 0 ? null : Of((MethodTable*)handle._value);

        internal static Type Of(MethodTable* type)
        {
            nint made = System.Threading.Volatile.Read(ref *type->RuntimeTypeSlot);
            return made != 0 ? System.Runtime.CompilerServices.Unsafe.As<nint, Type>(ref made) : Make(type);
        }

        [System.Runtime.CompilerServices.AllocatesOnce] // one per type, kept in its writable data
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static Type Make(MethodTable* type)
        {
            Type result = RuntimeExports.AllocateCalloc<RuntimeType>();
            result._type = type;
            nint made = System.Runtime.CompilerServices.Unsafe.As<Type, nint>(ref result);
            nint first = System.Threading.Interlocked.CompareExchange(ref *type->RuntimeTypeSlot, made, 0);
            if (first == 0) return result;
            // Another thread was first.
            System.Runtime.ObjectAllocator.FreeHeapMemory((void*)made);
            return System.Runtime.CompilerServices.Unsafe.As<nint, Type>(ref first);
        }

        /// <summary>typeof(List&lt;int&gt;) and typeof(List&lt;&gt;), but not an array of either.</summary>
        public bool IsGenericType => _type->IsGeneric || _type->IsGenericDefinition;

        /// <summary>typeof(List&lt;&gt;).</summary>
        public bool IsGenericTypeDefinition => _type->IsGenericDefinition;

        /// <summary>typeof(List&lt;&gt;) for typeof(List&lt;int&gt;) and for itself.</summary>
        public Type GetGenericTypeDefinition()
        {
            if (_type->IsGenericDefinition) return this;
            if (!_type->IsGeneric) throw new InvalidOperationException("This operation is only valid on generic types.");
            return Of(_type->GenericDefinition);
        }

        // Not intrinsic as it is in .NET: for type == typeof(P), ILC would take it
        // that they differ if the program never makes a P and has no metadata
        // for it, and put an endless loop where they are equal. Without
        // reflection no type has metadata, but typeof(P) has its Type.
        //
        // For pointers and function pointers it can be false for one type, as in
        // .NET 11's NativeAOT: ILC has two nodes for their Type, and which one a
        // typeof gets depends on where it is (a static field filled at build
        // time, generic code shared between types, or any other). Comparing
        // _type as well would be right, but the JIT can't fold it (JsonNodes:
        // +83 KB).
        public static bool operator ==(Type? a, Type? b) => (object?)a == (object?)b;

        public static bool operator !=(Type? a, Type? b) => !(a == b);

        public override bool Equals(object? obj) => obj is Type other && this == other;

        public override int GetHashCode() => unchecked((int)(nint)_type ^ (int)((long)(nint)_type >> 32));

        public override string ToString() => "type";
    }

    // The Type every type actually gets. The compiler asks for it by name.
    internal sealed class RuntimeType : Type { }
}
