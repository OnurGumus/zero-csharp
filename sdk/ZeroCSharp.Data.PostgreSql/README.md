# ZeroCSharp.Data.PostgreSql

Use PostgreSQL from native zero03 C# and F# programs on Linux and macOS.
Install libpq-dev or Homebrew libpq and point ZeroLibraryPath at its
library directory when needed. On .NET use Npgsql.

    using Npgsql;
    using System.Data;

    using var db = new NpgsqlConnection(connectionString);
    await db.OpenAsync();
    using var tx = db.BeginTransaction(IsolationLevel.RepeatableRead);
    using var cmd = db.CreateCommand();
    cmd.Transaction = tx;
    cmd.CommandText = "SELECT $1";
    cmd.Parameters.AddWithValue(42);
    int answer = (int)await cmd.ExecuteScalarAsync();
    await tx.CommitAsync();

Use positional parameters and simple semicolon-separated options. Supported
keys are Host, Port, Database, Username, Password, SSL Mode, Root Certificate
and Application Name. Quoted values and embedded semicolons are unsupported.
libpq handles authentication and TLS. The default isolation level is
ReadCommitted. PostgreSQL treats ReadUncommitted as ReadCommitted. Snapshot
uses RepeatableRead. Serializable is supported. Chaos is rejected.

One statement per command. Results are buffered. Nonblocking libpq calls
yield to other fibers while waiting. The wait limit is 30 seconds.
