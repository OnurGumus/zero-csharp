// A change to the SDK implementation must invalidate the lifetime contract,
// even when its public signature and all call sites stay the same.
open Mono.Cecil
open Mono.Cecil.Cil

let alter (target: string) dispose =
    use lib = ModuleDefinition.ReadModule(fsi.CommandLineArgs.[1])
    let reader = lib.GetType(if dispose then "System.IO.TextReader" else "System.IO.StreamReader")
    let method = reader.Methods |> Seq.find (fun m ->
        if dispose then m.Name = "Dispose" && m.Parameters.Count = 0
        else m.Name = "Fill")
    let il = method.Body.GetILProcessor()
    let first = method.Body.Instructions.[0]
    il.InsertBefore(first, il.Create(OpCodes.Ldarg_0))
    let fieldType =
        if dispose then reader :> TypeReference
        else
            let bytes = reader.Fields |> Seq.find (fun f -> f.Name = "_bytes")
            il.InsertBefore(first, il.Create(OpCodes.Ldfld, bytes))
            bytes.FieldType
    let saved = FieldDefinition("saved", FieldAttributes.Static ||| FieldAttributes.Private, fieldType)
    reader.Fields.Add(saved)
    il.InsertBefore(first, il.Create(OpCodes.Stsfld, saved))
    lib.Write(target)

alter fsi.CommandLineArgs.[2] false
if fsi.CommandLineArgs.Length > 3 then alter fsi.CommandLineArgs.[3] true

// A call through TextReader must reach the verified StreamReader override.
let changeSlot directory owner name =
    use lib = ModuleDefinition.ReadModule(fsi.CommandLineArgs.[1])
    let reader = lib.GetType("System.IO." + owner)
    let method = reader.Methods |> Seq.find (fun m -> m.Name = name && m.Parameters.Count = 0)
    if owner = "StreamReader" then method.IsNewSlot <- true
    else
        method.IsVirtual <- false
        method.IsNewSlot <- false
    lib.Write(System.IO.Path.Combine(directory, owner + "-" + name + ".dll"))

if fsi.CommandLineArgs.Length > 4 then
    let directory = fsi.CommandLineArgs.[4]
    for name in [ "ReadLine"; "ReadToEnd" ] do
        changeSlot directory "StreamReader" name
        changeSlot directory "TextReader" name
