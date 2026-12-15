module RowsFs

open System.Data.Common

// docs:row-copy
[<NoEscape; Safety "Only the copy leaves the row scope">]
let keepCopy (arena: Arena) (reader: DbDataReader) =
    use row = arena.OpenObjectScope()
    row.CopyOut(reader.GetString(0))
// docs:end
