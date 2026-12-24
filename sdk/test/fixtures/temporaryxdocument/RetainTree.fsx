// Give each implementation a static reference to its input or receiver.
open Mono.Cecil
open Mono.Cecil.Cil

let cases =
    [ "XDocument", "Parse", "String"
      "XElement", "Parse", "String"
      "XContainer", "Add", "Object"
      "XElement", "SetAttributeValue", "XName"
      "XElement", "get_Value", ""
      "XNode", "ToString", ""
      "XContainer", "GetElements", "XName"
      "Iterator", "MoveNext", "" ]

for owner, name, arg in cases do
    use lib = ModuleDefinition.ReadModule(fsi.CommandLineArgs.[1])
    let t =
        if owner = "Iterator" then
            lib.GetType("System.Xml.Linq.XContainer").NestedTypes
            |> Seq.find (fun t -> t.Name.StartsWith("<GetElements>"))
        else lib.GetType("System.Xml.Linq." + owner)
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

// Keep the original string instead of making a lasting copy, either
// inside the name or as its dictionary key.
for name in ["Get"; "GetName"] do
    for change in ["Borrow"; "Key"] do
        use lib = ModuleDefinition.ReadModule(fsi.CommandLineArgs.[1])
        let t = lib.GetType("System.Xml.Linq.XNamespace")
        let m = t.Methods |> Seq.find (fun m -> m.Name = name && m.Parameters.Count = 3)
        let ops = m.Body.Instructions
        let replace (op: Instruction) code =
            op.OpCode <- code
            op.Operand <- null
        if change = "Borrow" then
            let copy = ops |> Seq.find (fun op ->
                op.OpCode = OpCodes.Newobj &&
                (op.Operand :?> MethodReference).DeclaringType.FullName = "System.String")
            replace copy.Previous OpCodes.Nop // AsSpan
            replace copy OpCodes.Nop // new string
        else
            let setter = ops |> Seq.find (fun op ->
                op.OpCode = OpCodes.Callvirt && (op.Operand :?> MethodReference).Name = "set_Item")
            replace setter.Previous.Previous OpCodes.Nop // get_LocalName or get_NamespaceName
            replace setter.Previous.Previous.Previous OpCodes.Ldloc_0 // original name
        lib.Write(System.IO.Path.Combine(fsi.CommandLineArgs.[2], name + change + ".dll"))
