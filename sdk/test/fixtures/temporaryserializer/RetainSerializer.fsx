// The generic wrappers must not publish even a newly allocated object.
// Test both public entry points and the private write and span helpers.
open Mono.Cecil
open Mono.Cecil.Cil

for name in [ "Serialize"; "Write"; "Deserialize"; "Chars"; "Bytes" ] do
    use lib = ModuleDefinition.ReadModule(fsi.CommandLineArgs.[1])
    let owner = lib.GetType("System.Text.Json.JsonSerializer")
    let method = owner.Methods |> Seq.find (fun m ->
        m.Parameters.Count = 2 &&
        match name with
        | "Serialize" | "Write" -> m.Name = name
        | _ ->
            let input =
                match name with
                | "Chars" -> "System.ReadOnlySpan`1<System.Char>"
                | "Bytes" -> "System.ReadOnlySpan`1<System.Byte>"
                | _ -> "System.String"
            m.Name = "Deserialize" && m.Parameters.[0].ParameterType.FullName = input)
    let write = owner.Methods |> Seq.find (fun m -> m.Name = "Write")
    let buffer = write.Body.Instructions |> Seq.pick (fun op ->
        match op.Operand with
        | :? MethodReference as ctor when op.OpCode = OpCodes.Newobj &&
                                            ctor.DeclaringType.Name = "ArrayBufferWriter`1" -> Some ctor
        | _ -> None)
    let saved = FieldDefinition("saved", FieldAttributes.Static ||| FieldAttributes.Private,
                                buffer.DeclaringType)
    owner.Fields.Add(saved)
    let il = method.Body.GetILProcessor()
    let first = method.Body.Instructions.[0]
    il.InsertBefore(first, il.Create(OpCodes.Newobj, buffer))
    il.InsertBefore(first, il.Create(OpCodes.Stsfld, saved))
    lib.Write(System.IO.Path.Combine(fsi.CommandLineArgs.[2], name + ".dll"))
