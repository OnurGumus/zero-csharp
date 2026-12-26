// Keep the same public signatures. One change publishes the comparison
// key, one publishes the decoded result, and two save an error message
// at different points in the call chain.
open Mono.Cecil
open Mono.Cecil.Cil

for name in [ "ValueTextEquals"; "GetString"; "Error"; "JsonException" ] do
    use lib = ModuleDefinition.ReadModule(fsi.CommandLineArgs.[1])
    let method =
        if name = "JsonException" then
            lib.GetType("System.Text.Json.JsonException").Methods
            |> Seq.find (fun m -> m.IsConstructor && m.Parameters.Count = 4)
        else
            lib.GetType("System.Text.Json.Utf8JsonReader").Methods
            |> Seq.find (fun m -> m.Name = name && (name = "GetString" ||
                m.Parameters.[0].ParameterType.MetadataType = MetadataType.String))
    let saved = FieldDefinition("saved", FieldAttributes.Static ||| FieldAttributes.Private,
                                lib.TypeSystem.String)
    method.DeclaringType.Fields.Add(saved)
    let il = method.Body.GetILProcessor()
    let at =
        if name = "GetString" then method.Body.Instructions |> Seq.last
        else method.Body.Instructions.[0]
    il.InsertBefore(at, il.Create(if name = "GetString" then OpCodes.Dup else OpCodes.Ldarg_1))
    il.InsertBefore(at, il.Create(OpCodes.Stsfld, saved))
    lib.Write(System.IO.Path.Combine(fsi.CommandLineArgs.[2], name + ".dll"))
