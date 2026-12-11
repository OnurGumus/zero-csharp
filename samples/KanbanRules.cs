// Tests the Kanban page's C# as a plain program: web/Kanban/KanbanBoard.cs,
// the state and the rules, and KanbanHtml.cs, the board as the prerendered
// page shows it. The page's module (web/Kanban/Page.cs) runs the same code
// in a browser, where it is harder to test. build.sh compiles this file with
// those two.

using System;
using System.Buffers;
using System.Text;
using System.Text.Json;
using Kanban;

namespace KanbanRulesSample;

public static class Program
{
    static int s_failures;

    static void Check(string name, bool ok)
    {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name}");
        if (!ok)
            s_failures++;
    }

    // A column's titles, top to bottom, joined with " | ".
    static string Titles(KanbanBoard board, Column column)
    {
        var text = new StringBuilder();
        for (int i = 0; i < board.Count(column); i++)
        {
            if (i > 0)
                text.Append(" | ");
            text.Append(board.Title(board.CardAt(column, i)));
        }
        return text.ToString();
    }

    public static int Main()
    {
        var board = new KanbanBoard();

        Result added1 = board.Add("Plan", out int plan);
        Result added2 = board.Add("  Build  ", out int build);
        Result added3 = board.Add("Test", out int test);
        Check("a new card goes to the end of To do",
            added1 == Result.Ok && added2 == Result.Ok && added3 == Result.Ok
            && Titles(board, Column.Todo) == "Plan | Build | Test");
        Check("titles are trimmed", board.Title(build).SequenceEqual("Build"));
        Check("an empty title is refused",
            board.Add("   ", out int none) == Result.EmptyTitle && none == -1);
        Check("a title of 60 chars is fine, 61 is too long",
            board.Add(new string('x', 60), out int sixty) == Result.Ok
            && board.Add(new string('x', 61), out _) == Result.TitleTooLong);
        Check("remove", board.Remove(sixty) == Result.Ok
            && !board.Exists(sixty) && board.Count(Column.Todo) == 3);
        Check("a removed card can't be removed again",
            board.Remove(sixty) == Result.NoSuchCard);

        Check("move to the top of Doing",
            board.Move(build, Column.Doing, 0) == Result.Ok
            && Titles(board, Column.Todo) == "Plan | Test"
            && Titles(board, Column.Doing) == "Build");
        Check("a position past the end means the bottom",
            board.Move(plan, Column.Doing, 99) == Result.Ok
            && Titles(board, Column.Doing) == "Build | Plan");
        Check("a negative position means the top",
            board.Move(test, Column.Doing, -5) == Result.Ok
            && Titles(board, Column.Doing) == "Test | Build | Plan");
        board.Add("Docs", out int docs);
        Check("Doing takes three cards",
            board.Move(docs, Column.Doing, 0) == Result.DoingFull
            && board.ColumnOf(docs) == Column.Todo);
        Check("moving within a full Doing is fine",
            board.Move(plan, Column.Doing, 0) == Result.Ok
            && Titles(board, Column.Doing) == "Plan | Test | Build");
        board.DoingLimit = 4;
        Check("a higher limit lets it in",
            board.Move(docs, Column.Doing, 4) == Result.Ok
            && Titles(board, Column.Doing) == "Plan | Test | Build | Docs");
        Check("unknown cards and columns",
            board.Move(63, Column.Done, 0) == Result.NoSuchCard
            && board.Move(-1, Column.Done, 0) == Result.NoSuchCard
            && board.Move(plan, (Column)3, 0) == Result.NoSuchColumn);
        Check("rename", board.Rename(docs, "Write docs") == Result.Ok
            && Titles(board, Column.Doing) == "Plan | Test | Build | Write docs"
            && board.Rename(docs, "") == Result.EmptyTitle
            && board.Rename(63, "x") == Result.NoSuchCard);
        board.Move(plan, Column.Done, 0);

        // The page reads the board as JSON after every change.
        var output = new ArrayBufferWriter<byte>(16 * 1024);
        var json = new Utf8JsonWriter(output);
        board.Write(json);
        json.Flush();
        string text = Encoding.UTF8.GetString(output.WrittenSpan);
        Console.WriteLine(text);
        Check("the JSON lists every column in order", text ==
            "{\"doingLimit\":4,\"columns\":["
            + "{\"name\":\"todo\",\"cards\":[]},"
            + "{\"name\":\"doing\",\"cards\":[{\"id\":2,\"title\":\"Test\"},"
            + "{\"id\":1,\"title\":\"Build\"},{\"id\":3,\"title\":\"Write docs\"}]},"
            + "{\"name\":\"done\",\"cards\":[{\"id\":0,\"title\":\"Plan\"}]}]}");

        // Writing it again into the same buffer allocates nothing, so an open
        // page doesn't grow.
        long before = GC.GetTotalAllocatedBytes();
        for (int i = 0; i < 100; i++)
        {
            output.ResetWrittenCount();
            json.Reset(output);
            board.Write(json);
            json.Flush();
        }
        Check("writing the JSON again allocates nothing",
            GC.GetTotalAllocatedBytes() == before
            && output.WrittenCount == Encoding.UTF8.GetByteCount(text));
        before = GC.GetTotalAllocatedBytes();
        Result moved = board.Move(test, Column.Done, 0);
        Result renamed = board.Rename(test, "Tested");
        Check("moving and renaming allocate nothing",
            moved == Result.Ok && renamed == Result.Ok
            && GC.GetTotalAllocatedBytes() == before);

        // The board holds 64 cards; with every id taken, ids freed are
        // used again.
        var full = new KanbanBoard();
        int added = 0;
        while (full.Add("card", out _) == Result.Ok)
            added++;
        Check("64 cards fit, the 65th doesn't",
            added == KanbanBoard.MaxCards && full.Add("one more", out _) == Result.BoardFull);
        Check("a freed id is used again",
            full.Remove(10) == Result.Ok && full.Add("again", out int again) == Result.Ok
            && again == 10 && full.CardAt(Column.Todo, 63) == 10);
        Check("each result has a message",
            KanbanBoard.Describe(Result.DoingFull) == "Doing is full: finish a card first."
            && KanbanBoard.Describe(Result.Ok) == "");

        // The page prerendered with the starting board (KanbanHtml.cs), as
        // kanban.js draws it.
        var escaped = new StringBuilder();
        KanbanHtml.Escape(escaped, "<b> & \"x\"");
        Check("titles are escaped in the HTML",
            escaped.ToString() == "&lt;b&gt; &amp; &quot;x&quot;");
        var start = new KanbanBoard();
        start.AddStartingCards();
        var html = new StringBuilder();
        KanbanHtml.Write(html, start, "BOARD", "CARD");
        string page = html.ToString();
        Check("the prerendered board: a shadow root with the board's styles",
            page.StartsWith("<template shadowrootmode=\"open\"><style>BOARD")
            && page.EndsWith("</div></template>"));
        Check("its columns, with Doing's limit", page.Contains(
            "<section class=\"doing\"><h2>Doing <span class=\"count\">1 of 3"));
        Check("the starting cards, each in a shadow root of its own",
            page.Contains(">Ship it</span>") && page.Contains(">Draw it with Lit<")
            && page.Split("<kanban-card").Length == 4
            && page.Split("<style>CARD</style>").Length == 4);
        Check("no left arrow in To do, no right arrow in Done",
            page.Contains("Move left\" disabled>") && page.Contains("Move right\" disabled>"));

        Console.WriteLine();
        if (s_failures == 0)
            Console.WriteLine("All checks passed.");
        else
            Console.WriteLine($"{s_failures} checks failed.");
        return s_failures;
    }
}
