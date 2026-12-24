// Changing a helper, lazy expansion or a virtual implementation must
// invalidate the contract even when the public signatures stay the same.
open Mono.Cecil
open Mono.Cecil.Cil

let cases =
    [ "JsonNode", "Parse", "String"
      "JsonNode", "CreateNode", "JsonElement"
      "JsonNode", "AssignParent", "JsonNode"
      "JsonNode", "get_Item", "String"
      "JsonNode", "set_Item", "String"
      "JsonNode", "GetPath", ""
      "JsonNode", "GetValue", ""
      "JsonNode", "ToJsonString", "JsonSerializerOptions"
      "JsonArray", "get_List", ""
      "JsonArray", "Add", "T"
      "JsonArray", "Insert", "Int32"
      "JsonObject", "Remove", "String"
      "JsonValue", "Create", "String"
      "JsonValuePrimitive", "WriteTo", "Utf8JsonWriter"
      "JsonValueOfElement", "WriteTo", "Utf8JsonWriter"
      "JsonSerializerOptions", "set_WriteIndented", "Boolean" ]

for owner, name, arg in cases do
    use lib = ModuleDefinition.ReadModule(fsi.CommandLineArgs.[1])
    let ns = if owner = "JsonSerializerOptions" then "System.Text.Json." else "System.Text.Json.Nodes."
    let t = lib.GetType(ns + owner)
    let m = t.Methods |> Seq.find (fun m ->
        m.Name = name &&
        (if m.HasParameters then m.Parameters.[0].ParameterType.Name = arg else arg = ""))
    let fieldType = if m.IsStatic then m.Parameters.[0].ParameterType else t :> TypeReference
    let saved = FieldDefinition("saved", FieldAttributes.Static ||| FieldAttributes.Private, fieldType)
    t.Fields.Add(saved)
    let il = m.Body.GetILProcessor()
    let first = m.Body.Instructions.[0]
    il.InsertBefore(first, il.Create(OpCodes.Ldarg_0))
    il.InsertBefore(first, il.Create(OpCodes.Stsfld, saved))
    lib.Write(System.IO.Path.Combine(fsi.CommandLineArgs.[2], owner + name + arg + ".dll"))
