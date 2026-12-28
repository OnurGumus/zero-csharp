---
title: Keep a page's state in C#
index: 3
---

# Keep a page's state in C#

A web app has two jobs. It draws the screen, and it decides what may happen. JavaScript
frameworks are good at the first. The second is ordinary code: data, rules and checks. You can
write that part in C#, test it like any other C# code, and let the page call it.

This page builds a small Kanban board that way. A Kanban board has cards in three columns: To
do, Doing and Done. A JavaScript library called [Lit](https://lit.dev) draws the cards and
notices when you drag one. C#, compiled to WebAssembly, holds the cards and decides whether a
card may move:

```text
 Lit, in the browser                                 C#, as WebAssembly

 you drag a card  ──▶ kanban_move(id, column, position) ──▶ checks the rules,
                                                            moves the card
 draws the board  ◀── the whole board, as JSON ◀──────────
```

You can use any other framework in place of Lit. The C# side doesn't know which one draws the
board.

For a single small element, such as a counter, you don't need a framework at all. [Make web
components](make-web-components.html) shows how to do everything in C# or F#.

The code here is C#. An F# project can export functions to the page in the same way.

## Get the example running

Make a folder `Kanban` with this project file, `Kanban.csproj`:

```xml
<Project Sdk="ZeroCSharp.Sdk/0.29.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <ZeroTarget>wasm</ZeroTarget>
    <ZeroWasmModule>page</ZeroWasmModule>
  </PropertyGroup>
</Project>
```

`ZeroTarget` compiles the program to WebAssembly. `ZeroWasmModule=page` keeps it loaded for as
long as the page is open, so that JavaScript can call it again and again. Both came with SDK
0.22.0.

Then copy these files from
[`web/Kanban`](https://github.com/OnurGumus/zero-csharp/tree/master/web/Kanban) on GitHub:

```text
Kanban/
  Kanban.csproj
  KanbanBoard.cs          the cards and the rules
  Page.cs                 Main and the functions that the page calls
  wwwroot/
    index.html            the page
    kanban.js             draws the board, with Lit
    kanban-board.css      styles
    kanban-card.css
    board.js              calls the C# functions, for kanban.js
```

Build it and serve the folder that the build makes:

```bash
dotnet build
python3 -m http.server -d bin/Debug/zero03/wasm
```

Open <http://localhost:8000>. Drag a card to another column, or use its arrows. Double-click a
title to change it. Then add a few cards, and try to put a fourth one into Doing. The board
refuses and shows the reason: `Doing is full: finish a card first.`

The build puts the module `Kanban.wasm`, the SDK's `zero-dom.js`, which loads it, and
everything from `wwwroot` into that one folder. You need a web server even on your own
computer, because browsers don't load a module from a file that you open directly.

The first build downloads two compilers. On a Mac, Docker has to be running ([Targets that
download tools](../build-for-another-target.html#targets-that-download-tools)).

<a id="the-state-and-the-rules"></a>

## Write the rules as ordinary C#

`KanbanBoard` holds the cards. It refuses what the board doesn't allow: an empty title, a title
longer than 60 characters, a fourth card in Doing, or a 65th card. Its data is in arrays that
are made once, at their full size:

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

That is not how you would usually write it. The usual way is a `Card` class and a `List<Card>`
for each column. The reason for the arrays is memory. No garbage collector runs in a zero-mode
program, so an object that you create for each action stays until the page is closed, and a
page can stay open all day. With these arrays, an action only changes numbers and characters
that are already there. The titles are in one long array of characters, in which card 0 has the
first 60 places, card 1 the next 60, and so on.

Each action checks first and changes something only if everything is allowed. Then it returns
what happened. This one moves a card:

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

Nothing in this class knows about web pages, so you can test it without a browser. The
repository's test,
[`KanbanRules.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/KanbanRules.cs),
is a normal console program that calls the same methods.

<a id="across-the-boundary"></a>

## Make functions that the page can call

JavaScript can call a C# method that has the attribute
`[UnmanagedCallersOnly(EntryPoint = "...")]`. The name in the attribute is the name that
JavaScript uses. Such a function is called an **export**.

Exports can take and return only numbers. That is enough for card ids, columns and positions,
but not for a title or for the whole board. Text goes another way. JavaScript can read and
write the module's memory, so both sides agree on two places in it. The page writes a title
into the first, and C# writes the board into the second:

```text
                    the module's memory
 board.js           ┌──────────────────────────────────────┐
 a title  ── writes ▶ s_input   256 chars (UTF-16)         │  kanban_add(length)
                    │                                      │
 the board ◀── reads  s_output  {"message":"","board":…}   │  kanban_snapshot()
                    └──────────────────────────────────────┘
```

Both places are made once, when the module starts:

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

These are the exports for the actions. `kanban_input` gives JavaScript the address of the first
place. After the page has written a title there, it calls `kanban_add` with the title's length:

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

`Fits` checks that the length isn't larger than the input buffer. `Done` remembers the result
of the action, so that the next answer can say why something was refused.

After each action the page asks for the board. This export writes it as JSON, always into the
same buffer, and returns its length. A second one returns its address:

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

The two methods that return an address use `unsafe`, because the compiler can't check what
JavaScript does with it. An address stays valid here because no garbage collector moves the
arrays. The page has to read the JSON before it asks for the next one, which overwrites it.

## Call them from JavaScript

`board.js` hides the addresses and lengths, so that the rest of the page works with strings and
objects. This is a shortened version of it:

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

`load` comes from `zero-dom.js`. It downloads the module, starts it, which runs `Main`, and
returns its exports.

Notice that both functions make a new `Uint16Array` or `Uint8Array` each time. These are views
of the module's memory, and an old view stops working when that memory grows.

<a id="the-view"></a>

## Draw the board

The board is now an ordinary JavaScript object, and drawing it is ordinary Lit code. Every
change goes through one method of the `<kanban-board>` component. The page never changes the
board itself:

```js
change(f) {
  const next = f(this.board);   // C# changes the board and returns it
  this.state = next;            // Lit draws it
  return next;
}
```

When `state` changes, Lit calls `render`. It goes through the columns and cards and connects
each card's events to `change`:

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

If C# refuses a change, it returns the same board with a message, and the page shows the
message. So the rules are in one place.

The example loads Lit 3.3.3 from a public server (a CDN). If your project has a bundler, import
Lit from npm instead. Nothing on the C# side changes.

### Animate the moves

The full `kanban.js` also lets a card slide to its new place, with the browser's [view
transitions](https://developer.mozilla.org/docs/Web/API/View_Transition_API). Each
`<kanban-card>` has a `view-transition-name` made from its card's id, so that the browser knows
which card is which before and after the change.

These names are inside the component's shadow root, a private part of the page that a
transition of the whole document doesn't see. So the transition is started on the element that
holds the columns, with `element.startViewTransition`. Chrome and Edge have this from version
147 on. Other browsers show the change at once, without the animation.

## What to watch out for

- **Don't call the module while it is already running.** Here that can't happen, because each
  call ends before the next one starts. It can happen when a module sends events to the page
  ([how to avoid it](make-web-components.html#dont-call-the-module-while-it-is-running)).
- **Objects made per call add up.** Use arrays made once, as here, or an arena ([Don't let
  memory grow](make-web-components.html#dont-let-memory-grow)).
- **The page starts empty.** The board appears only after Lit and the module have been
  downloaded. [Show the page before the module loads](#show-the-page-before-the-module-loads) puts the first
  board into the HTML when you build.

[Build a full-stack todo list](todomvc.html) is a larger example of the same design. It adds a
server and a database.

## Show the page before the module loads

A page that is drawn by WebAssembly or JavaScript starts empty. The browser first has to
download the module and the framework and start them. On a slow connection, the visitor looks
at a blank space until then. Without JavaScript, it stays blank.

If you know at build time what the page shows first, you can write it into the HTML beforehand.
This is called **prerendering**. The same C# class that runs in the browser can do it, so the
first view and the live one come from the same data.

This part adds prerendering to the Kanban board. That board always starts with the same three cards. After
this step, those cards are in `index.html` itself.

### How it fits into the build

A small console program writes the board as HTML. It is compiled for your own computer, not for
WebAssembly, and it runs once at the end of each build:

```text
dotnet build
  Kanban.csproj   ──▶ Kanban.wasm, zero-dom.js, wwwroot/ ──▶ bin/.../wasm/
  prerender/      ──▶ a native program, run once:
                      KanbanBoard + KanbanHtml ──▶ bin/.../wasm/index.html,
                                                   the board already in it
```

You need two more files from
[`web/Kanban`](https://github.com/OnurGumus/zero-csharp/tree/master/web/Kanban), and you write
one more project file:

```text
Kanban/
  Kanban.csproj                changed below
  KanbanHtml.cs                writes the board as HTML
  prerender/
    Prerender.csproj           new
    Prerender.cs               puts that HTML into the page
```

### Write the board as HTML

`KanbanHtml.cs` writes the same elements that Lit draws in the browser:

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

The first line of the output needs an explanation. Lit draws a component inside its **shadow
root**, a private part of the page with styles of its own. Normally only JavaScript can create
one. `<template shadowrootmode="open">` lets HTML do it, which browsers call [declarative
shadow DOM](https://developer.mozilla.org/docs/Web/HTML/Element/template#shadowrootmode). Each
card has a shadow root as well, which `WriteCard` writes in the same way.

The styles have to be inside too. That is why they are in `.css` files of their own, which both
Lit and this program read.

### Put it into the page

The program gets two folders as arguments: where the page is now, and where the finished one
goes. It finds the `<kanban-board>` element, writes the board after it, and saves the result:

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

This program makes many strings and frees none of them. That is fine here, because it runs once for each
build and then ends. In a server, the same code would need an
[object scope](../../memory/arenas/run-dotnet-code-in-an-arena.html) for each page.

`board.AddStartingCards()` is the method that the module's `Main` calls too. So the prerendered
board is the board that the module starts with.

`prerender/Prerender.csproj` compiles this file together with the two that it shares with the
page. It has no `ZeroTarget`, so the program is made for the computer that you build on:

```xml
<Project Sdk="ZeroCSharp.Sdk/0.29.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="../KanbanBoard.cs;../KanbanHtml.cs" />
  </ItemGroup>
</Project>
```

### Run it after every build

Add two things to `Kanban.csproj`, inside `<Project>`:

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

The first part keeps the program's code out of the WebAssembly module. Without it, the module
would contain two `Main` methods, because a project takes in every `.cs` file below its folder.

The second part runs the program. `ZeroWasmPage` is the step of the SDK that copies `wwwroot`
into the output folder. The program runs after it and replaces the copied `index.html`.

Build again and open `bin/Debug/zero03/wasm/index.html` in a text editor. The titles of the
three cards are in it.

### Keep it on the screen until the live board is ready

One problem is left. When a Lit component starts, it creates its shadow root, and that would
remove the prerendered board. The screen would be blank again until the module is ready.
`kanban.js` prevents this by keeping the elements that are already there:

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

The component then draws nothing until the module has given it a board. Its first real drawing
takes the place of the prerendered one. Both have the same size, so nothing jumps.

### Limits

- **The HTML is written in two places**, `KanbanHtml.cs` and `kanban.js`. When you change one,
  change the other.
- **Clicks and text in the first moment are lost.** Until the module takes over, the board can
  be seen but doesn't react.
- **This isn't Lit's own server rendering.** That one writes marks into the HTML, so that the
  browser can go on with the existing elements (hydration), and it needs Node to run. Here Lit
  draws the board anew, and everything that decides what is on it is C#.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

This section is for people working on zero-csharp itself, with a clone of the repository.

The repository builds the example with `./build.sh` and the [WebAssembly
toolchain](build-for-webassembly.html#get-the-toolchain), without the SDK:

```bash
./build.sh --wasm Kanban       # bin/wasm/Kanban/: module, zero-dom.js, page
python3 -m http.server -d bin/wasm/Kanban
```

A folder under `web/` is a page module: `build.sh` compiles its C# and copies its `wwwroot`
next to the module, as the SDK does, then builds and runs its `prerender` folder, if it has
one. The module is about 63 KB.

`./test.sh` runs `KanbanRules`, natively and on [.NET](../build-for-dotnet.html), and
it also checks that moving, renaming and writing the board allocate nothing. `./test.sh --wasm`
runs `tests/web-kanban.mjs`, which tests the module through `board.js` under Node.

This section is for people working on zero-csharp itself, with a clone of the repository.

`./build.sh --wasm Kanban` builds and runs the `prerender` folder of a page under `web/` by
itself. The `web_tutorial` test in `sdk/test/run.sh` builds the project of this page with the
SDK and checks that the starting cards are in the page.
