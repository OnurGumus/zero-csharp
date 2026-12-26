// Same API, but publishing this instance would keep the whole graph
// alive after the caller's temporary scope has closed.
open Mono.Cecil
open Mono.Cecil.Cil

for name, methodName in [ "CompressionStream", "Dispose"; "ZipArchiveEntry", "Open" ] do
    use lib = ModuleDefinition.ReadModule(fsi.CommandLineArgs.[1])
    let t = lib.GetType("System.IO.Compression." + name)
    let method = t.Methods |> Seq.find (fun m -> m.Name = methodName)
    let field = FieldDefinition("saved", FieldAttributes.Static ||| FieldAttributes.Private, t)
    t.Fields.Add(field)
    let il = method.Body.GetILProcessor()
    let first = method.Body.Instructions.[0]
    il.InsertBefore(first, il.Create(OpCodes.Ldarg_0))
    il.InsertBefore(first, il.Create(OpCodes.Stsfld, field))
    lib.Write(System.IO.Path.Combine(fsi.CommandLineArgs.[2], name + ".dll"))
