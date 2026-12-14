// Business rules over records: a record class, a record struct and an
// account whose method has a contract over its fields. A counterexample
// names each field, and enums by name.
// DotNetProve takes non-null annotations as input assumptions. Keep nullable
// inputs on null tests, including deliberate dereferences in ProveFails.

using System;
using System.Diagnostics.Contracts;

enum Tier { Basic, Silver, Gold }

enum Sign { Minus = -1, Zero, Plus }

sealed record Order(int Total, Tier Tier, bool Coupon);

readonly record struct Parcel(int Grams, bool Express);

// Its own Equals says a null is equal: == runs it, so != null isn't a
// null test.
// A record whose fields hold objects: its == with null is still only a
// null test, which writes nothing.
sealed record Sack(Link Item);

// A field whose Equals writes: a record's == of two non-null ones runs it.
sealed class Clicker
{
    public int N;
    public override bool Equals(object? o) { N++; return false; }
    public override int GetHashCode() => 0;
}

sealed record Wrap(Clicker X);

// A record named like its operator: `!=` is still not `==`.
sealed record op_EqualityRecord(int X);

// Initializing a plain readonly sentinel is safe for the null test.
sealed record Counted(int X)
{
    public static readonly object Gate = new object();
}

// An initializer that calls into the runtime still needs checking.
sealed record Timed(int X)
{
    public static readonly long Start = Environment.TickCount64;
}

sealed record Odd(int X)
{
    public bool Equals(Odd? other) => true;
    public override int GetHashCode() => X;
}

sealed class Account
{
    public int Balance;
    public int Limit;  // how far below zero it may go

    // Ensures speak of the account after the call: Balance as it is then,
    // OldValue(Balance) as it was.
    public void Withdraw(int amount)
    {
        Contract.Requires(amount > 0);
        Contract.Requires(Limit >= 0 && Balance >= -Limit);
        Contract.Requires(amount <= (long)Balance + Limit);
        Contract.Ensures(Balance == Contract.OldValue(Balance) - amount);
        Contract.Ensures(Limit == Contract.OldValue(Limit));
        Contract.Ensures(Balance >= -Limit);
        Balance -= amount;
    }
}

static class Pricing
{
    static int RawDiscount(Order o)
    {
        int percent = o.Tier == Tier.Gold ? 15 : o.Tier == Tier.Silver ? 10 : 0;
        if (o.Coupon)
            percent += 10;
        if (o.Total >= 1000)
            percent += 5;   // big orders
        return percent;
    }

    // "No one gets more than 25% off": Gold, a coupon and a big order make 30.
    [ProveFails("breaks its Ensures")]
    static int Discount(Order o)
    {
        Contract.Requires(o != null);
        Contract.Ensures(Contract.Result<int>() <= 25);
        return RawDiscount(o);
    }

    static int DiscountCapped(Order? o)
    {
        Contract.Requires(o != null);
        Contract.Ensures(Contract.Result<int>() >= 0 && Contract.Result<int>() <= 25);
        return Math.Min(RawDiscount(o), 25);
    }

    // A record made here keeps what it was given; `with` changes one field.
    [Prove]
    static bool NewOrderKeepsTotal(int total)
        => new Order(total, Tier.Silver, true).Total == total;

    [Prove]
    static bool WithKeepsTheRest(Order o)
    {
        Prove.Assume(o != null);
        Order plain = o with { Coupon = false };
        return plain.Total == o.Total && plain.Tier == o.Tier && !plain.Coupon;
    }

    // An order looked up somewhere may be missing (null): DiscountCapped
    // needs one, so passing it on unchecked fails at the call...
    [ProveFails("breaks the Requires of Pricing::DiscountCapped: o != null")]
    static int DiscountOfLookedUp(Order? o) => DiscountCapped(o);

    // ...and checking it first is proved.
    static int DiscountOfLookedUpChecked(Order? o)
    {
        Contract.Ensures(Contract.Result<int>() >= 0 && Contract.Result<int>() <= 25);
        return o is null ? 0 : DiscountCapped(o);
    }

    // Without any contract, the null is found where it is used.
    [ProveFails("calls get_Tier of null")]
    static int RawDiscountOfAny(Order? o) => RawDiscount(o!);

    // "Every parcel has a fee": the rules leave out exactly 1000 grams.
    [ProveFails("breaks its Ensures")]
    static int Fee(Parcel p)
    {
        Contract.Requires(p.Grams > 0);
        Contract.Ensures(Contract.Result<int>() > 0);
        int fee = p.Grams < 1000 ? 5 : p.Grams > 1000 && p.Grams <= 5000 ? 10 : p.Grams > 5000 ? 20 : -1;
        return p.Express ? fee * 2 : fee;
    }
}

// The first version of Account: Balance + Limit in int overflows, so a
// rich account (Balance near int.MaxValue) can't withdraw at all.
sealed class AccountV1
{
    public int Balance;
    public int Limit;

    public void Withdraw(int amount)
    {
        Contract.Requires(amount > 0 && Limit >= 0 && Balance >= -Limit);
        Contract.Requires(amount <= Balance + Limit);
        Balance -= amount;
    }

    [ProveFails("breaks the Requires of AccountV1::Withdraw: amount <= Balance + Limit")]
    public static void PayRent(AccountV1 a, int rent)
    {
        Contract.Requires(rent > 0 && a != null && a.Limit >= 0 && a.Balance >= -a.Limit);
        if (rent <= a.Balance)
            a.Withdraw(rent);
    }
}

static class Bank
{
    // Withdraws only what the account allows.
    static void PayRent(Account a, int rent)
    {
        Contract.Requires(rent > 0);
        Contract.Requires(a != null);
        Contract.Requires(a.Limit >= 0 && a.Balance >= -a.Limit);
        Contract.Ensures(a.Balance >= -a.Limit);
        if (rent <= a.Balance)
            a.Withdraw(rent);
    }

    // One more than the account allows.
    [ProveFails("breaks the Requires of Account::Withdraw")]
    static void Overdraw(Account a)
    {
        Contract.Requires(a != null && a.Limit >= 0 && a.Balance >= -a.Limit && a.Balance < 1000);
        a.Withdraw(a.Balance + a.Limit + 1);
    }

    // Without Withdraw's Ensures that Limit stays, nothing would be known
    // of it after the call: the call may write any memory.
    [Prove]
    static bool LimitStays(Account a, int amount)
    {
        Prove.Assume(a != null && amount > 0 && a.Limit >= 0 && a.Balance >= -a.Limit && amount <= a.Balance && a.Balance < 1_000_000);
        int limit = a.Limit;
        a.Withdraw(amount);
        return a.Limit == limit && a.Balance >= 0;
    }
}

// A null check on a record goes through its == and != operators, which
// compare (object)left == right first: null against null is equal.
static class NullChecks
{
    [Prove] static bool RecordNe(Order? o) => o != null ? o.Total == o.Total : true;
    [Prove] static bool RecordIsNot(Order? o) => o is not null ? o.Total == o.Total : true;
    [Prove] static bool RecordNeResult(Order? o) { Prove.Assume(o == null); return !(o != null); }

    [ProveFails("returns false")]
    static bool OddNeIsNullTest(Odd? o) => (o != null) == (o is not null);

    // `o != null` in a Requires: the generated operator only reads, so
    // what the caller knows of o survives the call.
    static int Discount(Order o)
    {
        Contract.Requires(o != null && o.Total >= 0);
        Contract.Ensures(Contract.Result<int>() >= 0);
        Contract.Ensures(Contract.Result<int>() <= o.Total);
        return o.Total / 10;
    }

    [Prove]
    static bool DiscountNeverExceedsTotal(Order? o)
    {
        if (o == null || o.Total < 0)
            return true;
        int total = o.Total;
        return Discount(o) <= total;
    }

    static int Weigh(Sack s)
    {
        Contract.Requires(s != null);
        return 1;
    }

    // Weigh writes nothing: the link keeps its value.
    [Prove]
    static bool WeighKeepsLink(Link? l)
    {
        if (l == null)
            return true;
        int v = l.Value;
        Weigh(new Sack(l));
        return l.Value == v;
    }

    // `a == (c ? null : b)`: null only on one way to the call. Its own
    // proof stops at the record's EqualityContract (typeof).
    [ProveFails("skipped: IL Ldtoken")]
    static bool SameWrap(Wrap a, Wrap b, bool c)
    {
        Contract.Requires(a != null && b != null);
        return a == (c ? null : b);
    }

    [ProveFails("returns false")]
    static bool SameKeepsClicks(Wrap? a, Wrap? b)
    {
        if (a == null || b == null || a.X is not { } x || b.X == null)
            return true;
        int n = x.N;
        SameWrap(a, b, false);
        return x.N == n;
    }

    [Prove]
    static bool NamedLikeOperator(op_EqualityRecord? r) => (r != null) == (r is not null);

    // `null != s`: null loaded first, still only a null test.
    static int WeighReversed(Sack s)
    {
        Contract.Requires(null != s);
        return 1;
    }

    [Prove]
    static bool WeighReversedKeepsLink(Link? l)
    {
        if (l == null)
            return true;
        int v = l.Value;
        WeighReversed(new Sack(l));
        return l.Value == v;
    }

    [Prove]
    static bool CountedNullTest(Counted? c) => (c == null) == (c is null);

    [ProveFails("skipped: the static constructor of Timed")]
    static bool TimedNullTest(Timed? c) => (c == null) == (c is null);
}

// A contract block runs before the body and again after it, and each part
// is asked on its own side: the Requires and OldValue's operand speak of D
// before the body zeroes it, so the pass after doesn't divide by it again.
sealed class Divisor
{
    public int D;

    public void Clear()
    {
        Contract.Requires(D == 1 && 10 / D == 10);
        Contract.Ensures(Contract.OldValue(1 / D) == 1);
        Contract.Ensures(D == 0);
        D = 0;
    }
}

class Shape
{
    public int X;
}

// Its own X hides Shape's: two fields, in two places.
sealed class Square : Shape
{
    public new int X;
}

static class Objects
{
    [Prove] static bool HiddenFieldIsItsOwn(Square? s) { if (s == null) return true; s.X = 1; ((Shape)s).X = 2; return s.X == 1; }

    // A local that is null on one path and a new object on the other may
    // still be null after they meet.
    [ProveFails]
    static bool MaybeMadeIsNotNull(bool make)
    {
        Account? a = null;
        if (make)
            a = new Account();
        return a != null;
    }
}

// Its constructor's proof starts from the object new made: fields zero.
sealed class Fresh
{
    public int X;
    public Fresh() { Contract.Ensures(X == 0); }
}

sealed class Meter
{
    public int Count;

    public void Add(int n)
    {
        Contract.Requires(n >= 0);
        Contract.Ensures(Count == Contract.OldValue(Count) + n);
        Count += n;
    }
}

static class ContractSides
{
    // An Ensures speaks of the arguments as passed: setting x before the
    // return doesn't change what a caller of Reset(42) is promised.
    [ProveFails("breaks its Ensures")]
    static int Reset(int x)
    {
        Contract.Ensures(Contract.Result<int>() == x);
        x = 0;
        return x;
    }

    // The Ensures reads a's field, but only after the body: on the way in
    // it is skipped, so a null a still reaches the body and fails there.
    [ProveFails("uses a field of null")]
    static void Empty(Account? a)
    {
        Contract.Ensures(a!.Balance == 0);
        a!.Balance = 0;
    }

    // One of two arrays met with one of two that may be null: may be null.
    [ProveFails("returns false")]
    static bool OneOfFourNotNull(bool c, bool d, bool e, bool f)
    {
        int[] x = c ? new int[1] : new int[2];
        int[]? y = d ? new int[3] : (f ? new int[4] : null);
        int[]? z = e ? x : y;
        return z != null;
    }

    // Assume, like Requires, holds on the way in only: after the body it
    // isn't assumed again, so an Ensures it no longer backs fails.
    [ProveFails("breaks its Ensures")]
    static void Drain(Account a)
    {
        Contract.Requires(a != null);
        Contract.Assume(a.Balance > 0);
        Contract.Ensures(a.Balance > 0);
        a.Balance = 0;
    }

    // Prove.Assume in the contract block is an Assume: on the way in only.
    [ProveFails("breaks its Ensures")]
    static void DrainProveAssume(Account a)
    {
        Contract.Requires(a != null);
        Prove.Assume(a.Balance > 0);
        Contract.Ensures(a.Balance > 0);
        a.Balance = 0;
    }

    // Add's proof takes `this` as never null, so its caller must show it.
    [ProveFails("calls Add of null")]
    static void AddToMaybeNull(Meter? m) => m!.Add(1);

    [Prove]
    static bool AddToChecked(Meter? m)
    {
        if (m is null)
            return true;
        int before = m.Count;
        m.Add(2);
        return m.Count == before + 2;
    }

    // A [Prove] spec with a Requires must still return true.
    [ProveFails("returns false")]
    static bool FalseUnderRequires(int x)
    {
        Contract.Requires(x >= 0);
        return x < 0;
    }

    [Prove]
    static bool TrueUnderRequires(int x)
    {
        Contract.Requires(x >= 0);
        return x >= 0;
    }

    // A string met with null: its Length may be of null.
    [ProveFails("reads the Length of null")]
    static bool LengthOfMaybeNull(bool c) => (c ? "abc" : null)!.Length == 3;

    [Prove]
    static bool LengthChecked(bool c)
    {
        string? s = c ? "abc" : null;
        return s is null || s.Length == 3;
    }

    [Prove]
    static bool NewIsZero() => new Fresh().X == 0;

    // An Assume in a callee's contract block is the caller's to show at the
    // call, as a Requires is: Prove.Assume does nothing at run time, so v = 0
    // reaches the division.
    static int Positive(int x)
    {
        Prove.Assume(x > 0);
        Contract.Ensures(Contract.Result<int>() > 0);
        return x;
    }

    [ProveFails("breaks the Assume of ContractSides::Positive")]
    static bool DivideAfterPositive(int v)
    {
        Positive(v);
        return 10 / v > -100;
    }

    [Prove]
    static bool DivideAfterPositiveChecked(int v) => v <= 0 || Positive(v) > 0 && 10 / v > -100;

    // The old way of writing a Requires: if-throw before EndContractBlock.
    // Its own proof takes the throw's path as ruled out; a caller that
    // doesn't rule it out throws.
    static int NotNegative(int x)
    {
        Contract.Ensures(Contract.Result<int>() >= 0);
        if (x < 0)
            throw new ArgumentOutOfRangeException(nameof(x));
        Contract.EndContractBlock();
        return x;
    }

    [ProveFails("throws")]
    static int NotNegativeOfAny(int x) => NotNegative(x);

    [Prove]
    static bool NotNegativeChecked(int x) => x < 0 || NotNegative(x) >= 0;

    // A negative enum value is named in a counterexample: s = Minus (-1).
    [ProveFails("returns false")]
    static bool NotMinus(Sign s) => s != Sign.Minus;

    // A null test on one of two arrays.
    [Prove]
    static bool PickedIsNotNull(bool c)
    {
        int[] a = c ? new int[1] : new int[2];
        if (a is null)
            return false;
        return true;
    }
}

// A caller may pass one object, one array or overlapping spans twice: each
// spec is proved for every way its inputs can be one another, and a
// counterexample says which way it was.
interface IMarked { }
sealed class Plain { public int X; }

// Its constructor promises the node it's given is left as it was: true,
// as the new node is never that one.
sealed class Node
{
    public int V;
    public Node(Node other)
    {
        Contract.Requires(other != null);
        Contract.Ensures(other.V == Contract.OldValue(other.V));
        V = other.V + 1;
    }
}

static class Aliasing
{
    // Not one array: the runtime can't see a bool[] as a byte[].
    [Prove]
    static bool BoolsAreNotBytes(bool[]? a, byte[]? b)
    {
        if (a is null || b is null || a.Length == 0 || b.Length == 0)
            return true;
        b[0] = 2;
        a[0] = true;
        return b[0] == 2;
    }

    // An int[] can be a uint[] (one array seen as the other).
    [ProveFails("when b is a")]
    static bool IntsMayBeUInts(int[]? a, uint[]? b)
    {
        if (a is null || b is null || a.Length == 0 || b.Length == 0)
            return true;
        b[0] = 2;
        a[0] = 3;
        return b[0] == 2;
    }

    // A sealed class that doesn't implement the interface can't be it.
    [Prove]
    static bool SealedIsNotOtherInterface(Plain? a, IMarked? b) => a == null || b == null || (object)a != b;

    // A constructor's object is new: never one of its arguments.
    [Prove]
    static bool NewIsNotTheArgument(Node? a)
    {
        if (a == null)
            return true;
        int v = a.V;
        _ = new Node(a);
        return a.V == v;
    }

    static void Move(Account from, Account to, int amount)
    {
        from.Balance -= amount;
        to.Balance += amount;
    }

    // Moving money keeps the total, also from an account to itself.
    [Prove]
    static bool MoveKeepsTotal(Account? a, Account? b, int amount)
    {
        if (a == null || b == null)
            return true;
        int before = a.Balance + b.Balance;
        Move(a, b, amount);
        return a.Balance + b.Balance == before;
    }

    // Wrong when a is b.
    [ProveFails]
    static bool OtherAccountUnchanged(Account? a, Account? b)
    {
        if (a == null || b == null)
            return true;
        int keep = b.Balance;
        a.Balance = keep + 1;
        return b.Balance == keep;
    }

    // Wrong when a is b.
    [ProveFails]
    static bool OtherArrayUnchanged(int[]? a, int[]? b)
    {
        if (a == null || b == null || a.Length == 0 || b.Length == 0)
            return true;
        b[0] = 2;
        a[0] = 1;
        return b[0] == 2;
    }

    // Wrong when the spans overlap.
    [ProveFails]
    static bool OtherSpanUnchanged(Span<int> a, ReadOnlySpan<int> b)
    {
        if (a.Length == 0 || b.Length == 0)
            return true;
        int keep = b[0];
        a[0] = keep + 1;
        return b[0] == keep;
    }

    // What a span holds after a write to it, whatever the other is over.
    [Prove]
    static bool WrittenStays(Span<int> a, ReadOnlySpan<int> b)
    {
        if (a.Length == 0)
            return true;
        a[0] = 5;
        int seen = b.Length > 0 ? b[0] : 0;
        return a[0] == 5;
    }
}
