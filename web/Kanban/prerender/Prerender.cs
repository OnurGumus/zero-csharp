// Writes the Kanban page with the board already in it, so the page shows
// the board before its module and Lit have loaded. A native program, run
// when the page is built: the same KanbanBoard.cs as the module, and
// KanbanHtml.cs, which writes the board as the page draws it.
//
//   Prerender WWWROOT OUT    reads WWWROOT/index.html and the components'
//                            styles, writes OUT/index.html
//
// build.sh runs it after ./build.sh --wasm Kanban; a ZeroCSharp.Sdk project
// runs it after its build (docs/platforms/web/keep-page-state-in-csharp.md).

using System;
using System.IO;
using System.Text;
using Kanban;

namespace KanbanPrerender;

public static class Program
{
    const string Board = "<kanban-board src=\"Kanban.wasm\">";

    // docs:prerender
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
    // docs:end
}
