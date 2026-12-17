namespace TodoMvc

open System
open System.Diagnostics.Contracts
open System.Net.Http
open System.Text.Json
open TodoMvc.Rules

module private Editor =
    [<Pure>]
    let canChange count editing row =
        Contract.Requires(count >= 0 && count <= Capacity)
        Contract.Ensures(row <> -1 || Contract.Result<bool>())
        Contract.Ensures(row = -1 || not (Contract.Result<bool>()) ||
                         (row >= 0 && row < count && row = editing))
        Contract.Ensures(row < 0 || row >= count || row <> editing || Contract.Result<bool>())
        row = -1 || (row = editing && row >= 0 && row < count)

    [<Pure>]
    let offset row =
        Contract.Requires(row >= 0 && row < Capacity)
        Contract.Ensures(Contract.Result<int>() = row * MaxTitle)
        Contract.Ensures(Contract.Result<int>() + MaxTitle <= Capacity * MaxTitle)
        row * MaxTitle

// Only copied characters, IDs and flags survive the request's object scope.
type TodoViewModel() =
    let api = "/api/todos"
    let header, overhead = 256, 100
    let client = new HttpClient(MaxResponseContentBufferSize = int64 (Capacity * (6 * MaxTitle + overhead)))
    let requests = Arena.Create(65536un)
    let ids = Array.zeroCreate<int64> Capacity
    let completed = Array.zeroCreate<bool> Capacity
    let lengths = Array.zeroCreate<int> Capacity
    let titles = Array.zeroCreate<char> (Capacity * MaxTitle)
    let mutable count = 0
    let mutable editing = -1
    let mutable failure = 0
    let mutable loaded = false
    let mutable viewCapacity = header

    let valid row = row >= 0 && row < count

    let title row = ReadOnlySpan<char>(titles, Editor.offset row, lengths[row])

    let reject reason =
        failure <- reason
        false

    let confirm editId (rows: Item[]) =
        let mutable nextEdit = -1
        let mutable size = header
        for i = 0 to rows.Length - 1 do
            let task = rows[i]
            if task.Id = editId then nextEdit <- i
            ids[i] <- task.Id
            completed[i] <- task.Completed
            lengths[i] <- task.Title.Length
            task.Title.AsSpan().CopyTo(Span<char>(titles, Editor.offset i, MaxTitle))
            size <- size + overhead + 6 * lengths[i]
        viewCapacity <- size
        count <- rows.Length
        editing <- nextEdit
        loaded <- true
        failure <- 0
        true

    // docs:send
    [<Safety "Only IDs, flags and copied title characters outlive this request.">]
    let send (method: HttpMethod) row (body: ReadOnlySpan<char>) =
        // SAFETY: JSPI suspends this scope during Fetch. zero-dom queues
        // calls, and confirm copies the response before the scope closes.
        use _scope = requests.OpenObjectScope()
        let url = if row < 0 then api else api + "/" + ids[row].ToString()
        use request = new HttpRequestMessage(method, url)
        request.Headers.Add("X-Todo", "1")
        if not body.IsEmpty then request.Content <- new StringContent(String(body))
        match client.TrySend(request) with
        | false, _, _ -> reject -1
        | true, response, _ ->
            use reply = response
            if not reply.IsSuccessStatusCode then reject (int reply.StatusCode)
            else
                match SnapshotReader.tryRead (reply.Content.ReadAsByteArray()) with
                | ValueNone -> reject -2
                | ValueSome rows ->
                    // Only refresh and rename explicitly end an edit. Other
                    // writes may move or remove the task in the new list.
                    let editId =
                        if editing < 0
                           || obj.ReferenceEquals(method, HttpMethod.Get)
                           || obj.ReferenceEquals(method, HttpMethod.Put) then 0L
                        else ids[editing]
                    confirm editId rows
    // docs:end

    member _.ViewCapacity = viewCapacity
    member _.Begin row = if valid row then editing <- row
    member _.Cancel() = editing <- -1
    member _.Refresh() = send HttpMethod.Get -1 ReadOnlySpan<char>.Empty
    member _.Clear() = send HttpMethod.Delete -1 ReadOnlySpan<char>.Empty
    member _.Delete row =
        valid row && send HttpMethod.Delete row ReadOnlySpan<char>.Empty

    member _.Toggle(row, value) =
        match completion (row = -1) value with
        | SetAll _ | SetDone _ when row = -1 || valid row ->
            send HttpMethod.Patch row (if value = 1 then "1".AsSpan() else "0".AsSpan())
        | _ -> false

    // docs:change
    member this.Change(input: ReadOnlySpan<char>, row) =
        if not (Editor.canChange count editing row) then false
        elif row <> -1 && input.SequenceEqual(title row) then
            this.Cancel()
            false
        else
            let text = input.Trim()
            match titleAction (row <> -1) text.Length with
            | DeleteTitle -> this.Delete row
            | RejectTitle -> false
            | RenameTitle -> send HttpMethod.Put row text
            | AddTitle -> send HttpMethod.Post row text
    // docs:end

    member private _.Error =
        match failure with
        | 0 -> ""
        | -1 -> "Could not reach your list. Check the server and refresh."
        | 409 -> "List full. Delete a task first."
        | 404 -> "That task has been deleted. Refresh the list."
        | _ -> "Could not update your list. Check the server and refresh."

    member this.WriteView(json: Utf8JsonWriter, tab: int) =
        json.WriteStartObject()
        json.WriteBoolean("loaded", loaded)
        json.WriteString("error", this.Error)
        json.WriteNumber("edit", editing)
        json.WriteNumber("tab", tab)
        json.WriteStartArray("visible")
        let mutable active = 0
        let id = Span.stackalloc<char> 19
        for i = 0 to count - 1 do
            if not completed[i] then active <- active + 1
            if visible tab completed[i] then
                let mutable length = 0
                ids[i].TryFormat(id, &length) |> ignore
                json.WriteStartObject()
                json.WriteNumber("row", i)
                json.WriteString("id", Span.asReadOnly (id.Slice(0, length)))
                json.WriteString("title", title i)
                json.WriteBoolean("done", completed[i])
                json.WriteEndObject()
                if json.BytesPending >= 2048 then json.Flush()
        json.WriteEndArray()
        json.WriteStartArray("counts")
        json.WriteNumberValue(count)
        json.WriteNumberValue(active)
        json.WriteNumberValue(count - active)
        json.WriteEndArray()
        json.WriteEndObject()
