open Mono.Cecil

// Keep the same number of joins but wait for the sender twice.
let change (source: string) (output: string) =
    use library = ModuleDefinition.ReadModule(source)
    let socket = library.GetType("System.Net.WebSockets.WebSocket")
    let dispose = socket.Methods |> Seq.find (fun m -> m.Name = "Dispose")
    let reader = dispose.Body.Instructions |> Seq.find (fun i ->
        match i.Operand with
        | :? FieldReference as f -> f.Name = "_reader"
        | _ -> false)
    reader.Operand <- socket.Fields |> Seq.find (fun f -> f.Name = "_sending")
    library.Write(output)

change fsi.CommandLineArgs.[1] fsi.CommandLineArgs.[2]
