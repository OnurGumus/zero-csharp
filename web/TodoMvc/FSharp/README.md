# TodoMVC in F#

Rename a task in a WebAssembly page, then reopen the same SQLite list with
a native F# server or ASP.NET Core. Both hosts compile [Program.fs](Server/Program.fs).

[Prerequisites](../README.md#run-it) · [Follow an edit in F#](https://onurgumus.github.io/zero-csharp/platforms/web/todomvc.html?lang=fsharp#follow-one-edit) · [Debug in VS Code](../README.md#debug-in-vs-code)

## Run it

From `web/TodoMvc/FSharp`, run `dotnet run` and open **[127.0.0.1:5080](http://127.0.0.1:5080)**.
Add *Buy milk*, then double-click it and save *Buy oat milk* with Enter.

<p align="center">
  <img src="../../../docs/img/todomvc.png" width="480" alt="TodoMVC with Buy oat milk saved and two active tasks left.">
</p>

Stop with Ctrl+C before switching hosts. Both use `todos.db` in this folder.
The C# version has a separate database.

| From this folder | Command |
|---|---|
| Reopen the list on .NET 11 | `../run.sh --fsharp --reference` |
| Test both hosts with temporary databases | `../run.sh --fsharp --test` |
| Check seven functions with DotNetProve | `../prove.sh --fsharp` |

## What happens if you erase the title?

1. [Lit](../Client/app.js) passes the edit to [Page.fs](Client/Page.fs).
   [TodoViewModel.fs](Client/TodoViewModel.fs) sends a delete request for a blank edit.
2. [Rules.fs](Rules.fs) represents each change as a struct union. The server
   keeps rows returned as `ValueSome` and removes the row that returns `ValueNone`.
3. [SnapshotReader.fs](Client/SnapshotReader.fs) uses `Catch.result` to handle
   malformed JSON. The page replaces its list only after validating every row.

[Create a standalone F# project](https://onurgumus.github.io/zero-csharp/platforms/web/todomvc.html?lang=fsharp#start-your-own-project)
with `dotnet new zerotodo -lang 'F#' -o Errands`.
