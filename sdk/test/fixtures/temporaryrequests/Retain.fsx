// Keep public signatures intact while breaking the wait, the drain of
// pending helpers, or the lifetime of the promoted error.
open System.IO
open Mono.Cecil
open Mono.Cecil.Cil

let args = fsi.CommandLineArgs
let change (owner: string) name mutate =
    use m = ModuleDefinition.ReadModule(args.[1])
    let t = m.GetType(owner)
    let method = t.Methods |> Seq.find (fun x -> x.Name = name)
    mutate method
    m.Write(Path.Combine(args.[2], name + ".dll"))

let call (m: MethodDefinition) name =
    m.Body.Instructions |> Seq.find (fun i ->
        match i.Operand with
        | :? MethodReference as callee -> callee.Name = name
        | _ -> false)

change "Temporary/AsyncHandler/Round" "Start" (fun m ->
    let pending = m.DeclaringType.Fields |> Seq.find (fun f -> f.Name = "_pending")
    let ret = m.Body.Instructions |> Seq.last
    ret.Previous.Operand <- pending)

change "System.Threading.Tasks.ValueTask`1" "get_Result" (fun m ->
    let wait = call m "WaitDone"
    wait.OpCode <- OpCodes.Pop
    wait.Operand <- null)

change "System.Threading.Tasks.Task" "WaitDone" (fun m ->
    m.Body.Instructions.[2].OpCode <- OpCodes.Brtrue_S)

change "Temporary/AsyncHandler/Round" "Resume" (fun m ->
    let pending = call m "PendingRequestTask"
    pending.Next.Next.Next.OpCode <- OpCodes.Brtrue_S)

change "Temporary/AsyncHandler/Round" "Finish" (fun m ->
    let field = FieldDefinition("saved", FieldAttributes.Private ||| FieldAttributes.Static,
                                m.Parameters.[1].ParameterType)
    m.DeclaringType.Fields.Add(field)
    let il = m.Body.GetILProcessor()
    let first = m.Body.Instructions.[0]
    il.InsertBefore(first, il.Create(OpCodes.Ldarg_2))
    il.InsertBefore(first, il.Create(OpCodes.Stsfld, field)))
