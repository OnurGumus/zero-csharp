---
title: SQLite and PostgreSQL
index: 7
---

# SQLite and PostgreSQL

To keep data between runs, use a SQLite file. To share a database across
processes and machines, connect to PostgreSQL. Both providers offer a subset
of ADO.NET for C# and F# on native Linux and macOS.

## Install one provider

Build the packages with `sdk/pack.sh` and use the feed in `sdk/feed/`.
Choose the provider at the same version as the SDK. Both depend on
`ZeroCSharp.Data`, which supplies the common types in `System.Data` and
`System.Data.Common`. The two providers are independent.

| zero03 package | Linux development package | Homebrew | .NET package and namespace |
|---|---|---|---|
| `ZeroCSharp.Data.Sqlite` | `libsqlite3-dev` (SQLite 3.37+) | `sqlite` | `Microsoft.Data.Sqlite` |
| `ZeroCSharp.Data.PostgreSql` | `libpq-dev` | `libpq` | `Npgsql` |

The SDK links the native client library. Install it on the machine that
runs the program too. If the linker cannot find the library, set
`ZeroLibraryPath` to its folder, such as `/opt/homebrew/opt/sqlite/lib`.
To build the same source for .NET, reference the original provider there.

## Bind a value

This example uses an in-memory SQLite database. Replace `:memory:` with a
file path to persist tables. Import `System.Data` and `Microsoft.Data.Sqlite`.

<!-- sample: sdk/test/fixtures/database/Program.cs sqlite -->
```csharp no-check reason="Built by the database SDK test"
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
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/databasefs/Program.fs sqlite -->
```fsharp no-check reason="Built by the database SDK test"
use db = new SqliteConnection("Data Source=:memory:")
db.Open()
use tx = db.BeginTransaction(IsolationLevel.Serializable)
use cmd = db.CreateCommand()
cmd.Transaction <- tx
cmd.CommandText <- "SELECT @answer"
cmd.Parameters.AddWithValue("@answer", 42) |> ignore
if unbox<int64> (cmd.ExecuteScalar()) <> 42L then failwith "scalar"
tx.Commit()
```

For PostgreSQL construct an `NpgsqlConnection` using a connection string
such as `Host=localhost;Database=example;Username=app`. Use positional
placeholders (`SELECT $1`) and bind values in order with
`cmd.Parameters.AddWithValue(42)`. The integer result here is an `int`.
Use simple unquoted options. The provider accepts Host, Port, Database,
Username, Password, SSL Mode, Root Certificate and Application Name.
libpq handles authentication and TLS.

Use one statement per command. Bind integers, doubles, booleans, text,
byte arrays and `DBNull.Value`. Call `Prepare()` to reuse a statement.
Use `ExecuteNonQuery()` for a write, `ExecuteScalar()` for the first value,
or `ExecuteReader()` and `Read()` for rows. Column ordinals start at zero.
Check `IsDBNull(i)` before a typed getter. Strings and blobs are copied into
the current object scope and live as long as that scope.

## Choose the isolation level

Pass an `IsolationLevel` to `BeginTransaction`. Set the command's
`Transaction` to the returned object. Finish reading and dispose the reader
before another command or a commit. Commit explicitly. Rollback, disposal
of an unfinished transaction, or closing the connection discards changes.

| Request | SQLite with private cache | PostgreSQL |
|---|---|---|
| Default or Unspecified | Serializable | ReadCommitted |
| ReadUncommitted | Serializable | Reports ReadUncommitted, behaves like ReadCommitted |
| ReadCommitted | Serializable | ReadCommitted |
| RepeatableRead | Serializable | RepeatableRead |
| Snapshot | Rejected | Reports Snapshot, uses RepeatableRead |
| Serializable | Serializable | Serializable |
| Chaos or unknown | Rejected | Rejected |

SQLite begins with `BEGIN IMMEDIATE`, which reserves the writer immediately.
Use the transaction API for transaction control. Nested transactions and
savepoints are unsupported. The [proofs](../errors/prove-with-contracts.html#prove-the-optional-libraries-size-checks)
check the isolation mapping, column bounds and UTF-8 buffer size.

Keep each connection on one worker and await operations before reusing it.
A failure in the owning `Catch.Run` or async method releases its open readers
and rolls back its unfinished transactions. Normal return still needs
`using` or `use`. SQLite calls can block the scheduler. PostgreSQL uses
nonblocking libpq with a 30-second wait limit and buffers the result.
Neither provider pools connections.

## Run the tests

Run `sdk/test/run.sh database` with SQLite installed. To include PostgreSQL,
set `ZERO_TEST_POSTGRES` to a **disposable test database**. The fixture
creates and drops a table named `zero_ado_fixture`. It compares visibility
on two connections before and after commit and checks rollback on failure.
Run the same C# operations against .NET 11 with
`dotnet run --project sdk/test/database-check` and add
`-p:TestPostgres=true` for PostgreSQL.
