---
title: Use SQLite or PostgreSQL
index: 2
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
also [build the project as a .NET program](../../platforms/build-for-dotnet.html). There you use the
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

For a long import, pass a batch of names to a function. It prepares the statement once,
changes the name for each row and returns the number of rows inserted. Start with a few
hundred names per batch. The command, parameters and results are freed together when
the function returns.

**The examples with `Temporary.Open()` on this page need a newer build than SDK 0.27.0.**
Import `System` and `Microsoft.Data.Sqlite` and pass in an open connection.

<!-- sample: sdk/test/fixtures/temporarydatabase/Program.cs batch -->
```csharp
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
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydatabase/Program.fs batch -->
```fsharp no-check reason="the temporary_database SDK test builds and runs it"
let insertBatch (db: SqliteConnection) (names: string[]) =
    use scope = Temporary.Open()
    use cmd = db.CreateCommand()
    cmd.CommandText <- "INSERT INTO items(name, price) VALUES(@n, @p)"
    let name = cmd.Parameters.AddWithValue("@n", "")
    cmd.Parameters.AddWithValue("@p", 200) |> ignore
    cmd.Prepare()
    let mutable rows = 0
    for item in names do
        name.Value <- item
        rows <- rows + cmd.ExecuteNonQuery()
    rows
```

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

A zero program has no garbage collector. The command and the boxed count above use about 500 bytes.
If a server runs this query for each visitor, that memory adds up.

Keep the connection open and start a [temporary scope](../../memory/temporary/temporary-scopes.html)
inside the function that runs the statement. Create the command after opening the scope.
That way `using` or `use` disposes the command before the scope frees its memory.

<!-- sample: sdk/test/fixtures/temporarydatabase/Program.cs count -->
```csharp
static long CountItems(SqliteConnection db)
{
    using var scope = Temporary.Open();
    using var cmd = db.CreateCommand();
    cmd.CommandText = "SELECT count(*) FROM items";
    return (long)cmd.ExecuteScalar()!;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydatabase/Program.fs count -->
```fsharp no-check reason="the temporary_database SDK test builds and runs it"
let countItems (db: SqliteConnection) =
    use scope = Temporary.Open()
    use cmd = db.CreateCommand()
    cmd.CommandText <- "SELECT count(*) FROM items"
    unbox<int64> (cmd.ExecuteScalar())
```

The result of `ExecuteScalar()` is an object. The cast copies the number out of it, so
the caller can use the count after the scope closes. The SDK rejects returning the
object itself. Pass the concrete `SqliteConnection` or `NpgsqlConnection` so the SDK
can check which provider creates the command.

The [SDK test](#run-the-tests) repeats the batch, transaction, reader, count and failure
examples 100 times after a warm-up call. The number of bytes in use stays the same.

## Read a column that can be null

Calling `GetString` on a database null throws `Column is NULL.` Check `IsDBNull`
first. This function adds up the lengths of all the names, skipping nulls.

<!-- sample: sdk/test/fixtures/temporarydatabase/Program.cs reader -->
```csharp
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
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydatabase/Program.fs reader -->
```fsharp no-check reason="the temporary_database SDK test builds and runs it"
let nameLength (db: SqliteConnection) =
    use scope = Temporary.Open()
    use cmd = db.CreateCommand()
    cmd.CommandText <- "SELECT name FROM items"
    use reader = cmd.ExecuteReader()
    let mutable total = 0
    while reader.Read() do
        if not (reader.IsDBNull(0)) then
            total <- total + reader.GetString(0).Length
    total
```

Keep the reader in a `using` or `use` binding. The connection remembers its open
reader until disposal. The strings stay in memory until the function returns. For
large results, see [Read many database rows](#read-many-database-rows-without-using-more-and-more-memory).

<a id="choose-the-isolation-level"></a>

## Make several changes together

Sometimes two changes belong together: take money from one account and add it to another. If the
program stops between the two, the data is wrong. A **transaction** solves this. The changes in it
are saved together when you call `Commit()`, and if you never get there, none of them is saved.

Here the price of every item goes up by one. Import `System.Data` for
`IsolationLevel`. Start the transaction inside the scope and bind it with
`using` or `use` so that it ends before the scope closes.

<!-- sample: sdk/test/fixtures/temporarydatabase/Program.cs transaction -->
```csharp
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
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydatabase/Program.fs transaction -->
```fsharp no-check reason="the temporary_database SDK test builds and runs it"
let raisePrices (db: SqliteConnection) =
    use scope = Temporary.Open()
    use tx = db.BeginTransaction(IsolationLevel.Serializable)
    use cmd = db.CreateCommand()
    cmd.Transaction <- tx
    cmd.CommandText <- "UPDATE items SET price = price + 1"
    let rows = cmd.ExecuteNonQuery()
    tx.Commit()
    rows
```

Keep these rules in mind when you run more than one command.

- Give every command in it the transaction, as `cmd.Transaction = tx` does. If you forget,
  the command throws `Command must use the current transaction.`
- Dispose the reader before you run the next command or commit. Otherwise you get
  `An open, idle connection is required.`
- Call `Commit()` yourself. `Rollback()`, closing the connection, or leaving the `using` block without a
  commit undoes the changes.
- Use these methods, and not `BEGIN` or `COMMIT` in the SQL text. A transaction inside another one,
  and savepoints, are not supported.

The function returns the number of rows changed. The connection is ready for
another statement after the transaction ends.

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

Import `Npgsql` and open the connection once with the address of your server.

```csharp no-sample
using var db = new NpgsqlConnection(
    "Host=localhost;Database=example;Username=app");
db.Open();
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="needs a PostgreSQL server"
use db = new NpgsqlConnection(
    "Host=localhost;Database=example;Username=app")
db.Open()
```

PostgreSQL numbers the parameters (`$1`, `$2`). Supply the values in order, without
names. Here the server sends the value back. Passing 42 gives you 42 as an `int`.

<!-- sample: sdk/test/fixtures/temporarydatabase/Program.cs postgres -->
```csharp
static int Echo(NpgsqlConnection db, int value)
{
    using var scope = Temporary.Open();
    using var cmd = db.CreateCommand();
    cmd.CommandText = "SELECT $1";
    cmd.Parameters.AddWithValue(value);
    return (int)cmd.ExecuteScalar()!;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydatabase/Program.fs postgres -->
```fsharp no-check reason="the temporary_database SDK test builds and runs it"
let echo (db: NpgsqlConnection) (value: int) =
    use scope = Temporary.Open()
    use cmd = db.CreateCommand()
    cmd.CommandText <- "SELECT $1"
    cmd.Parameters.AddWithValue(value) |> ignore
    unbox<int> (cmd.ExecuteScalar())
```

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

Each async call allocates memory. A temporary scope cannot stay open across an
`await`. For repeated SQLite queries, use the [synchronous count function](#free-what-a-statement-creates).
For async work in an [HTTP server](../network/serve-http.html) handler, finish the
work before the handler returns so the server can free the request's memory.

The two databases differ in what happens while you wait. With PostgreSQL, other async work in your
program continues, and a call waits for at most 30 seconds. With SQLite, the call reads the file
directly and nothing else on that thread runs until it is done.

## When a statement fails

A failed statement throws, for example `no such table: item` when you mistype a name. With an SDK
newer than 0.27.0, you can [catch the exception](../../errors/recover-from-errors.html)
outside a temporary scope and read its message.

For a yes or no result, call `Catch.Run` inside the scope. The helper creates the
callback after the scope opens, so the scope frees both the callback and any error.
Pass a statement from your program, such as `"SELECT name FROM item"`. This one
returns `false` because the table is called `items`. Use parameters for user input.

<!-- sample: sdk/test/fixtures/temporarydatabase/Program.cs failure -->
```csharp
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
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydatabase/Program.fs failure -->
```fsharp no-check reason="the temporary_database SDK test builds and runs it"
let runQuery (db: SqliteConnection) (sql: string) =
    let error = Catch.Run(Action(fun () ->
        let cmd = db.CreateCommand()
        cmd.CommandText <- sql
        cmd.ExecuteScalar() |> ignore
        cmd.Dispose()))
    match error with null -> true | _ -> false

let tryQuery (db: SqliteConnection) (sql: string) =
    use scope = Temporary.Open()
    runQuery db sql
```

On success, the callback disposes the command. On failure, `Catch.Run` closes
any readers opened inside it, rolls back unfinished transactions and returns the
error to the helper. Only the boolean leaves the scope. The same cleanup runs
when an async method fails.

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
for days, see [Read many database rows](#read-many-database-rows-without-using-more-and-more-memory).

## Read many database rows without using more and more memory

In a .NET program you can call `reader.GetString(0)` a million times and forget about the strings,
because the garbage collector frees them. A zero program has no garbage collector. Each string stays
in memory until the program ends, so a long query, or a server that runs a query for every request,
uses more and more memory.

This part shows two ways to read all the rows and keep the memory the same. They work with SQLite and
with PostgreSQL. 

| Your loop needs | Use |
|---|---|
| to look at the characters of a text, and not a `string` object | [one buffer for all rows](#read-into-one-buffer) |
| a real `string`, for example to pass to other code | [one arena, emptied after each row](#free-the-strings-after-each-row) |
| only numbers and booleans | nothing special: see [Numbers need no memory](#numbers-need-no-memory) |

If your program already frees everything after each request, with a
[temporary scope](../../memory/temporary/temporary-scopes.html) or an
[object scope](../../reference/glossary.html#object-scope) around the whole request, the strings of a
short query are freed with the rest. Then you need neither of these.

<a id="reuse-a-buffer"></a>

### Read into one buffer

A **buffer** is a block of memory that you make once and fill again for every row. Two methods copy a
column into it instead of making a new object:

| Method | Reads | SQLite columns | PostgreSQL columns |
|---|---|---|---|
| `TryCopyUtf8` | text, as UTF-8 bytes | `TEXT` | `text`, `varchar`, `char` and `name` |
| `TryCopyBytes` | binary data | `BLOB` | `bytea`, in the server's default format (hex) |

They are additions of this library. .NET's `DbDataReader` doesn't have them.

This example counts the names that start with a small `o`. The first column of the query holds the
name, and no name is longer than 256 bytes:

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

<div class="lang-text" data-lang="csharp">

`stackalloc byte[256]` makes room for 256 bytes in the method's own memory, which is given back when
the method returns. It stands before the loop, so there is one buffer for all rows.

</div>

<div class="lang-text" data-lang="fsharp">

`Array.zeroCreate<byte> 256` makes one array of 256 bytes. It stands before the loop, so there is one
buffer for all rows.

</div>

`TryCopyUtf8` puts the bytes of the name in the buffer and their number in `size`. Read only the first
`size` bytes, because what comes after them is left over from an earlier, longer name. The bytes
are UTF-8, in which every plain English letter is one byte, so comparing the first byte with `o` is
correct.

What can happen in a call:

| Case | Result |
|---|---|
| The value fits | `true`. The bytes stay in the buffer until you write over them, also after the next `Read()` or `Close()`. |
| The buffer is too small | `false`. The buffer is unchanged and `size` is the size you need. You can call it again for the same row with a larger buffer. |
| The value is empty | `true`, with a `size` of zero |
| The column is null, or has another type | The call throws `InvalidCastException`. This is why the loop asks `IsDBNull` first. |

<a id="reuse-one-arena-for-consecutive-scopes"></a>

### Free the strings after each row

If you need a real `string`, let it be made in an **arena**. An arena is a block of memory that gives
out pieces from front to back, and can take them all back at once. An **object scope** is a block of
code whose new objects come from an arena. When the block ends, those objects are gone and the arena
is empty again.

So make one arena before the loop, and open an object scope in it for each row:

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

The example adds up the lengths of all names. The string is needed only until its length has been
added. Look at how each row's string goes into the same place in the arena:

```text
 row 1    arena: [ "one"             ]     scope opens, string is made
          arena: [                   ]     scope ends, arena is empty
 row 2    arena: [ "two"             ]     same place again
          arena: [                   ]
 ...
 after the loop, Destroy() gives the arena's memory back to the system
```

The reader itself was made before the loop, outside the scope, so it stays valid from row to row.

<div class="lang-text" data-lang="csharp">

`OpenObjectScope` is in an `unsafe` block. It means that you promise something the compiler can't
check: nothing keeps a reference to the string after the scope has ended. Here only a number leaves
the block, so the promise holds.

</div>

<div class="lang-text" data-lang="fsharp">

The attribute `[<Safety "...">]` says why the code is right. You promise something the compiler can't
check: nothing keeps a reference to the string after the scope has ended. Here only a number leaves
the loop's body, so the promise holds.

</div>

It would be broken if you put the string in a list that was made outside, or passed it to work that is
still running when the row is done. The next row would then write over the string.
To keep one of the strings, [copy it out of the arena](../text/keep-a-string.html).

A build newer than SDK 0.27.0 can check [a temporary scope around the whole query](#read-a-column-that-can-be-null).
Here the reader lives across many scopes, one per row. The SDK can't check a call to
`GetString` on that older reader, so this example uses an arena.

To have the lifetimes in such a method checked, give it the arena and the reader as parameters and
mark it with `[NoEscape]`. [Check row lifetimes](../../errors/prove/prove-more.html#check-row-lifetimes-with-noescape)
shows this with the DotNetProve tool.

### Numbers need no memory

`GetInt32`, `GetInt64`, `GetDouble` and `GetBoolean` return the value directly and make no object. Use
them for numbers and booleans.

`GetValue` and `ExecuteScalar` return an `object`, so they make one for each value. That is fine for a
single value, but not in a long loop.

### What still takes memory

- Opening a connection, running a command and making a reader allocate a few objects each time. Do
  these outside the loop over the rows.
- PostgreSQL loads the whole result of a query into memory before you read the first row. If a query
  can return very many rows, add a `LIMIT` to it and read the rows in parts. SQLite reads row by
  row. Closing the reader frees the database's own copy of the result.

[Memory without a GC](../../memory/index.html) explains arenas and scopes from the beginning.

<a id="run-the-tests"></a>

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

This section is for people working on zero-csharp itself, with a clone of the repository.

Run `sdk/test/run.sh database` with SQLite installed. Run
`sdk/test/run.sh temporary_database` with SQLite and libpq installed to check the
temporary examples in C# and F#. To include PostgreSQL,
set `ZERO_TEST_POSTGRES` to a **disposable test database**. The fixture
creates and drops a table named `zero_ado_fixture`. It compares visibility
on two connections before and after commit and checks rollback on failure.
Run the same C# operations against .NET 11 with
`dotnet run --project sdk/test/database-check` and add
`-p:TestPostgres=true` for PostgreSQL.

The [proofs](../../errors/prove/library-proofs.html#prove-the-optional-libraries-size-checks)
check the isolation mapping, column bounds and UTF-8 buffer size.
