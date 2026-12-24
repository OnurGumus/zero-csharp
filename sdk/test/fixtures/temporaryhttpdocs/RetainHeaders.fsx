open Mono.Cecil
open Mono.Cecil.Cil

// Same signature, but the lookup keeps the request's headers alive.
let retain () =
    use library = ModuleDefinition.ReadModule(fsi.CommandLineArgs.[1])
    let headers = library.GetType("System.Net.Http.Headers.HttpHeaders")
    let lookup = headers.Methods |> Seq.find (fun m -> m.Name = "TryGetValues")
    let saved = FieldDefinition("saved", FieldAttributes.Private ||| FieldAttributes.Static, headers)
    headers.Fields.Add(saved)
    let il = lookup.Body.GetILProcessor()
    let first = lookup.Body.Instructions.[0]
    il.InsertBefore(first, il.Create(OpCodes.Ldarg_0))
    il.InsertBefore(first, il.Create(OpCodes.Stsfld, saved))
    library.Write(fsi.CommandLineArgs.[2])

retain ()
