# TodoMVC with Lit, C# WebAssembly and SQLite

Run a single local list in a browser. The native executable serves the page
and API on the same loopback port. It uses ZeroCSharp.HttpServer and
ZeroCSharp.Data.Sqlite. The alternative .NET 11 host compiles the same
handlers against ASP.NET Core and Microsoft.Data.Sqlite.

The [F# version](FSharp/README.md) has its own WASM client, shared rules,
native server and .NET host. Both versions use the same Lit component
and browser tests. Run `dotnet run --project FSharp` from this folder
for the F# version. It stores its list separately in `FSharp/todos.db`.

For a standalone project, install the [matching template and SDK packages](../../docs/how-to/web/todomvc.md).
Run `dotnet new zerotodo -o Shopping` for C# or
`dotnet new zerotodo -lang 'F#' -o Errands` for F#.

## Try it

Use .NET SDK 11, Node 24 with npm, and the ZeroCSharp.Sdk prerequisites
(Docker Desktop on Apple Silicon). The native server also needs SQLite
3.37 or newer. Install Homebrew sqlite on macOS or libsqlite3-dev on Linux.
For another library location set ZeroLibraryPath. The first build downloads
the SDK, its WASM tools and npm dependencies. Lit is bundled locally.
Use a browser with WebAssembly JavaScript Promise Integration (JSPI) and
standard exception handling (`try_table`), such as the Chrome used by
the VS Code profile.

In the `web/TodoMvc` folder, run the native server with the following command.

```sh
dotnet run
```

Open [the list](http://127.0.0.1:5080). The server project builds the
WASM page and bundles Lit automatically. Use `dotnet run -- 5081` for
another port or `./run.sh --reference 5081` for the .NET 11 host.

Press Enter to add a task. Double-click its title or use the pencil to edit.
Enter or moving focus saves, Shift+Enter inserts a line break, Escape
cancels, and an empty edit deletes. If browser history hides the task,
the draft follows its ID even when you add or remove other tasks. After a
failed edit, Refresh reloads the list and discards the draft on success
without retrying the write.
Filters are bookmarkable. Complete all and Clear completed act on the whole
list, even when a filter hides some rows.

Both hosts use `web/TodoMvc/todos.db`. Stop one with Ctrl-C before switching
to the other to see the same data. This is a local experiment with one shared
list and no accounts or live synchronization. Refresh to see another tab's
changes. The list holds 1,000 tasks with titles up to 200 UTF-16 code units.

## Debug the server in VS Code

Open `web/TodoMvc` as the workspace folder. In [Server/Program.cs](Server/Program.cs),
set a breakpoint on `title = body.Trim();` in `Apply`. In Run and Debug,
choose **TodoMVC Server (native)** and press F5. Add or rename a task at
[the debug address](http://127.0.0.1:5081). Inspect `body` in Variables,
step over with F10 to see `title`, then press F5 to finish the request.

The native profile uses CodeLLDB on macOS or Linux. Expand `request` in
Variables or add `request.Method` and `request.Path` to Watch. The formatter
shows auto-properties without calling getters. Expand `[raw]` for the original
compiler field names.

Choose **TodoMVC Server
(.NET 11)** to use the C# debugger with the same source on ASP.NET Core.
Both profiles build the browser page first and share the same database.
Stop one with Shift+F5 before starting the other.

## Debug the browser C# in VS Code

Use Chrome, CodeLLDB and Microsoft's WebAssembly DWARF Debugging extension
(`ms-vscode.wasm-dwarf-debugging`). Start Docker Desktop on Apple Silicon.

1. In [Client/TodoViewModel.cs](Client/TodoViewModel.cs), set a breakpoint
   on `switch (Rules.Title(title.Length, editing))` in `Change`.
2. Select **TodoMVC Client (WASM + native server)** and press F5.
   VS Code starts the native host and launches Chrome on port 5082.
   The breakpoint binds once Chrome loads the module.
3. Type a task and press Enter. Inspect `title` and `editing` under
   Locals. F10 steps to the next C# line. F5 continues the request.
   Edit an existing task to see `editing` change from false to true.
4. Stop the native host in the debug toolbar to end both sessions.

The browser debugger reads C# span and array names from DWARF. For the
contents, use the [Zero C# WASM Previews extension](../../sdk/vscode-wasm/README.md).
This workspace enables it. At the breakpoint, **WASM Values** shows both
the original `input` and the trimmed `title`. Expand either to see its
UTF-16 code units.

For the HTTP response, break on `if (!reply.IsSuccessStatusCode)` in
`Send`. Expand `reply` or add `reply.StatusCode` to Watch. WASM debug
symbols use auto-property names such as `StatusCode` and `Headers`.
Computed properties still require stepping through their code.

Both clients and servers use the compiler tool from this worktree so
the temporary scope check matches the imported SDK targets. Both client
configurations also use the local WASM runtime because ZeroCSharp.Sdk
0.25.0 predates `ZeroWasmDebug` and WASM support for `Catch.Run`. The regular `dotnet run` command and both
server-only profiles serve the optimized Release page.

## Follow a change

1. [Lit](Client/app.js) sends a title to [Page.cs](Client/Page.cs) in a
   reusable UTF-16 buffer. [TodoViewModel](Client/TodoViewModel.cs)
   checks the edit against the last confirmed title and uses
   [Rules.cs](Rules.cs) to choose whether to save, delete or reject it.
2. C# sends the same-origin request using `ZeroCSharp.Http` and the
   `X-Todo: 1` header. The SDK's `zero-http.js` bridges to browser Fetch.
   The page stays responsive while the WASM call is suspended.
   [Program.cs](Server/Program.cs) opens a SQLite write transaction before
   checking capacity or applying a change. Both hosts use the same C# rules
   to decide which rows to keep, change or remove. Bulk operations reuse
   one prepared statement for the changed rows. The server commits before
   returning the ordered list as JSON. Reads use `GET /api/todos`.
   POST creates a task, PUT renames one, PATCH sets completion to 0 or 1,
   and DELETE removes a task. Append `/{id}` for one task. Without an ID,
   PATCH sets all tasks and DELETE clears completed tasks.
3. [SnapshotReader](Client/SnapshotReader.cs) runs `JsonDocument.Parse`
   and string decoding inside `Catch.Run` so a malformed response leaves
   the WASM instance usable. It accepts exactly one each
   of `id`, `title` and `done` in any order. The client validates the
   complete response before copying IDs, completion flags and titles into
   persistent arrays. A request arena releases the temporary objects after
   each call. A failed request leaves the previous list available and
   reports an error to Lit.
4. C# writes the selected rows and counts into a separate render arena.
   Lit decodes the UTF-8 bytes before the next view resets the arena and
   reuses its memory. Lit renders rows keyed by SQLite ID and handles
   focus, the URL hash and transitions. Filtering is local.

## Verify

Run these commands from the repository root.

```sh
./build.sh --wasm TodoMvc
./test.sh --wasm TodoMvc
web/TodoMvc/prove.sh
web/TodoMvc/prove.sh --fsharp
```

The build stages the pages in `bin/wasm/TodoMvc/` and `bin/wasm/TodoMvc-FSharp/`.
The test command runs both languages against both hosts, installing Playwright Chromium's
headless shell if needed. Set `CHROMIUM` to use an existing executable.
The full `./test.sh --wasm` suite includes these tests. If tools are missing,
a local run of the full suite can skip TodoMVC. CI and explicit TodoMVC
runs treat missing tools as a failure.

[The tests](test.mjs) run both hosts on ephemeral ports in temporary
directories with separate databases. They cover the WASM exports, API,
browser interactions, failed writes, a restart, a full list and switching
hosts on the same database.

The tests also compare write responses to fresh database reads and race
two adds for the final slot. One must succeed and the other must return 409.

## Server contracts

Run `web/TodoMvc/prove.sh --server` from the repository root. This builds
[Program.cs](Server/Program.cs) and [Rules.cs](Rules.cs) as a separate
library with `CONTRACTS_FULL` and checks both 32-bit and 64-bit native
integers. Start with `Target` to see why `DELETE /api/todos/0` must fail
even though the server uses zero internally for collection requests.

| Method | What DotNetProve checks |
|---|---|
| `Target` | Only a route without an ID selects the collection. An invalid item ID yields −1. |
| `TitleWrite` | Given the trimmed length and NUL check, a valid title adds or renames. Only an empty edit deletes. |
| `Patch` | Exactly one character, `0` or `1`, sets completion for the item or the whole list. |
| `WriteKey` | Unchanged rows skip SQL. Updates and deletions use the original row ID. |
| `UpdatedCount` | A missing item yields −1 for a 404. Bulk operations succeed even on an empty list. |

These proofs cover the decisions under their stated preconditions.
Debug assertions check the row counts during compaction and before commit.
The integration tests exercise routing, parsing, trimming and SQLite on both
hosts. They read back the list after rejected writes and use a SQLite trigger
to catch redundant updates on retries.

## ViewModel contracts

Run `web/TodoMvc/prove.sh --client` from the repository root to check the
32-bit WASM client. The script compiles [TodoViewModel.cs](Client/TodoViewModel.cs)
and [Rules.cs](Rules.cs) as a separate library with `CONTRACTS_FULL`.
For an example, see how `Begin` uses `Valid` and preserves the previous
selection when asked to edit a missing row.

| Methods | What DotNetProve checks |
|---|---|
| `Valid`, `Begin`, `Cancel`, `CanChange` | Row bounds, edit selection, cancellation, and which row may be saved |
| `ValidCount`, `ValidTask` | List size, strictly increasing positive IDs and title lengths |
| `TitleOffset`, `IncludeTitle` | Title slots fit the fixed array and each step of the view size calculation stays within its bound |
| `Confirm`, `Reject` | Confirmation publishes the count and chosen editor row (or -1) and clears the error. Recording an error preserves the count, editor, load state and view capacity. |

The proofs cover these methods under their stated preconditions. Debug
assertions check request indices, parsed row counts and displayed counts.
The browser tests exercise HTTP and JSON, including invalid snapshots that
must leave the confirmed list and selection intact. DotNetProve 0.1.3
cannot verify the nested disposals in `Send` with `[NoEscape]`.

## Business rules checked by DotNetProve

Open [Rules.cs](Rules.cs) and start with `AppendCount`. Its
`Contract.Requires` gives the allowed starting count. Its `Contract.Ensures`
clauses specify exactly when an add changes that count and guarantee it
stays within capacity. In `Apply`, the three postconditions describe what
happens to a task's ID, title and completion flag.

[The proof assembly](../../scripts/prove/specs/TodoMvc.cs) builds this same
file with `CONTRACTS_FULL`. DotNetProve checks each method against its own
contract and checks the ten properties below using those contracts. The
normal client and server builds omit the precondition and postcondition
calls. HTTP input validation still runs in both servers.

`prove.sh` checks the host
with 32-bit and 64-bit native integers and the WASM variant with 32-bit
native integers. To run one check from the repository root, use
`PROVE_VARIANTS="host wasm" scripts/prove/check.sh TodoRename`.

| Proof | What it checks |
|---|---|
| TodoTitle | A trimmed title of 1 to 200 UTF-16 units is accepted. An empty edit deletes the task. An empty add or an overlong title is rejected. |
| TodoAdd | A valid add increases the count by one, up to 1,000. The task starts active with the supplied ID and title. |
| TodoRename | Only the target title changes. ID and completion survive. |
| TodoDelete | Only the target row is removed. |
| TodoToggle | Setting completion affects only the target. Retrying is safe and setting the old value restores the row. |
| TodoToggleAll | Every row takes the requested completion value and retains its ID and title. |
| TodoClearCompleted | Only active rows survive. The number kept equals the number read minus the number completed. |
| TodoRejected | A completion value outside 0 and 1 is rejected and leaves the row unchanged. |
| TodoProjection | Each filter selects the correct rows and counts active tasks even when hidden. |
| TodoFilterPartition | Each task appears in exactly one of Active and Completed. |

The row checks use an arbitrary positive task ID. The counting checks prove
one step given valid counts for the rows already processed, starting from
zero. SQLite supplies unique IDs. The integration tests exercise persistence,
HTTP routing, input trimming, transactions and the browser.
