// Publish one argument from the public wrapper, Catch.Run callback or
// generated code's base class without changing any signature.
open Mono.Cecil
open Mono.Cecil.Cil

for name in [ "Deserialize"; "Serialize"; "Callback"; "ReadString"; "WriteStartElement"; "Add" ] do
    use lib = ModuleDefinition.ReadModule(fsi.CommandLineArgs.[1])
    let find owner = lib.GetType("System.Xml.Serialization." + owner)
    let serializer = find "XmlSerializer"
    let method =
        match name with
        | "Callback" ->
            serializer.NestedTypes |> Seq.collect _.Methods
            |> Seq.find (fun m -> m.Name.StartsWith("<Deserialize>"))
        | "Serialize" | "Deserialize" ->
            serializer.Methods |> Seq.find (fun m ->
                m.Name = name && m.Parameters.[0].ParameterType.Name =
                    (if name = "Serialize" then "TextWriter" else "TextReader"))
        | _ ->
            let owner =
                match name with
                | "ReadString" -> "XmlSerializationReader"
                | "Add" -> "XmlSerializerNamespaces"
                | _ -> "XmlSerializationWriter"
            (find owner).Methods |> Seq.find (fun m -> m.Name = name)
    let saved = FieldDefinition("saved", FieldAttributes.Static ||| FieldAttributes.Private,
                                method.DeclaringType)
    method.DeclaringType.Fields.Add(saved)
    let il = method.Body.GetILProcessor()
    let first = method.Body.Instructions.[0]
    il.InsertBefore(first, il.Create(OpCodes.Ldarg_0))
    il.InsertBefore(first, il.Create(OpCodes.Stsfld, saved))
    lib.Write(System.IO.Path.Combine(fsi.CommandLineArgs.[2], name + ".dll"))
