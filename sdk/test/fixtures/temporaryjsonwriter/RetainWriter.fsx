// Check that the packaging pass examines the writer, even on paths
// called through IDisposable or a helper inside the constructor.
open Mono.Cecil
open Mono.Cecil.Cil

for label in [ ".ctor"; "SetOptions"; "WriteString"; "Flush"; "Dispose"
               "DateTime"; "DateTimeOffset"; "Guid"; "WriteTrimmedDate"; "WriteQuotedAscii" ] do
    let name =
        match label with
        | "DateTime" | "DateTimeOffset" | "Guid" -> "WriteStringValue"
        | _ -> label
    use lib = ModuleDefinition.ReadModule(fsi.CommandLineArgs.[1])
    let writer = lib.GetType("System.Text.Json.Utf8JsonWriter")
    let method = writer.Methods |> Seq.find (fun m ->
        m.Name = name &&
        match name with
        | ".ctor" -> m.Parameters.[0].ParameterType.Name = "IBufferWriter`1"
        | "WriteStringValue" -> m.Parameters.[0].ParameterType.Name = label
        | "WriteString" -> m.Parameters |> Seq.forall (fun p -> p.ParameterType.FullName = "System.String")
        | _ -> true)
    let arg = match name with ".ctor" -> 1 | "WriteString" -> 2 | _ -> 0
    let fieldType =
        if arg = 0 then writer :> TypeReference
        else method.Parameters.[arg - 1].ParameterType
    let saved = FieldDefinition("saved", FieldAttributes.Static ||| FieldAttributes.Private, fieldType)
    writer.Fields.Add(saved)
    let il = method.Body.GetILProcessor()
    let first = method.Body.Instructions.[0]
    let load = [| OpCodes.Ldarg_0; OpCodes.Ldarg_1; OpCodes.Ldarg_2 |]
    il.InsertBefore(first, il.Create(load.[arg]))
    il.InsertBefore(first, il.Create(OpCodes.Stsfld, saved))
    lib.Write(System.IO.Path.Combine(fsi.CommandLineArgs.[2], label + ".dll"))
