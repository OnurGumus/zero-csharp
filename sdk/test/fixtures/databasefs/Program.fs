module Program

open System
open System.Data
open System.Data.Common
#if POSTGRES
open Npgsql
#else
open Microsoft.Data.Sqlite
#endif

// docs:row-scopes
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
// docs:end

// docs:copy-utf8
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
// docs:end

[<EntryPoint>]
let main _ =
#if POSTGRES
    use db = new NpgsqlConnection(System.Environment.GetEnvironmentVariable("ZERO_TEST_POSTGRES"))
    db.Open()
    use tx = db.BeginTransaction(IsolationLevel.RepeatableRead)
    use cmd = db.CreateCommand()
    cmd.Transaction <- tx
    cmd.CommandText <- "SELECT $1"
    cmd.Parameters.AddWithValue(42) |> ignore
    if unbox<int> (cmd.ExecuteScalar()) <> 42 then failwith "scalar"
    tx.Commit()
#else
    // docs:sqlite
    use db = new SqliteConnection("Data Source=:memory:")
    db.Open()
    use tx = db.BeginTransaction(IsolationLevel.Serializable)
    use cmd = db.CreateCommand()
    cmd.Transaction <- tx
    cmd.CommandText <- "SELECT @answer"
    cmd.Parameters.AddWithValue("@answer", 42) |> ignore
    if unbox<int64> (cmd.ExecuteScalar()) <> 42L then failwith "scalar"
    tx.Commit()
    // docs:end
#endif
    use names = db.CreateCommand()
    names.CommandText <- "SELECT 'one' UNION ALL SELECT 'two'"
    use first = names.ExecuteReader()
    if countCharacters first <> 6 then failwith "scopes"
    first.Close()
    use second = names.ExecuteReader()
    if countMatches second <> 1 then failwith "UTF-8"
    printfn "database passed"
    0
