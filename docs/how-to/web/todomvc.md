---
title: Build a full-stack todo list
index: 3
---

# Build a full-stack todo list

Try the same edit in a browser, in the HTTP handler and in a SQLite transaction. Pick C# or F#
for the WebAssembly client and the server. Both versions use the same Lit component, HTTP API,
database schema and browser tests. Each also runs its own server code on ASP.NET Core so you
can compare the two hosts.

## Run the sample

Use .NET SDK 11, Node.js 24 or newer with npm, SQLite 3.37 or newer and a browser with
WebAssembly exception handling and JavaScript Promise Integration (JSPI). On Apple Silicon,
start Docker Desktop for the WebAssembly build and install Homebrew sqlite. On Linux install
libsqlite3-dev. The first build downloads the compiler tools and bundles Lit locally.

From the repository root, run one of these commands.

```sh
dotnet run --project web/TodoMvc
dotnet run --project web/TodoMvc/FSharp
```

Open [the list](http://127.0.0.1:5080), enter a task and press Enter. Double-click its title,
type a change and press Escape. The original title stays. Edit again and press Enter to save.
An empty edit deletes the row. Stop the server with Ctrl+C. Restart it to see the saved list.

The server binds to loopback and uses `todos.db` in the project directory. Each sample has its
own database. Within a sample you can change hosts and keep your tasks. Run
`web/TodoMvc/run.sh --reference` or `web/TodoMvc/run.sh --fsharp --reference` after stopping
the native host. This is a single shared list without accounts or automatic synchronization.

## Start your own project

The `zerotodo` templates are in the repository build after SDK 0.25.0. Once the matching
ZeroCSharp.Templates package is installed and NuGet can see its SDK packages, create either
project. The last command runs the F# version.

```sh
dotnet new zerotodo -o Shopping
dotnet new zerotodo -lang 'F#' -o Errands
dotnet run --project Errands
```

### Use a local feed before release

If the checkout already has matching packages in `sdk/feed`, use them directly. Otherwise
follow the [repository setup](https://github.com/OnurGumus/zero-csharp/blob/master/CONTRIBUTING.md)
and run `ZERO_SDK_VERSION=0.25.0-test.local1 sdk/pack.sh` from the repository root.
Use a fresh test version for each build to avoid reusing cached packages. The header of
`sdk/pack.sh` lists the host layouts needed for packaging and how to select a subset.

From the repository root, install the local template package. The following commands put
the feed in a new directory's NuGet configuration. Create the projects above from there
so they can restore the matching SDK and libraries.

```sh
feed="$PWD/sdk/feed"
dotnet new install "$feed"/ZeroCSharp.Templates.*.nupkg
mkdir ../todo-projects
cd ../todo-projects
dotnet new nugetconfig
dotnet nuget add source "$feed" --name zero-local --configfile nuget.config
```

Each generated project includes its own Lit assets, package lock, VS Code launch profiles,
reference host, browser tests and proof tool manifest. Open the generated folder in VS Code.
Select the native server, the .NET server or the WASM client profile and press F5.

## Follow an edit

| Where to look | What happens |
|---|---|
| `Client/app.js` | Lit owns focus, the draft, URL history and view transitions. It passes the title and row number to the WASM export `todo_change`. |
| `Client/Page.cs` or `Page.fs` | The export bounds the input length and passes a span over the reusable UTF-16 buffer to the view model. |
| `Client/TodoViewModel` | The edit must belong to the selected row. The client sends a PUT to `/api/todos/{id}` with the trimmed title or a DELETE for an empty edit. |
| `Server/Program` and `Rules` | The server validates the request and opens a write transaction before reading the ordered list. It commits the changed rows and returns a JSON snapshot. |
| `Client/SnapshotReader` | The reader checks the complete reply before publishing it. A malformed reply preserves the list and editor. Refresh asks for the committed list without retrying the edit. |

A request arena owns the HTTP message, response and decoded strings. The view model copies
only IDs, flags and title characters into persistent storage. A separate arena holds the JSON
view until Lit reads it. Switching filters uses that local state and sends no HTTP request.

## Check a change

In a generated project run `bash prove.sh` to check the contracts, then `bash run.sh --test`
to exercise both servers and the browser against temporary databases. Set `CHROMIUM` to the
path of a Chromium executable or let Playwright install its headless shell.

In the repository, run `web/TodoMvc/prove.sh` for C# and `web/TodoMvc/prove.sh --fsharp`
for F#. The F# contracts cover title lengths, list capacity, filter membership, editor bounds,
title offsets, route IDs and missing updates. The C# run also checks ten business properties.
The proofs check the annotated methods under their preconditions. HTTP, SQL transactions
and browser interactions are covered by `./test.sh --wasm TodoMvc` for both languages.

Try two simultaneous adds when 999 rows exist. Both clients can believe there is room.
The server checks the count inside the write transaction, so only one insert succeeds.
The other receives HTTP 409 and its input remains available.
