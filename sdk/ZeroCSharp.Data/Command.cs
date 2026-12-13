using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace System.Data.Common;

public sealed class DbParameter : IHasCollectionHome
{
    CollectionHome _home = CollectionHome.Here();
    void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);

    string _name;
    object _value;

    public string ParameterName
    {
        get => _name;
        set
        {
            using var home = _home.Enter();
            _name = home.Changed && value != null ? new string(value.AsSpan()) : value;
        }
    }

    public object Value
    {
        get => _value;
        set
        {
            using var home = _home.Enter();
            _value = home.Changed ? CopyValue(value) : value;
        }
    }

    // The boxed primitive itself can belong to the short-lived scope.
    static object CopyValue(object value) => value switch
    {
        null => null,
        DBNull => DBNull.Value,
        string text => new string(text.AsSpan()),
        byte[] bytes => bytes.AsSpan().ToArray(),
        int i => i,
        long l => l,
        double d => d,
        bool b => b,
        _ => throw new NotSupportedException("Unsupported parameter value.")
    };
}

public sealed class DbParameterCollection : IHasCollectionHome
{
    CollectionHome _home = CollectionHome.Here();
    void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);

    readonly List<DbParameter> _items = new();
    public int Count => _items.Count;
    public DbParameter this[int ordinal] => _items[ordinal];
    public void Clear() => _items.Clear();
    public DbParameter AddWithValue(object value) => AddWithValue("", value);
    public DbParameter AddWithValue(string name, object value)
    {
        DbParameter parameter;
        using (_home.Enter()) parameter = new DbParameter();
        // Set these back in the caller's scope so setters detect the change.
        parameter.ParameterName = name;
        parameter.Value = value;
        _items.Add(parameter);
        return parameter;
    }
}

public abstract class DbCommand : IDisposable, IHasCollectionHome
{
    CollectionHome _home = CollectionHome.Here();
    void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);
    string _text;

    public DbConnection Connection { get; }
    public DbTransaction Transaction { get; set; }
    public string CommandText
    {
        get => _text;
        set
        {
            using var home = _home.Enter();
            _text = home.Changed && value != null ? new string(value.AsSpan()) : value;
        }
    }
    public DbParameterCollection Parameters { get; } = new();

    protected DbCommand(DbConnection connection) => Connection = connection;
    protected abstract DbDataReader ExecuteCore();
    protected abstract void PrepareCore();

    void Enter()
    {
        if (string.IsNullOrWhiteSpace(CommandText))
            throw new InvalidOperationException("CommandText is required.");
        Connection.Enter(Transaction);
    }

    public void Prepare()
    {
        Enter();
        Exception error = Catch.Run(PrepareCore);
        Connection.Leave();
        if (error != null) throw error;
    }

    public DbDataReader ExecuteReader() => Run(null);

    DbDataReader Run(PendingReader pending)
    {
        Enter();
        Exception error = Catch.Run(ExecuteCore, out DbDataReader reader);
        Connection.Leave();
        if (error != null) throw error;
        if (pending == null) reader.Attach(Connection);
        else
        {
            pending.Reader = reader;
            reader.Attach(Connection, pending.Ticket);
        }
        return reader;
    }

    public int ExecuteNonQuery()
    {
        using var reader = ExecuteReader();
        while (reader.Read()) { }
        reader.Close();
        return reader.RecordsAffected;
    }

    public object ExecuteScalar()
    {
        // A failed conversion jumps past using in zero mode. The reader's
        // registration belongs to the calling recovery scope.
        using var reader = ExecuteReader();
        return reader.Read() && reader.FieldCount != 0 ? reader.GetValue(0) : null;
    }

    // Register on the caller's recovery scope, not the Task.Run fiber:
    // a throw after await must still release the result.
    sealed class PendingReader
    {
        internal Catch.Deferred Ticket;
        internal DbDataReader Reader;
        internal void Close() => Reader?.Dispose();
    }

    public Task<DbDataReader> ExecuteReaderAsync()
    {
        var pending = new PendingReader();
        Catch.TryDefer(pending.Close, out pending.Ticket);
        return Task.Run(() => Run(pending));
    }

    public Task<int> ExecuteNonQueryAsync() => Task.Run(ExecuteNonQuery);
    public Task<object> ExecuteScalarAsync() => Task.Run(ExecuteScalar);
    public virtual void Dispose() { }
}

public abstract class DbDataReader : IDisposable
{
    DbConnection _owner;
    Catch.Deferred _cleanup;
    bool _row, _done;
    public bool IsClosed => _owner == null;
    public abstract int FieldCount { get; }
    public abstract bool HasRows { get; }
    public abstract int RecordsAffected { get; }
    protected abstract bool Next();
    protected abstract void Release();
    protected abstract object Value(int ordinal);
    protected abstract string Name(int ordinal);

    internal void Attach(DbConnection owner)
    {
        Catch.TryDefer(Dispose, out var ticket);
        Attach(owner, ticket);
    }

    internal void Attach(DbConnection owner, Catch.Deferred ticket)
    {
        _owner = owner;
        owner.Reader = this;
        _cleanup = ticket;
    }

    public bool Read()
    {
        if (IsClosed) throw new InvalidOperationException("Reader closed.");
        if (_done) return false;
        _row = false;
        _row = Next();
        _done = !_row;
        return _row;
    }

    public Task<bool> ReadAsync() => Task.FromResult(Read());

    void CheckColumn(int ordinal)
    {
        if (IsClosed) throw new InvalidOperationException("Reader closed.");
        if (!DatabaseBounds.ValidColumn(ordinal, FieldCount)) throw new IndexOutOfRangeException();
    }

    public string GetName(int ordinal)
    {
        CheckColumn(ordinal);
        return Name(ordinal);
    }

    public int GetOrdinal(string name)
    {
        for (int i = 0; i < FieldCount; i++)
            if (GetName(i) == name) return i;
        throw new IndexOutOfRangeException();
    }

    public object GetValue(int ordinal)
    {
        CheckColumn(ordinal);
        if (!_row) throw new InvalidOperationException("No current row.");
        return Value(ordinal);
    }

    public object this[int ordinal] => GetValue(ordinal);
    public object this[string name] => GetValue(GetOrdinal(name));
    protected abstract bool IsNull(int ordinal);
    public bool IsDBNull(int ordinal)
    {
        CheckColumn(ordinal);
        if (!_row) throw new InvalidOperationException("No current row.");
        return IsNull(ordinal);
    }
    public T GetFieldValue<T>(int ordinal) => (T)GetValue(ordinal);
    public string GetString(int ordinal) => (string)GetValue(ordinal);
    public long GetInt64(int ordinal)
    {
        object value = GetValue(ordinal);
        if (value is int i) return i;
        if (value is short s) return s;
        return (long)value;
    }
    public int GetInt32(int ordinal) => checked((int)GetInt64(ordinal));
    public double GetDouble(int ordinal) => (double)GetValue(ordinal);
    public bool GetBoolean(int ordinal)
    {
        object value = GetValue(ordinal);
        return value is bool b ? b : (long)value != 0;
    }

    public void Close() => Dispose();
    public void Dispose()
    {
        if (IsClosed) return;
        // Completing a pending write can fail. It must not leave the
        // connection holding a reader whose statement has been released.
        _owner.Reader = null;
        _owner = null;
        _cleanup.Cancel();
        Release();
    }
}
