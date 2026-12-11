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

    // Forgets the check: input 6 reaches RateFor.
    [ProveFails("breaks the Requires of Rates::RateFor")]
    static int ParseUnchecked(int input)
    {
        Contract.Ensures(Contract.Result<int>() >= 0);
        return RateFor(input);
    }

    // Checks, but one too far.
    [ProveFails("breaks the Requires of Rates::RateOf")]
    static int ParseOffByOne(int input)
    {
        Contract.Ensures(Contract.Result<int>() >= 0);
        return input >= 3 && input <= 6 ? RateOf(input) : 0;
    }

    // Promises more than RateFor does: RateFor(5) is 50. Only RateFor's
    // contract is known here, not its body.
    [ProveFails("breaks its Ensures")]
    static int Discounted(int level)
    {
        Contract.Requires(level >= 3 && level <= 5);
        Contract.Ensures(Contract.Result<int>() <= 40);
        return RateFor(level);
    }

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
    static int Price(int[] rates, int level)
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
    static int PriceAnyTable(int[] rates, int input)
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
