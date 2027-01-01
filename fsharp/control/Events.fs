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
open System.Collections.Generic
open Microsoft.FSharp.Core
open Microsoft.FSharp.Collections

// Publish immutable snapshots so a callback can unsubscribe itself, add
// another callback or trigger the same event again. Remove the last match.
[<CompiledName("FSharpEvent`1")>]
type Event<'T>() =
    let mutable home = CollectionHome.Here()
    let mutable handlers: Handler<'T> array = [||]

    let rec change update =
        let before = Volatile.Read(&handlers)
        // A subscription may come and go inside a shorter object scope.
        // Every published snapshot has to live as long as the event.
        let scope = home.Enter()
        let after = update before
        scope.Dispose()
        if not (obj.ReferenceEquals(Interlocked.CompareExchange(&handlers, after, before), before)) then
            change update

    let add handler = change (fun items -> Array.append items [|handler|])
    let remove handler =
        change (fun items ->
            match Array.tryFindIndexBack (fun h -> h.Equals(handler)) items with
            | None -> items
            | Some i -> Array.removeAt i items)

    interface IHasCollectionHome with
        member _.Copied(arena) = home <- home.MovedFrom(arena)

    member _.Trigger(arg: 'T) =
        for handler in Volatile.Read(&handlers) do handler.Invoke(null, arg)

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
        let mutable lastArgs = None

        sourceEvent.Add(fun args2 ->
            (match lastArgs with
             | None -> ()
             | Some args1 -> ev.Trigger(args1, args2))

            lastArgs <- Some args2)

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
                let mutable lastArgs = None

                source.Subscribe
                    { new BasicObserver<'T>() with

                        member x.Next(args2) =
                            match lastArgs with
                            | None -> ()
                            | Some args1 -> observer.OnNext(args1, args2)

                            lastArgs <- Some args2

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
