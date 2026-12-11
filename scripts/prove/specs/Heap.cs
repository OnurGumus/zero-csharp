// Objects that point at objects: a field holding a reference, a type test,
// a virtual call. A reference read from a field is null, an object already
// seen, or one not seen yet (a new one of each type it can be, up to a few
// of each); a counterexample names which.

using System;
using System.Diagnostics.Contracts;

sealed class Link
{
    public int Value;
    public Link Next;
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
    public Figure Content;
    public int Count;
}

sealed class PBox(int v)
{
    public int V = v;
    public int P => V;
}

static class Heap
{
    // The next link may be null.
    [ProveFails("uses a field of null")]
    static bool NextUnchecked(Link a) => a == null || a.Next.Value == a.Next.Value;

    [Prove]
    static bool NextChecked(Link a) => a == null || a.Next == null || a.Next.Value == a.Next.Value;

    // a.Next may be a itself: the second write is seen through the first.
    [ProveFails("returns false")]
    static bool WriteThroughNext(Link a)
    {
        if (a == null || a.Next == null)
            return true;
        a.Value = 1;
        a.Next.Value = 2;
        return a.Value == 1;
    }

    [Prove]
    static bool WriteThroughOtherNext(Link a)
    {
        if (a == null || a.Next == null || a.Next == a)
            return true;
        a.Value = 1;
        a.Next.Value = 2;
        return a.Value == 1;
    }

    // Two inputs' links may be one object.
    [ProveFails("returns false")]
    static bool LinksOfTwoInputs(Link a, Link b)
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
        for (Link p = list; p != null; p = p.Next)
            sum += p.Value;
        return sum == 6;
    }

    // A list passed in may go round in a circle, or be longer than the
    // objects modelled.
    [ProveFails("a loop still runs|reaches more Link objects")]
    static bool LengthOfAny(Link a)
    {
        int n = 0;
        for (Link p = a; p != null; p = p.Next)
            n++;
        return n >= 0;
    }

    // Storing a link and reading it back gives the same object.
    [Prove]
    static bool StoredLinkReadBack(Link a, Link b)
    {
        if (a == null)
            return true;
        a.Next = b;
        return a.Next == b;
    }

    // A new link is none of the ones already there.
    [Prove]
    static bool NewLinkIsNew(Link a)
    {
        if (a == null)
            return true;
        var n = new Link();
        return a.Next != n && a != n;
    }

    // A type test picks the case.
    [Prove]
    static bool SmallSquare(Figure s)
    {
        if (s is Sq q && q.Side >= 0 && q.Side <= 10)
            return q.Area() <= 100;
        return true;
    }

    // A virtual call runs the override of the object's own type.
    [Prove]
    static bool AreaOfRect(Figure s)
    {
        if (s is Rect r && r.W == 2 && r.H == 3)
            return s.Area() == 6;
        return true;
    }

    [Prove]
    static bool CornersOfAny(Figure s) => s == null || s.Corners() == (s is Dot ? 0 : 4);

    // A Figure may be a Rect or a Dot: the cast fails.
    [ProveFails("casts")]
    static bool CastToSquare(Figure s) => s == null || ((Sq)s).Side == ((Sq)s).Side;

    // A field of a closed type holds any of its cases.
    [ProveFails("returns false")]
    static bool ContentIsSquare(Box b) => b == null || b.Content == null || b.Content is Sq;

    [Prove]
    static bool ContentArea(Box b)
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
    static bool UsesEither(Link a)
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
    static bool CornersKeepsContent(Box b)
    {
        if (b == null || b.Content == null)
            return true;
        Figure c = b.Content;
        CornersOf(c);
        return b.Content == c;
    }

    // Its Ensures is all a caller learns: not which link it is.
    [ProveFails("returns false")]
    static bool EitherIsA(Link a) => a == null || Either(a) == a;
}
