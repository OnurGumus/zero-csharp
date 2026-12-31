// Attributes the C# compiler, or the native compiler, looks for by name.

#nullable enable annotations
namespace System
{
    public abstract class Attribute
    {
        protected Attribute() { }
    }

    public enum AttributeTargets
    {
        Assembly = 0x1,
        Module = 0x2,
        Class = 0x4,
        Struct = 0x8,
        Enum = 0x10,
        Constructor = 0x20,
        Method = 0x40,
        Property = 0x80,
        Field = 0x100,
        Event = 0x200,
        Interface = 0x400,
        Parameter = 0x800,
        Delegate = 0x1000,
        ReturnValue = 0x2000,
        GenericParameter = 0x4000,
        All = 0x7FFF,
    }

    public sealed class AttributeUsageAttribute : Attribute
    {
        public AttributeUsageAttribute(AttributeTargets validOn) { }
        public bool AllowMultiple { get; set; }
        public bool Inherited { get; set; }
    }

    public sealed class FlagsAttribute : Attribute { }

    public sealed class ObsoleteAttribute : Attribute
    {
        public ObsoleteAttribute() { }
        public ObsoleteAttribute(string message) { }
        public ObsoleteAttribute(string message, bool error) { }
        /// <summary>The warning's own number, for the compiler: CS0618 without it.</summary>
        public string? DiagnosticId { get; set; }
        public string? UrlFormat { get; set; }
    }

    public sealed class ParamArrayAttribute : Attribute { }

    public sealed class ThreadStaticAttribute : Attribute { }
}

namespace System.Reflection
{
    public sealed class DefaultMemberAttribute : Attribute
    {
        public DefaultMemberAttribute(string memberName) { }
    }
}

namespace System.Diagnostics
{
    // As .NET's: more than one on a method (Contract.Assert is both DEBUG and
    // CONTRACTS_FULL), and the call stays if any of them is defined.
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
    public sealed class ConditionalAttribute : Attribute
    {
        public ConditionalAttribute(string conditionString) => ConditionString = conditionString;
        public string ConditionString { get; }
    }
}

namespace System.Diagnostics.CodeAnalysis
{
    [AttributeUsage(AttributeTargets.Method | AttributeTargets.Property, AllowMultiple = true)]
    public sealed class MemberNotNullAttribute : Attribute
    {
        public MemberNotNullAttribute(string member) { }
        public MemberNotNullAttribute(params string[] members) { }
    }

    // The compiler reports every use of what it marks as an error with this id.
    [AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Module | AttributeTargets.Class | AttributeTargets.Struct |
        AttributeTargets.Enum | AttributeTargets.Constructor | AttributeTargets.Method | AttributeTargets.Property |
        AttributeTargets.Field | AttributeTargets.Event | AttributeTargets.Interface | AttributeTargets.Delegate, Inherited = false)]
    public sealed class ExperimentalAttribute : Attribute
    {
        public ExperimentalAttribute(string diagnosticId) => DiagnosticId = diagnosticId;
        public string DiagnosticId { get; }
        public string? Message { get; set; }
        public string? UrlFormat { get; set; }
    }

    // Flow contracts consumed by the C# compiler at call sites.
    [AttributeUsage(AttributeTargets.Parameter)]
    public sealed class MaybeNullWhenAttribute : Attribute
    {
        public MaybeNullWhenAttribute(bool returnValue) { }
    }

    [AttributeUsage(AttributeTargets.Parameter)]
    public sealed class NotNullWhenAttribute : Attribute
    {
        public NotNullWhenAttribute(bool returnValue) { }
    }

    [AttributeUsage(AttributeTargets.ReturnValue | AttributeTargets.Parameter | AttributeTargets.Property, AllowMultiple = true)]
    public sealed class NotNullIfNotNullAttribute : Attribute
    {
        public NotNullIfNotNullAttribute(string parameterName) { }
    }

    [AttributeUsage(AttributeTargets.Parameter | AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.ReturnValue)]
    public sealed class NotNullAttribute : Attribute { }

    public sealed class DoesNotReturnAttribute : Attribute { }

    // On a property, field or parameter that isn't nullable: null may still be
    // passed in or set (a setter that turns null into a default), as .NET's
    // XmlNode.Value overrides are marked.
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Parameter | AttributeTargets.Property)]
    public sealed class AllowNullAttribute : Attribute { }

    // On a bool parameter: the method doesn't return when the argument has
    // this value, so the compiler's null analysis trusts what it asserts.
    [AttributeUsage(AttributeTargets.Parameter)]
    public sealed class DoesNotReturnIfAttribute : Attribute
    {
        public DoesNotReturnIfAttribute(bool parameterValue) { }
    }

    // On a struct's method or property: it may return a ref to the struct's
    // own fields. The compiler looks for it here, in this namespace.
    [AttributeUsage(AttributeTargets.Method | AttributeTargets.Property | AttributeTargets.Parameter)]
    public sealed class UnscopedRefAttribute : Attribute { }

    // On a static bool property: the build's feature switch of this name
    // (bflat --feature name=false) replaces the property's value, so code
    // it guards drops out of the program.
    [AttributeUsage(AttributeTargets.Property, Inherited = false)]
    public sealed class FeatureSwitchDefinitionAttribute : Attribute
    {
        public FeatureSwitchDefinitionAttribute(string switchName) => SwitchName = switchName;
        public string SwitchName { get; }
    }

    // For .NET's analyzers; nothing reads it here.
    [AttributeUsage(AttributeTargets.Parameter)]
    public sealed class ConstantExpectedAttribute : Attribute
    {
        public object? Min { get; set; }
        public object? Max { get; set; }
    }
}

namespace System.Runtime.Versioning
{
    // For .NET's analyzers; nothing reads them here.
    [AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Module | AttributeTargets.Class | AttributeTargets.Struct
        | AttributeTargets.Enum | AttributeTargets.Constructor | AttributeTargets.Method | AttributeTargets.Property
        | AttributeTargets.Field | AttributeTargets.Event | AttributeTargets.Interface, AllowMultiple = true, Inherited = false)]
    public sealed class SupportedOSPlatformAttribute : Attribute
    {
        public SupportedOSPlatformAttribute(string platformName) => PlatformName = platformName;
        public string PlatformName { get; }
    }

    [AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Module | AttributeTargets.Class | AttributeTargets.Struct
        | AttributeTargets.Enum | AttributeTargets.Constructor | AttributeTargets.Method | AttributeTargets.Property
        | AttributeTargets.Field | AttributeTargets.Event | AttributeTargets.Interface, AllowMultiple = true, Inherited = false)]
    public sealed class UnsupportedOSPlatformAttribute : Attribute
    {
        public UnsupportedOSPlatformAttribute(string platformName) => PlatformName = platformName;
        public string PlatformName { get; }
    }
}

namespace System.Runtime
{
    // Binds a method to a native symbol, called directly (no marshalling).
    internal sealed class RuntimeImportAttribute : Attribute
    {
        public RuntimeImportAttribute(string entry) { }
        public RuntimeImportAttribute(string dllName, string entry) { }
    }

    // Exports a method under a native symbol name, for the compiler's generated
    // code to call. Public for GPU kernels (lib/Gpu.cs): the GPU build compiles
    // every method that has it, called or not, and names the kernel after it.
    public sealed class RuntimeExportAttribute : Attribute
    {
        public RuntimeExportAttribute(string entry) { }
    }
}

namespace System.Runtime.CompilerServices
{
    // Caller information: on an optional parameter, the compiler passes a
    // constant from the call site in place of the default (the source file's
    // path, the line, the calling member's name, or the text of another
    // argument). Nothing happens at run time.
    [AttributeUsage(AttributeTargets.Parameter)]
    public sealed class CallerFilePathAttribute : Attribute { }

    // The value of a `const decimal` (or a decimal parameter's default), which
    // the compiler records here: decimal isn't a metadata constant type.
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Parameter)]
    public sealed class DecimalConstantAttribute : Attribute
    {
        public DecimalConstantAttribute(byte scale, byte sign, uint hi, uint mid, uint low)
            => Value = new decimal((int)low, (int)mid, (int)hi, sign != 0, scale);

        public DecimalConstantAttribute(byte scale, byte sign, int hi, int mid, int low)
            => Value = new decimal(low, mid, hi, sign != 0, scale);

        public decimal Value { get; }
    }

    [AttributeUsage(AttributeTargets.Parameter)]
    public sealed class CallerLineNumberAttribute : Attribute { }

    [AttributeUsage(AttributeTargets.Parameter)]
    public sealed class CallerMemberNameAttribute : Attribute { }

    [AttributeUsage(AttributeTargets.Parameter)]
    public sealed class CallerArgumentExpressionAttribute : Attribute
    {
        public CallerArgumentExpressionAttribute(string parameterName) { ParameterName = parameterName; }
        public string ParameterName { get; }
    }

    public enum MethodImplOptions
    {
        Unmanaged = 0x4,
        NoInlining = 0x8,
        ForwardRef = 0x10,
        Synchronized = 0x20,
        NoOptimization = 0x40,
        PreserveSig = 0x80,
        AggressiveInlining = 0x100,
        AggressiveOptimization = 0x200,
        InternalCall = 0x1000,
    }

    // As in .NET: on a property it goes on the getter or setter.
    [AttributeUsage(AttributeTargets.Constructor | AttributeTargets.Method, Inherited = false)]
    public sealed class MethodImplAttribute : Attribute
    {
        public MethodImplAttribute(MethodImplOptions methodImplOptions) { }
    }

    internal sealed class IntrinsicAttribute : Attribute { }

    public sealed class ExtensionAttribute : Attribute { }

    public sealed class CompilerGeneratedAttribute : Attribute { }

    public sealed class IsReadOnlyAttribute : Attribute { }

    public sealed class IsByRefLikeAttribute : Attribute { }

    public sealed class IsUnmanagedAttribute : Attribute { }

    public sealed class ScopedRefAttribute : Attribute { }

    public sealed class RequiresLocationAttribute : Attribute { }

    public sealed class ParamCollectionAttribute : Attribute { }

    // Of the overloads that fit a call, the compiler takes the highest priority.
    [AttributeUsage(AttributeTargets.Method | AttributeTargets.Constructor | AttributeTargets.Property)]
    public sealed class OverloadResolutionPriorityAttribute : Attribute
    {
        public OverloadResolutionPriorityAttribute(int priority) => Priority = priority;
        public int Priority { get; }
    }

    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
    public sealed class CollectionBuilderAttribute : Attribute
    {
        public CollectionBuilderAttribute(Type builderType, string methodName)
        {
            BuilderType = builderType;
            MethodName = methodName;
        }
        public Type BuilderType { get; }
        public string MethodName { get; }
    }

    public sealed class ModuleInitializerAttribute : Attribute { }

    public sealed class SkipLocalsInitAttribute : Attribute { }

    public sealed class RequiredMemberAttribute : Attribute { }

    public sealed class CompilerFeatureRequiredAttribute : Attribute
    {
        public CompilerFeatureRequiredAttribute(string featureName) { }
        public bool IsOptional { get; set; }
    }

    public sealed class RefSafetyRulesAttribute : Attribute
    {
        public RefSafetyRulesAttribute(int version) { }
    }

    public sealed class MemorySafetyRulesAttribute : Attribute
    {
        public MemorySafetyRulesAttribute(int version) { }
    }

    public sealed class InlineArrayAttribute : Attribute
    {
        public InlineArrayAttribute(int length) { }
    }

    // A field that the methods named may fill after construction (a static:
    // outside the static constructor) without ObjectAllocator.Lasting() or
    // the owner's home allocator, because what they store can't outlive the
    // scope it was made in: why says why. scripts/static-stores checks every
    // other store, and that each method named still stores to the field.
    [AttributeUsage(AttributeTargets.Field)]
    internal sealed class ScopeSafeAttribute : Attribute
    {
        public ScopeSafeAttribute(string why, params string[] methods) { }
    }

    // A method that must not allocate (malloc, new, box), or wait for a lock,
    // through anything it calls: one an interrupt or a signal can run in the
    // middle of malloc or of a lock's holder. scripts/no-alloc checks it.
    [AttributeUsage(AttributeTargets.Method | AttributeTargets.Constructor)]
    internal sealed class NoAllocAttribute : Attribute { }

    [AttributeUsage(AttributeTargets.Method)]
    internal sealed class NoLockAttribute : Attribute { }

    // DotNetProve checks escaping exceptions on allowed inputs. Programs
    // and lib/ use the public marker in lib/NoAlloc.cs.
    [AttributeUsage(AttributeTargets.Method | AttributeTargets.Constructor)]
    internal sealed class NoThrowAttribute : Attribute { }

    /// <summary>
    /// Ask DotNetProve to check that every allowed input throws exactly
    /// the specified exception type in the compiled IL.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method | AttributeTargets.Constructor)]
    internal sealed class MustThrowAttribute : Attribute
    {
        public MustThrowAttribute(Type exceptionType) { }
    }

    /// <summary>Allows normal returns and the listed exact exception types. Repeat to allow more types.</summary>
    [AttributeUsage(AttributeTargets.Method | AttributeTargets.Constructor, AllowMultiple = true)]
    internal sealed class ThrowsAttribute : Attribute
    {
        public ThrowsAttribute(Type exceptionType) { }
    }

    // A method that allocates only the first time (per program, thread or
    // type) and keeps what it made: scripts/no-alloc reports what reaches it
    // as allocating "on its first use", not on every call. A static
    // constructor counts as one without the mark. The check takes the mark
    // on trust, like a line of allowed.txt: nothing it calls counts as per
    // call but a delegate or virtual call. Say next to each mark where it
    // keeps what it made, and keep the marks few.
    [AttributeUsage(AttributeTargets.Method)]
    internal sealed class AllocatesOnceAttribute : Attribute { }

    public sealed class FixedBufferAttribute : Attribute
    {
        public FixedBufferAttribute(Type elementType, int length) { }
    }

    public sealed class UnsafeValueTypeAttribute : Attribute { }

    public sealed class TupleElementNamesAttribute : Attribute
    {
        public TupleElementNamesAttribute(string[] transformNames) { }
    }

    public static class IsVolatile { }

    public static class IsExternalInit { }

    public static class RuntimeFeature
    {
        public const string PortablePdb = nameof(PortablePdb);
        public const string DefaultImplementationsOfInterfaces = nameof(DefaultImplementationsOfInterfaces);
        public const string UnmanagedSignatureCallingConvention = nameof(UnmanagedSignatureCallingConvention);
        public const string CovariantReturnsOfClasses = nameof(CovariantReturnsOfClasses);
        public const string ByRefFields = nameof(ByRefFields);
        public const string ByRefLikeGenerics = nameof(ByRefLikeGenerics);
        public const string VirtualStaticsInInterfaces = nameof(VirtualStaticsInInterfaces);
        public const string NumericIntPtr = nameof(NumericIntPtr);
    }

    public class CallConvCdecl { }

    public class CallConvStdcall { }

    public class CallConvSuppressGCTransition { }

    // Marks a member that hands out a collection's own storage, which the
    // collection moves (and may free) when it grows: scripts/exclusivity
    // reports code that keeps such a view while running code of the caller's.
    // Matched by name, as lib/ has its own for the .NET target.
    [AttributeUsage(AttributeTargets.Method)]
    internal sealed class StorageViewAttribute : Attribute { }
}

namespace System.Runtime.InteropServices
{
    // A parameter's default value and whether it may be left out, as compilers
    // write them for optional parameters (F# [<Optional; DefaultParameterValue>],
    // and the members a type provider generates).
    [AttributeUsage(AttributeTargets.Parameter)]
    public sealed class DefaultParameterValueAttribute : Attribute
    {
        public DefaultParameterValueAttribute(object? value) => Value = value;
        public object? Value { get; }
    }

    [AttributeUsage(AttributeTargets.Parameter, Inherited = false)]
    public sealed class OptionalAttribute : Attribute { }

    public enum LayoutKind
    {
        Sequential = 0,
        Explicit = 2,
        Auto = 3,
    }

    public enum CharSet
    {
        None = 1,
        Ansi = 2,
        Unicode = 3,
        Auto = 4,
    }

    public enum CallingConvention
    {
        Winapi = 1,
        Cdecl = 2,
        StdCall = 3,
        ThisCall = 4,
        FastCall = 5,
    }

    public enum UnmanagedType
    {
        Bool = 0x2,
        I1 = 0x3,
        U1 = 0x4,
        I2 = 0x5,
        U2 = 0x6,
        I4 = 0x7,
        U4 = 0x8,
        I8 = 0x9,
        U8 = 0xA,
        R4 = 0xB,
        R8 = 0xC,
        LPStr = 0x14,
        LPWStr = 0x15,
        SysInt = 0x1F,
        SysUInt = 0x20,
        FunctionPtr = 0x26,
    }

    public sealed class StructLayoutAttribute : Attribute
    {
        public StructLayoutAttribute(LayoutKind layoutKind) { }
        public int Pack;
        public int Size;
        public CharSet CharSet;
    }

    public sealed class FieldOffsetAttribute : Attribute
    {
        public FieldOffsetAttribute(int offset) { }
    }

    public enum ExtendedLayoutKind
    {
        CStruct = 0,
        CUnion = 1,
    }

    [AttributeUsage(AttributeTargets.Struct, Inherited = false)]
    public sealed class ExtendedLayoutAttribute : Attribute
    {
        public ExtendedLayoutAttribute(ExtendedLayoutKind layoutKind) { }
    }

    public sealed class DllImportAttribute : Attribute
    {
        public DllImportAttribute(string dllName) { }
        public string? EntryPoint;
        public CharSet CharSet;
        public bool SetLastError;
        public bool ExactSpelling;
        public CallingConvention CallingConvention;
    }

    public sealed class UnmanagedCallersOnlyAttribute : Attribute
    {
        public UnmanagedCallersOnlyAttribute() { }
        public string? EntryPoint;
        public Type[]? CallConvs;
    }

    public sealed class SuppressGCTransitionAttribute : Attribute { }

    // On WebAssembly, makes a [DllImport] an import of the module: the DLL's
    // name becomes the import's module name and the entry point its name, to
    // be filled in by whatever instantiates it (a page's JavaScript). Other
    // targets ignore it, as .NET does.
    [AttributeUsage(AttributeTargets.Method, Inherited = false)]
    public sealed class WasmImportLinkageAttribute : Attribute
    {
        public WasmImportLinkageAttribute() { }
    }

    public enum StringMarshalling
    {
        Custom = 0,
        Utf8 = 1,
        Utf16 = 2,
    }

    // The SDK's source generator implements each [LibraryImport] method as a
    // [DllImport] of the same function (sdk/ZeroCSharp.LibraryImport).
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
    public sealed class LibraryImportAttribute : Attribute
    {
        public LibraryImportAttribute(string libraryName) { LibraryName = libraryName; }
        public string LibraryName { get; }
        public string? EntryPoint { get; set; }
        public StringMarshalling StringMarshalling { get; set; }
        public Type? StringMarshallingCustomType { get; set; }
        public bool SetLastError { get; set; }
    }

    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
    public sealed class UnmanagedCallConvAttribute : Attribute
    {
        public UnmanagedCallConvAttribute() { }
        public Type[]? CallConvs;
    }

    public sealed class MarshalAsAttribute : Attribute
    {
        public MarshalAsAttribute(UnmanagedType unmanagedType) { }
    }

    public sealed class InAttribute : Attribute { }

    public sealed class OutAttribute : Attribute { }
}
