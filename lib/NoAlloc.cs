// [NoAlloc] and [NoLock], for programs and for lib/ itself (zerocore has
// internal copies of its own): scripts/no-alloc, which checks lib/, and the
// SDK's warning ZERO027, which checks programs, match them by name.

using System;

/// <summary>
/// The method must not allocate (new, a boxed value, an array, malloc), in
/// its own code or anything it calls: an interrupt or a signal can run it in
/// the middle of malloc, which the allocation would corrupt. Checked at
/// build time on every target but .NET (warning ZERO027), against the
/// target's own zerocore; a library's against every target's.
/// Interrupt handlers (Interrupts.Attach, Board.StartTicks, Pin.OnChange)
/// are checked as if marked with this and [NoLock].
/// Constructing an exception in the program counts even on a throw path.
/// The check cannot prove implicit checks or library argument failures safe.
/// In an interrupt handler, a failed bounds or null check gives the handler's
/// own Catch.Run a shared exception. Without one, the program stops without
/// allocating. In a signal handler of your own, the same check can allocate.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Constructor)]
public sealed class NoAllocAttribute : Attribute { }

/// <summary>
/// The method must not wait for a lock (lock, Monitor, SemaphoreSlim, a
/// spin lock, a sleep), in its own code or anything it calls: if the code
/// an interrupt or a signal stopped holds that lock, it waits forever.
/// Checked at build time as [NoAlloc] is (warning ZERO027).
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class NoLockAttribute : Attribute { }

/// <summary>
/// Accept an indirect call or first-use cost in this method for ZERO027.
/// Give the reason and the Type.Member shown by the warning. This applies
/// to every call of that name here. The SDK trusts the reason.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Constructor, AllowMultiple = true)]
public sealed class HandlerSafeAttribute : Attribute
{
    public HandlerSafeAttribute(string reason, string call) { }
}

/// <summary>
/// Ask DotNetProve to check that no modeled exception escapes the method
/// or constructor on allowed inputs. Run the prover on the compiled IL.
/// The attribute alone performs no runtime or SDK build check.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Constructor)]
public sealed class NoThrowAttribute : Attribute { }

/// <summary>
/// Ask DotNetProve to check that every allowed input throws exactly
/// the specified exception type in the compiled IL.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Constructor)]
public sealed class MustThrowAttribute : Attribute
{
    public MustThrowAttribute(Type exceptionType) { }
}

/// <summary>Allows normal returns and the listed exact exception types. Repeat to allow more types.</summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Constructor, AllowMultiple = true)]
public sealed class ThrowsAttribute : Attribute
{
    public ThrowsAttribute(Type exceptionType) { }
}

// lib/'s own methods that allocate only the first time and keep what they
// made (zerocore has its copy): scripts/no-alloc reports what reaches one
// as allocating on its first use, not on every call. The mark is taken on
// trust (but for its delegate and virtual calls): say next to it where the
// method keeps what it made, and keep the marks few.
[AttributeUsage(AttributeTargets.Method)]
internal sealed class AllocatesOnceAttribute : Attribute { }
