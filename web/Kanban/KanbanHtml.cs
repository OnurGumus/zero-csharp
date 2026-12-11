// The board as HTML, for a page to show before its module and Lit have
// loaded: the markup kanban.js draws, with each shadow root written out as a
// <template shadowrootmode="open"> (declarative shadow DOM) and the
// components' styles in it. prerender/Prerender.cs puts it in the page;
// kanban.js keeps showing it until the module has given it a board, then
// draws its own. Change the two together.

using System;
using System.Text;

namespace Kanban;

public static class KanbanHtml
{
    // docs:html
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
    // docs:end

    static void WriteCard(StringBuilder html, KanbanBoard board, int id,
        int column, string cardStyles)
    {
        html.Append("<kanban-card style=\"view-transition-name: card-")
            .Append(id).Append("\"><template shadowrootmode=\"open\"><style>")
            .Append(cardStyles).Append("</style><article draggable=\"true\">")
            .Append("<span class=\"title\" title=\"Double-click to rename\">");
        Escape(html, board.Title(id));
        html.Append("</span><span class=\"actions\">")
            .Append("<button aria-label=\"Move left\"")
            .Append(column == 0 ? " disabled" : "").Append(">‹</button>")
            .Append("<button aria-label=\"Move right\"")
            .Append(column == 2 ? " disabled" : "").Append(">›</button>")
            .Append("<button aria-label=\"Remove\">×</button>")
            .Append("</span></article></template></kanban-card>");
    }

    // Text as HTML: a title may hold <, & and quotes.
    public static void Escape(StringBuilder html, ReadOnlySpan<char> text)
    {
        foreach (char ch in text)
        {
            switch (ch)
            {
                case '<': html.Append("&lt;"); break;
                case '>': html.Append("&gt;"); break;
                case '&': html.Append("&amp;"); break;
                case '"': html.Append("&quot;"); break;
                default: html.Append(ch); break;
            }
        }
    }

    static string Name(Column column) => column switch
    {
        Column.Todo => "todo", Column.Doing => "doing", _ => "done",
    };

    static string Heading(Column column) => column switch
    {
        Column.Todo => "To do", Column.Doing => "Doing", _ => "Done",
    };
}
