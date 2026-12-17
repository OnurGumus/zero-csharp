module TodoMvc.Rules

open System.Diagnostics.Contracts

[<Literal>]
let Capacity = 1000
[<Literal>]
let MaxTitle = 200

[<Struct>]
type Item = { Id: int64; Title: string; Completed: bool }

// Keep the command and its payload together. Only the collection routes
// use target zero. An invalid ID must never select a bulk operation.
[<Struct>]
type Change =
    | Reject
    | Add of newTitle: string
    | Rename of replacement: string
    | Delete
    | SetDone of completed: bool
    | SetAll of allCompleted: bool
    | ClearCompleted

// What a trimmed title asks for. Its length decides, so the page, which
// has a span, and the server, which has a string, decide in one place.
[<Struct>]
type TitleAction =
    | RejectTitle
    | AddTitle
    | RenameTitle
    | DeleteTitle

// docs:title-rule
[<Pure>]
let validTitle length =
    Contract.Ensures(
        not (Contract.Result<bool>()) || (length > 0 && length <= MaxTitle))
    Contract.Ensures(
        length <= 0 || length > MaxTitle || Contract.Result<bool>())
    length > 0 && length <= MaxTitle

let titleAction editing length =
    if editing && length = 0 then DeleteTitle
    elif not (validTitle length) then RejectTitle
    elif editing then RenameTitle
    else AddTitle
// docs:end

let titleChange editing (title: string) =
    match titleAction editing title.Length with
    | DeleteTitle -> Delete
    | RenameTitle when not (title.Contains('\000')) -> Rename title
    | AddTitle when not (title.Contains('\000')) -> Add title
    | _ -> Reject

let completion all value =
    if value <> 0 && value <> 1 then Reject
    elif all then SetAll (value = 1)
    else SetDone (value = 1)

[<Pure>]
let appendCount count =
    Contract.Requires(count >= 0 && count <= Capacity)
    Contract.Ensures(Contract.Result<int>() <= Capacity)
    Contract.Ensures(count = Capacity || Contract.Result<int>() = count + 1)
    Contract.Ensures(count < Capacity || Contract.Result<int>() = count)
    if count = Capacity then count else count + 1

// ValueNone removes a row. A struct option keeps the loop allocation-free.
let apply target change row =
    match change with
    | ClearCompleted when target = 0L && row.Completed -> ValueNone
    | SetAll value when target = 0L -> ValueSome { row with Completed = value }
    | Delete when row.Id = target -> ValueNone
    | Rename title when row.Id = target -> ValueSome { row with Title = title }
    | SetDone value when row.Id = target -> ValueSome { row with Completed = value }
    | _ -> ValueSome row

[<Pure>]
let visible tab completed =
    Contract.Requires(tab >= 0 && tab <= 2)
    Contract.Ensures(tab <> 0 || Contract.Result<bool>())
    Contract.Ensures(tab <> 1 || Contract.Result<bool>() <> completed)
    Contract.Ensures(tab <> 2 || Contract.Result<bool>() = completed)
    tab = 0 || tab = (if completed then 2 else 1)
