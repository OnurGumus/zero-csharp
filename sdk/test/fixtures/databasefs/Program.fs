module Program

open System.Data
#if POSTGRES
open Npgsql
#else
open Microsoft.Data.Sqlite
#endif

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
    printfn "database passed"
    0
