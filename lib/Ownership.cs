// Ownership contracts for DotNetProve. Run the prover on the compiled assembly.
// These attributes add no run-time checks. See [Check ownership and borrowing](../../errors/prove/check-ownership.html).

using System;

/// <summary>
/// Transfer exclusive ownership to a parameter, an instance field or the caller
/// receiving the return value. After a move, use only the new owner.
/// </summary>
[AttributeUsage(AttributeTargets.Parameter | AttributeTargets.ReturnValue | AttributeTargets.Field)]
public sealed class OwnedAttribute : Attribute { }

/// <summary>
/// Check a method with no ownership markers on its signature, including its
/// calls to helpers that take ownership or borrow values.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class CheckOwnershipAttribute : Attribute { }

/// <summary>
/// Each entry of this queue or stack owns its mutable objects. They must be
/// disjoint from the container and from the objects owned by other entries.
/// </summary>
[AttributeUsage(AttributeTargets.Parameter)]
public sealed class OwnedElementsAttribute : Attribute { }

/// <summary>Lend shared read access without transferring ownership.</summary>
[AttributeUsage(AttributeTargets.Parameter)]
public sealed class BorrowedAttribute : Attribute { }

/// <summary>Lend exclusive read and write access without transferring ownership.</summary>
[AttributeUsage(AttributeTargets.Parameter)]
public sealed class BorrowedMutAttribute : Attribute { }

/// <summary>Tie the lifetime of a returned shared reference or read-only span to its inputs.</summary>
[AttributeUsage(AttributeTargets.ReturnValue)]
public sealed class BorrowedFromAttribute : Attribute
{
    /// <summary>Name each parameter the returned value may borrow from.</summary>
    public BorrowedFromAttribute(params string[] sources) { }
}

/// <summary>Tie a returned exclusive reference or writable span to its mutable inputs.</summary>
[AttributeUsage(AttributeTargets.ReturnValue)]
public sealed class BorrowedMutFromAttribute : Attribute
{
    /// <summary>Name each parameter the returned value may borrow from.</summary>
    public BorrowedMutFromAttribute(params string[] sources) { }
}
