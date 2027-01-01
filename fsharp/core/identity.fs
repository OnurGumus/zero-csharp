// Adapted from dotnet/fsharp (Microsoft, MIT).

namespace Microsoft.FSharp.Collections

#nowarn "51" "77"

open Microsoft.FSharp.Core
open System.Collections.Generic

open Microsoft.FSharp.Core.Operators

module NonStructuralComparison =
    let inline equal (x: ^T) (y: ^T) =
        (^T: (static member (=) : ^T * ^T -> bool) (x,y))
        when ^T : int = LanguagePrimitives.GenericEquality x y
        when ^T : int64 = LanguagePrimitives.GenericEquality x y
        when ^T : float = LanguagePrimitives.GenericEquality x y
        when ^T : float32 = LanguagePrimitives.GenericEquality x y
        when ^T : string = LanguagePrimitives.GenericEquality x y
        when ^T : bool = LanguagePrimitives.GenericEquality x y
        when ^T : byte = LanguagePrimitives.GenericEquality x y
        when ^T : sbyte = LanguagePrimitives.GenericEquality x y
        when ^T : int16 = LanguagePrimitives.GenericEquality x y
        when ^T : uint16 = LanguagePrimitives.GenericEquality x y
        when ^T : uint32 = LanguagePrimitives.GenericEquality x y
        when ^T : uint64 = LanguagePrimitives.GenericEquality x y
        when ^T : char = LanguagePrimitives.GenericEquality x y
        when ^T : decimal = LanguagePrimitives.GenericEquality x y
        when ^T : nativeint = LanguagePrimitives.GenericEquality x y
        when ^T : unativeint = LanguagePrimitives.GenericEquality x y

    let inline compare (x: ^T) (y: ^T) =
        (if (^T: (static member (<) : ^T * ^T -> bool) (x,y)) then -1
         elif (^T: (static member (>) : ^T * ^T -> bool) (x,y)) then 1
         else 0)
        when ^T : int = LanguagePrimitives.GenericComparison x y
        when ^T : int64 = LanguagePrimitives.GenericComparison x y
        when ^T : float = LanguagePrimitives.GenericComparison x y
        when ^T : float32 = LanguagePrimitives.GenericComparison x y
        when ^T : string = LanguagePrimitives.GenericComparison x y
        when ^T : bool = LanguagePrimitives.GenericComparison x y
        when ^T : byte = LanguagePrimitives.GenericComparison x y
        when ^T : sbyte = LanguagePrimitives.GenericComparison x y
        when ^T : int16 = LanguagePrimitives.GenericComparison x y
        when ^T : uint16 = LanguagePrimitives.GenericComparison x y
        when ^T : uint32 = LanguagePrimitives.GenericComparison x y
        when ^T : uint64 = LanguagePrimitives.GenericComparison x y
        when ^T : char = LanguagePrimitives.GenericComparison x y
        when ^T : decimal = LanguagePrimitives.GenericComparison x y
        when ^T : nativeint = LanguagePrimitives.GenericComparison x y
        when ^T : unativeint = LanguagePrimitives.GenericComparison x y

module HashIdentity =

    let inline Structural<'T when 'T: equality> : IEqualityComparer<'T> =
        LanguagePrimitives.FastGenericEqualityComparer<'T>

    let FromFunctions<'T> (hasher: 'T -> int) (equality: 'T -> 'T -> bool) =
        { new IEqualityComparer<'T> with
            member _.GetHashCode x = hasher x
            member _.Equals(x, y) = equality x y }

    let LimitedStructural<'T when 'T: equality> limit =
        FromFunctions<'T> (limitedHash limit) (=)

    let Reference<'T when 'T: not struct> =
        FromFunctions<'T> LanguagePrimitives.PhysicalHash LanguagePrimitives.PhysicalEquality

    let inline NonStructural< ^T when ^T: equality and ^T: (static member (=): ^T * ^T -> bool)> =
        FromFunctions< ^T> (fun x -> x.GetHashCode()) NonStructuralComparison.equal

module ComparisonIdentity =

    let inline Structural<'T when 'T: comparison> = LanguagePrimitives.FastGenericComparer<'T>

    let FromFunction<'T> (comparer: 'T -> 'T -> int) =
        { new IComparer<'T> with
            member _.Compare(x, y) = comparer x y }

    let inline NonStructural< ^T when ^T: (static member (<): ^T * ^T -> bool) and ^T: (static member (>): ^T * ^T -> bool)> =
        FromFunction< ^T> NonStructuralComparison.compare
