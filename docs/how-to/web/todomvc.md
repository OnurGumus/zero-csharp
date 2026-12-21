---
title: Build a full-stack todo list
index: 3
---

# Build a full-stack todo list

A web app usually writes its rules twice. The page checks in JavaScript that a title isn't
empty or too long, the server checks the same thing again in its own language, and over time
the two stop agreeing.

This sample writes them once. One file of rules, in C# or F#, is compiled into the page as
WebAssembly and into the server as a native program. The same file is what a prover checks.
The page is drawn by [Lit](https://lit.dev), a small JavaScript library, and the list is kept
in a SQLite database.

```text
 the browser                                   your computer

┌───────────────────────────────┐            ┌──────────────────────────────┐
│ app.js (Lit)                  │            │ Server (a native program)    │
│   draws the list, takes keys  │            │                              │
│      │ todo_change     ▲ JSON │   HTTP     │   Program.cs   the routes    │
│      ▼                 │      │ ─────────▶ │   Rules.cs     the same file │
│ TodoMvc.wasm (your C#)        │ ◀───────── │        │                     │
│   TodoViewModel.cs  the list  │   JSON     │        ▼                     │
│   Rules.cs          the rules │            │   todos.db     SQLite        │
└───────────────────────────────┘            └──────────────────────────────┘
```

The sample is the folder
[`web/TodoMvc`](https://github.com/OnurGumus/zero-csharp/tree/master/web/TodoMvc) of the
repository. These are the files this page walks through:

```text
web/TodoMvc/
  Rules.cs                 what an edit means: add, rename, delete or reject
  Client/
    app.js                 the Lit component: input, focus, drawing
    Page.cs                the functions the page can call in the module
    TodoViewModel.cs       the list the page shows, and the HTTP requests
    SnapshotReader.cs      reads the server's reply and refuses a bad one
  Server/
    Program.cs             the routes and the SQLite transaction
  FSharp/                  the same program in F#, file for file
```

If you haven't put C# in a web page before, read
[Make web components](make-web-components.html) first. It builds a smaller page with no
server and explains how a page and a module call each other.

## Run it

You need:

- the .NET SDK 11
- Node.js 24 or newer, with npm
- SQLite 3.37 or newer (`brew install sqlite` on a Mac, `libsqlite3-dev` on Linux)
- Docker Desktop, on a Mac with Apple Silicon: the WebAssembly build runs in it
- a browser with two newer WebAssembly features, exception handling and JSPI, such as a
  current Chrome. [Step 3](#c-sends-the-request) says what JSPI is for.

From the root of the repository, run the C# version or the F# one:

```sh
dotnet run --project web/TodoMvc
dotnet run --project web/TodoMvc/FSharp
```

The first build takes a while: it downloads the compiler tools and bundles Lit. When the
program prints `http://127.0.0.1:5080`, open that address.

Things to try:

- Type a task and press Enter.
- Double-click its title, change it and press Enter. That renames it.
- Double-click again, change it and press Escape. The old title stays.
- Double-click, delete all the text and press Enter. An empty edit deletes the task.
- Stop the server with Ctrl+C and start it again. The list is still there: it is in
  `todos.db`, in the project's folder.

There is one list, with no accounts, and the server only listens on your own computer. Another
browser tab sees your changes when it reloads.

## Follow one edit

The rest of this page follows one edit, renaming a task, from the key press to the database
and back. It passes through every file in the list above.

```text
 1. app.js              copies the new title into the module and calls it
 2. Rules.cs            decides: this is a rename
 3. TodoViewModel.cs    sends PUT /api/todos/7
 4. Server/Program.cs   checks again with the same rules, changes the row
 5. SnapshotReader.cs   reads the reply; a bad one changes nothing
 6. Page.cs, app.js     the new list goes to Lit, which draws it
```

### 1. The page hands the text to C#

A WebAssembly function can take numbers and nothing else, so the page can't pass a string. It
writes the characters into memory the module owns and passes their count.

The module has one buffer for that, 200 characters long, and three functions the page can
call: where the buffer is, how long it is, and "the title is in there now".
`[UnmanagedCallersOnly(EntryPoint = "...")]` is what makes a C# method callable from the page
under that name.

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

`Change` doesn't trust the count it is given. A length longer than the buffer returns 0 at
once, before anything reads past the end.

On the JavaScript side, the Lit component does the copying. `m` is the module, and `row` is
the task's position in the list, or -1 for a new task:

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

### 2. The rules decide what the edit means

The same text can mean four things. Typed into the box at the top, it adds a task. Typed over
an existing title, it renames the task, unless it is empty, which deletes it. Too long, or
empty in the box at the top, it is refused.

That decision is one method in `Rules.cs` (`Rules.fs` in the F# version), and it is the part
that the page and the server share:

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

<div class="lang-text" data-lang="csharp">

The three `if` lines are the code. The `Contract.Ensures` call above them says what the
answer must be for every possible input, and the prover checks the code against it
([Check it](#check-it), below). In a normal build that call is left out, so it costs nothing.
`[NoAlloc]` makes the build warn if the method, or anything it calls,
[allocates memory](../memory/check-a-method-never-allocates.html).

In the page, the list's own class calls the rule and turns the answer into an HTTP request:

</div>

<div class="lang-text" data-lang="fsharp">

`titleAction` is the decision. It needs only the length of the trimmed text, so the server,
which has a string, and the page, which has a span, both call it. `validTitle` is the
length check inside it. Its two `Contract.Ensures` calls say what the answer must be for
every possible length, and the prover checks the code against them
([Check it](#check-it), below). In a normal build those calls are left out, so they cost
nothing.

In the page, the list's own class calls the rule and turns the answer into an HTTP request:

</div>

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

An edit that leaves the title as it was sends nothing. A refused edit sends nothing either,
so the server is only asked when there is something to do.

### 3. C# sends the request

The request is ordinary `HttpClient` code. In a browser the `ZeroCSharp.Http` package hands
it to the browser's own `fetch`.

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

Three things in it are not what a .NET program would do.

**It doesn't `await`.** `TrySend` returns when the reply has arrived, as if the call blocked.
A browser can't block: it would freeze the page. So the browser pauses this one call into the
module, keeps the page running, and continues the call when `fetch` has finished. That
feature is JSPI (JavaScript Promise Integration), and it is why the page needs a recent
browser. The C# stays a plain method with no `async` in it.

**It doesn't throw.** In a program built without the .NET runtime a `catch` block never
runs: a `throw` ends the program
([Recover from errors](../errors/recover-from-errors.html) explains what there is instead).
So `TrySend` returns `false` when the server can't be reached, and a reply such as 404 or 409 is
read from `reply.StatusCode`. Either way `Reject` records the reason and the list stays as it
was.

**It frees what it made.** The request and reply live only until this
method finishes. The browser send and reply handling are outside the
operations the temporary checker can verify. The program uses its
`_requests` arena and closes the object scope after processing the reply.
The next request can reuse that memory.
[Run ordinary .NET code in an arena](../memory/run-dotnet-code-in-an-arena.html) explains
object scopes. The `unsafe` block and the `SAFETY` comment mark the promise the compiler
can't check: nothing made inside is used after the brace.

The header `X-Todo: 1` is a guard. A form on some other web site can make a browser send a
POST to this server, but it can't add a header, so the server refuses any write without it.

### 4. The server changes the database

The server is a native program, built by the same SDK for your own computer. Its API has the
names of ASP.NET Core's and comes from the `ZeroCSharp.HttpServer` package
([Serve HTTP](../network/serve-http.html)). `ZeroCSharp.Data.Sqlite` gives it the names of
`Microsoft.Data.Sqlite` ([SQLite and PostgreSQL](../libraries/databases.html)).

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

| Request | What it does |
|---|---|
| `GET /api/todos` | returns the list |
| `POST /api/todos` | adds a task; the body is its title |
| `PUT /api/todos/7` | renames task 7; an empty body deletes it |
| `PATCH /api/todos/7` | marks task 7 done (`1`) or not done (`0`) |
| `PATCH /api/todos` | the same for every task |
| `DELETE /api/todos/7` | deletes task 7 |
| `DELETE /api/todos` | deletes the tasks that are done |

Every write answers with the whole list as JSON, the same reply as `GET`. The page never has
to work out what a change did to the list: it shows what the server said.

The server doesn't trust the page. It runs `Rules.Title` on the body again, from the same
`Rules.cs`, since a request can come from anywhere. Then it does the work inside one
transaction:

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

The order of the lines matters. The list holds at most 1,000 tasks. Suppose it has 999, and
two browsers add one at the same moment. If each request counted the rows first and inserted
afterwards, both would count 999 and both would insert. Here the transaction begins before
the count, and SQLite lets one writer in at a time:

```text
 browser A                 the server                    browser B

 POST "milk"  ──────▶  A's transaction begins
                       reads 999 rows: room    ◀──────  POST "eggs"
                       inserts, commits                 (waits for A)
              ◀──────  the list, 1,000 tasks
                       B's transaction begins
                       reads 1,000 rows: full  ──────▶  409 List full
```

Browser B keeps what was typed, so nothing is lost.

### 5. The page checks the reply before believing it

The reply is JSON, and JSON from a network can be cut short or simply wrong. A parser reports
that by throwing, and a throw that nothing takes would end the module and leave a dead page.

`Catch.Run` is what takes the place of `try` and `catch`: it runs a function and returns what
that function threw, or `null`.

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

A reply that parses is still not accepted row by row. `ReadList` checks every row first, and
only when all of them are good does it copy them over the list the page is showing:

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

The first loop can still return `false` and leave everything as it was. The second loop
can't fail. So the page shows either the old list or the new one, never half of each. After a
bad reply the page says it couldn't update the list and offers a Refresh button.

### 6. Lit draws the new list

The last step goes the other way: C# has a list, and JavaScript needs it. C# writes the rows
of the selected tab as JSON into memory and tells the page where that is and how long.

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

The JSON lives in a second arena, `s_render`. Each call resets that arena, which frees the
previous view, and writes the new one. The bytes stay where they are until the next call, so
the page has time to read them:

```js
async function readView(m) {
  const size = await m.todo_view(currentTab());
  const start = await m.todo_view_at();
  return JSON.parse(utf8.decode(new Uint8Array(m.memory.buffer, start, size)));
}
```

`Arena.GuardHeapAllocations()` is a check, not part of the work. From the second view on, it
stops the program if anything in the block allocates memory outside the arena. A page that
stays open all day must not grow a little with every redraw, and this line is how the sample
makes sure of it.

Lit gets a plain object and draws it. Switching between All, Active and Completed asks C# for
another view of the list it already has, and sends no request.

## Where the memory lives

A browser tab can stay open for days. A program without a garbage collector has to say when
each piece of memory is given back, and this sample has three answers:

```text
 as long as the page         until the request ends     until the next view

┌──────────────────────────┐ ┌────────────────────────┐ ┌──────────────────────┐
│ fixed arrays in the      │ │ the arena _requests:   │ │ the arena s_render:  │
│ model: 1,000 ids, 1,000  │ │ the HTTP request, the  │ │ the JSON that Lit    │
│ flags, 1,000 titles      │ │ reply, parsed strings  │ │ reads                │
└──────────────────────────┘ └────────────────────────┘ └──────────────────────┘
```

The list itself never allocates: its arrays are made once, at the size of a full list. A
request borrows memory and gives all of it back. That is why step 5 copies the titles'
characters into the fixed arrays: the strings the parser made are gone when `Send` returns.

[Memory without a GC](../../concepts/memory.html) explains arenas from the start.

## Run the same server on .NET

`Server/Program.cs` also compiles as an ordinary ASP.NET Core program, with
`Microsoft.Data.Sqlite`. The few lines that differ are under `#if REFERENCE`. Stop the native
server first, then:

```sh
web/TodoMvc/run.sh --reference
web/TodoMvc/run.sh --fsharp --reference
```

Both servers open the same `todos.db`, so your tasks are still there. This is a way to see
that the native server behaves as .NET does, and the tests use it for that: they run every
case against both.

## Debug it

Open `web/TodoMvc` in VS Code. Run and Debug has three profiles. Pick one and press F5.

| Profile | What you can step through |
|---|---|
| TodoMVC Server (native) | `Server/Program.cs`, as a native program |
| TodoMVC Server (.NET 11) | the same file, on ASP.NET Core |
| TodoMVC Client (WASM + native server) | the C# running in the browser, such as `TodoViewModel.Change` |

The sample's
[README](https://github.com/OnurGumus/zero-csharp/blob/master/web/TodoMvc/README.md) has a
walk-through with breakpoints for each, and lists the extensions they need.

## Check it

There are two kinds of check, and they answer different questions.

**A proof** shows that a method does what its contract says for every input, without running
it. `Rules.Title` in step 2 is one example. Run them from the repository root:

```sh
web/TodoMvc/prove.sh
web/TodoMvc/prove.sh --fsharp
```

Besides each method's own contract, the C# run checks ten properties of the rules, such as
"renaming a task changes only that task's title" and "every task is in exactly one of Active
and Completed". [State and prove contracts](../errors/prove-with-contracts.html) explains how
to write and read them.

**The tests** run the real thing: both servers, both languages and a browser, each with a
temporary database.

```sh
./test.sh --wasm TodoMvc
```

They cover what a proof can't see: HTTP, SQL, restarts, replies that are cut short, and the
two simultaneous adds from step 4. The tests need a Chromium; set `CHROMIUM` to the path of
one you have, or let Playwright download its own.

## Start your own project

Install the C# and F# templates from NuGet and create a project in either language.

```sh
dotnet new install ZeroCSharp.Templates::0.27.0
dotnet new zerotodo -o Shopping
dotnet new zerotodo -lang 'F#' -o Errands
dotnet run --project Errands
```

A generated project stands alone. It has its own copy of the Lit page, the VS Code profiles,
the .NET server, the browser tests and the prover's settings. In it, `bash run.sh --test`
runs the tests and `bash prove.sh` the proofs.

### Use a local build

This needs a checkout of the repository that can build the SDK packages:
[CONTRIBUTING.md](https://github.com/OnurGumus/zero-csharp/blob/master/CONTRIBUTING.md) has
the setup. From its root, build the packages under a version of your own. Use a new version
for each build, or NuGet reuses the packages it cached.

```sh
ZERO_SDK_VERSION=0.27.0-test.local1 sdk/pack.sh
```

Then install the template from the folder the packages went to, and make a folder whose
projects look for packages there:

```sh
feed="$PWD/sdk/feed"
dotnet new install "$feed"/ZeroCSharp.Templates.*.nupkg
mkdir ../todo-projects
cd ../todo-projects
dotnet new nugetconfig
dotnet nuget add source "$feed" --name zero-local --configfile nuget.config
```

Run the `dotnet new zerotodo` commands above from that folder.
