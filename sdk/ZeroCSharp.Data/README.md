# ZeroCSharp.Data

Common ADO.NET types for native zero03 programs. Reference
`ZeroCSharp.Data.Sqlite` or `ZeroCSharp.Data.PostgreSql` at your SDK version
to get this package automatically. On .NET use the platform's System.Data.Common.

Use one command or reader at a time per connection. Bind parameters with
`AddWithValue`, pass `DBNull.Value` for a SQL null, and dispose readers before
committing. Set `cmd.Transaction` to the transaction returned by
`db.BeginTransaction(level)`. Commit explicitly. Disposal rolls back an
unfinished transaction. If rollback fails during disposal while the transaction
is still active, disposal detaches it and attempts to close the connection.
Keep the connection, commands and transaction in
scopes that outlive their use, including pending async calls.

The subset includes DbConnection, DbTransaction, DbCommand, DbDataReader,
parameters, ConnectionState and IsolationLevel. No provider factories,
DataSet, adapters, ORM, connection pool or distributed transactions.

For repeated reads, reuse a byte buffer with `reader.TryCopyUtf8(ordinal,
buffer, out int size)` for text or `TryCopyBytes` for blobs. Both report
the required byte count and leave a short buffer unchanged. Check
`IsDBNull` first. The copy survives closing the reader. Ordinary strings
and arrays live in the current object scope, so use a request or row
scope to reclaim them in zero mode.
