using Mono.Cecil;
using Mono.Cecil.Cil;
using R = ZeroBitcode.TemporaryReceiver;
using Op = Mono.Cecil.Cil.Instruction;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    // Only the SDK's sealed client, with its fully buffered overloads.
    // HttpConnection owns the socket, TLS and pipe storage. CookieContainer
    // copies retained bytes into its own slots. A response or body, however,
    // belongs to the current request. Never treat a stream lease this way.
    const string HttpAssembly = "ZeroCSharp.Http";
    const string SocketClient = "System.Net.WebSockets.ClientWebSocket";
    const string ExchangeText = $"System.String {SocketClient}::ExchangeText(System.String,System.String,System.Int32,System.Int32)";
    const string Client = "System.Net.Http.HttpClient";
    const string Response = "System.Net.Http.HttpResponseMessage";

    static bool HttpStatus(MethodReference call) =>
        call is { HasThis: true, HasParameters: false, DeclaringType.Scope.Name: HttpAssembly,
            DeclaringType.FullName: Response } &&
        (call.Name == "get_StatusCode" && call.ReturnType is
            { Scope.Name: HttpAssembly, FullName: "System.Net.HttpStatusCode" } ||
         call.Name == "get_IsSuccessStatusCode" && call.ReturnType.MetadataType == MetadataType.Boolean);

    static bool HttpAddress(TypeReference type) => type.MetadataType == MetadataType.String ||
        type.FullName == "System.Uri" && FromCore(type);

    static bool BufferedGet(MethodReference call, bool asynchronous)
    {
        if (!call.HasThis || call.DeclaringType.Scope.Name != HttpAssembly ||
            call.DeclaringType.FullName != Client || call.Parameters.Count != (asynchronous ? 2 : 1) ||
            !HttpAddress(call.Parameters[0].ParameterType)) return false;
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

    const string EventReader = "System.Net.ServerSentEvents.SseReader";
    const string EventItem = "System.Net.ServerSentEvents.SseItem`1<System.String>";
    const string NewEvents = $"System.Void {EventReader}::.ctor({Response})";
    const string ReadEvent = $"{EventItem} {EventReader}::Read()";

    // Both compilers take the address of this readonly struct. Consume
    // only the immediate getter, never let the address reach user code.
    static Op? EventProperty(Op op, HashSet<Op> region, HashSet<Op> targets, Lazy<HashSet<string>>? contracts) =>
        op.Operand is VariableDefinition { VariableType: { FullName: EventItem, Scope.Name: HttpAssembly } } &&
        op.Next is { OpCode.Code: Code.Call, Operand: MethodReference { HasThis: true,
            DeclaringType.Scope: AssemblyNameReference { Name: HttpAssembly } } getter } next &&
        getter.FullName is $"!0 {EventItem}::get_Data()" or $"System.String {EventItem}::get_EventType()" or
            $"System.String {EventItem}::get_EventId()" &&
        region.Contains(op) && region.Contains(next) && !targets.Contains(next) &&
        contracts != null && contracts.Value.Contains(HttpAssembly) ? next : null;

    const string GetStream = $"{StreamType} {Client}::GetStream(System.String)";
    const string GetHeaders = $"{Response} {Client}::Get(System.String,System.Net.Http.HttpCompletionOption)";
    const string OpenContent = $"{StreamType} {Content}::ReadAsStream()";
    const string ReadOne = $"System.Int32 {StreamType}::ReadByte()";

    // A lease has to be disposed even on a normal early return. Match the
    // compiler's using/use finally inside this scope, including its null
    // test. Reassigning the owner could dispose a different object.
    static bool HttpUsing(Op store, List<ExceptionHandler>? nested)
    {
        int owner = Local(store);
        if (owner < 0 || !store.OpCode.Name.StartsWith("stloc") || nested == null) return false;
        static bool Load(Op op, int slot) => Local(op) == slot && op.OpCode.Name.StartsWith("ldloc") &&
            op.OpCode.Code is not (Code.Ldloca or Code.Ldloca_S);
        foreach (var h in nested)
        {
            if (h.TryStart != store.Next || h.HandlerStart != h.TryEnd ||
                Range(h.TryStart, h.TryEnd).Any(i => Local(i) == owner && !Load(i, owner))) continue;
            var code = Range(h.HandlerStart, h.HandlerEnd).Where(i => i.OpCode.Code != Code.Nop).ToArray();
            // F# tests the result of isinst IDisposable in another local.
            int slot = owner;
            if (code.Length == 9 && Load(code[0], owner) &&
                code[1] is { OpCode.Code: Code.Isinst, Operand: TypeReference { FullName: "System.IDisposable" } cast } &&
                FromCore(cast) && code[2].OpCode.Name.StartsWith("stloc") &&
                code[7].OpCode.Code == Code.Endfinally)
            {
                slot = Local(code[2]);
                code = [code[3], code[4], code[5], code[6], code[8]];
            }
            if (code.Length == 5 && Load(code[0], slot) && Load(code[2], slot) &&
                code[1].OpCode.Code is Code.Brfalse or Code.Brfalse_S && code[1].Operand == code[4] &&
                code[3] is { OpCode.Code: Code.Callvirt, Operand: MethodReference
                    { HasThis: true, FullName: "System.Void System.IDisposable::Dispose()" } dispose } &&
                FromCore(dispose.DeclaringType) && code[4].OpCode.Code == Code.Endfinally) return true;
        }
        return false;
    }

    static Value? StreamingCall(MethodDefinition method, Op op, MethodReference call, Value[] inputs,
        List<ExceptionHandler>? nested, Lazy<HashSet<string>> contracts, Value fresh)
    {
        var type = call.DeclaringType;
        if (!call.HasThis && op.OpCode.Code == Code.Call && call.FullName == ExchangeText &&
            type.Scope is AssemblyNameReference { Name: HttpAssembly } && contracts.Value.Contains(HttpAssembly))
            return fresh;
        if (!call.HasThis || op.OpCode.Code != Code.Callvirt) return null;
        var receiver = inputs[0].Receiver;
        if (receiver is R.StreamingReply or R.ResponseStream && FromCore(type) &&
            call.FullName == "System.Void System.IDisposable::Dispose()") return default(Value);
        if (receiver == R.ResponseStream && type.Scope is AssemblyNameReference { Name: "BflatLib" } &&
            call.FullName is StreamReadArray or ReadOne) return default(Value);
        if (type.Scope is not AssemblyNameReference { Name: HttpAssembly }) return null;
        switch (call.FullName)
        {
            case ReadEvent when contracts.Value.Contains(HttpAssembly):
                return fresh;
            case GetStream:
            case GetHeaders when op.Previous.OpCode.Code == Code.Ldc_I4_1 && !IsTarget(method, op):
                if (!contracts.Value.Contains(HttpAssembly))
                    throw Unknown(method, op, "unverified HTTP streaming implementation");
                if (!HttpUsing(op.Next, nested))
                    throw Unknown(method, op, $"HttpClient.{call.Name} without using or use");
                return fresh with { Receiver = call.FullName == GetStream ? R.ResponseStream : R.StreamingReply };
            case $"{Content} {Response}::get_Content()" when receiver == R.StreamingReply:
                return fresh with { Receiver = R.StreamingContent };
            case $"{Headers} {Response}::get_Headers()" when receiver == R.StreamingReply:
                return fresh with { Receiver = R.Http };
            case OpenContent when receiver == R.StreamingContent:
                // The reply also closes its stream, including on early exit.
                return fresh with { Receiver = R.ResponseStream };
            default: return null;
        }
    }

    const string Request = "System.Net.Http.HttpRequestMessage";
    const string Content = "System.Net.Http.HttpContent";
    const string Headers = "System.Net.Http.Headers.HttpHeaders";

    const string HeaderValues = "System.Collections.Generic.IEnumerable`1<System.String>";
    const string HeaderIterator = "System.Collections.Generic.IEnumerator`1<System.String>";

    const string HeaderLookup = $"System.Boolean {Headers}::TryGetValues(System.String,{HeaderValues}&)";

    static bool IsHeaderLookup(MethodReference call) =>
        call is { HasThis: true, DeclaringType.Scope: AssemblyNameReference { Name: HttpAssembly } } &&
        call.FullName == HeaderLookup;

    // The snapshot is safe to enumerate only while this implementation
    // returns List<string>.ToArray() on success and null on failure.
    static void HttpContracts(ModuleDefinition library, string file, List<string> signatures)
    {
        using var module = ModuleDefinition.ReadModule(file);
        var type = module.GetType(Headers);
        var lookup = type?.Methods.SingleOrDefault(m => m.HasThis && m.FullName == HeaderLookup);
        const string list = "System.Collections.Generic.List`1<System.String>";
        const string fields = $"System.Collections.Generic.Dictionary`2<System.String,{list}>";
        if (module.Assembly.Name.Name != HttpAssembly || type?.IsSealed != true ||
            lookup is not { HasBody: true } || lookup.Body.HasExceptionHandlers ||
            lookup.Body.Instructions is not [
                { OpCode.Code: Code.Ldarg_0 },
                { OpCode.Code: Code.Ldfld, Operand: FieldDefinition { FieldType.FullName: fields } },
                { OpCode.Code: Code.Ldarg_1 }, { OpCode.Code: Code.Ldloca_S } slot,
                { OpCode.Code: Code.Callvirt, Operand: MethodReference
                    { FullName: $"System.Boolean {fields}::TryGetValue(!0,!1&)" } find },
                { OpCode.Code: Code.Stloc_0 }, { OpCode.Code: Code.Ldarg_2 }, { OpCode.Code: Code.Ldloc_0 },
                { OpCode.Code: Code.Brtrue_S } found, { OpCode.Code: Code.Ldnull }, { OpCode.Code: Code.Br_S } missing,
                { OpCode.Code: Code.Ldloc_1 } load,
                { OpCode.Code: Code.Callvirt, Operand: MethodReference
                    { FullName: $"!0[] {list}::ToArray()" } copy },
                { OpCode.Code: Code.Stind_Ref } store, { OpCode.Code: Code.Ldloc_0 }, { OpCode.Code: Code.Ret }] ||
            Local(slot) != 1 || found.Operand != load || missing.Operand != store ||
            !FromCore(find.DeclaringType) || !FromCore(copy.DeclaringType))
            throw new ToolFailure("temporary-contracts", $"Cannot verify HttpHeaders.TryGetValues in '{file}'.");
        VerifyHttpStreams(library, module);
        VerifyWebSocket(module);
        signatures.Add(HttpAssembly + " " + Fingerprint(file));
    }

    static bool Takes(MethodReference call, params string[] types) =>
        call.Parameters.Select(p => p.ParameterType.FullName).SequenceEqual(types);

    static bool IsTrySend(MethodReference call) =>
        call is { HasThis: true, Name: "TrySend", DeclaringType.Scope.Name: HttpAssembly,
            DeclaringType.FullName: Client } && Takes(call, Request, Response + "&", "System.String&");

    // TrySend writes both locals before it returns and keeps no address.
    // Require the compilers' exact shape, so an address of anything else,
    // or one chosen by a branch, isn't taken for one of these locals.
    static bool IsTrySendOut(Op op)
    {
        static bool Address(Op? load) => load?.OpCode.Code is Code.Ldloca or Code.Ldloca_S;
        return Address(op) && (op.Next?.Operand is MethodReference second && IsTrySend(second) && Address(op.Previous) ||
            Address(op.Next) && op.Next?.Next?.Operand is MethodReference first && IsTrySend(first));
    }

    // Unoptimized F# collects the results of TryGetValues and TrySend in tuples.
    static bool IsHeaderTuple(TypeReference type) =>
        type.FullName == $"System.Tuple`2<System.Boolean,{HeaderValues}>" && FromCore(type);

    static bool IsReplyTuple(TypeReference type) =>
        type.FullName == $"System.Tuple`3<System.Boolean,{Response},System.String>" &&
        FromCore(type);

    // Not a type of the same name in the program, which can do anything.
    static bool FromCore(TypeReference type) =>
        type.Scope.Name is "System.Private.CoreLib" or "System.Runtime" or "System.Runtime.Extensions";

    static bool IsHttpValue(MethodReference ctor) => IsReplyTuple(ctor.DeclaringType) ||
        IsHeaderTuple(ctor.DeclaringType) && Takes(ctor, "!0", "!1") ||
        ctor.DeclaringType.Scope.Name == HttpAssembly && (ctor.DeclaringType.FullName switch
        {
            Request => ctor.Parameters.Count == 2 &&
                ctor.Parameters[0].ParameterType.FullName == "System.Net.Http.HttpMethod" &&
                HttpAddress(ctor.Parameters[1].ParameterType),
            "System.Net.Http.StringContent" => Takes(ctor, "System.String", "System.Text.Encoding", "System.String"),
            "System.Net.Http.ByteArrayContent" => Takes(ctor, "System.Byte[]"),
            _ => false
        });

    // made: the constructor's arguments, after the new object itself.
    static Value NewHttpValue(MethodDefinition method, Op op, MethodReference ctor, Value[] made)
    {
        if (IsHeaderTuple(ctor.DeclaringType))
        {
            if (made[2].Receiver != TemporaryReceiver.HttpValues)
                throw Unknown(method, op, "a header tuple with unverified values");
            return made[0] with { Receiver = TemporaryReceiver.HttpLookup };
        }
        // A program can derive from Encoding, and this constructor calls it.
        if (ctor.DeclaringType.FullName == "System.Net.Http.StringContent" && made[2].Receiver != TemporaryReceiver.Constant)
            throw Unknown(method, op, "an encoding other than Encoding.UTF8");
        return !IsReplyTuple(ctor.DeclaringType) || made[2].Is(TemporaryReceiver.Http)
            ? made[0] with { Receiver = TemporaryReceiver.Http } : made[0];
    }

    // The result of a call on a request or a reply made in this scope, or
    // null for another call. An older request can keep what is stored in it,
    // and an older content object can fill its buffer on the first read.
    static Value? CheckHttp(MethodDefinition method, Op op, MethodReference call, Value[] inputs, Value fresh)
    {
        string type = call.DeclaringType.FullName;
        Value nothing = default;
        if (type == "System.Text.Encoding" && call.Name == "get_UTF8" && !call.HasThis &&
            call.Parameters.Count == 0 && FromCore(call.DeclaringType))
            return nothing with { Receiver = TemporaryReceiver.Constant };
        Value Mine(int index = 0) => inputs[index].Is(TemporaryReceiver.Http) ? inputs[index]
            : throw Unknown(method, op, $"{call.DeclaringType.Name}.{call.Name} on an object from outside the scope");
        // TryGetValues returns a string array snapshot or null. Only that
        // snapshot and its cursor can dispatch through these interfaces.
        if (call.HasThis && FromCore(call.DeclaringType))
        {
            var source = inputs[0];
            if (source.Receiver == TemporaryReceiver.HttpValues &&
                call.FullName == $"System.Collections.Generic.IEnumerator`1<!0> {HeaderValues}::GetEnumerator()")
                return source.Read() with { Receiver = TemporaryReceiver.HttpIterator };
            if (source.Receiver == TemporaryReceiver.HttpIterator)
            {
                if (call.FullName == $"!0 {HeaderIterator}::get_Current()") return source.Read();
                if (call.FullName is "System.Boolean System.Collections.IEnumerator::MoveNext()" or
                    "System.Void System.IDisposable::Dispose()") return nothing;
            }
        }
        if (call.HasThis && IsHeaderTuple(call.DeclaringType) &&
            inputs[0].Receiver == TemporaryReceiver.HttpLookup && Takes(call))
            return call.Name switch
            {
                "get_Item1" => nothing,
                "get_Item2" => inputs[0].Read() with { Receiver = TemporaryReceiver.HttpValues },
                _ => null
            };
        if (IsReplyTuple(call.DeclaringType))
            return call.Name switch
            {
                "get_Item1" => nothing,
                "get_Item2" => inputs[0].Is(TemporaryReceiver.Http) ? inputs[0] : inputs[0].Read(),
                "get_Item3" => inputs[0].Read(),
                _ => null
            };
        if (type == "System.IDisposable" && call.Name == "Dispose" && Takes(call) && FromCore(call.DeclaringType))
            return inputs[0].Is(TemporaryReceiver.Http) ? nothing : null;
        if (call.DeclaringType.Scope.Name != HttpAssembly) return null;
        if (type == "System.Net.Http.HttpMethod" && !call.HasThis && call.Parameters.Count == 0 &&
            call.Name is "get_Get" or "get_Head" or "get_Post" or "get_Put" or "get_Delete" or "get_Patch" or "get_Options")
            return nothing;
        if (IsTrySend(call))
        {
            Mine(1);
            if (!IsTrySendOut(op.Previous) || IsTarget(method, op) || IsTarget(method, op.Previous))
                throw Unknown(method, op, "HttpClient.TrySend with a result that isn't a local variable");
            return nothing;
        }
        switch (type, call.Name)
        {
            case (Request or Response or Content, "get_Headers") when Takes(call):
            case (Request or Response, "get_Content") when Takes(call):
                return Mine();
            case (Response, "get_ReasonPhrase") when Takes(call):
                return inputs[0].Read();
            case (Request or Response or Content, "Dispose") when Takes(call):
                Mine();
                return nothing;
            case (Request, "set_Content") when Takes(call, Content):
                Mine();
                if (inputs[1].Receiver != TemporaryReceiver.Constant && !inputs[1].Is(TemporaryReceiver.Http))
                    throw Unknown(method, op, "a request body from outside the scope");
                return nothing;
            case (Headers, "Add") when Takes(call, "System.String", "System.String"):
                Mine();
                return nothing;
            case (Content, "ReadAsString" or "ReadAsByteArray") when Takes(call):
                Mine();
                return fresh;
            default: return null;
        }
    }

    static bool IsTarget(MethodDefinition method, Op op) => method.Body.Instructions.Any(i =>
        i.Operand == op || i.Operand is Op[] targets && targets.Contains(op));

    static bool HttpInput(Op load) => load.OpCode.Code == Code.Ldsfld &&
        load.Operand is FieldDefinition { IsStatic: true, IsInitOnly: true } field &&
        (field.FieldType is { Scope.Name: HttpAssembly, FullName: Client } ||
            field.FieldType.MetadataType == MetadataType.String);
}
