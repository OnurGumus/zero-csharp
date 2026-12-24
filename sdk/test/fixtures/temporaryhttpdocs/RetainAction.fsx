// Catch.Run and its invoker must both forward the Action without keeping it.
open Mono.Cecil
open Mono.Cecil.Cil

for methodName in [ "Run"; "Invoke" ] do
    use lib = ModuleDefinition.ReadModule(fsi.CommandLineArgs.[1])
    let run = lib.GetType("Catch").Methods |> Seq.find (fun m ->
        m.FullName = "System.Exception Catch::Run(System.Action)")
    let target =
        if methodName = "Run" then run
        else lib.GetType("Catch/ActionInvoker").Methods |> Seq.find (fun m -> m.Name = "Invoke")
    let saved = FieldDefinition("saved", FieldAttributes.Static ||| FieldAttributes.Private,
                                run.Parameters.[0].ParameterType)
    target.DeclaringType.Fields.Add(saved)
    let il = target.Body.GetILProcessor()
    let at =
        if methodName = "Run" then target.Body.Instructions.[0]
        else target.Body.Instructions |> Seq.find (fun i -> i.OpCode = OpCodes.Callvirt)
    il.InsertBefore(at, il.Create(if methodName = "Run" then OpCodes.Ldarg_0 else OpCodes.Dup))
    il.InsertBefore(at, il.Create(OpCodes.Stsfld, saved))
    lib.Write(System.IO.Path.Combine(fsi.CommandLineArgs.[2], methodName + ".dll"))
