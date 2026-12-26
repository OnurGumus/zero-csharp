open Mono.Cecil
open Mono.Cecil.Cil

// Same public API, but the cache now retains a key after its scope ends.
let change (source: string) (output: string) owner methodName =
    use lib = ModuleDefinition.ReadModule(source)
    let cache = lib.GetType("Microsoft.Extensions.Caching.Memory." + owner)
    let store = cache.Methods |> Seq.find (fun m -> m.Name = methodName)
    let field = FieldDefinition("lastKey", FieldAttributes.Static ||| FieldAttributes.Private, lib.TypeSystem.Object)
    cache.Fields.Add(field)
    let il = store.Body.GetILProcessor()
    let first = store.Body.Instructions.[0]
    il.InsertBefore(first, il.Create(OpCodes.Ldarg_1))
    il.InsertBefore(first, il.Create(OpCodes.Stsfld, field))
    lib.Write(output)

let source, output = fsi.CommandLineArgs.[1], fsi.CommandLineArgs.[2]
change source output "MemoryCache" "Store"
change source (output + ".key") "StringStorage" "CheckKey"

// A reversed test permits an arbitrary clock to run inside a scope.
let reverseClockCheck () =
    use lib = ModuleDefinition.ReadModule(source)
    let cache = lib.GetType("Microsoft.Extensions.Caching.Memory.MemoryCache")
    let getter = cache.Methods |> Seq.find (fun m -> m.Name = "get_CheckedStrings")
    let branch = getter.Body.Instructions |> Seq.find (fun i ->
        i.OpCode.Code = Code.Beq_S || i.OpCode.Code = Code.Beq)
    branch.OpCode <- OpCodes.Bne_Un
    lib.Write(output + ".clock")

reverseClockCheck ()
