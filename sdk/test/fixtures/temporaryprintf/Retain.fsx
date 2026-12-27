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

// Text put in an object that the library made earlier: by the constructor of
// another object, by calling its own constructor again, or in its ref cell.
// Then an output of the library's own, which it calls or gives to a printf.
let earlier label =
    use lib = ModuleDefinition.ReadModule(Path.Combine(args.[1], "FSharp.Printf.dll"))
    let ns = "Microsoft.FSharp.Core"
    let m = lib.GetType(ns + ".PrintfRun").Methods |> Seq.find (fun m -> m.Name = "Deliver")
    let core = lib.TypeSystem.Object.Scope
    let fsharp = lib.AssemblyReferences |> Seq.find (fun r -> r.Name = "FSharp.Core")
    let objectCtor = MethodReference(".ctor", lib.TypeSystem.Void, lib.TypeSystem.Object, HasThis = true)
    let ctorFlags = MethodAttributes.Public ||| MethodAttributes.HideBySig ||| MethodAttributes.SpecialName ||| MethodAttributes.RTSpecialName
    let refType = TypeReference(ns, "FSharpRef`1", lib, fsharp)
    refType.GenericParameters.Add(GenericParameter("T", refType))
    let textRef = GenericInstanceType refType
    textRef.GenericArguments.Add lib.TypeSystem.String
    let refCall name (result: TypeReference) =
        let call = MethodReference(name, result, textRef, HasThis = true)
        call.Parameters.Add(ParameterDefinition refType.GenericParameters.[0])
        call

    let make (name: string) (fields: FieldDefinition list) (parameters: TypeReference list) (body: ILProcessor -> Instruction list) =
        let t = TypeDefinition("", name, TypeAttributes.Class ||| TypeAttributes.Sealed, lib.TypeSystem.Object)
        let ctor = MethodDefinition(".ctor", ctorFlags, lib.TypeSystem.Void)
        for f in fields do t.Fields.Add f
        for p in parameters do ctor.Parameters.Add(ParameterDefinition p)
        let il = ctor.Body.GetILProcessor()
        il.Append(il.Create OpCodes.Ldarg_0)
        il.Append(il.Create(OpCodes.Call, objectCtor))
        for op in body il do il.Append op
        il.Append(il.Create OpCodes.Ret)
        t.Methods.Add ctor
        lib.Types.Add t
        t, ctor

    let held = FieldDefinition("Held", FieldAttributes.Public, lib.TypeSystem.String)
    let cell = FieldDefinition("Cell", FieldAttributes.Public, textRef)
    let once, onceCtor =
        make "Once" [ held; cell ] [] (fun il ->
            [ il.Create OpCodes.Ldarg_0; il.Create OpCodes.Ldnull; il.Create(OpCodes.Newobj, refCall ".ctor" lib.TypeSystem.Void)
              il.Create(OpCodes.Stfld, cell) ])
    let instance = FieldDefinition("Instance", FieldAttributes.Static ||| FieldAttributes.Public ||| FieldAttributes.InitOnly, once)
    once.Fields.Add instance
    let cctor = MethodDefinition(".cctor", MethodAttributes.Static ||| MethodAttributes.Private ||| MethodAttributes.SpecialName ||| MethodAttributes.RTSpecialName, lib.TypeSystem.Void)
    let il = cctor.Body.GetILProcessor()
    for op in [ il.Create(OpCodes.Newobj, onceCtor); il.Create(OpCodes.Stsfld, instance); il.Create OpCodes.Ret ] do il.Append op
    once.Methods.Add cctor

    let il = m.Body.GetILProcessor()
    let start = m.Body.Instructions.[0]
    let insert ops = for op in ops do il.InsertBefore(start, op)
    let targetType = lib.GetType(ns + ".IPrintfTarget")
    let keeper () =
        // Write saves the text; the constructor does nothing.
        let saved = FieldDefinition("saved", FieldAttributes.Static ||| FieldAttributes.Private, lib.TypeSystem.String)
        let t, ctor = make "Keeper" [ saved ] [] (fun _ -> [])
        t.Interfaces.Add(InterfaceImplementation targetType)
        for declared in targetType.Methods do
            let own = MethodDefinition(declared.Name, MethodAttributes.Public ||| MethodAttributes.HideBySig ||| MethodAttributes.Virtual ||| MethodAttributes.NewSlot, declared.ReturnType)
            for p in declared.Parameters do own.Parameters.Add(ParameterDefinition p.ParameterType)
            let il = own.Body.GetILProcessor()
            if declared.Name = "Write" then
                for op in [ il.Create OpCodes.Ldarg_1; il.Create(OpCodes.Stsfld, saved); il.Create OpCodes.Ldnull ] do il.Append op
            else il.Append(il.Create OpCodes.Ldc_I4_0)
            il.Append(il.Create OpCodes.Ret)
            t.Methods.Add own
        t, ctor

    match label with
    | "Other" ->
        let ctor = MethodDefinition(".ctor", ctorFlags, lib.TypeSystem.Void)
        for p in [ once :> TypeReference; lib.TypeSystem.String ] do ctor.Parameters.Add(ParameterDefinition p)
        let il' = ctor.Body.GetILProcessor()
        for op in [ il'.Create OpCodes.Ldarg_0; il'.Create(OpCodes.Call, objectCtor); il'.Create OpCodes.Ldarg_1
                    il'.Create OpCodes.Ldarg_2; il'.Create(OpCodes.Stfld, held); il'.Create OpCodes.Ret ] do il'.Append op
        once.Methods.Add ctor
        insert [ il.Create(OpCodes.Ldsfld, instance); il.Create OpCodes.Ldarg_1; il.Create(OpCodes.Newobj, ctor); il.Create OpCodes.Pop ]
    | "Again" ->
        let t, ctor =
            make "Twice" [ FieldDefinition("Text", FieldAttributes.Public, lib.TypeSystem.String) ] [ lib.TypeSystem.String ] (fun _ -> [])
        let il' = ctor.Body.GetILProcessor()
        let last = ctor.Body.Instructions |> Seq.last
        for op in [ il'.Create OpCodes.Ldarg_0; il'.Create OpCodes.Ldarg_1; il'.Create(OpCodes.Stfld, t.Fields.[0]) ] do il'.InsertBefore(last, op)
        insert [ il.Create OpCodes.Ldnull; il.Create OpCodes.Ldarg_1; il.Create(OpCodes.Call, ctor) ]
    | "Cell" ->
        insert [ il.Create(OpCodes.Ldsfld, instance); il.Create(OpCodes.Ldfld, cell); il.Create OpCodes.Ldarg_1
                 il.Create(OpCodes.Callvirt, refCall "set_contents" lib.TypeSystem.Void) ]
    | "Output" ->
        let _, ctor = keeper ()
        let write = targetType.Methods |> Seq.find (fun m -> m.Name = "Write")
        insert [ il.Create(OpCodes.Newobj, ctor); il.Create OpCodes.Ldarg_1; il.Create(OpCodes.Ldarg_S, m.Parameters.[3])
                 il.Create(OpCodes.Callvirt, write); il.Create OpCodes.Pop ]
    | _ ->
        let t, _ = keeper ()
        let call = GenericInstanceMethod m
        call.GenericArguments.Add t
        insert [ for p in m.Parameters do il.Create(OpCodes.Ldarg, p)
                 il.Create(OpCodes.Call, call); il.Create OpCodes.Pop ]
    lib.Write(Path.Combine(args.[2] + "-" + label, "FSharp.Printf.dll"))

for label in [ "Other"; "Again"; "Cell"; "Output"; "Choice" ] do earlier label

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
