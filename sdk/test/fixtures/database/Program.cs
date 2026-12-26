using System;
using System.Data;
using System.Data.Common;
using System.Threading.Tasks;
#if POSTGRES
using Provider = Npgsql.NpgsqlConnection;
#else
using Provider = Microsoft.Data.Sqlite.SqliteConnection;
#endif

static class Program
{
#if !POSTGRES && !REFERENCE
    // Use a real scalar query for begin, then fail before rollback
    // reaches the engine, so no provider can detach the transaction.
    sealed class BrokenRollback(Provider inner) : DbConnection("test")
    {
        bool started;
        protected override void OpenCore() { }
        protected override void CloseCore() { }
        protected override IsolationLevel Normalize(IsolationLevel level) => level;
        protected override string BeginSql(IsolationLevel level) => "SELECT 1";
        protected override DbCommand CreateDbCommand()
        {
            if (started) throw new DbException("rollback failed");
            started = true;
            return inner.CreateCommand();
        }
    }

    static void CheckRollbackFailure(Provider inner)
    {
        using var db = new BrokenRollback(inner);
        db.Open();
        var tx = db.BeginTransaction();
        var error = Catch.Run(tx.Dispose);
        Check(error is DbException && error.Message == "rollback failed", "rollback error");
        Check(tx.Connection == null && db.State == ConnectionState.Closed,
            "failed disposal left the transaction attached");
        tx.Dispose();
    }
#endif

    static void Check(bool ok, string what)
    {
        if (!ok) throw new Exception(what);
    }

    static object Scalar(DbConnection connection, string sql, DbTransaction tx = null)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = tx;
        return cmd.ExecuteScalar();
    }

    static void Isolation(Provider db, IsolationLevel level)
    {
        using var tx = db.BeginTransaction(level);
#if POSTGRES
        var expected = level == IsolationLevel.Unspecified ? IsolationLevel.ReadCommitted : level;
        string server = expected switch
        {
            IsolationLevel.ReadCommitted => "read committed",
            IsolationLevel.ReadUncommitted => "read uncommitted",
            IsolationLevel.Serializable => "serializable",
            _ => "repeatable read"
        };
        Check((string)Scalar(db, "SHOW transaction_isolation", tx) == server, "server isolation");
#else
        var expected = IsolationLevel.Serializable;
        Check((long)Scalar(db, "PRAGMA read_uncommitted", tx) == 0, "dirty reads disabled");
#endif
        Check(tx.IsolationLevel == expected, "provider isolation");
        tx.Rollback();
    }

#if !POSTGRES
    static void SqliteExample()
    {
        // docs:sqlite
        using var db = new Microsoft.Data.Sqlite.SqliteConnection(
            "Data Source=:memory:");
        db.Open();
        using var tx = db.BeginTransaction(IsolationLevel.Serializable);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT @answer";
        cmd.Parameters.AddWithValue("@answer", 42);
        long answer = (long)cmd.ExecuteScalar();
        tx.Commit();
        // docs:end
        Check(answer == 42, "SQLite example");
    }
#endif

#if !REFERENCE
    static void RowScopes(Provider db)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT 'one' UNION ALL SELECT 'two'";
        using var reader = cmd.ExecuteReader();
        // docs:row-scopes
        Arena rows = Arena.Create(4096);
        int characters = 0;
        while (reader.Read())
        {
            Arena.ObjectScope row;
            // SAFETY: only a count escapes.
            unsafe { row = rows.OpenObjectScope(); }
            using (row)
            {
                string name = reader.GetString(0);
                characters += name.Length;
            }
        }
        unsafe { rows.Destroy(); } // SAFETY: all row scopes have closed.
        // docs:end
        Check(characters == 6, "reused row arena");
    }

    static void CopyExample(Provider db)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT 'one' UNION ALL SELECT 'two'";
        using var reader = cmd.ExecuteReader();
        Check(CountMatches(reader) == 1, "UTF-8 example");
    }

    static int CountMatches(DbDataReader reader)
    {
        // docs:copy-utf8
        Span<byte> buffer = stackalloc byte[256];
        int matches = 0;
        while (reader.Read())
        {
            if (reader.IsDBNull(0)) continue;
            if (!reader.TryCopyUtf8(0, buffer, out int size))
                throw new InvalidOperationException("Name exceeds 256 bytes.");
            if (size > 0 && buffer[0] == (byte)'o') matches++;
        }
        // docs:end
        return matches;
    }

    static void ReadBuffers(Provider db)
    {
        Span<byte> buffer = stackalloc byte[2];
        using var cmd = db.CreateCommand();
#if POSTGRES
        cmd.CommandText = "SELECT 'é'::text, decode('00ff','hex'), ''::text, " +
            "decode('','hex'), NULL, -42, true, 1.25::float8, " +
            "'-9223372036854775808'::bigint, 0.1::real, false FROM generate_series(1,1000)";
#else
        cmd.CommandText = "WITH RECURSIVE series(i) AS (SELECT 1 UNION ALL " +
            "SELECT i+1 FROM series WHERE i<1000) " +
            "SELECT 'é', x'00ff', '', x'', NULL, -42, 1, 1.25 FROM series";
#endif
        using var reader = cmd.ExecuteReader();
        Check(Catch.Run(() => reader.TryCopyUtf8(0, default, out _))
            is InvalidOperationException, "before read");
        long before = GC.GetTotalAllocatedBytes();
        int rows = 0;
        while (reader.Read())
        {
            buffer[0] = 7;
            Check(!reader.TryCopyUtf8(0, buffer[..1], out int n) && n == 2 && buffer[0] == 7,
                "short text");
            Check(!reader.TryCopyBytes(1, buffer[..1], out n) && n == 2 && buffer[0] == 7,
                "short blob");
            Check(reader.TryCopyUtf8(0, buffer, out n) && n == 2 &&
                buffer[0] == 0xc3 && buffer[1] == 0xa9, "utf8");
            Check(reader.TryCopyBytes(1, buffer, out n) && n == 2 &&
                buffer[0] == 0 && buffer[1] == 255, "binary");
            Check(reader.TryCopyUtf8(2, default, out n) && n == 0, "empty text");
            Check(reader.TryCopyBytes(3, default, out n) && n == 0, "empty blob");
            Check(reader.IsDBNull(4) && reader.GetInt32(5) == -42 &&
                reader.GetBoolean(6) && reader.GetDouble(7) == 1.25, "typed reads");
#if POSTGRES
            Check(reader.GetInt64(8) == long.MinValue && reader.GetDouble(9) == (double)0.1f &&
                !reader.GetBoolean(10), "PostgreSQL typed boundaries");
#endif
            rows++;
        }
        Check(rows == 1000 && GC.GetTotalAllocatedBytes() == before, "row allocations");
        Check(Catch.Run(() => reader.TryCopyBytes(1, default, out _))
            is InvalidOperationException, "after last row");
        reader.Close();
        Check(buffer[1] == 255, "copy survives close");
        Check(Catch.Run(() => reader.TryCopyUtf8(0, default, out _))
            is InvalidOperationException, "closed reader");

        cmd.CommandText = "SELECT 'abc', NULL";
        using var values = cmd.ExecuteReader();
        Check(values.Read(), "copy errors");
        Check(Catch.Run(() => values.TryCopyBytes(0, default, out _))
            is InvalidCastException, "text as blob");
        Check(Catch.Run(() => values.TryCopyUtf8(1, default, out _))
            is InvalidCastException, "null text");
        Check(Catch.Run(() => values.TryCopyBytes(1, default, out _))
            is InvalidCastException, "null blob");
        Check(Catch.Run(() => values.TryCopyBytes(values.FieldCount, default, out _))
            is IndexOutOfRangeException, "past last column");
        Check(Catch.Run(() => values.TryCopyUtf8(-1, default, out _))
            is IndexOutOfRangeException, "bad ordinal");
    }

    static void ParameterLifetime(Provider db)
    {
        using var cmd = db.CreateCommand();
        Arena scratch = Arena.Create(4096);
        unsafe
        {
            // SAFETY: the command outlives this scope. Even the parameter
            // name, text and boxed value are made in temporary storage.
            using (scratch.AllocateObjectsHere())
            {
#if POSTGRES
                cmd.CommandText = new string("SELECT $1".AsSpan());
                var parameter = cmd.Parameters.AddWithValue(DBNull.Value);
#else
                cmd.CommandText = new string("SELECT @number".AsSpan());
                var parameter = cmd.Parameters.AddWithValue(
                    new string("@number".AsSpan()), DBNull.Value);
#endif
                parameter.Value = 42;
                cmd.Prepare();
            }
            scratch.Destroy();
        }
        using var reader = cmd.ExecuteReader();
        Check(reader.Read() && reader.GetInt32(0) == 42, "prepared outside scratch");
    }
#endif

    static async Task Main()
    {
#if POSTGRES
        string source = Environment.GetEnvironmentVariable("ZERO_TEST_POSTGRES");
#else
        SqliteExample();
        string source = "Data Source=fixture.db";
#endif
        using var db = new Provider(source);
        using var other = new Provider(source);
        await db.OpenAsync();
        other.Open();
#if !POSTGRES && !REFERENCE
        CheckRollbackFailure(db);
#endif
#if !REFERENCE
        ParameterLifetime(db);
        CopyExample(db);
        ReadBuffers(db);
        RowScopes(db);
#endif
        Isolation(db, IsolationLevel.Unspecified);
        Isolation(db, IsolationLevel.ReadCommitted);
        Isolation(db, IsolationLevel.ReadUncommitted);
        Isolation(db, IsolationLevel.RepeatableRead);
        Isolation(db, IsolationLevel.Serializable);
#if POSTGRES
        Isolation(db, IsolationLevel.Snapshot);
#endif
#if !REFERENCE
        Check(Catch.Run(() => { db.BeginTransaction(IsolationLevel.Chaos); }) != null, "chaos");
#if !POSTGRES
        Check(Catch.Run(() => { db.BeginTransaction(IsolationLevel.Snapshot); }) is ArgumentException, "snapshot");
#endif
#endif
        using var cmd = db.CreateCommand();
#if !REFERENCE
        Check(Catch.Run(cmd.Prepare) is InvalidOperationException, "unset command");
        cmd.CommandText = null;
        Check(Catch.Run(() => { cmd.ExecuteScalar(); }) is InvalidOperationException, "null SQL");
#if !POSTGRES
        Check((long)Scalar(db, "SELECT 1; -- trailing\n /* comment */") == 1, "comments");
        Check(Catch.Run(() => { Scalar(db, "SELECT 1; /* c */ SELECT 2"); })
            is NotSupportedException, "second statement");
#endif
#endif
        cmd.CommandText = "SELECT 42 AS \"Id\", 1 AS \"id\", '123' AS \"Amount\", CAST(NULL AS integer)";
        using (var types = cmd.ExecuteReader())
        {
            Check(types.Read() && types.GetOrdinal("id") == 1, "exact match first");
            Check(types.GetOrdinal("amount") == 2, "case insensitive fallback");
            Check(types.GetFieldValue<int>(0) == 42 && types.GetDouble(0) == 42, "typed numeric");
#if POSTGRES
            Check(types.GetOrdinal("ID") == 0, "first folded match");
#if !REFERENCE
            Check(Catch.Run(() => { types.GetBoolean(0); }) is InvalidCastException, "integer as bool");
#endif
#else
            Check(types.GetInt32(2) == 123 && types.GetString(0) == "42", "SQLite conversion");
#if !REFERENCE
            Check(Catch.Run(() => { types.GetOrdinal("ID"); }) is InvalidOperationException, "ambiguous");
            Check(Catch.Run(() => { types.GetInt64(3); }) is InvalidOperationException, "null integer");
#endif
#endif
        }
        cmd.CommandText = "CREATE TABLE zero_ado_fixture (id integer primary key, name text, data bytea, note text)";
        cmd.ExecuteNonQuery();
        const string count = "SELECT count(*) FROM zero_ado_fixture";
        using (var tx = db.BeginTransaction(IsolationLevel.Serializable))
        {
            cmd.Transaction = tx;
#if POSTGRES
            cmd.CommandText = "INSERT INTO zero_ado_fixture VALUES ($1, $2, $3, $4)";
            var id = cmd.Parameters.AddWithValue(1);
            cmd.Parameters.AddWithValue("O'Brien é");
            cmd.Parameters.AddWithValue(new byte[] { 0, 255 });
            cmd.Parameters.AddWithValue(DBNull.Value);
#else
            cmd.CommandText = "INSERT INTO zero_ado_fixture VALUES (@id, @name, @data, @note)";
            var id = cmd.Parameters.AddWithValue("@id", 1);
            cmd.Parameters.AddWithValue("@name", "O'Brien é");
            cmd.Parameters.AddWithValue("@data", new byte[] { 0, 255 });
            cmd.Parameters.AddWithValue("@note", DBNull.Value);
#endif
            cmd.Prepare();
            Check(cmd.ExecuteNonQuery() == 1, "insert");
            id.Value = 2;
            Check(await cmd.ExecuteNonQueryAsync() == 1, "reuse prepared statement");
            Check((long)Scalar(db, count, tx) == 2, "own writes");
            Check((long)Scalar(other, count) == 0, "no dirty reads");
#if !REFERENCE
            Check(Catch.Run(() => { db.BeginTransaction(); }) is InvalidOperationException, "nested");
#endif
            tx.Commit();
#if !REFERENCE
            Check(Catch.Run(tx.Commit) is InvalidOperationException, "double commit");
            Check(Catch.Run(() => { cmd.ExecuteNonQuery(); }) is InvalidOperationException, "stale transaction");
#endif
        }
        Check((long)Scalar(other, count) == 2, "commit visible");
        cmd.Parameters.Clear();
        cmd.Transaction = null;
        cmd.CommandText = "UPDATE zero_ado_fixture SET name=name RETURNING id";
        using (var changes = cmd.ExecuteReader())
        {
            Check(changes.RecordsAffected == -1, "pending row count");
            while (changes.Read()) { }
            Check(changes.RecordsAffected == 2, "returned writes");
        }
        Check(cmd.ExecuteNonQuery() == 2, "non-query with RETURNING");
        using (var partial = cmd.ExecuteReader())
        {
            Check(partial.Read(), "first returned write");
            partial.Close();
            Check(partial.RecordsAffected == 2, "early close counts all writes");
        }
#if !POSTGRES && !REFERENCE
        // A reader on the second connection blocks the implicit commit
        // after INSERT has already supplied its RETURNING row.
        using (var blocker = other.CreateCommand())
        {
            blocker.CommandText = "SELECT id FROM zero_ado_fixture";
            using var locked = blocker.ExecuteReader();
            Check(locked.Read(), "read lock");
            for (int attempt = 0; attempt < 2; attempt++)
            {
                using var insert = db.CreateCommand();
                insert.CommandText = "INSERT INTO zero_ado_fixture(id) VALUES (3) RETURNING id";
                if (attempt == 1) insert.Prepare();
                var busy = Catch.Run(() => { insert.ExecuteScalar(); });
                Check(busy is Microsoft.Data.Sqlite.SqliteException ex && ex.SqliteErrorCode == 5,
                    "commit failure after RETURNING");
            }
        }
        Check((long)Scalar(db, count) == 2, "failed writes rolled back");
#endif
        cmd.CommandText = "UPDATE zero_ado_fixture SET name=name WHERE id=99 RETURNING id";
        Check(cmd.ExecuteNonQuery() == 0, "zero writes with RETURNING");
        cmd.CommandText = count;
        Check(cmd.ExecuteNonQuery() == -1, "SELECT is not a write");
        cmd.CommandText = "DELETE FROM zero_ado_fixture";
        using (var tx = db.BeginTransaction())
        {
            cmd.Transaction = tx;
            Check(cmd.ExecuteNonQuery() == 2, "delete");
            tx.Rollback();
        }
        using (var tx = db.BeginTransaction())
        {
            cmd.Transaction = tx;
            cmd.ExecuteNonQuery();
        }
#if !REFERENCE
        var marker = new Exception("abort");
        Check(Catch.Run(() =>
        {
            var tx = db.BeginTransaction();
            cmd.Transaction = tx;
            cmd.ExecuteNonQuery();
            cmd.CommandText = count;
            cmd.ExecuteReader();
            throw marker;
        }) == marker, "failure cleanup");
#endif
        cmd.Transaction = null;
        cmd.CommandText = count;
        Check((long)await cmd.ExecuteScalarAsync() == 2, "rollback");
        cmd.CommandText = "SELECT id, name, data, note FROM zero_ado_fixture ORDER BY id";
        using (var rows = await cmd.ExecuteReaderAsync())
        {
            Check(rows.HasRows && await rows.ReadAsync() && rows.GetInt32(0) == 1, "first row");
            string name = rows.GetString(rows.GetOrdinal("name"));
            byte[] blob = (byte[])rows.GetValue(2);
            Check(rows.IsDBNull(3) && rows.GetValue(3) == DBNull.Value, "null");
#if !REFERENCE
            Check(Catch.Run(() => { rows.GetValue(-1); }) is IndexOutOfRangeException, "negative ordinal");
#endif
            Check(rows.Read() && rows.GetInt32(0) == 2 && !rows.Read(), "end");
            Check(name == "O'Brien é" && blob.Length == 2 && blob[0] == 0 && blob[1] == 255, "owned values");
        }
#if !REFERENCE
        cmd.CommandText = "SELECT missing FROM zero_ado_fixture";
        Check(Catch.Run(() => { cmd.ExecuteScalar(); }) is DbException, "SQL error");
#endif
        using (var tx = await db.BeginTransactionAsync(IsolationLevel.ReadCommitted))
        {
            ((DbCommand)cmd).Transaction = tx;
            cmd.CommandText = "UPDATE zero_ado_fixture SET name='changed' WHERE id=1";
            Check(await cmd.ExecuteNonQueryAsync() == 1, "update");
            await tx.RollbackAsync();
        }
        cmd.Transaction = null;
        const string lookup = "SELECT name FROM zero_ado_fixture WHERE id=1";
        Check((string)Scalar(other, lookup) == "O'Brien é", "async rollback");
#if POSTGRES
        using (var snapshot = db.BeginTransaction(IsolationLevel.RepeatableRead))
        {
            Check((string)Scalar(db, lookup, snapshot) == "O'Brien é", "before update");
            Scalar(other, "UPDATE zero_ado_fixture SET name='new' WHERE id=1");
            Check((string)Scalar(db, lookup, snapshot) == "O'Brien é", "snapshot retained");
            await snapshot.CommitAsync();
        }
        Check((string)Scalar(db, lookup) == "new", "snapshot ended");
#endif
#if !REFERENCE
        var failure = await Catch.RunAsync(async () =>
        {
            var tx = await db.BeginTransactionAsync();
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM zero_ado_fixture";
            await cmd.ExecuteNonQueryAsync();
            cmd.CommandText = count;
            await cmd.ExecuteReaderAsync();
            throw marker;
        });
        Check(failure == marker && (long)Scalar(db, count) == 2, "async failure cleanup");
        using (var tx = db.BeginTransaction())
        {
            cmd.Transaction = tx;
#if POSTGRES
            cmd.CommandText = "INSERT INTO zero_ado_fixture (id) VALUES (1)";
            var error = Catch.Run(() => { cmd.ExecuteNonQuery(); });
            Check(error is Npgsql.PostgresException pg && pg.SqlState == "23505", "unique violation");
            tx.Rollback();
#else
            cmd.CommandText = "INSERT OR ROLLBACK INTO zero_ado_fixture (id) VALUES (1)";
            Check(Catch.Run(() => { cmd.ExecuteNonQuery(); }) is DbException, "unique violation");
            Check(tx.Connection == null, "automatic rollback");
#endif
        }
        cmd.Transaction = null;
        Check((long)Scalar(db, count) == 2, "recovery after SQL failure");
        var failedOpen = new Provider(source);
        failure = await Catch.RunAsync(async () =>
        {
            await failedOpen.OpenAsync();
            throw marker;
        });
        Check(failure == marker && failedOpen.State == ConnectionState.Closed, "async close");
#endif
#if POSTGRES
        cmd.CommandText = "SELECT $1";
        cmd.Parameters.AddWithValue(42);
        Check((int)cmd.ExecuteScalar() == 42, "typed parameter");
#else
        cmd.CommandText = "SELECT @empty";
        cmd.Parameters.AddWithValue("@empty", new byte[0]);
        Check(((byte[])cmd.ExecuteScalar()).Length == 0, "empty blob");
#endif
        cmd.Parameters.Clear();
        cmd.CommandText = "DROP TABLE zero_ado_fixture";
        cmd.ExecuteNonQuery();
        Console.WriteLine("database passed");
    }
}
