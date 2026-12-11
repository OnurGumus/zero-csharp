// Test: WebEncode.cs in F#, through what an F# HTML template library uses (the
// shape of HtmlTypeProvider's runtime): a delegate type that writes into a
// StringBuilder, a method with an optional parameter, and the attribute that
// names a type provider's design-time assembly. The SDK's tests
// (fsharp_doc_samples) build it as an F# zero project's Program.fs and compare
// what it prints with tests/expected/WebEncode.txt.

open System
open System.Net
open System.Runtime.InteropServices
open System.Text

// fsc reads this only in a program that references this assembly.
[<assembly: CompilerServices.TypeProviderAssembly "WebEncode.DesignTime">]
do ()

// fsc gives a delegate type BeginInvoke and EndInvoke, which name IAsyncResult.
type Node = delegate of StringBuilder -> unit

type Html =
    static member Text(text: string) =
        Node(fun sb -> sb.Append(WebUtility.HtmlEncode text) |> ignore)

    static member Render
        (node: Node, [<Optional; DefaultParameterValue("\n")>] ending: string) =
        let sb = StringBuilder()
        node.Invoke(sb)
        sb.Append(ending).ToString()

// Read at run time, so the compiler can't fold the calls away.
let mutable inputs =
    [| "plain text"
       "<b>Tom & Jerry's \"show\"</b>"
       "caf\u00e9 \u00a0 \u00ff \u0100"
       "smile \ud83d\ude00 end"
       "lone \ud83d high"
       "lone \ude00 low"
       "\ude00\ud83d swapped"
       ""
       String('<', 65) |] // encoded, longer than 256 characters

// Each character outside printable ASCII (but the line end Render adds) as
// \uXXXX, so what is checked is HtmlEncode's answer: writing to the console
// would turn a surrogate left in it into U+FFFD by itself.
let show (text: string) =
    let sb = StringBuilder()
    for c in text do
        if (c < ' ' && c <> '\n') || c > '~' then
            sb.Append("\\u").Append((int c).ToString("X4")) |> ignore
        else
            sb.Append(c) |> ignore
    sb.ToString()

[<EntryPoint>]
let main _ =
    for input in inputs do
        Console.Write(show (Html.Render(Html.Text input)))
    Console.WriteLine(
        if isNull (WebUtility.HtmlEncode null) then "null stays null"
        else "null changed")
    let plain = inputs.[0]
    Console.WriteLine(
        if Object.ReferenceEquals(WebUtility.HtmlEncode plain, plain) then
            "nothing to encode: the same string"
        else "nothing to encode: a copy")
    0
