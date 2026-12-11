// The shapes zero-fsshapes wrote for Types.fs, through lib's visitors.
module Program

open TypeShapes
open Drawings

[<EntryPoint>]
let main _ =
    // docs:print-gen
    let sketch =
        { Name = "logo"
          Origin = { X = 1; Y = 2 }
          Figures = [ Circle 3; Group [ Rect(4, 5); Empty ] ] }
    Shape.Line(SketchShape sketch)
    // docs:end
#if SMALL
    // The C64 (fsshapesgen.fsproj defines SMALL there): floats, 64-bit numbers
    // and the rest of Drawing don't fit in its memory together.
    Shape.Line(NoteShape { Inner.Text = "buy"; Inner.Done = false; Inner.``type`` = 1 })
    Shape.Line(TreeShape(Inner.Branch [ Inner.Leaf; Inner.Branch [] ]))
    let same = Shape.Hash(SketchShape { sketch with Name = "lo" + "go" })
    let other = Shape.Hash(SketchShape { sketch with Figures = [] })
    let h = Shape.Hash(SketchShape sketch)
#else
    // Not ResizeArray [ "a" ]: List<T>(IEnumerable<T>) asks whether an F#
    // list is an ICollection<T>, and zerocore stops there for variance until
    // PR #523 reads ICollection<T>'s variance as arrays-only.
    let tags = ResizeArray<string>()
    tags.Add "a"
    let layer =
        { Name = "base"
          Origin = { X = 1; Y = -2 }
          Figures = [ Circle 3; Rect(4, 5); Label("hi", { X = 0; Y = 0 }); Group [ Empty ] ]
          Tint = Some Color.Blue
          Shade = Color.Crimson
          Size = ValueSome { Width = 2.5f; Height = 7s }
          Weights = [| 1; 2 |]
          Tags = tags
          Pair = (9, "nine")
          Huge = 18446744073709551615UL
          Bits = Big.Max
          Visible = true
          Initial = 'x' }
    let drawing = { Title = "logo"; Layers = [ layer; { layer with Tint = None; Shade = enum 3; Size = ValueNone; Tags = null } ] }
    Shape.Line(DrawingShape drawing)
    Shape.Line(NoteShape { Inner.Text = "buy"; Inner.Done = false; Inner.``type`` = 1 })
    Shape.Line(TreeShape(Inner.Branch [ Inner.Leaf; Inner.Branch [] ]))
    let same = Shape.Hash(DrawingShape { drawing with Title = "lo" + "go" })
    let other = Shape.Hash(DrawingShape { drawing with Layers = [ layer ] })
    let h = Shape.Hash(DrawingShape drawing)
#endif
    Out.Line(if h = same && h <> other then "hash ok" else "hash wrong")
    0
