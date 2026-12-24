// Keep the signatures intact but publish the arena, builder or result.
open Mono.Cecil
open Mono.Cecil.Cil

for file, owner, name, input in
    [ "Replace", "Regex", "Replace", "Arena"
      "Builder", "Regex", "Replace", "StrBuilder"
      "Expand", "Regex", "AppendReplacement", "StrBuilder"
      "TakeString", "StrBuilder", "TakeString", "" ] do
    use lib = ModuleDefinition.ReadModule(fsi.CommandLineArgs.[1])
    let t = lib.GetType(owner)
    let m = t.Methods |> Seq.find (fun m ->
        m.Name = name && (input = "" ||
            (m.Parameters.[0].ParameterType.FullName = input &&
             not m.Parameters.[2].ParameterType.IsFunctionPointer)))
    let fieldType = if input = "" then m.ReturnType else m.Parameters.[0].ParameterType
    let saved = FieldDefinition("saved", FieldAttributes.Static ||| FieldAttributes.Private, fieldType)
    t.Fields.Add(saved)
    let il = m.Body.GetILProcessor()
    let at = if input = "" then m.Body.Instructions |> Seq.last else m.Body.Instructions.[0]
    let load = if input = "" then OpCodes.Dup elif m.IsStatic then OpCodes.Ldarg_0 else OpCodes.Ldarg_1
    il.InsertBefore(at, il.Create(load))
    il.InsertBefore(at, il.Create(OpCodes.Stsfld, saved))
    lib.Write(System.IO.Path.Combine(fsi.CommandLineArgs.[2], file + ".dll"))
