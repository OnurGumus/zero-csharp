// <zero-counter> for web/counter.html. The SDK builds this as ZeroCounter.wasm
// with ZeroTarget=wasm and ZeroWasmModule=page. See tests/web-counter.mjs.
module ZeroCounter

open System
open System.Runtime.InteropServices
open Web

// docs:counter
// Slots live as long as the page. Updating a struct in the array needs no heap.
[<Struct>]
type Counter = { Host: int; Label: int; Value: int; Live: bool }

let counters = Array.zeroCreate<Counter> 64
// docs:end

let style =
    ":host{display:inline-flex;gap:.5em;align-items:center;font:16px system-ui}" +
    "button{width:2em;height:2em;font-size:1em;cursor:pointer}" +
    "span{min-width:3ch;text-align:center;font-variant-numeric:tabular-nums}"

let start host =
    let buffer = Span.stackalloc<char> 12
    let length = Dom.GetAttribute(host, "start", buffer)
    // GetAttribute returns the full length. Never parse a truncated prefix.
    let mutable value = 0
    if length > 0 && length <= buffer.Length then
        Int32.TryParse(Span.asReadOnly (buffer.Slice(0, length)), &value) |> ignore
    value

// docs:show-button
let show counter =
    let text = Span.stackalloc<char> 12
    let mutable length = 0
    if counter.Value.TryFormat(text, &length) then
        Dom.SetText(counter.Label, Span.asReadOnly (text.Slice(0, length)))

let button root (symbol: string) (label: string) callback =
    let node = Dom.Create(root, "button")
    Dom.SetText(node, symbol.AsSpan())
    Dom.SetAttribute(node, "aria-label", label.AsSpan())
    Dom.Listen(node, "click", callback)
// docs:end

// docs:connected
[<UnmanagedCallersOnly(EntryPoint = "zero_connected")>]
let connected (_kind: int) (host: int) (root: int) =
    let mutable slot = 0
    while slot < counters.Length && counters[slot].Live do
        slot <- slot + 1
    if slot = counters.Length then -1
    else
        Dom.SetText(Dom.Create(root, "style"), style.AsSpan())
        button root "−" "decrement" (slot * 2)
        let label = Dom.Create(root, "span")
        button root "+" "increment" (slot * 2 + 1)
        counters[slot] <-
            { Host = host; Label = label; Value = start host; Live = true }
        show counters[slot]
        slot
// docs:end

// docs:disconnected
[<UnmanagedCallersOnly(EntryPoint = "zero_disconnected")>]
let disconnected (slot: int) =
    if uint slot < uint counters.Length then
        counters[slot] <- { counters[slot] with Live = false }
// docs:end

// docs:event
[<UnmanagedCallersOnly(EntryPoint = "zero_event")>]
let onClick (callback: int) =
    let slot = callback >>> 1
    let delta = if callback &&& 1 = 0 then -1 else 1
    let counter = counters[slot]
    let next = { counter with Value = counter.Value + delta }
    counters[slot] <- next
    show next
    Dom.Dispatch(next.Host, "change", next.Value)
// docs:end

// docs:main
[<EntryPoint>]
let main _ =
    Dom.Define("zero-counter", 1)
    Console.WriteLine("zero-counter defined")
    0
// docs:end
