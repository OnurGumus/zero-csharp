// Keep public signatures intact, but retain one value from each path.
open Mono.Cecil
open Mono.Cecil.Cil

for file, owner, name, arg in
    [ "Create", "StrBuilder", "Create", "Arena"
      "Format", "Str", "Format", "Arena"
      "Literal", "StrBuilder/InterpolatedHandler", "AppendLiteral", "System.String"
      "Copy", "StrBuilder", "ToArenaString", "Arena"
      "Concat", "Str", "Concat", "Arena"
      "Print", "System.Console", "WriteLine", "System.String" ] do
    use lib = ModuleDefinition.ReadModule(fsi.CommandLineArgs.[1])
    let t = lib.GetType(owner)
    let m = t.Methods |> Seq.find (fun m ->
        m.Name = name && m.HasParameters && m.Parameters.[0].ParameterType.FullName = arg &&
        (file <> "Print" || m.Parameters.Count = 2))
    let saved = FieldDefinition("saved", FieldAttributes.Static ||| FieldAttributes.Private,
                                m.Parameters.[0].ParameterType)
    t.Fields.Add(saved)
    let il = m.Body.GetILProcessor()
    let first = m.Body.Instructions.[0]
    il.InsertBefore(first, il.Create(if m.IsStatic then OpCodes.Ldarg_0 else OpCodes.Ldarg_1))
    il.InsertBefore(first, il.Create(OpCodes.Stsfld, saved))
    lib.Write(System.IO.Path.Combine(fsi.CommandLineArgs.[2], file + ".dll"))
