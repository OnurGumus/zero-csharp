module NullChecks

open System
open Rates

[<Prove>]
let isNotNullIsComplement (value: obj) =
    isNotNull value <> isNull value

[<Prove>]
let fallbackWhenNull (value: obj) (fallback: obj) =
    let chosen = defaultIfNull fallback value
    if isNull value then obj.ReferenceEquals(fallback, chosen)
    else obj.ReferenceEquals(value, chosen)
