// Break the scheduler's join, or save a string on the borrowed pipe.
open Mono.Cecil
open Mono.Cecil.Cil

let args = fsi.CommandLineArgs
let save name (lib: ModuleDefinition) =
    lib.Write(System.IO.Path.Combine(args.[2], name + ".dll"))

let changeLoop () =
    use lib = ModuleDefinition.ReadModule(args.[1])
    let run = lib.GetType("Fiber").Methods |> Seq.find (fun m -> m.Name = "RunUntil")
    let live = run.Body.Instructions |> Seq.find (fun i ->
        match i.Operand with
        | :? FieldReference as f -> f.Name = "Live"
        | _ -> false)
    // Exit while fibers are still live instead of when the count reaches zero.
    live.Next.Next.OpCode <- OpCodes.Bgt_S
    save "RunUntil" lib

let retainText () =
    use lib = ModuleDefinition.ReadModule(args.[1])
    let pipe = lib.GetType("Pipe")
    let saved = FieldDefinition("saved", FieldAttributes.Private, lib.TypeSystem.String)
    pipe.Fields.Add(saved)
    let write = pipe.Methods |> Seq.find (fun m ->
        m.FullName = "System.Boolean Pipe::Write(System.String)")
    let il = write.Body.GetILProcessor()
    let first = write.Body.Instructions.[0]
    il.InsertBefore(first, il.Create(OpCodes.Ldarg_0))
    il.InsertBefore(first, il.Create(OpCodes.Ldarg_1))
    il.InsertBefore(first, il.Create(OpCodes.Stfld, saved))
    save "Write" lib

// Return before the current worker has been put back on the ready queue.
let skipYield () =
    use lib = ModuleDefinition.ReadModule(args.[1])
    let giveTurn = lib.GetType("Fiber").Methods |> Seq.find (fun m -> m.Name = "Yield")
    let il = giveTurn.Body.GetILProcessor()
    il.InsertBefore(giveTurn.Body.Instructions.[0], il.Create(OpCodes.Ret))
    save "Yield" lib

changeLoop ()
skipYield ()
retainText ()
