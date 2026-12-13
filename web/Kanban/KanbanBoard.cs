// The state and rules of a small Kanban board: three columns, cards with
// titles, and a limit on the cards in progress. Nothing here knows about a
// page or WebAssembly: Page.cs hands the page's requests to it, and
// samples/KanbanRules.cs tests it as a native program.

using System;
using System.Text.Json;

namespace Kanban;

public enum Column { Todo, Doing, Done }

// What an action did. The page shows Describe(result) for anything but Ok.
public enum Result
{
    Ok, EmptyTitle, TitleTooLong, BoardFull,
    NoSuchCard, NoSuchColumn, DoingFull,
}

// docs:board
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
    // docs:end

    public KanbanBoard() => _column.AsSpan().Fill(-1);

    // The cards a new board starts with. The page's module (Page.cs) and the
    // page it's prerendered into (prerender/Prerender.cs) both start here, so
    // the board drawn before the module loads is the board it has.
    public void AddStartingCards()
    {
        Add("Write the board's rules in C#", out int rules);
        Add("Draw it with Lit", out int lit);
        Add("Ship it", out _);
        Move(rules, Column.Done, 0);
        Move(lit, Column.Doing, 0);
    }

    public int Count(Column column) => _count[(int)column];

    public int CardAt(Column column, int index) =>
        _order[(int)column * MaxCards + index];

    public ReadOnlySpan<char> Title(int id) =>
        _titles.AsSpan(id * MaxTitle, _titleLength[id]);

    public bool Exists(int id) => (uint)id < MaxCards && _column[id] >= 0;

    public Column ColumnOf(int id) => (Column)_column[id];

    // docs:add
    // A new card at the end of To do.
    public Result Add(ReadOnlySpan<char> title, out int id)
    {
        id = -1;
        Result check = CheckTitle(ref title);
        if (check != Result.Ok)
            return check;
        int free = _column.AsSpan().IndexOf(-1);
        if (free < 0)
            return Result.BoardFull;
        id = free;
        SetTitle(id, title);
        Insert(id, Column.Todo, Count(Column.Todo));
        return Result.Ok;
    }
    // docs:end

    public Result Rename(int id, ReadOnlySpan<char> title)
    {
        if (!Exists(id))
            return Result.NoSuchCard;
        Result check = CheckTitle(ref title);
        if (check != Result.Ok)
            return check;
        SetTitle(id, title);
        return Result.Ok;
    }

    // docs:move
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
    // docs:end

    public Result Remove(int id)
    {
        if (!Exists(id))
            return Result.NoSuchCard;
        Take(id);
        _column[id] = -1;
        return Result.Ok;
    }

    // Format once so repeated rejections do not grow the module's heap.
    static readonly string s_titleTooLong = $"Titles are at most {MaxTitle} characters.";

    public static string Describe(Result result) => result switch
    {
        Result.Ok => "",
        Result.EmptyTitle => "A card needs a title.",
        Result.TitleTooLong => s_titleTooLong,
        Result.BoardFull => "The board is full: remove a card first.",
        Result.NoSuchCard => "That card is gone.",
        Result.NoSuchColumn => "There is no such column.",
        Result.DoingFull => "Doing is full: finish a card first.",
        _ => "Unknown result.",
    };

    // docs:json
    // The whole board, for the page to show:
    // {"doingLimit":3,"columns":[
    //   {"name":"todo","cards":[{"id":0,"title":"…"},…]},…]}
    public void Write(Utf8JsonWriter json)
    {
        json.WriteStartObject();
        json.WriteNumber("doingLimit", DoingLimit);
        json.WriteStartArray("columns");
        for (int c = 0; c < Columns; c++)
        {
            json.WriteStartObject();
            json.WriteString("name",
                c switch { 0 => "todo", 1 => "doing", _ => "done" });
            json.WriteStartArray("cards");
            for (int i = 0; i < _count[c]; i++)
            {
                int id = _order[c * MaxCards + i];
                json.WriteStartObject();
                json.WriteNumber("id", id);
                json.WriteString("title", Title(id));
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteEndObject();
        }
        json.WriteEndArray();
        json.WriteEndObject();
    }
    // docs:end

    // Trims the title and checks it isn't empty or too long.
    static Result CheckTitle(ref ReadOnlySpan<char> title)
    {
        title = title.Trim();
        if (title.IsEmpty)
            return Result.EmptyTitle;
        return title.Length > MaxTitle ? Result.TitleTooLong : Result.Ok;
    }

    void SetTitle(int id, ReadOnlySpan<char> title)
    {
        title.CopyTo(_titles.AsSpan(id * MaxTitle, MaxTitle));
        _titleLength[id] = title.Length;
    }

    void Insert(int id, Column column, int position)
    {
        Span<int> order = _order.AsSpan((int)column * MaxCards, MaxCards);
        int count = _count[(int)column];
        order[position..count].CopyTo(order[(position + 1)..]);
        order[position] = id;
        _count[(int)column] = count + 1;
        _column[id] = (int)column;
    }

    void Take(int id)
    {
        int column = _column[id];
        Span<int> order = _order.AsSpan(column * MaxCards, MaxCards);
        int count = _count[column];
        int at = order[..count].IndexOf(id);
        order[(at + 1)..count].CopyTo(order[at..]);
        _count[column] = count - 1;
    }
}
