# TodoMvc

Run `dotnet run` here and open [the list](http://127.0.0.1:5080). The
native server serves the Lit page and the WebAssembly client. It stores
one shared list in `todos.db` in this directory. This local example has
no user accounts. Stop the server with Ctrl+C.

Use .NET SDK 11, Node.js 24 or newer with npm, SQLite 3.37 or newer
and a browser supporting WebAssembly JSPI and exception handling.
On Apple Silicon install Docker Desktop and Homebrew sqlite. On Linux
install libsqlite3-dev. The build restores the SDK tools and bundles Lit.

The rules file in this folder is shared by the page and both hosts.
The client sends HTTP requests and validates snapshots before replacing
the list. The server runs writes inside SQLite transactions. The Lit
component in `Client/app.js` handles input, filters and view transitions.

- Run `bash run.sh --reference` to use ASP.NET Core with the same database.
- Run `bash run.sh --test` to test both hosts with temporary databases and
  Chromium. Set `CHROMIUM` to use an existing executable.
- Run `bash prove.sh` to check contracts with DotNetProve. Use
  `--client` or `--server` for one project.
- In VS Code choose a native, .NET or browser launch profile and press F5.
