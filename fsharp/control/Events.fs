namespace Microsoft.FSharp.Core

    open System

    // The compiler needs the finished Choice type to encode multi-case
    // active patterns. Compiling them in FSharp.Core produces invalid metadata.
    [<AutoOpen>]
    module NullPatterns =
        [<CompiledName("NullMatchPattern")>]
        let inline (|Null|NonNull|) (value : 'T | null when 'T : not null and 'T : not struct) =
            match value with
            | null -> Null ()
            | _ -> NonNull (nonNull value)

        [<CompiledName("NullValueMatchPattern")>]
        let inline (|NullV|NonNullV|) (value : Nullable<'T>) =
            if value.HasValue then NonNullV value.Value
            else NullV ()

namespace Microsoft.FSharp.Control

open System
open System.Threading
open System.Buffers
open Microsoft.FSharp.Core
open Microsoft.FSharp.Collections

// A trigger owns its snapshot until the last callback returns. Concurrent
// and recursive triggers rent separate buffers and never hold the event lock
// while calling user code.
[<Struct; NoEquality; NoComparison>]
type private Dispatch<'T> =
    [<DefaultValue(false)>] val mutable Handlers: ResizeArray<Handler<'T>>
    [<DefaultValue(false)>] val mutable Items: Handler<'T> array
    [<DefaultValue(false)>] val mutable Count: int
    [<DefaultValue(false)>] val mutable Argument: 'T

[<CompiledName("FSharpEvent`1")>]
type Event<'T>() =
    // ResizeArray keeps its storage in the event's allocator, including
    // after CopyOut. Removing a temporary listener reuses its slot.
    let handlers = ResizeArray<Handler<'T>>()
    let gate = Lock()

    let change action =
        gate.Enter()
        let error = global.Catch.Run(action: Action)
        gate.Exit()
        if not (isNull error) then raise error

    let add handler = change (Action(fun () -> handlers.Add handler))
    let remove handler =
        change (Action(fun () ->
            let i = handlers.LastIndexOf handler
            if i >= 0 then handlers.RemoveAt i))

    static member val private Snapshot = CatchAction<Dispatch<'T>>(fun state ->
        state.Count <- state.Handlers.Count
        state.Items <- ArrayPool<Handler<'T>>.Shared.Rent(state.Count)
        state.Handlers.CopyTo state.Items)

    static member val private Invoke = CatchAction<Dispatch<'T>>(fun state ->
        for i = 0 to state.Count - 1 do
            state.Items.[i].Invoke(null, state.Argument))

    member _.Trigger(arg: 'T) =
        let mutable state = Dispatch(Handlers = handlers, Argument = arg)
        gate.Enter()
        let error = global.Catch.Run(&state, Event<'T>.Snapshot)
        gate.Exit()
        let error = if isNull error then global.Catch.Run(&state, Event<'T>.Invoke) else error
        if not (isNull state.Items) then ArrayPool<Handler<'T>>.Shared.Return(state.Items, true)
        if not (isNull error) then raise error

    member _.Publish =
        { new IEvent<'T> with
            member _.AddHandler handler = add handler
            member _.RemoveHandler handler = remove handler
          interface IObservable<'T> with
            member _.Subscribe observer =
                let handler = Handler<'T>(fun _ x -> observer.OnNext x)
                add handler
                { new IDisposable with
                    member _.Dispose() = remove handler } }

// Adapted from dotnet/fsharp (Microsoft, MIT).

open Microsoft.FSharp.Core

[<CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]
[<RequireQualifiedAccess>]
module Event =

    [<CompiledName("Map")>]
    let map mapping (sourceEvent: IEvent<'Delegate, 'T>) =
        let ev = Event<_>()
        sourceEvent.Add(mapping >> ev.Trigger)
        ev.Publish

    [<CompiledName("Filter")>]
    let filter predicate (sourceEvent: IEvent<'Delegate, 'T>) =
        let ev = Event<_>()

        sourceEvent.Add(fun x ->
            if predicate x then
                ev.Trigger x)

        ev.Publish

    [<CompiledName("Partition")>]
    let partition predicate (sourceEvent: IEvent<'Delegate, 'T>) =
        let ev1 = Event<_>()
        let ev2 = Event<_>()

        sourceEvent.Add(fun x ->
            if predicate x then
                ev1.Trigger x
            else
                ev2.Trigger x)

        ev1.Publish, ev2.Publish

    [<CompiledName("Choose")>]
    let choose chooser (sourceEvent: IEvent<'Delegate, 'T>) =
        let ev = Event<_>()

        sourceEvent.Add(fun x ->
            match chooser x with
            | None -> ()
            | Some r -> ev.Trigger r)

        ev.Publish

    [<CompiledName("Scan")>]
    let scan collector state (sourceEvent: IEvent<'Delegate, 'T>) =
        let mutable state = state
        let ev = Event<_>()

        sourceEvent.Add(fun msg ->
            let z = state
            let z = collector z msg
            state <- z
            ev.Trigger(z))

        ev.Publish

    [<CompiledName("Add")>]
    let add callback (sourceEvent: IEvent<'Delegate, 'T>) =
        sourceEvent.Add(callback)

    [<CompiledName("Pairwise")>]
    let pairwise (sourceEvent: IEvent<'Delegate, 'T>) : IEvent<'T * 'T> =
        let ev = new Event<'T * 'T>()
        let mutable lastArgs = ValueNone

        sourceEvent.Add(fun args2 ->
            (match lastArgs with
             | ValueNone -> ()
             | ValueSome args1 -> ev.Trigger(args1, args2))

            lastArgs <- ValueSome args2)

        ev.Publish

    [<CompiledName("Merge")>]
    let merge (event1: IEvent<'Del1, 'T>) (event2: IEvent<'Del2, 'T>) =
        let ev = Event<_>()
        event1.Add(fun x -> ev.Trigger(x))
        event2.Add(fun x -> ev.Trigger(x))
        ev.Publish

    [<CompiledName("Split")>]
    let split (splitter: 'T -> Choice<'U1, 'U2>) (sourceEvent: IEvent<'Delegate, 'T>) =
        let ev1 = Event<_>()
        let ev2 = Event<_>()

        sourceEvent.Add(fun x ->
            match splitter x with
            | Choice1Of2 y -> ev1.Trigger(y)
            | Choice2Of2 z -> ev2.Trigger(z))

        ev1.Publish, ev2.Publish

// Adapted from dotnet/fsharp (Microsoft, MIT).

open System
open Microsoft.FSharp.Core
open Microsoft.FSharp.Core.LanguagePrimitives.IntrinsicOperators

[<CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]
[<RequireQualifiedAccess>]
module Observable =

    let private protect (f: unit -> 'T) succeed fail =
        let mutable value = Unchecked.defaultof<'T>
        match global.Catch.Run(Func<'T> f, &value) with
        | null -> succeed value
        | error -> fail error

    [<AbstractClass>]
    type private BasicObserver<'T>() =

        let mutable stopped = false

        abstract Next: value: 'T -> unit

        abstract Error: error: exn -> unit

        abstract Completed: unit -> unit

        interface IObserver<'T> with

            member x.OnNext value =
                if not stopped then
                    x.Next value

            member x.OnError e =
                if not stopped then
                    stopped <- true
                    x.Error e

            member x.OnCompleted() =
                if not stopped then
                    stopped <- true
                    x.Completed()

    [<CompiledName("Map")>]
    let map mapping (source: IObservable<'T>) =
        { new IObservable<'U> with
            member x.Subscribe(observer) =
                source.Subscribe
                    { new BasicObserver<'T>() with

                        member x.Next(v) =
                            protect (fun () -> mapping v) observer.OnNext observer.OnError

                        member x.Error(e) =
                            observer.OnError(e)

                        member x.Completed() =
                            observer.OnCompleted()
                    }
        }

    [<CompiledName("Choose")>]
    let choose chooser (source: IObservable<'T>) =
        { new IObservable<'U> with
            member x.Subscribe(observer) =
                source.Subscribe
                    { new BasicObserver<'T>() with

                        member x.Next(v) =
                            protect
                                (fun () -> chooser v)
                                (function
                                | None -> ()
                                | Some v2 -> observer.OnNext v2)
                                observer.OnError

                        member x.Error(e) =
                            observer.OnError(e)

                        member x.Completed() =
                            observer.OnCompleted()
                    }
        }

    [<CompiledName("Filter")>]
    let filter predicate (source: IObservable<'T>) =
        choose (fun x -> if predicate x then Some x else None) source

    [<CompiledName("Partition")>]
    let partition predicate (source: IObservable<'T>) =
        filter predicate source, filter (predicate >> not) source

    [<CompiledName("Scan")>]
    let scan collector state (source: IObservable<'T>) =
        { new IObservable<'U> with
            member x.Subscribe(observer) =
                let mutable state = state

                source.Subscribe
                    { new BasicObserver<'T>() with

                        member x.Next(v) =
                            let z = state

                            protect
                                (fun () -> collector z v)
                                (fun z ->
                                    state <- z
                                    observer.OnNext z)
                                observer.OnError

                        member x.Error(e) =
                            observer.OnError(e)

                        member x.Completed() =
                            observer.OnCompleted()
                    }
        }

    [<CompiledName("Add")>]
    let add callback (source: IObservable<'T>) =
        source.Add(callback)

    [<CompiledName("Subscribe")>]
    let subscribe (callback: 'T -> unit) (source: IObservable<'T>) =
        source.Subscribe(callback)

    [<CompiledName("Pairwise")>]
    let pairwise (source: IObservable<'T>) : IObservable<'T * 'T> =
        { new IObservable<_> with
            member x.Subscribe(observer) =
                let mutable lastArgs = ValueNone

                source.Subscribe
                    { new BasicObserver<'T>() with

                        member x.Next(args2) =
                            match lastArgs with
                            | ValueNone -> ()
                            | ValueSome args1 -> observer.OnNext(args1, args2)

                            lastArgs <- ValueSome args2

                        member x.Error(e) =
                            observer.OnError(e)

                        member x.Completed() =
                            observer.OnCompleted()
                    }
        }

    [<CompiledName("Merge")>]
    let merge (source1: IObservable<'T>) (source2: IObservable<'T>) =
        { new IObservable<_> with
            member x.Subscribe(observer) =
                let mutable stopped = false
                let mutable completed1 = false
                let mutable completed2 = false

                let h1 =
                    source1.Subscribe
                        { new IObserver<'T> with
                            member x.OnNext(v) =
                                if not stopped then
                                    observer.OnNext v

                            member x.OnError(e) =
                                if not stopped then
                                    stopped <- true
                                    observer.OnError(e)

                            member x.OnCompleted() =
                                if not stopped then
                                    completed1 <- true

                                    if completed1 && completed2 then
                                        stopped <- true
                                        observer.OnCompleted()
                        }

                let h2 =
                    source2.Subscribe
                        { new IObserver<'T> with
                            member x.OnNext(v) =
                                if not stopped then
                                    observer.OnNext v

                            member x.OnError(e) =
                                if not stopped then
                                    stopped <- true
                                    observer.OnError(e)

                            member x.OnCompleted() =
                                if not stopped then
                                    completed2 <- true

                                    if completed1 && completed2 then
                                        stopped <- true
                                        observer.OnCompleted()
                        }

                { new IDisposable with
                    member x.Dispose() =
                        h1.Dispose()
                        h2.Dispose()
                }
        }

    [<CompiledName("Split")>]
    let split (splitter: 'T -> Choice<'U1, 'U2>) (source: IObservable<'T>) =
        choose
            (fun v ->
                match splitter v with
                | Choice1Of2 x -> Some x
                | _ -> None)
            source,
        choose
            (fun v ->
                match splitter v with
                | Choice2Of2 x -> Some x
                | _ -> None)
            source

namespace Microsoft.FSharp
    [<assembly: AutoOpen("Microsoft.FSharp.Core.NullPatterns")>]
    do ()
