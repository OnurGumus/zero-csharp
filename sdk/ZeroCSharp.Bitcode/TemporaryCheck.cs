// Check synchronous temporary scopes after compilation, before native linking.
// Bodies may branch forward, nest using blocks and call direct local helpers.
// Loops inside a scope are refused.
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
        // A using inside the scope is a finally that lies within its try.
        // Anything else can leave the scope in a way this check can't follow.
        List<ExceptionHandler> nested = [];
        foreach (var h in method.Body.ExceptionHandlers)
        {
            if (h == block || h.TryStart.Offset >= block.HandlerEnd.Offset ||
                h.HandlerEnd != null && h.HandlerEnd.Offset <= block.TryStart.Offset) continue;
            if (h.HandlerType != ExceptionHandlerType.Finally || h.HandlerEnd == null ||
                h.TryStart.Offset < block.TryStart.Offset || h.HandlerEnd.Offset > block.TryEnd.Offset)
                throw Unknown(method, open, "nested exception handlers");
            nested.Add(h);
        }
        Analyze(method, Range(block.TryStart, block.TryEnd).ToArray(), [], 0, slot, nested);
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
        Analyze(body, body.Body.Instructions.ToArray(), [], 0, -1, []);
        // Diagnose a store or unsupported call at its source first. Even
        // a safe body can retain one heap closure per round when fsc
        // leaves Delay/Run in the IL. The closure precedes Run's Open.
        if (call.DeclaringType.FullName == Builder)
            throw new Refusal(method, at, "ZERO036",
                "the F# temporary body was not inlined and can allocate a closure before the scope opens. " +
                "Use 'use scope = Temporary.Open()' or compile with optimization enabled.");
    }

    // A null Source means there is no reference from this round in the value.
    // A string names its allocation or the source local when PDBs exist.
    // A Known value was made by a call this check recognizes, on every path:
    // with a Source it belongs to this round, and its virtual members can't
    // be a program's own overrides.
    readonly record struct Value(string? Source, bool Known = false)
    {
        public static implicit operator Value(string? source) => new(source);
        public Value Join(Value other) => new(Source ?? other.Source, Known && other.Known);
    }

    // What holds on every path that reaches an instruction. Taint joins as
    // "may refer to this round", Assigned as "written on every path".
    sealed class Flow
    {
        public Stack<Value> Stack = new();
        public Dictionary<int, Value> Locals = [];
        public HashSet<int> Assigned = [];

        public Flow Copy(bool stack = true) => new()
        {
            Stack = stack ? new(Stack.Reverse()) : new(), Locals = new(Locals), Assigned = [.. Assigned]
        };

        public bool Join(Flow other)
        {
            if (Stack.Count != other.Stack.Count) return false;
            Stack = new(Stack.Zip(other.Stack, (a, b) => a.Join(b)).Reverse());
            foreach (var (local, value) in other.Locals)
                Locals[local] = Locals.TryGetValue(local, out var here) ? here.Join(value) : value with { Known = false };
            foreach (int local in Locals.Keys.Except(other.Locals.Keys).ToArray())
                Locals[local] = Locals[local] with { Known = false };
            Assigned.IntersectWith(other.Assigned);
            return true;
        }
    }

    static Value Analyze(MethodDefinition method, Op[] body, Value[] args, int depth, int scope,
        List<ExceptionHandler> nested)
    {
        // Every jump goes forward, so one pass in instruction order sees all
        // paths into an instruction before the instruction itself.
        var inside = body.ToHashSet();
        var arriving = new Dictionary<Op, Flow>();
        // Who waits for each finally: what is left to run after it, and what
        // held where the path left the try.
        var leaving = nested.ToDictionary(h => h, _ => new List<(ExceptionHandler[] Finals, int Next, Op End, Flow State)>());
        Flow? flow = new();
        Value? returned = null;
        // A value read before this iteration writes the slot can be
        // the previous iteration's allocation, even if all loads are
        // textually inside the protected block.
        var readBeforeWrite = new Dictionary<int, Op>();
        var temporaryLocals = new Dictionary<int, string>();
        foreach (var op in body)
        {
            if (arriving.Remove(op, out var joined))
            {
                if (flow != null && !joined.Join(flow)) throw Unknown(method, op, "an unsupported stack shape");
                flow = joined;
            }
            if (flow == null) continue; // no path reaches this instruction
            var stack = flow.Stack;
            var locals = flow.Locals;
            Value Pop() => stack.TryPop(out var v) ? v : throw Unknown(method, op, "an unsupported stack shape");
            string Fresh() => $"allocation at {method.Name} IL_{op.Offset:x4}";
            void Store(string? source, string target)
            {
                if (source != null)
                    throw new Refusal(method, op, "ZERO035", $"'{source}' can outlive its temporary scope through {target}. Keep it local or copy it to longer-lived storage.");
            }
            Refusal Late(Op read, string source) => new(method, read, "ZERO035",
                $"'{source}' may be used after disposal. Use it before closing the scope.");
            void Arrive(Op target, Flow state)
            {
                if (target.Offset <= op.Offset) throw Unknown(method, op, "a loop");
                if (!inside.Contains(target)) throw Unknown(method, op, "a jump out of the scope");
                if (!arriving.TryAdd(target, state.Copy()) && !arriving[target].Join(state))
                    throw Unknown(method, op, "an unsupported stack shape");
            }
            // Go on to the next finally on the way to end, or to end itself.
            void Exit(ExceptionHandler[] finals, int next, Op end, Flow state)
            {
                if (next < finals.Length)
                {
                    Arrive(finals[next].HandlerStart, state);
                    leaving[finals[next]].Add((finals, next + 1, end, state));
                }
                else if (inside.Contains(end)) Arrive(end, state);
            }
            void SetLocal(int slot, Value value)
            {
                if (value.Source is { } source)
                {
                    if (method.DebugInformation.TryGetName(method.Body.Variables[slot], out var name))
                        source = name;
                    // The same slot can be read on a back edge. Check both
                    // sides of the region and refuse address-taken aliases.
                    if (scope >= 0)
                    {
                        var read = readBeforeWrite.GetValueOrDefault(slot) ??
                            method.Body.Instructions.FirstOrDefault(i => Local(i) == slot &&
                                i.OpCode.Name.StartsWith("ldloc") && !inside.Contains(i));
                        if (read != null) throw Late(read, source);
                        if (method.Body.Instructions.Any(i => Local(i) == slot &&
                            i.OpCode.Code is Code.Ldloca or Code.Ldloca_S && !IsTrySendOut(i)))
                            throw Unknown(method, op, "an address-taken temporary local");
                        temporaryLocals.TryAdd(slot, source);
                    }
                    value = value with { Source = source };
                }
                locals[slot] = value;
                flow.Assigned.Add(slot);
            }
            int local = Local(op);
            switch (op.OpCode.Code)
            {
                case Code.Nop: case Code.Tail: break;
                case Code.Br: case Code.Br_S:
                    Arrive((Op)op.Operand, flow);
                    flow = null;
                    break;
                case Code.Brtrue: case Code.Brtrue_S: case Code.Brfalse: case Code.Brfalse_S:
                    Pop();
                    Arrive((Op)op.Operand, flow);
                    break;
                case >= Code.Beq_S and <= Code.Blt_Un_S: case >= Code.Beq and <= Code.Blt_Un:
                    Pop(); Pop();
                    Arrive((Op)op.Operand, flow);
                    break;
                case Code.Switch:
                    Pop();
                    foreach (var choice in (Op[])op.Operand) Arrive(choice, flow);
                    break;
                case Code.Leave: case Code.Leave_S:
                    if (scope < 0) throw Unknown(method, op, "an exception handler");
                    var end = (Op)op.Operand;
                    // Run each finally this leaves, the innermost first.
                    var finals = nested.Where(h => Within(op, h.TryStart, h.TryEnd) && !Within(end, h.TryStart, h.TryEnd))
                        .OrderBy(h => h.TryEnd.Offset - h.TryStart.Offset).ToArray();
                    Exit(finals, 0, end, flow.Copy(stack: false));
                    flow = null;
                    break;
                case Code.Endfinally:
                    var final = nested.Where(h => Within(op, h.HandlerStart, h.HandlerEnd))
                        .MinBy(h => h.HandlerEnd.Offset - h.HandlerStart.Offset) ??
                        throw Unknown(method, op, "an exception handler");
                    // The finally saw all exits joined. Each one goes on with
                    // its own state and only what the finally wrote: an early
                    // return must not unassign a local on the normal path.
                    var written = Range(final.HandlerStart, final.HandlerEnd)
                        .Where(i => i.OpCode.Name.StartsWith("stloc") || IsTrySendOut(i)).Select(Local).ToHashSet();
                    foreach (var exit in leaving[final])
                    {
                        var state = exit.State.Copy(stack: false);
                        foreach (int slot in written.Where(locals.ContainsKey))
                        {
                            state.Locals[slot] = locals[slot];
                            if (flow.Assigned.Contains(slot)) state.Assigned.Add(slot);
                        }
                        Exit(exit.Finals, exit.Next, exit.End, state);
                    }
                    flow = null;
                    break;
                case Code.Ldarg_0: case Code.Ldarg_1: case Code.Ldarg_2: case Code.Ldarg_3:
                case Code.Ldarg_S: case Code.Ldarg:
                    int arg = op.Operand is ParameterDefinition p ? p.Index + (method.HasThis ? 1 : 0)
                        : op.OpCode.Code - Code.Ldarg_0;
                    stack.Push(args.ElementAtOrDefault(arg));
                    break;
                case Code.Ldtoken when IsCharData(op):
                case Code.Ldstr: case Code.Ldsfld:
                case Code.Ldc_I4_M1: case >= Code.Ldc_I4_0 and <= Code.Ldc_R8:
                    stack.Push(null);
                    break;
                case Code.Ldnull:
                    stack.Push(new Value(null, Known: true));
                    break;
                case Code.Ldloc: case Code.Ldloc_S: case Code.Ldloc_0: case Code.Ldloc_1:
                case Code.Ldloc_2: case Code.Ldloc_3:
                    if (local == scope) throw Unknown(method, op, "a scope copy");
                    if (scope >= 0 && !flow.Assigned.Contains(local))
                    {
                        if (temporaryLocals.TryGetValue(local, out var earlier)) throw Late(op, earlier);
                        readBeforeWrite.TryAdd(local, op);
                    }
                    stack.Push(locals.GetValueOrDefault(local));
                    break;
                case Code.Stloc: case Code.Stloc_S: case Code.Stloc_0: case Code.Stloc_1:
                case Code.Stloc_2: case Code.Stloc_3:
                    if (local == scope) throw Unknown(method, op, "scope replacement");
                    SetLocal(local, Pop());
                    break;
                case Code.Ldloca: case Code.Ldloca_S:
                    var addressType = method.Body.Variables[local].VariableType;
                    if (local != scope && !IsTrySendOut(op) && addressType.FullName != Builder && !IsOutputHandler(addressType))
                        throw Unknown(method, op, "a local address");
                    stack.Push(null);
                    break;
                case Code.Ldfld: case Code.Ldflda:
                    stack.Push(Pop().Source);
                    break;
                case Code.Dup: stack.Push(stack.Peek()); break;
                case Code.Pop: Pop(); break;
                case Code.Newobj when op.Operand is MethodReference text && IsTextValueConstructor(text):
                    for (int i = 0; i < text.Parameters.Count; i++) Pop();
                    stack.Push(null);
                    break;
                case Code.Newobj when op.Operand is MethodReference made && IsHttpValue(made):
                    var parts = new Value[made.Parameters.Count];
                    for (int i = parts.Length - 1; i >= 0; --i) parts[i] = Pop();
                    stack.Push(NewHttpValue(method, op, made, parts, Fresh()));
                    break;
                case Code.Newobj when op.Operand is MethodReference ctor && IsList(ctor) &&
                    (ctor.Parameters.Count == 0 || (ctor.Parameters.Count == 1 &&
                     ctor.Parameters[0].ParameterType.MetadataType == MetadataType.Int32)):
                    if (ctor.Parameters.Count == 1) Pop();
                    stack.Push(new Value(Fresh(), Known: true));
                    break;
                case Code.Newarr: Pop(); stack.Push(Fresh()); break;
                case Code.Ldlen: Pop(); stack.Push(null); break;
                case Code.Conv_I: case Code.Conv_I4: case Code.Conv_I8:
                case Code.Conv_U: case Code.Conv_U4: case Code.Conv_U8:
                case Code.Castclass: case Code.Isinst: break;
                // A comparison, such as reply != null, gives a bool. It can leave.
                case Code.Ceq: case Code.Cgt: case Code.Cgt_Un:
                case Code.Clt: case Code.Clt_Un:
                    Pop(); Pop(); stack.Push(null);
                    break;
                case Code.Add: case Code.Sub: case Code.Mul: case Code.Div:
                case Code.And: case Code.Or: case Code.Xor:
                // F# indexes a string[] with typed ldelem, C# with ldelem.ref.
                case Code.Ldelem_Any when op.Operand is TypeReference { MetadataType: MetadataType.String }:
                case Code.Ldelem_Ref:
                    var right = Pop();
                    stack.Push(Pop().Source ?? right.Source);
                    break;
                case >= Code.Ldelem_I1 and <= Code.Ldelem_R8:
                    Pop(); Pop(); stack.Push(null);
                    break;
                case Code.Stfld: case Code.Stsfld:
                    Store(Pop().Source, $"field '{((FieldReference)op.Operand).Name.Split('@')[0]}'");
                    if (op.OpCode.Code == Code.Stfld) Pop();
                    break;
                case >= Code.Stelem_I and <= Code.Stelem_Ref:
                    Store(Pop().Source, "an array element");
                    Pop(); Pop();
                    break;
                case Code.Call: case Code.Callvirt:
                    var call = (MethodReference)op.Operand;
                    var inputs = new Value[call.Parameters.Count + (call.HasThis ? 1 : 0)];
                    for (int i = inputs.Length - 1; i >= 0; --i) inputs[i] = Pop();
                    Value result;
                    var type = call.DeclaringType.FullName;
                    if (BufferedGet(call, false)) result = new(Fresh(), Known: call.Name == "Get");
                    else if (HttpStatus(call)) result = null;
                    else if (CheckHttp(method, op, call, inputs, Fresh()) is { } reply)
                    {
                        result = reply;
                        if (IsTrySend(call))
                        {
                            SetLocal(Local(op.Previous.Previous), new(Fresh(), Known: true));
                            SetLocal(Local(op.Previous), Fresh());
                        }
                    }
                    else if (IsList(call) && call.Name == "get_Count") result = null;
                    else if (IsList(call) && call.Name == "Add" && inputs.Length == 2)
                    {
                        // A receiver reached through a temporary alias
                        // could still be a list owned by an outer object,
                        // and so could one chosen by a branch.
                        Store(inputs[1].Source, "a list element");
                        if (inputs[0] is not { Source: not null, Known: true })
                            throw Unknown(method, op, "growth of an outer list");
                        result = null;
                    }
                    else if (IsString(call) && (call.Name == "get_Length" || IsTextComparison(call))) result = null;
                    else if (IsString(call) && call.Name == "Concat" &&
                        call.Parameters.All(p => p.ParameterType.MetadataType == MetadataType.String))
                        result = Fresh();
                    else if (IsString(call) && IsTextTransform(call))
                        // Even a no-op can return its temporary receiver. Split's
                        // array carries the same lifetime to each element.
                        result = Fresh();
                    else if (IsStringView(call)) result = inputs[0].Source; // AsSpan borrows the string.
                    else if (IsTextOutputOrCharData(call, op.Previous))
                        result = null;
                    else if (type == "Microsoft.FSharp.Collections.ArrayModule" &&
                             call.DeclaringType.Scope.Name == "FSharp.Core" && call.Name == "ZeroCreate")
                        result = Fresh();
                    else if (type == Builder && IsTemporary(call) && call.Name is "Return" or "Zero" or "Finish")
                    {
                        if (call is GenericInstanceMethod g && !SupportedResult(g.GenericArguments[0]))
                            throw Unknown(method, op, "unverified result type " + g.GenericArguments[0].FullName);
                        // Return wraps the string. Only Finish copies it.
                        result = call.Name == "Return" ? inputs[^1].Source : null;
                    }
                    else if (op.OpCode.Code == Code.Call && call is MethodDefinition helper &&
                             helper.HasBody && !helper.Body.HasExceptionHandlers && depth < 12)
                    {
                        try { result = Analyze(helper, helper.Body.Instructions.ToArray(), inputs, depth + 1, -1, []); }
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
                    // A root callback returns through Run, which copies its result.
                    Value value = method.ReturnType.MetadataType == MetadataType.Void ? null : Pop();
                    returned = returned?.Join(value) ?? value;
                    flow = null;
                    break;
                default:
                    throw Unknown(method, op, op.Operand is MethodReference target ?
                        target.DeclaringType.Name + "." + target.Name : op.OpCode.Name);
            }
        }
        if (flow != null || scope < 0 && returned == null)
            throw Unknown(method, method.Body.Instructions.Last(), "an incomplete body");
        return returned ?? new Value(null);
    }

    static bool Within(Op op, Op start, Op end) => op.Offset >= start.Offset && op.Offset < end.Offset;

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
