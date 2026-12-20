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
exit.Operand <- success
program.Write(fsi.CommandLineArgs.[2])
