// Shapes (lib/Shapes.cs) in an SDK project: the SDK runs the [Shape]
// generator (sdk/ZeroCSharp.Shapes) for C#. The docs: regions are quoted by
// docs/guides/generated-code/walk-a-type-without-reflection.md.
using System.Collections.Generic;
using TypeShapes;

namespace CsShapes;

// docs:types
public enum Suit { Hearts, Spades }

public record Card(Suit Suit, int Rank);

public class Hand
{
    public string Player { get; set; }
    public float Score { get; set; }
    public List<Card> Cards { get; set; }
}
// docs:end

// docs:ask
[Shape(typeof(Hand))]
public static partial class GameShapes;
// docs:end

// docs:outline
// One line per value, indented by how deep in the value it is.
public struct Outline : IShapeVisitor
{
    int _depth;
    string _name;   // the member whose value comes next, if any

    void Start()
    {
        for (int i = 0; i < _depth; i++)
            Out.Write("  ");
        if (_name != null)
        {
            Out.Write(_name);
            Out.Write(": ");
            _name = null;
        }
    }

    void Leaf(string text)
    {
        Start();
        Out.Line(text);
    }

    public void Null() => Leaf("-");
    public void Boolean(bool value) => Leaf(value ? "yes" : "no");
    // $"..." goes straight to the output here, without making a string.
    public void Integer(long value) { Start(); Out.Line($"{value}"); }
    public void Unsigned(ulong value) { Start(); Out.Line($"{value}"); }
    public void Double(double value) { Start(); Out.Line($"{value}"); }
    public void Char(char value) { Start(); Out.Line($"{value}"); }
    public void String(string value) => Leaf(value ?? "-");
    public void Enum(string name, long value) => Leaf(name);

    public void BeginObject(string typeName)
    {
        Start();
        Out.Line(typeName);
        _depth++;
    }

    public void Member<S>(string name, S shape) where S : IShape
    {
        _name = name;
        shape.Accept(ref this);
    }

    public void EndObject() => _depth--;

    public void BeginSequence(int count)
    {
        Start();
        Out.Line($"{count} items");
        _depth++;
    }

    public void Item<S>(S shape) where S : IShape => shape.Accept(ref this);

    public void EndSequence() => _depth--;
}
// docs:end

public static class Program
{
    public static int Main()
    {
        // docs:print
        var hand = new Hand
        {
            Player = "Ann",
            Score = 2.5f,
            Cards = new List<Card> { new(Suit.Hearts, 12), new(Suit.Spades, 1) },
        };
        Shape.Line(new GameShapes.Hand(hand));
        // docs:end
        // docs:hash
        var again = new Hand
        {
            Player = "Ann",
            Score = 2.5f,
            Cards = new List<Card> { new(Suit.Hearts, 12), new(Suit.Spades, 1) },
        };
        int a = Shape.Hash(new GameShapes.Hand(hand));
        int b = Shape.Hash(new GameShapes.Hand(again));
        Out.Line(a == b ? "same contents" : "different");
        // docs:end
        // docs:walk
        var outline = new Outline();
        new GameShapes.Hand(hand).Accept(ref outline);
        // docs:end
        Edges.Check.Run();
        return 0;
    }
}
