using System;
using System.Buffers;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace TodoMvc;

static class Page
{
    static readonly TodoViewModel s_model = new();
    static readonly char[] s_title = new char[Rules.MaxTitle];
    static readonly Arena s_render = Arena.Create(16 * 1024);
    static nint s_viewAt;

    public static void Main() { }

    [UnmanagedCallersOnly(EntryPoint = "todo_load")]
    static int Load() => s_model.Refresh() ? 1 : 0;

    [UnmanagedCallersOnly(EntryPoint = "todo_begin")]
    static void Begin(int row) => s_model.Begin(row);

    [UnmanagedCallersOnly(EntryPoint = "todo_cancel")]
    static void Cancel() => s_model.Cancel();

    [UnmanagedCallersOnly(EntryPoint = "todo_toggle")]
    static int Toggle(int row, int done) =>
        s_model.Toggle(row, done) ? 1 : 0;

    [UnmanagedCallersOnly(EntryPoint = "todo_delete")]
    static int Delete(int row) => s_model.Delete(row) ? 1 : 0;

    [UnmanagedCallersOnly(EntryPoint = "todo_clear")]
    static int Clear() => s_model.Clear() ? 1 : 0;

    // docs:change-export
    // Zero mode has no moving GC. Only the input buffer is writable by
    // the page. Pass -1 for a new task and the original row for an edit.
    [UnmanagedCallersOnly(EntryPoint = "todo_title")]
    static unsafe char* Title()
    {
        fixed (char* p = s_title) return p;
    }

    [UnmanagedCallersOnly(EntryPoint = "todo_limit")]
    static int Limit() => s_title.Length;

    [UnmanagedCallersOnly(EntryPoint = "todo_change")]
    static int Change(int length, int row)
    {
        if ((uint)length > s_title.Length) return 0;
        return s_model.Change(s_title.AsSpan(0, length), row) ? 1 : 0;
    }
    // docs:end

    // docs:view
    [UnmanagedCallersOnly(EntryPoint = "todo_view")]
    static int View(int tab)
    {
        if ((uint)tab > 2) return 0;
        // Allow one-time initialization on the first render.
        using var guard = s_viewAt == 0 ? default : Arena.GuardHeapAllocations();
        Arena.ObjectScope scope;
        unsafe
        {
            // SAFETY: the previous view has been consumed. The next
            // one stays valid through todo_view_at until the next reset.
            s_viewAt = 0;
            s_render.Reset();
            scope = s_render.AllocateObjectsHere();
        }
        using (scope)
        {
            var view = new ArrayBufferWriter<byte>(s_model.ViewCapacity);
            using var json = new Utf8JsonWriter(view);
            s_model.WriteView(json, tab);
            json.Flush();
            unsafe
            {
                fixed (byte* p = view.WrittenSpan) s_viewAt = (nint)p;
            }
            return view.WrittenCount;
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "todo_view_at")]
    static nint ViewAt() => s_viewAt;
    // docs:end
}
