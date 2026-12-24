// Keep a reference to the receiver without changing the public signature.
open Mono.Cecil
open Mono.Cecil.Cil

let cases =
    [ "XmlImplementation", ".ctor", ""
      "NameTable", ".ctor", ""
      "NameTable", "Add", "String"
      "XmlDocument", "LoadXml", "String"
      "XmlLoader", "Load", "XmlDocument"
      "XmlElement", "set_InnerXml", "String"
      "XmlNode", "AppendChild", "XmlNode"
      "XmlDocument", "GetElementsByTagName", "String"
      "XmlElementList", "GetEnumerator", ""
      "XmlElementListEnumerator", "get_Current", ""
      "XmlEmptyElementListEnumerator", "MoveNext", ""
      "XmlDocument", "Save", "TextWriter"
      "StringWriter", "Write", "String"
      "StringWriter", "ToString", ""
      "TextWriter", "Dispose", ""
      "StringWriter", "Dispose", "Boolean" ]

for owner, name, arg in cases do
    use lib = ModuleDefinition.ReadModule(fsi.CommandLineArgs.[1])
    let space = if owner.EndsWith("Writer") then "System.IO." else "System.Xml."
    let t = lib.GetType(space + owner)
    let m = t.Methods |> Seq.find (fun m ->
        m.Name = name &&
        (if m.HasParameters then m.Parameters.[0].ParameterType.Name = arg else arg = ""))
    let fieldType = t :> TypeReference
    let saved = FieldDefinition("saved", FieldAttributes.Static ||| FieldAttributes.Private, fieldType)
    t.Fields.Add(saved)
    let il = m.Body.GetILProcessor()
    let at =
        if m.IsConstructor then m.Body.Instructions |> Seq.find (fun op -> op.OpCode = OpCodes.Ret)
        else m.Body.Instructions.[0]
    il.InsertBefore(at, il.Create(OpCodes.Ldarg_0))
    il.InsertBefore(at, il.Create(OpCodes.Stsfld, saved))
    lib.Write(System.IO.Path.Combine(fsi.CommandLineArgs.[2], owner + name + arg + ".dll"))
