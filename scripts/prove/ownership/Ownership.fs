module Ownership

open System.Collections.Generic
open System.Runtime.CompilerServices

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
