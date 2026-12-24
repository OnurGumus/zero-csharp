---
title: Show the page before the module loads
index: 5
---

# Show the page before the module loads

A page that is drawn by WebAssembly or JavaScript starts empty. The browser first has to
download the module and the framework and start them. On a slow connection, the visitor looks
at a blank space until then. Without JavaScript, it stays blank.

If you know at build time what the page shows first, you can write it into the HTML beforehand.
This is called **prerendering**. The same C# class that runs in the browser can do it, so the
first view and the live one come from the same data.

This page adds prerendering to the Kanban board from [Keep a page's state in
C#](keep-page-state-in-csharp.html). That board always starts with the same three cards. After
this step, those cards are in `index.html` itself.

## How it fits into the build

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

## Write the board as HTML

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

## Put it into the page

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
[object scope](../memory/run-dotnet-code-in-an-arena.html) for each page.

`board.AddStartingCards()` is the method that the module's `Main` calls too. So the prerendered
board is the board that the module starts with.

`prerender/Prerender.csproj` compiles this file together with the two that it shares with the
page. It has no `ZeroTarget`, so the program is made for the computer that you build on:

```xml
<Project Sdk="ZeroCSharp.Sdk/0.27.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="../KanbanBoard.cs;../KanbanHtml.cs" />
  </ItemGroup>
</Project>
```

## Run it after every build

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

## Keep it on the screen until the live board is ready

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

## Limits

- **The HTML is written in two places**, `KanbanHtml.cs` and `kanban.js`. When you change one,
  change the other.
- **Clicks and text in the first moment are lost.** Until the module takes over, the board can
  be seen but doesn't react.
- **This isn't Lit's own server rendering.** That one writes marks into the HTML, so that the
  browser can go on with the existing elements (hydration), and it needs Node to run. Here Lit
  draws the board anew, and everything that decides what is on it is C#.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of the repository.

`./build.sh --wasm Kanban` builds and runs the `prerender` folder of a page under `web/` by
itself. The `web_tutorial` test in `sdk/test/run.sh` builds the project of this page with the
SDK and checks that the starting cards are in the page.
