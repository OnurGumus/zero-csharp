using TodoMvc;
using static TodoMvc.Rules;

static class TodoSpecs
{
    // Each projected row can advance either counter by at most one.
    // Both start at zero and stay within the list capacity.
    [Prove, NoAlloc]
    static bool TodoProjection(int read, int visible, int active,
        int filter, bool done)
    {
        Prove.Assume(read >= 0 && read < Rules.Capacity);
        Prove.Assume(visible >= 0 && visible <= read);
        Prove.Assume(active >= 0 && active <= read);
        Prove.Assume(filter >= 0 && filter <= 2);
        var counts = Rules.Project(filter, done, visible, active);
        int next = counts.Visible, remaining = counts.Active;
        bool match = filter == 0 || (filter == 1 && !done) ||
            (filter == 2 && done);
        return next == visible + (match ? 1 : 0) &&
            next <= read + 1 && next <= Rules.Capacity &&
            (next == visible || next - 1 <= read) &&
            remaining == active + (done ? 0 : 1) && remaining <= read + 1;
    }

    [Prove, NoAlloc]
    static bool TodoTitle(int length, bool editing)
    {
        var op = Rules.Title(length, editing);
        if (length < 0 || length > MaxTitle) return op == Operation.Reject;
        if (length == 0) return op == (editing ? Operation.Delete : Operation.Reject);
        return op == (editing ? Operation.Rename : Operation.Add);
    }

    // SQLite supplies a new positive ID. The length is measured after trimming.
    [Prove, NoAlloc]
    static bool TodoAdd(int count, int length, long id, string title)
    {
        Prove.Assume(count >= 0 && count <= Capacity && id > 0);
        int next = Rules.AppendCount(count, length);
        if (count == Capacity || length <= 0 || length > MaxTitle)
            return next == count;
        Item added = Rules.Create(id, title);
        return next == count + 1 && next <= Capacity && added.Id == id &&
            object.ReferenceEquals(added.Title, title) && !added.Done;
    }

    // Check an arbitrary existing row, including any non-target row.
    static bool Same(Item a, Item b) => a.Id == b.Id && a.Done == b.Done &&
        object.ReferenceEquals(a.Title, b.Title);

    [Prove, NoAlloc]
    static bool TodoRename(Item row, long target, string title)
    {
        Prove.Assume(row.Title is not null && row.Id > 0 && target > 0);
        var next = Rules.Apply(row, Operation.Rename, target, title, false);
        return next.Id == row.Id && next.Done == row.Done &&
            object.ReferenceEquals(next.Title, row.Id == target ? title : row.Title);
    }

    [Prove, NoAlloc]
    static bool TodoDelete(Item row, long target)
    {
        Prove.Assume(row.Title is not null && row.Id > 0 && target > 0);
        var next = Rules.Apply(row, Operation.Delete, target, row.Title, false);
        return row.Id == target ? next.Id == 0 : Same(next, row);
    }

    [Prove, NoAlloc]
    static bool TodoToggle(Item row, long target, bool requested)
    {
        Prove.Assume(row.Title is not null && row.Id > 0 && target > 0);
        var change = Rules.Completion(requested ? 1 : 0, false);
        var next = Rules.Apply(row, change.Op, target, row.Title, change.Done);
        var retry = Rules.Apply(next, change.Op, target, row.Title, change.Done);
        var back = Rules.Apply(next, change.Op, target, row.Title, row.Done);
        return change.Op == Operation.SetDone && next.Id == row.Id &&
            object.ReferenceEquals(next.Title, row.Title) &&
            next.Done == (row.Id == target ? requested : row.Done) &&
            Same(retry, next) && Same(back, row);
    }

    [Prove, NoAlloc]
    static bool TodoToggleAll(Item row, bool requested)
    {
        Prove.Assume(row.Title is not null && row.Id > 0);
        var change = Rules.Completion(requested ? 1 : 0, true);
        var next = Rules.Apply(row, change.Op, 0, row.Title, change.Done);
        return change.Op == Operation.SetAll && next.Id == row.Id &&
            object.ReferenceEquals(next.Title, row.Title) && next.Done == requested;
    }

    // Induction step over a prefix of the ordered list. Initially both
    // counts are zero. A survivor can only write at or before the read index.
    [Prove, NoAlloc]
    static bool TodoClearCompleted(Item row, int read, int completed)
    {
        Prove.Assume(row.Title is not null && row.Id > 0 && read >= 0 && read < Capacity);
        Prove.Assume(completed >= 0 && completed <= read);
        int kept = read - completed;
        var next = Rules.Apply(row, Operation.ClearCompleted, 0, row.Title, false);
        int count = Rules.Survivors(kept, next);
        int removed = completed + (row.Done ? 1 : 0);
        return count == read + 1 - removed && count >= 0 && count <= read + 1 &&
            (row.Done ? next.Id == 0 : Same(next, row));
    }

    [Prove, NoAlloc]
    static bool TodoRejected(Item row, int value, bool all, long target, string title)
    {
        Prove.Assume(row.Title is not null && row.Id > 0 && target > 0 && value != 0 && value != 1);
        var change = Rules.Completion(value, all);
        return change.Op == Operation.Reject &&
            Same(row, Rules.Apply(row, change.Op, all ? 0 : target, title, change.Done));
    }

    [Prove, NoAlloc]
    static bool TodoFilterPartition(bool done)
    {
        var active = Rules.Project(1, done, 0, 0);
        var completed = Rules.Project(2, done, 0, 0);
        return active.Visible + completed.Visible == 1 &&
            active.Visible == active.Active && active.Active == completed.Active;
    }
}
