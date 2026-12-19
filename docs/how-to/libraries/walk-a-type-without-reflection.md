---
title: Walk a type without reflection
index: 39
---

# Walk a type without reflection

A log entry should tell you which cards Ann is holding. Printing the
player's name is easy. Printing a hand means opening its list of cards,
then reading each card's suit and rank. Now suppose you also want to
count how many cards belong to each suit. Do you have to write that traversal twice?

Mark the types with `[Shape]`. At build time a generator writes code
that visits each member in turn. That code is called the **shape**.
You supply a **visitor**, the code that decides what to do with each
member. A printer writes the name and cards to the log. A different
visitor can add one to the count for each suit it sees.

This works well when you know the fields at build time. If a user will
choose fields by name while the program is running, see
[Use reflection](use-reflection.html).

```text
you write                       the generator writes (at build time)
---------                       ------------------------------------
[Shape(typeof(Hand))]           GameShapes.Hand   walks a Hand
static partial class            GameShapes.Card   and the types its
  GameShapes;                   GameShapes.Suit   members reach

Shape.Line(new GameShapes.Hand(hand))

  GameShapes.Hand --BeginObject("Hand")-------------> a visitor
                  --Member("Player", "Ann")---------> (Shape's printer,
                  --Member("Cards", [Card, Card])---> its hasher, or
                  --EndObject()---------------------> your own struct)
```

Nothing runs while the program starts and nothing is looked up by name: a
shape is ordinary code, compiled for the visitors it is used with, and a type
with no shape costs nothing.

Shapes are experimental: the API is in `lib/Shapes.cs`, the generators in
`sdk/ZeroCSharp.Shapes` (C#) and `sdk/ZeroCSharp.FSharpShapes` (F#), and they
may still change.

## Ask for a shape

Take some types:

<!-- sample: sdk/test/fixtures/csshapes/Program.cs types -->
```csharp
public enum Suit { Hearts, Spades }

public record Card(Suit Suit, int Rank);

public class Hand
{
    public string Player { get; set; }
    public float Score { get; set; }
    public List<Card> Cards { get; set; }
}
```

Put a `[Shape]` for each type you start from on a `static partial` class.
Its shapes come from the `TypeShapes` namespace:

<!-- sample: sdk/test/fixtures/csshapes/Program.cs ask -->
```csharp
[Shape(typeof(Hand))]
public static partial class GameShapes;
```

The generator fills the class in with a struct for `Hand`, and for every type
`Hand` reaches through its members: `GameShapes.Card`, `GameShapes.Suit`, and
`GameShapes.ListOfCard` for the list. Each takes its type's name, and holds the
value: `new GameShapes.Hand(hand)` is the shape of that one hand. A project on
`ZeroCSharp.Sdk` runs the generator by itself; nothing goes in the project
file.

## Print and hash

`Shape.Line` writes a value and ends the line, and `Shape.Write` leaves the
line open:

<!-- sample: sdk/test/fixtures/csshapes/Program.cs print -->
```csharp
var hand = new Hand
{
    Player = "Ann",
    Score = 2.5f,
    Cards = new List<Card> { new(Suit.Hearts, 12), new(Suit.Spades, 1) },
};
Shape.Line(new GameShapes.Hand(hand));
```

```text
Hand { Player = "Ann", Score = 2.5, Cards = [Card { Suit = Hearts, Rank = 12 }, Card { Suit = Spades, Rank = 1 }] }
```

It looks like what a C# record prints, but it is a format of its own, made to
be read: strings in quotes, lists in brackets, `null` for nothing, and an enum
value by its name (by its number when no member has it). No .NET method writes
it, so don't compare it with .NET's output.

`Shape.Hash` mixes everything a value holds into an `int`, so two values with
the same contents hash alike even when they are different objects:

<!-- sample: sdk/test/fixtures/csshapes/Program.cs hash -->
```csharp
var again = new Hand
{
    Player = "Ann",
    Score = 2.5f,
    Cards = new List<Card> { new(Suit.Hearts, 12), new(Suit.Spades, 1) },
};
int a = Shape.Hash(new GameShapes.Hand(hand));
int b = Shape.Hash(new GameShapes.Hand(again));
Out.Line(a == b ? "same contents" : "different");
```

```text
same contents
```

`0.0` and `-0.0` hash alike, and so do all NaNs, because they compare equal or
are the same "not a number".

## Write your own visitor

Printing and hashing are two visitors; anything else that walks a value is
a third. A visitor is a struct that implements `IShapeVisitor`, and the
shape calls it in this order:

```text
a number, bool, char,      Integer / Unsigned / Double / Boolean / Char /
string, enum, or null      String / Enum / Null           (one call)

an object                  BeginObject("Hand")
                             Member("Player", shape of the value)
                             Member("Cards",  shape of the value)
                           EndObject()

an array or List<T>        BeginSequence(2)
                             Item(shape of the item)
                             Item(shape of the item)
                           EndSequence()
```

`Member` and `Item` hand over the shape of the value, not the value: to go
into it, call that shape's `Accept` with yourself, and it calls you back. Not
calling it skips the value. Here is a visitor that writes a value as an
outline, one line per value:

<!-- sample: sdk/test/fixtures/csshapes/Program.cs outline -->
```csharp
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
    public void Integer(long value) => Leaf(value.ToString());
    public void Unsigned(ulong value) => Leaf(value.ToString());
    public void Double(double value) => Leaf(value.ToString());
    public void Char(char value) => Leaf(value.ToString());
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
        Out.Line(count.ToString() + " items");
        _depth++;
    }

    public void Item<S>(S shape) where S : IShape => shape.Accept(ref this);

    public void EndSequence() => _depth--;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fsshapes/Program.fs outline-fs -->
```fsharp no-check reason="uses lib/'s TypeShapes: the SDK test fsharp_shapes builds and runs it"
// One line per value, indented by how deep in the value it is.
[<Struct>]
type Outline =
    val mutable Depth: int
    val mutable Name: string // the member whose value comes next, if any

    member this.Start() =
        for _ in 1 .. this.Depth do
            Out.Write "  "
        if not (isNull this.Name) then
            Out.Write this.Name
            Out.Write ": "
            this.Name <- null

    member this.Leaf(text: string) =
        this.Start()
        Out.Line text

    interface IShapeVisitor with
        member this.Null() = this.Leaf "-"
        member this.Boolean value = this.Leaf(if value then "yes" else "no")
        member this.Integer value = this.Leaf(string value)
        member this.Unsigned value = this.Leaf(string value)
        member this.Double value = this.Leaf(string value)
        member this.Char value = this.Leaf(string value)
        member this.String s = this.Leaf(if isNull s then "-" else s)
        member this.Enum(name, _) = this.Leaf name

        member this.BeginObject typeName =
            this.Start()
            Out.Line typeName
            this.Depth <- this.Depth + 1

        member this.Member<'S when 'S :> IShape>(name, shape: 'S) =
            this.Name <- name
            shape.Accept(&this)

        member this.EndObject() = this.Depth <- this.Depth - 1

        member this.BeginSequence count =
            this.Start()
            Out.Line(string count + " items")
            this.Depth <- this.Depth + 1

        member this.Item<'S when 'S :> IShape>(shape: 'S) = shape.Accept(&this)

        member this.EndSequence() = this.Depth <- this.Depth - 1

// Generic over the shape, so the call isn't through the interface: zero mode
// has no generic virtual methods.
let outline<'S when 'S :> IShape> (shape: 'S) =
    let mutable visitor = Outline()
    shape.Accept(&visitor)
```

To walk a value, make the visitor and hand it to the value's shape:

<!-- sample: sdk/test/fixtures/csshapes/Program.cs walk -->
```csharp
var outline = new Outline();
new GameShapes.Hand(hand).Accept(ref outline);
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fsshapes/Program.fs walk-fs -->
```fsharp no-check reason="uses lib/'s TypeShapes: the SDK test fsharp_shapes builds and runs it"
outline (DrawingShape d)
```

```text
Hand
  Player: Ann
  Score: 2.5
  Cards: 2 items
    Card
      Suit: Hearts
      Rank: 12
    Card
      Suit: Spades
      Rank: 1
```

The visitor is passed by `ref`, so what it keeps (here `_depth`) carries from
call to call, and after `Accept` returns it holds whatever it collected.

### Keep shapes and visitors structs

Every generic method in a shape is generic over two structs, the shape and
the visitor, so the compiler makes a copy of the code for each pair and calls
each method directly. Two things would break that:

- **A class as a visitor.** For classes, the compiler shares one copy of the
  code among all of them, and that shared copy can only reach the visitor's
  generic methods by a generic virtual call, which zero mode doesn't have.
- **A shape cast to `IShape`.** Calling `Accept` through the interface is a
  generic virtual call too. Keep the shape's own type: pass it to a method
  generic over `S : IShape`, as `Shape.Line` does and the F# `outline` above.

## In F#

An F# type asks for its shape with `[<Shape>]` on the type itself. Put the
types in a file of their own:

<!-- sample: sdk/test/fixtures/fsshapesgen/Types.fs types-gen -->
```fsharp no-check reason="uses lib/'s TypeShapes: the SDK test fsharp_generated_shapes builds and runs it"
type Point = { X: int; Y: int }

type Figure =
    | Circle of radius: int
    | Rect of width: int * height: int
    | Label of string * Point
    | Group of Figure list // reaches itself
    | Empty

[<Shape>]
type Sketch = { Name: string; Origin: Point; Figures: Figure list }
```

Before fsc runs, the SDK reads the project with the F# compiler and writes
`SketchShape`, and a shape for every type `Sketch` reaches (`PointShape`,
`FigureShape`, `ListOfFigureShape`), into a file it adds to the build. Each
shape takes its type's name and `Shape`, and holds the value:

<!-- sample: sdk/test/fixtures/fsshapesgen/Program.fs print-gen -->
```fsharp no-check reason="uses lib/'s TypeShapes: the SDK test fsharp_generated_shapes builds and runs it"
let sketch =
    { Name = "logo"
      Origin = { X = 1; Y = 2 }
      Figures = [ Circle 3; Group [ Rect(4, 5); Empty ] ] }
Shape.Line(SketchShape sketch)
```

```text
Sketch { Name = "logo", Origin = Point { X = 1, Y = 2 }, Figures = [Circle { radius = 3 }, Group { Item = [Rect { width = 4, height = 5 }, Empty {}] }] }
```

A union case is an object named after the case, and a field without a name
takes the one F# gives it (`Item`, or `Item1`, `Item2` and so on).

F# sees only what earlier files declare, so the generated file goes right
after the last file that declares a type it walks, and a shape can only be
used in the files after that one:

```text
Types.fs          Point, Figure, [<Shape>] Sketch
Shapes.g.fs       SketchShape, PointShape, ...      (written by the build)
Program.fs        Shape.Line(SketchShape sketch)
```

Using a shape in the file that declares its type stops the build with
`ZERO027`, naming the file to move that code out of. The tool walks records,
unions, enums, options and value options, tuples, F# lists, arrays and
`ResizeArray`; a generic type, a class or a function stops the build with
`ZERO027` too. Write the shape of such a type by hand.

### Write a shape by hand

A shape is a struct that implements `IShape`, calls the visitor for each part
of the value, and hands over the shapes of its members (`Shapes.Int32Shape`,
`Shapes.StringShape` and the others for the built-in types). For these types:

<!-- sample: sdk/test/fixtures/fsshapes/Program.fs types-fs -->
```fsharp
type Point = { X: int; Y: int }

type Figure =
    | Circle of radius: int
    | Rect of width: int * height: int
    | Empty

type Drawing = { Name: string; Origin: Point; Figures: Figure list }
```

the shapes are:

<!-- sample: sdk/test/fixtures/fsshapes/Program.fs shapes-fs -->
```fsharp no-check reason="uses lib/'s TypeShapes: the SDK test fsharp_shapes builds and runs it"
[<Struct>]
type PointShape(value: Point) =
    interface IShape with
        member _.Accept<'V when 'V :> IShapeVisitor>(visitor: byref<'V>) =
            visitor.BeginObject "Point"
            visitor.Member("X", Shapes.Int32Shape value.X)
            visitor.Member("Y", Shapes.Int32Shape value.Y)
            visitor.EndObject()

[<Struct>]
type FigureShape(value: Figure) =
    interface IShape with
        member _.Accept<'V when 'V :> IShapeVisitor>(visitor: byref<'V>) =
            match value with
            | Circle r ->
                visitor.BeginObject "Circle"
                visitor.Member("radius", Shapes.Int32Shape r)
            | Rect (w, h) ->
                visitor.BeginObject "Rect"
                visitor.Member("width", Shapes.Int32Shape w)
                visitor.Member("height", Shapes.Int32Shape h)
            | Empty -> visitor.BeginObject "Empty"
            visitor.EndObject()

[<Struct>]
type FigureListShape(value: Figure list) =
    interface IShape with
        member _.Accept<'V when 'V :> IShapeVisitor>(visitor: byref<'V>) =
            visitor.BeginSequence(List.length value)
            let mutable rest = value
            while not rest.IsEmpty do
                visitor.Item(FigureShape rest.Head)
                rest <- rest.Tail
            visitor.EndSequence()

[<Struct>]
type DrawingShape(value: Drawing) =
    interface IShape with
        member _.Accept<'V when 'V :> IShapeVisitor>(visitor: byref<'V>) =
            visitor.BeginObject "Drawing"
            visitor.Member("Name", Shapes.StringShape value.Name)
            visitor.Member("Origin", PointShape value.Origin)
            visitor.Member("Figures", FigureListShape value.Figures)
            visitor.EndObject()
```

A union case is an object named after the case. From there `Shape.Line`,
`Shape.Hash` and your own visitors work as they do in C#:

<!-- sample: sdk/test/fixtures/fsshapes/Program.fs print-fs -->
```fsharp no-check reason="uses lib/'s TypeShapes: the SDK test fsharp_shapes builds and runs it"
let d =
    { Name = "logo"
      Origin = { X = 1; Y = 2 }
      Figures = [ Circle 3; Rect(4, 5); Empty ] }
Shape.Line(DrawingShape d)
```

```text
Drawing { Name = "logo", Origin = Point { X = 1, Y = 2 }, Figures = [Circle { radius = 3 }, Rect { width = 4, height = 5 }, Empty {}] }
```

## What has a shape

The generator walks:

- **Public fields, and public properties with a public getter**, not static
  ones and not indexers, the base class's first, each in the order it is
  declared. A member hidden with `new` is replaced by the one hiding it.
- **Numbers** of every size (`float` comes as a `double`, `ulong` through
  `Unsigned`), `bool`, `char` and `string`.
- **Enums**, by the name of the first member with the value.
- **Classes, structs and records** of your own, and nullable values.
- **Arrays** with one dimension, and `List<T>`.

A `null` object, string, array or list comes as `Null`.

Anything else stops the build with `ZERO027`, naming the member: other types
of .NET's own (`DateTime`, `decimal`, `Dictionary`, `object`), generic types of
your own, `ref struct`s, and types the shapes' class can't see. The shapes
take their types' accessibility, so an `internal` type gets an `internal`
shape.

When the class with `[Shape]` is nested in a generic type, name the type in
full (`typeof(global::App.Hand)`): inside the class, `Hand` means the shape.

## What it costs

A shape is as much code as writing the visitor's calls out by hand, and a
visitor is compiled once for each shape it walks. Only the pairs a program
uses are built: `samples/SmallTypeShapes.cs` prints and hashes seven types with
enums, lists, nullable values and inheritance in a 40 KB Commodore 64
program. What a visitor calls costs the same as anywhere else: `Shape`'s
printer writes `ulong`s digit by digit to keep number formatting out, and the
outline above brings it in with `ToString()`.
