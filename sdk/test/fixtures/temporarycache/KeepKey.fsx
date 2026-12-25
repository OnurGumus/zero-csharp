open Mono.Cecil
open Mono.Cecil.Cil

// Same public API, but the cache now retains a key after its scope ends.
let change (source: string) (output: string) =
    use lib = ModuleDefinition.ReadModule(source)
    let cache = lib.GetType("Microsoft.Extensions.Caching.Memory.MemoryCache")
    let store = cache.Methods |> Seq.find (fun m -> m.Name = "Store")
    let field = FieldDefinition("lastKey", FieldAttributes.Static ||| FieldAttributes.Private, lib.TypeSystem.Object)
    cache.Fields.Add(field)
    let il = store.Body.GetILProcessor()
    let first = store.Body.Instructions.[0]
    il.InsertBefore(first, il.Create(OpCodes.Ldarg_1))
    il.InsertBefore(first, il.Create(OpCodes.Stsfld, field))
    lib.Write(output)

change fsi.CommandLineArgs.[1] fsi.CommandLineArgs.[2]
