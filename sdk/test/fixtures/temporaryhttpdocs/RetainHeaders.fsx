open Mono.Cecil
open Mono.Cecil.Cil

// Keep a temporary reference while preserving the public signatures.
let retain name methodName (output: string) =
    use library = ModuleDefinition.ReadModule(fsi.CommandLineArgs.[1])
    let owner = library.GetType("System.Net.Http." + name)
    let target = owner.Methods |> Seq.find (fun m -> m.Name = methodName)
    let saved = FieldDefinition("saved", FieldAttributes.Private ||| FieldAttributes.Static, owner)
    owner.Fields.Add(saved)
    let il = target.Body.GetILProcessor()
    let first = target.Body.Instructions.[0]
    il.InsertBefore(first, il.Create(OpCodes.Ldarg_0))
    il.InsertBefore(first, il.Create(OpCodes.Stsfld, saved))
    library.Write(output)

retain "Headers.HttpHeaders" "TryGetValues" fsi.CommandLineArgs.[2]
retain "ResponseStream" "Dispose" fsi.CommandLineArgs.[3]
retain "HttpResponseMessage" "Dispose" fsi.CommandLineArgs.[4]
