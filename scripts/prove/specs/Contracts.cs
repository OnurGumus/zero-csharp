// Contracts across calls: what a method needs (Requires) is checked where
// it is called, and what it promises (Ensures) is all its callers know of
// it. Every method here with a contract is proved on its own.
//
// The chain: RateFor needs a level from 3 to 5. Whoever passes it one must
// know that, from its own Requires or from a check, all the way up to the
// code that reads the input.

using System;
using System.Diagnostics.Contracts;

static class Rates
{
    // Levels 3, 4 and 5 have a rate.
    static int RateFor(int level)
    {
        Contract.Requires(level >= 3 && level <= 5);
        Contract.Ensures(Contract.Result<int>() >= 30 && Contract.Result<int>() <= 50);
        return level * 10;
    }

    // Passes its requirement up to its callers.
    static int RateOf(int level)
    {
        Contract.Requires(level >= 3 && level <= 5);
        Contract.Ensures(Contract.Result<int>() >= 30);
        return RateFor(level);
    }

    // Reads the input: checks it before it reaches RateOf.
    static int Parse(int input)
    {
        Contract.Ensures(Contract.Result<int>() == 0 || Contract.Result<int>() >= 30);
        if (input < 3 || input > 5)
            return 0;
        return RateOf(input);
    }

    // docs:rates-unchecked
    // Forgets the check: input 6 reaches RateFor.
    [ProveFails("breaks the Requires of Rates::RateFor")]
    static int ParseUnchecked(int input)
    {
        Contract.Ensures(Contract.Result<int>() >= 0);
        return RateFor(input);
    }
    // docs:end

    // Checks, but one too far.
    [ProveFails("breaks the Requires of Rates::RateOf")]
    static int ParseOffByOne(int input)
    {
        Contract.Ensures(Contract.Result<int>() >= 0);
        return input >= 3 && input <= 6 ? RateOf(input) : 0;
    }

    // docs:rates-discounted
    // Promises more than RateFor does: RateFor(5) is 50. Only RateFor's
    // contract is known here, not its body.
    [ProveFails("breaks its Ensures")]
    static int Discounted(int level)
    {
        Contract.Requires(level >= 3 && level <= 5);
        Contract.Ensures(Contract.Result<int>() <= 40);
        return RateFor(level);
    }
    // docs:end

    // A promise its body doesn't keep...
    [ProveFails("breaks its Ensures")]
    static int Broken(int level)
    {
        Contract.Requires(level >= 3 && level <= 5);
        Contract.Ensures(Contract.Result<int>() >= 30);
        return level;
    }

    // ...makes its callers unproved, though they follow from it.
    [ProveFails("relies on the contract of Rates::Broken")]
    static int UsesBroken(int level)
    {
        Contract.Requires(level >= 3 && level <= 5);
        Contract.Ensures(Contract.Result<int>() >= 30);
        return Broken(level);
    }

    // A [Prove] spec calls them too.
    [Prove]
    static bool ParseNeverBetween(int input)
    {
        int rate = Parse(input);
        return rate == 0 || rate >= 30;
    }
}

// The same chain over an array: the requirement is about an index.
static class Table
{
    // rates holds levels 0..5; only 3..5 are priced.
    static int Price(int[]? rates, int level)
    {
        Contract.Requires(rates != null && rates.Length == 6);
        Contract.Requires(level >= 3 && level <= 5);
        return rates[level];
    }

    static int PriceOf(int[] rates, int input)
    {
        Contract.Requires(rates != null && rates.Length == 6);
        return input >= 3 && input <= 5 ? Price(rates, input) : -1;
    }

    // Any table: null, or rates[5] not there.
    [ProveFails("breaks the Requires of Table::Price")]
    static int PriceAnyTable(int[]? rates, int input)
        => input == 5 ? Price(rates, input) : -1;

    // Without Price's Requires, the indexing is checked as is: out of range
    // (which also reads outside the array's memory).
    [ProveFails("reads an array out of range|reads outside its memory")]
    static int Peek(int[] rates, int level)
    {
        Contract.Requires(rates != null && level >= 0);
        Contract.Ensures(true);
        return rates[level];
    }

    // A new array: its length is known. Price writes no memory, so the
    // table is as it was after the call.
    [Prove]
    static bool NewTable(int level)
    {
        Prove.Assume(level >= 3 && level <= 5);
        var rates = new int[6];
        rates[level] = level * 10;
        Price(rates, level);
        return rates[level] == level * 10 && rates[0] == 0;
    }

    [ProveFails("makes an array of negative length")]
    static bool NegativeLength(int n)
    {
        Prove.Assume(n < 0);
        var a = new byte[n];
        return a.Length == n;
    }

    // Keep both allocation limits under test. Either counterexample alone
    // would satisfy a single ProveFails listing the two reasons.
    [ProveFails("makes an array longer than Array.MaxLength")]
    static bool ExcessiveLength(int n)
    {
        Prove.Assume(n >= 0);
        var a = new byte[n];
        return a.Length == n;
    }
}

// A contract proved for spans in separate memory ([SeparateInputs]): a
// caller must pass separate ones, as Base64's callers must.
static class Copying
{
    [SeparateInputs]
    static void CopyFirst(Span<int> to, ReadOnlySpan<int> from)
    {
        Contract.Requires(to.Length >= 1 && from.Length >= 1);
        Contract.Ensures(to[0] == from[0]);
        to[0] = from[0];
    }

    [Prove]
    static void CopyHalves(int[] a)
    {
        Prove.Assume(a != null && a.Length >= 2);
        Span<int> s = a;
        CopyFirst(s.Slice(0, 1), s.Slice(1, 1));
    }

    [ProveFails("passes Copying::CopyFirst spans that share memory")]
    static void CopyOntoItself(int[] a)
    {
        Prove.Assume(a != null && a.Length >= 1);
        CopyFirst(a, a);
    }
}

// [NoAlloc] across contracts: a path that allocates fails, but one its
// Requires rules out isn't taken, and a contracted callee counts as
// allocating unless it is [NoAlloc] too.
static class NoAllocs
{
    [NoAlloc]
    static int Doubled(int n)
    {
        Contract.Requires(n >= 0 && n <= 1000);
        Contract.Ensures(Contract.Result<int>() == 2 * n);
        return 2 * n;
    }

    static int Halved(int n)
    {
        Contract.Requires(n >= 0);
        Contract.Ensures(Contract.Result<int>() == n / 2);
        return n / 2;
    }

    // The array only for counts its Requires rules out.
    [NoAlloc]
    static int Small(int count)
    {
        Contract.Requires(count >= 0 && count <= 8);
        Contract.Ensures(Contract.Result<int>() == 2 * count);
        if (count > 8)
            return new int[count].Length;
        return Doubled(count);
    }

    [NoAlloc]
    [ProveFails("allocates: new array")]
    static bool Buffered(int count)
    {
        Prove.Assume(count >= 0 && count <= 8);
        return new int[count].Length == count;
    }

    [NoAlloc]
    [ProveFails("allocates: calls NoAllocs::Halved")]
    static bool CallsUnmarked(int n)
    {
        Prove.Assume(n >= 0 && n <= 1000);
        return Halved(n) <= n;
    }
}

// A contracted struct constructor marked [NoAlloc]: making the struct
// allocates nothing, and its callers may say so.
struct Level
{
    public int Value;

    [NoAlloc]
    public Level(int value)
    {
        Contract.Requires(value >= 0 && value <= 9);
        Value = value;
    }
}

sealed class BadLevelException(int[]? tried) : Exception
{
    public int[]? Tried { get; } = tried;
}

static class NoAllocChecks
{
    [NoAlloc]
    static int MakesLevel(int value)
    {
        Contract.Requires(value >= 0 && value <= 9);
        return new Level(value).Value >= 0 ? 1 : 0;
    }

    // The old way of writing a Requires: what the throw's arguments make
    // is on a path the method's own proof rules out.
    [NoAlloc]
    static int Checked(int value)
    {
        if (value < 0)
            throw new BadLevelException(new int[1]);
        Contract.EndContractBlock();
        return value;
    }

    // Made in the block, but on the path that doesn't throw too.
    [NoAlloc]
    [ProveFails("allocates: new array")]
    static int CheckedLate(int value)
    {
        int[] tried = new int[1];
        if (value < 0)
            throw new BadLevelException(tried);
        Contract.EndContractBlock();
        return value;
    }

    // Found by its mark alone: an effect check, its result not asked for.
    [NoAlloc]
    static bool IsSmall(int value) => value < 10;
}

// Allocations the contract block rules out, wherever they are made in it.
sealed class NativeFailureException(nint at) : Exception
{
    public nint At { get; } = at;
}

static class NoAllocBlocks
{
    static int[] MakeTried() => new int[1];

    // In a helper the throw's argument calls.
    [NoAlloc]
    static int CheckedThroughHelper(int value)
    {
        if (value < 0)
            throw new BadLevelException(MakeTried());
        Contract.EndContractBlock();
        return value;
    }

    // In a Requires, only for inputs it forbids.
    [NoAlloc]
    static int RequiresAllocatesWhenBroken(int n)
    {
        Contract.Requires(n >= 0 || new int[1].Length == 0);
        return n;
    }

    // From the C heap, in the throw's argument.
    [NoAlloc]
    static int CheckedNative(int value)
    {
        if (value < 0)
            unsafe { throw new NativeFailureException((nint)System.Runtime.InteropServices.NativeMemory.Alloc(1)); }
        Contract.EndContractBlock();
        return value;
    }

    // The helper's array on the path that doesn't throw: still fails.
    [NoAlloc]
    [ProveFails("allocates: new array")]
    static int HelperBeforeCheck(int value)
    {
        int[] tried = MakeTried();
        if (value < 0)
            throw new BadLevelException(tried);
        Contract.EndContractBlock();
        return value;
    }
}

// The runtime guard alone supplies a precondition across the call.
static class GuardedNames
{
    // docs:guard-initial
    static char Initial(string? name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        return name[0];
    }
    // docs:end

    // Check the guard itself, including which exceptions can escape
    // before the first character is read.
    // docs:guard-throws
    [Throws(typeof(ArgumentNullException)), Throws(typeof(ArgumentException))]
    static char InitialExceptions(string? name) => Initial(name);
    // docs:end

    // docs:guard-checked
    // The branch establishes both conditions needed to read name[0].
    [Prove]
    static void CheckedName(string? name)
    {
        if (!string.IsNullOrEmpty(name))
            Initial(name);
    }
    // docs:end

    // An empty string must fail at the call even without an explicit Contract.Requires.
    [ProveFails("breaks the Requires of GuardedNames::Initial")]
    static void EmptyName() => Initial("");
}
