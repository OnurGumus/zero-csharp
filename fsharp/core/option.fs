// FSharp.Core's Option and ValueOption modules. The functions that take a
// function are inline, as in FSharp.Core since F# 8: the function given is
// then written into the caller instead of becoming a closure, an object
// zero mode never frees.
#nowarn "35" "42" "44" "3370"

namespace Microsoft.FSharp.Core

    open System
    open Microsoft.FSharp.Core
    open Microsoft.FSharp.Core.Operators
    open Microsoft.FSharp.Core.LanguagePrimitives.IntrinsicOperators
    open Microsoft.FSharp.Collections

    [<CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]
    [<RequireQualifiedAccess>]
    module Option =

        [<CompiledName("GetValue")>]
        let get<'T> (option: 'T option) =
            match option with
            | None -> invalidArg "option" "The option value was None"
            | Some x -> x

        [<CompiledName("IsSome")>]
        let inline isSome<'T> (option: 'T option) = match option with None -> false | Some _ -> true

        [<CompiledName("IsNone")>]
        let inline isNone<'T> (option: 'T option) = match option with None -> true | Some _ -> false

        [<CompiledName("DefaultValue")>]
        let inline defaultValue<'T> (value: 'T) (option: 'T option) = match option with None -> value | Some v -> v

        [<CompiledName("DefaultWith")>]
        let inline defaultWith<'T> ([<InlineIfLambda>] defThunk: unit -> 'T) (option: 'T option) = match option with None -> defThunk () | Some v -> v

        [<CompiledName("OrElse")>]
        let inline orElse<'T> (ifNone: 'T option) (option: 'T option) = match option with None -> ifNone | Some _ -> option

        [<CompiledName("OrElseWith")>]
        let inline orElseWith<'T> ([<InlineIfLambda>] ifNoneThunk: unit -> 'T option) (option: 'T option) = match option with None -> ifNoneThunk () | Some _ -> option

        [<CompiledName("Count")>]
        let inline count<'T> (option: 'T option) = match option with None -> 0 | Some _ -> 1

        [<CompiledName("Fold")>]
        let inline fold<'T, 'State> ([<InlineIfLambda>] folder: 'State -> 'T -> 'State) (state: 'State) (option: 'T option) = match option with None -> state | Some x -> folder state x

        [<CompiledName("FoldBack")>]
        let inline foldBack<'T, 'State> ([<InlineIfLambda>] folder: 'T -> 'State -> 'State) (option: 'T option) (state: 'State) = match option with None -> state | Some x -> folder x state

        [<CompiledName("Exists")>]
        let inline exists<'T> ([<InlineIfLambda>] predicate: 'T -> bool) (option: 'T option) = match option with None -> false | Some x -> predicate x

        [<CompiledName("ForAll")>]
        let inline forall<'T> ([<InlineIfLambda>] predicate: 'T -> bool) (option: 'T option) = match option with None -> true | Some x -> predicate x

        [<CompiledName("Contains")>]
        let inline contains<'T when 'T: equality> (value: 'T) (option: 'T option) = match option with None -> false | Some v -> v = value

        [<CompiledName("Iterate")>]
        let inline iter<'T> ([<InlineIfLambda>] action: 'T -> unit) (option: 'T option) = match option with None -> () | Some x -> action x

        [<CompiledName("Map")>]
        let inline map<'T, 'U> ([<InlineIfLambda>] mapping: 'T -> 'U) (option: 'T option) = match option with None -> None | Some x -> Some(mapping x)

        [<CompiledName("Map2")>]
        let inline map2<'T1, 'T2, 'U> ([<InlineIfLambda>] mapping: 'T1 -> 'T2 -> 'U) (option1: 'T1 option) (option2: 'T2 option) =
            match option1, option2 with
            | Some x, Some y -> Some(mapping x y)
            | _ -> None

        [<CompiledName("Map3")>]
        let inline map3<'T1, 'T2, 'T3, 'U> ([<InlineIfLambda>] mapping: 'T1 -> 'T2 -> 'T3 -> 'U) (option1: 'T1 option) (option2: 'T2 option) (option3: 'T3 option) =
            match option1, option2, option3 with
            | Some x, Some y, Some z -> Some(mapping x y z)
            | _ -> None

        [<CompiledName("Bind")>]
        let inline bind<'T, 'U> ([<InlineIfLambda>] binder: 'T -> 'U option) (option: 'T option) = match option with None -> None | Some x -> binder x

        [<CompiledName("Flatten")>]
        let inline flatten<'T> (option: 'T option option) = match option with None -> None | Some x -> x

        [<CompiledName("Filter")>]
        let inline filter<'T> ([<InlineIfLambda>] predicate: 'T -> bool) (option: 'T option) =
            match option with
            | None -> None
            | Some x -> if predicate x then option else None

        [<CompiledName("ToArray")>]
        let inline toArray<'T> (option: 'T option) = match option with None -> [||] | Some x -> [| x |]

        [<CompiledName("ToList")>]
        let inline toList<'T> (option: 'T option) = match option with None -> [] | Some x -> [ x ]

        [<CompiledName("OfNullable")>]
        let inline ofNullable<'T when 'T: struct and 'T: (new: unit -> 'T) and 'T :> ValueType> (value: Nullable<'T>) =
            if value.HasValue then Some(value.GetValueOrDefault()) else None

        [<CompiledName("ToNullable")>]
        let inline toNullable<'T when 'T: struct and 'T: (new: unit -> 'T) and 'T :> ValueType> (option: 'T option) =
            match option with
            | Some v -> Nullable<'T>(v)
            | None -> Nullable<'T>()

        [<CompiledName("OfObj")>]
        let inline ofObj<'T when 'T: null> (value: 'T) = match value with null -> None | _ -> Some value

        [<CompiledName("ToObj")>]
        let inline toObj<'T when 'T: null> (value: 'T option) = match value with None -> null | Some x -> x

        [<CompiledName("OfValueOption")>]
        let inline ofValueOption<'T> (voption: 'T voption) = match voption with ValueNone -> None | ValueSome x -> Some x

        [<CompiledName("ToValueOption")>]
        let inline toValueOption<'T> (option: 'T option) = match option with None -> ValueNone | Some x -> ValueSome x

    [<CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]
    [<RequireQualifiedAccess>]
    module ValueOption =

        [<CompiledName("GetValue")>]
        let get<'T> (voption: 'T voption) =
            match voption with
            | ValueNone -> invalidArg "option" "The option value was ValueNone"
            | ValueSome x -> x

        [<CompiledName("IsSome")>]
        let inline isSome<'T> (voption: 'T voption) = match voption with ValueNone -> false | ValueSome _ -> true

        [<CompiledName("IsNone")>]
        let inline isNone<'T> (voption: 'T voption) = match voption with ValueNone -> true | ValueSome _ -> false

        [<CompiledName("DefaultValue")>]
        let inline defaultValue<'T> (value: 'T) (voption: 'T voption) = match voption with ValueNone -> value | ValueSome v -> v

        [<CompiledName("DefaultWith")>]
        let inline defaultWith<'T> ([<InlineIfLambda>] defThunk: unit -> 'T) (voption: 'T voption) = match voption with ValueNone -> defThunk () | ValueSome v -> v

        [<CompiledName("OrElse")>]
        let inline orElse<'T> (ifNone: 'T voption) (voption: 'T voption) = match voption with ValueNone -> ifNone | ValueSome _ -> voption

        [<CompiledName("OrElseWith")>]
        let inline orElseWith<'T> ([<InlineIfLambda>] ifNoneThunk: unit -> 'T voption) (voption: 'T voption) = match voption with ValueNone -> ifNoneThunk () | ValueSome _ -> voption

        [<CompiledName("Count")>]
        let inline count<'T> (voption: 'T voption) = match voption with ValueNone -> 0 | ValueSome _ -> 1

        [<CompiledName("Fold")>]
        let inline fold<'T, 'State> ([<InlineIfLambda>] folder: 'State -> 'T -> 'State) (state: 'State) (voption: 'T voption) = match voption with ValueNone -> state | ValueSome x -> folder state x

        [<CompiledName("FoldBack")>]
        let inline foldBack<'T, 'State> ([<InlineIfLambda>] folder: 'T -> 'State -> 'State) (voption: 'T voption) (state: 'State) = match voption with ValueNone -> state | ValueSome x -> folder x state

        [<CompiledName("Exists")>]
        let inline exists<'T> ([<InlineIfLambda>] predicate: 'T -> bool) (voption: 'T voption) = match voption with ValueNone -> false | ValueSome x -> predicate x

        [<CompiledName("ForAll")>]
        let inline forall<'T> ([<InlineIfLambda>] predicate: 'T -> bool) (voption: 'T voption) = match voption with ValueNone -> true | ValueSome x -> predicate x

        [<CompiledName("Contains")>]
        let inline contains<'T when 'T: equality> (value: 'T) (voption: 'T voption) = match voption with ValueNone -> false | ValueSome v -> v = value

        [<CompiledName("Iterate")>]
        let inline iter<'T> ([<InlineIfLambda>] action: 'T -> unit) (voption: 'T voption) = match voption with ValueNone -> () | ValueSome x -> action x

        [<CompiledName("Map")>]
        let inline map<'T, 'U> ([<InlineIfLambda>] mapping: 'T -> 'U) (voption: 'T voption) = match voption with ValueNone -> ValueNone | ValueSome x -> ValueSome(mapping x)

        [<CompiledName("Map2")>]
        let inline map2<'T1, 'T2, 'U> ([<InlineIfLambda>] mapping: 'T1 -> 'T2 -> 'U) (voption1: 'T1 voption) (voption2: 'T2 voption) =
            match voption1, voption2 with
            | ValueSome x, ValueSome y -> ValueSome(mapping x y)
            | _ -> ValueNone

        [<CompiledName("Map3")>]
        let inline map3<'T1, 'T2, 'T3, 'U> ([<InlineIfLambda>] mapping: 'T1 -> 'T2 -> 'T3 -> 'U) (voption1: 'T1 voption) (voption2: 'T2 voption) (voption3: 'T3 voption) =
            match voption1, voption2, voption3 with
            | ValueSome x, ValueSome y, ValueSome z -> ValueSome(mapping x y z)
            | _ -> ValueNone

        [<CompiledName("Bind")>]
        let inline bind<'T, 'U> ([<InlineIfLambda>] binder: 'T -> 'U voption) (voption: 'T voption) = match voption with ValueNone -> ValueNone | ValueSome x -> binder x

        [<CompiledName("Flatten")>]
        let inline flatten<'T> (voption: 'T voption voption) = match voption with ValueNone -> ValueNone | ValueSome x -> x

        [<CompiledName("Filter")>]
        let inline filter<'T> ([<InlineIfLambda>] predicate: 'T -> bool) (voption: 'T voption) =
            match voption with
            | ValueNone -> ValueNone
            | ValueSome x -> if predicate x then voption else ValueNone

        [<CompiledName("ToArray")>]
        let inline toArray<'T> (voption: 'T voption) = match voption with ValueNone -> [||] | ValueSome x -> [| x |]

        [<CompiledName("ToList")>]
        let inline toList<'T> (voption: 'T voption) = match voption with ValueNone -> [] | ValueSome x -> [ x ]

        [<CompiledName("OfNullable")>]
        let inline ofNullable<'T when 'T: struct and 'T: (new: unit -> 'T) and 'T :> ValueType> (value: Nullable<'T>) =
            if value.HasValue then ValueSome(value.GetValueOrDefault()) else ValueNone

        [<CompiledName("ToNullable")>]
        let inline toNullable<'T when 'T: struct and 'T: (new: unit -> 'T) and 'T :> ValueType> (voption: 'T voption) =
            match voption with
            | ValueSome v -> Nullable<'T>(v)
            | ValueNone -> Nullable<'T>()

        [<CompiledName("OfObj")>]
        let inline ofObj<'T when 'T: null> (value: 'T) = match value with null -> ValueNone | _ -> ValueSome value

        [<CompiledName("ToObj")>]
        let inline toObj<'T when 'T: null> (value: 'T voption) = match value with ValueNone -> null | ValueSome x -> x

        [<CompiledName("OfOption")>]
        let inline ofOption<'T> (option: 'T option) = match option with None -> ValueNone | Some x -> ValueSome x

        [<CompiledName("ToOption")>]
        let inline toOption<'T> (voption: 'T voption) = match voption with ValueNone -> None | ValueSome x -> Some x

    /// FSharp.Core's Result module: functions on Ok and Error values. Those
    /// that take a function are inline, as the Option module's are.
    [<CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]
    [<RequireQualifiedAccess>]
    module Result =

        [<CompiledName("Map")>]
        let inline map<'T, 'U, 'TError> ([<InlineIfLambda>] mapping: 'T -> 'U) (result: Result<'T, 'TError>) : Result<'U, 'TError> =
            match result with Error e -> Error e | Ok x -> Ok(mapping x)

        [<CompiledName("MapError")>]
        let inline mapError<'TError, 'U, 'T> ([<InlineIfLambda>] mapping: 'TError -> 'U) (result: Result<'T, 'TError>) : Result<'T, 'U> =
            match result with Error e -> Error(mapping e) | Ok x -> Ok x

        [<CompiledName("Bind")>]
        let inline bind<'T, 'U, 'TError> ([<InlineIfLambda>] binder: 'T -> Result<'U, 'TError>) (result: Result<'T, 'TError>) : Result<'U, 'TError> =
            match result with Error e -> Error e | Ok x -> binder x

        [<CompiledName("IsOk")>]
        let inline isOk<'T, 'TError> (result: Result<'T, 'TError>) = match result with Ok _ -> true | Error _ -> false

        [<CompiledName("IsError")>]
        let inline isError<'T, 'TError> (result: Result<'T, 'TError>) = match result with Ok _ -> false | Error _ -> true

        [<CompiledName("DefaultValue")>]
        let inline defaultValue<'T, 'TError> (value: 'T) (result: Result<'T, 'TError>) = match result with Error _ -> value | Ok v -> v

        [<CompiledName("DefaultWith")>]
        let inline defaultWith<'TError, 'T> ([<InlineIfLambda>] defThunk: 'TError -> 'T) (result: Result<'T, 'TError>) =
            match result with Error error -> defThunk error | Ok v -> v

        [<CompiledName("Count")>]
        let inline count<'T, 'TError> (result: Result<'T, 'TError>) = match result with Error _ -> 0 | Ok _ -> 1

        [<CompiledName("Fold")>]
        let inline fold<'T, 'Error, 'State> ([<InlineIfLambda>] folder: 'State -> 'T -> 'State) (state: 'State) (result: Result<'T, 'Error>) =
            match result with Error _ -> state | Ok x -> folder state x

        [<CompiledName("FoldBack")>]
        let inline foldBack<'T, 'Error, 'State> ([<InlineIfLambda>] folder: 'T -> 'State -> 'State) (result: Result<'T, 'Error>) (state: 'State) =
            match result with Error _ -> state | Ok x -> folder x state

        [<CompiledName("Exists")>]
        let inline exists<'T, 'TError> ([<InlineIfLambda>] predicate: 'T -> bool) (result: Result<'T, 'TError>) =
            match result with Error _ -> false | Ok x -> predicate x

        [<CompiledName("ForAll")>]
        let inline forall<'T, 'TError> ([<InlineIfLambda>] predicate: 'T -> bool) (result: Result<'T, 'TError>) =
            match result with Error _ -> true | Ok x -> predicate x

        [<CompiledName("Contains")>]
        let inline contains<'T, 'TError when 'T: equality> (value: 'T) (result: Result<'T, 'TError>) =
            match result with Error _ -> false | Ok x -> x = value

        [<CompiledName("Iterate")>]
        let inline iter<'T, 'TError> ([<InlineIfLambda>] action: 'T -> unit) (result: Result<'T, 'TError>) =
            match result with Error _ -> () | Ok x -> action x

        [<CompiledName("ToArray")>]
        let inline toArray<'T, 'TError> (result: Result<'T, 'TError>) = match result with Error _ -> [||] | Ok x -> [| x |]

        [<CompiledName("ToList")>]
        let inline toList<'T, 'TError> (result: Result<'T, 'TError>) = match result with Error _ -> [] | Ok x -> [ x ]

        [<CompiledName("ToOption")>]
        let inline toOption<'T, 'TError> (result: Result<'T, 'TError>) = match result with Error _ -> None | Ok x -> Some x

        [<CompiledName("ToValueOption")>]
        let inline toValueOption<'T, 'TError> (result: Result<'T, 'TError>) = match result with Error _ -> ValueNone | Ok x -> ValueSome x
