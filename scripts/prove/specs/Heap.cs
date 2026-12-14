// Objects that point at objects: a field holding a reference, a type test,
// a virtual call. A reference read from a field is null, an object already
// seen, or one not seen yet (a new one of each type it can be, up to a few
// of each); a counterexample names which.

using System;
using System.Diagnostics.Contracts;

sealed class Link
{
    public int Value;
    public Link? Next;
}

// Closed: only this assembly can derive from it (its constructor isn't
// public), so a Figure is a Sq, a Rect, a Dot or null.
abstract class Figure
{
    internal Figure() { }
    public abstract int Area();
    public virtual int Corners() => 4;
}

sealed class Sq : Figure
{
    public int Side;
    public override int Area() => Side * Side;
}

sealed class Rect : Figure
{
    public int W, H;
    public override int Area() => W * H;
}

sealed class Dot : Figure
{
    public override int Area() => 0;
    public override int Corners() => 0;
}

sealed class Box
{
    public Figure? Content;
    public int Count;
}

sealed class PBox(int v)
{
    public int V = v;
    public int P => V;
}

// A `new virtual` method starts a slot of its own: a call through the
// base runs the base's method, one through Loud the newest override.
class Speaker
{
    internal Speaker() { }
    public virtual int Say() => 1;
}

class Loud : Speaker
{
    internal Loud() { }
    public new virtual int Say() => 2;
}

sealed class Louder : Loud
{
    public override int Say() => 3;
}

// Open: another assembly may derive from either.
public class Vehicle
{
    public int Wheels;
}

public class Car : Vehicle { }

sealed class Tally
{
    public int N;
}

// Called through an interface: Quiet doesn't write, but a struct (boxed)
// implements it too, so the classes aren't all its objects.
interface IBump
{
    void Bump(Tally t);
}

sealed class Quiet : IBump
{
    void IBump.Bump(Tally t) { }
}

struct Noisy : IBump
{
    void IBump.Bump(Tally t) => t.N++;
}

// IStep reaches StepA.Step: StepB's `new virtual` method has a slot of its
// own, which the interface doesn't map.
interface IStep
{
    void Step(Tally t);
}

abstract class StepA : IStep
{
    internal StepA() { }
    public virtual void Step(Tally t) => t.N++;
}

class StepB : StepA
{
    internal StepB() { }
    public new virtual void Step(Tally t) { }
}

// The interface reaches GetBase.Get: GetHider's protected `new virtual`
// method implements nothing.
interface IGet
{
    int Get();
}

class GetBase : IGet
{
    internal GetBase() { }
    public virtual int Get() => 1;
}

class GetHider : GetBase, IGet
{
    internal GetHider() { }
    protected new virtual int Get() => 2;
}

// Covariant: a VC, an IOut<string>, is an IOut<object> too.
interface IOut<out T>
{
    T Get();
}

abstract class VBase
{
    internal VBase() { }
}

sealed class VC : VBase, IOut<string?>
{
    public string? Get() => null;
}

// IM on a CM runs BM's explicit IM.M, not AM's public M: the base that
// lists the interface maps it explicitly before any method by name.
interface IM
{
    int M();
}

class AM
{
    internal AM() { }
    public virtual int M() => 1;
}

abstract class BM : AM, IM
{
    int IM.M() => 2;
}

sealed class CM : BM, IM
{
}

class ChainNode
{
    public int Tag;
}

sealed class Chain : ChainNode
{
    public Chain? N;
    public ChainNode? Any;
}

static class Heap
{
    [Prove]
    static bool BaseSlot() => ((Speaker)new Louder()).Say() == 1;

    [Prove]
    static bool NewSlot() => ((Loud)new Louder()).Say() == 3;

    // A Vehicle may be a Car, or a class derived from it the proof can't see.
    [ProveFails("skipped: a type test (Car)")]
    static bool NotACar(Vehicle v) => v is not Car;

    // A field holding a Link can't hold the Sq: a comparison knows it.
    [Prove]
    static bool NextIsNotASquare(Link? a, Sq? s) => a == null || s == null || (object?)a.Next != s;

    // A contract's result can be an object the caller made and passed it.
    static Link Same(Link a)
    {
        Contract.Requires(a != null);
        Contract.Ensures(Contract.Result<Link>() == a);
        return a;
    }

    [Prove]
    static bool SameOfNew()
    {
        var x = new Link { Value = 3 };
        return Same(x).Value == 3;
    }

    [ProveFails("returns false")]
    static bool SameOfNewWrong()
    {
        var x = new Link { Value = 3 };
        return Same(x).Value == 1;
    }

    // The next link may be null.
    [ProveFails("uses a field of null")]
    static bool NextUnchecked(Link? a) => a == null || a.Next!.Value == a.Next.Value;

    [Prove]
    static bool NextChecked(Link? a) => a == null || a.Next == null || a.Next.Value == a.Next.Value;

    // a.Next may be a itself: the second write is seen through the first.
    [ProveFails("returns false")]
    static bool WriteThroughNext(Link? a)
    {
        if (a == null || a.Next == null)
            return true;
        a.Value = 1;
        a.Next.Value = 2;
        return a.Value == 1;
    }

    [Prove]
    static bool WriteThroughOtherNext(Link? a)
    {
        if (a == null || a.Next == null || a.Next == a)
            return true;
        a.Value = 1;
        a.Next.Value = 2;
        return a.Value == 1;
    }

    // Two inputs' links may be one object.
    [ProveFails("returns false")]
    static bool LinksOfTwoInputs(Link? a, Link? b)
    {
        if (a == null || b == null || a.Next == null || b.Next == null)
            return true;
        a.Next.Value = 1;
        b.Next.Value = 2;
        return a.Next.Value == 1;
    }

    // A list made here is the list walked.
    [Prove]
    static bool BuiltListSum()
    {
        var list = new Link { Value = 1, Next = new Link { Value = 2, Next = new Link { Value = 3 } } };
        int sum = 0;
        for (Link? p = list; p != null; p = p.Next)
            sum += p.Value;
        return sum == 6;
    }

    // A list passed in may go round in a circle, or be longer than the
    // objects modelled.
    [ProveFails("a loop still runs|reaches more Link objects")]
    static bool LengthOfAny(Link? a)
    {
        int n = 0;
        for (Link? p = a; p != null; p = p.Next)
            n++;
        return n >= 0;
    }

    // Storing a link and reading it back gives the same object.
    [Prove]
    static bool StoredLinkReadBack(Link? a, Link? b)
    {
        if (a == null)
            return true;
        a.Next = b;
        return a.Next == b;
    }

    // A new link is none of the ones already there.
    [Prove]
    static bool NewLinkIsNew(Link? a)
    {
        if (a == null)
            return true;
        var n = new Link();
        return a.Next != n && a != n;
    }

    // A type test picks the case.
    [Prove]
    static bool SmallSquare(Figure? s)
    {
        if (s is Sq q && q.Side >= 0 && q.Side <= 10)
            return q.Area() <= 100;
        return true;
    }

    // A virtual call runs the override of the object's own type.
    [Prove]
    static bool AreaOfRect(Figure? s)
    {
        if (s is Rect r && r.W == 2 && r.H == 3)
            return s.Area() == 6;
        return true;
    }

    [Prove]
    static bool CornersOfAny(Figure? s) => s == null || s.Corners() == (s is Dot ? 0 : 4);

    // A Figure may be a Rect or a Dot: the cast fails.
    [ProveFails("casts")]
    static bool CastToSquare(Figure? s) => s == null || ((Sq)s).Side == ((Sq)s).Side;

    // A field of a closed type holds any of its cases.
    [ProveFails("returns false")]
    static bool ContentIsSquare(Box? b) => b == null || b.Content == null || b.Content is Sq;

    [Prove]
    static bool ContentArea(Box? b)
    {
        if (b == null || b.Content is not Sq q || q.Side != 3)
            return true;
        return b.Content.Area() == 9;
    }

    // A contract that promises a link: its callers use what it promises.
    static Link Either(Link a)
    {
        Contract.Requires(a != null);
        Contract.Ensures(Contract.Result<Link>() != null);
        return a.Next ?? a;
    }

    [Prove]
    static bool UsesEither(Link? a)
    {
        if (a == null)
            return true;
        Link e = Either(a);
        return e.Value == e.Value;
    }

    // C# calls a property with callvirt; on a sealed class it is a plain
    // call, which only reads.
    static int GetP(PBox b)
    {
        Contract.Requires(b != null);
        Contract.Ensures(Contract.Result<int>() == b.V);
        return b.P;
    }

    [Prove]
    static bool NewPBox(int v) => GetP(new PBox(v)) == v;

    // A virtual call on a closed hierarchy runs one of its overrides, and
    // none of them writes: the box keeps its content.
    static int CornersOf(Figure f)
    {
        Contract.Requires(f != null);
        return f.Corners();
    }

    [Prove]
    static bool CornersKeepsContent(Box? b)
    {
        if (b == null || b.Content == null)
            return true;
        Figure c = b.Content;
        CornersOf(c);
        return b.Content == c;
    }

    // Its Ensures is all a caller learns: not which link it is.
    [ProveFails("returns false")]
    static bool EitherIsA(Link? a) => a == null || Either(a) == a;

    // Its own proof can't tell which Bump runs.
    [ProveFails("skipped: a virtual call to IBump::Bump")]
    static void BumpThrough(IBump b, Tally t)
    {
        Contract.Requires(b != null && t != null);
        b.Bump(t);
    }

    // Quiet doesn't write, but Noisy may be the one passed.
    [ProveFails("returns false")]
    static bool TallyKept(Tally? t)
    {
        if (t == null)
            return true;
        int n = t.N;
        BumpThrough(new Quiet(), t);
        return t.N == n;
    }

    static void StepThrough(IStep s, Tally t)
    {
        Contract.Requires(s != null && t != null);
        s.Step(t);
    }

    // The only IStep is a StepB, whose Step through IStep is StepA's.
    [ProveFails("returns false")]
    static bool StepKept(Tally? t)
    {
        if (t == null)
            return true;
        int n = t.N;
        StepThrough(new StepB(), t);
        return t.N == n;
    }

    // A contract's result is never an object the caller made and kept.
    static Link Fresh()
    {
        Contract.Ensures(Contract.Result<Link>() != null);
        return new Link();
    }

    [Prove]
    static bool FreshIsNotKept()
    {
        var x = new Link { Value = 3 };
        var r = Fresh();
        r.Value = 5;
        return x.Value == 3;
    }

    // The fifth Chain is past the pool: read again through a ChainNode field it
    // is still one that may be none of the first four.
    [ProveFails("returns false")]
    static bool FifthReadAsNode(Chain? a)
    {
        if (a?.N?.N?.N?.N is not { } e || e.N is not { } f)
            return true;
        Chain b = a.N, c = b.N, d = c.N;
        a.Any = f;
        ChainNode g = a.Any;
        return g == a || g == b || g == c || g == d || g == e;
    }

    [Prove]
    static bool HiddenIsNotTheInterfaces() => ((IGet)new GetHider()).Get() == 1;

    // Its Ensures reads the sixth Chain, past the pool.
    [ProveFails("reaches more Chain objects")]
    static int SixthTag(Chain a)
    {
        Contract.Requires(a?.N?.N?.N?.N?.N != null);
        Contract.Ensures(Contract.Result<int>() == a.N!.N!.N!.N!.N!.Tag);
        return a.N!.N!.N!.N!.N!.Tag;
    }

    // Five Chains with tags 0 to 4, so five different ones: the sixth may be
    // a new one, of any tag. Not the caller's to prove from what the pool
    // models.
    [ProveFails("reaches more Chain objects")]
    static bool SixthIsOneOfFive(Chain? a)
    {
        if (a?.N?.N?.N?.N?.N is not { } f)
            return true;
        Chain b = a.N, c = b.N, d = c.N, e = d.N;
        if (a.Tag != 0 || b.Tag != 1 || c.Tag != 2 || d.Tag != 3 || e.Tag != 4)
            return true;
        return SixthTag(a) < 5;
    }

    // Variance isn't modelled: the type test can't say no.
    [ProveFails("skipped: a type test (IOut")]
    static bool NotAnOutOfObject(VBase b) => b is not IOut<object>;

    [Prove]
    static bool ExplicitInBase() => ((IM)new CM()).M() == 2;

    // A Link implements no IOut<...>: it isn't one, variance or not.
    [Prove]
    static bool LinkIsNoOut(Link l) => (object)l is not IOut<object>;
}
