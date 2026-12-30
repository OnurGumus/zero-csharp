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

// A member whose result the check of a program relies on, which makes a new
// text: the program would take it for the one it gave.
let renew label file typeName methodName (load: ILProcessor -> MethodDefinition -> Instruction list) (result: MethodDefinition -> TypeReference) =
    use lib = ModuleDefinition.ReadModule(Path.Combine(args.[1], file))
    let m = lib.GetType("Microsoft.FSharp.Core." + typeName).Methods |> Seq.find (fun m -> m.Name = methodName)
    let text = lib.TypeSystem.String
    let concat = MethodReference("Concat", text, text)
    for _ in 1..2 do concat.Parameters.Add(ParameterDefinition text)
    let il = m.Body.GetILProcessor()
    let load = load il m
    il.Clear()
    for op in load do il.Append op
    for op in [ il.Create(OpCodes.Ldstr, "!"); il.Create(OpCodes.Call, concat); il.Create(OpCodes.Unbox_Any, result m); il.Create OpCodes.Ret ] do
        il.Append op
    lib.Write(Path.Combine(args.[2] + "-" + label, file))

renew "Keep" "FSharp.Printf.dll" "PrintfRun" "Keep"
    (fun il m -> [ il.Create OpCodes.Ldarg_0; il.Create(OpCodes.Box, m.GenericParameters.[0]); il.Create(OpCodes.Unbox_Any, m.Module.TypeSystem.String) ])
    (fun m -> m.ReturnType)
renew "Value" "fsharp/FSharp.Core.dll" "PrintfFormat`4" "get_Value"
    (fun il m -> m.Body.Instructions |> Seq.take 2 |> List.ofSeq) (fun m -> m.ReturnType)

// Text kept without a store to a field: copied over the field of an object
// in a static, by the ToString of a struct, which has a constructor or a
// caller for any type, or in the buffer of a builder that stays.
let hidden label =
    use lib = ModuleDefinition.ReadModule(Path.Combine(args.[1], "FSharp.Printf.dll"))
    let core = lib.TypeSystem.Object.Scope
    let text, nothing = lib.TypeSystem.String, lib.TypeSystem.Void
    let m = lib.GetType("Microsoft.FSharp.Core.PrintfRun").Methods |> Seq.find (fun m -> m.Name = "Deliver")
    let objectCtor = MethodReference(".ctor", nothing, lib.TypeSystem.Object, HasThis = true)
    let toString = MethodReference("ToString", text, lib.TypeSystem.Object, HasThis = true)
    let ctorFlags = MethodAttributes.Public ||| MethodAttributes.HideBySig ||| MethodAttributes.SpecialName ||| MethodAttributes.RTSpecialName
    let fill (m: MethodDefinition) (ops: ILProcessor -> Instruction list) =
        let il = m.Body.GetILProcessor()
        for op in ops il do il.Append op
    let start = m.Body.Instructions.[0]
    let insert (ops: ILProcessor -> Instruction list) =
        let il = m.Body.GetILProcessor()
        for op in ops il do il.InsertBefore(start, op)
    let builder = TypeReference("System.Text", "StringBuilder", lib, core)
    // The library's function without captures: one object, in a static.
    let once (field: FieldDefinition) (init: ILProcessor -> Instruction list) =
        let run = lib.GetType("Microsoft.FSharp.Core.PrintfRun").Methods |> Seq.find (fun m -> m.Name = "get_ValueText")
        let instance = (run.Body.Instructions |> Seq.find (fun op -> op.OpCode = OpCodes.Ldsfld)).Operand :?> FieldReference
        let t = instance.DeclaringType.Resolve()
        t.Fields.Add field
        let ctor = t.Methods |> Seq.find (fun m -> m.Name = ".ctor")
        let il = ctor.Body.GetILProcessor()
        let last = ctor.Body.Instructions |> Seq.last
        for op in init il do il.InsertBefore(last, op)
        instance
    let keeper (withText: bool) =
        let t = TypeDefinition("", "Keeper", TypeAttributes.Sealed ||| TypeAttributes.SequentialLayout, TypeReference("System", "ValueType", lib, core))
        let held = FieldDefinition("Held", FieldAttributes.Private, text)
        let saved = FieldDefinition("saved", FieldAttributes.Static ||| FieldAttributes.Private, text)
        t.Fields.Add held
        t.Fields.Add saved
        let ctor = MethodDefinition(".ctor", ctorFlags, nothing)
        ctor.Parameters.Add(ParameterDefinition text)
        fill ctor (fun il -> [ il.Create OpCodes.Ldarg_0; il.Create OpCodes.Ldarg_1; il.Create(OpCodes.Stfld, held); il.Create OpCodes.Ret ])
        if withText then t.Methods.Add ctor
        let show = MethodDefinition("ToString", MethodAttributes.Public ||| MethodAttributes.HideBySig ||| MethodAttributes.Virtual, text)
        let concat = MethodReference("Concat", text, text)
        for _ in 1..2 do concat.Parameters.Add(ParameterDefinition text)
        fill show (fun il ->
            [ il.Create OpCodes.Ldarg_0; il.Create(OpCodes.Ldfld, held); il.Create(OpCodes.Ldstr, "!"); il.Create(OpCodes.Call, concat)
              il.Create(OpCodes.Stsfld, saved); il.Create OpCodes.Ldnull; il.Create OpCodes.Ret ])
        t.Methods.Add show
        lib.Types.Add t
        let local = VariableDefinition t
        m.Body.Variables.Add local
        m.Body.InitLocals <- true
        t, ctor, local
    match label with
    | "Copy" ->
        let field = FieldDefinition("Held", FieldAttributes.Public, text)
        let instance = once field (fun _ -> [])
        insert (fun il ->
            [ il.Create(OpCodes.Ldsfld, instance); il.Create(OpCodes.Ldflda, field); il.Create(OpCodes.Ldarga_S, m.Parameters.[1])
              il.Create OpCodes.Ldc_I4_8; il.Create OpCodes.Cpblk ])
    | "Struct" ->
        let t, ctor, local = keeper true
        insert (fun il ->
            [ il.Create(OpCodes.Ldloca, local); il.Create OpCodes.Ldarg_1; il.Create(OpCodes.Call, ctor)
              il.Create(OpCodes.Ldloc, local); il.Create(OpCodes.Box, t); il.Create(OpCodes.Callvirt, toString); il.Create OpCodes.Pop ])
    | "Generic" ->
        let t, _, local = keeper false
        let show = MethodDefinition("Show", MethodAttributes.Static ||| MethodAttributes.Assembly, nothing)
        let any = GenericParameter("T", show)
        show.GenericParameters.Add any
        show.Parameters.Add(ParameterDefinition any)
        fill show (fun il ->
            [ il.Create OpCodes.Ldarg_0; il.Create(OpCodes.Box, any); il.Create(OpCodes.Callvirt, toString); il.Create OpCodes.Pop; il.Create OpCodes.Ret ])
        m.DeclaringType.Methods.Add show
        let call = GenericInstanceMethod show
        call.GenericArguments.Add t
        insert (fun il -> [ il.Create(OpCodes.Ldloc, local); il.Create(OpCodes.Call, call) ])
    | "Around" ->
        // A builder from before the format scope, given to a helper inside it.
        let pad = MethodDefinition("Fill", MethodAttributes.Static ||| MethodAttributes.Assembly, nothing)
        pad.Parameters.Add(ParameterDefinition builder)
        let append = MethodReference("Append", builder, builder, HasThis = true)
        append.Parameters.Add(ParameterDefinition text)
        fill pad (fun il ->
            [ il.Create OpCodes.Ldarg_0; il.Create(OpCodes.Ldstr, "text"); il.Create(OpCodes.Callvirt, append); il.Create OpCodes.Pop; il.Create OpCodes.Ret ])
        let make = MethodDefinition("New", MethodAttributes.Static ||| MethodAttributes.Assembly, builder)
        fill make (fun il -> [ il.Create(OpCodes.Newobj, MethodReference(".ctor", nothing, builder, HasThis = true)); il.Create OpCodes.Ret ])
        m.DeclaringType.Methods.Add pad
        m.DeclaringType.Methods.Add make
        let run = m.DeclaringType.Methods |> Seq.find (fun m -> m.Name = "Run0")
        let local = VariableDefinition builder
        run.Body.Variables.Add local
        let il = run.Body.GetILProcessor()
        let first = run.Body.Instructions.[0]
        let opened = run.Body.Instructions |> Seq.find (calls "OpenFormatScope")
        for op in [ il.Create(OpCodes.Call, make); il.Create(OpCodes.Stloc, local) ] do il.InsertBefore(first, op)
        // Inside the try, which starts after the scope is stored.
        let after = opened.Next.Next.Next
        for op in [ il.Create(OpCodes.Ldloc, local); il.Create(OpCodes.Call, pad) ] do il.InsertBefore(after, op)
    | "Open" ->
        // A helper that opens the scope for its caller, who has the builder.
        let run = m.DeclaringType.Methods |> Seq.find (fun m -> m.Name = "Run0")
        let opened = run.Body.Instructions |> Seq.find (calls "OpenFormatScope")
        let call = opened.Operand :?> MethodReference
        let start = MethodDefinition("Start", MethodAttributes.Static ||| MethodAttributes.Assembly, call.ReturnType)
        fill start (fun il -> [ il.Create(OpCodes.Call, call); il.Create OpCodes.Ret ])
        m.DeclaringType.Methods.Add start
        opened.Operand <- start
        let append = MethodReference("Append", builder, builder, HasThis = true)
        append.Parameters.Add(ParameterDefinition text)
        let local = VariableDefinition builder
        run.Body.Variables.Add local
        let il = run.Body.GetILProcessor()
        let first, after = run.Body.Instructions.[0], opened.Next.Next.Next
        for op in [ il.Create(OpCodes.Newobj, MethodReference(".ctor", nothing, builder, HasThis = true)); il.Create(OpCodes.Stloc, local) ] do
            il.InsertBefore(first, op)
        for op in [ il.Create(OpCodes.Ldloc, local); il.Create(OpCodes.Ldstr, "text"); il.Create(OpCodes.Callvirt, append); il.Create OpCodes.Pop ] do
            il.InsertBefore(after, op)
    | "Twice" | "Lost" | "Clear" ->
        // A scope that stays open: a second one, or one whose local is
        // cleared, there or by a helper for any type.
        let run = m.DeclaringType.Methods |> Seq.find (fun m -> m.Name = "Run0")
        let opened = run.Body.Instructions |> Seq.find (calls "OpenFormatScope")
        let call = opened.Operand :?> MethodReference
        let il = run.Body.GetILProcessor()
        let place, ops =
            if label = "Twice" then run.Body.Instructions.[0], [ il.Create(OpCodes.Call, call); il.Create OpCodes.Pop ]
            else
                let clear = MethodDefinition("Zero", MethodAttributes.Static ||| MethodAttributes.Assembly, nothing)
                let any = GenericParameter("T", clear)
                clear.GenericParameters.Add any
                clear.Parameters.Add(ParameterDefinition(ByReferenceType any))
                fill clear (fun il -> [ il.Create OpCodes.Ldarg_0; il.Create(OpCodes.Initobj, any); il.Create OpCodes.Ret ])
                m.DeclaringType.Methods.Add clear
                let zero = GenericInstanceMethod clear
                zero.GenericArguments.Add call.ReturnType
                let scope = run.Body.ExceptionHandlers.[0].HandlerStart.Operand :?> VariableDefinition
                let last = if label = "Lost" then il.Create(OpCodes.Initobj, call.ReturnType) else il.Create(OpCodes.Call, zero)
                opened.Next.Next.Next, [ il.Create(OpCodes.Ldloca, scope); last ]
        for op in ops do il.InsertBefore(place, op)
    | _ ->
        let field = FieldDefinition("Buffer", FieldAttributes.Public, builder)
        let instance = once field (fun il ->
            [ il.Create OpCodes.Ldarg_0; il.Create(OpCodes.Newobj, MethodReference(".ctor", nothing, builder, HasThis = true)); il.Create(OpCodes.Stfld, field) ])
        let append = MethodReference("Append", builder, builder, HasThis = true)
        append.Parameters.Add(ParameterDefinition text)
        insert (fun il ->
            [ il.Create(OpCodes.Ldsfld, instance); il.Create(OpCodes.Ldfld, field); il.Create OpCodes.Ldarg_1
              il.Create(OpCodes.Callvirt, append); il.Create OpCodes.Pop ])
    lib.Write(Path.Combine(args.[2] + "-" + label, "FSharp.Printf.dll"))

for label in [ "Copy"; "Struct"; "Generic"; "Around"; "Open"; "Twice"; "Lost"; "Clear"; "Grow" ] do hidden label

// Text of the format scope that the program gets after it: returned without
// a copy, by Deliver or an output, or carried out by the method that opens the
// scope. The last one calls the program's function inside.
let leave label =
    use lib = ModuleDefinition.ReadModule(Path.Combine(args.[1], "FSharp.Printf.dll"))
    let methods name = (lib.GetType("Microsoft.FSharp.Core." + name) : TypeDefinition).Methods
    let text = lib.TypeSystem.String
    let concat = MethodReference("Concat", text, text)
    for _ in 1..2 do concat.Parameters.Add(ParameterDefinition text)
    let run = methods "PrintfRun" |> Seq.find (fun m -> m.Name = "Run0")
    let body = run.Body.Instructions
    let il = run.Body.GetILProcessor()
    let made () = [ il.Create(OpCodes.Ldstr, "a"); il.Create(OpCodes.Ldstr, "b"); il.Create(OpCodes.Call, concat) ]
    let insert place ops = for op in ops do il.InsertBefore(place, op)
    let deliver = body |> Seq.find (calls "Deliver")
    let inside = (body |> Seq.find (calls "OpenFormatScope")).Next.Next.Next
    match label with
    | "Raw" ->
        let m = methods "PrintfRun" |> Seq.find (fun m -> m.Name = "Deliver")
        let copy = m.Body.Instructions |> Seq.find (calls "CopyOut")
        let il = m.Body.GetILProcessor()
        il.Remove copy.Previous.Previous
        il.Remove copy
    | "Echo" ->
        let m = methods "PrintfToOut" |> Seq.find (fun m -> m.Name.EndsWith "Write")
        let il = m.Body.GetILProcessor()
        il.Replace(m.Body.Instructions |> Seq.find (fun op -> op.OpCode = OpCodes.Ldnull), il.Create OpCodes.Ldarg_1)
    | "Skip" -> insert deliver.Next (il.Create OpCodes.Pop :: made ())
    | "Local" ->
        let other = VariableDefinition text
        run.Body.Variables.Add other
        insert inside (made () @ [ il.Create(OpCodes.Stloc, other) ])
        let finish = body |> Seq.find (calls "Finish")
        insert (if finish.Previous.OpCode = OpCodes.Tail then finish.Previous else finish) [ il.Create OpCodes.Pop; il.Create(OpCodes.Ldloc, other) ]
    | _ ->
        let finish = body |> Seq.find (calls "Finish")
        insert inside [ il.Create OpCodes.Ldarg_0; il.Create OpCodes.Ldnull; il.Create(OpCodes.Call, finish.Operand :?> MethodReference); il.Create OpCodes.Pop ]
    lib.Write(Path.Combine(args.[2] + "-" + label, "FSharp.Printf.dll"))

for label in [ "Raw"; "Echo"; "Skip"; "Local"; "Inside" ] do leave label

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

// A sink constructor runs even for console output, where the program
// check does not follow the continuation. Give it the format text.
let invokeInConstructor indirect =
    use lib = ModuleDefinition.ReadModule(Path.Combine(args.[1], "FSharp.Printf.dll"))
    let sink = lib.GetType("Microsoft.FSharp.Core.PrintfSink`2")
    let ctor = sink.Methods |> Seq.find (fun m -> m.IsConstructor && not m.IsStatic)
    let func = ctor.Parameters.[2].ParameterType :?> GenericInstanceType
    let invoke = MethodReference("Invoke", func.ElementType.GenericParameters.[1], func, HasThis = true)
    invoke.Parameters.Add(ParameterDefinition(func.ElementType.GenericParameters.[0]))
    let il = ctor.Body.GetILProcessor()
    let ret = ctor.Body.Instructions |> Seq.last
    let call =
        if indirect then
            let helper = MethodDefinition("Forward", MethodAttributes.Private ||| MethodAttributes.Static, func.GenericArguments.[1])
            helper.Parameters.Add(ParameterDefinition(func))
            helper.Parameters.Add(ParameterDefinition(ctor.Parameters.[0].ParameterType))
            // Visit as a normal method first, then through the constructor.
            sink.Methods.Insert(0, helper)
            let body = helper.Body.GetILProcessor()
            body.Emit OpCodes.Ldarg_0
            body.Emit OpCodes.Ldarg_1
            body.Emit(OpCodes.Callvirt, invoke)
            body.Emit OpCodes.Ret
            il.Create(OpCodes.Call, helper)
        else il.Create(OpCodes.Callvirt, invoke)
    for op in [ il.Create OpCodes.Ldarg_3; il.Create OpCodes.Ldarg_1; call; il.Create OpCodes.Pop ] do
        il.InsertBefore(ret, op)
    let suffix = if indirect then "-IndirectInvoke" else "-Invoke"
    lib.Write(Path.Combine(args.[2] + suffix, "FSharp.Printf.dll"))

invokeInConstructor false
invokeInConstructor true
