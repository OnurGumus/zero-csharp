// Check synchronous temporary scopes after compilation, before native linking.
// This first pass accepts straight-line bodies and direct local helpers.
// Unknown effects are errors even when no argument is a temporary reference:
// a callee can allocate under the ambient allocator and publish that object.
using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;

namespace ZeroBitcode;

static partial class TemporaryCheck
{
    const string Builder = "Microsoft.FSharp.Control.TemporaryBuilder";
    sealed class Refusal(MethodDefinition method, Op at, string code, string reason) : Exception(reason)
    {
        public string Id => code;

        public string Diagnostic(string file) =>
            $"{Location(file, method, at)}: error {code}: {method.DeclaringType.Name}.{method.Name} IL_{at.Offset:x4}: {Message}";
    }

    static string Location(string file, MethodDefinition method, Op at)
    {
        var point = method.DebugInformation.SequencePoints
            .LastOrDefault(p => !p.IsHidden && p.Offset <= at.Offset);
        return point == null ? file : $"{point.Document.Url}({point.StartLine},{point.StartColumn})";
    }

    static Refusal Unknown(MethodDefinition method, Op at, string what) =>
        new(method, at, "ZERO036", $"cannot verify temporary scope through {what}. Move it outside the scope or use an explicit arena.");

    static bool IsTemporary(MethodReference call) =>
        (call.DeclaringType.FullName, call.DeclaringType.Scope.Name) is
            ("Temporary", "BflatLib") or (Builder, "FSharp.Control");

    public static int Run(string file, string? output = null, string? controlFile = null)
    {
        using var module = ModuleDefinition.ReadModule(file);
        if (File.Exists(output)) File.Delete(output);
        var calls = module.GetMemberReferences().OfType<MethodReference>();
        bool inspectLoops = controlFile != null && calls.Any(IsRequest);
        if (!inspectLoops && !calls.Any(NeedsCheck))
            return 0;
        if (File.Exists(Path.ChangeExtension(file, ".pdb")))
        {
            try { module.ReadSymbols(); }
            catch (SymbolsNotMatchingException) { } // offsets still identify each use
            catch (SymbolsNotFoundException) { }
        }
        int errors = 0;
        List<(Op, MethodReference)> loops = [];
        foreach (var method in module.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody))
        foreach (var op in method.Body.Instructions)
        {
            if (op.Operand is not MethodReference call)
                continue;
            try
            {
                if (IsLoop(call))
                {
                    if (NeedsCheck(call)) CheckLoop(method, op, call);
                    else if (inspectLoops)
                    {
                        if (output == null)
                        {
                            WarnLoop(file, op, call, "The SDK can only rewrite native entry assemblies with reflection disabled.");
                            continue;
                        }
                        try { CheckLoop(method, op, call); }
                        catch (Refusal why)
                        {
                            WarnLoop(file, op, call, why.Message);
                            continue;
                        }
                        loops.Add((op, call));
                    }
                    continue;
                }
                if (!NeedsCheck(call)) continue;
                if (call.Name == ".ctor")
                {
                    CheckAsync(method, op, call);
                    continue;
                }
                if (op.OpCode.Code != Code.Call)
                    throw Unknown(method, op, "an indirect reference to " + call.Name);
                if (call.Name == "Open")
                    CheckUsing(method, op);
                else
                    CheckCallback(method, op, call);
            }
            catch (Refusal failure)
            {
                Console.Error.WriteLine(failure.Diagnostic(file));
                errors++;
            }
        }
        if (errors == 0 && loops.Count != 0)
        {
            using var control = ModuleDefinition.ReadModule(controlFile!);
            foreach (var (site, call) in loops) LowerLoop(module, site, call, control);
            if (Path.GetDirectoryName(output) is { Length: > 0 } directory)
                Directory.CreateDirectory(directory);
            module.Write(output, new WriterParameters { WriteSymbols = module.HasSymbols });
        }
        return errors == 0 ? 0 : 1;
    }

    // C# using and the optimized F# builder. Match the exact finally and
    // local, so another Dispose or a call without a using cannot pass.
    static void CheckUsing(MethodDefinition method, Op open)
    {
        var store = open.Next;
        int slot = Local(store);
        var block = method.Body.ExceptionHandlers.FirstOrDefault(h =>
            h.HandlerType == ExceptionHandlerType.Finally && h.TryStart == store.Next);
        if (slot < 0 || !store.OpCode.Name.StartsWith("stloc") || block == null
            || block.HandlerStart != block.TryEnd || block.HandlerEnd == null)
            throw Unknown(method, open, "an unpaired Open");
        var cleanup = Range(block.HandlerStart, block.HandlerEnd)
            .Where(i => i.OpCode.Code != Code.Nop).ToArray();
        // F# use emits constrained IDisposable.Dispose.
        bool direct = cleanup.Length == 3 && cleanup[1].OpCode.Code == Code.Call &&
            cleanup[1].Operand is MethodReference { Name: "Dispose", DeclaringType.FullName: "Temporary/Scope" };
        bool constrained = cleanup.Length == 4 && cleanup[1].OpCode.Code == Code.Constrained &&
            cleanup[1].Operand is TypeReference { FullName: "Temporary/Scope" } &&
            cleanup[2].OpCode.Code == Code.Callvirt &&
            cleanup[2].Operand is MethodReference { Name: "Dispose", DeclaringType.FullName: "System.IDisposable" };
        if (!(direct || constrained) || Local(cleanup[0]) != slot ||
            cleanup[0].OpCode.Code is not (Code.Ldloca or Code.Ldloca_S) ||
            cleanup[^1].OpCode.Code != Code.Endfinally)
            throw Unknown(method, open, "a nonstandard Dispose");
        if (method.Body.ExceptionHandlers.Any(h => h != block &&
                h.TryStart.Offset < block.HandlerEnd.Offset && (h.HandlerEnd == null ||
                h.HandlerEnd.Offset > block.TryStart.Offset)))
            throw Unknown(method, open, "nested exception handlers");
        var body = Range(block.TryStart, block.TryEnd).Where(i => i.OpCode.Code != Code.Nop).ToArray();
        if (body.Length == 0 || body[^1].OpCode.Code is not (Code.Leave or Code.Leave_S))
            throw Unknown(method, open, "multiple exits");
        Analyze(method, body[..^1], [], 0, slot);
    }

    static IEnumerable<Op> Range(Op start, Op end)
    {
        for (var op = start; op != end; op = op.Next)
            yield return op;
    }

    static int Local(Op op) => op.OpCode.Code switch
    {
        Code.Ldloc_0 or Code.Stloc_0 => 0,
        Code.Ldloc_1 or Code.Stloc_1 => 1,
        Code.Ldloc_2 or Code.Stloc_2 => 2,
        Code.Ldloc_3 or Code.Stloc_3 => 3,
        _ => (op.Operand as VariableDefinition)?.Index ?? -1
    };

    static Op UnwrapCache(MethodDefinition method, Op at, Op value)
    {
        // Roslyn caches a noncapturing lambda. Match its initialization
        // and the branch from the same generated cache field to this call.
        var incoming = method.Body.Instructions.Where(i => i.Operand == at ||
            (i.Operand is Op[] targets && targets.Contains(at))).ToArray();
        if (incoming.Length > 0)
        {
            if (incoming.Length != 1 || value.OpCode.Code != Code.Stsfld ||
                value.Operand is not FieldDefinition cache ||
                !cache.DeclaringType.CustomAttributes.Any(a => a.AttributeType.Name == "CompilerGeneratedAttribute") ||
                value.Previous.OpCode.Code != Code.Dup ||
                incoming[0].OpCode.Code is not (Code.Brtrue or Code.Brtrue_S) ||
                incoming[0].Previous.OpCode.Code != Code.Dup || incoming[0].Previous.Previous.Operand != cache)
                throw Unknown(method, at, "multiple callback targets");
            value = value.Previous.Previous;
        }
        return value;
    }

    static void CheckCallback(MethodDefinition method, Op at, MethodReference call)
    {
        // Unoptimized F# emits a generated function object followed by
        // Delay and Run. Follow its Invoke, including module setters.
        if (call is GenericInstanceMethod generic && !SupportedResult(generic.GenericArguments[0]))
            throw Unknown(method, at, "unverified result type " + generic.GenericArguments[0].FullName);
        var value = at.Previous;
        if (call.DeclaringType.FullName == Builder && value.Operand is MethodReference delay &&
            IsTemporary(delay) && delay.Name == "Delay")
            value = value.Previous;
        value = UnwrapCache(method, at, value);
        MethodDefinition? body = null;
        if (call.DeclaringType.FullName == Builder && value.OpCode.Code == Code.Newobj &&
            value.Operand is MethodDefinition constructor)
            body = constructor.DeclaringType.Methods.FirstOrDefault(m => m.Name == "Invoke" && m.Parameters.Count == 1);
        else if (value.OpCode.Code == Code.Newobj && value.Previous.OpCode.Code == Code.Ldftn)
            body = value.Previous.Operand as MethodDefinition;
        if (body == null || !body.HasBody || body.Body.HasExceptionHandlers)
            throw Unknown(method, at, "an unresolved " + call.DeclaringType.Name + ".Run callback");
        Analyze(body, body.Body.Instructions.ToArray(), [], 0, -1);
        // Diagnose a store or unsupported call at its source first. Even
        // a safe body can retain one heap closure per round when fsc
        // leaves Delay/Run in the IL. The closure precedes Run's Open.
        if (call.DeclaringType.FullName == Builder)
            throw new Refusal(method, at, "ZERO036",
                "the F# temporary body was not inlined and can allocate a closure before the scope opens. " +
                "Use 'use scope = Temporary.Open()' or compile with optimization enabled.");
    }

    // Null means there is no reference from this round in the value.
    // A string names its allocation or the source local when PDBs exist.
    static string? Analyze(MethodDefinition method, Op[] body, string?[] args, int depth, int scope)
    {
        var stack = new Stack<string?>();
        var locals = new Dictionary<int, string?>();
        // A value read before this iteration writes the slot can be
        // the previous iteration's allocation, even if all loads are
        // textually inside the protected block.
        var readBeforeWrite = new Dictionary<int, Op>();
        foreach (var op in body)
        {
            string? Pop() => stack.TryPop(out var v) ? v : throw Unknown(method, op, "an unsupported stack shape");
            string Fresh() => $"allocation at {method.Name} IL_{op.Offset:x4}";
            void Store(string? source, string target)
            {
                if (source != null)
                    throw new Refusal(method, op, "ZERO035", $"'{source}' can outlive its temporary scope through {target}. Keep it local or copy it to longer-lived storage.");
            }
            int local = Local(op);
            switch (op.OpCode.Code)
            {
                case Code.Nop: case Code.Tail: break;
                // Unoptimized C# emits a jump to its own next instruction
                // before loading a return value.
                case Code.Br_S or Code.Br when op.Operand == op.Next: break;
                case Code.Ldarg_0: case Code.Ldarg_1: case Code.Ldarg_2: case Code.Ldarg_3:
                case Code.Ldarg_S: case Code.Ldarg:
                    int arg = op.Operand is ParameterDefinition p ? p.Index + (method.HasThis ? 1 : 0)
                        : op.OpCode.Code - Code.Ldarg_0;
                    stack.Push(args.ElementAtOrDefault(arg));
                    break;
                case Code.Ldtoken when IsCharData(op):
                case Code.Ldnull: case Code.Ldstr: case Code.Ldsfld:
                case Code.Ldc_I4_M1: case >= Code.Ldc_I4_0 and <= Code.Ldc_R8:
                    stack.Push(null);
                    break;
                case Code.Ldloc: case Code.Ldloc_S: case Code.Ldloc_0: case Code.Ldloc_1:
                case Code.Ldloc_2: case Code.Ldloc_3:
                    if (local == scope) throw Unknown(method, op, "a scope copy");
                    if (scope >= 0 && !locals.ContainsKey(local))
                        readBeforeWrite.TryAdd(local, op);
                    stack.Push(locals.GetValueOrDefault(local));
                    break;
                case Code.Stloc: case Code.Stloc_S: case Code.Stloc_0: case Code.Stloc_1:
                case Code.Stloc_2: case Code.Stloc_3:
                    if (local == scope) throw Unknown(method, op, "scope replacement");
                    var source = Pop();
                    if (source != null)
                    {
                        if (method.DebugInformation.TryGetName(method.Body.Variables[local], out var name))
                            source = name;
                        // The same slot can be read on a back edge. Check both
                        // sides of the region and refuse address-taken aliases.
                        if (scope >= 0)
                        {
                            var read = readBeforeWrite.GetValueOrDefault(local) ??
                                method.Body.Instructions.FirstOrDefault(i => Local(i) == local &&
                                    i.OpCode.Name.StartsWith("ldloc") && !body.Contains(i));
                            if (read != null)
                                throw new Refusal(method, read, "ZERO035",
                                    $"'{source}' may be used after disposal. Use it before closing the scope.");
                            if (method.Body.Instructions.Any(i => Local(i) == local &&
                                i.OpCode.Code is Code.Ldloca or Code.Ldloca_S))
                                throw Unknown(method, op, "an address-taken temporary local");
                        }
                    }
                    locals[local] = source;
                    break;
                case Code.Ldloca: case Code.Ldloca_S:
                    var addressType = method.Body.Variables[local].VariableType;
                    if (local != scope && addressType.FullName != Builder && !IsOutputHandler(addressType))
                        throw Unknown(method, op, "a local address");
                    stack.Push(null);
                    break;
                case Code.Ldfld: case Code.Ldflda:
                    stack.Push(Pop());
                    break;
                case Code.Dup: stack.Push(stack.Peek()); break;
                case Code.Pop: Pop(); break;
                case Code.Newobj when op.Operand is MethodReference value && IsTextValueConstructor(value):
                    for (int i = 0; i < value.Parameters.Count; i++) Pop();
                    stack.Push(null);
                    break;
                case Code.Newobj when op.Operand is MethodReference ctor && IsList(ctor) &&
                    (ctor.Parameters.Count == 0 || (ctor.Parameters.Count == 1 &&
                     ctor.Parameters[0].ParameterType.MetadataType == MetadataType.Int32)):
                    if (ctor.Parameters.Count == 1) Pop();
                    stack.Push(Fresh());
                    break;
                case Code.Newarr: Pop(); stack.Push(Fresh()); break;
                case Code.Ldlen: Pop(); stack.Push(null); break;
                case Code.Conv_I: case Code.Conv_I4: case Code.Conv_I8:
                case Code.Conv_U: case Code.Conv_U4: case Code.Conv_U8:
                case Code.Castclass: case Code.Isinst: break;
                case Code.Add: case Code.Sub: case Code.Mul: case Code.Div:
                case Code.And: case Code.Or: case Code.Xor: case Code.Ceq:
                // F# indexes a string[] with typed ldelem, C# with ldelem.ref.
                case Code.Ldelem_Any when op.Operand is TypeReference { MetadataType: MetadataType.String }:
                case Code.Ldelem_Ref:
                    var right = Pop();
                    stack.Push(Pop() ?? right);
                    break;
                case >= Code.Ldelem_I1 and <= Code.Ldelem_R8:
                    Pop(); Pop(); stack.Push(null);
                    break;
                case Code.Stfld: case Code.Stsfld:
                    Store(Pop(), $"field '{((FieldReference)op.Operand).Name.Split('@')[0]}'");
                    if (op.OpCode.Code == Code.Stfld) Pop();
                    break;
                case >= Code.Stelem_I and <= Code.Stelem_Ref:
                    Store(Pop(), "an array element");
                    Pop(); Pop();
                    break;
                case Code.Call: case Code.Callvirt:
                    var call = (MethodReference)op.Operand;
                    var inputs = new string?[call.Parameters.Count + (call.HasThis ? 1 : 0)];
                    for (int i = inputs.Length - 1; i >= 0; --i) inputs[i] = Pop();
                    string? result;
                    var type = call.DeclaringType.FullName;
                    if (BufferedGet(call, false)) result = Fresh();
                    else if (HttpStatus(call)) result = null;
                    else if (IsList(call) && call.Name == "get_Count") result = null;
                    else if (IsList(call) && call.Name == "Add" && inputs.Length == 2)
                    {
                        // A receiver reached through a temporary alias
                        // could still be a list owned by an outer object.
                        Store(inputs[1], "a list element");
                        if (inputs[0] == null)
                            throw Unknown(method, op, "growth of an outer list");
                        result = null;
                    }
                    else if (IsString(call) && call.Name == "get_Length") result = null;
                    else if (IsString(call) && call.Name == "Concat" &&
                        call.Parameters.All(p => p.ParameterType.MetadataType == MetadataType.String))
                        result = Fresh();
                    else if (IsString(call) && IsTextTransform(call))
                        // Even a no-op can return its temporary receiver. Split's
                        // array carries the same lifetime to each element.
                        result = Fresh();
                    else if (IsStringView(call)) result = inputs[0]; // AsSpan borrows the string.
                    else if (IsConsoleWrite(call) || IsOutputAppend(call) ||
                        (op.Previous?.OpCode.Code == Code.Ldtoken && IsCharData(op.Previous)))
                        result = null;
                    else if (type == "Microsoft.FSharp.Collections.ArrayModule" &&
                             call.DeclaringType.Scope.Name == "FSharp.Core" && call.Name == "ZeroCreate")
                        result = Fresh();
                    else if (type == Builder && IsTemporary(call) && call.Name is "Return" or "Zero" or "Finish")
                    {
                        if (call is GenericInstanceMethod g && !SupportedResult(g.GenericArguments[0]))
                            throw Unknown(method, op, "unverified result type " + g.GenericArguments[0].FullName);
                        // Return wraps the string. Only Finish copies it.
                        result = call.Name == "Return" ? inputs[^1] : null;
                    }
                    else if (op.OpCode.Code == Code.Call && call is MethodDefinition helper &&
                             helper.HasBody && !helper.Body.HasExceptionHandlers && depth < 12)
                    {
                        try { result = Analyze(helper, helper.Body.Instructions.ToArray(), inputs, depth + 1, -1); }
                        catch (Refusal failure) when (helper.IsSetter)
                        {
                            throw new Refusal(method, op, failure.Id, failure.Message);
                        }
                    }
                    else
                        throw Unknown(method, op, call.DeclaringType.Name + "." + call.Name);
                    if (call.ReturnType.MetadataType != MetadataType.Void) stack.Push(result);
                    break;
                case Code.Ret:
                    string? returned = method.ReturnType.MetadataType == MetadataType.Void ? null : Pop();
                    // A root callback returns through Run, which copies its result.
                    return returned;
                default:
                    throw Unknown(method, op, op.Operand is MethodReference target ?
                        target.DeclaringType.Name + "." + target.Name : op.OpCode.Name);
            }
        }
        if (stack.Count != 0 || scope < 0)
            throw Unknown(method, method.Body.Instructions.Last(), "an incomplete body");
        return null;
    }

    static bool IsString(MethodReference call) =>
        call.DeclaringType.FullName == "System.String" &&
        call.DeclaringType.Scope.Name is "System.Private.CoreLib" or "System.Runtime";

    static bool IsList(MethodReference call) =>
        call.DeclaringType is GenericInstanceType t &&
        t.ElementType.FullName == "System.Collections.Generic.List`1" &&
        t.Scope.Name is "System.Private.CoreLib" or "System.Runtime";

    static bool SupportedResult(TypeReference type) => type.MetadataType is
        >= MetadataType.Boolean and <= MetadataType.String ||
        (type.FullName == "Microsoft.FSharp.Core.Unit" && type.Scope.Name == "FSharp.Core");
}
