---
title: Make web components
index: 1
---

# Make web components

A page that wants C# in the browser usually gets a whole runtime with it. Blazor WebAssembly ships
.NET's runtime, compiled to WebAssembly, and the framework's assemblies, to download and start
before anything shows (the `wasm-tools` workload compiles the app ahead of time, but still with the
runtime), and it puts a framework between the code and the DOM: using an ordinary custom element, an
attribute or a DOM event means going through its interop layer.

A zero-mode module is small enough to skip all that: tens of kilobytes, started in a few
milliseconds, and the page talks to it as to any other JavaScript module. That leaves two ways to
split the work between the page and the module.

```text
Lit for the view, C# for the state               web/Kanban, about 63 KB

  <kanban-board> (Lit) ── kanban_move(id, column, position) ──▶ KanbanBoard
  draws what it gets   ◀── the whole board, as JSON ─────────── cards, rules

Custom elements in C# or F#             samples/ZeroCounter.cs or .fs

  <zero-counter>       ── zero_connected, zero_event ─────────▶ Main and
  (zero-dom.js)        ◀── create, setText, listen, dispatch ── handlers
```

The first suits an app: a framework the page already uses draws the screens, and the state and the
rules that change it live in C#, where they can be tested as a plain program. The second suits a
small element that needs no framework at all. This page builds the first as a project from scratch,
then shows the second.

## Start a project

A page module is a `ZeroCSharp.Sdk` project with two settings and the page in a `wwwroot` folder
next to the project. This example builds the C# board. The [F# counter](#custom-elements-in-c-or-f)
uses the same settings but needs a newer SDK than 0.24.0 to export its callbacks.

```xml
<Project Sdk="ZeroCSharp.Sdk/0.24.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <ZeroTarget>wasm</ZeroTarget>
    <ZeroWasmModule>page</ZeroWasmModule>
  </PropertyGroup>
</Project>
```

```text
Kanban/
  Kanban.csproj
  KanbanBoard.cs          the state and the rules
  Page.cs                 Main and the functions the page calls
  wwwroot/
    index.html            the page
    kanban.js             its Lit components
    kanban-board.css      their styles
    kanban-card.css
    board.js              the module's functions, for kanban.js
```

`dotnet build` compiles the C# to `Kanban.wasm` and puts it, `zero-dom.js` (which loads it) and
everything in `wwwroot` together:

```text
bin/Debug/zero03/wasm/
  Kanban.wasm  zero-dom.js  index.html  kanban.js  kanban-board.css ...
```

That folder is the site. Browsers don't load a module from a `file:` URL, so serve it, with any web
server:

```bash
dotnet build
python3 -m http.server -d bin/Debug/zero03/wasm    # open http://localhost:8000
```

`dotnet run` doesn't run a page module; it says to serve the folder. Without `ZeroWasmModule`, the
project is a WASI program instead, which `dotnet run` runs with wasmtime.

`ZeroTarget=wasm` and `ZeroWasmModule` come with SDK 0.22.0. The first build downloads
NativeAOT-LLVM and the WASI SDK, and on a Mac it needs Docker
([Targets that download tools](../../get-started/install-with-dotnet.html#targets-that-download-tools)).

The repository has this project, ready to build: `web/Kanban`, with `KanbanBoard.cs`, `Page.cs` and
`wwwroot` as above, and the prerender of [the last step](#show-the-board-before-the-module-loads).
Copy them next to the `.csproj`.

## Lit for the view, C# for the state

[Lit](https://lit.dev) draws components from the data it's given and draws them again when the data
changes. That is all the board needs from the page: the cards, their order and what may happen to
them are C#, and after each change the page gets the whole board back and Lit draws it.

### The state and the rules

`KanbanBoard` holds three columns of cards and refuses what the board doesn't allow: an empty title,
one longer than 60 characters, a fourth card in Doing, a 65th card. A page stays open for hours and
has no collector, so every table is made once, at its full size:

<!-- sample: web/Kanban/KanbanBoard.cs board -->
```csharp
// Every table is made once, at its full size: an action allocates nothing,
// so a page can stay open all day without its memory growing.
public sealed class KanbanBoard
{
    public const int MaxCards = 64;
    public const int MaxTitle = 60;
    const int Columns = 3;

    // Card id -> its column (-1: a free id), its title's length, and its
    // title in MaxTitle chars of one table.
    readonly int[] _column = new int[MaxCards];
    readonly int[] _titleLength = new int[MaxCards];
    readonly char[] _titles = new char[MaxCards * MaxTitle];
    // Each column's card ids in order, in MaxCards ints of one table.
    readonly int[] _order = new int[Columns * MaxCards];
    readonly int[] _count = new int[Columns];

    public int DoingLimit { get; set; } = 3;
```

Each action checks first and changes the tables only when it's allowed, then says what happened:

<!-- sample: web/Kanban/KanbanBoard.cs move -->
```csharp
// The card to position (0: the top; past the end: the bottom) of column.
// Doing takes at most DoingLimit cards; moving within it is always fine.
public Result Move(int id, Column to, int position)
{
    if (!Exists(id))
        return Result.NoSuchCard;
    if ((uint)to >= Columns)
        return Result.NoSuchColumn;
    Column from = ColumnOf(id);
    bool entersDoing = to == Column.Doing && from != Column.Doing;
    if (entersDoing && Count(Column.Doing) >= DoingLimit)
        return Result.DoingFull;
    Take(id);
    Insert(id, to, Math.Clamp(position, 0, Count(to)));
    return Result.Ok;
}
```

Nothing in `KanbanBoard.cs` knows about the page. `samples/KanbanRules.cs` tests it as a plain
program, natively and on [.NET](../platforms/build-for-dotnet.html), including that moving, renaming and writing
the board allocate nothing.

### Across the boundary

The page calls the module's exports, and a WebAssembly function takes and returns only numbers.
Card ids, columns and positions are numbers already. Text goes through the module's memory, which
the page can read and write as an array:

```text
                    the module's memory
 board.js           ┌──────────────────────────────────────┐
 a title  ── writes ▶ s_input   256 chars (UTF-16)         │  kanban_add(length)
                    │                                      │
 the board ◀── reads  s_output  {"message":"","board":…}   │  kanban_snapshot()
                    └──────────────────────────────────────┘
```

Both buffers are made when the module starts, with the board:

<!-- sample: web/Kanban/Page.cs state -->
```csharp
// Made once, when the module starts. The page writes titles into s_input
// and reads the board's JSON from s_output, both in the module's memory.
static readonly KanbanBoard s_board = new KanbanBoard();
static readonly char[] s_input = new char[256];
static readonly ArrayBufferWriter<byte> s_output = new(16 * 1024);
static readonly Utf8JsonWriter s_json = new(s_output);
static Result s_last;
```

Each `[UnmanagedCallersOnly(EntryPoint = "...")]` method is an export of the module under that
name. The page writes a title into the input and passes its length:

<!-- sample: web/Kanban/Page.cs exports -->
```csharp
// Where the page writes a title (UTF-16), and how many chars fit.
[UnmanagedCallersOnly(EntryPoint = "kanban_input")]
static unsafe char* Input()
{
    fixed (char* p = s_input)
        return p;
}

[UnmanagedCallersOnly(EntryPoint = "kanban_input_size")]
static int InputSize() => s_input.Length;

// The page wrote length chars into the input first. Each action returns
// its Result; the next snapshot describes it.
[UnmanagedCallersOnly(EntryPoint = "kanban_add")]
static int Add(int length) => Done(Fits(length)
    ? s_board.Add(s_input.AsSpan(0, length), out _)
    : Result.TitleTooLong);

[UnmanagedCallersOnly(EntryPoint = "kanban_rename")]
static int Rename(int id, int length) => Done(Fits(length)
    ? s_board.Rename(id, s_input.AsSpan(0, length))
    : Result.TitleTooLong);

[UnmanagedCallersOnly(EntryPoint = "kanban_move")]
static int Move(int id, int column, int position) =>
    Done(s_board.Move(id, (Column)column, position));

[UnmanagedCallersOnly(EntryPoint = "kanban_remove")]
static int Remove(int id) => Done(s_board.Remove(id));
```

After each action the page asks for the board. `Utf8JsonWriter` writes it into the same buffer
every time, with the reason the last action was refused, if it was:

<!-- sample: web/Kanban/Page.cs snapshot -->
```csharp
// The board as UTF-8 JSON, with the last action's message: returns its
// length; kanban_snapshot_at says where it is.
[UnmanagedCallersOnly(EntryPoint = "kanban_snapshot")]
static int Snapshot()
{
    s_output.ResetWrittenCount();
    s_json.Reset(s_output);
    s_json.WriteStartObject();
    s_json.WriteString("message", KanbanBoard.Describe(s_last));
    s_json.WritePropertyName("board");
    s_board.Write(s_json);
    s_json.WriteEndObject();
    s_json.Flush();
    return s_output.WrittenCount;
}

[UnmanagedCallersOnly(EntryPoint = "kanban_snapshot_at")]
static unsafe byte* SnapshotAt()
{
    fixed (byte* p = s_output.WrittenSpan)
        return p;
}
```

`board.js` turns the exports into functions that take strings and return the board. `load` comes
from `zero-dom.js`: it fetches the module, gives it the little of WASI it uses and runs `Main`:

```js
import { load } from './zero-dom.js';

export async function openBoard(url = 'Kanban.wasm') {
  const m = await load(url);
  // A title into the module's input; returns its length.
  const write = title => {
    const input = new Uint16Array(
      m.memory.buffer, m.kanban_input(), m.kanban_input_size());
    const n = Math.min(title.length, input.length);
    for (let i = 0; i < n; i++) input[i] = title.charCodeAt(i);
    return title.length;
  };
  // The board, out of the module's output.
  const snapshot = () => {
    const length = m.kanban_snapshot();
    const bytes = new Uint8Array(
      m.memory.buffer, m.kanban_snapshot_at(), length);
    return JSON.parse(new TextDecoder().decode(bytes));
  };
  return {
    snapshot,
    add: title => (m.kanban_add(write(title)), snapshot()),
    move: (id, column, position) =>
      (m.kanban_move(id, column, position), snapshot()),
    // rename and remove: the same
  };
}
```

`tests/web-kanban.mjs` tests the module through `board.js` under Node, without a browser.

### The view

`<kanban-board>` keeps the last board the module returned as a reactive property. Every change goes
through one method, so the page never changes the board itself:

```js
change(f) {
  const next = f(this.board);   // C# changes the board and returns it
  this.state = next;            // Lit draws it
  return next;
}
```

```js
render() {
  const { message, board } = this.state;
  return html`
    <p class="message" role="status">${message}</p>
    ${board.columns.map((column, c) => html`
      <section @drop=${e => this.drop(e, c)}>
        ${column.cards.map(card => html`
          <kanban-card .card=${card} .column=${c}
            @move=${e => this.change(b => b.move(
              card.id, e.detail.column, e.detail.position))}
            @remove=${() => this.change(b => b.remove(card.id))}>
          </kanban-card>`)}
      </section>`)}`;
}
```

`<kanban-card>` only reports what the user did with its card, as events: the arrows, the remove
button, a rename. A refused change comes back as the same board with a message, which the page shows.

The cards move with a [view transition](https://developer.mozilla.org/docs/Web/API/View_Transition_API):
each `<kanban-card>` gets a `view-transition-name` from its card's id, and `change` runs the update
inside one. The names are in `<kanban-board>`'s shadow root, which a transition of the whole document
doesn't see, so the transition is started on the columns element (`element.startViewTransition`,
Chrome and Edge 147 on); other browsers show the change at once.

This sample loads Lit 3.3.3 from a CDN (`lit-core.min.js`). A project with a bundler can import
it from npm. Nothing on the C# side changes either way.

### Show the board before the module loads

So far the page arrives empty: the board appears once Lit has come from its CDN and the module has
been fetched, compiled and started. On a slow connection that is a blank space where the board will
be, and with JavaScript off it stays blank.

The board the page starts with is known when the page is built: `KanbanBoard` starts every board
with the same cards. So the same C# can write that board into the page beforehand. A small native
program does it when the page is built, with the module's own `KanbanBoard.cs`:

```text
dotnet build
  Kanban.csproj   ──▶ Kanban.wasm, zero-dom.js, wwwroot/ ──▶ bin/.../wasm/
  prerender/      ──▶ a native program, run once:
                      KanbanBoard + KanbanHtml ──▶ bin/.../wasm/index.html,
                                                   the board already in it
```

`KanbanHtml.cs` writes what `kanban.js` draws, with each shadow root written out as a
`<template shadowrootmode="open">` ([declarative shadow
DOM](https://developer.mozilla.org/docs/Web/HTML/Element/template#shadowrootmode)) and the
components' styles in it, which is why those are in `.css` files that Lit loads too:

<!-- sample: web/Kanban/KanbanHtml.cs html -->
```csharp
// What goes inside <kanban-board>: its shadow root, with a shadow root
// for each card.
public static void Write(StringBuilder html, KanbanBoard board,
    string boardStyles, string cardStyles)
{
    html.Append("<template shadowrootmode=\"open\"><style>")
        .Append(boardStyles).Append("</style>")
        .Append("<form><input name=\"title\" placeholder=\"A new card\"")
        .Append(" aria-label=\"New card's title\" autocomplete=\"off\">")
        .Append("<button>Add</button></form>")
        .Append("<p class=\"message\" role=\"status\"></p>")
        .Append("<div class=\"columns\">");
    for (int c = 0; c < 3; c++)
    {
        var column = (Column)c;
        html.Append("<section class=\"").Append(Name(column)).Append("\">")
            .Append("<h2>").Append(Heading(column))
            .Append(" <span class=\"count\">").Append(board.Count(column));
        if (column == Column.Doing)
            html.Append(" of ").Append(board.DoingLimit);
        html.Append("</span></h2>");
        for (int i = 0; i < board.Count(column); i++)
            WriteCard(html, board, board.CardAt(column, i), c, cardStyles);
        html.Append("</section>");
    }
    html.Append("</div></template>");
}
```

The program reads `wwwroot/index.html`, puts the board inside its `<kanban-board>` and writes the
page into the output folder:

<!-- sample: web/Kanban/prerender/Prerender.cs prerender -->
```csharp
public static int Main(string[] args)
{
    if (args.Length != 2)
    {
        Console.Error.WriteLine("usage: Prerender WWWROOT OUT");
        return 2;
    }
    string page = File.ReadAllText(Path.Combine(args[0], "index.html"));
    int at = page.IndexOf(Board, StringComparison.Ordinal);
    if (at < 0)
    {
        Console.Error.WriteLine($"no {Board} in {args[0]}/index.html");
        return 1;
    }
    at += Board.Length;

    var board = new KanbanBoard();
    board.AddStartingCards();
    var html = new StringBuilder();
    html.Append(page, 0, at);
    KanbanHtml.Write(html, board,
        File.ReadAllText(Path.Combine(args[0], "kanban-board.css")),
        File.ReadAllText(Path.Combine(args[0], "kanban-card.css")));
    html.Append(page, at, page.Length - at);
    File.WriteAllText(Path.Combine(args[1], "index.html"), html.ToString());
    return 0;
}
```

It is a project of its own, `prerender/Prerender.csproj`, built for the machine you build on:

```xml
<Project Sdk="ZeroCSharp.Sdk/0.24.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="../KanbanBoard.cs;../KanbanHtml.cs" />
  </ItemGroup>
</Project>
```

`Kanban.csproj` leaves its C# out and runs it once the page is in the output folder:

```xml
<ItemGroup>
  <Compile Remove="prerender/**" />
</ItemGroup>
<Target Name="Prerender" AfterTargets="ZeroWasmPage">
  <PropertyGroup>
    <PageFrom>$(MSBuildProjectDirectory)/wwwroot</PageFrom>
    <PageTo>$(TargetDir)wasm</PageTo>
  </PropertyGroup>
  <Exec Command="dotnet run --project prerender -- &quot;$(PageFrom)&quot; &quot;$(PageTo)&quot;" />
</Target>
```

In the browser, `kanban.js` finds each component's shadow root already there. Attaching a new one
would empty it, so Lit takes the root as it is and draws nothing until the module has given it a
board; the first real render then replaces the prerendered one, at the same size:

```js
createRenderRoot() {
  // Keep the initial nodes separate from any style nodes Lit installs.
  const initial = this.shadowRoot ? [...this.shadowRoot.childNodes] : [];
  this.shadowRoot?.replaceChildren();
  const root = super.createRenderRoot();
  if (initial.length) {
    this.prerendered = initial;
    root.prepend(...initial);
  }
  return root;
}
```

This isn't Lit's own server rendering, which writes markers into the HTML so the client can take it
over in place (hydration) and needs Node to render. Here Lit draws over the prerendered board
instead, and the markup is in two places, `KanbanHtml.cs` and `kanban.js`, which have to change
together. In return the board is C# all the way down: the same `KanbanBoard` writes the page, runs
in the browser and runs in `KanbanRules`. What's typed or clicked in the moment before the module
takes over is lost.

## Custom elements in C# or F#

`<zero-counter>` needs no framework: the module implements the element itself and changes its DOM
through a few imports, which `zero-dom.js` supplies. The page uses it as it uses any HTML element:

```html
<script type="module">
  import { load } from './zero-dom.js';
  await load('ZeroCounter.wasm');
</script>

<zero-counter start="10"></zero-counter>
```

The F# version uses the same HTML and JavaScript. SDK 0.24.0 builds the module but leaves
out the F# callbacks. [Run the counter test](#in-this-repository) to build with the SDK
from this repository. It compiles the F# assembly directly, so the page can call functions
marked `[<UnmanagedCallersOnly(EntryPoint = "...")>]`.

For your own F# project, copy `ZeroCounter.fsproj` and `nuget.config` from
`sdk/test/work/fswasmpage/` after the test runs. The project selects the local SDK version
and `nuget.config` points to the packages in `sdk/feed/`. Put
[`samples/ZeroCounter.fs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/ZeroCounter.fs)
next to the project and [`web/counter.html`](https://github.com/OnurGumus/zero-csharp/blob/master/web/counter.html)
in `wwwroot/`. The project includes the F# file explicitly.

```xml
<ItemGroup>
  <Compile Include="ZeroCounter.fs" />
</ItemGroup>
```

Run `dotnet build`, serve `bin/Debug/zero03/wasm/` and open `/counter.html`. The project name
matters here because the page loads `ZeroCounter.wasm`.

Use `open Web` in F# or `using Web;` in C# to call the [DOM methods](../../reference/dom.html)
in `lib/Dom.cs`. They pass UTF-16 strings directly from the module's memory.
`zero-dom.js` reads each string with one `TextDecoder` call. DOM
nodes cross as small integers, handles into a table in `zero-dom.js`. `[WasmImportLinkage]` makes a
`DllImport` an import of the module, with the library name as the module and `EntryPoint` as the
name; without it, a `DllImport` is a C function linked in at build time:

<!-- sample: lib/Dom.cs import -->
```csharp
// A function of the page's JavaScript: WasmImportLinkage makes it an
// import of the module ("zero-dom" "create") instead of a C function.
[DllImport("zero-dom", EntryPoint = "create"), WasmImportLinkage]
private static unsafe extern int CreateImport(int parent, char* tag, int size);
```

Each import has a method that takes a `string` or a span:

<!-- sample: lib/Dom.cs import-wrapper -->
```csharp
public static int Create(int parent, string tag)
{
    unsafe
    {
        // SAFETY: tag is pinned and read only during the call.
        fixed (char* t = tag)
            return CreateImport(parent, t, tag.Length);
    }
}
```

`Main` tells the page which elements the module implements. Defining `zero-counter` makes
`zero-dom.js` register a custom element class for it, whose lifecycle callbacks call the module:

<!-- sample: samples/ZeroCounter.cs main -->
```csharp
public static void Main()
{
    Dom.Define("zero-counter", KindCounter);
    Console.WriteLine("zero-counter defined");
}
```

<div class="fs-alt"></div>

<!-- sample: samples/ZeroCounter.fs main -->
```fsharp no-check reason="the SDK tests build the F# module and run it with zero-dom.js"
[<EntryPoint>]
let main _ =
    Dom.Define("zero-counter", 1)
    Console.WriteLine("zero-counter defined")
    0
```

When an element is put in the page, `zero_connected` gets the element and its shadow root, and builds
the contents. The counters live in a table of structs made once, so a click allocates nothing:

<!-- sample: samples/ZeroCounter.cs connected -->
```csharp
// An element of ours was put in the page. root: its shadow root.
[UnmanagedCallersOnly(EntryPoint = "zero_connected")]
static int Connected(int kind, int host, int root)
{
    int slot = 0;
    while (slot < MaxCounters && s_counters[slot].Live)
        slot++;
    if (slot == MaxCounters)
        return -1;

    ref Counter c = ref s_counters[slot];
    c.Live = true;
    c.Host = host;
    c.Value = Start(host);

    Dom.SetText(Dom.Create(root, "style"), Style);
    c.Minus = Dom.Create(root, "button");
    Dom.SetText(c.Minus, "−");
    Dom.SetAttribute(c.Minus, "aria-label", "decrement");
    c.Label = Dom.Create(root, "span");
    c.Plus = Dom.Create(root, "button");
    Dom.SetText(c.Plus, "+");
    Dom.SetAttribute(c.Plus, "aria-label", "increment");

    // Callback ids: the slot, and which button (sign in the low bit).
    Dom.Listen(c.Minus, "click", slot * 2);
    Dom.Listen(c.Plus, "click", slot * 2 + 1);
    Show(ref c);
    return slot;
}
```

<div class="fs-alt"></div>

<!-- sample: samples/ZeroCounter.fs connected -->
```fsharp no-check reason="the SDK tests build the F# module and run it with zero-dom.js"
[<UnmanagedCallersOnly(EntryPoint = "zero_connected")>]
let connected (_kind: int) (host: int) (root: int) =
    let mutable slot = 0
    while slot < counters.Length && counters[slot].Live do
        slot <- slot + 1
    if slot = counters.Length then -1
    else
        Dom.SetText(Dom.Create(root, "style"), style.AsSpan())
        button root "−" "decrement" (slot * 2)
        let label = Dom.Create(root, "span")
        button root "+" "increment" (slot * 2 + 1)
        counters[slot] <-
            { Host = host; Label = label; Value = start host; Live = true }
        show counters[slot]
        slot
```

A click calls `zero_event` with the number given to `listen`. The handler updates the label and sends
a real DOM event from the element, which the page can listen to as it does for any element:

<!-- sample: samples/ZeroCounter.cs event -->
```csharp
[UnmanagedCallersOnly(EntryPoint = "zero_event")]
static void Event(int callback)
{
    ref Counter c = ref s_counters[callback >> 1];
    c.Value += (callback & 1) != 0 ? 1 : -1;
    Show(ref c);
    // A real DOM event the page can listen to, like any element's.
    Dom.Dispatch(c.Host, "change", c.Value);
}
```

<div class="fs-alt"></div>

<!-- sample: samples/ZeroCounter.fs event -->
```fsharp no-check reason="the SDK tests build the F# module and run it with zero-dom.js"
[<UnmanagedCallersOnly(EntryPoint = "zero_event")>]
let onClick (callback: int) =
    let slot = callback >>> 1
    let delta = if callback &&& 1 = 0 then -1 else 1
    let counter = counters[slot]
    let next = { counter with Value = counter.Value + delta }
    counters[slot] <- next
    show next
    Dom.Dispatch(next.Host, "change", next.Value)
```

```js
document.addEventListener('change', e => console.log(e.target, e.detail));
```

When the element is removed, `zero_disconnected` frees its slot, and `zero-dom.js` empties its shadow
root and gives its node handles back.

## How a page module differs

A WASI program runs `Main` and exits, and its memory goes with it. A page's module has to stay:
`Main` sets things up, and after that the page calls the module for as long as it's open.
`ZeroWasmModule=page` builds it that way:

```text
WASI program                             page module (ZeroWasmModule=page)

  _start: Main, then exit                  _initialize: the C library
                                           zero_start:  Main
                                           your exports: the page calls these,
                                             any number of times
```

Startup and `Console` still use a little of WASI. `zero-dom.js` supplies that much, and
`Console.WriteLine` goes to the `log` function `load` is given (the browser console by default).

## In this repository

To build and test the F# counter with the SDK in this checkout, run the following commands
and open `http://localhost:8000/counter.html`. The test also runs the F# WASI examples with wasmtime.

```bash
sdk/test/run.sh fsharp_wasm
python3 -m http.server -d sdk/test/work/fswasmpage/bin/Debug/zero03/wasm
```

The repository builds the C# samples with `./build.sh` and the
[WebAssembly toolchain](build-for-webassembly.html), without the SDK:

```bash
./build.sh --wasm Kanban       # bin/wasm/Kanban/: module, zero-dom.js, page
python3 -m http.server -d bin/wasm/Kanban

./build.sh --wasm ZeroCounter  # bin/wasm/ZeroCounter.wasm
cp bin/wasm/ZeroCounter.wasm web/
python3 -m http.server -d web  # open http://localhost:8000/counter.html
```

A folder under `web/` is a page module: `build.sh` compiles its C# and copies its `wwwroot` next to
the module, as the SDK does, then builds and runs its `prerender` folder, if it has one. `./test.sh` runs `KanbanRules`, and `./test.sh --wasm` tests both
modules under Node: `tests/web-kanban.mjs` through `board.js`, and `tests/web-counter.mjs` with a
small fake DOM (attributes, clicks, events leaving the shadow root, elements removed and added
again, and elements added while the module is busy).

## What to watch out for

- **The module isn't re-entrant.** It has one shadow stack. While the module runs,
  `zero-dom.js` queues custom element lifecycle callbacks and handlers registered with
  `Dom.Listen`. An element removed before its queued connect runs is never connected.
  `Dom.Dispatch` runs the page's own event listeners synchronously. By default, `load`
  returns the raw exports, so if a listener needs to call one, defer the call with
  `queueMicrotask`. With the optional HTTP imports, the loader queues direct calls too.
- **Memory is yours to manage.** There is no collector in the page either. State that lives as long
  as the page belongs in tables made once, as in both samples, or in an arena that is reset. A value
  rebuilt on every change can move between two arenas with
  [`Arena.CopyOut`](../memory/run-dotnet-code-in-an-arena.html#a-value-that-changes-for-the-whole-run).
- **Views into the module's memory go stale.** A `Uint8Array` over `memory.buffer` stops working when
  the module's memory grows. Make a new one for each call, as `board.js` does.
- **No fibers, timers or tasks.** WebAssembly doesn't run fibers ([what's
  different](build-for-webassembly.html#whats-different)), so a handler runs to the end and returns.
- **No C of the project's own yet.** A page module can't have `ZeroNativeSource` items.
