// The F# cases of `check.sh --self-test`: F#'s :?> casts with unbox.any,
// which C# never emits to an interface or System.ValueType.
module FsCases

open System

[<AttributeUsage(AttributeTargets.Method)>]
type NoAllocAttribute() =
    inherit Attribute()

// Bad: unbox.any to an interface or System.ValueType is a castclass, and
// returns the box.
[<NoAlloc>]
let AsInterface (x: int) : IComparable = box x :?> IComparable

[<NoAlloc>]
let AsValueType (x: int) : ValueType = box x :?> ValueType

// Fine: unboxed straight back to a struct.
[<NoAlloc>]
let AsInt (x: int) : int = box x :?> int
