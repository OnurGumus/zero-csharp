// Keep the signatures but lose the wake registration on return, or
// publish the short-lived callback state or timer.
open Mono.Cecil
open Mono.Cecil.Cil

for name in [ "Dispose"; "Unlink"; "Register"; "WaitForNextTick" ] do
    use lib = ModuleDefinition.ReadModule(fsi.CommandLineArgs.[1])
    let owner =
        if name = "Dispose" then "CancellationTokenRegistration"
        elif name = "Unlink" || name = "Register" then "CancellationTokenSource"
        else "PeriodicTimer"
    let t = lib.GetType("System.Threading." + owner)
    let method = t.Methods |> Seq.find (fun m -> m.Name = name)
    let il = method.Body.GetILProcessor()
    if name = "Dispose" || name = "Unlink" then
        method.Body.Instructions.Clear()
        il.Append(il.Create(OpCodes.Ret))
    else
        let valueType, load =
            if name = "Register" then lib.TypeSystem.Object, OpCodes.Ldarg_3
            else t :> TypeReference, OpCodes.Ldarg_0
        let field = FieldDefinition("saved", FieldAttributes.Static ||| FieldAttributes.Private, valueType)
        t.Fields.Add(field)
        let first = method.Body.Instructions.[0]
        il.InsertBefore(first, il.Create(load))
        il.InsertBefore(first, il.Create(OpCodes.Stsfld, field))
    lib.Write(System.IO.Path.Combine(fsi.CommandLineArgs.[2], name + ".dll"))
