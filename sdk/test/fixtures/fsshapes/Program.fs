// Shapes (lib/Shapes.cs) from F#: shapes written by hand for a record, a
// union and an F# list, printed and hashed by lib's visitors. SPIKE: no
// generator sees F# types, so these are what a tool would have to write.
open System
open TypeShapes

// docs:types-fs
type Point = { X: int; Y: int }

type Figure =
    | Circle of radius: int
    | Rect of width: int * height: int
    | Empty

type Drawing = { Name: string; Origin: Point; Figures: Figure list }
// docs:end

// docs:shapes-fs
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
// docs:end

// docs:outline-fs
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
// docs:end

[<EntryPoint>]
let main _ =
    // docs:print-fs
    let d =
        { Name = "logo"
          Origin = { X = 1; Y = 2 }
          Figures = [ Circle 3; Rect(4, 5); Empty ] }
    Shape.Line(DrawingShape d)
    // docs:end
    Shape.Line(FigureShape(Rect(6, 7)))
    let same = Shape.Hash(DrawingShape { d with Name = "lo" + "go" })
    let other = Shape.Hash(DrawingShape { d with Figures = [ Circle 3 ] })
    let h = Shape.Hash(DrawingShape d)
    Out.Line(if h = same && h <> other then "hash ok" else "hash wrong")
    // docs:walk-fs
    outline (DrawingShape d)
    // docs:end
    0
