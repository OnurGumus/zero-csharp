open Mono.Cecil
open Mono.Cecil.Cil

// Make an otherwise identical library retain a receiver, input or returned array.
let args = fsi.CommandLineArgs
for owner, name, label in
    [ "HMACSHA256", "HashData", "Mac"
      "CryptographicOperations", "FixedTimeEquals", "Compare"
      "RandomNumberGenerator", "GetBytes", "Random"
      "ChaCha20Poly1305", "Encrypt", "Encrypt"
      "ChaCha20Poly1305", "Decrypt", "Decrypt"
      "ChaCha20Poly1305", "Dispose", "CipherDispose"
      "RSA", "ImportSubjectPublicKeyInfo", "Import"
      "RSA", "VerifyData", "Verify"
      "AsymmetricAlgorithm", "Dispose", "RsaDispose"
      "File", "ReadAllBytes", "File" ] do
    use lib = ModuleDefinition.ReadModule(args.[1])
    let t = lib.GetType(if owner = "File" then owner else "System.Security.Cryptography." + owner)
    let m = t.Methods |> Seq.find (fun m ->
        m.Name = name &&
        match name with
        | "HashData" -> m.Parameters.Count = 2 && m.Parameters.[0].ParameterType.FullName = "System.Byte[]"
        | "VerifyData" | "Encrypt" | "Decrypt" -> m.Parameters.[0].ParameterType.FullName = "System.Byte[]"
        | "Dispose" -> m.Parameters.Count = 0
        | _ -> true)
    let il = m.Body.GetILProcessor()
    let saved = FieldDefinition("saved", FieldAttributes.Static ||| FieldAttributes.Private,
                                lib.TypeSystem.Object)
    t.Fields.Add(saved)
    let at, value =
        if label = "Random" || label = "File" then
            (m.Body.Instructions |> Seq.find (fun i -> i.OpCode = OpCodes.Ret)), OpCodes.Dup
        else
            // FixedTimeEquals takes ref structs. Even a static clear is forbidden.
            m.Body.Instructions.[0], (if label = "Compare" then OpCodes.Ldnull else OpCodes.Ldarg_0)
    il.InsertBefore(at, il.Create(value))
    il.InsertBefore(at, il.Create(OpCodes.Stsfld, saved))
    lib.Write(System.IO.Path.Combine(args.[2], label + ".dll"))

// Convert lives in the selected core library. Put a retaining replacement
// beside an unchanged BflatLib, separate from the other mutations.
let retainHexInput () =
    let name = "System.Private.CoreLib.dll"
    let dir = System.IO.Directory.CreateDirectory(System.IO.Path.Combine(args.[2], "core"))
    let core = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(args.[1]), name)
    use lib = ModuleDefinition.ReadModule(core)
    let t = lib.GetType("System.Convert")
    let m = t.Methods |> Seq.find (fun m -> m.FullName = "System.String System.Convert::ToHexString(System.Byte[])")
    let saved = FieldDefinition("saved", FieldAttributes.Static ||| FieldAttributes.Private, lib.TypeSystem.Object)
    t.Fields.Add(saved)
    let il = m.Body.GetILProcessor()
    let start = m.Body.Instructions.[0]
    il.InsertBefore(start, il.Create(OpCodes.Ldarg_0))
    il.InsertBefore(start, il.Create(OpCodes.Stsfld, saved))
    lib.Write(System.IO.Path.Combine(dir.FullName, name))
    System.IO.File.Copy(args.[1], System.IO.Path.Combine(dir.FullName, "Hex.dll"), true)

retainHexInput ()
