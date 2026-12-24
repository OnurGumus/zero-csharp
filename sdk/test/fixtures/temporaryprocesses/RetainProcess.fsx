// Same signatures, but one implementation keeps the receiver or an argument.
open Mono.Cecil
open Mono.Cecil.Cil

for file, owner, name in
    [ "Capture", "System.Diagnostics.Process", "Capture"
      "Dispose", "System.Diagnostics.Process", "Dispose"
      "Directory", "System.Diagnostics.ProcessStartInfo", "set_WorkingDirectory"
      "Environment", "System.Diagnostics.ProcessEnvironment", "set_Item"
      "Output", "System.Diagnostics.ProcessTextOutput", "get_StandardOutput"
      "Lines", "System.Diagnostics.Process", "MoveNext"
      "Pipe", "System.Diagnostics.PipeStream", "Write"
      "Start", "Microsoft.Win32.SafeHandles.SafeProcessHandle", "Start"
      "Close", "Microsoft.Win32.SafeHandles.SafeFileHandle", "Dispose"
      "Wait", "ProcessNative", "WaitForExit"
      "Arguments", "System.Collections.ObjectModel.Collection`1", "Add"
      "Stream", "System.IO.Stream", "Close"
      "Flush", "System.IO.StreamWriter", "set_AutoFlush"
      "Writer", "System.IO.TextWriter", "Close" ] do
    use lib = ModuleDefinition.ReadModule(fsi.CommandLineArgs.[1])
    let root = lib.GetType(owner)
    let t =
        if file = "Lines" then
            root.NestedTypes |> Seq.find (fun t -> t.Name.StartsWith("<Lines>d__"))
        else root
    let m = t.Methods |> Seq.find (fun m -> m.Name = name)
    let value =
        if m.IsStatic || file = "Arguments" then m.Parameters.[0].ParameterType
        else t :> TypeReference
    let saved = FieldDefinition("saved", FieldAttributes.Static ||| FieldAttributes.Private, value)
    t.Fields.Add(saved)
    let il = m.Body.GetILProcessor()
    let first = m.Body.Instructions.[0]
    il.InsertBefore(first, il.Create(if file = "Arguments" then OpCodes.Ldarg_1 else OpCodes.Ldarg_0))
    il.InsertBefore(first, il.Create(OpCodes.Stsfld, saved))
    lib.Write(System.IO.Path.Combine(fsi.CommandLineArgs.[2], file + ".dll"))
