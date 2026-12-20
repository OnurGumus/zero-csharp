// Redirect the real compiler's suspension exit to the success epilogue.
// Everything else, including interface dispatch and the builder, stays intact.
open Mono.Cecil
open Mono.Cecil.Cil

let program = ModuleDefinition.ReadModule(fsi.CommandLineArgs.[1])
let machine =
    program.GetTypes()
    |> Seq.find (fun t -> t.Name.StartsWith("<JoinAsync>"))
let step = machine.Methods |> Seq.find (fun m -> m.Name = "MoveNext")
let call name =
    step.Body.Instructions
    |> Seq.find (fun op ->
        match op.Operand with
        | :? MethodReference as m -> m.Name = name
        | _ -> false)

let register = call "AwaitUnsafeOnCompleted"
let exit =
    if register.Next.OpCode.Code = Code.Nop then register.Next.Next
    else register.Next
let success = (call "SetResult").Previous.Previous.Previous
if (exit.OpCode.Code <> Code.Leave && exit.OpCode.Code <> Code.Leave_S) ||
   success.OpCode.Code <> Code.Ldarg_0 then failwith "unexpected compiler output"
let original = exit.Operand
exit.Operand <- success
program.Write(fsi.CommandLineArgs.[2])

// Leave suspension intact but redirect state zero past GetResult. The
// caller would silently turn a faulted helper into a successful result.
exit.Operand <- original
let dispatch =
    step.Body.Instructions
    |> Seq.find (fun op -> op.OpCode.Code = Code.Brfalse || op.OpCode.Code = Code.Brfalse_S)
// Stay inside the try block and take its normal exit to SetResult.
let normalExit = step.Body.ExceptionHandlers.[0].TryEnd.Previous
if normalExit.OpCode.Code <> Code.Leave && normalExit.OpCode.Code <> Code.Leave_S then
    failwith "expected normal exit from MoveNext"
let resume = dispatch.Operand
dispatch.OpCode <- OpCodes.Brfalse
dispatch.Operand <- normalExit
program.Write(fsi.CommandLineArgs.[3])

// Keep the control flow and GetResult, but load a different awaiter.
dispatch.Operand <- resume
let restore = exit.Next.Next
if restore.OpCode.Code <> Code.Ldfld then failwith "expected awaiter restore"
let saved = restore.Operand :?> FieldDefinition
let other = FieldDefinition("other", FieldAttributes.Private, saved.FieldType)
machine.Fields.Add(other)
restore.Operand <- other
program.Write(fsi.CommandLineArgs.[4])

// The builder used on first suspension must own the task returned
// to the caller. Change one end at a time.
restore.Operand <- saved
machine.Fields.Remove(other) |> ignore
let address = register.Previous.Previous.Previous
if address.OpCode.Code <> Code.Ldflda then failwith "expected builder address"
let builder = address.Operand :?> FieldDefinition
let second = FieldDefinition("second", builder.Attributes, builder.FieldType)
machine.Fields.Add(second)
address.Operand <- second
program.Write(fsi.CommandLineArgs.[5])

address.Operand <- builder
let factory = machine.DeclaringType.Methods |> Seq.find (fun m -> m.Name = "JoinAsync")
let returned = factory.Body.Instructions |> Seq.last |> fun op -> op.Previous.Previous
if returned.OpCode.Code <> Code.Ldflda || returned.Operand <> builder then
    failwith "expected builder before get_Task"
returned.Operand <- second
program.Write(fsi.CommandLineArgs.[6])

// A leaf helper's own wait must also return straight to the caller.
// Redirect the gate wait in Suspended, which calls no other helper.
returned.Operand <- builder
machine.Fields.Remove(second) |> ignore
let leaf =
    program.GetTypes()
    |> Seq.find (fun t -> t.Name.StartsWith("<Suspended>"))
    |> fun t -> t.Methods |> Seq.find (fun m -> m.Name = "MoveNext")
let leafCall name =
    leaf.Body.Instructions
    |> Seq.find (fun op ->
        match op.Operand with
        | :? MethodReference as m -> m.Name = name
        | _ -> false)
let leafRegister = leafCall "AwaitUnsafeOnCompleted"
let leafExit =
    if leafRegister.Next.OpCode.Code = Code.Nop then leafRegister.Next.Next
    else leafRegister.Next
let leafSuccess = (leafCall "SetResult").Previous.Previous.Previous
if (leafExit.OpCode.Code <> Code.Leave && leafExit.OpCode.Code <> Code.Leave_S) ||
   leafSuccess.OpCode.Code <> Code.Ldarg_0 then failwith "unexpected leaf helper output"
leafExit.Operand <- leafSuccess
program.Write(fsi.CommandLineArgs.[7])
