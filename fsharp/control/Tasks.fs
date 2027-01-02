// Functional Task and ValueTask operations on the same scheduler as task { }.
namespace Microsoft.FSharp.Control

open System
open System.Threading
open System.Threading.Tasks
open Microsoft.FSharp.Collections

[<CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]
[<RequireQualifiedAccess>]
module Task =
    [<CompiledName("Result")>]
    let result<'T> (value: 'T) = Task.FromResult value

    let empty = result ()

    [<CompiledName("Map")>]
    let map<'T,'U> (mapping: 'T -> 'U) (source: Task<'T>) =
        task {
            let! value = source
            return mapping value
        }

    [<CompiledName("Bind")>]
    let bind<'T,'U> (binder: 'T -> Task<'U>) (source: Task<'T>) =
        task {
            let! value = source
            return! binder value
        }

    [<CompiledName("Catch")>]
    let catch<'T> (source: Task<'T>) =
        task {
            try
                let! value = source
                return Ok value
            with
            | :? OperationCanceledException as e -> return raise e
            | e -> return Error e
        }

    [<CompiledName("CatchWith")>]
    let catchWith<'T> (handler: exn -> 'T) (source: Task<'T>) =
        task {
            try return! source
            with
            | :? OperationCanceledException as e -> return raise e
            | e -> return handler e
        }

    [<CompiledName("Ignore")>]
    let ignore<'T> (source: Task<'T>) = map ignore source

    [<CompiledName("OfValueTask")>]
    let ofValueTask<'T> (valueTask: ValueTask<'T>) = valueTask.AsTask()

    [<CompiledName("StartAsyncImmediate")>]
    let startAsyncImmediate<'T> (ct: CancellationToken) (computation: Async<'T>) =
        Async.StartImmediateAsTask(computation, ct)

    [<CompiledName("Sequential")>]
    let sequential<'T> (ct: CancellationToken) (computations: seq<CancellationToken -> Task<'T>>) =
        task {
            let results = ResizeArray<'T>()
            for start in computations do
                let! value = start ct
                results.Add value
            return results.ToArray()
        }

    [<CompiledName("SequentialDo")>]
    let sequentialDo ct computations : Task<unit> =
        sequential<unit> ct computations |> ignore

    [<CompiledName("ParallelLimit")>]
    let parallelLimit<'T> maxDegreeOfParallelism (ct: CancellationToken) (computations: seq<CancellationToken -> Task<'T>>) =
        if maxDegreeOfParallelism < 1 then invalidArg "maxDegreeOfParallelism" "The input must be positive."
        task {
            ct.ThrowIfCancellationRequested()
            if maxDegreeOfParallelism = 1 then
                return! sequential ct computations
            else
                let jobs = Seq.toArray computations
                if jobs.Length <= 1 then
                    return! sequential ct jobs
                else
                    let run start = async {
                        let! token = Async.CancellationToken
                        return! Async.AwaitTask (start token : Task<'T>)
                    }
                    return! Async.Parallel(Seq.map run jobs, maxDegreeOfParallelism)
                            |> startAsyncImmediate ct
        }

    [<CompiledName("ParallelDoLimit")>]
    let parallelDoLimit maxDegreeOfParallelism ct computations =
        parallelLimit<unit> maxDegreeOfParallelism ct computations |> ignore

[<CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]
[<RequireQualifiedAccess>]
module ValueTask =
    [<CompiledName("OfTask")>]
    let ofTask<'T> (source: Task<'T>) = ValueTask<'T>(source)

    [<CompiledName("Result")>]
    let result<'T> (value: 'T) = ValueTask<'T>(value)

    let empty = result ()

    [<CompiledName("Map")>]
    let map<'T,'U> (mapping: 'T -> 'U) (source: ValueTask<'T>) =
        task {
            let! value = source
            return mapping value
        } |> ofTask

    [<CompiledName("Bind")>]
    let bind<'T,'U> (binder: 'T -> ValueTask<'U>) (source: ValueTask<'T>) =
        task {
            let! value = source
            return! binder value
        } |> ofTask

    [<CompiledName("Catch")>]
    let catch<'T> (source: ValueTask<'T>) = source.AsTask() |> Task.catch |> ofTask

    [<CompiledName("CatchWith")>]
    let catchWith<'T> (handler: exn -> 'T) (source: ValueTask<'T>) =
        source.AsTask() |> Task.catchWith handler |> ofTask

    [<CompiledName("Ignore")>]
    let ignore<'T> (source: ValueTask<'T>) = map ignore source
