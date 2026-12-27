---
title: Print or hash an object
index: 2
---

# Print or hash an object without reflection

While you look for a mistake, you often want to see everything in an object, also the lists and
objects inside it. In .NET, a library can find the fields of any type while the program runs. That is
called reflection, and a zero program doesn't have it by default, because the names of the fields are not
in the finished program.

Here you let the build write that code. You name the types, and a generator adds code that goes through
their fields, one after another. This code is called the **shape** of the type. With the shape, you
can print a value in one line:

```text
Hand { Player = "Ann", Score = 2.5, Cards = [Card { Suit = Hearts, Rank = 12 }, Card { Suit = Spades, Rank = 1 }] }
```

You can also compute one hash from everything in the value, or do something of your own with each field.

This page is for types that you know when you write the program. If the user chooses a field by its name
while the program runs, see [Use reflection](use-reflection.html).

Shapes are new, and marked as experimental: names and details may still change.

<a id="ask-for-a-shape"></a>

## Print a value

This section and the next are in C#. In F# the attribute goes in another place, so F# has
[its own section](#in-f) below.

The example has a hand of cards with a player's name, a score and a list of cards:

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

To ask for a shape, make an empty `static partial` class with the attribute `[Shape]` on it. The attribute
is in the namespace `TypeShapes`, so the file needs `using TypeShapes;`:

<!-- sample: sdk/test/fixtures/csshapes/Program.cs ask -->
```csharp
[Shape(typeof(Hand))]
public static partial class GameShapes;
```

You name only the type you start from, `Hand`. The generator finds the types in it by itself, and fills
the class with one shape for each: `GameShapes.Hand`, `GameShapes.Card`, `GameShapes.Suit`, and
`GameShapes.ListOfCard` for the list. You don't have to add anything to the project file.

A shape is a small struct that holds one value. Make one for the value you want to print, and give it to
`Shape.Line`:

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

This prints the line from the top of the page. `Shape.Write` does the same without ending the line.

The text looks like what a C# record prints, but it is not the same format. Strings have quotes, lists
have square brackets, and an enum is written as its name, or as its number if no name fits. It is meant for
people to read. Don't compare it with the output of a .NET method, because none writes exactly this.

## Compare values by their hash

`Shape.Hash` computes one number, an `int`, from everything in a value. Two objects with the same contents
get the same hash, even though they are different objects in memory. Here `again` is a second hand
with the same player, score and cards:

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

If the hashes are different, the values are different for certain. If they are the same, the values are
almost certainly the same, but not always, as with every hash. `0.0` and `-0.0` have the same hash
because they compare as equal. All `NaN` values have the same hash too.

## In F#

In F#, put `[<Shape>]` on the type you start from. The types must be in a file of their own, for example
`Types.fs`, after `open TypeShapes`:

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

The build writes a shape for `Sketch` and for every type in it. The names end in `Shape`: `SketchShape`,
`PointShape`, `FigureShape`, and `ListOfFigureShape` for the list. In a later file, such as `Program.fs`,
make the shape of a value and print it:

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

A union case is printed with its own name, as `Circle` here. If a case has a field without a name, it gets
the name F# gives it: `Item`, or `Item1`, `Item2` and so on.

`Shape.Write` and `Shape.Hash` work as in C#: `Shape.Hash(SketchShape sketch)`.

### Why the types need their own file

An F# file can use only what is in the files before it. The build puts the generated file right after the
last file that has one of the types, so only the files after that can use the shapes:

```text
Types.fs          Point, Figure, Sketch
Shapes.g.fs       SketchShape, PointShape, ...      written by the build
Program.fs        Shape.Line(SketchShape sketch)
```

If you use a shape in the same file as its type, the build stops with `ZERO027` and tells you which file to
move the code out of.

<a id="what-has-a-shape"></a>

## Which types work

If a type has a member that can't have a shape, the build stops with `ZERO027` and names the member. For
example, with a `DateTime` in `Hand`:

```text
Program.cs(23,29): error ZERO027: 'Hand.When': System.DateTime has no shape yet
```

In C# these can have a shape:

- your own classes, structs and records, and nullable values;
- all number types except `decimal`, and `bool`, `char` and `string`;
- enums;
- arrays with one dimension, and `List<T>`.

These can't: other types of .NET, such as `DateTime`, `decimal`, `Dictionary` and `object`; generic types
of your own; `ref struct`s; and types that the class with `[Shape]` can't see.

The shape of a class covers its public fields, and its public properties that can be read. It doesn't
include static members or indexers. The members of a base class come first, and then each member in the order
in which you wrote it. If a member hides one of the base class with `new`, only the new one is included.
An `internal` type gets an `internal` shape.

In F# these can have a shape: records, unions, enums, options and value options, tuples, F# lists, arrays
and `ResizeArray`. Generic types, classes and functions can't. For such a type you can
[write the shape by hand](#write-a-shape-by-hand).

If the class with `[Shape]` is inside a generic class, write the full name of the type, as in
`typeof(global::App.Hand)`. Inside that class the short name `Hand` means the shape.

## What it costs

A shape is ordinary code, as if you had written the calls for each field yourself. Nothing is looked up by
name, and nothing runs when the program starts. Only the shapes that the program uses are included.

As an example, a Commodore 64 program that prints and hashes seven types, with enums, lists, nullable
values and a base class, has 40 KB.

## Do something else with each field

Printing and hashing are two uses of a shape. You can write your own, for example to count the cards of each
suit, or to write the value in another format. The [next part](#write-code-that-visits-every-field-of-an-object) shows how.

## Write code that visits every field of an object

The code that the build writes to go through all the fields of a type is called a **shape**. `Shape.Line` uses it to print a
value.

You can use the same shape for other things: write the value in a format of your own, count something in it,
or check it. For that you write a **visitor**: a struct with a method for each kind of thing that the shape
can meet. The shape goes through the value and calls these methods. This part writes two visitors, a small
one that counts and a larger one that prints an outline.

Shapes are experimental, so names and details may still change.

### Count the spades in a hand

The types are a hand of cards. `GameShapes` asks for their shapes:

```csharp no-sample
using System;
using System.Collections.Generic;
using TypeShapes;

public enum Suit { Hearts, Spades }

public record Card(Suit Suit, int Rank);

public class Hand
{
    public string Player { get; set; }
    public List<Card> Cards { get; set; }
}

[Shape(typeof(Hand))]
public static partial class GameShapes;
```

<div class="lang-text" data-lang="fsharp">

(The first example is in C# only. In F# the types and the visitor look like the ones in the next example.)

</div>

The visitor implements the interface `IShapeVisitor`. Most of its methods are empty here, because the only
thing that matters is an enum value called `Spades`:

```csharp no-sample
public struct SpadeCounter : IShapeVisitor
{
    public int Spades;

    public void Enum(string name, long value)
    {
        if (name == "Spades")
            Spades++;
    }

    // Go into each member of an object, and each item of a list.
    public void Member<S>(string name, S shape) where S : IShape
        => shape.Accept(ref this);
    public void Item<S>(S shape) where S : IShape
        => shape.Accept(ref this);

    public void Null() { }
    public void Boolean(bool value) { }
    public void Integer(long value) { }
    public void Unsigned(ulong value) { }
    public void Double(double value) { }
    public void Char(char value) { }
    public void String(string value) { }
    public void BeginObject(string typeName) { }
    public void EndObject() { }
    public void BeginSequence(int count) { }
    public void EndSequence() { }
}
```

To use it, make the visitor, make the shape of a value, and call `Accept`:

```csharp no-sample
var hand = new Hand
{
    Player = "Ann",
    Cards = new List<Card>
    {
        new(Suit.Hearts, 12), new(Suit.Spades, 1), new(Suit.Hearts, 3),
    },
};
var counter = new SpadeCounter();
new GameShapes.Hand(hand).Accept(ref counter);
Console.WriteLine(counter.Spades);
```

```text
1
```

The counter is passed with `ref`, so the shape works on your variable and not on a copy. After `Accept` has
returned, the result is in it.

The shape and the counter are structs, so counting creates no objects. That is good to know in a zero program, which has
no garbage collector: you can count a million hands, and the memory doesn't grow. (We counted 100, and the heap grew 0
bytes.)

### The order of the calls

A simple value is one call. An object or a list is a call at the beginning, one for each part, and one at the
end:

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

`Member` and `Item` don't give you the value. They give you its shape, and you decide whether to go into it.
If you call `shape.Accept(ref this)`, as the counter does, you get the calls for that value. If you don't,
that value is skipped.

`ulong` comes in `Unsigned`, and all other integers come as `long` in `Integer`. A `float` comes as a
`double`. An enum value without a name comes as a number. If a string, an object, an array or a list is null, you get `Null`.

<a id="write-your-own-visitor"></a>

### Print an outline

This visitor writes one line for each value, and moves each level further to the right. It remembers two
things between the calls: how deep it is, and the name of the member whose value comes next.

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

        member this.Integer(value: int64) =
            this.Start()
            Console.WriteLine value

        member this.Unsigned(value: uint64) =
            this.Start()
            Console.WriteLine value

        member this.Double(value: double) =
            this.Start()
            Console.WriteLine value

        member this.Char(value: char) =
            this.Start()
            Console.WriteLine value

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
            Out.Write(int64 count)
            Out.Line " items"
            this.Depth <- this.Depth + 1

        member this.Item<'S when 'S :> IShape>(shape: 'S) = shape.Accept(&this)

        member this.EndSequence() = this.Depth <- this.Depth - 1

// Generic over the shape, so the call isn't through the interface: zero mode
// has no generic virtual methods.
let outline<'S when 'S :> IShape> (shape: 'S) =
    let mutable visitor = Outline()
    shape.Accept(&visitor)
```

You use it like the counter. In F#, the small function `outline` at the end makes the visitor, and the code needs
`open System` and `open TypeShapes`:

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

For a hand with two cards and a score, the C# version prints:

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

`Member` only stores the name, and then goes into the value. The value then writes its line and puts the
name in front of it. `BeginObject` and `BeginSequence` make the depth one larger, and the `End` methods make
it one smaller again.

The outline creates no objects either, so you can print one for each request of a server. The numbers go straight to the
output, with `Out.Line($"{value}")` in C# and `Console.WriteLine value` in F#. With `value.ToString()`, each number would
become a string first, and nothing would free it. For this small hand, that would leave 138 bytes each time.

### Keep shapes and visitors structs

Two changes that look harmless make the build fail:

- **Don't make the visitor a class.**
- **Don't store a shape in a variable of type `IShape`.** Keep its own type, or pass it to a method that is
  generic in the shape's type, as the F# function `outline` does with `'S`.

The error doesn't say much about the cause:

```text
error : One or more errors occurred. (Code generation failed for method
'[zero-native.osx-arm64]GameShapes+Hand.Accept<__Canon>(__Canon&)')
```

The reason is how generic methods are compiled. For structs, the compiler makes a separate copy of the code
for each combination of shape and visitor, and each call goes straight to the right method. For a class, or
through an interface, one copy must serve all types and has to look for the right generic method while the
program runs. Zero mode doesn't have this kind of call.

### Write a shape by hand

The generators don't know every type. In F#, for example, they don't accept classes and generic types. You can
write such a shape yourself: a struct that implements `IShape`. Its one method, `Accept`, makes the calls to
the visitor in the order shown above.

This example does it for three simple F# types, so that you can see the pattern:

<!-- sample: sdk/test/fixtures/fsshapes/Program.fs types-fs -->
```fsharp
type Point = { X: int; Y: int }

type Figure =
    | Circle of radius: int
    | Rect of width: int * height: int
    | Empty

type Drawing = { Name: string; Origin: Point; Figures: Figure list }
```

There is one shape for each type, and one for the list. For the members, use the shapes of simple values that
come with the library, such as `Shapes.Int32Shape` and `Shapes.StringShape`:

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

A union case is treated as an object with the name of the case. These shapes work everywhere a generated one
does, for example in `Shape.Line`:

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

### Keep a visitor small

A visitor is compiled once for each shape that it goes through, so its code is in the program several times.
What it calls is added too. The outline prints numbers, which brings in the number formatting
code. On a machine with little memory, that may be the largest part.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The API is in `lib/Shapes.cs`. The generators are in `sdk/ZeroCSharp.Shapes` for C# and in
`sdk/ZeroCSharp.FSharpShapes` for F#. The Commodore 64 program is `samples/SmallTypeShapes.cs`. To keep it
small, `Shape`'s printer writes unsigned 64-bit numbers digit by digit instead of using number formatting.
