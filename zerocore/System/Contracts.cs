#nullable enable annotations
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace System.Diagnostics.Contracts
{
    // Code Contracts' API, as .NET has it: a method states what it needs
    // (Requires) and what it promises (Ensures), for scripts/prove to check
    // for every input, across calls.
    //
    // Every check is [Conditional("CONTRACTS_FULL")] (Assert and Assume also
    // DEBUG), as in .NET: where the symbol isn't defined, the compiler drops
    // the calls, arguments included, so contracts cost a program nothing. C#
    // and F# both honour it. Define it in the prover's build of a program.
    //
    // lib/ and zerocore are compiled once, without CONTRACTS_FULL, so a
    // contract inside them never runs, not even in a program's Debug build:
    // there it only adds proofs. Keep lib/'s guards; a Requires doesn't
    // replace one, or the program would no longer stop on that mistake.
    //
    // At run time, with CONTRACTS_FULL defined:
    //   Requires, Assert, Assume  check the condition and end the program
    //                             like Debug.Assert when it is false
    //   Ensures, Invariant,       check nothing (that needs a rewriter, or
    //   EnsuresOnThrow            the prover), but their condition is still
    //                             evaluated where it is written, at the
    //                             method's start
    //   Result, OldValue,         default(T), as on .NET; they only mean
    //   ValueAtReturn             something to the prover
    // So an Ensures that dereferences Result (Result<string>().Length) fails
    // on null at run time when a program defines CONTRACTS_FULL: define it
    // only in the prover's build, or keep such Ensures to values.
    //
    // .NET differs here: without the old binary rewriter it ends the process
    // at any Requires, Ensures or Invariant, true or not, so CONTRACTS_FULL
    // only works on .NET for the prover (or with the rewriter). Its
    // Requires<TException> isn't conditional, so it does that in every
    // build; here it is a compile error, but a program built for .NET
    // (ZeroTarget=dotnet) compiles against .NET's Contract and doesn't get
    // that error. Not here: the ContractFailed event, ContractFailedEventArgs
    // and System.Runtime.CompilerServices.ContractHelper, which only the
    // rewriter's code calls.
    //
    // The caller-info parameters are filled in by the compiler; don't pass them.
    public static class Contract
    {
        [Conditional("CONTRACTS_FULL")]
        public static void Requires(
            [DoesNotReturnIf(false)] bool condition,
            string? userMessage = null,
            [CallerArgumentExpression(nameof(condition))] string? expression = null,
            [CallerMemberName] string? member = null,
            [CallerFilePath] string? file = null,
            [CallerLineNumber] int line = 0)
        {
            if (!condition)
                Debug.Stop("Contract.Requires failed: ", expression, userMessage, member, file, line);
        }

        [Obsolete("Contract.Requires<TException> ends the process on .NET in every build (it needs the old Code Contracts rewriter). Use Contract.Requires, or check and throw.", error: true)]
        public static void Requires<TException>(
            [DoesNotReturnIf(false)] bool condition,
            string? userMessage = null,
            [CallerArgumentExpression(nameof(condition))] string? expression = null,
            [CallerMemberName] string? member = null,
            [CallerFilePath] string? file = null,
            [CallerLineNumber] int line = 0)
            where TException : Exception
        {
            if (!condition)
                Debug.Stop("Contract.Requires failed: ", expression, userMessage, member, file, line);
        }

        [Conditional("CONTRACTS_FULL")]
        public static void Ensures(bool condition, string? userMessage = null) { }

        [Conditional("CONTRACTS_FULL")]
        public static void EnsuresOnThrow<TException>(bool condition, string? userMessage = null)
            where TException : Exception { }

        [Conditional("CONTRACTS_FULL")]
        public static void Invariant(bool condition, string? userMessage = null) { }

        [Conditional("DEBUG")]
        [Conditional("CONTRACTS_FULL")]
        public static void Assert(
            [DoesNotReturnIf(false)] bool condition,
            string? userMessage = null,
            [CallerArgumentExpression(nameof(condition))] string? expression = null,
            [CallerMemberName] string? member = null,
            [CallerFilePath] string? file = null,
            [CallerLineNumber] int line = 0)
        {
            if (!condition)
                Debug.Stop("Contract.Assert failed: ", expression, userMessage, member, file, line);
        }

        [Conditional("DEBUG")]
        [Conditional("CONTRACTS_FULL")]
        public static void Assume(
            [DoesNotReturnIf(false)] bool condition,
            string? userMessage = null,
            [CallerArgumentExpression(nameof(condition))] string? expression = null,
            [CallerMemberName] string? member = null,
            [CallerFilePath] string? file = null,
            [CallerLineNumber] int line = 0)
        {
            if (!condition)
                Debug.Stop("Contract.Assume failed: ", expression, userMessage, member, file, line);
        }

        [Conditional("CONTRACTS_FULL")]
        public static void EndContractBlock() { }

        public static T Result<T>() => default!;

        public static T OldValue<T>(T value) => default!;

        public static T ValueAtReturn<T>(out T value)
        {
            value = default!;
            return default!;
        }

        public static bool ForAll(int fromInclusive, int toExclusive, Predicate<int> predicate)
        {
            if (fromInclusive > toExclusive)
                throw new ArgumentException("fromInclusive must be less than or equal to toExclusive.");
            if (predicate == null)
                throw new ArgumentNullException(nameof(predicate));
            for (int i = fromInclusive; i < toExclusive; i++)
                if (!predicate(i))
                    return false;
            return true;
        }

        public static bool ForAll<T>(IEnumerable<T> collection, Predicate<T> predicate)
        {
            if (collection == null)
                throw new ArgumentNullException(nameof(collection));
            if (predicate == null)
                throw new ArgumentNullException(nameof(predicate));
            foreach (T item in collection)
                if (!predicate(item))
                    return false;
            return true;
        }

        public static bool Exists(int fromInclusive, int toExclusive, Predicate<int> predicate)
        {
            if (fromInclusive > toExclusive)
                throw new ArgumentException("fromInclusive must be less than or equal to toExclusive.");
            if (predicate == null)
                throw new ArgumentNullException(nameof(predicate));
            for (int i = fromInclusive; i < toExclusive; i++)
                if (predicate(i))
                    return true;
            return false;
        }

        public static bool Exists<T>(IEnumerable<T> collection, Predicate<T> predicate)
        {
            if (collection == null)
                throw new ArgumentNullException(nameof(collection));
            if (predicate == null)
                throw new ArgumentNullException(nameof(predicate));
            foreach (T item in collection)
                if (predicate(item))
                    return true;
            return false;
        }
    }

    public enum ContractFailureKind
    {
        Precondition,
        Postcondition,
        PostconditionOnException,
        Invariant,
        Assert,
        Assume,
    }

    // Markers for contract tools; they do nothing at run time. As on .NET,
    // [Conditional("CONTRACTS_FULL")] (ContractClass also DEBUG): where the
    // symbol isn't defined they aren't put in the assembly at all.
    [Conditional("CONTRACTS_FULL")]
    [AttributeUsage(AttributeTargets.Constructor | AttributeTargets.Method | AttributeTargets.Property | AttributeTargets.Event | AttributeTargets.Delegate | AttributeTargets.Class | AttributeTargets.Parameter, AllowMultiple = false, Inherited = true)]
    public sealed class PureAttribute : Attribute { }

    [Conditional("CONTRACTS_FULL")]
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
    public sealed class ContractInvariantMethodAttribute : Attribute { }

    [Conditional("CONTRACTS_FULL")]
    [Conditional("DEBUG")]
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Interface | AttributeTargets.Delegate, AllowMultiple = false, Inherited = false)]
    public sealed class ContractClassAttribute : Attribute
    {
        public ContractClassAttribute(Type typeContainingContracts) => TypeContainingContracts = typeContainingContracts;
        public Type TypeContainingContracts { get; }
    }

    [Conditional("CONTRACTS_FULL")]
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class ContractClassForAttribute : Attribute
    {
        public ContractClassForAttribute(Type typeContractsAreFor) => TypeContractsAreFor = typeContractsAreFor;
        public Type TypeContractsAreFor { get; }
    }

    [Conditional("CONTRACTS_FULL")]
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
    public sealed class ContractAbbreviatorAttribute : Attribute { }

    [Conditional("CONTRACTS_FULL")]
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
    public sealed class ContractArgumentValidatorAttribute : Attribute { }

    [Conditional("CONTRACTS_FULL")]
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class ContractPublicPropertyNameAttribute : Attribute
    {
        public ContractPublicPropertyNameAttribute(string name) => Name = name;
        public string Name { get; }
    }

    [Conditional("CONTRACTS_FULL")]
    [AttributeUsage(AttributeTargets.Method | AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
    public sealed class ContractRuntimeIgnoredAttribute : Attribute { }

    [Conditional("CONTRACTS_FULL")]
    [AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Constructor | AttributeTargets.Method | AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
    public sealed class ContractVerificationAttribute : Attribute
    {
        public ContractVerificationAttribute(bool value) => Value = value;
        public bool Value { get; }
    }

    [Conditional("CONTRACTS_FULL")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = true, Inherited = false)]
    public sealed class ContractOptionAttribute : Attribute
    {
        public ContractOptionAttribute(string category, string setting, bool enabled)
        {
            Category = category;
            Setting = setting;
            Enabled = enabled;
        }

        public ContractOptionAttribute(string category, string setting, string value)
        {
            Category = category;
            Setting = setting;
            Value = value;
        }

        public string Category { get; }
        public string Setting { get; }
        public bool Enabled { get; }
        public string? Value { get; }
    }

    [AttributeUsage(AttributeTargets.Assembly)]
    public sealed class ContractReferenceAssemblyAttribute : Attribute { }
}
