// Test: shapes (lib/Shapes.cs), what reflection gives .NET programs, written
// at build time by the generator (sdk/ZeroCSharp.Shapes). SPIKE. Sized for
// a small machine. Exit code = number of failed checks.
// Build: ./build.sh SmallTypeShapes

using System;
using System.Collections.Generic;
using TypeShapes;

namespace SmallTypeShapesSample;

public enum Color { Red, Green, Blue = 10 }

// Two names for 0: .NET's ToString says Low, the first declared.
public enum Level { Low = 0, Default = 0, High = 1 }

public enum Big : ulong { Max = ulong.MaxValue }

public record struct Point(int X, int Y);

public class Person
{
    public string? Name { get; set; }
    public int Age { get; set; }
    public Color Favorite { get; set; }
    public Point? Home { get; set; }
    public List<string>? Tags { get; set; }
    public int[]? Scores { get; set; }
}

public class Base
{
    public object? Value { get; set; }
    public int Count;
}

// Hides both of Base's members: its own are the ones value.Value and
// value.Count read, so they are the ones the shape walks.
public class Derived : Base
{
    public new string? Value { get; set; }
    public new int Count;
}

// Not public: its shape is internal too. (A float member is in the SDK's
// csshapes test: printing it brings in double formatting, too big here.)
internal class Gauge
{
    public byte Small;
    public ulong Huge;
    public Level Level;
    public Big Big;
    public string? @class;
    public Derived? Derived;
}

// [Shape] on the second declaration of the class, not the first.
public static partial class ProbeShapes
{
}

// The generator writes ProbeShapes.Person, and the shapes of what a Person
// reaches: ProbeShapes.Point, ProbeShapes.Color, ProbeShapes.ListOfString...
[Shape(typeof(Person))]
[Shape(typeof(Gauge))]
public static partial class ProbeShapes;

public static class Program
{
    static int s_failed;
    // Never true: what goes through Opaque isn't known when the program is
    // built, so ILC can't fold the shapes' calls away.
    static bool s_never;

    static T Opaque<T>(T value) => s_never ? default! : value;

    static void Check(bool ok, string what)
    {
        if (!ok)
        {
            Out.Line("FAIL " + what);
            s_failed++;
        }
    }

    static Person Ann() => new Person
    {
        Name = Opaque("Ann"),
        Age = Opaque(30),
        Favorite = Opaque(Color.Blue),
        Home = new Point(Opaque(1), 2),
        Tags = new List<string> { Opaque("a"), "b" },
        Scores = new[] { 7, 8, Opaque(9) },
    };

    public static int Main()
    {
        s_never = false;
        Person ann = Ann();
        var bob = new Person { Name = Opaque("Bob"), Favorite = (Color)Opaque(3) };

        Shape.Line(new ProbeShapes.Person(ann));
        Shape.Line(new ProbeShapes.Person(bob));
        Shape.Line(new ProbeShapes.Person(Opaque<Person?>(null)));
        Shape.Line(new ProbeShapes.Point(new Point(Opaque(-3), 4)));

        var gauge = new Gauge
        {
            Small = Opaque((byte)200),
            Huge = Opaque(ulong.MaxValue),
            Level = Opaque(Level.Default),
            Big = (Big)Opaque(ulong.MaxValue - 1),
            @class = Opaque("x"),
            Derived = new Derived { Value = Opaque("v"), Count = 2 },
        };
        ((Base)gauge.Derived).Count = 1;
        Shape.Line(new ProbeShapes.Gauge(gauge));

        Person ann2 = Ann();
        Check(Shape.Hash(new ProbeShapes.Person(ann)) == Shape.Hash(new ProbeShapes.Person(ann2)), "equal values hash alike");
        Check(Shape.Hash(new ProbeShapes.Person(ann)) != Shape.Hash(new ProbeShapes.Person(bob)), "different values hash apart");
        ann2.Scores![2] = 10;
        Check(Shape.Hash(new ProbeShapes.Person(ann)) != Shape.Hash(new ProbeShapes.Person(ann2)), "a changed item changes the hash");

        Out.Line(s_failed == 0 ? "All checks passed." : "Some checks failed.");
        return s_failed;
    }
}
