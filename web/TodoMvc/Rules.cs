using System.Diagnostics.Contracts;

namespace TodoMvc;

// Compiled into the page, both servers and the DotNetProve assembly.
static class Rules
{
    public const int Capacity = 1000;
    public const int MaxTitle = 200;

    public enum Operation
    {
        Reject, Add, Rename, Delete, SetDone, SetAll, ClearCompleted
    }

    public readonly struct Item(long id, string title, bool done)
    {
        public readonly long Id = id;
        public readonly string Title = title;
        public readonly bool Done = done;
    }

    public readonly struct CompletionChange(Operation op, bool done)
    {
        public readonly Operation Op = op;
        public readonly bool Done = done;
    }

    public readonly struct Counts(int visible, int active)
    {
        public readonly int Visible = visible;
        public readonly int Active = active;
    }

    // docs:title-rule
    [Pure, NoAlloc]
    public static Operation Title(int trimmedLength, bool editing)
    {
        Contract.Ensures(Contract.Result<Operation>() ==
            (trimmedLength == 0 && editing ? Operation.Delete :
             trimmedLength < 1 || trimmedLength > MaxTitle ? Operation.Reject :
             editing ? Operation.Rename : Operation.Add));

        if (trimmedLength == 0 && editing) return Operation.Delete;
        if (trimmedLength <= 0 || trimmedLength > MaxTitle) return Operation.Reject;
        return editing ? Operation.Rename : Operation.Add;
    }
    // docs:end

    [Pure, NoAlloc]
    public static CompletionChange Completion(int value, bool all)
    {
        Contract.Ensures(Contract.Result<CompletionChange>().Op ==
            (value != 0 && value != 1 ? Operation.Reject :
             all ? Operation.SetAll : Operation.SetDone));
        Contract.Ensures(Contract.Result<CompletionChange>().Done == (value == 1));

        if ((uint)value > 1) return new(Operation.Reject, false);
        return new(all ? Operation.SetAll : Operation.SetDone, value == 1);
    }

    // The input count is the number of rows in the write transaction.
    [Pure, NoAlloc]
    public static int AppendCount(int count, int length)
    {
        Contract.Requires(count >= 0 && count <= Capacity);
        Contract.Ensures(Contract.Result<int>() <= Capacity);
        Contract.Ensures(Contract.Result<int>() ==
            (count < Capacity && length > 0 && length <= MaxTitle
                ? count + 1 : count));

        if ((uint)count >= Capacity || Title(length, false) != Operation.Add)
            return count;
        return count + 1;
    }

    [Pure, NoAlloc]
    public static Item Create(long id, string title)
    {
        Contract.Requires(id > 0);
        Contract.Ensures(Contract.Result<Item>().Id == id);
        Contract.Ensures(object.ReferenceEquals(Contract.Result<Item>().Title, title));
        Contract.Ensures(!Contract.Result<Item>().Done);

        return new(id, title, false);
    }

    // Only bulk operations use target zero. Returning ID zero removes
    // the row. An add or a rejected command leaves existing rows alone.
    [Pure, NoAlloc]
    public static Item Apply(Item row, Operation op, long target,
        string title, bool done)
    {
        Contract.Requires(row.Id > 0 && row.Title is not null && target >= 0);
        Contract.Ensures(Contract.Result<Item>().Id ==
            ((op == Operation.Delete && row.Id == target) ||
             (op == Operation.ClearCompleted && target == 0 && row.Done)
                ? 0 : row.Id));
        Contract.Ensures(Contract.Result<Item>().Id == 0 ||
            object.ReferenceEquals(Contract.Result<Item>().Title,
                op == Operation.Rename && row.Id == target ? title : row.Title));
        Contract.Ensures(Contract.Result<Item>().Id == 0 ||
            Contract.Result<Item>().Done ==
                ((op == Operation.SetDone && row.Id == target) ||
                 (op == Operation.SetAll && target == 0) ? done : row.Done));

        if (target == 0)
        {
            if (op == Operation.ClearCompleted && row.Done) return default;
            if (op == Operation.SetAll) return new Item(row.Id, row.Title, done);
        }
        else if (row.Id == target)
        {
            if (op == Operation.Delete) return default;
            if (op == Operation.Rename) return new Item(row.Id, title, row.Done);
            if (op == Operation.SetDone) return new Item(row.Id, row.Title, done);
        }
        return row;
    }

    // The server compacts its ordered snapshot in place.
    [Pure, NoAlloc]
    public static int Survivors(int kept, Item next)
    {
        Contract.Requires(kept >= 0 && kept < Capacity);
        Contract.Ensures(Contract.Result<int>() == kept + (next.Id == 0 ? 0 : 1));

        return next.Id == 0 ? kept : kept + 1;
    }

    // Filters are All, Active, Completed. Count every active row, even
    // when the projection omits it from the selected tab.
    [Pure, NoAlloc]
    public static Counts Project(
        int filter, bool done, int visible, int remaining)
    {
        Contract.Requires(filter >= 0 && filter <= 2);
        Contract.Requires(visible >= 0 && visible < Capacity);
        Contract.Requires(remaining >= 0 && remaining < Capacity);
        Contract.Ensures(Contract.Result<Counts>().Active == remaining + (done ? 0 : 1));
        Contract.Ensures(Contract.Result<Counts>().Visible == visible +
            (filter == 0 || (filter == 1 && !done) || (filter == 2 && done) ? 1 : 0));

        if (!done) remaining++;
        if (filter == 0 || filter == (done ? 2 : 1)) visible++;
        return new(visible, remaining);
    }
}
