module TodoMvc.SnapshotReader

open System
open System.Text.Json
open TodoMvc.Rules

let private readItem (task: JsonElement) previous =
    let mutable id = JsonElement()
    let mutable title = JsonElement()
    let mutable flag = JsonElement()
    let mutable number = 0L
    if task.ValueKind = JsonValueKind.Object && task.GetPropertyCount() = 3
       && task.TryGetProperty("id", &id) && id.ValueKind = JsonValueKind.String
       && Int64.TryParse(id.GetString(), &number) && number > previous
       && task.TryGetProperty("title", &title) && title.ValueKind = JsonValueKind.String
       && task.TryGetProperty("done", &flag)
       && (flag.ValueKind = JsonValueKind.True || flag.ValueKind = JsonValueKind.False) then
        let text = title.GetString()
        if validTitle text.Length && text.AsSpan().Trim().Length = text.Length
           && not (text.Contains('\000')) then
            ValueSome { Id = number; Title = text; Completed = flag.GetBoolean() }
        else ValueNone
    else ValueNone

// Parsing and lazy string decoding both run inside the request arena.
// Publish only a complete snapshot with increasing positive IDs.
let private read (bytes: byte[]) =
    use doc = JsonDocument.Parse(bytes)
    let items = doc.RootElement
    if items.ValueKind <> JsonValueKind.Array || items.GetArrayLength() > Capacity then
        ValueNone
    else
        let rows = Array.zeroCreate<Item> (items.GetArrayLength())
        let mutable count = 0
        let mutable previous = 0L
        let mutable valid = true
        let mutable it = items.EnumerateArray()
        while valid && it.MoveNext() do
            match readItem it.Current previous with
            | ValueSome row ->
                rows[count] <- row
                previous <- row.Id
                count <- count + 1
            | ValueNone -> valid <- false
        if valid then ValueSome rows else ValueNone

// docs:try-read
let tryRead bytes =
    match Catch.result (fun () -> read bytes) with
    | Ok rows -> rows
    | Error (:? JsonException)
    | Error (:? InvalidOperationException) -> ValueNone
    | Error ex -> raise ex
// docs:end
