// Save the struct receiver or the first parameter of a static helper.
// Leave the signatures and the rest of the implementation unchanged.
open Mono.Cecil
open Mono.Cecil.Cil

let cases =
    [ "JsonElement", "EnumerateObject"
      "JsonElement", "EnumerateArray"
      "JsonElement", "get_ValueKind"
      "JsonProperty", "get_Name"
      "JsonProperty", "get_Value"
      "ObjectEnumerator", "GetEnumerator"
      "ObjectEnumerator", "MoveNext"
      "ObjectEnumerator", "get_Current"
      "ObjectEnumerator", "Dispose"
      "ArrayEnumerator", "GetEnumerator"
      "ArrayEnumerator", "MoveNext"
      "ArrayEnumerator", "get_Current"
      "ArrayEnumerator", "Dispose"
      "JsonElement", "WriteTo"
      "JsonElement", "WriteRow"
      "JsonElement", "DeepEquals"
      "JsonElement", "UnorderedEquals"
      "Utf8JsonWriter", "WriteNumberValue" ]

for owner, name in cases do
    use lib = ModuleDefinition.ReadModule(fsi.CommandLineArgs.[1])
    let path = if owner.EndsWith("Enumerator") then "JsonElement/" + owner else owner
    let t = lib.GetType("System.Text.Json." + path)
    let m = t.Methods |> Seq.find (fun m ->
        m.Name = name && (name <> "WriteNumberValue" ||
            m.Parameters.[0].ParameterType.FullName = "System.ReadOnlySpan`1<System.Byte>"))
    let fieldType = if m.IsStatic then m.Parameters.[0].ParameterType else t :> TypeReference
    let saved = FieldDefinition("saved", FieldAttributes.Static ||| FieldAttributes.Private, fieldType)
    t.Fields.Add(saved)
    let il = m.Body.GetILProcessor()
    let first = m.Body.Instructions.[0]
    il.InsertBefore(first, il.Create(OpCodes.Ldarg_0))
    if m.HasThis && t.IsValueType then il.InsertBefore(first, il.Create(OpCodes.Ldobj, fieldType))
    il.InsertBefore(first, il.Create(OpCodes.Stsfld, saved))
    lib.Write(System.IO.Path.Combine(fsi.CommandLineArgs.[2], owner + name + ".dll"))
