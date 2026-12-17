module TodoMvc.Page

#nowarn "9"
open System
open System.Buffers
open System.Runtime.InteropServices
open System.Text.Json
open Microsoft.FSharp.NativeInterop
open TodoMvc

let private model = TodoViewModel()
let private input = Array.zeroCreate<char> Rules.MaxTitle
let private render = Arena.Create(16384un)
let mutable private address = 0n
let private status ok = if ok then 1 else 0

[<UnmanagedCallersOnly(EntryPoint = "todo_load")>]
let load () = status (model.Refresh())

[<UnmanagedCallersOnly(EntryPoint = "todo_begin")>]
let beginEdit (row: int) = model.Begin row

[<UnmanagedCallersOnly(EntryPoint = "todo_cancel")>]
let cancel () = model.Cancel()

[<UnmanagedCallersOnly(EntryPoint = "todo_toggle")>]
let toggle (row: int) (value: int) = status (model.Toggle(row, value))

[<UnmanagedCallersOnly(EntryPoint = "todo_delete")>]
let delete (row: int) = status (model.Delete row)

[<UnmanagedCallersOnly(EntryPoint = "todo_clear")>]
let clear () = status (model.Clear())

// docs:change-export
[<UnmanagedCallersOnly(EntryPoint = "todo_title")>]
let title () =
    // SAFETY: the fixed-size input buffer lives for the whole module.
    use ptr = fixed input
    NativePtr.toNativeInt ptr

[<UnmanagedCallersOnly(EntryPoint = "todo_limit")>]
let limit () = input.Length

[<UnmanagedCallersOnly(EntryPoint = "todo_change")>]
let change (length: int) (row: int) =
    if length < 0 || length > input.Length then 0
    else status (model.Change(ReadOnlySpan<char>(input, 0, length), row))
// docs:end

// docs:view
[<Safety "Lit consumes the bytes before the next view resets the arena.">]
let private writeView tab =
    // SAFETY: Lit consumes the previous bytes before requesting a new
    // view. Keep this view in the render arena until the next reset.
    address <- 0n
    render.Reset()
    use _scope = render.AllocateObjectsHere()
    let output = ArrayBufferWriter<byte>(model.ViewCapacity)
    use json = new Utf8JsonWriter(output)
    model.WriteView(json, tab)
    json.Flush()
    use ptr = fixed output.WrittenSpan
    address <- NativePtr.toNativeInt ptr
    output.WrittenCount

[<UnmanagedCallersOnly(EntryPoint = "todo_view")>]
let view (tab: int) =
    if tab < 0 || tab > 2 then 0
    elif address = 0n then writeView tab
    else
        use _guard = Arena.GuardHeapAllocations()
        writeView tab

[<UnmanagedCallersOnly(EntryPoint = "todo_view_at")>]
let viewAt () = address
// docs:end

[<EntryPoint>]
let main _ = 0
