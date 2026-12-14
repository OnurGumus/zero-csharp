# ZeroCSharp.Data.Sqlite

Use SQLite from native zero03 C# and F# programs on Linux and macOS.
Install libsqlite3-dev or Homebrew sqlite and point ZeroLibraryPath at its
library directory when needed. Requires SQLite 3.37 or newer. On .NET
reference Microsoft.Data.Sqlite instead.

    using Microsoft.Data.Sqlite;
    using System.Data;

    using var db = new SqliteConnection("Data Source=items.db");
    db.Open();
    using var tx = db.BeginTransaction(IsolationLevel.Serializable);
    using var cmd = db.CreateCommand();
    cmd.Transaction = tx;
    cmd.CommandText = "SELECT @number";
    cmd.Parameters.AddWithValue("@number", 42);
    long answer = (long)cmd.ExecuteScalar();
    tx.Commit();

Use a file or :memory: and named parameters. Only Data Source is supported.
Transactions use BEGIN IMMEDIATE with a private cache. The default and all
four standard isolation levels give Serializable. Snapshot and Chaos are
unsupported. SQLite calls are synchronous even when scheduled on a fiber.
