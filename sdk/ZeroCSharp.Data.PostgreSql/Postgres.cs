using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Runtime.InteropServices;
using static Npgsql.Native;

namespace Npgsql;

public class NpgsqlException : DbException
{
    internal NpgsqlException(string message) : base(message) { }
}

public sealed class PostgresException : NpgsqlException
{
    public string SqlState { get; }
    internal PostgresException(string message, string state) : base(message) => SqlState = state;
}

public sealed class NpgsqlConnection : DbConnection
{
    internal nint Db;
    internal long Generation;
    public NpgsqlConnection(string connectionString) : base(connectionString) { }
    protected override DbCommand CreateDbCommand() => CreateCommand();
    public new NpgsqlCommand CreateCommand() => new NpgsqlCommand(this);
    protected override bool RequireTransaction => false;

    protected override IsolationLevel Normalize(IsolationLevel requested)
    {
        var level = PgIsolation.Effective(requested);
        if (level == IsolationLevel.Chaos) throw new NotSupportedException("Unsupported PostgreSQL isolation level.");
        return level;
    }

    protected override string BeginSql(IsolationLevel level) => level switch
    {
        IsolationLevel.ReadUncommitted => "BEGIN ISOLATION LEVEL READ UNCOMMITTED",
        IsolationLevel.ReadCommitted => "BEGIN ISOLATION LEVEL READ COMMITTED",
        IsolationLevel.RepeatableRead or IsolationLevel.Snapshot => "BEGIN ISOLATION LEVEL REPEATABLE READ",
        IsolationLevel.Serializable => "BEGIN ISOLATION LEVEL SERIALIZABLE",
        _ => throw new NotSupportedException()
    };

    static string Option(string name) => name.ToLowerInvariant() switch
    {
        "host" => "host",
        "port" => "port",
        "database" => "dbname",
        "username" or "user id" => "user",
        "password" => "password",
        "ssl mode" => "sslmode",
        "root certificate" => "sslrootcert",
        "application name" => "application_name",
        _ => throw new ArgumentException("Unknown connection option.")
    };

    protected override void OpenCore()
    {
        // PQconnectStartParams takes values separately. Never interpolate
        // connection options into a libpq string or expand dbname as a URI.
        string[] items = ConnectionString.Split(';', StringSplitOptions.RemoveEmptyEntries);
        nint[] keys = new nint[items.Length + 2];
        nint[] values = new nint[items.Length + 2];
        for (int i = 0; i < items.Length; i++)
        {
            int equals = items[i].IndexOf('=');
            if (equals < 1) throw new ArgumentException("Expected key=value.");
            string key = Option(items[i].Substring(0, equals).Trim());
            string value = items[i].Substring(equals + 1).Trim();
            if (key == "sslmode")
                value = value.ToLowerInvariant().Replace("verifyfull", "verify-full").Replace("verifyca", "verify-ca");
            keys[i] = CString(key);
            values[i] = CString(value);
        }
        keys[items.Length] = CString("client_encoding");
        values[items.Length] = CString("UTF8");
        unsafe
        {
            // SAFETY: both arrays end in a null pointer. libpq copies the options.
            fixed (nint* k = keys, v = values) Db = PQconnectStartParams(k, v, 0);
        }
        if (Db == 0) throw new OutOfMemoryException();
        long start = Clock.Monotonic;
        while (true)
        {
            int status = PQconnectPoll(Db);
            if (status == 3) break;
            if (status == 0) throw Error();
            Wait(start);
        }
        if (PQsetnonblocking(Db, 1) != 0) throw Error();
    }

    internal static nint CString(string value)
    {
        unsafe
        {
            // SAFETY: this package is zero03-only. Zero objects do not move
            // and the caller's arena stays alive through the libpq call.
            fixed (byte* p = Utf8(value)) return (nint)p;
        }
    }

    protected override void CloseCore()
    {
        Generation++;
        if (Db != 0) PQfinish(Db);
        Db = 0;
    }

    internal NpgsqlException Error() => new NpgsqlException(Marshal.PtrToStringUTF8(PQerrorMessage(Db)));

    static void Wait(long start)
    {
        if (Clock.Monotonic - start > 30_000_000_000L) throw new TimeoutException("PostgreSQL timeout.");
        Fiber.Sleep(1);
    }

    // Extended query protocol yields one result, then a null terminator.
    // Leave the connection usable after SQL errors. Drop it on a timeout,
    // COPY or transport error, when a clean protocol boundary isn't known.
    internal nint Receive(int sent)
    {
        if (sent == 0)
        {
            var error = Error();
            if (PQstatus(Db) != 0) BreakConnection();
            throw error;
        }
        var broken = Catch.Defer(BreakConnection);
        long start = Clock.Monotonic;
        int flush;
        while ((flush = PQflush(Db)) != 0)
        {
            if (flush < 0 || PQconsumeInput(Db) == 0) throw Error();
            Wait(start);
        }
        nint result = Take(start);
        if (result == 0) throw Error();
        var clear = Catch.Defer(() => PQclear(result));
        int status = PQresultStatus(result);
        if (status == 3 || status == 4 || status == 8)
            throw new NotSupportedException("COPY is not supported.");
        nint extra = Take(start);
        if (extra != 0)
        {
            PQclear(extra);
            throw new NotSupportedException("Expected one result.");
        }
        // A transport failure can also arrive as a fatal PGresult.
        // Do not return a dead session to the caller as an open one.
        if (PQstatus(Db) != 0) throw Error();
        broken.Cancel();
        if (status != 1 && status != 2)
        {
            if (PQtransactionStatus(Db) == 0) TransactionEnded();
            throw new PostgresException(Marshal.PtrToStringUTF8(PQresultErrorMessage(result)),
                Marshal.PtrToStringUTF8(PQresultErrorField(result, 'C')));
        }
        clear.Cancel();
        return result;
    }

    nint Take(long start)
    {
        while (PQisBusy(Db) != 0)
        {
            if (PQconsumeInput(Db) == 0) throw Error();
            if (PQisBusy(Db) != 0) Wait(start);
        }
        return PQgetResult(Db);
    }
}

public sealed class NpgsqlCommand : DbCommand
{
    readonly NpgsqlConnection _db;
    long _generation = -1;
    string _sql;
    // A re-prepare may run inside a temporary request scope. List grows
    // its backing storage in the allocator where the command was made.
    readonly List<uint> _preparedTypes = new();
    bool _prepared;

    internal NpgsqlCommand(NpgsqlConnection db) : base(db) => _db = db;

    static string Encode(object value)
    {
        if (value is string text) return text;
        if (value is int i) return i.ToString(CultureInfo.InvariantCulture);
        if (value is long l) return l.ToString(CultureInfo.InvariantCulture);
        if (value is bool b) return b ? "true" : "false";
        if (value is double d) return d.ToString("R", CultureInfo.InvariantCulture);
        if (value is byte[] bytes) return "\\x" + Convert.ToHexString(bytes);
        throw new NotSupportedException("Unsupported PostgreSQL value. Use DBNull.Value for NULL.");
    }

    // Pass PostgreSQL's built-in type OIDs even for SELECT $1 where
    // there is no destination column to infer the parameter type from.
    uint[] Types()
    {
        if (Parameters.Count > 65535) throw new ArgumentOutOfRangeException(nameof(Parameters));
        uint[] types = new uint[Parameters.Count];
        for (int i = 0; i < types.Length; i++)
        {
            if (!string.IsNullOrEmpty(Parameters[i].ParameterName))
                throw new NotSupportedException("Use positional $1, $2 placeholders and AddWithValue(value).");
            object value = Parameters[i].Value;
            types[i] = value switch
            {
                bool => 16u, byte[] => 17u, long => 20u, int => 23u, string => 25u,
                double => 701u, DBNull => 0u,
                _ => throw new NotSupportedException("Unsupported PostgreSQL parameter.")
            };
        }
        return types;
    }

    protected override void PrepareCore() => Prepare(Types());

    void Prepare(uint[] types)
    {
        _db.Generation++;
        int sent;
        unsafe
        {
            // SAFETY: the type vector lives through the send.
            fixed (uint* t = types)
                sent = PQsendPrepare(_db.Db, NpgsqlConnection.CString(""),
                    NpgsqlConnection.CString(CommandText), types.Length, (nint)t);
        }
        PQclear(_db.Receive(sent));
        _preparedTypes.Clear();
        foreach (uint type in types) _preparedTypes.Add(type);
        _sql = CommandText;
        _generation = _db.Generation;
        _prepared = true;
    }

    protected override DbDataReader ExecuteCore()
    {
        uint[] types = Types();
        nint[] values = new nint[types.Length];
        for (int i = 0; i < values.Length; i++)
        {
            object value = Parameters[i].Value;
            if (value != DBNull.Value) values[i] = NpgsqlConnection.CString(Encode(value));
        }
        if (!_prepared) _db.Generation++;
        else if (_generation != _db.Generation || _sql != CommandText ||
                 !types.AsSpan().SequenceEqual(CollectionsMarshal.AsSpan(_preparedTypes))) Prepare(types);
        int sent;
        unsafe
        {
            // SAFETY: null lengths and formats select NUL-terminated text.
            // libpq consumes the parameter vectors before the send returns.
            fixed (nint* p = values)
            fixed (uint* t = types)
                sent = _prepared
                    ? PQsendQueryPrepared(_db.Db, NpgsqlConnection.CString(""), values.Length, p, 0, 0, 0)
                    : PQsendQueryParams(_db.Db, NpgsqlConnection.CString(CommandText), values.Length,
                        (nint)t, p, 0, 0, 0);
        }
        nint result = _db.Receive(sent);
        var clear = Catch.Defer(() => PQclear(result));
        var reader = new NpgsqlDataReader(result);
        clear.Cancel();
        return reader;
    }
}

public sealed class NpgsqlDataReader : DbDataReader
{
    readonly nint _result;
    readonly int _rows;
    readonly int _affected;
    int _row = -1;
    internal NpgsqlDataReader(nint result)
    {
        _result = result;
        FieldCount = PQnfields(result);
        _rows = PQntuples(result);
        string count = Marshal.PtrToStringUTF8(PQcmdTuples(result));
        // RETURNING produces columns just like SELECT. Only the command
        // tag distinguishes returned writes from ordinary result sets.
        string tag = Marshal.PtrToStringUTF8(PQcmdStatus(result));
        _affected = count.Length == 0 || tag.StartsWith("SELECT ", StringComparison.Ordinal)
            ? -1 : int.Parse(count, CultureInfo.InvariantCulture);
    }

    public override int FieldCount { get; }
    public override bool HasRows => _rows != 0;
    protected override bool IsNull(int ordinal) => PQgetisnull(_result, _row, ordinal) != 0;
    public override int RecordsAffected =>
        _rows == 0 || _row >= _rows || IsClosed ? _affected : -1;
    protected override bool Next() => ++_row < _rows;
    protected override void Release() => PQclear(_result);
    protected override string Name(int ordinal) => Marshal.PtrToStringUTF8(PQfname(_result, ordinal));

    ReadOnlySpan<byte> Field(int ordinal, out uint type)
    {
        if (IsDBNull(ordinal)) throw new InvalidCastException();
        type = PQftype(_result, ordinal);
        unsafe
        {
            // SAFETY: libpq owns this storage until PQclear. Only synchronous
            // getters use the span and none return it to the caller.
            return new ReadOnlySpan<byte>((void*)PQgetvalue(_result, _row, ordinal),
                PQgetlength(_result, _row, ordinal));
        }
    }

    public override bool TryCopyUtf8(int ordinal, Span<byte> destination, out int byteCount)
    {
        var field = Field(ordinal, out uint type);
        // text, varchar, bpchar and name
        if (type is not (25 or 1043 or 1042 or 19)) throw new InvalidCastException();
        return CopyField(field, destination, out byteCount);
    }

    static int HexDigit(byte c)
    {
        if (c >= '0' && c <= '9') return c - '0';
        if (c >= 'a' && c <= 'f') return c - 'a' + 10;
        if (c >= 'A' && c <= 'F') return c - 'A' + 10;
        throw new FormatException();
    }

    public override bool TryCopyBytes(int ordinal, Span<byte> destination, out int byteCount)
    {
        var field = Field(ordinal, out uint type);
        if (type != 17) throw new InvalidCastException();
        if (field.Length < 2 || field[0] != '\\' || field[1] != 'x')
            throw new NotSupportedException("Expected hex bytea.");
        if ((field.Length & 1) != 0) throw new FormatException();
        byteCount = (field.Length - 2) / 2;
        if (destination.Length < byteCount) return false;
        for (int i = 0; i < byteCount; i++)
            destination[i] = (byte)((HexDigit(field[2 + 2 * i]) << 4) | HexDigit(field[3 + 2 * i]));
        return true;
    }

    public override long GetInt64(int ordinal)
    {
        var field = Field(ordinal, out uint type);
        if (type is not (20 or 21 or 23)) throw new InvalidCastException();
        return long.Parse(field, CultureInfo.InvariantCulture);
    }

    public override double GetDouble(int ordinal)
    {
        var field = Field(ordinal, out uint type);
        return type switch
        {
            20 or 21 or 23 => long.Parse(field, CultureInfo.InvariantCulture),
            700 => float.Parse(field, CultureInfo.InvariantCulture),
            701 => double.Parse(field, CultureInfo.InvariantCulture),
            _ => throw new InvalidCastException()
        };
    }

    public override bool GetBoolean(int ordinal)
    {
        var field = Field(ordinal, out uint type);
        if (type != 16) throw new InvalidCastException();
        return field.Length == 1 && field[0] == 't';
    }

    protected override object Value(int ordinal)
    {
        if (IsNull(ordinal)) return DBNull.Value;
        string value = Marshal.PtrToStringUTF8(PQgetvalue(_result, _row, ordinal),
            PQgetlength(_result, _row, ordinal));
        switch (PQftype(_result, ordinal))
        {
            case 16: return value == "t";
            case 17:
                if (!value.StartsWith("\\x")) throw new NotSupportedException("Expected hex bytea.");
                return Convert.FromHexString(value.AsSpan(2));
            case 20: return long.Parse(value, CultureInfo.InvariantCulture);
            case 21: return short.Parse(value, CultureInfo.InvariantCulture);
            case 23: return int.Parse(value, CultureInfo.InvariantCulture);
            case 700: return float.Parse(value, CultureInfo.InvariantCulture);
            case 701: return double.Parse(value, CultureInfo.InvariantCulture);
            default: return value;
        }
    }
}

internal static class Native
{
    const string Lib = "pq";
    [DllImport(Lib)] internal static unsafe extern nint PQconnectStartParams(nint* keys, nint* values, int expand);
    [DllImport(Lib)] internal static safe extern int PQconnectPoll(nint db);
    [DllImport(Lib)] internal static safe extern int PQsetnonblocking(nint db, int value);
    [DllImport(Lib)] internal static safe extern void PQfinish(nint db);
    [DllImport(Lib)] internal static safe extern nint PQerrorMessage(nint db);
    [DllImport(Lib)] internal static safe extern int PQsendPrepare(nint db, nint name, nint sql, int n, nint types);
    [DllImport(Lib)] internal static unsafe extern int PQsendQueryParams(nint db, nint sql, int n, nint types,
        nint* values, nint lengths, nint formats, int binary);
    [DllImport(Lib)] internal static unsafe extern int PQsendQueryPrepared(nint db, nint name, int n,
        nint* values, nint lengths, nint formats, int binary);
    [DllImport(Lib)] internal static safe extern int PQstatus(nint db);
    [DllImport(Lib)] internal static safe extern nint PQcmdStatus(nint result);
    [DllImport(Lib)] internal static safe extern int PQtransactionStatus(nint db);
    [DllImport(Lib)] internal static safe extern int PQflush(nint db);
    [DllImport(Lib)] internal static safe extern int PQconsumeInput(nint db);
    [DllImport(Lib)] internal static safe extern int PQisBusy(nint db);
    [DllImport(Lib)] internal static safe extern nint PQgetResult(nint db);
    [DllImport(Lib)] internal static safe extern int PQresultStatus(nint result);
    [DllImport(Lib)] internal static safe extern nint PQresultErrorMessage(nint result);
    [DllImport(Lib)] internal static safe extern nint PQresultErrorField(nint result, int field);
    [DllImport(Lib)] internal static safe extern void PQclear(nint result);
    [DllImport(Lib)] internal static safe extern int PQnfields(nint result);
    [DllImport(Lib)] internal static safe extern int PQntuples(nint result);
    [DllImport(Lib)] internal static safe extern nint PQcmdTuples(nint result);
    [DllImport(Lib)] internal static safe extern nint PQfname(nint result, int i);
    [DllImport(Lib)] internal static safe extern uint PQftype(nint result, int i);
    [DllImport(Lib)] internal static safe extern int PQgetisnull(nint result, int row, int i);
    [DllImport(Lib)] internal static safe extern nint PQgetvalue(nint result, int row, int i);
    [DllImport(Lib)] internal static safe extern int PQgetlength(nint result, int row, int i);
}
