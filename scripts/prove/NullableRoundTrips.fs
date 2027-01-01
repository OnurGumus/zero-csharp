// Preserve both the presence bit and the payload, including a present zero.
module NullableRoundTrips

open System

type ProveAttribute() = inherit Attribute()

[<Prove>]
let viaOption (present: bool) (value: int) =
    let source = if present then Nullable value else Nullable<int>()
    let copy = source |> ZeroOptions.Option.ofNullable |> ZeroOptions.Option.toNullable
    copy.HasValue = present && (not present || copy.GetValueOrDefault() = value)

[<Prove>]
let viaValueOption (present: bool) (value: int) =
    let source = if present then Nullable value else Nullable<int>()
    let copy = source |> ZeroOptions.ValueOption.ofNullable |> ZeroOptions.ValueOption.toNullable
    copy.HasValue = present && (not present || copy.GetValueOrDefault() = value)
