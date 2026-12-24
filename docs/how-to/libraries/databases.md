---
title: Use SQLite or PostgreSQL
index: 6
---

# Use SQLite or PostgreSQL

This page shows how to store records in a database from a zero program and read them back. The
first example makes a small SQLite table with one item in it. After that come PostgreSQL,
transactions and async calls.

SQLite keeps a whole database in one file and needs no server, so it is the simplest choice for a
program that runs on one machine. PostgreSQL is a server that several programs and machines can use
at the same time.

If you have used `Microsoft.Data.Sqlite` or `Npgsql` in .NET, you already know the classes:
`SqliteConnection` and `NpgsqlConnection`, with the same commands, parameters and readers. The zero
packages have the most used part of them. They work in C# and F#, on Linux and macOS.

## Install SQLite and its package

The package is a thin layer over SQLite's own C library, so that library must be on your machine.
You need SQLite 3.37 or later. On the machine where the program runs, the library must be installed
too.

```bash
sudo apt install libsqlite3-dev     # Debian or Ubuntu
brew install sqlite                 # macOS
```

Then add the package to your project file, inside `<Project>`. You need SDK 0.25.0 or later.

```xml
<ItemGroup Condition="'$(ZeroTarget)' != 'dotnet'">
  <PackageReference Include="ZeroCSharp.Data.Sqlite" Version="$(ZeroSdkVersion)" />
</ItemGroup>
```

`$(ZeroSdkVersion)` is the version of the SDK your project uses. The `Condition` matters only if you
also [build the project as a .NET program](../platforms/build-for-dotnet.html). There you use the
original `Microsoft.Data.Sqlite` package instead, and the same code works.

On a Mac there is one more step. Homebrew puts SQLite in a folder of its own, where the build
doesn't look, so the build stops with an error like this:

```text
error ZERO010: The C library 'sqlite3' (ZeroLinkLibrary) wasn't found for
osx-arm64: looked for libsqlite3.tbd or libsqlite3.dylib in /opt/homebrew/lib,
/usr/local/lib. Install it, add its folder to ZeroLibraryPath, or give the
file's path.
```

Tell the build where the folder is, in the same project file:

```xml
<PropertyGroup>
  <ZeroLibraryPath>/opt/homebrew/opt/sqlite/lib</ZeroLibraryPath>
</PropertyGroup>
```

## Store a record and read it back

Put this in `Program.cs` or `Program.fs`. It opens the file `shop.db`, or makes it if it isn't
there, adds one item, and prints every item in the table:

```csharp no-sample
using System;
using Microsoft.Data.Sqlite;

using var db = new SqliteConnection("Data Source=shop.db");
db.Open();

using var create = db.CreateCommand();
create.CommandText =
    "CREATE TABLE IF NOT EXISTS items (name TEXT, price INTEGER)";
create.ExecuteNonQuery();

using var insert = db.CreateCommand();
insert.CommandText = "INSERT INTO items VALUES (@name, @price)";
insert.Parameters.AddWithValue("@name", "Soup");
insert.Parameters.AddWithValue("@price", 450);
insert.ExecuteNonQuery();

using var query = db.CreateCommand();
query.CommandText = "SELECT name, price FROM items";
using var reader = query.ExecuteReader();
while (reader.Read())
    Console.WriteLine($"{reader.GetString(0)}: {reader.GetInt32(1)}");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
open Microsoft.Data.Sqlite

let run () =
    use db = new SqliteConnection("Data Source=shop.db")
    db.Open()

    use create = db.CreateCommand()
    create.CommandText <-
        "CREATE TABLE IF NOT EXISTS items (name TEXT, price INTEGER)"
    create.ExecuteNonQuery() |> ignore

    use insert = db.CreateCommand()
    insert.CommandText <- "INSERT INTO items VALUES (@name, @price)"
    insert.Parameters.AddWithValue("@name", "Soup") |> ignore
    insert.Parameters.AddWithValue("@price", 450) |> ignore
    insert.ExecuteNonQuery() |> ignore

    use query = db.CreateCommand()
    query.CommandText <- "SELECT name, price FROM items"
    use reader = query.ExecuteReader()
    while reader.Read() do
        printfn "%s: %d" (reader.GetString 0) (reader.GetInt32 1)

run ()
```

Run it twice with `dotnet run`. The first run prints one line, and the second prints two, because the
item from the first run is still in the file:

```text
Soup: 450
Soup: 450
```

Each statement gets its own command. What the calls do:

- **`ExecuteNonQuery()`** runs a statement that returns no rows, such as `CREATE`, `INSERT`, `UPDATE`
  or `DELETE`. Its result is the number of rows that changed.
- **`ExecuteReader()`** runs a query and returns a reader. The reader starts before the first row.
  `Read()` moves it to the next row, and returns `false` when there are no more.
- **`GetString(0)` and `GetInt32(1)`** read the columns of the current row. Columns are numbered from
  zero, in the order in which the query names them.
- **`using`** (`use` in F#) closes the connection, the commands and the reader at the end.

This program does its work once and ends. `using` closes things, but it doesn't free their memory. If your
program keeps running, open the connection once and write each statement as a function that
[frees what it creates](#free-what-a-statement-creates).

<a id="bind-a-value"></a>

## Pass values as parameters

`@name` and `@price` in the example are **parameters**: places in the statement that you fill with
values from your program. Always pass values this way. If you build the statement by joining strings
instead, a name with a quote in it breaks the statement, and a user can add SQL of their own to it.

A parameter can be an integer, a double, a boolean, a string or a byte array. For a database null,
pass `DBNull.Value`.

To run one statement many times, keep the command and change only the values:

```csharp no-sample
insert.Prepare();
insert.Parameters[0].Value = "Bread";
insert.Parameters[1].Value = 200;
insert.ExecuteNonQuery();
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="continues the insert command above"
insert.Prepare()
insert.Parameters[0].Value <- "Bread"
insert.Parameters[1].Value <- 200
insert.ExecuteNonQuery() |> ignore
```

`Prepare()` lets the database read the statement once and use it again.

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** Each run leaves about 370 bytes: the result, and copies of the values, which are
kept beside the command. For a long import, make the command inside an [object scope](#free-what-a-statement-creates),
run it for a few hundred rows, and start again with a new scope.

</div>

<a id="run-a-query"></a>

## Get a single value

When a query returns one value, such as a count, call `ExecuteScalar()` on the command. It returns the
first column of the first row, so you need no reader:

```csharp no-sample
using var count = db.CreateCommand();
count.CommandText = "SELECT count(*) FROM items";
long items = (long)count.ExecuteScalar();
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="uses the connection above"
use count = db.CreateCommand()
count.CommandText <- "SELECT count(*) FROM items"
let items = unbox<int64> (count.ExecuteScalar())
```

The result is an `object`, so you cast it. SQLite's integers always come back as `long`, also when
the value would fit in an `int`.

## Free what a statement creates

A zero program has no garbage collector. The command, its parameters and the result of the query above stay in
memory until the program ends, about 500 bytes each time. In a server that counts the items for every
visitor, they add up.

So run the statement in an **object scope**. While the scope is open, new objects go into an
[arena](../../concepts/glossary.html#arena), a block of memory that you make once. When it closes, they are all
freed, and the next call uses the same memory:

```csharp no-sample
static long CountItems(Arena work, SqliteConnection db)
{
    Arena.ObjectScope scope;
    // SAFETY: only a number leaves the block.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
    {
        using var count = db.CreateCommand();
        count.CommandText = "SELECT count(*) FROM items";
        return (long)count.ExecuteScalar();
    }   // the command and its result are freed here
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
open System
open Microsoft.Data.Sqlite

[<Safety "only a number leaves the scope">]
let countItems (work: Arena) (db: SqliteConnection) =
    arena work {
        use count = db.CreateCommand()
        count.CommandText <- "SELECT count(*) FROM items"
        return unbox<int64> (count.ExecuteScalar())
    }   // the command and its result are freed here
```

Make the arena where you open the connection, and pass both to every call:

```csharp no-sample
Arena work = Arena.Create(16 * 1024);   // made once
Console.WriteLine(CountItems(work, db));
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let work = Arena.Create(16un * 1024un)   // made once
Console.WriteLine(countItems work db)
```

We called it 100 times, and the heap grew 0 bytes. An `INSERT` with parameters and a transaction work in the same
way.

- **The connection stays outside.** Open it once, before the first scope, because it lives longer.
- **A number can leave the function.** To return a string, copy it out: `return scope.CopyOut(reader.GetString(0));`
  in C#. In F#, `return` copies it.
- **One call at a time for each arena.** Give each thread, and each task or fiber that can wait in the
  middle, [an arena of its own](../concurrency/protect-shared-data.html#give-each-thread-its-own-arena).
- A [temporary scope](../memory/temporary-scopes.html) would be simpler, but the SDK can't check a command in it and
  stops with `ZERO036`.

## Read a column that can be null

A column that holds a database null has no text or number to return, and `GetString` throws
`Column is NULL.` Ask first:

```csharp no-sample
string name = reader.IsDBNull(0) ? "(no name)" : reader.GetString(0);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="reads the row of the reader above"
let name = if reader.IsDBNull 0 then "(no name)" else reader.GetString 0
```

<a id="choose-the-isolation-level"></a>

## Make several changes together

Sometimes two changes belong together: take money from one account and add it to another. If the
program stops between the two, the data is wrong. A **transaction** solves this. The changes in it
are saved together when you call `Commit()`, and if you never get there, none of them is saved.

This example needs no table. It runs one query inside a transaction, in a database that exists only
in memory (`:memory:`), so you can try it without leaving a file behind:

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

`answer` is 42. The rules for a transaction are:

- Give every command in it the transaction, as `cmd.Transaction = tx` does. If you forget,
  the command throws `Command must use the current transaction.`
- Dispose the reader before you run the next command or commit. Otherwise you get
  `An open, idle connection is required.`
- Call `Commit()` yourself. `Rollback()`, closing the connection, or leaving the `using` block without a
  commit undoes the changes.
- Use these methods, and not `BEGIN` or `COMMIT` in the SQL text. A transaction inside another one,
  and savepoints, are not supported.

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** A transaction with one command leaves about 1.8 KB. Put all of it, from
`BeginTransaction` to `Commit`, in a function with an [object scope](#free-what-a-statement-creates). Open the connection
outside.

</div>

The argument of `BeginTransaction` is the **isolation level**. It says how much this transaction sees
of what other connections change at the same time. If you leave it out, you get the database's
default: `Serializable` for SQLite and `ReadCommitted` for PostgreSQL. SQLite has only one level,
and PostgreSQL has three:

| You ask for | SQLite gives | PostgreSQL gives |
|---|---|---|
| nothing, or `Unspecified` | `Serializable` | `ReadCommitted` |
| `ReadUncommitted` | `Serializable` | reports `ReadUncommitted`, behaves like `ReadCommitted` |
| `ReadCommitted` | `Serializable` | `ReadCommitted` |
| `RepeatableRead` | `Serializable` | `RepeatableRead` |
| `Snapshot` | an error | reports `Snapshot`, uses `RepeatableRead` |
| `Serializable` | `Serializable` | `Serializable` |
| `Chaos`, or an unknown value | an error | an error |

In SQLite, only one connection can write at a time. A transaction takes that right when it begins
(`BEGIN IMMEDIATE`), and not at its first change. The table describes connections with a private
cache, which is what this package uses.

## Connect to PostgreSQL

Install PostgreSQL's C client library, called `libpq`, on the machine that builds the program and on
the one that runs it:

```bash
sudo apt install libpq-dev     # Debian or Ubuntu
brew install libpq             # macOS
```

Reference `ZeroCSharp.Data.PostgreSql` in place of the SQLite package, or beside it if you need both.
If the build doesn't find the library, set `ZeroLibraryPath` to its folder, as for SQLite. In a build
for .NET, the original package is `Npgsql`.

Two things change in the code. You connect with the address of the server, and the parameters in a
statement are numbers (`$1`, `$2`), which you fill in order and without names:

```csharp no-sample
using var db = new Npgsql.NpgsqlConnection(
    "Host=localhost;Database=example;Username=app");
db.Open();
using var cmd = db.CreateCommand();
cmd.CommandText = "SELECT $1";
cmd.Parameters.AddWithValue(42);
int answer = (int)cmd.ExecuteScalar();
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="needs a PostgreSQL server"
use db = new Npgsql.NpgsqlConnection(
    "Host=localhost;Database=example;Username=app")
db.Open()
use cmd = db.CreateCommand()
cmd.CommandText <- "SELECT $1"
cmd.Parameters.AddWithValue(42) |> ignore
let answer = unbox<int> (cmd.ExecuteScalar())
```

An `int` comes back as an `int` here, and not as a `long`.

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** As with SQLite, open the connection once, and run each command in a function with an
[object scope](#free-what-a-statement-creates).

</div>

The connection string can have these options: Host, Port, Database, Username, Password, SSL Mode,
Root Certificate and Application Name. Write the values without quotes. `libpq` checks the password
and encrypts the connection.

<a id="async-methods"></a>

## Use the async methods

Every call that may wait has an async twin: `OpenAsync`, `ExecuteNonQueryAsync`,
`ExecuteScalarAsync`, `ExecuteReaderAsync`, `ReadAsync`, `BeginTransactionAsync`, `CommitAsync` and
`RollbackAsync`.

```csharp no-sample
await db.OpenAsync();
using var cmd = db.CreateCommand();
cmd.CommandText = "SELECT count(*) FROM items";
long count = (long)await cmd.ExecuteScalarAsync();
```

Wait for one call to finish before you start the next one on the same connection, and use a
connection from one thread only.

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** With SQLite, a command with one async call leaves about 630 bytes. An object scope can't
free them, because it must not stay open across an `await`. With SQLite, use the methods without `Async` in an
[object scope](#free-what-a-statement-creates). You lose nothing, because the async ones don't let other work run either.
In a handler of the [HTTP server](../network/serve-http.html), the server frees everything after each request.

</div>

The two databases differ in what happens while you wait. With PostgreSQL, other async work in your
program continues, and a call waits for at most 30 seconds. With SQLite, the call reads the file
directly and nothing else on that thread runs until it is done.

## When a statement fails

A failed statement throws, for example `no such table: item` when you mistype a name. In a zero
program a `catch` block never runs, and an exception ends the program with its message. To go on
after a failure, run the work inside [`Catch.Run`](../../concepts/glossary.html#catch.run), which
returns the exception as a value, or `null` when nothing went wrong:

```csharp no-sample
Exception error = Catch.Run(() =>
{
    using var cmd = db.CreateCommand();
    cmd.CommandText = "SELECT name FROM item";
    cmd.ExecuteScalar();
});
if (error != null)
    Console.WriteLine(error.Message);   // no such table: item
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let error =
    Catch.Run(fun () ->
        use cmd = db.CreateCommand()
        cmd.CommandText <- "SELECT name FROM item"
        cmd.ExecuteScalar() |> ignore)
if not (isNull error) then
    printfn "%s" error.Message // no such table: item
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** The command, the function and the exception stay, about 650 bytes. Put the
`Catch.Run` inside an [object scope](#free-what-a-statement-creates), and not around it: an exception that leaves the scope
also leaves its objects in the arena.

</div>

When `Catch.Run`, or an async method, ends this way, the readers opened inside it are closed and its
unfinished transactions are rolled back. When the code ends normally, `using` or `use` does this work,
so you still need it.

## Limits and differences

| | SQLite | PostgreSQL |
|---|---|---|
| Parameters | named: `@answer`, `AddWithValue("@answer", 42)` | numbered: `$1`, `AddWithValue(42)` in order |
| An integer parameter read back with `ExecuteScalar` | `long` | `int` |
| Isolation level when you ask for none | `Serializable` | `ReadCommitted` |
| Connection string | only `Data Source`: a file name or `:memory:` | the options listed above |
| While a call waits | nothing else on the thread runs | other async work runs, for at most 30 seconds |
| Result of a query | read row by row | the whole result is loaded into memory first |

- The packages work on Linux and macOS only.
- A command holds one statement. Two give the error `Use one SQL statement per command.`
- There is no connection pool. Every `Open()` makes a new connection. In a server, keep connections
  open and use them again, instead of opening one for each request.
- Both packages bring in `ZeroCSharp.Data`, which has the types they share, in `System.Data` and
  `System.Data.Common`. You don't need to reference it yourself.

Every string you read from a reader is a new object, and in a zero program nothing frees it by
itself. For a few thousand rows that is rarely a problem. If you read many rows, or your program runs
for days, see [Read many database rows](read-many-database-rows.html).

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

The [proofs](../errors/library-proofs.html#prove-the-optional-libraries-size-checks)
check the isolation mapping, column bounds and UTF-8 buffer size.
