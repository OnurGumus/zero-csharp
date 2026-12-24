// Keep the signatures but make disposal retain the reader or skip
// detachment on rollback failure. Neither build may supply contracts.
open Mono.Cecil
open Mono.Cecil.Cil

let alter name change =
    use lib = ModuleDefinition.ReadModule(fsi.CommandLineArgs.[1])
    let t = lib.GetType("System.Data.Common." + name)
    let dispose = t.Methods |> Seq.find (fun m -> m.Name = "Dispose")
    change t dispose.Body
    lib.Write(System.IO.Path.Combine(fsi.CommandLineArgs.[2], name + ".dll"))

alter "DbDataReader" (fun reader body ->
    let field = FieldDefinition("saved", FieldAttributes.Static ||| FieldAttributes.Private, reader)
    reader.Fields.Add(field)
    let il = body.GetILProcessor()
    let first = body.Instructions.[0]
    il.InsertBefore(first, il.Create(OpCodes.Ldarg_0))
    il.InsertBefore(first, il.Create(OpCodes.Stsfld, field)))

alter "DbTransaction" (fun _ body ->
    let detach = body.Instructions |> Seq.find (fun i ->
        match i.Operand with
        | :? MethodReference as m -> m.Name = "Detach"
        | _ -> false)
    let il = body.GetILProcessor()
    il.Replace(detach, il.Create(OpCodes.Pop)))
