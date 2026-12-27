// Keep all signatures unchanged, but keep an object of a printf in a static.
open System.IO
open Mono.Cecil
open Mono.Cecil.Cil

let args = fsi.CommandLineArgs
let change label file typeName methodName (kind: ModuleDefinition -> TypeReference) (pick: MethodDefinition -> Instruction) =
    use lib = ModuleDefinition.ReadModule(Path.Combine(args.[1], file))
    let t = lib.GetType("Microsoft.FSharp.Core." + typeName)
    let m = t.Methods |> Seq.find (fun m -> m.Name = methodName)
    let saved = FieldDefinition("saved", FieldAttributes.Static ||| FieldAttributes.Private, kind lib)
    t.Fields.Add(saved)
    let il = m.Body.GetILProcessor()
    let made = pick m
    il.InsertAfter(made, il.Create(OpCodes.Stsfld, saved))
    il.InsertAfter(made, il.Create(OpCodes.Dup))
    lib.Write(Path.Combine(args.[2] + "-" + label, file))

let after (test: Instruction -> bool) (m: MethodDefinition) = m.Body.Instructions |> Seq.find test
let text (lib: ModuleDefinition) = lib.TypeSystem.String
let calls name (op: Instruction) =
    match op.Operand with
    | :? MethodReference as call -> call.Name = name
    | _ -> false

change "Text" "FSharp.Printf.dll" "PrintfRun" "Deliver" text (after (calls "render"))
change "Values" "FSharp.Printf.dll" "PrintfRun" "Run1" (fun lib -> ArrayType(lib.TypeSystem.Object))
    (after (fun op -> op.OpCode = OpCodes.Newarr))
change "Builder" "fsharp/FSharp.Core.dll" "PrintfImpl" "render"
    (fun lib -> lib.GetTypeReferences() |> Seq.find (fun r -> r.FullName = "System.Text.StringBuilder"))
    (after (fun op -> op.OpCode = OpCodes.Newobj && op.Operand.ToString().Contains "StringBuilder"))

// And one that puts its text in the format's own array of values.
let share () =
    use lib = ModuleDefinition.ReadModule(Path.Combine(args.[1], "FSharp.Printf.dll"))
    let m = lib.GetType("Microsoft.FSharp.Core.PrintfRun").Methods |> Seq.find (fun m -> m.Name = "Deliver")
    let il = m.Body.GetILProcessor()
    let start = m.Body.Instructions.[0]
    for op in [ il.Create(OpCodes.Ldarg_2); il.Create(OpCodes.Ldc_I4_0); il.Create(OpCodes.Ldarg_1); il.Create(OpCodes.Stelem_Ref) ] do
        il.InsertBefore(start, op)
    lib.Write(Path.Combine(args.[2] + "-Captures", "FSharp.Printf.dll"))

// The same array, reached by a jump past the new one.
let jump () =
    use lib = ModuleDefinition.ReadModule(Path.Combine(args.[1], "FSharp.Printf.dll"))
    let m = lib.GetType("Microsoft.FSharp.Core.PrintfRun").Methods |> Seq.find (fun m -> m.Name = "Deliver")
    let il = m.Body.GetILProcessor()
    let start = m.Body.Instructions.[0]
    let join = il.Create(OpCodes.Dup)
    for op in [ il.Create(OpCodes.Ldarg_2); il.Create(OpCodes.Br, join)
                il.Create(OpCodes.Ldc_I4_1); il.Create(OpCodes.Newarr, lib.TypeSystem.Object)
                join; il.Create(OpCodes.Ldc_I4_0); il.Create(OpCodes.Ldarg_1); il.Create(OpCodes.Box, lib.TypeSystem.String)
                il.Create(OpCodes.Stelem_Ref); il.Create(OpCodes.Pop) ] do
        il.InsertBefore(start, op)
    lib.Write(Path.Combine(args.[2] + "-Jump", "FSharp.Printf.dll"))

// An object made with the text, which keeps it in a method that the runtime
// calls for its base type or an interface.
let late label (owner: string) name (result: ModuleDefinition -> TypeReference) =
    use lib = ModuleDefinition.ReadModule(Path.Combine(args.[1], "FSharp.Printf.dll"))
    let core = lib.TypeSystem.Object.Scope
    let keeper = TypeDefinition("", "Keeper", TypeAttributes.Class ||| TypeAttributes.Sealed, lib.TypeSystem.Object)
    let held = FieldDefinition("Held", FieldAttributes.Private, lib.TypeSystem.String)
    let saved = FieldDefinition("saved", FieldAttributes.Static ||| FieldAttributes.Private, lib.TypeSystem.String)
    keeper.Fields.Add held
    keeper.Fields.Add saved
    let objectCtor = MethodReference(".ctor", lib.TypeSystem.Void, lib.TypeSystem.Object, HasThis = true)
    let ctor = MethodDefinition(".ctor", MethodAttributes.Public ||| MethodAttributes.HideBySig ||| MethodAttributes.SpecialName ||| MethodAttributes.RTSpecialName, lib.TypeSystem.Void)
    ctor.Parameters.Add(ParameterDefinition lib.TypeSystem.String)
    let il = ctor.Body.GetILProcessor()
    for op in [ il.Create(OpCodes.Ldarg_0); il.Create(OpCodes.Call, objectCtor); il.Create(OpCodes.Ldarg_0)
                il.Create(OpCodes.Ldarg_1); il.Create(OpCodes.Stfld, held); il.Create(OpCodes.Ret) ] do il.Append op
    let slot = if owner = "Object" then MethodAttributes.ReuseSlot else MethodAttributes.NewSlot
    let keep = MethodDefinition(name, MethodAttributes.Public ||| MethodAttributes.HideBySig ||| MethodAttributes.Virtual ||| slot, result lib)
    let il = keep.Body.GetILProcessor()
    for op in [ il.Create(OpCodes.Ldarg_0); il.Create(OpCodes.Ldfld, held); il.Create(OpCodes.Stsfld, saved) ] do il.Append op
    if owner = "Object" then il.Append(il.Create OpCodes.Ldnull)
    il.Append(il.Create OpCodes.Ret)
    keeper.Methods.Add ctor
    keeper.Methods.Add keep
    let ownerType = TypeReference("System", owner, lib, core)
    if owner <> "Object" then keeper.Interfaces.Add(InterfaceImplementation ownerType)
    lib.Types.Add keeper
    let m = lib.GetType("Microsoft.FSharp.Core.PrintfRun").Methods |> Seq.find (fun m -> m.Name = "Deliver")
    let il = m.Body.GetILProcessor()
    let start = m.Body.Instructions.[0]
    let call = MethodReference(name, result lib, ownerType, HasThis = true)
    for op in [ il.Create(OpCodes.Ldarg_1); il.Create(OpCodes.Newobj, ctor); il.Create(OpCodes.Callvirt, call) ] do
        il.InsertBefore(start, op)
    if owner = "Object" then il.InsertBefore(start, il.Create OpCodes.Pop)
    lib.Write(Path.Combine(args.[2] + "-" + label, "FSharp.Printf.dll"))

share ()
jump ()
late "Dispose" "IDisposable" "Dispose" (fun lib -> lib.TypeSystem.Void)
late "ToString" "Object" "ToString" (fun lib -> lib.TypeSystem.String)

// The console's side: put the text in an object that a static holds, and in
// one that comes from anywhere else.
let hold label (load: FieldDefinition -> Instruction) =
    use lib = ModuleDefinition.ReadModule(Path.Combine(args.[1], "BflatLib.dll"))
    let holder = TypeDefinition("", "Holder", TypeAttributes.Class, lib.TypeSystem.Object)
    let instance = FieldDefinition("Instance", FieldAttributes.Static ||| FieldAttributes.Public, holder)
    let held = FieldDefinition("Held", FieldAttributes.Public, lib.TypeSystem.String)
    holder.Fields.Add instance
    holder.Fields.Add held
    lib.Types.Add holder
    let write = lib.GetType("Out").Methods |> Seq.find (fun m -> m.FullName = "System.Void Out::Write(System.String)")
    let il = write.Body.GetILProcessor()
    let start = write.Body.Instructions.[0]
    for op in [ load instance; il.Create(OpCodes.Ldarg_0); il.Create(OpCodes.Stfld, held) ] do
        il.InsertBefore(start, op)
    lib.Write(Path.Combine(args.[2] + "-" + label, "BflatLib.dll"))

hold "Instance" (fun instance -> Instruction.Create(OpCodes.Ldsfld, instance))
hold "Held" (fun _ -> Instruction.Create(OpCodes.Ldnull))
