// What the generator must get right beyond the common case (Copilot's review
// of #483): each of these once made it write code that didn't compile, or
// crashed it.

using TypeShapes;

// A type in the global namespace.
public class GlobalThing
{
    public int N = 1;
}

namespace CsShapes.Edges
{
    // A type whose name is a keyword.
    public class @event
    {
        public int Id = 7;
    }

    // A type named as the shape's own method.
    public class Accept
    {
        public int A = 1;
    }

    public class Base
    {
        public int X = 1;
    }

    // A static member hides the inherited one: value.X would be the static.
    public class Derived : Base
    {
        public static new int X = 99;
        public int Y = 2;
    }

    // An == that throws for null: the shape's null check must not call it.
    public class Strict
    {
        public int V = 3;
        public static bool operator ==(Strict a, Strict b) => a.V == b.V;
        public static bool operator !=(Strict a, Strict b) => !(a == b);
        public override bool Equals(object other) => other is Strict s && s.V == V;
        public override int GetHashCode() => V;
    }

    public class Holder
    {
        public GlobalThing Global = new();
        public @event Event = new();
        public Accept Accept = new();
        public Derived Derived = new();
        public Strict Missing;
    }

    // The owner inside a generic record: reopened with its T, as a record.
    // typeof names the type in full: inside the owner, Holder is the shape
    // (Outer<T>.Shapes.Holder), which an attribute can't name (CS0416).
    public partial record Outer<T>
    {
        [Shape(typeof(global::CsShapes.Edges.Holder))]
        public static partial class Shapes;
    }

    public static class Check
    {
        public static void Run()
        {
            Shape.Line(new Outer<int>.Shapes.Holder(new Holder()));
            // Equal doubles hash alike: 0.0 and -0.0, and NaNs whatever their payload.
            bool zeros = Shape.Hash(new global::TypeShapes.Shapes.DoubleShape(0.0)) == Shape.Hash(new global::TypeShapes.Shapes.DoubleShape(-0.0));
            bool nans = Shape.Hash(new global::TypeShapes.Shapes.DoubleShape(double.NaN))
                == Shape.Hash(new global::TypeShapes.Shapes.DoubleShape(System.BitConverter.Int64BitsToDouble(0x7FF8000000000001)));
            Out.Line(zeros && nans ? "doubles hash ok" : "doubles hash wrong");
        }
    }
}
