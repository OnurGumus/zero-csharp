---
title: Build a full-stack todo list
index: 5
---

# Build a full-stack todo list

This page takes you through a complete small web application: a list of tasks that you can add,
rename, tick off and delete. It has three parts, and you write all the logic in C# or in F#:

- a **web page**, where your code runs in the browser as WebAssembly
- a **server**, a native program that answers the page's requests
- a **SQLite database**, where the server saves the list, so that it is still there after a
  restart

The rules, such as "a title has at most 200 characters", are in one file. It is compiled into
both the page and the server, so the two can't disagree.

You first create the application from a template and run it. Then you follow one change, a
renamed task, through all the parts and see the code for each step.

<img src="../../img/todomvc.png" width="440" alt="The renamed task Buy oat milk is still active after reloading. Return library books is checked and two tasks remain.">

<a id="run-it"></a>
<a id="start-your-own-project"></a>

## Create and run it

Install these first:

- **.NET SDK 11.**
- **Node.js 24 or newer, with npm.** The build uses it to bundle [Lit](https://lit.dev), the
  JavaScript library that draws the list.
- **SQLite 3.37 or newer.** On a Mac, run `brew install sqlite`. On Debian or Ubuntu, install
  the package `libsqlite3-dev`.
- **On a Mac with Apple Silicon, Docker Desktop.** It has to be running, because one of the
  compilers for WebAssembly runs in a Linux container.
- **A current browser such as Chrome.** The page needs two newer WebAssembly features:
  exception handling and [JSPI](../../reference/glossary.html#jspi), which lets the program wait
  for an answer from the server while the page goes on working.

Then create the application and start it:

```sh
dotnet new install ZeroCSharp.Templates::0.28.0
dotnet new zerotodo -o Shopping
dotnet run --project Shopping
```

<div class="fs-alt" data-format="sh"></div>

```sh
dotnet new install ZeroCSharp.Templates::0.28.0
dotnet new zerotodo -lang 'F#' -o Errands
dotnet run --project Errands
```

This one command builds the page and the server and starts the server. The first build takes
longer, because it downloads the WebAssembly tools.

When the server prints its address, open **[127.0.0.1:5080](http://127.0.0.1:5080)** and try
this:

1. Type **Buy milk** and press Enter.
2. Double-click the title, change it to **Buy oat milk** and press Enter.
3. Go back to the terminal and stop the server with Ctrl+C. Run the last command again and
   reload the page. **Buy oat milk** is still there.

The list is in a file named `todos.db` in the project's folder. The server listens only on your
own computer, and there are no user accounts. If you open the page in two tabs, both show the
same list, but you have to reload one to see what you changed in the other.

### What is in the folder

| File | What it does |
|---|---|
| `Rules.cs` or `Rules.fs` | the rules, compiled into the page and the server |
| `Client/app.js` | draws the list with Lit and reads what the user types |
| `Client/Page.cs` or `Page.fs` | the functions that `app.js` can call |
| `Client/TodoViewModel.cs` or `.fs` | keeps the page's copy of the list and sends the requests |
| `Client/SnapshotReader.cs` or `.fs` | reads the server's answer |
| `Server/Program.cs` or `Program.fs` | the server |

## Follow one edit

Open the browser's developer tools at the Network tab and rename a task. There is exactly one
request, a `PUT`. This is what happens around it:

```text
Browser                                      Native server
Lit → WebAssembly  ── PUT /api/todos/7 ──→  Check title → SQLite
     check title       "Buy oat milk"           │
Lit ← WebAssembly  ←── full list as JSON ───────┘
```

The 7 is the task's ID. Yours may have another number. The next six sections go through the
picture from the upper left, around to the lower left.

<a id="the-page-hands-the-text-to-c"></a>
<a id="read-the-new-title"></a>

### 1. JavaScript passes the title to WebAssembly

`app.js` has the new title as a JavaScript string. A WebAssembly function can only take
numbers, so the text goes through the module's memory: JavaScript writes the characters into a
buffer there and then passes their number.

In `app.js`, `m` is the module. `row` says which task is being edited, and -1 means that the
text comes from the box for a new task:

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

On the other side, three functions have an attribute that makes them visible to JavaScript.
`todo_title` returns the address of the buffer, `todo_limit` says how many characters fit, and
`todo_change` handles the edit:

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

`todo_change` checks the length before it reads anything. A wrong length from the page must not
make it read past the end of the buffer. The buffer has 200 places, one for each UTF-16 code
unit, which is what `text.length` counts in JavaScript and `Length` in .NET.

If this is your first WebAssembly page, [Make web components](make-web-components.html)
explains this part with a smaller example.

<a id="the-rules-decide-what-the-edit-means"></a>
<a id="choose-the-operation"></a>

### 2. The rules decide what the edit means

An edit isn't always a change of title. If you delete all the text of an existing task, the
task goes away. The rule looks only at the length of the title, without spaces at either end,
and at whether the task already exists:

| Title | New task | Existing task |
|---|---|---|
| empty | refuse | delete the task |
| 1 to 200 characters | add it | rename the task |
| longer than 200 | refuse | refuse |

This is the rule in `Rules.cs` or `Rules.fs`, the file that the page and the server share:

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

The `Contract.Ensures` lines state what the result must be. They don't run in a normal build. A
tool reads them and proves that the code below them is right for every possible length ([Check
it](#check-it)).

The page's code then turns the decision into a request. If the title hasn't changed at all, it
sends nothing. (Pressing Escape cancels an edit and sends nothing either.)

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

<a id="c-sends-the-request"></a>
<a id="send-the-request"></a>

### 3. The page sends the request

For a rename, the page sends `PUT /api/todos/7` with the new title as the body. The code uses
.NET's `HttpClient`, from the package `ZeroCSharp.Http`. In a browser, that uses the browser's
own `fetch`.

An answer can take a while. The browser pauses the WebAssembly code until the answer comes, and
the page stays responsive meanwhile. This is the feature called JSPI.

There are two ways to fail, and they look different in code. If no connection can be made,
`TrySend` returns `false`. If the server answers with an error such as 404 or 409, there is a
reply, with that status code. In both cases the page keeps showing the last list that the
server confirmed.

<details class="lesson">
<summary>See the code that sends the request</summary>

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

- **`X-Todo: 1`** is a header that the server requires for every change. A form on some other
  website can't add it, so such a form can't change your list.
- **`OpenObjectScope`** makes all objects of this request, such as the reply and its text, go
  into a memory block of their own, an arena. When the scope ends, they are all freed together
  ([Where the memory lives](#where-the-memory-lives)). Before that, the code copies what it
  wants to keep.

</details>

<a id="the-server-changes-the-database"></a>

### 4. Save the change in SQLite

The server checks the title again, with the same rule. That isn't wasted work: anybody can send
a request to the server without using the page.

These are all the requests that it answers. Every change returns the whole list:

| Request | What it does |
|---|---|
| `GET /api/todos` | returns the list |
| `POST /api/todos` | adds a task, with the request's body as its title |
| `PUT /api/todos/7` | renames task 7, or deletes it if the body is empty |
| `PATCH /api/todos/7` | marks task 7 as completed (`1`) or active (`0`) |
| `PATCH /api/todos` | marks every task in the same way |
| `DELETE /api/todos/7` | deletes task 7 |
| `DELETE /api/todos` | deletes all completed tasks |

<div class="lang-text" data-lang="csharp">

The server's `Main` connects these addresses to C# code with the methods of ASP.NET Core.
`Write` is a small method of the program, which sends every changing request to the same
handler:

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

</div>

The change itself happens inside a database **transaction**. That is a group of steps that
takes effect as a whole, when it is committed, or not at all:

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

The transaction also protects the limit of 1,000 tasks. Suppose there are 999, and two tabs add
one at the same moment. If both could count first and then insert, both would find room, and
there would be 1,001. But SQLite lets only one transaction write at a time, and this code
begins its transaction **before** it counts. So the second one waits, and then it counts the
first one's task too:

```text
 browser A                 the server                    browser B

 POST "milk"  ──────▶  A's transaction begins
                       reads 999 rows: room    ◀──────  POST "eggs"
                       inserts, commits                 (waits for A)
              ◀──────  the list, 1,000 tasks
                       B's transaction begins
                       reads 1,000 rows: full  ──────▶  409 List full
```

Browser B keeps the text that the user typed, so they can delete a task and try again.

[Databases](../../guides/packages/databases.html) explains the SQLite classes, and [Serve an HTTP
API](../../guides/network/serve-http.html) the server's.

<a id="the-page-checks-the-reply-before-believing-it"></a>
<a id="validate-the-whole-reply"></a>

### 5. The page checks the whole reply

The reply is the full list as JSON. The page doesn't trust it blindly. It first checks every
ID, title and completion flag, and only then replaces its own copy of the list. If one row is
wrong, nothing is replaced. The old list stays on the screen with a **Refresh** button.

Text that isn't JSON at all makes the JSON reader throw an exception. Here the code wants the
result as a value, so it uses `Catch.Run` in C# or `Catch.result` in F#. They run a function and
[return what it threw as a value](../../errors/recover-from-errors.html#return-an-exception-as-a-value):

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

Only the two exceptions that bad JSON can cause are handled here. Any other one is thrown
again, because it would be a mistake in the program.

<div class="lang-text" data-lang="csharp">

<details class="lesson">
<summary>See how the list is checked first and replaced after</summary>

The first loop only checks. The second loop writes to the arrays that the page displays, and it
runs only if every row passed:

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

</div>

<a id="lit-draws-the-new-list"></a>
<a id="draw-the-list"></a>

### 6. Lit draws the list

Now *Buy oat milk* appears. `app.js` asks the module for the rows to show and receives them as
JSON, again through the module's memory:

```js
async function readView(m) {
  const size = await m.todo_view(currentTab());
  const start = await m.todo_view_at();
  return JSON.parse(utf8.decode(new Uint8Array(m.memory.buffer, start, size)));
}
```

`currentTab()` is 0, 1 or 2, for **All**, **Active** and **Completed**. The module already has
the whole list and picks the rows itself. Watch the Network tab while you switch between the
three: there are no requests.

<details class="lesson">
<summary>See the code that writes the rows</summary>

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

The JSON is written into an arena, `s_render` in C# and `render` in F#. `Reset` empties it at
the start of each call, so the memory is used again and again. JavaScript has to read the bytes
before it asks for the next view.

`Arena.GuardHeapAllocations()` is a safety check. After the first drawing, it stops the program
if this code allocates anywhere other than in the arena. Such a mistake would be hard to see
otherwise: the page would work, but in a tab that is open all day its memory would grow with
every click.

</details>

## Where the memory lives

A zero-mode program has no garbage collector. Memory is freed when the code says so, or not
until the program ends. A page can stay open for days, so this application gives each kind of
data a place that fits how long it is needed:

| Data | Needed until | Where it is |
|---|---|---|
| the IDs, flags and titles of up to 1,000 tasks | the page closes | arrays of a fixed size, made once and used again for every change |
| a request, its reply and the text in it | the page has copied the new list out of the reply | the request arena, freed after each request |
| the JSON for the rows on the screen | Lit has read it | the drawing arena, emptied at the next drawing |
| what the server makes to answer a request | the answer is sent | freed by the server for you ([what a request may keep](../../guides/network/serve-http.html#what-a-request-may-keep)) |

An [arena](../../reference/glossary.html#arena) is a block of memory that is freed or emptied
all at once. In your own code, begin with [temporary scopes](../../memory/temporary/temporary-scopes.html),
which are simpler and which the compiler checks. This page uses [arenas
directly](../../memory/arenas/run-dotnet-code-in-an-arena.html), because the check can't follow a request
that pauses in the browser, and because the JSON has to stay in memory after the function has
returned to JavaScript.

## Run the same server on .NET

The server's code also compiles as an ordinary ASP.NET Core program with
`Microsoft.Data.Sqlite`. This is useful for comparing the two, or for debugging with .NET's
tools. Stop the native server with Ctrl+C, and in the project's folder run:

```sh
bash run.sh --reference
```

Reload the page. Your renamed task is still there, because both servers open the same
`todos.db`.

## Debug it

Open the project's folder in VS Code. Choose a profile in the Run and Debug panel, press F5,
and rename a task to reach the breakpoint:

| Profile | Where to set a breakpoint |
|---|---|
| TodoMVC Server (native) | `Apply` in C#, or `handle` in F# |
| TodoMVC Server (.NET 11) | the same method, on ASP.NET Core |
| TodoMVC Client (WASM + native server) | `Change` in `TodoViewModel`, which runs in the browser |

The sample's README lists [the extensions you need and the variables worth
watching](https://github.com/OnurGumus/zero-csharp/blob/master/web/TodoMvc/README.md#debug-in-vs-code).

## Check it

**Test it in a browser.** This starts both servers with temporary databases and operates the
page in Chromium. It also sends broken replies, restarts the server, and lets two clients
compete for the last free place:

```sh
bash run.sh --test
```

Set the environment variable `CHROMIUM` to the path of an installed browser. Otherwise the
script downloads one for the tests.

**Prove the rules.** Tests try some inputs. The `Contract.Ensures` lines in the code can be
checked for all of them, without running the program:

```sh
bash prove.sh
```

[State and prove contracts](../../errors/prove/prove-with-contracts.html) explains how to write such
lines.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of the repository. The
template is made from
[`web/TodoMvc`](https://github.com/OnurGumus/zero-csharp/tree/master/web/TodoMvc). Run it from
the repository's root:

```sh
dotnet run --project web/TodoMvc
```

<div class="fs-alt" data-format="sh"></div>

```sh
dotnet run --project web/TodoMvc/FSharp
```

Each language has its own `todos.db`. The other scripts take `--fsharp` first for the F#
version, for example `web/TodoMvc/run.sh --fsharp --reference` and
`web/TodoMvc/prove.sh --fsharp`. The proof `TodoRename`, which runs with the C# version, shows
that a rename keeps the task's ID and completion flag.

This runs the browser tests for both languages on both servers:

```sh
./test.sh --wasm TodoMvc
```

### Use a local build

To try the template with an SDK that you built yourself, [set up the
repository](https://github.com/OnurGumus/zero-csharp/blob/master/CONTRIBUTING.md) and run these
commands from its root. Use a new version for each build, so that NuGet doesn't take an older
package from its cache.

```sh
ZERO_SDK_VERSION=0.28.0-test.local1 sdk/pack.sh
```

Then make a folder in which projects find their packages in your local feed:

```sh
feed="$PWD/sdk/feed"
dotnet new install "$feed"/ZeroCSharp.Templates.*.nupkg
mkdir ../todo-projects
cd ../todo-projects
dotnet new nugetconfig
dotnet nuget add source "$feed" --name zero-local --configfile nuget.config
```

Run the `dotnet new zerotodo` commands from the top of this page in that folder.
