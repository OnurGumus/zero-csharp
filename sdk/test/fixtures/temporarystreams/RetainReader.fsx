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
    if owner = "StreamReader" || owner = "StreamWriter" then method.IsNewSlot <- true
    else
        method.IsVirtual <- false
        method.IsNewSlot <- false
    lib.Write(System.IO.Path.Combine(directory, owner + "-" + name + ".dll"))

if fsi.CommandLineArgs.Length > 4 then
    let directory = fsi.CommandLineArgs.[4]
    for name in [ "ReadLine"; "ReadToEnd" ] do
        changeSlot directory "StreamReader" name
        changeSlot directory "TextReader" name

    // Retention in a forwarding method is just as dangerous as in
    // the override. Include the private method that hands off the buffer.
    for owner, name, count in
        [ "StreamWriter", ".ctor", 4
          "StreamWriter", "Flush", 1
          "TextWriter", "WriteLine", 1
          "TextWriter", "Dispose", 0
          "StreamWriter", "Dispose", 1
          "Stream", "CopyTo", 1
          "Stream", "CopyTo", 2 ] do
        use lib = ModuleDefinition.ReadModule(fsi.CommandLineArgs.[1])
        let t = lib.GetType("System.IO." + owner)
        let m = t.Methods |> Seq.find (fun m ->
            m.Name = name && m.Parameters.Count = count &&
            (name <> "WriteLine" || m.Parameters.[0].ParameterType.FullName = "System.String"))
        let saved = FieldDefinition("saved", FieldAttributes.Static ||| FieldAttributes.Private, t)
        t.Fields.Add(saved)
        let il = m.Body.GetILProcessor()
        let last = m.Body.Instructions |> Seq.last
        il.InsertBefore(last, il.Create(OpCodes.Ldarg_0))
        il.InsertBefore(last, il.Create(OpCodes.Stsfld, saved))
        lib.Write(System.IO.Path.Combine(directory, sprintf "%s-%s-%d.dll" owner name count))
    changeSlot directory "StreamWriter" "Flush"

let retainPath (target: string) =
    use lib = ModuleDefinition.ReadModule(fsi.CommandLineArgs.[1])
    let t = lib.GetType("System.IO.FileStream")
    let method = t.Methods |> Seq.find (fun m -> m.Name = "TryOpen")
    let saved = FieldDefinition("saved", FieldAttributes.Private ||| FieldAttributes.Static, lib.TypeSystem.String)
    t.Fields.Add(saved)
    let il = method.Body.GetILProcessor()
    let first = method.Body.Instructions.[0]
    il.InsertBefore(first, il.Create(OpCodes.Ldarg_0))
    il.InsertBefore(first, il.Create(OpCodes.Stsfld, saved))
    lib.Write(target)

if fsi.CommandLineArgs.Length > 4 then
    retainPath (System.IO.Path.Combine(fsi.CommandLineArgs.[4], "TryOpen.dll"))
