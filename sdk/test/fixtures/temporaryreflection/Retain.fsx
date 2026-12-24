// Keep the public signatures while publishing an argument from a
// descriptor, or the target instance from a generated getter.
open Mono.Cecil
open Mono.Cecil.Cil
open System.IO

let args = fsi.CommandLineArgs
let change file name (select: ModuleDefinition -> MethodDefinition) load =
    use m = ModuleDefinition.ReadModule(file: string)
    let method = select m
    let field =
        FieldDefinition("saved", FieldAttributes.Static ||| FieldAttributes.Private,
                        m.TypeSystem.Object)
    method.DeclaringType.Fields.Add(field)
    let il = method.Body.GetILProcessor()
    let start = method.Body.Instructions.[0]
    il.InsertBefore(start, il.Create(load: OpCode))
    il.InsertBefore(start, il.Create(OpCodes.Stsfld, field))
    m.Write(Path.Combine(args.[3], name + ".dll"))

let memberOf (owner: string) name (m: ModuleDefinition) =
    m.GetType(owner).Methods |> Seq.find (fun f -> f.Name = name)

change args.[1] "GetValue" (memberOf "Zero.Reflection.Property" "GetValue") OpCodes.Ldarg_1
change args.[1] "Call" (memberOf "Zero.Reflection.Callable" "Call") OpCodes.Ldarg_2
change args.[2] "Getter" (fun m ->
    let owner =
        m.Types |> Seq.find (fun t ->
            t.Name.StartsWith("<ZeroProperties") && not (t.Name.EndsWith("Dispatch>")))
    owner.Methods |> Seq.find (fun f -> f.Name = "Invoke0")) OpCodes.Ldarg_0
