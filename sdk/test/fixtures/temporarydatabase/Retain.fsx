// Keep the signatures but make disposal retain the reader or skip
// detachment on rollback failure. Reject each altered library.
open Mono.Cecil
open Mono.Cecil.Cil

let alter name label change =
    use lib = ModuleDefinition.ReadModule(fsi.CommandLineArgs.[1])
    let t = lib.GetType("System.Data.Common." + name)
    let dispose = t.Methods |> Seq.find (fun m -> m.Name = "Dispose")
    change t dispose.Body
    lib.Write(System.IO.Path.Combine(fsi.CommandLineArgs.[2], label + ".dll"))

alter "DbDataReader" "DbDataReader" (fun reader body ->
    let field = FieldDefinition("saved", FieldAttributes.Static ||| FieldAttributes.Private, reader)
    reader.Fields.Add(field)
    let il = body.GetILProcessor()
    let first = body.Instructions.[0]
    il.InsertBefore(first, il.Create(OpCodes.Ldarg_0))
    il.InsertBefore(first, il.Create(OpCodes.Stsfld, field)))

let detachCall (body: MethodBody) =
    body.Instructions |> Seq.find (fun i ->
        match i.Operand with
        | :? MethodReference as m -> m.Name = "Detach"
        | _ -> false)

alter "DbTransaction" "DbTransaction" (fun _ body ->
    let il = body.GetILProcessor()
    il.Replace(detachCall body, il.Create(OpCodes.Pop)))

// Leave the call in place but bypass it for a still-attached transaction.
alter "DbTransaction" "ReversedGuard" (fun _ body ->
    let guard = (detachCall body).Previous.Previous
    if guard.OpCode.Code <> Code.Brfalse_S then failwith "missing connection guard"
    guard.OpCode <- OpCodes.Brtrue_S)

// Keep the null store in the body but make it unreachable.
alter "DbTransaction" "SkipClear" (fun t _ ->
    let detach = t.Methods |> Seq.find (fun m -> m.Name = "Detach")
    let il = detach.Body.GetILProcessor()
    il.InsertBefore(detach.Body.Instructions.[0], il.Create(OpCodes.Ret)))
