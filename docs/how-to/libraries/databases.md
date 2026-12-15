---
title: SQLite and PostgreSQL
index: 7
---

# SQLite and PostgreSQL

To keep data between runs, use a SQLite file. To share a database across
processes and machines, connect to PostgreSQL. Both providers offer a subset
of ADO.NET for C# and F# on native Linux and macOS.

## Install one provider

With SDK 0.25.0 or later, install the provider you need from NuGet at the
same version as the SDK. For SQLite, add this reference to your project.

```xml
<ItemGroup Condition="'$(ZeroTarget)' != 'dotnet'">
  <PackageReference Include="ZeroCSharp.Data.Sqlite" Version="$(ZeroSdkVersion)" />
</ItemGroup>
```

For PostgreSQL, use `ZeroCSharp.Data.PostgreSql` in the same reference.
Each provider brings in `ZeroCSharp.Data`, which supplies the common types
in `System.Data` and `System.Data.Common`. The two providers are independent.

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
Check `IsDBNull(i)` before reading a nullable column.

## Read many rows without growing the heap

Closing a reader releases its native result. The strings and byte arrays
you read from it have a separate lifetime. In zero mode, `GetString` and
`GetValue` allocate copies of text and blobs in the current object scope.
Without a scope those objects stay on the heap for the life of the program.
If a request already has an [object scope](../../concepts/memory.html),
you can use it for the whole query.

For a long scan, reuse a buffer or open a scope per row. Both approaches
work with SQLite and PostgreSQL. PostgreSQL still buffers the complete
native result. Limit the query or fetch batches to bound that memory too.

### Reuse a buffer

These zero03 methods on `DbDataReader` copy into a `Span<byte>` you supply.
They allocate no managed objects on successful reads or short buffers.

| Method | SQLite | PostgreSQL |
|---|---|---|
| `TryCopyUtf8` | TEXT | text, varchar, char and name |
| `TryCopyBytes` | BLOB | bytea with the default hex output |

The last argument gives the byte count, excluding any terminator. On
success, read only the first `size` bytes. Those bytes remain valid after
`Read()` or `Close()` until you overwrite the buffer. If the buffer is
too small, the method returns `false`, leaves it untouched and reports the
required size. Retry on the same row. Empty values succeed with zero bytes.
A SQL NULL or a mismatched type throws `InvalidCastException`.

This example counts names starting with a lowercase `o`. The first column
contains at most 256 UTF-8 bytes per name. C# puts the buffer on the stack.
F# allocates one array before the loop.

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

Use `GetInt32`, `GetInt64`, `GetDouble` and `GetBoolean` directly for
supported numeric and Boolean columns. They avoid boxing. PostgreSQL
parses these values directly from the result bytes. `GetValue` and
`ExecuteScalar` return `object` and can box values. Opening a connection,
executing a command and creating a reader still allocate.

### Reuse one arena for consecutive scopes

When you need a string, create the arena once. Each iteration opens a
scope and closes it before the next `Read()`. Closing the scope rewinds
the arena to its position on entry. Anything allocated earlier survives.
Destroy the arena once after the loop.

Opening the scope is unsafe because the compiler cannot tell whether a
reference to the string escapes. Storing it in an outer object or passing
it to unfinished work would leave a reference to memory the next row can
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
shows how to run DotNetProve on that method and how to keep a string with `CopyOut`.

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
