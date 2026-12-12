module Program

open System.Diagnostics.CodeAnalysis
open System.Runtime.InteropServices

type Native =
    [<FeatureSwitchDefinition("Fixture.Answer")>]
#if INLINE_SWITCH
    static member HasAnswer = false
#else
    static member HasAnswer
        with [<NoCompilerInlining>] get () = false
#endif

[<DllImport("libc", EntryPoint = "zn_answer")>]
extern int answer()

[<EntryPoint>]
let main _ =
    Out.Line("answer: ", int64 (if Native.HasAnswer then answer() else 42))
    0
