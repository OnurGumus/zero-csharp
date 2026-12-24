// Modify the factory, virtual bodies and both stages of disposal one
// at a time, while keeping each public signature unchanged.
open Mono.Cecil
open Mono.Cecil.Cil

let cases =
    [ "XmlReader", "Create", "TextReader"
      "XmlReader", "ReadToFollowing", "String"
      "XmlTextReaderImpl", "Read", ""
      "XmlReader", "Dispose", ""
      "XmlReader", "Dispose", "Boolean"
      "XmlTextReaderImpl", "Close", ""
      "XmlWriter", "Create", "StringBuilder"
      "XmlWriter", "WriteElementString", "String"
      "XmlWellFormedWriter", "WriteEndElement", ""
      "XmlWriter", "Dispose", ""
      "XmlWriter", "Dispose", "Boolean"
      "XmlWellFormedWriter", "Close", "" ]

for owner, name, arg in cases do
    use lib = ModuleDefinition.ReadModule(fsi.CommandLineArgs.[1])
    let t = lib.GetType("System.Xml." + owner)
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
