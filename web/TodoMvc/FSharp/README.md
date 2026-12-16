# TodoMVC in F#

From this folder run `dotnet run` and visit [the list](http://127.0.0.1:5080).
Use .NET SDK 11, Node.js 24 or newer, npm, SQLite 3.37 or newer and a browser
with WebAssembly JSPI and exception handling. See [setup and controls](../README.md).
The native host creates `todos.db` here. Stop it with Ctrl+C before switching hosts.

```sh
../run.sh --fsharp --reference
../run.sh --fsharp --test
../prove.sh --fsharp
```

[Rules.fs](Rules.fs) defines the struct union of allowed changes. An update
returns `ValueSome` with a surviving row or `ValueNone` to delete one.
[Program.fs](Server/Program.fs) applies those changes to SQLite inside a write
transaction. The native server and the .NET 11 reference host compile this file.

[Page.fs](Client/Page.fs) exports the WASM entry points used by the shared
[Lit view](../Client/app.js). [TodoViewModel.fs](Client/TodoViewModel.fs)
sends requests and stores confirmed data in fixed arrays. [SnapshotReader.fs](Client/SnapshotReader.fs)
uses `Catch.result` to handle malformed JSON before the request scope closes.

DotNetProve checks seven functions. The shared rules cover valid title lengths,
capacity and filter selection. The page checks edit eligibility and title offsets.
The server checks route IDs and when a missing update returns an error.
The [browser and API tests](../test.mjs) use temporary databases.

Open this folder in VS Code for the native, .NET 11 and WASM launch profiles.
Set a breakpoint in `handle` in `Server/Program.fs` for a write, or in
`Change` in `Client/TodoViewModel.fs` for a browser edit.

For a standalone project with its own assets and VS Code profiles, use
`dotnet new zerotodo -lang 'F#' -o Errands` with the [matching SDK and templates](../../../docs/how-to/web/todomvc.md).
