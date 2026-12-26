// Keep all signatures unchanged, but retain the path or descriptor.
open Mono.Cecil
open Mono.Cecil.Cil

let args = fsi.CommandLineArgs
for owner, name, count, label in
    [ "File", "Copy", 2, "Copy"
      "File", "Move", 3, "Move"
      "File", "Delete", 1, "Delete"
      "File", "Transfer", 4, "Transfer"
      "File", "CheckPath", 3, "CheckPath"
      "FileInfo", ".ctor", 1, "Constructor"
      "FileSystemInfo", ".ctor", 2, "Base"
      "FileSystemInfo", "Refresh", 0, "Refresh"
      "FileSystemInfo", "get_Name", 0, "Name"
      "FileSystemInfo", "get_LastWriteTimeUtc", 0, "Date" ] do
    use lib = ModuleDefinition.ReadModule(args.[1])
    let t = lib.GetType(owner)
    let m = t.Methods |> Seq.find (fun m ->
        m.Name = name && m.Parameters.Count = count &&
        (count = 0 || m.Parameters.[0].ParameterType.FullName = "System.String"))
    let path = m.IsStatic || m.IsConstructor
    let fieldType = if path then lib.TypeSystem.String else t :> TypeReference
    let saved = FieldDefinition("saved", FieldAttributes.Static ||| FieldAttributes.Private, fieldType)
    t.Fields.Add(saved)
    let il = m.Body.GetILProcessor()
    let start = m.Body.Instructions.[0]
    il.InsertBefore(start, il.Create(if m.IsConstructor then OpCodes.Ldarg_1 else OpCodes.Ldarg_0))
    il.InsertBefore(start, il.Create(OpCodes.Stsfld, saved))
    lib.Write(System.IO.Path.Combine(args.[2], label + ".dll"))
