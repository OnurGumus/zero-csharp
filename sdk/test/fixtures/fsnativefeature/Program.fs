module Program

open System.Runtime.InteropServices

#if INLINE_SWITCH
open System.Diagnostics.CodeAnalysis

type Native =
    [<FeatureSwitchDefinition("Fixture.Answer")>]
    static member HasAnswer = false
#else
// docs:switch
open System.Diagnostics.CodeAnalysis

type Native =
    [<FeatureSwitchDefinition("Fixture.Answer")>]
    static member HasAnswer
        with [<NoCompilerInlining>] get () = false
// docs:end
#endif

[<DllImport("libc", EntryPoint = "zn_answer")>]
extern int answer()

[<EntryPoint>]
let main _ =
    Out.Line("answer: ", int64 (if Native.HasAnswer then answer() else 42))
    0
