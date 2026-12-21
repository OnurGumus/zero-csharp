---
title: Print or hash an object
index: 13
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
[write the shape by hand](write-a-shape-visitor.html#write-a-shape-by-hand).

If the class with `[Shape]` is inside a generic class, write the full name of the type, as in
`typeof(global::App.Hand)`. Inside that class the short name `Hand` means the shape.

## What it costs

A shape is ordinary code, as if you had written the calls for each field yourself. Nothing is looked up by
name, and nothing runs when the program starts. Only the shapes that the program uses are included.

As an example, a Commodore 64 program that prints and hashes seven types, with enums, lists, nullable
values and a base class, has 40 KB.

## Do something else with each field

Printing and hashing are two uses of a shape. You can write your own, for example to count the cards of each
suit, or to write the value in another format. [Write your own visitor](write-a-shape-visitor.html) shows how.

## In the zero-csharp repository

The API is in `lib/Shapes.cs`. The generators are in `sdk/ZeroCSharp.Shapes` for C# and in
`sdk/ZeroCSharp.FSharpShapes` for F#. The Commodore 64 program is `samples/SmallTypeShapes.cs`. To keep it
small, `Shape`'s printer writes unsigned 64-bit numbers digit by digit instead of using number formatting.
