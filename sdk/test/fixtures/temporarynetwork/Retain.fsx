open Mono.Cecil
open Mono.Cecil.Cil

let args = fsi.CommandLineArgs
for owner, name, count, label in
    [ "System.Net.Dns", "GetHostAddresses", 1, "Lookup"
      "System.Net.Sockets.SocketNative", "BeginLookup", 4, "BeginLookup"
      "System.Net.IPAddress", "ToString", 0, "Address"
      "System.Net.Sockets.TcpListener", "AcceptTcpClient", 0, "AcceptClient"
      "System.Net.Sockets.Socket", "TryAccept", 2, "TryAccept"
      "System.Net.Sockets.NetworkStream", "Read", 3, "ReadArray"
      "System.Net.Sockets.NetworkStream", "Write", 3, "WriteArray"
      "System.Net.Sockets.Socket", "TryConnect", 2, "Connect"
      "System.Net.Sockets.Socket", "TryConnect", 3, "TimedConnect"
      "System.Net.Sockets.Socket", "Dispose", 0, "Dispose"
      "System.Net.Sockets.TcpClient", "GetStream", 0, "Stream"
      "System.Net.Sockets.NetworkStream", "Write", 1, "Write"
      "System.IO.Stream", "Dispose", 0, "StreamDispose"
      "System.IO.Stream", "Close", 0, "StreamClose"
      "System.Net.Security.SslStream", ".ctor", 1, "TlsCtor"
      "System.Net.Security.SslStream", "TryAuthenticateAsClient", 2, "Handshake"
      "System.Net.Security.SslStream", "Dispose", 1, "TlsDispose"
      "System.Net.Security.SslStream", "Read", 3, "TlsRead"
      "System.Net.Security.SslStream", "Write", 3, "TlsWrite"
      "System.Net.Security.SslClientAuthenticationOptions", "set_TargetHost", 1, "Host"
      "System.Net.Security.TlsClientHandshake", "Run", 0, "Run"
      "System.Net.Sockets.NetworkStream", "Read", 1, "Read" ] do
    use lib = ModuleDefinition.ReadModule(args.[1])
    let t = lib.GetType(owner)
    let m = t.Methods |> Seq.find (fun m -> m.Name = name && m.Parameters.Count = count)
    let fieldType = if m.IsStatic then lib.TypeSystem.String else t :> TypeReference
    let saved = FieldDefinition("saved", FieldAttributes.Static ||| FieldAttributes.Private, fieldType)
    t.Fields.Add(saved)
    let il = m.Body.GetILProcessor()
    let start = m.Body.Instructions.[0]
    il.InsertBefore(start, il.Create(OpCodes.Ldarg_0))
    il.InsertBefore(start, il.Create(OpCodes.Stsfld, saved))
    lib.Write(System.IO.Path.Combine(args.[2], label + ".dll"))

// The caller can reuse an address. Even a private cache on it would
// retain the array allocated by this lookup after the scope closed.
let cacheFamily () =
    use lib = ModuleDefinition.ReadModule(args.[1])
    let t = lib.GetType("System.Net.IPAddress")
    let getter = t.Methods |> Seq.find (fun m -> m.Name = "get_AddressFamily")
    let field = FieldDefinition("saved", FieldAttributes.Private, ArrayType(lib.TypeSystem.Byte))
    t.Fields.Add(field)
    let il = getter.Body.GetILProcessor()
    let start = getter.Body.Instructions.[0]
    il.InsertBefore(start, il.Create(OpCodes.Ldarg_0))
    il.InsertBefore(start, il.Create(OpCodes.Ldc_I4_1))
    il.InsertBefore(start, il.Create(OpCodes.Newarr, lib.TypeSystem.Byte))
    il.InsertBefore(start, il.Create(OpCodes.Stfld, field))
    lib.Write(System.IO.Path.Combine(args.[2], "Family.dll"))

cacheFamily ()
