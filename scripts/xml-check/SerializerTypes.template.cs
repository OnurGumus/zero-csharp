// The types the serializer check writes and reads, built twice: once with
// .NET's System.Xml.Serialization (namespace NetTypes), once with lib/'s
// (ZeroTypes), whose code sdk/ZeroCSharp.Xml generates (check-xml.sh).
// SER_NS and TYPES_NS are filled in for each.

using System.Collections.Generic;
using SER_NS;

namespace TYPES_NS
{
    public enum Color { Red, Green = 5, [XmlEnum("bleu")] Blue, [XmlIgnore] Hidden = 9 }

    [System.Flags]
    public enum Access { None = 0, Read = 1, Write = 2, [XmlEnum("x")] Execute = 4, All = 7 }

    public enum Small : byte { A = 1, B = 200 }

    public enum Big : long { Min = long.MinValue, Zero = 0, Max = long.MaxValue }

    public class Primitives
    {
        public bool Bool;
        public byte Byte;
        public sbyte SByte;
        public short Short;
        public ushort UShort;
        public int Int;
        public uint UInt;
        public long Long;
        public ulong ULong;
        public float Float;
        public double Double;
        public decimal Decimal;
        public char Char;
        public string String;
    }

    public class Nullables
    {
        public int? Int;
        public double? Double;
        public bool? Bool;
        public Color? Color;
        public char? Char;
        public Point? Point;
        public decimal? Decimal;
        public Access? Rights { get; set; }
    }

    public struct Point
    {
        public int X;
        public int Y;
        [XmlAttribute] public string Label;
    }

    [XmlType("item", Namespace = "urn:items")]
    public class Item
    {
        [XmlAttribute("id")] public int Id;
        [XmlAttribute] public Color Color;
        [XmlAttribute("acc")] public Access Access;
        [XmlText] public string Text;
    }

    public class Measure
    {
        [XmlAttribute] public string Unit;
        [XmlText] public double Value;
    }

    public class Base
    {
        public string BaseName;
        public int BaseNumber { get; set; }
    }

    public class Derived : Base
    {
        public string Extra;
    }

    [XmlInclude(typeof(Circle)), XmlInclude(typeof(Square))]
    public abstract class Shape
    {
        [XmlAttribute] public string Name;
    }

    public class Circle : Shape
    {
        public double Radius;
    }

    [XmlType("square", Namespace = "urn:shapes")]
    public class Square : Shape
    {
        public int Side;
        public Shape Inside;
    }

    // Shapes in the serializer's default namespace, where [XmlInclude] puts
    // Circle and Square: written with xsi:type.
    public class Drawing
    {
        public Shape Main;
        public List<Shape> All;
        [XmlElement("s")] public Shape[] Flat;
        public Base Owner;
    }

    public class Box<T>
    {
        public T Value;
        public List<T> Items;
    }

    public static class Outer
    {
        public class Nested
        {
            [XmlAttribute] public Hue Hue;
            public Hue[] Hues;
        }
    }

    [XmlType("hue", Namespace = "urn:hue")]
    public enum Hue { Light, [XmlEnum("dim")] Dark }

    public class Line
    {
        [XmlAttribute] public int Qty;
        public string Product;
        public decimal Price;
        public Small Size;
    }

    public class Inner
    {
        public string Name;
        public Inner Child;
        [XmlAttribute("k")] public char Kind;
    }

    [XmlRoot("order", Namespace = "urn:orders")]
    public class Order : Base
    {
        [XmlAttribute("number")] public long Number;
        [XmlAttribute(Namespace = "urn:attrs")] public string Tag;
        [XmlAttribute] public Access Flags;
        public string Customer { get; set; }
        [XmlElement("note", IsNullable = true)] public string Note;
        public Primitives Values;
        public Nullables Maybe;
        public Point Where;
        public Point? MaybeWhere;
        public List<Item> Items;
        public Item[] ItemArray;
        [XmlArray("tags"), XmlArrayItem("tag")] public List<string> Tags;
        [XmlArray(IsNullable = true)] public int[] Numbers;
        [XmlElement("line")] public List<Line> Lines;
        [XmlElement("code")] public string[] Codes;
        [XmlElement("n")] public int?[] Flat;
        public List<List<int>> Grid;
        public int[][] Jagged;
        public List<Color> Colors;
        public Access Rights;
        public Measure Weight;
        [XmlElement(Namespace = "urn:other")] public Inner Other;
        public List<int?> MaybeNumbers;
        public List<string> Names { get; } = new List<string>();
        public Base Parent;
        [XmlIgnore] public int Ignored;
        public Small Small;
        public Big Big;
        [XmlArray("wrapped", Namespace = "urn:w", IsNullable = true), XmlArrayItem("p", Namespace = "urn:x", IsNullable = false)]
        public Point[] Points;
        public Shape Shape;
        public List<Shape> Shapes;
        public Box<int> IntBox;
        public List<Box<string>> Boxes;
        public Outer.Nested Nest;
    }

    public class Node
    {
        [XmlAttribute] public string Id;
        public string Value;
        public List<Node> Children;
        public Node Next;
        public double Weight { get; set; }
    }

    [XmlRoot(Namespace = "urn:wrap", IsNullable = false)]
    public class Envelope
    {
        public Order Order;
        public Node Node;
        public Pair Pair;
        public Pair[] Pairs;
    }

    [XmlType(Namespace = "urn:pair")]
    public struct Pair
    {
        public string Key;
        public int Value;
        public Inner Inner;
    }

    // The roots: each `new XmlSerializer` here gets its code generated.
    public static class Roots
    {
        public const int Count = 10;

        public static System.Type Type(int i) => i switch
        {
            0 => typeof(Order),
            1 => typeof(Node),
            2 => typeof(Envelope),
            3 => typeof(List<Item>),
            4 => typeof(Item[]),
            5 => typeof(Point),
            6 => typeof(Primitives),
            7 => typeof(Node),
            8 => typeof(List<List<string>>),
            _ => typeof(Drawing),
        };

        public static XmlSerializer Make(int i) => i switch
        {
            0 => new XmlSerializer(typeof(Order)),
            1 => new XmlSerializer(typeof(Node)),
            2 => new XmlSerializer(typeof(Envelope)),
            3 => new XmlSerializer(typeof(List<Item>)),
            4 => new XmlSerializer(typeof(Item[])),
            5 => new XmlSerializer(typeof(Point)),
            6 => new XmlSerializer(typeof(Primitives)),
            7 => new XmlSerializer(typeof(Node), "urn:default"),
            8 => new XmlSerializer(typeof(List<List<string>>)),
            _ => new XmlSerializer(typeof(Drawing)),
        };
    }
}
