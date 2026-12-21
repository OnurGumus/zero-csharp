---
title: Build a full-stack todo list
index: 3
---

# Build a full-stack todo list

Rename a task and restart the server. Does the new title survive?
[TodoMVC](https://github.com/OnurGumus/zero-csharp/tree/master/web/TodoMvc)
compiles **the same C# or F# rules** into a WebAssembly page and a native
server that saves your list in SQLite.

[Run the sample](#run-it) · [Follow one edit](#follow-one-edit) ·
[Debug it](#debug-it) · [Create your own project](#start-your-own-project)

<img src="../../img/todomvc.png" width="440" alt="The renamed task Buy oat milk is still active after reloading. Return library books is checked and two tasks remain.">

## Run it

From the repository root, run one version. The first build downloads the
WebAssembly tools and bundles [Lit](https://lit.dev) for the browser.

```sh
dotnet run --project web/TodoMvc
```

<div class="fs-alt" data-format="sh"></div>

```sh
dotnet run --project web/TodoMvc/FSharp
```

<details class="lesson">
<summary>What do I need to install?</summary>

- .NET SDK 11 and Node.js 24 or newer with npm.
- SQLite 3.37 or newer. Use `brew install sqlite` on macOS or `libsqlite3-dev` on Debian or Ubuntu.
- Docker Desktop on Apple Silicon for the WebAssembly build.
- A browser with WebAssembly exception handling and JavaScript Promise Integration (JSPI), such as Chrome.

</details>

Open **[127.0.0.1:5080](http://127.0.0.1:5080)** when the server prints the address.

1. Type **Buy milk** and press Enter.
2. Double-click the title, change it to **Buy oat milk** and press Enter.
3. Stop the server with Ctrl+C, run the same command again and reload.
   **Buy oat milk** is still there.

Each language has its own `todos.db`. The server listens only on your computer.
Tabs share one list and see each other's changes on reload.

## Follow one edit

Open the browser's Network panel and rename a task. Look for a single `PUT`.
Here the task has ID 7. Yours may have a different number.

```text
Browser                                      Native server
Lit → WebAssembly  ── PUT /api/todos/7 ──→  Check title → SQLite
     check title       "Buy oat milk"           │
Lit ← WebAssembly  ←── full list as JSON ───────┘
```

Expand a step to see the code. If this is your first WebAssembly page,
[Make web components](make-web-components.html) covers the browser side on its own.

<a id="the-page-hands-the-text-to-c"></a>

### 1. Read the new title

Lit copies *Buy oat milk* into a reusable WebAssembly buffer. It passes the
length and the row number to `todo_change`. The module checks the length
before reading the buffer, which holds 200 UTF-16 code units.

<details class="lesson">
<summary>See the JavaScript call and WebAssembly exports</summary>

In `app.js`, `m` is the module. The row number identifies an edit.
A value of −1 means the user typed in the new task box.

```js
change(text, row) {
  return this.run(async m => {
    const start = await m.todo_title();
    const buffer = new Uint16Array(m.memory.buffer, start, this.limit);
    for (let i = 0; i < Math.min(text.length, this.limit); i++)
      buffer[i] = text.charCodeAt(i);
    return m.todo_change(text.length, row);
  }, row === -1);
}
```

The attributes on these functions give JavaScript three names it can call.
`todo_title` returns the buffer address and `todo_limit` its capacity.

<!-- sample: web/TodoMvc/Client/Page.cs change-export -->
```csharp
// Zero mode has no moving GC. Only the input buffer is writable by
// the page. Pass -1 for a new task and the original row for an edit.
[UnmanagedCallersOnly(EntryPoint = "todo_title")]
static unsafe char* Title()
{
    fixed (char* p = s_title) return p;
}

[UnmanagedCallersOnly(EntryPoint = "todo_limit")]
static int Limit() => s_title.Length;

[UnmanagedCallersOnly(EntryPoint = "todo_change")]
static int Change(int length, int row)
{
    if ((uint)length > s_title.Length) return 0;
    return s_model.Change(s_title.AsSpan(0, length), row) ? 1 : 0;
}
```

<div class="fs-alt"></div>

<!-- sample: web/TodoMvc/FSharp/Client/Page.fs change-export -->
```fsharp no-check reason="the TodoMvc tests build and run the F# page"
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
```

</details>

<a id="the-rules-decide-what-the-edit-means"></a>

### 2. Choose the operation

Try saving a blank title. The shared rule uses the trimmed length and
whether you're editing an existing task.

| Input | New task | Existing task |
|---|---|---|
| Empty | Reject | Delete |
| 1–200 UTF-16 code units | Add | Rename |
| Longer than 200 | Reject | Reject |

Escape cancels an edit. Saving the original text unchanged also sends no request.

<details class="lesson">
<summary>Read the shared rule and its contract</summary>

Both the page and server compile `Rules.cs` or `Rules.fs`.
The contract describes what the [prover checks](#check-it).
Normal builds omit the contract calls.

<!-- sample: web/TodoMvc/Rules.cs title-rule -->
```csharp
[Pure, NoAlloc]
public static Operation Title(int trimmedLength, bool editing)
{
    Contract.Ensures(Contract.Result<Operation>() ==
        (trimmedLength == 0 && editing ? Operation.Delete :
         trimmedLength < 1 || trimmedLength > MaxTitle ? Operation.Reject :
         editing ? Operation.Rename : Operation.Add));

    if (trimmedLength == 0 && editing) return Operation.Delete;
    if (trimmedLength <= 0 || trimmedLength > MaxTitle) return Operation.Reject;
    return editing ? Operation.Rename : Operation.Add;
}
```

<div class="fs-alt"></div>

<!-- sample: web/TodoMvc/FSharp/Rules.fs title-rule -->
```fsharp no-check reason="the TodoMvc tests build and run the F# page and server"
[<Pure>]
let validTitle length =
    Contract.Ensures(
        not (Contract.Result<bool>()) || (length > 0 && length <= MaxTitle))
    Contract.Ensures(
        length <= 0 || length > MaxTitle || Contract.Result<bool>())
    length > 0 && length <= MaxTitle

let titleAction editing length =
    if editing && length = 0 then DeleteTitle
    elif not (validTitle length) then RejectTitle
    elif editing then RenameTitle
    else AddTitle
```

</details>

<details class="lesson">
<summary>See how the view model chooses POST, PUT or DELETE</summary>

<!-- sample: web/TodoMvc/Client/TodoViewModel.cs change -->
```csharp
public bool Change(ReadOnlySpan<char> input, int row)
{
    if (!CanChange(row)) return false;
    bool editing = row != -1;
    if (editing && input.SequenceEqual(Title(row)))
    {
        Cancel();
        return false;
    }
    var title = input.Trim();
    switch (Rules.Title(title.Length, editing))
    {
        case Rules.Operation.Delete:
            return Delete(row);
        case Rules.Operation.Add:
            return Send(HttpMethod.Post, row, title);
        case Rules.Operation.Rename:
            return Send(HttpMethod.Put, row, title);
        default:
            return false;
    }
}
```

<div class="fs-alt"></div>

<!-- sample: web/TodoMvc/FSharp/Client/TodoViewModel.fs change -->
```fsharp no-check reason="the TodoMvc tests build and run the F# page"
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
```

</details>

<a id="c-sends-the-request"></a>

### 3. Send the request

The view model looks up the task's stable ID and sends `PUT /api/todos/7`
with the new title. `ZeroCSharp.Http` uses the browser's `fetch`.
JSPI pauses the WebAssembly call while the page stays responsive.

<details class="lesson">
<summary>Inspect the HTTP call and error paths</summary>

<!-- sample: web/TodoMvc/Client/TodoViewModel.cs send -->
```csharp
bool Send(HttpMethod method, int row = -1,
    ReadOnlySpan<char> body = default)
{
    Contract.Assert(row == -1 || Valid(row));
    // JSPI suspends this scope during Fetch. zero-dom serializes calls.
    // SAFETY: no request, response or decoded string escapes this scope.
    Arena.ObjectScope scope;
    unsafe { scope = _requests.OpenObjectScope(); }
    using (scope)
    {
        string url = row == -1 ? Api : Api + "/" + _ids[row].ToString();
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Add("X-Todo", "1");
        if (!body.IsEmpty)
            request.Content = new StringContent(new string(body));
        if (!_client.TrySend(request, out var reply, out _)) return Reject(-1);
        using (reply)
        {
            if (!reply.IsSuccessStatusCode)
                return Reject((int)reply.StatusCode);
            // Refresh and rename finish the edit. Other writes can move
            // the edited task to a different row or remove it entirely.
            long editId = _editing >= 0 && method != HttpMethod.Get &&
                method != HttpMethod.Put ? _ids[_editing] : 0;
            if (!ReadList(reply.Content.ReadAsByteArray(), editId))
                return Reject(-2);
            return true;
        }
    }
}
```

<div class="fs-alt"></div>

<!-- sample: web/TodoMvc/FSharp/Client/TodoViewModel.fs send -->
```fsharp no-check reason="the TodoMvc tests build and run the F# page"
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
```

- A failed connection makes `TrySend` return `false`. An HTTP error such as
  404 or 409 has a response with a status code. Both leave the last confirmed list intact.
- Each write requires `X-Todo: 1`. An ordinary HTML form cannot add this header.
- The objects created while sending and parsing live in a
  [request scope](#where-the-memory-lives). The client copies the confirmed data
  before closing it.

</details>

<a id="the-server-changes-the-database"></a>

### 4. Save the change in SQLite

The server checks the title again because a request can arrive without the page.
It updates just row 7, commits the transaction and sends back the full list.

<details class="lesson">
<summary>Explore all seven API routes</summary>

| Request | What it does |
|---|---|
| `GET /api/todos` | Return the list |
| `POST /api/todos` | Add a task with the request body as its title |
| `PUT /api/todos/7` | Rename task 7 or delete it with an empty body |
| `PATCH /api/todos/7` | Mark task 7 completed (`1`) or active (`0`) |
| `PATCH /api/todos` | Set the same completion value for every task |
| `DELETE /api/todos/7` | Delete task 7 |
| `DELETE /api/todos` | Clear completed tasks |

The C# server registers the routes below. Both language versions use
[SQLite](../libraries/databases.html) and serve the page and API on the same port.

<!-- sample: web/TodoMvc/Server/Program.cs routes -->
```csharp
app.MapGet(List, (HttpContext ctx) =>
{
    ctx.Response.Headers["Cache-Control"] = "no-store";
    using var db = Open();
    using var cmd = db.CreateCommand();
    var rows = Read(cmd);
    return Snapshot(rows, rows.Count);
});
Write(app, "POST", List);
Write(app, "PUT", ItemRoute);
Write(app, "PATCH", ItemRoute);
Write(app, "PATCH", List);
Write(app, "DELETE", ItemRoute);
Write(app, "DELETE", List);
```

</details>

<details class="lesson">
<summary>See the transaction and the race for the last slot</summary>

<!-- sample: web/TodoMvc/Server/Program.cs transaction -->
```csharp
// Acquire the SQLite writer before reading the list. A concurrent
// add cannot take the last slot between the check and the insert.
using var db = Open();
using var tx = db.BeginTransaction();
using var cmd = db.CreateCommand();
cmd.Transaction = tx;
var rows = Read(cmd);
int count;
if (op == Operation.Add)
{
    count = Rules.AppendCount(rows.Count, title.Length);
    if (count == rows.Count)
        return Results.Text("List full. Delete a task first.",
            statusCode: 409);
    cmd.CommandText =
        "INSERT INTO todos(title) VALUES (@title) RETURNING id";
    cmd.Parameters.AddWithValue("@title", title);
    rows.Add(Rules.Create((long)cmd.ExecuteScalar(), title));
}
else
{
    count = Update(cmd, rows, op, id, title, done);
    if (count < 0) return Results.NotFound();
}
Contract.Assert(count >= 0 && count <= rows.Count && count <= Capacity);
tx.Commit();
return Snapshot(rows, count);
```

<div class="fs-alt"></div>

<!-- sample: web/TodoMvc/FSharp/Server/Program.fs transaction -->
```fsharp no-check reason="the TodoMvc tests build and run the F# server"
let private write target change =
    use db = openDb ()
    // Acquire the SQLite writer before checking the last free slot.
    use tx = db.BeginTransaction()
    use cmd = db.CreateCommand()
    cmd.Transaction <- tx
    let rows = read cmd
    let count =
        match change with
        | Add title ->
            let next = appendCount rows.Count
            if next = rows.Count then -2
            else
                cmd.CommandText <-
                    "INSERT INTO todos(title) VALUES (@title) RETURNING id"
                cmd.Parameters.AddWithValue("@title", box title) |> ignore
                let added = unbox<int64> (cmd.ExecuteScalar())
                rows.Add { Id = added; Title = title; Completed = false }
                next
        | _ -> update cmd rows target change
    match count with
    | -2 -> Results.Text("List full. Delete a task first.", statusCode = 409)
    | -1 -> Results.NotFound()
    | _ ->
        tx.Commit()
        snapshot rows count
```

What if two tabs both try to add the 1,000th task? Each transaction acquires
the SQLite writer **before** counting rows. The second writer sees the first
writer's commit.

```text
 browser A                 the server                    browser B

 POST "milk"  ──────▶  A's transaction begins
                       reads 999 rows: room    ◀──────  POST "eggs"
                       inserts, commits                 (waits for A)
              ◀──────  the list, 1,000 tasks
                       B's transaction begins
                       reads 1,000 rows: full  ──────▶  409 List full
```

The second tab keeps the draft so the user can make space and try again.

</details>

<a id="the-page-checks-the-reply-before-believing-it"></a>

### 5. Validate the whole reply

One malformed row can invalidate the entire response.
The client checks every ID, title and completion flag before replacing any
confirmed data. A bad reply leaves the old list visible and offers **Refresh**.

<details class="lesson">
<summary>Handle invalid JSON and inspect the two passes</summary>

C# uses `Catch.Run` and F# uses `Catch.result` to
[recover from parsing errors](../errors/recover-from-errors.html).

<!-- sample: web/TodoMvc/Client/SnapshotReader.cs try-read -->
```csharp
static readonly CatchAction<SnapshotReader> Read =
    static (ref SnapshotReader reader) => reader._valid = reader.Parse();

public static bool TryRead(byte[] bytes, Span<Rules.Item> rows, out int count)
{
    var reader = new SnapshotReader(bytes, rows);
    var error = Catch.Run(ref reader, Read);
    // String decoding is lazy and can fail after Parse succeeds.
    if (error != null &&
        error is not (JsonException or InvalidOperationException))
        throw error;
    count = reader._count;
    return error == null && reader._valid;
}
```

<div class="fs-alt"></div>

<!-- sample: web/TodoMvc/FSharp/Client/SnapshotReader.fs try-read -->
```fsharp no-check reason="the TodoMvc tests build and run the F# page"
let tryRead bytes =
    match Catch.result (fun () -> read bytes) with
    | Ok rows -> rows
    | Error (:? JsonException)
    | Error (:? InvalidOperationException) -> ValueNone
    | Error ex -> raise ex
```

In C#, the first loop checks the rows. Only the second loop writes
to the arrays the page displays.

<!-- sample: web/TodoMvc/Client/TodoViewModel.cs read-list -->
```csharp
// Validate the entire response before replacing any confirmed rows.
bool ReadList(byte[] bytes, long editId)
{
    var rows = new Rules.Item[Rules.Capacity];
    if (!SnapshotReader.TryRead(bytes, rows, out int count) ||
        !ValidCount(count)) return false;
    int capacity = ViewHeader;
    int editing = -1;
    for (int i = 0; i < count; i++)
    {
        var row = rows[i];
        if (!ValidTask(i == 0 ? 0 : rows[i - 1].Id, row.Id, row.Title.Length))
            return false;
        capacity = IncludeTitle(i, capacity, row.Title.Length);
    }
    Contract.Assert(count >= 0 && count <= rows.Length);
    for (int i = 0; i < count; i++)
    {
        if (rows[i].Id == editId) editing = i;
        _ids[i] = rows[i].Id;
        _done[i] = rows[i].Done;
        _lengths[i] = rows[i].Title.Length;
        rows[i].Title.AsSpan().CopyTo(_titles.AsSpan(TitleOffset(i)));
    }
    Confirm(count, capacity, editing);
    return true;
}
```

</details>

<a id="lit-draws-the-new-list"></a>

### 6. Draw the list

Lit now shows *Buy oat milk*. Switch between **All**, **Active** and
**Completed** with the Network panel open. The module filters the rows it
already has, so switching tabs makes no HTTP request.

<details class="lesson">
<summary>Follow the selected rows back to Lit</summary>

<!-- sample: web/TodoMvc/Client/Page.cs view -->
```csharp
[UnmanagedCallersOnly(EntryPoint = "todo_view")]
static int View(int tab)
{
    if ((uint)tab > 2) return 0;
    // Allow one-time initialization on the first render.
    using var guard = s_viewAt == 0 ? default : Arena.GuardHeapAllocations();
    Arena.ObjectScope scope;
    unsafe
    {
        // SAFETY: the previous view has been consumed. The next
        // one stays valid through todo_view_at until the next reset.
        s_viewAt = 0;
        s_render.Reset();
        scope = s_render.AllocateObjectsHere();
    }
    using (scope)
    {
        var view = new ArrayBufferWriter<byte>(s_model.ViewCapacity);
        using var json = new Utf8JsonWriter(view);
        s_model.WriteView(json, tab);
        json.Flush();
        unsafe
        {
            fixed (byte* p = view.WrittenSpan) s_viewAt = (nint)p;
        }
        return view.WrittenCount;
    }
}

[UnmanagedCallersOnly(EntryPoint = "todo_view_at")]
static nint ViewAt() => s_viewAt;
```

<div class="fs-alt"></div>

<!-- sample: web/TodoMvc/FSharp/Client/Page.fs view -->
```fsharp no-check reason="the TodoMvc tests build and run the F# page"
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
```

The module writes the view as UTF-8 JSON. Lit reads those bytes before
the next call reuses the memory.

```js
async function readView(m) {
  const size = await m.todo_view(currentTab());
  const start = await m.todo_view_at();
  return JSON.parse(utf8.decode(new Uint8Array(m.memory.buffer, start, size)));
}
```

After the first render, `Arena.GuardHeapAllocations()` stops the program
if rendering allocates on the ordinary heap. This catches growth that would
otherwise accumulate in a long-lived tab.

</details>

## Where the memory lives

| Data | Last use | Storage |
|---|---|---|
| IDs, flags and titles for up to 1,000 tasks | When the page closes | Fixed arrays reused across edits |
| Request, reply and parsed strings | Once the client has copied the confirmed rows | Request arena |
| JSON for the selected filter | Once Lit reads the view | Render arena reset on the next draw |

Start with [temporary scopes](../memory/temporary-scopes.html) for ordinary
synchronous work. This client uses [explicit arenas](../memory/run-dotnet-code-in-an-arena.html)
because the checker cannot follow browser HTTP calls and the view bytes
must stay valid after WebAssembly returns to JavaScript.

## Run the same server on .NET

Stop the native server with Ctrl+C. Choose the **same language** to reopen
its database with ASP.NET Core and `Microsoft.Data.Sqlite`.

```sh
web/TodoMvc/run.sh --reference
```

<div class="fs-alt" data-format="sh"></div>

```sh
web/TodoMvc/run.sh --fsharp --reference
```

Reload the page. Your renamed task should still be there. Both hosts compile
the same handler in `Server/Program.cs` or `Server/Program.fs`.

## Debug it

In VS Code, open `web/TodoMvc` for C# or `web/TodoMvc/FSharp` for F#.
Pick a profile, press F5 and rename a task.

| Profile | Where to break |
|---|---|
| TodoMVC Server (native) | `Apply` in C# or `handle` in F# |
| TodoMVC Server (.NET 11) | Same handler on ASP.NET Core |
| TodoMVC Client (WASM + native server) | `Change` in the browser's `TodoViewModel` |

[Debugger setup and variables to inspect](https://github.com/OnurGumus/zero-csharp/blob/master/web/TodoMvc/README.md#debug-in-vs-code)

## Check it

**Does a rename preserve the ID and completion flag?** The C# proof
`TodoRename` checks that property. Both languages have
[contracts](../errors/prove-with-contracts.html) for the client and server.
Run from the repository root.

```sh
web/TodoMvc/prove.sh
```

<div class="fs-alt" data-format="sh"></div>

```sh
web/TodoMvc/prove.sh --fsharp
```

**Does the list survive a restart?** Run both languages against both hosts
with temporary databases. The tests also exercise malformed replies and two
simultaneous writes to the last slot.

```sh
./test.sh --wasm TodoMvc
```

Set `CHROMIUM` to an existing executable or let Playwright install its own.

## Start your own project

Choose a language to create a standalone app with the page, both servers,
VS Code profiles, tests and proofs.

```sh
dotnet new install ZeroCSharp.Templates::0.27.0
dotnet new zerotodo -o Shopping
dotnet run --project Shopping
```

<div class="fs-alt" data-format="sh"></div>

```sh
dotnet new install ZeroCSharp.Templates::0.27.0
dotnet new zerotodo -lang 'F#' -o Errands
dotnet run --project Errands
```

In the project folder, `bash run.sh --test` runs the browser and API tests.
Use `bash prove.sh` for the contracts.

### Use a local build

<details class="lesson">
<summary>Build and install templates from a checkout</summary>

[Set up the repository](https://github.com/OnurGumus/zero-csharp/blob/master/CONTRIBUTING.md)
and run these commands from its root. Use a new version for each build
so NuGet doesn't reuse an older package.

```sh
ZERO_SDK_VERSION=0.27.0-test.local1 sdk/pack.sh
```

Make a folder whose projects can restore packages from your local feed.

```sh
feed="$PWD/sdk/feed"
dotnet new install "$feed"/ZeroCSharp.Templates.*.nupkg
mkdir ../todo-projects
cd ../todo-projects
dotnet new nugetconfig
dotnet nuget add source "$feed" --name zero-local --configfile nuget.config
```

Run the `dotnet new zerotodo` commands above from that folder.

</details>
