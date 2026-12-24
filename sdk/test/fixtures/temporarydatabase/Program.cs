#nullable enable
using System;
using System.Data;
using System.Data.Common;
using Microsoft.Data.Sqlite;
using Npgsql;

static class Program
{
    // docs:count
    static long CountItems(SqliteConnection db)
    {
        using var scope = Temporary.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT count(*) FROM items";
        return (long)cmd.ExecuteScalar()!;
    }
    // docs:end

    // docs:batch
    static int InsertBatch(SqliteConnection db, string[] names)
    {
        using var scope = Temporary.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "INSERT INTO items(name, price) VALUES(@n, @p)";
        var name = cmd.Parameters.AddWithValue("@n", "");
        cmd.Parameters.AddWithValue("@p", 200);
        cmd.Prepare();
        int rows = 0;
        foreach (string item in names)
        {
            name.Value = item;
            rows += cmd.ExecuteNonQuery();
        }
        return rows;
    }
    // docs:end

    // docs:transaction
    static int RaisePrices(SqliteConnection db)
    {
        using var scope = Temporary.Open();
        using var tx = db.BeginTransaction(IsolationLevel.Serializable);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE items SET price = price + 1";
        int rows = cmd.ExecuteNonQuery();
        tx.Commit();
        return rows;
    }
    // docs:end

    // docs:postgres
    static int Echo(NpgsqlConnection db, int value)
    {
        using var scope = Temporary.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT $1";
        cmd.Parameters.AddWithValue(value);
        return (int)cmd.ExecuteScalar()!;
    }
    // docs:end

    // docs:failure
    static bool TryQuery(SqliteConnection db, string sql)
    {
        using var scope = Temporary.Open();
        return RunQuery(db, sql);
    }

    static bool RunQuery(SqliteConnection db, string sql)
    {
        return Catch.Run(() =>
        {
            var cmd = db.CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteScalar();
            cmd.Dispose();
        }) == null;
    }
    // docs:end

    // docs:reader
    static int NameLength(SqliteConnection db)
    {
        using var scope = Temporary.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT name FROM items";
        using var reader = cmd.ExecuteReader();
        int total = 0;
        while (reader.Read())
            if (!reader.IsDBNull(0)) total += reader.GetString(0).Length;
        return total;
    }
    // docs:end

#if REJECT
    static object? saved;
    static void BadSave(SqliteConnection db)
    {
        using var scope = Temporary.Open();
        using var cmd = db.CreateCommand();
        saved = cmd.ExecuteScalar();
    }

    static string BadText(SqliteConnection db)
    {
        using var scope = Temporary.Open();
        using var cmd = db.CreateCommand();
        using var reader = cmd.ExecuteReader();
        return reader.GetString(0);
    }

    static void BadOwner(DbCommand cmd, string sql)
    {
        using var scope = Temporary.Open();
        cmd.CommandText = sql.Trim();
    }

    static void BadBase(DbConnection db)
    {
        using var scope = Temporary.Open();
        db.CreateCommand();
    }

    static void BadAsync(SqliteConnection db)
    {
        using var scope = Temporary.Open();
        using var cmd = db.CreateCommand();
        _ = cmd.ExecuteScalarAsync();
    }

    static void BadReader(SqliteConnection db)
    {
        using var scope = Temporary.Open();
        using var cmd = db.CreateCommand();
        cmd.ExecuteReader();
    }

    static void BadTx(SqliteConnection db)
    {
        using var scope = Temporary.Open();
        db.BeginTransaction();
    }

    static void BadParameter(DbParameter param)
    {
        using var scope = Temporary.Open();
        param.Value = 42;
    }

    static void BadReplace(SqliteConnection db, DbTransaction other)
    {
        using var scope = Temporary.Open();
        var tx = db.BeginTransaction();
        try { tx = other; }
        finally { tx?.Dispose(); }
    }
#endif

    static int Main()
    {
        using var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        using var create = db.CreateCommand();
        create.CommandText = "CREATE TABLE items(name TEXT, price INTEGER)";
        create.ExecuteNonQuery();
        string[] names = { "Soup", "Bread" };
        long before = 0;
        for (int i = 0; i <= 100; i++)
        {
            if (InsertBatch(db, names) != 2 || RaisePrices(db) != 2) return 1;
            if (!TryQuery(db, "INSERT INTO items VALUES(NULL, 201)")) return 9;
            if (NameLength(db) != 9 || CountItems(db) != 3) return 2;
            if (TryQuery(db, "SELECT name FROM item")) return 3;
            if (!TryQuery(db, "DELETE FROM items WHERE price = 201") ||
                CountItems(db) != 0) return 4;
            if (i == 0) before = GC.GetTotalAllocatedBytes();
        }
        if (GC.GetTotalAllocatedBytes() != before) return 5;
        var source = Environment.GetEnvironmentVariable("ZERO_TEST_POSTGRES");
        if (!string.IsNullOrEmpty(source))
        {
            using var pg = new NpgsqlConnection(source);
            pg.Open();
            if (Echo(pg, 42) != 42) return 6;
            before = GC.GetTotalAllocatedBytes();
            for (int i = 0; i < 100; i++)
                if (Echo(pg, i) != i) return 7;
            if (GC.GetTotalAllocatedBytes() != before) return 8;
            Console.WriteLine("PostgreSQL passed");
        }
        Console.WriteLine("SQLite passed");
        return 0;
    }
}
