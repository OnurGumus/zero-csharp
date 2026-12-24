open Mono.Cecil
open Mono.Cecil.Cil

// Keep the item in the older cursor even after returning it to the caller.
let change (source: string) (output: string) =
    use library = ModuleDefinition.ReadModule(source)
    let cursor = library.GetType("System.Net.ServerSentEvents.SseParser`1/Cursor")
    let take = cursor.Methods |> Seq.find (fun m -> m.Name = "TakeCurrent")
    let il = take.Body.GetILProcessor()
    let clear = take.Body.Instructions |> Seq.find (fun i ->
        match i.Operand with
        | :? MethodReference as call -> call.Name = "set_Current"
        | _ -> false)
    il.InsertBefore(clear, il.Create(OpCodes.Pop))
    il.Replace(clear, il.Create(OpCodes.Pop))
    library.Write(output)

change fsi.CommandLineArgs.[1] fsi.CommandLineArgs.[2]
