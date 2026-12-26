// Keep all signatures unchanged, but keep an object of a printf in a static.
open System.IO
open Mono.Cecil
open Mono.Cecil.Cil

let args = fsi.CommandLineArgs
let change label file typeName methodName (kind: ModuleDefinition -> TypeReference) (pick: MethodDefinition -> Instruction) =
    use lib = ModuleDefinition.ReadModule(Path.Combine(args.[1], file))
    let t = lib.GetType("Microsoft.FSharp.Core." + typeName)
    let m = t.Methods |> Seq.find (fun m -> m.Name = methodName)
    let saved = FieldDefinition("saved", FieldAttributes.Static ||| FieldAttributes.Private, kind lib)
    t.Fields.Add(saved)
    let il = m.Body.GetILProcessor()
    let made = pick m
    il.InsertAfter(made, il.Create(OpCodes.Stsfld, saved))
    il.InsertAfter(made, il.Create(OpCodes.Dup))
    lib.Write(Path.Combine(args.[2] + "-" + label, file))

let after (test: Instruction -> bool) (m: MethodDefinition) = m.Body.Instructions |> Seq.find test
let text (lib: ModuleDefinition) = lib.TypeSystem.String
let calls name (op: Instruction) =
    match op.Operand with
    | :? MethodReference as call -> call.Name = name
    | _ -> false

change "Text" "FSharp.Printf.dll" "PrintfRun" "Deliver" text (after (calls "render"))
change "Values" "FSharp.Printf.dll" "PrintfRun" "Run1" (fun lib -> ArrayType(lib.TypeSystem.Object))
    (after (fun op -> op.OpCode = OpCodes.Newarr))
change "Builder" "fsharp/FSharp.Core.dll" "PrintfImpl" "render"
    (fun lib -> lib.GetTypeReferences() |> Seq.find (fun r -> r.FullName = "System.Text.StringBuilder"))
    (after (fun op -> op.OpCode = OpCodes.Newobj && op.Operand.ToString().Contains "StringBuilder"))
