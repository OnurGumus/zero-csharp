module Ownership

open System.Collections.Generic
open System.Runtime.CompilerServices

[<CheckOwnership>]
let emptyOrder () =
    // docs:empty
    let kitchen = Queue<ResizeArray<string>>()
    let order = ResizeArray<string>()
    order.Add("Soup")
    order.Add("Bread")
    kitchen.Enqueue(order)
    order.Clear()
    kitchen.Dequeue().Count
    // docs:end

// docs:count
[<MethodImpl(MethodImplOptions.NoInlining)>]
let countItems ([<Borrowed>] order: ResizeArray<string>) = order.Count
// docs:end

[<MethodImpl(MethodImplOptions.NoInlining)>]
let badCount ([<Borrowed>] order: ResizeArray<string>) =
    let count = order.Count
    order.Clear()
    count

// docs:send
[<MethodImpl(MethodImplOptions.NoInlining)>]
let send ([<BorrowedMut>] kitchen: Queue<ResizeArray<string>>)
         ([<Owned>] order: ResizeArray<string>) =
    kitchen.Enqueue(order)
// docs:end

[<CheckOwnership>]
let clearAfterSend () =
    let kitchen = Queue<ResizeArray<string>>()
    let order = ResizeArray<string>()
    order.Add("Soup")
    order.Add("Bread")
    let onScreen = order
    send kitchen order
    onScreen.Clear()
    kitchen.Dequeue().Count

// docs:two-orders
[<CheckOwnership>]
let firstOrderSize () =
    let kitchen = Queue<ResizeArray<string>>()
    let first = ResizeArray<string>()
    first.Add("Soup")
    first.Add("Bread")
    send kitchen first

    let second = ResizeArray<string>()
    second.Add("Tea")
    send kitchen second
    kitchen.Dequeue().Count
// docs:end

// docs:late
[<NoEscape; CheckOwnership; Safety "Deliberate use after disposal">]
let lateCount (lunch: Arena) =
    let order =
        use scope = lunch.OpenObjectScope()
        let items = ResizeArray<string>()
        items.Add("Soup")
        items.Add("Bread")
        items
    countItems order
// docs:end

// docs:early
[<NoEscape; CheckOwnership; Safety "Only the integer leaves the scope">]
let countBeforeClosing (lunch: Arena) =
    use scope = lunch.OpenObjectScope()
    let order = ResizeArray<string>()
    order.Add("Soup")
    order.Add("Bread")
    countItems order
// docs:end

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

[<NoEscape; CheckOwnership; Safety "Deliberate use after move">]
let oldDraft (arena: Arena) (ch: byte) =
    use scope = arena.OpenObjectScope()
    let draft = [| ch; 0uy |]
    let ready = finishLine draft
    hasNewline draft

[<NoEscape; CheckOwnership; Safety "Deliberate use after disposal">]
let expiredLine (arena: Arena) (ch: byte) =
    let ready =
        use scope = arena.OpenObjectScope()
        let draft = [| ch; 0uy |]
        finishLine draft
    hasNewline ready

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

[<MethodImpl(MethodImplOptions.NoInlining)>]
let oldAlias ([<Owned>] buffer: byte[]) send =
    let saved = buffer
    if send then transfer buffer |> ignore
    saved.Length
