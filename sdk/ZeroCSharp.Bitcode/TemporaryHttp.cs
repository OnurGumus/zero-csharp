using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    // Only the SDK's sealed client, with its fully buffered overloads.
    // HttpConnection owns the socket, TLS and pipe storage. CookieContainer
    // copies retained bytes into its own slots. A response or body, however,
    // belongs to the current request. Never treat a stream lease this way.
    const string HttpAssembly = "ZeroCSharp.Http";
    const string Client = "System.Net.Http.HttpClient";
    const string Response = "System.Net.Http.HttpResponseMessage";

    static bool HttpStatus(MethodReference call) =>
        call is { HasThis: true, HasParameters: false, DeclaringType.Scope.Name: HttpAssembly,
            DeclaringType.FullName: Response } &&
        (call.Name == "get_StatusCode" && call.ReturnType is
            { Scope.Name: HttpAssembly, FullName: "System.Net.HttpStatusCode" } ||
         call.Name == "get_IsSuccessStatusCode" && call.ReturnType.MetadataType == MetadataType.Boolean);

    static bool BufferedGet(MethodReference call, bool asynchronous)
    {
        if (!call.HasThis || call.DeclaringType.Scope.Name != HttpAssembly ||
            call.DeclaringType.FullName != Client || call.Parameters.Count != (asynchronous ? 2 : 1) ||
            call.Parameters[0].ParameterType.MetadataType != MetadataType.String) return false;
        var result = call.ReturnType;
        if (asynchronous)
        {
            if (call.Parameters[1].ParameterType is not
                    { FullName: "System.Threading.CancellationToken", Scope.Name: "BflatLib" } ||
                result is not GenericInstanceType { Scope.Name: "BflatLib",
                    ElementType.FullName: "System.Threading.Tasks.Task`1" } task) return false;
            result = task.GenericArguments[0];
        }
        return (call.Name, asynchronous) switch
        {
            ("Get", false) or ("GetAsync", true) =>
                result is { Scope.Name: HttpAssembly, FullName: Response },
            ("GetString", false) or ("GetStringAsync", true) =>
                result.MetadataType == MetadataType.String,
            ("GetByteArray", false) or ("GetByteArrayAsync", true) =>
                result.FullName == "System.Byte[]",
            _ => false
        };
    }

    static bool HttpInput(Op load) => load.OpCode.Code == Code.Ldsfld &&
        load.Operand is FieldDefinition { IsStatic: true, IsInitOnly: true } field &&
        (field.FieldType is { Scope.Name: HttpAssembly, FullName: Client } ||
            field.FieldType.MetadataType == MetadataType.String);
}
