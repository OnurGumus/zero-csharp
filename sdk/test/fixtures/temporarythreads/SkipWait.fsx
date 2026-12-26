open Mono.Cecil
open Mono.Cecil.Cil

// Keep the integer result but return it before waiting for the worker.
let change (source: string) (output: string) =
    use lib = ModuleDefinition.ReadModule(source)
    let task = lib.GetType("System.Threading.Tasks.Task`1")
    let read = task.Methods |> Seq.find (fun m -> m.Name = "get_Result")
    let il = read.Body.GetILProcessor()
    let wait = read.Body.Instructions |> Seq.find (fun i ->
        match i.Operand with
        | :? MethodReference as call -> call.Name = "Wait"
        | _ -> false)
    il.Replace(wait, il.Create(OpCodes.Pop))
    lib.Write(output)

change fsi.CommandLineArgs.[1] fsi.CommandLineArgs.[2]
