// A matching public signature is insufficient if the method now saves
// the input string or a reference to the document in a static field.
open Mono.Cecil
open Mono.Cecil.Cil

let retain name =
    use lib = ModuleDefinition.ReadModule(fsi.CommandLineArgs.[1])
    let document = lib.GetType("System.Text.Json.JsonDocument")
    let owner =
        if name = "GetString" then lib.GetType("System.Text.Json.JsonElement")
        elif name.StartsWith("get_") && name <> "get_RootElement" then lib.GetType("System.Text.Json.JsonException")
        else document
    let method = owner.Methods |> Seq.find (fun m ->
        m.Name = name && (name <> "Parse" || m.Parameters.[0].ParameterType.FullName = "System.String"))
    let savedType =
        if name = "Parse" then lib.TypeSystem.String
        elif name = "GetString" then document :> TypeReference
        else owner :> TypeReference
    let saved = FieldDefinition("saved", FieldAttributes.Static ||| FieldAttributes.Private, savedType)
    owner.Fields.Add(saved)
    let il = method.Body.GetILProcessor()
    let first = method.Body.Instructions.[0]
    il.InsertBefore(first, il.Create(OpCodes.Ldarg_0))
    if name = "GetString" then
        let parent = owner.Fields |> Seq.find (fun f -> f.FieldType = document)
        il.InsertBefore(first, il.Create(OpCodes.Ldfld, parent))
    il.InsertBefore(first, il.Create(OpCodes.Stsfld, saved))
    lib.Write(System.IO.Path.Combine(fsi.CommandLineArgs.[2], name + ".dll"))

for name in [ "Parse"; "get_RootElement"; "Dispose"; "GetString"
              "get_Path"; "get_LineNumber"; "get_BytePositionInLine" ] do
    retain name
