module Program

open System
open System.Data
open System.Data.Common
open Microsoft.Data.Sqlite
open Npgsql

// docs:count
let countItems (db: SqliteConnection) =
    use scope = Temporary.Open()
    use cmd = db.CreateCommand()
    cmd.CommandText <- "SELECT count(*) FROM items"
    unbox<int64> (cmd.ExecuteScalar())
// docs:end

// docs:batch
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
// docs:end

// docs:transaction
let raisePrices (db: SqliteConnection) =
    use scope = Temporary.Open()
    use tx = db.BeginTransaction(IsolationLevel.Serializable)
    use cmd = db.CreateCommand()
    cmd.Transaction <- tx
    cmd.CommandText <- "UPDATE items SET price = price + 1"
    let rows = cmd.ExecuteNonQuery()
    tx.Commit()
    rows
// docs:end

// docs:postgres
let echo (db: NpgsqlConnection) (value: int) =
    use scope = Temporary.Open()
    use cmd = db.CreateCommand()
    cmd.CommandText <- "SELECT $1"
    cmd.Parameters.AddWithValue(value) |> ignore
    unbox<int> (cmd.ExecuteScalar())
// docs:end

// docs:failure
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
// docs:end

// docs:reader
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
// docs:end

#if REJECT
let mutable saved: obj = null
let badSave (db: SqliteConnection) =
    use scope = Temporary.Open()
    use cmd = db.CreateCommand()
    saved <- cmd.ExecuteScalar()

let badText (db: SqliteConnection) =
    use scope = Temporary.Open()
    use cmd = db.CreateCommand()
    use reader = cmd.ExecuteReader()
    reader.GetString(0)

let badOwner (cmd: DbCommand) (sql: string) =
    use scope = Temporary.Open()
    cmd.CommandText <- sql.Trim()

let badBase (db: DbConnection) =
    use scope = Temporary.Open()
    db.CreateCommand() |> ignore

let badAsync (db: SqliteConnection) =
    use scope = Temporary.Open()
    use cmd = db.CreateCommand()
    cmd.ExecuteScalarAsync() |> ignore

let badReader (db: SqliteConnection) =
    use scope = Temporary.Open()
    use cmd = db.CreateCommand()
    cmd.ExecuteReader() |> ignore

let badTx (db: SqliteConnection) =
    use scope = Temporary.Open()
    db.BeginTransaction() |> ignore

let badParameter (param: DbParameter) =
    use scope = Temporary.Open()
    param.Value <- 42
#endif

[<EntryPoint>]
let main _ =
    use db = new SqliteConnection("Data Source=:memory:")
    db.Open()
    use create = db.CreateCommand()
    create.CommandText <- "CREATE TABLE items(name TEXT, price INTEGER)"
    create.ExecuteNonQuery() |> ignore
    let names = [| "Soup"; "Bread" |]
    let mutable before = 0L
    for i in 0 .. 100 do
        if insertBatch db names <> 2 || raisePrices db <> 2 then exit 1
        if not (tryQuery db "INSERT INTO items VALUES(NULL, 201)") then exit 9
        if nameLength db <> 9 || countItems db <> 3L then exit 2
        if tryQuery db "SELECT name FROM item" then exit 3
        if not (tryQuery db "DELETE FROM items WHERE price = 201") then exit 4
        if countItems db <> 0L then exit 4
        if i = 0 then before <- GC.GetTotalAllocatedBytes()
    if GC.GetTotalAllocatedBytes() <> before then exit 5
    let source = Environment.GetEnvironmentVariable("ZERO_TEST_POSTGRES")
    if not (String.IsNullOrEmpty(source)) then
        use pg = new NpgsqlConnection(source)
        pg.Open()
        if echo pg 42 <> 42 then exit 6
        before <- GC.GetTotalAllocatedBytes()
        for i in 0 .. 99 do
            if echo pg i <> i then exit 7
        if GC.GetTotalAllocatedBytes() <> before then exit 8
        Console.WriteLine("PostgreSQL passed")
    Console.WriteLine("SQLite passed")
    0
