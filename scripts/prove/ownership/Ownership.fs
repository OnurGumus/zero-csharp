module Ownership

open System.Collections.Generic
open System.Runtime.CompilerServices

// docs:line
[<MethodImpl(MethodImplOptions.NoInlining)>]
[<return: Owned>]
let finishLine ([<Owned>] line: byte[]) =
    if line.Length > 0 then line.[line.Length - 1] <- 10uy
    line

[<MethodImpl(MethodImplOptions.NoInlining)>]
let hasNewline ([<Borrowed>] line: byte[]) =
    line.Length > 0 && line.[line.Length - 1] = 10uy

[<NoEscape; CheckOwnership; Safety "Only a bool leaves the scope">]
let checkLine (arena: Arena) (ch: byte) =
    use scope = arena.OpenObjectScope()
    let draft = [| ch; 0uy |]
    let ready = finishLine draft
    hasNewline ready
// docs:end

[<NoEscape; CheckOwnership; Safety "Deliberate use after move">]
let oldDraft (arena: Arena) (ch: byte) =
    use scope = arena.OpenObjectScope()
    let draft = [| ch; 0uy |]
    let ready = finishLine draft
    hasNewline draft

// docs:expired-line
[<NoEscape; CheckOwnership; Safety "Deliberate use after disposal">]
let expiredLine (arena: Arena) (ch: byte) =
    let ready =
        use scope = arena.OpenObjectScope()
        let draft = [| ch; 0uy |]
        finishLine draft
    hasNewline ready
// docs:end

// docs:transfer
[<MethodImpl(MethodImplOptions.NoInlining)>]
[<return: Owned>]
let take ([<BorrowedMut; OwnedElements>] pending: Queue<byte[]>) =
    pending.Dequeue()

[<MethodImpl(MethodImplOptions.NoInlining)>]
[<return: Owned>]
let transfer ([<Owned>] buffer: byte[]) =
    let pending = Queue<byte[]>()
    pending.Enqueue(buffer)
    take pending
// docs:end

// docs:alias
[<MethodImpl(MethodImplOptions.NoInlining)>]
let oldAlias ([<Owned>] buffer: byte[]) send =
    let saved = buffer
    if send then transfer buffer |> ignore
    saved.Length
// docs:end
