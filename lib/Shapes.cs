// Shapes: what a value is made of, written at build time instead of read by
// reflection at run time. SPIKE (branch type-shapes-spike).
//
// A shape is a readonly struct that holds a value and walks it for a
// visitor: primitives, the members of an object, the items of a sequence.
// The visitor is a struct too, so every call is resolved when the program
// is built, from C# and from F#: no virtual calls, no generic virtual methods (zero mode has
// none), and only the shapes a program uses are in it.
//
//   Shape.Line(new MyShapes.Person(person));
//   // Person { Name = "Ann", Age = 30, Tags = ["a", "b"] }
//
// Every generic method here is generic over structs only (a shape, a
// visitor), never over the value's own type: with a class there, ILC would
// compile one shared body for all classes, and a shape's call from shared
// code needs a lookup at run time that the ILCs of .NET 10 can't make
// ("VTable of type 'IShape`1<System.__Canon>' not computed by the IL
// scanner"; .NET 11's can).
//
// Shapes and visitors must be structs, but the constraints don't say
// `struct`: C#'s struct constraint also asks for a default constructor,
// which an F# struct with a primary constructor doesn't have. A class
// there makes a generic virtual call, which zero mode refuses at build time.
//
// Shapes are passed by value, not `in`: F# can't pass a value for a
// generic `in` parameter. A shape is one field, so the copy is free.
//
// The shapes of the program's own types, and of the arrays, lists and
// nullable values it uses, come from a generator (sdk/ZeroCSharp.Shapes) or
// are written by hand; the ones below are for the primitive types.
//
// Everything is in the TypeShapes namespace: Shape and Shapes are names a
// program uses for its own types, and lib/ is referenced by every package
// built with it, plain .NET projects included.

using System;
using System.Runtime.CompilerServices;

namespace TypeShapes;

/// <summary>
/// Asks for shapes. In C#, <c>[Shape(typeof(T))]</c> on a static partial
/// class asks the generator (sdk/ZeroCSharp.Shapes) for T's shape and the
/// shapes of every type T reaches, as structs nested in that class. The
/// shapes take their types' names, so the attribute, seen from inside the
/// class, finds the shape: in a class nested in a generic type, name the
/// type in full (<c>typeof(global::App.Person)</c>). In F#, <c>[&lt;Shape&gt;]</c>
/// on a record, union or enum asks zero-fsshapes (sdk/ZeroCSharp.FSharpShapes)
/// for <c>TShape</c> and the shapes of the types it reaches.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Enum, AllowMultiple = true)]
public sealed class ShapeAttribute : Attribute
{
    public ShapeAttribute() { }
    public ShapeAttribute(Type type) { }
}

/// <summary>Told what a value is made of, by a shape.</summary>
public interface IShapeVisitor
{
    void Null();
    void Boolean(bool value);
    void Integer(long value);
    /// <summary>A ulong; the other integers come through <see cref="Integer"/>.</summary>
    void Unsigned(ulong value);
    void Double(double value);
    void Char(char value);
    void String(string value);
    /// <summary>
    /// An enum value that a member has: its name, and its bits as a long. A
    /// value no member has comes as a number of the enum's underlying type.
    /// </summary>
    void Enum(string name, long value);
    void BeginObject(string typeName);
    void Member<S>(string name, S shape) where S : IShape;
    void EndObject();
    void BeginSequence(int count);
    void Item<S>(S shape) where S : IShape;
    void EndSequence();
}

/// <summary>A value, with what it is made of.</summary>
public interface IShape
{
    void Accept<V>(ref V visitor) where V : IShapeVisitor;
}

/// <summary>The shapes of the primitive types.</summary>
public static class Shapes
{
    public readonly struct Int32Shape(int value) : IShape
    {
        public void Accept<V>(ref V visitor) where V : IShapeVisitor => visitor.Integer(value);
    }

    public readonly struct Int64Shape(long value) : IShape
    {
        public void Accept<V>(ref V visitor) where V : IShapeVisitor => visitor.Integer(value);
    }

    public readonly struct SByteShape(sbyte value) : IShape
    {
        public void Accept<V>(ref V visitor) where V : IShapeVisitor => visitor.Integer(value);
    }

    public readonly struct ByteShape(byte value) : IShape
    {
        public void Accept<V>(ref V visitor) where V : IShapeVisitor => visitor.Integer(value);
    }

    public readonly struct Int16Shape(short value) : IShape
    {
        public void Accept<V>(ref V visitor) where V : IShapeVisitor => visitor.Integer(value);
    }

    public readonly struct UInt16Shape(ushort value) : IShape
    {
        public void Accept<V>(ref V visitor) where V : IShapeVisitor => visitor.Integer(value);
    }

    public readonly struct UInt32Shape(uint value) : IShape
    {
        public void Accept<V>(ref V visitor) where V : IShapeVisitor => visitor.Integer(value);
    }

    public readonly struct UInt64Shape(ulong value) : IShape
    {
        public void Accept<V>(ref V visitor) where V : IShapeVisitor => visitor.Unsigned(value);
    }

    public readonly struct SingleShape(float value) : IShape
    {
        public void Accept<V>(ref V visitor) where V : IShapeVisitor => visitor.Double(value);
    }

    public readonly struct BooleanShape(bool value) : IShape
    {
        public void Accept<V>(ref V visitor) where V : IShapeVisitor => visitor.Boolean(value);
    }

    public readonly struct DoubleShape(double value) : IShape
    {
        public void Accept<V>(ref V visitor) where V : IShapeVisitor => visitor.Double(value);
    }

    public readonly struct CharShape(char value) : IShape
    {
        public void Accept<V>(ref V visitor) where V : IShapeVisitor => visitor.Char(value);
    }

    public readonly struct StringShape(string value) : IShape
    {
        public void Accept<V>(ref V visitor) where V : IShapeVisitor
        {
            if (value is null)
                visitor.Null();
            else
                visitor.String(value);
        }
    }
}

/// <summary>
/// Writes a value in a format of its own, for people to read:
/// <c>Point { X = 1, Y = 2 }</c> as a C# record writes itself, but strings
/// quoted, lists in brackets, <c>true</c> and <c>null</c> as C# code writes
/// them, and a [Flags] enum's combination of members as its number. No .NET
/// method writes this format: it isn't a record's ToString.
/// </summary>
public static class Shape
{
    public static void Write<S>(S shape) where S : IShape
    {
        var printer = new Printer();
        shape.Accept(ref printer);
    }

    public static void Line<S>(S shape) where S : IShape
    {
        Write(shape);
        Out.Line();
    }

    /// <summary>A hash of the value's contents (FNV-1a): the same for equal values.</summary>
    public static int Hash<S>(S shape) where S : IShape
    {
        var hasher = new Hasher { State = unchecked((int)2166136261) };
        shape.Accept(ref hasher);
        return hasher.State;
    }

    struct Printer : IShapeVisitor
    {
        bool _first;

        public void Null() => Out.Write("null");
        public void Boolean(bool value) => Out.Write(value ? "true" : "false");
        public void Integer(long value) => Out.Write(value);

        // Digit by digit: ulong.ToString would bring number formatting in.
        public void Unsigned(ulong value)
        {
            Span<char> digits = stackalloc char[20];
            int start = digits.Length;
            do
            {
                digits[--start] = (char)('0' + (int)(value % 10));
                value /= 10;
            }
            while (value != 0);
            Out.Write(digits.Slice(start));
        }
        public void Double(double value) => Out.Write(value);

        public void Char(char value)
        {
            Out.Write('\'');
            Out.Write(value);
            Out.Write('\'');
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public void String(string value)
        {
            Out.Write('"');
            Out.Write(value);
            Out.Write('"');
        }

        public void Enum(string name, long value) => Out.Write(name);

        public void BeginObject(string typeName)
        {
            Out.Write(typeName);
            Out.Write(" {");
            _first = true;
        }

        public void Member<S>(string name, S shape) where S : IShape
        {
            Name(name);
            shape.Accept(ref this);
            _first = false;
        }

        // Out of line: one call per member instead of this code in each.
        [MethodImpl(MethodImplOptions.NoInlining)]
        void Name(string name)
        {
            Out.Write(_first ? " " : ", ");
            Out.Write(name);
            Out.Write(" = ");
        }

        public void EndObject()
        {
            Out.Write(_first ? "}" : " }");
            _first = false;
        }

        public void BeginSequence(int count)
        {
            Out.Write('[');
            _first = true;
        }

        public void Item<S>(S shape) where S : IShape
        {
            Separate();
            shape.Accept(ref this);
            _first = false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        void Separate()
        {
            if (!_first)
                Out.Write(", ");
        }

        public void EndSequence()
        {
            Out.Write(']');
            _first = false;
        }
    }

    struct Hasher : IShapeVisitor
    {
        public int State;

        void Add(long value)
        {
            for (int i = 0; i < 8; i++)
            {
                State = unchecked((State ^ (int)(value & 0xFF)) * 16777619);
                value >>= 8;
            }
        }

        public void Null() => Add(0);
        public void Boolean(bool value) => Add(value ? 1 : 2);
        public void Integer(long value) => Add(value);
        public void Unsigned(ulong value) => Add(unchecked((long)value));
        // Equal values hash alike: -0.0 as 0.0, every NaN as one NaN.
        public void Double(double value)
        {
            if (value == 0)
                value = 0;
            else if (double.IsNaN(value))
                value = double.NaN;
            Add(BitConverter.DoubleToInt64Bits(value));
        }
        public void Char(char value) => Add(value);

        [MethodImpl(MethodImplOptions.NoInlining)]
        public void String(string value)
        {
            foreach (char c in value)
                Add(c);
            Add(-1);
        }

        public void Enum(string name, long value) => Add(value);
        public void BeginObject(string typeName) => Add(3);
        public void Member<S>(string name, S shape) where S : IShape => shape.Accept(ref this);
        public void EndObject() => Add(4);
        public void BeginSequence(int count) => Add(count);
        public void Item<S>(S shape) where S : IShape => shape.Accept(ref this);
        public void EndSequence() => Add(5);
    }
}
