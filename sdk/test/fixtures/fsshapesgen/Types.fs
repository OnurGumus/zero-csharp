// Types whose shapes zero-fsshapes (sdk/ZeroCSharp.FSharpShapes) writes:
// [<Shape>] on the ones a program starts from, and every type they reach.
// They are in a file of their own, before the one that uses their shapes.
module Drawings

open TypeShapes

// docs:types-gen
type Point = { X: int; Y: int }

type Figure =
    | Circle of radius: int
    | Rect of width: int * height: int
    | Label of string * Point
    | Group of Figure list // reaches itself
    | Empty

[<Shape>]
type Sketch = { Name: string; Origin: Point; Figures: Figure list }
// docs:end

type Color =
    | Red = 0
    | Crimson = 0 // a second name for 0: the first declared is the one shown
    | Blue = 10

type Big =
    | Max = 18446744073709551615UL

[<Struct>]
type Size = { Width: float32; Height: int16 }

type Layer =
    { Name: string
      Origin: Point
      Figures: Figure list
      Tint: Color option
      Shade: Color
      Size: Size voption
      Weights: int[]
      Tags: ResizeArray<string>
      Pair: int * string
      Huge: uint64
      Bits: Big
      Visible: bool
      Initial: char }

[<Shape>]
type Drawing = { Title: string; Layers: Layer list }

module Inner =
    [<Shape>]
    type internal Note = { Text: string; Done: bool; ``type``: int }

    // An internal type in a list: the list's shape is internal too.
    [<Shape>]
    type internal Tree =
        | Leaf
        | Branch of Tree list
