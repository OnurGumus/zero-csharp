# TodoMVC

**One set of rules runs in the browser and on the server.** Lit draws the list,
WebAssembly handles edits, and a native server saves them in SQLite.
Choose C# or F# for both halves.

[Run it](#run-it) · [Follow an edit](#follow-an-edit) · [Debug](#debug-in-vs-code) · [Tests and proofs](#tests-and-proofs)

<p align="center">
  <img src="../../docs/img/todomvc.png" width="520" alt="TodoMVC after a reload. Buy oat milk and Pick up coffee beans are active. Return library books is complete.">
</p>

## Run it

From the repository root, pick one command and open **[127.0.0.1:5080](http://127.0.0.1:5080)**.

| Language | Native server and browser page |
|---|---|
| C# | `dotnet run --project web/TodoMvc` |
| [F#](FSharp/README.md) | `dotnet run --project web/TodoMvc/FSharp` |

You'll need .NET SDK 11, Node.js 24+ with npm, SQLite 3.37+ and a browser
with WebAssembly JSPI and exception handling, such as Chrome.

<details>
<summary>Mac and Linux setup, ports and standalone projects</summary>

- **Apple Silicon** — Start Docker Desktop for the WebAssembly build and run `brew install sqlite`.
- **Linux** — Install the SQLite development files (`libsqlite3-dev` on Debian or Ubuntu).
- Set `ZeroLibraryPath` if SQLite is in another library directory.
- The first build downloads the SDK and WebAssembly tools and bundles Lit locally.
  To use another port, append `-- 5081` to the run command.
- [Create a standalone project](https://onurgumus.github.io/zero-csharp/platforms/web/todomvc.html#start-your-own-project)
  with `dotnet new zerotodo -o Shopping` or `dotnet new zerotodo -lang 'F#' -o Errands`.

</details>

**Try it.** Add *Buy milk* with Enter. Double-click the title, change it to
*Buy oat milk* and press Enter. Reload the page. The new title stays.

<details>
<summary>Reopen your list on ASP.NET Core</summary>

Stop the native server with Ctrl+C and run the command for the same language.
Both hosts open `todos.db` in the project folder, `web/TodoMvc` for C#
or `web/TodoMvc/FSharp` for F#.

| Language | .NET 11 server |
|---|---|
| C# | `web/TodoMvc/run.sh --reference` |
| F# | `web/TodoMvc/run.sh --fsharp --reference` |

</details>

<details>
<summary>Editing, filters and limits</summary>

| Action | Result |
|---|---|
| Double-click a title or click the pencil | Start editing |
| Enter or move focus | Save the edit. An empty title deletes the task. |
| Shift+Enter or Escape | Insert a line break or cancel the edit |
| All, Active or Completed | Filter locally. Each filter has a bookmarkable URL. |
| Complete all or Clear completed | Apply to the whole list, including hidden tasks |

Each server listens on loopback and shares one list across tabs without accounts.
Reload to see another tab's changes. Each list holds 1,000 tasks with titles
up to 200 UTF-16 code units.

A draft follows the task ID even if a filter hides it or another row changes.
After a failed edit, **Refresh** discards the draft only after a successful reload.
It does not repeat the write.

</details>

## Follow an edit

When you rename *Buy milk*, the task keeps its ID and completion status.

| Step | C# | F# |
|---|---|---|
| [Lit](Client/app.js) passes the text to WebAssembly | [Page](Client/Page.cs) | [Page](FSharp/Client/Page.fs) |
| The shared rule picks rename, delete or reject | [Rules](Rules.cs) | [Rules](FSharp/Rules.fs) |
| The browser sends a `PUT` for that ID | [Send](Client/TodoViewModel.cs) | [send](FSharp/Client/TodoViewModel.fs) |
| The server checks the edit and commits it to SQLite | [Apply](Server/Program.cs) | [handle](FSharp/Server/Program.fs) |
| The client validates the JSON before replacing the list | [TryRead](Client/SnapshotReader.cs) | [tryRead](FSharp/Client/SnapshotReader.fs) |

[Walk through the code](https://onurgumus.github.io/zero-csharp/platforms/web/todomvc.html#follow-one-edit) ·
[Explore the HTTP API](https://onurgumus.github.io/zero-csharp/platforms/web/todomvc.html#save-the-change-in-sqlite) ·
[See when memory is reclaimed](https://onurgumus.github.io/zero-csharp/platforms/web/todomvc.html#where-the-memory-lives)

## Debug in VS Code

Open `web/TodoMvc` or `web/TodoMvc/FSharp`, select a profile and press F5.
Rename a task to hit the breakpoint. Stop with Shift+F5 before switching profiles.

| Profile | Port | Breakpoint |
|---|---|---|
| TodoMVC Server (native) | 5081 | `Apply` in C# or `handle` in F# |
| TodoMVC Server (.NET 11) | 5081 | Same handler on ASP.NET Core |
| TodoMVC Client (WASM + native server) | 5082 | `Change` in the browser's `TodoViewModel` |

<details>
<summary>Debugger setup and what to inspect</summary>

- **Native server** — Use CodeLLDB on macOS or Linux. In C#, break on
  `title = body.Trim();` and step with F10 to compare `body` and `title`.
  Watch `request.Method` and `request.Path`. Expand `[raw]` for compiler field names.
- **.NET 11** — Use the C# debugger. Both server profiles build the optimized
  Release page and use the same database for the selected language.
- **Browser** — Use Chrome, CodeLLDB and Microsoft's WebAssembly DWARF Debugging
  extension (`ms-vscode.wasm-dwarf-debugging`). The breakpoint binds after the
  module loads. In C#, compare `editing` for an add and a rename. Use
  [WASM Values](../../sdk/vscode-wasm/README.md) to inspect `input` and `title`.
  In `Send`, watch `reply.StatusCode`. Stop the native host to end both sessions.

[Worktree.targets](Worktree.targets) builds the local compiler tool and stages
the WASM runtime for both clients. This supplies the temporary scope checks,
debug symbols and WASM support for `Catch.Run` missing from the pinned 0.25.0
SDK. This checkout disables native handler rewriting for that older runtime,
which lacks the required helpers. Generated projects use a matching tool and
runtime and keep native handlers enabled by default.

</details>

## Tests and proofs

Run from the repository root. The [browser tests](test.mjs) use temporary databases.

| Command | Coverage |
|---|---|
| `./build.sh --wasm TodoMvc` | Stage both pages under `bin/wasm/` |
| `./test.sh --wasm TodoMvc` | Both languages and both hosts, including restarts, malformed replies and concurrent writes |
| `web/TodoMvc/prove.sh` | C# client, server and ten shared rule properties |
| `web/TodoMvc/prove.sh --fsharp` | F# client, server and shared rules |

Set `CHROMIUM` to an existing executable or let Playwright install its headless shell.
When two tabs race to add the 1,000th task, the tests expect one success
and one `409 List full`.

<details>
<summary>Which contracts does DotNetProve check?</summary>

The scripts build separate libraries with `CONTRACTS_FULL`. The normal builds omit
the contract calls and still validate HTTP input. Use `--client` or `--server`
to narrow a proof run. The client uses 32-bit native integers and the server uses both widths.

**Server** — Try `DELETE /api/todos/0`. Zero is the internal key for a collection
operation, so an invalid item ID must never become zero.

| Method | Contract |
|---|---|
| `Target` | Only a route without an ID selects the collection. Invalid IDs yield −1. |
| `TitleWrite` | Only an empty edit deletes. Overlong titles and embedded NULs fail validation. |
| `Patch` | Only a single `0` or `1` sets completion. |
| `WriteKey` | Skip unchanged rows and preserve the original ID for updates and deletions. |
| `UpdatedCount` | A missing item yields −1 for a 404. Bulk operations accept an empty list. |

**Client** — Starting an edit on a missing row must preserve the current selection.

| Methods | Contract |
|---|---|
| `Valid`, `Begin`, `Cancel`, `CanChange` | Row bounds and edit selection |
| `ValidCount`, `ValidTask` | Capacity, increasing positive IDs and title lengths |
| `TitleOffset`, `IncludeTitle` | Fixed array slots and view size bounds |
| `Confirm`, `Reject` | Publish a confirmed edit or preserve the previous state on failure |

**Shared C# rules** — [TodoMvc.cs](../../scripts/prove/specs/TodoMvc.cs)
checks the properties below against [Rules.cs](Rules.cs). To isolate a rename, run
`PROVE_VARIANTS="host wasm" scripts/prove/check.sh TodoRename`.

| Properties | What must hold |
|---|---|
| `TodoTitle`, `TodoAdd` | Accept lengths 1–200, handle empty edits and respect capacity |
| `TodoRename`, `TodoDelete` | Only the chosen task changes |
| `TodoToggle`, `TodoToggleAll`, `TodoRejected` | Repeating a completion value is safe. Reject invalid values. |
| `TodoClearCompleted` | Keep active rows and account for every removed row |
| `TodoProjection`, `TodoFilterPartition` | Active and Completed partition the list and counts include hidden rows |

The proofs assume valid starting counts and positive task IDs. SQLite provides
unique IDs. Browser tests cover the actual HTTP requests, transactions and
restarts. The pinned prover cannot check nested disposals in `Send` with `[NoEscape]`.

</details>
