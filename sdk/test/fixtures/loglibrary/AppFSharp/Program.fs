// Only the library logs: this program doesn't refer to the logging package.
type Color =
    | Blue = 0
    | Red = 1

type Size =
    | Small = 0
    | Large = 1

type Quiet() =
    inherit Unmarked()

Journal.Note Color.Red
Journal.Note [| Size.Small; Size.Large |]
