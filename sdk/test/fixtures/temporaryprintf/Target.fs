// An output of the program's own, with the name of the library's. It keeps
// the text, which printf makes in a buffer it uses again.
namespace Microsoft.FSharp.Core

module Kept =
    let mutable text = ""

[<Struct; NoEquality; NoComparison>]
type PrintfToOut =
    interface IPrintfTarget with
        member _.CopiesOut = false
        member _.Write(text, _) =
            Kept.text <- text
            null

namespace global

open System
open Microsoft.FSharp.Core

module Program =
    let badTarget (n: int) =
        use scope = Temporary.Open()
        let format = PrintfFormat<int -> unit, unit, unit, unit, int>("%d")
        let next: string -> unit = Unchecked.defaultof<_>
        let arena = Unchecked.defaultof<Arena>
        let sink = PrintfSink<unit, PrintfToOut>(format.Value, format.Captures, next, arena)
        PrintfRun.Run1(sink, n)

    // An output that no check has seen, because the field was never set.
    type Holder() =
        [<DefaultValue>]
        val mutable Sink: PrintfSink<unit, PrintfToOut>

    let badUnset () =
        use scope = Temporary.Open()
        let holder = Holder()
        PrintfRun.Run0 holder.Sink

    [<EntryPoint>]
    let main _ =
        badTarget 1
        0
