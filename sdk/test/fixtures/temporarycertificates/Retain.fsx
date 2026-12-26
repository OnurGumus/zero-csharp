open Mono.Cecil
open Mono.Cecil.Cil

let args = fsi.CommandLineArgs
for owner, name, count, label in
    [ "System.Security.Cryptography.X509Certificates.X509Certificate2", "CreateFromPem", 1, "Read"
      "System.Security.Cryptography.X509Certificates.X509Certificate2", ".ctor", 1, "Der"
      "System.Security.Cryptography.X509Certificates.X509Certificate2", "MatchesHostname", 3, "Host"
      "System.Security.Cryptography.X509Certificates.X509Certificate2", "Dispose", 0, "CertificateDispose"
      "System.Security.Cryptography.X509Certificates.X509Chain", "Build", 1, "Build"
      "System.Security.Cryptography.X509Certificates.X509Chain", "Dispose", 0, "ChainDispose"
      "System.Security.Cryptography.X509Certificates.X509Certificate2Collection", "Add", 1, "Issuer"
      "System.Security.Cryptography.OidCollection", "Add", 1, "Purpose" ] do
    use lib = ModuleDefinition.ReadModule(args.[1])
    let t = lib.GetType(owner)
    let m = t.Methods |> Seq.find (fun m -> m.Name = name && m.Parameters.Count = count)
    let saved = FieldDefinition("saved", FieldAttributes.Static ||| FieldAttributes.Private, t)
    t.Fields.Add(saved)
    let il = m.Body.GetILProcessor()
    let at =
        if m.IsStatic then m.Body.Instructions |> Seq.find (fun i -> i.OpCode = OpCodes.Ret)
        else m.Body.Instructions.[0]
    il.InsertBefore(at, il.Create(if m.IsStatic then OpCodes.Dup else OpCodes.Ldarg_0))
    il.InsertBefore(at, il.Create(OpCodes.Stsfld, saved))
    lib.Write(System.IO.Path.Combine(args.[2], label + ".dll"))

// A store that predates the scope must never receive the leaf.
let retainInRoots () =
    use lib = ModuleDefinition.ReadModule(args.[1])
    let methodOf owner name =
        let t = lib.GetType("System.Security.Cryptography.X509Certificates." + owner)
        t.Methods |> Seq.find (fun m -> m.Name = name)
    let build = methodOf "X509Chain" "Build"
    let il = build.Body.GetILProcessor()
    let start = build.Body.Instructions.[0]
    il.InsertBefore(start, il.Create(OpCodes.Call, methodOf "SystemRoots" "Get"))
    il.InsertBefore(start, il.Create(OpCodes.Ldarg_1))
    il.InsertBefore(start, il.Create(OpCodes.Callvirt, methodOf "X509Certificate2Collection" "Add"))
    il.InsertBefore(start, il.Create(OpCodes.Pop))
    lib.Write(System.IO.Path.Combine(args.[2], "Roots.dll"))

retainInRoots ()
