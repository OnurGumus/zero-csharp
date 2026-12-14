using System;
using System.Data;
using System.Data.Common;
using System.Runtime.InteropServices;
using static Microsoft.Data.Sqlite.Native;

namespace Microsoft.Data.Sqlite;

public sealed class SqliteException : DbException
{
    public int SqliteErrorCode { get; }
    internal SqliteException(int code, string message) : base(message) => SqliteErrorCode = code;
}

public sealed class SqliteConnection : DbConnection
{
    internal nint Db;
    internal bool Reading;
    // One reusable statement per connection. A generation, not a reference
    // to a short-lived command, identifies the owner of the slot.
    internal nint Statement;
    internal long Generation;

    public SqliteConnection(string connectionString) : base(connectionString) { }
    protected override DbCommand CreateDbCommand() => CreateCommand();
    public new SqliteCommand CreateCommand() => new SqliteCommand(this);

    protected override void OpenCore()
    {
        string source = ConnectionString.Trim();
        int equals = source.IndexOf('=');
        if (equals < 0 || source.Substring(0, equals).Trim().ToLowerInvariant() != "data source")
            throw new ArgumentException("Expected Data Source=filename.");
        string path = source.Substring(equals + 1).Trim().TrimEnd(';');
        if (path.IndexOf(';') >= 0 || path.Length == 0)
            throw new ArgumentException("Only Data Source is supported.");
        unsafe
        {
            // SAFETY: sqlite copies the filename. CloseCore owns even a failed handle.
            nint db = 0;
            fixed (byte* p = Utf8(path))
            {
                int rc = sqlite3_open_v2(p, &db, 2 | 4 | 0x40000, null); // read/write, create, private cache
                Db = db;
                Check(rc);
            }
        }
    }

    internal SqliteException Failure(int rc)
    {
        string message = Marshal.PtrToStringUTF8(sqlite3_errmsg(Db));
        if (sqlite3_get_autocommit(Db) != 0) TransactionEnded();
        return new SqliteException(rc, message);
    }

    internal void Check(int rc)
    {
        if (rc != 0) throw new SqliteException(rc, Marshal.PtrToStringUTF8(sqlite3_errmsg(Db)));
    }

    internal void ClearStatement()
    {
        if (Statement != 0) sqlite3_finalize(Statement);
        Statement = 0;
        Generation++;
    }

    protected override void CloseCore()
    {
        ClearStatement();
        if (Db != 0) sqlite3_close_v2(Db);
        Db = 0;
    }

    protected override IsolationLevel Normalize(IsolationLevel requested)
    {
        var level = SqliteIsolation.Effective(requested);
        if (level == IsolationLevel.Chaos) throw new ArgumentException("Unsupported SQLite isolation level.");
        return level;
    }

    protected override string BeginSql(IsolationLevel level) => "BEGIN IMMEDIATE";
    internal static byte[] Bytes(string text, bool allowNul = false) => Utf8(text, allowNul);
}

public sealed class SqliteCommand : DbCommand
{
    readonly SqliteConnection _db;
    long _generation = -1;
    string _sql;
    bool _prepared;

    internal SqliteCommand(SqliteConnection db) : base(db) => _db = db;

    protected override void PrepareCore()
    {
        _prepared = true;
        Compile();
    }

    void Compile()
    {
        if (_generation == _db.Generation && _sql == CommandText && _db.Statement != 0) return;
        _db.ClearStatement();
        byte[] sql = SqliteConnection.Bytes(CommandText);
        unsafe
        {
            // SAFETY: prepare copies the SQL and returns a tail inside sql.
            fixed (byte* p = sql)
            {
                byte* tail;
                nint statement;
                _db.Check(sqlite3_prepare_v2(_db.Db, p, sql.Length, &statement, &tail));
                if (statement == 0) throw new ArgumentException("Empty command.");
                if (!OnlyComments(new ReadOnlySpan<byte>(tail, (int)(p + sql.Length - 1 - tail))))
                {
                    sqlite3_finalize(statement);
                    throw new NotSupportedException("Use one SQL statement per command.");
                }
                _db.Statement = statement;
            }
        }
        _generation = _db.Generation;
        _sql = CommandText;
    }

    // SQL after the statement terminator can contain whitespace and
    // comments. Do not prepare another statement just to inspect it.
    static bool OnlyComments(ReadOnlySpan<byte> tail)
    {
        while (!tail.IsEmpty)
        {
            if (tail[0] is 9 or 10 or 12 or 13 or 32)
                tail = tail.Slice(1);
            else if (tail.StartsWith("--"u8))
            {
                int end = tail.IndexOf((byte)10);
                if (end < 0) return true;
                tail = tail.Slice(end + 1);
            }
            else if (tail.StartsWith("/*"u8))
            {
                tail = tail.Slice(2);
                int end = tail.IndexOf("*/"u8);
                if (end < 0) return true;
                tail = tail.Slice(end + 2);
            }
            else return false;
        }
        return true;
    }

    protected override DbDataReader ExecuteCore()
    {
        Compile();
        nint statement = _db.Statement;
        var cleanup = Catch.Defer(_db.ClearStatement);
        int count = sqlite3_bind_parameter_count(statement);
        if (Parameters.Count != count) throw new InvalidOperationException("Parameter count mismatch.");
        bool[] bound = new bool[count];
        for (int i = 0; i < count; i++)
        {
            DbParameter parameter = Parameters[i];
            int index;
            unsafe
            {
                // SAFETY: the name lives through the lookup.
                fixed (byte* name = SqliteConnection.Bytes(parameter.ParameterName))
                    index = sqlite3_bind_parameter_index(statement, name);
            }
            if (index == 0 || bound[index - 1])
                throw new InvalidOperationException("Unknown or duplicate parameter.");
            bound[index - 1] = true;
            _db.Check(Bind(statement, index, parameter.Value));
        }
        var reader = new SqliteDataReader(_db, _prepared);
        cleanup.Cancel();
        return reader;
    }

    static int Bind(nint statement, int index, object value)
    {
        if (value == DBNull.Value) return sqlite3_bind_null(statement, index);
        if (value is int i) return sqlite3_bind_int64(statement, index, i);
        if (value is long l) return sqlite3_bind_int64(statement, index, l);
        if (value is bool b) return sqlite3_bind_int64(statement, index, b ? 1 : 0);
        if (value is double d) return sqlite3_bind_double(statement, index, d);
        unsafe
        {
            // SAFETY: SQLITE_TRANSIENT (-1) copies before returning. A null
            // pointer would turn a zero-length blob into SQL NULL.
            if (value is byte[] blob)
            {
                if (blob.Length == 0) return sqlite3_bind_zeroblob(statement, index, 0);
                fixed (byte* p = blob)
                    return sqlite3_bind_blob(statement, index, p, blob.Length, -1);
            }
            if (value is string text)
            {
                byte[] bytes = SqliteConnection.Bytes(text, true);
                fixed (byte* p = bytes)
                    return sqlite3_bind_text(statement, index, p, bytes.Length - 1, -1);
            }
        }
        throw new NotSupportedException("Unsupported SQLite value. Use DBNull.Value for NULL.");
    }

    public override void Dispose()
    {
        if (_db.Generation == _generation && !_db.Reading) _db.ClearStatement();
    }
}

public sealed class SqliteDataReader : DbDataReader
{
    readonly SqliteConnection _db;
    readonly bool _prepared;
    readonly long _before;
    int _affected = -1;
    bool _first = true;
    internal SqliteDataReader(SqliteConnection db, bool prepared)
    {
        _db = db;
        _prepared = prepared;
        _before = sqlite3_total_changes64(db.Db);
        // Match ExecuteReader: even if the caller never reads a row,
        // a non-query must already have taken effect.
        HasRows = Step();
        // SQLite can recompile the statement during the first step.
        FieldCount = sqlite3_column_count(db.Statement);
        db.Reading = true;
    }

    public override int FieldCount { get; }
    public override bool HasRows { get; }
    protected override bool IsNull(int ordinal) => sqlite3_column_type(_db.Statement, ordinal) == 5;
    public override int RecordsAffected => _affected;

    protected override bool Next()
    {
        if (!_first) return Step();
        _first = false;
        return HasRows;
    }

    bool Step()
    {
        int rc = sqlite3_step(_db.Statement);
        if (rc == 100) return true; // SQLITE_ROW
        if (rc != 101)
        {
            var error = _db.Failure(rc);
            Dispose();
            throw error;
        }
        if (sqlite3_total_changes64(_db.Db) != _before)
            _affected = sqlite3_changes(_db.Db);
        else if (sqlite3_column_count(_db.Statement) == 0) _affected = 0;
        return false;
    }

    protected override void Release()
    {
        // A RETURNING write can still fail to commit after SQLITE_ROW.
        // Reset even before finalizing so both paths see that error.
        bool write = sqlite3_stmt_readonly(_db.Statement) == 0;
        int rc = sqlite3_reset(_db.Statement);
        _db.Reading = false;
        if (rc != 0)
        {
            var failure = _db.Failure(rc);
            _db.ClearStatement();
            throw failure;
        }
        if (_prepared) sqlite3_clear_bindings(_db.Statement);
        else _db.ClearStatement();
        if (write && _affected < 0)
            _affected = sqlite3_total_changes64(_db.Db) == _before
                ? 0 : sqlite3_changes(_db.Db);
    }

    protected override string Name(int ordinal) =>
        Marshal.PtrToStringUTF8(sqlite3_column_name(_db.Statement, ordinal));

    protected override int ResolveOrdinal(int match, bool ambiguous)
    {
        if (match < 0) throw new ArgumentOutOfRangeException("name");
        if (ambiguous) throw new InvalidOperationException("Ambiguous column name.");
        return match;
    }

    // SQLite performs its own conversions, including text to numbers.
    // IsDBNull also validates the current row and column before native access.
    nint NonNullStatement(int ordinal)
    {
        if (IsDBNull(ordinal)) throw new InvalidOperationException("Column is NULL.");
        return _db.Statement;
    }

    public override bool TryCopyUtf8(int ordinal, Span<byte> destination, out int byteCount) =>
        CopyColumn(ordinal, destination, true, out byteCount);

    public override bool TryCopyBytes(int ordinal, Span<byte> destination, out int byteCount) =>
        CopyColumn(ordinal, destination, false, out byteCount);

    bool CopyColumn(int ordinal, Span<byte> destination, bool text, out int byteCount)
    {
        if (IsDBNull(ordinal)) throw new InvalidCastException();
        nint stmt = _db.Statement;
        if (sqlite3_column_type(stmt, ordinal) != (text ? 3 : 4)) throw new InvalidCastException();
        nint data = text ? sqlite3_column_text(stmt, ordinal) : sqlite3_column_blob(stmt, ordinal);
        if (data == 0)
        {
            // Check before any other SQLite call. A failed conversion also
            // returns null, just like a valid zero-length blob.
            const int SqliteNoMem = 7;
            if (sqlite3_errcode(_db.Db) == SqliteNoMem) throw _db.Failure(SqliteNoMem);
            byteCount = 0;
            return true;
        }
        int size = sqlite3_column_bytes(stmt, ordinal);
        unsafe
        {
            // SAFETY: copy immediately, before another conversion or step.
            return CopyField(new ReadOnlySpan<byte>((void*)data, size), destination, out byteCount);
        }
    }

    public override long GetInt64(int ordinal) =>
        sqlite3_column_int64(NonNullStatement(ordinal), ordinal);
    public override double GetDouble(int ordinal) =>
        sqlite3_column_double(NonNullStatement(ordinal), ordinal);
    public override bool GetBoolean(int ordinal) => GetInt64(ordinal) != 0;
    public override string GetString(int ordinal)
    {
        nint stmt = NonNullStatement(ordinal);
        nint text = sqlite3_column_text(stmt, ordinal);
        return Marshal.PtrToStringUTF8(text, sqlite3_column_bytes(stmt, ordinal));
    }

    protected override object Value(int ordinal)
    {
        nint stmt = _db.Statement;
        switch (sqlite3_column_type(stmt, ordinal))
        {
            case 1: return sqlite3_column_int64(stmt, ordinal);
            case 2: return sqlite3_column_double(stmt, ordinal);
            case 3: return GetString(ordinal);
            case 4:
                nint blob = sqlite3_column_blob(stmt, ordinal);
                unsafe
                {
                    // SAFETY: copy before the next step invalidates SQLite storage.
                    return new ReadOnlySpan<byte>((void*)blob, sqlite3_column_bytes(stmt, ordinal)).ToArray();
                }
            default: return DBNull.Value;
        }
    }
}

internal static class Native
{
    const string Lib = "sqlite3";
    [DllImport(Lib)] internal static unsafe extern int sqlite3_open_v2(byte* path, nint* db, int flags, byte* vfs);
    [DllImport(Lib)] internal static safe extern int sqlite3_close_v2(nint db);
    [DllImport(Lib)] internal static safe extern int sqlite3_errcode(nint db);
    [DllImport(Lib)] internal static safe extern nint sqlite3_errmsg(nint db);
    [DllImport(Lib)] internal static unsafe extern int sqlite3_prepare_v2(nint db, byte* sql, int n, nint* stmt, byte** tail);
    [DllImport(Lib)] internal static safe extern int sqlite3_finalize(nint stmt);
    [DllImport(Lib)] internal static safe extern int sqlite3_reset(nint stmt);
    [DllImport(Lib)] internal static safe extern int sqlite3_clear_bindings(nint stmt);
    [DllImport(Lib)] internal static safe extern int sqlite3_stmt_readonly(nint stmt);
    [DllImport(Lib)] internal static safe extern int sqlite3_step(nint stmt);
    [DllImport(Lib)] internal static safe extern int sqlite3_bind_parameter_count(nint stmt);
    [DllImport(Lib)] internal static unsafe extern int sqlite3_bind_parameter_index(nint stmt, byte* name);
    [DllImport(Lib)] internal static safe extern int sqlite3_bind_null(nint stmt, int i);
    [DllImport(Lib)] internal static safe extern int sqlite3_bind_int64(nint stmt, int i, long value);
    [DllImport(Lib)] internal static safe extern int sqlite3_bind_double(nint stmt, int i, double value);
    [DllImport(Lib)] internal static safe extern int sqlite3_bind_zeroblob(nint stmt, int i, int length);
    [DllImport(Lib)] internal static unsafe extern int sqlite3_bind_blob(nint stmt, int i, byte* value, int n, nint copy);
    [DllImport(Lib)] internal static unsafe extern int sqlite3_bind_text(nint stmt, int i, byte* value, int n, nint copy);
    [DllImport(Lib)] internal static safe extern int sqlite3_column_count(nint stmt);
    [DllImport(Lib)] internal static safe extern nint sqlite3_column_name(nint stmt, int i);
    [DllImport(Lib)] internal static safe extern int sqlite3_column_type(nint stmt, int i);
    [DllImport(Lib)] internal static safe extern long sqlite3_column_int64(nint stmt, int i);
    [DllImport(Lib)] internal static safe extern double sqlite3_column_double(nint stmt, int i);
    [DllImport(Lib)] internal static safe extern nint sqlite3_column_text(nint stmt, int i);
    [DllImport(Lib)] internal static safe extern nint sqlite3_column_blob(nint stmt, int i);
    [DllImport(Lib)] internal static safe extern int sqlite3_column_bytes(nint stmt, int i);
    [DllImport(Lib)] internal static safe extern int sqlite3_get_autocommit(nint db);
    [DllImport(Lib)] internal static safe extern int sqlite3_changes(nint db);
    [DllImport(Lib)] internal static safe extern long sqlite3_total_changes64(nint db);
}
