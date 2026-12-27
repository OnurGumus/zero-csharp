// The Kanban board's module for its web page: the board (KanbanBoard.cs)
// and the exports the page calls. The page (wwwroot/) draws the board with
// Lit and asks this module to change it; after each change it reads the
// board back as JSON and draws it again. Build: ./build.sh --wasm Kanban,
// then serve bin/wasm/Kanban/ (python3 -m http.server -d bin/wasm/Kanban).
// The folder is also the layout of a ZeroCSharp.Sdk project
// (docs/platforms/web/keep-page-state-in-csharp.md).

using System;
using System.Buffers;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Kanban;

public static class Page
{
    // docs:state
    // Made once, when the module starts. The page writes titles into s_input
    // and reads the board's JSON from s_output, both in the module's memory.
    static readonly KanbanBoard s_board = new KanbanBoard();
    static readonly char[] s_input = new char[256];
    static readonly ArrayBufferWriter<byte> s_output = new(16 * 1024);
    static readonly Utf8JsonWriter s_json = new(s_output);
    static Result s_last;
    // docs:end

    // Runs once, from zero_start: a board to start with.
    public static void Main()
    {
        s_board.AddStartingCards();
        Console.WriteLine("kanban ready");
    }

    // Input and SnapshotAt return pointers beyond their fixed blocks. This
    // page module runs in zero mode, where no GC moves the buffers. Read the
    // output before the next Snapshot, which can overwrite or replace it.
    // docs:exports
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
    // docs:end

    // docs:snapshot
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
    // docs:end

    // A title longer than the input wasn't written whole: too long either way.
    static bool Fits(int length) => (uint)length <= (uint)s_input.Length;

    static int Done(Result result)
    {
        s_last = result;
        return (int)result;
    }
}
