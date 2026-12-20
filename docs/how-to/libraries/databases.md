---
title: SQLite and PostgreSQL
index: 7
---

# SQLite and PostgreSQL

A program that keeps data between runs needs somewhere to put it. A SQLite file is the
simplest place: one file, no server. When several processes or machines share the data,
they connect to a PostgreSQL server instead.

Two packages bring these databases to a [zero program](../../concepts/glossary.html#zero-mode),
with the classes .NET programs already use: `SqliteConnection` from `Microsoft.Data.Sqlite` and
`NpgsqlConnection` from `Npgsql`. They cover a subset of ADO.NET (`DbConnection`,
`DbCommand`, `DbDataReader`, `DbTransaction`), in C# and F#, on native Linux and macOS.

## Install one provider

With SDK 0.25.0 or later, install the provider you need from NuGet at the
same version as the SDK. For SQLite, add this reference to your project.

```xml
<ItemGroup Condition="'$(ZeroTarget)' != 'dotnet'">
  <PackageReference Include="ZeroCSharp.Data.Sqlite" Version="$(ZeroSdkVersion)" />
</ItemGroup>
```

For PostgreSQL, use `ZeroCSharp.Data.PostgreSql` in the same reference. Each provider brings in
`ZeroCSharp.Data`, which supplies the common types in `System.Data` and `System.Data.Common`.
The two providers are independent: a program can reference one or both.

The package calls the database's own C client library, so that library has to be installed:

| zero03 package | Linux development package | Homebrew | .NET package and namespace |
|---|---|---|---|
| `ZeroCSharp.Data.Sqlite` | `libsqlite3-dev` (SQLite 3.37+) | `sqlite` | `Microsoft.Data.Sqlite` |
| `ZeroCSharp.Data.PostgreSql` | `libpq-dev` | `libpq` | `Npgsql` |

- The SDK links the native client library. Install it on the machine that runs the program
  too.
- If the linker cannot find the library, set `ZeroLibraryPath` to its folder, such as
  `/opt/homebrew/opt/sqlite/lib`.
- The condition on the `ItemGroup` matters only if the project is also
  [built as a .NET program](../platforms/build-for-dotnet.html). To build the same source for
  .NET, reference the original provider there (the last column).

<a id="bind-a-value"></a>

## Run a query

Before adding tables, check that a number can make the trip from your
program to SQLite and back. If this works, you've tested the connection,
passing a value to a command and reading its result. No setup data is needed.

The query `SELECT @answer` asks SQLite to return the value you supply for
`@answer`. That's a **parameter**, a named place for a value in the query.
We supply 42. `:memory:` keeps this test in memory. Use a file path when
you want tables to survive closing the connection.

Import `System.Data` and `Microsoft.Data.Sqlite`. The transaction groups
commands you want to commit together. This example uses just one.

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

`answer` is 42. `ExecuteScalar` returns SQLite's integer as a `long`.

The same query on PostgreSQL connects with a connection string, and its parameters are
numbered (`$1`, `$2`, ...) instead of named. Values are bound in order, without a name. Here
the result is an `int`:

```csharp no-sample
using var db = new Npgsql.NpgsqlConnection(
    "Host=localhost;Database=example;Username=app");
db.Open();
using var cmd = db.CreateCommand();
cmd.CommandText = "SELECT $1";
cmd.Parameters.AddWithValue(42);
int answer = (int)cmd.ExecuteScalar();
```

Use simple unquoted options in the connection string. The provider accepts Host, Port,
Database, Username, Password, SSL Mode, Root Certificate and Application Name. libpq handles
authentication and TLS.

## Commands and parameters

| To | Call |
|---|---|
| write (`INSERT`, `UPDATE`, `DELETE`, `CREATE`) | `ExecuteNonQuery()` |
| get the first value of the result | `ExecuteScalar()` |
| read rows | `ExecuteReader()`, then `Read()` until it returns `false` |
| run one statement many times with new values | `Prepare()` once, then change the parameters' values |

- Use one statement per command.
- Bind integers, doubles, booleans, text, byte arrays and `DBNull.Value`.
- Column ordinals start at zero.
- Check `IsDBNull(i)` before reading a nullable column.

## Read many rows without growing the heap

There is no garbage collector in a zero program, so every string a query returns stays in
memory until something frees it. Closing a reader releases its native result. The strings and
byte arrays you read from it have a separate lifetime: `GetString` and `GetValue` allocate
copies of text and blobs in the current
[object scope](../../concepts/glossary.html#object-scope), the region of memory that objects
made now go into. Without a scope those objects stay on the heap for the life of the program.
If a request already has an object scope, you can use it for the whole query.

For a long scan, reuse a buffer or open a scope per row. Both approaches work with SQLite and
PostgreSQL. [Memory](../../concepts/memory.html) explains scopes and
[arenas](../../concepts/glossary.html#arena).

- PostgreSQL still buffers the complete native result. Limit the query or fetch batches to
  bound that memory too.

### Reuse a buffer

These two methods copy a column into a `Span<byte>` you supply. They are not in .NET's
`DbDataReader`. They allocate no managed objects on successful reads or short buffers.

| Method | SQLite | PostgreSQL |
|---|---|---|
| `TryCopyUtf8` | TEXT | text, varchar, char and name |
| `TryCopyBytes` | BLOB | bytea with the default hex output |

This example counts names starting with a lowercase `o`. The first column contains at most 256
UTF-8 bytes per name. C# puts the buffer on the stack. F# allocates one array before the loop.

<!-- sample: sdk/test/fixtures/database/Program.cs copy-utf8 -->
```csharp no-check reason="Built by the database SDK test"
Span<byte> buffer = stackalloc byte[256];
int matches = 0;
while (reader.Read())
{
    if (reader.IsDBNull(0)) continue;
    if (!reader.TryCopyUtf8(0, buffer, out int size))
        throw new InvalidOperationException("Name exceeds 256 bytes.");
    if (size > 0 && buffer[0] == (byte)'o') matches++;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/databasefs/Program.fs copy-utf8 -->
```fsharp no-check reason="Built by the database SDK test"
let countMatches (reader: DbDataReader) =
    let buffer = Array.zeroCreate<byte> 256
    let mutable matches = 0
    while reader.Read() do
        if not (reader.IsDBNull(0)) then
            let mutable size = 0
            if not (reader.TryCopyUtf8(0, Span<byte>(buffer), &size)) then
                failwith "Name exceeds 256 bytes."
            if size > 0 && buffer.[0] = byte 'o' then
                matches <- matches + 1
    matches
```

The last argument gives the byte count, excluding any terminator. On success, read only the
first `size` bytes.

| Case | What happens |
|---|---|
| the value fits | returns `true`; the bytes stay valid after `Read()` or `Close()` until you overwrite the buffer |
| the buffer is too small | returns `false`, leaves the buffer untouched and reports the required size; retry on the same row |
| an empty value | succeeds with zero bytes |
| SQL NULL, or a column of another type | throws `InvalidCastException` |

Numbers and booleans need no buffer:

- `GetInt32`, `GetInt64`, `GetDouble` and `GetBoolean` read supported numeric and Boolean
  columns directly and avoid boxing. PostgreSQL parses these values directly from the result
  bytes.
- `GetValue` and `ExecuteScalar` return `object` and can box values.
- Opening a connection, executing a command and creating a reader still allocate.

### Reuse one arena for consecutive scopes

The reader stays open across rows. Each name is needed only until
its length has been added to `characters`. The temporary checker can't
verify `reader.GetString(0)`. For this case, create one arena and open
an object scope for each row. Close it before the next `Read()` and
destroy the arena after the scan.

```text
 arena "rows"   [ row 1's string ]                 scope 1 open
                ^ rewound when scope 1 closes
                [ row 2's string ]                 scope 2 reuses the space
                ^ rewound when scope 2 closes
                ...
 after the loop: rows.Destroy() frees the whole arena
```

Opening the scope is [unsafe](../../concepts/glossary.html#unsafe-and-safety-comments) because
the compiler cannot tell whether a reference to the string escapes. Storing it in an outer
object or passing it to unfinished work would leave a reference to memory the next row can
reuse. Here the first column is non-null and only a character count survives.

<!-- sample: sdk/test/fixtures/database/Program.cs row-scopes -->
```csharp no-check reason="Built by the database SDK test"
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
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/databasefs/Program.fs row-scopes -->
```fsharp no-check reason="Built by the database SDK test"
[<Safety "Only a count leaves each row scope.">]
let countCharacters (reader: DbDataReader) =
    let rows = Arena.Create(4096un)
    let mutable characters = 0
    while reader.Read() do
        use _ = rows.OpenObjectScope()
        let name = reader.GetString(0)
        characters <- characters + name.Length
    rows.Destroy()
    characters
```

If the row processing calls helpers, pass the arena and reader to a method marked
`[NoEscape]` in C# or `[<NoEscape>]` in F#. [Check row lifetimes](../errors/prove-with-contracts.html#check-row-lifetimes-with-noescape)
shows how to run [DotNetProve](../../concepts/glossary.html#dotnetprove) on that method and how
to keep a string with `CopyOut`.

<a id="choose-the-isolation-level"></a>

## Transactions

Pass an `IsolationLevel` to `BeginTransaction`, as in [Run a query](#run-a-query). Set each
command's `Transaction` to the returned object.

- Finish reading and dispose the reader before another command or a commit.
- Commit explicitly. Rollback, disposal of an unfinished transaction, or closing the
  connection discards changes.
- Use the transaction API for transaction control. Nested transactions and savepoints are
  unsupported.

The two databases treat the levels differently:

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

## Async methods

Each call has its `async` twin: `OpenAsync`, `ExecuteNonQueryAsync`, `ExecuteScalarAsync`,
`ExecuteReaderAsync`, `ReadAsync`, `BeginTransactionAsync`, `CommitAsync` and
`RollbackAsync`.

```csharp no-sample
await db.OpenAsync();
using var cmd = db.CreateCommand();
cmd.CommandText = "SELECT count(*) FROM items";
long count = (long)await cmd.ExecuteScalarAsync();
```

- Keep each connection on one worker and await operations before reusing it.
- SQLite calls can block the scheduler, the part of the library that lets other waiting work
  run.
- PostgreSQL uses nonblocking libpq with a 30-second wait limit and buffers the result.

### When a failure stops the work

In zero mode a `catch` block never runs. Instead,
[`Catch.Run`](../../concepts/glossary.html#catch.run) runs a piece of code and returns the
exception it threw. A failure in the owning `Catch.Run` or async method releases its open
readers and rolls back its unfinished transactions. Normal return still needs `using` or
`use`.

## Limits and differences

| | SQLite | PostgreSQL |
|---|---|---|
| Parameters | named: `@answer`, `AddWithValue("@answer", 42)` | numbered: `$1`, `AddWithValue(42)` in order |
| A bound integer read back with `ExecuteScalar` | `long` | `int` |
| Default isolation | Serializable | ReadCommitted |
| Waiting calls | can block the scheduler | nonblocking, 30-second wait limit |

- **Platforms**: native Linux and macOS.
- **PostgreSQL buffers the complete native result** of each query.
- **One statement per command.**
- **No nested transactions or savepoints.**
- **No connection pooling** in either provider.
- **Connection-string options**: only the PostgreSQL options listed in
  [Run a query](#run-a-query), unquoted.

<a id="run-the-tests"></a>

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of the repository.

Run `sdk/test/run.sh database` with SQLite installed. To include PostgreSQL,
set `ZERO_TEST_POSTGRES` to a **disposable test database**. The fixture
creates and drops a table named `zero_ado_fixture`. It compares visibility
on two connections before and after commit and checks rollback on failure.
Run the same C# operations against .NET 11 with
`dotnet run --project sdk/test/database-check` and add
`-p:TestPostgres=true` for PostgreSQL.

The [proofs](../errors/prove-with-contracts.html#prove-the-optional-libraries-size-checks)
check the isolation mapping, column bounds and UTF-8 buffer size.
