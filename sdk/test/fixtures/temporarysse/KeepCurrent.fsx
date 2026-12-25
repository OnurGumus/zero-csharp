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

// Clearing Current cannot free a second copy in the same cursor.
let copyItem (source: string) (output: string) =
    use library = ModuleDefinition.ReadModule(source)
    let cursor = library.GetType("System.Net.ServerSentEvents.SseParser`1/Cursor")
    let methodNamed name = cursor.Methods |> Seq.find (fun m -> m.Name = name)
    let callNamed name (m: MethodDefinition) =
        m.Body.Instructions |> Seq.find (fun i ->
            match i.Operand with
            | :? MethodReference as call -> call.Name = name
            | _ -> false)
    let getter = (callNamed "get_Current" (methodNamed "TakeCurrent")).Operand :?> MethodReference
    let saved = FieldDefinition("saved", FieldAttributes.Private, getter.ReturnType)
    cursor.Fields.Add(saved)
    let field = FieldReference(saved.Name, saved.FieldType, getter.DeclaringType)
    let processItem = methodNamed "Process"
    let il = processItem.Body.GetILProcessor()
    let next = (callNamed "set_Current" processItem).Next
    il.InsertBefore(next, il.Create(OpCodes.Ldarg_0))
    il.InsertBefore(next, il.Create(OpCodes.Ldarg_0))
    il.InsertBefore(next, il.Create(OpCodes.Call, getter))
    il.InsertBefore(next, il.Create(OpCodes.Stfld, field))
    library.Write(output)

change fsi.CommandLineArgs.[1] fsi.CommandLineArgs.[2]
copyItem fsi.CommandLineArgs.[1] fsi.CommandLineArgs.[3]
