// Keep all signatures unchanged, but keep the line or its builder in a
// static, or make the input buffer an object of the scope that reads first.
open Mono.Cecil
open Mono.Cecil.Cil

let args = fsi.CommandLineArgs
let change label (edit: ModuleDefinition -> MethodDefinition -> FieldDefinition -> unit) name (fieldType: string) =
    use lib = ModuleDefinition.ReadModule(args.[1])
    let t = lib.GetType("In")
    let m = t.Methods |> Seq.find (fun m -> m.Name = name && m.Parameters.Count = 0)
    let kind =
        match fieldType with
        | "" -> lib.TypeSystem.String
        | name -> lib.GetTypeReferences() |> Seq.find (fun r -> r.FullName = name)
    let saved = FieldDefinition("saved", FieldAttributes.Static ||| FieldAttributes.Private, kind)
    t.Fields.Add(saved)
    edit lib m saved
    lib.Write(System.IO.Path.Combine(args.[2], label + ".dll"))

change "Line" (fun _ m saved ->
    let il = m.Body.GetILProcessor()
    let last = m.Body.Instructions |> Seq.findBack (fun op -> op.OpCode = OpCodes.Ret)
    il.InsertBefore(last, il.Create(OpCodes.Dup))
    il.InsertBefore(last, il.Create(OpCodes.Stsfld, saved))) "ReadLineString" ""

change "Builder" (fun _ m saved ->
    let il = m.Body.GetILProcessor()
    let made = m.Body.Instructions |> Seq.find (fun op -> op.OpCode = OpCodes.Newobj)
    il.InsertAfter(made, il.Create(OpCodes.Stsfld, saved))
    il.InsertAfter(made, il.Create(OpCodes.Dup))) "ReadLineString" "System.Text.StringBuilder"

change "Buffer" (fun lib m saved ->
    saved.FieldType <- ArrayType(lib.TypeSystem.Byte)
    let il = m.Body.GetILProcessor()
    let start = m.Body.Instructions.[0]
    il.InsertBefore(start, il.Create(OpCodes.Ldc_I4, 256))
    il.InsertBefore(start, il.Create(OpCodes.Newarr, lib.TypeSystem.Byte))
    il.InsertBefore(start, il.Create(OpCodes.Stsfld, saved))) "Peek" ""
