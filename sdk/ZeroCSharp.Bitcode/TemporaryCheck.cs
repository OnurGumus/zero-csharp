// Check synchronous temporary scopes after compilation, before native linking.
// Follow branches, loops, nested using blocks and direct local helpers inside
// a checked lifetime.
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

    public static int Run(string file, string? output = null, string? controlFile = null, string[]? references = null)
    {
        bool full = references is [.., "--reflection-full"];
        if (full) references = references![..^1];
        using var resolver = new DefaultAssemblyResolver();
        if (controlFile != null)
        {
            string refs = Path.GetDirectoryName(Path.GetFullPath(controlFile))!;
            resolver.AddSearchDirectory(refs);
            resolver.AddSearchDirectory(Path.Combine(refs, "fsharp"));
        }
        foreach (string dir in (references ?? []).Select(r => Path.GetDirectoryName(Path.GetFullPath(r))!).Distinct())
            resolver.AddSearchDirectory(dir);
        using var module = ModuleDefinition.ReadModule(file, new ReaderParameters { AssemblyResolver = resolver });
        var calls = module.GetMemberReferences().OfType<MethodReference>();
        // One binding per compilation. Do no reference I/O unless a
        // synchronous scope needs a generated contract.
        var contracts = new Lazy<HashSet<string>>(() => ReadContracts(
            references is { Length: > 0 } ? references : controlFile == null ? [] :
                [Path.Combine(Path.GetDirectoryName(Path.GetFullPath(controlFile))!, "BflatLib.dll")],
            module.GetTypeReferences().Any(type => type.Namespace == "System.Numerics.Tensors" ||
                type.FullName is "System.Collections.BitArray" or "System.Range" or "System.Index") ||
            calls.Any(m => IsIntParse(m) || IsHexString(m) || m.Name == "InitializeArray" ||
                m.DeclaringType.FullName is ReadFloats or WriteFloats)));
        if (File.Exists(output)) File.Delete(output);
        bool inspectLoops = controlFile != null && calls.Any(IsRequest);
        bool registrations = output != null && FSharpInvocations.Needed(module);
        if (!registrations && !inspectLoops && !calls.Any(NeedsCheck))
            return 0;
        try { module.ReadSymbols(); } // from a .pdb, or in the file itself
        catch (SymbolsNotMatchingException) { } // offsets still identify each use
        catch (SymbolsNotFoundException) { }
        // The intermediate assembly still has Reflect queries. Give
        // the check the same factories as the later native input.
        if (output == null && calls.Any(m => m.DeclaringType.Scope.Name == ReflectionApi &&
            m.DeclaringType.FullName == "Zero.Reflection.Reflect" && m.Name is "GetProperties" or "GetConstructors") &&
            contracts.Value.Contains(ReflectionApi))
            PrepareReflection(module, resolver, references!, full);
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
                    CheckUsing(method, op, contracts);
                else
                    CheckCallback(method, op, call, contracts);
            }
            catch (Refusal failure)
            {
                Console.Error.WriteLine(failure.Diagnostic(file));
                errors++;
            }
        }
        if (errors != 0) return 1;
        bool registered = registrations && FSharpInvocations.Add(module,
            Path.Combine(Path.GetDirectoryName(controlFile!)!, "System.Private.CoreLib.dll"));
        if (loops.Count != 0)
        {
            using var control = ModuleDefinition.ReadModule(controlFile!);
            foreach (var (site, call) in loops) LowerLoop(module, site, call, control);
        }
        if (registered || loops.Count != 0)
        {
            if (Path.GetDirectoryName(output) is { Length: > 0 } directory)
                Directory.CreateDirectory(directory);
            CompilerCaches.WriteWithSymbols(module, output!);
        }
        return 0;
    }

    // Adjacent nested handlers can start at the same instruction. Only
    // the finally disposing the local returned by Open owns its storage.
    internal static bool IsScopeCleanup(ExceptionHandler block)
    {
        var store = block.TryStart.Previous;
        return block.HandlerType == ExceptionHandlerType.Finally &&
            block.HandlerStart == block.TryEnd && block.HandlerEnd != null &&
            store?.Previous?.Operand is MethodReference
            {
                Name: "Open", DeclaringType.FullName: "Temporary",
                DeclaringType.Scope.Name: "BflatLib", ReturnType.FullName: "Temporary/Scope"
            } && store.OpCode.Name.StartsWith("stloc") && Disposes(block, Local(store));
    }

    internal static VariableDefinition? DisposedArenaScope(ExceptionHandler block)
    {
        var first = block.HandlerStart;
        while (first != block.HandlerEnd && first.OpCode.Code == Code.Nop)
            first = first.Next;
        if (first?.Operand is VariableDefinition scope && scope.VariableType.Scope.Name == "BflatLib" &&
            scope.VariableType.FullName is "Arena/ObjectScope" or "Arena/Scope" &&
            Disposes(block, scope.Index, scope.VariableType.FullName))
            return scope;
        return null;
    }

    static bool Disposes(ExceptionHandler block, int slot, string type = "Temporary/Scope")
    {
        var cleanup = Range(block.HandlerStart, block.HandlerEnd)
            .Where(i => i.OpCode.Code != Code.Nop).ToArray();
        // F# use emits constrained IDisposable.Dispose.
        bool direct = cleanup.Length == 3 && cleanup[1].OpCode.Code == Code.Call &&
            cleanup[1].Operand is MethodReference { Name: "Dispose" } dispose && dispose.DeclaringType.FullName == type;
        bool constrained = cleanup.Length == 4 && cleanup[1].OpCode.Code == Code.Constrained &&
            cleanup[1].Operand is TypeReference target && target.FullName == type &&
            cleanup[2].OpCode.Code == Code.Callvirt &&
            cleanup[2].Operand is MethodReference { Name: "Dispose", DeclaringType.FullName: "System.IDisposable" };
        return (direct || constrained) && slot >= 0 && Local(cleanup[0]) == slot &&
            cleanup[0].OpCode.Code is Code.Ldloca or Code.Ldloca_S &&
            cleanup[^1].OpCode.Code == Code.Endfinally;
    }

    // C# using and the optimized F# builder. Match the exact finally and
    // local, so another Dispose or a call without a using cannot pass.
    static void CheckUsing(MethodDefinition method, Op open, Lazy<HashSet<string>> contracts,
        Value[]? borrowed = null, int depth = 1)
    {
        var store = open.Next;
        int slot = Local(store);
        // The outermost: a using or try right after Open starts there as well.
        var block = method.Body.ExceptionHandlers.Where(h =>
            h.HandlerType == ExceptionHandlerType.Finally && h.TryStart == store.Next).MaxBy(h => h.TryEnd.Offset);
        if (slot < 0 || !store.OpCode.Name.StartsWith("stloc") || block == null
            || block.HandlerStart != block.TryEnd || block.HandlerEnd == null)
            throw Unknown(method, open, "an unpaired Open");
        if (!Disposes(block, slot))
            throw Unknown(method, open, "a nonstandard Dispose");
        // An enclosing try unwinds the scope before entering its handler.
        // Assign still checks every load outside the body, including there.
        // Handlers inside the scope need their own incoming frames.
        List<ExceptionHandler> nested = [];
        foreach (var h in method.Body.ExceptionHandlers)
        {
            if (h == block || h.TryStart.Offset >= block.HandlerEnd.Offset ||
                h.HandlerEnd != null && h.HandlerEnd.Offset <= block.TryStart.Offset) continue;
            if (h.TryStart.Offset <= open.Offset && h.TryEnd.Offset >= block.HandlerEnd.Offset)
                continue;
            if ((h.HandlerType is not (ExceptionHandlerType.Finally or ExceptionHandlerType.Catch) &&
                !TypeFilter(h)) || h.HandlerEnd == null ||
                h.TryStart.Offset < block.TryStart.Offset || h.HandlerEnd.Offset > block.TryEnd.Offset)
                throw Unknown(method, open, "nested exception handlers");
            nested.Add(h);
        }
        // A catch inside cleanup would have to resume the pending leave.
        if (nested.Any(h => h.HandlerType != ExceptionHandlerType.Finally && nested.Any(f =>
            f.HandlerType == ExceptionHandlerType.Finally && Within(h.TryStart, f.HandlerStart, f.HandlerEnd))))
            throw Unknown(method, open, "a catch inside a finally");
        var body = Range(block.TryStart, block.TryEnd).ToArray();
        foreach (var op in body)
            if (op.OpCode.Code is Code.Leave or Code.Leave_S && op.Operand is Op target &&
                Within(target, block.TryStart, block.HandlerEnd) &&
                (Within(target, block.HandlerStart, block.HandlerEnd) ||
                    !nested.Any(h => LeavesTry(op, h) || h.HandlerType != ExceptionHandlerType.Finally &&
                        Within(op, h.HandlerStart, h.HandlerEnd) && !Within(target, h.HandlerStart, h.HandlerEnd))))
                throw Unknown(method, op, "a leave inside the protected region");
        if (borrowed != null)
        {
            // A worker or a nested helper must do all its work in the
            // checked region. Only loading a scalar result may follow it.
            var end = block.HandlerEnd;
            bool returns = method.ReturnType.MetadataType == MetadataType.Void
                ? end.OpCode.Code == Code.Ret
                : end.OpCode.Code is Code.Ldloc or Code.Ldloc_S or >= Code.Ldloc_0 and <= Code.Ldloc_3 &&
                  method.Body.Variables[Local(end)].VariableType.MetadataType == MetadataType.Boolean &&
                  end.Next?.OpCode.Code == Code.Ret;
            if (!returns || body.Any(i => i.OpCode.Code is Code.Leave or Code.Leave_S &&
                i.Operand is Op target && !Within(target, block.TryStart, block.TryEnd) && target != end))
                throw Unknown(method, open, "code after a nested temporary scope");
        }
        Analyze(method, body, borrowed ?? [], borrowed == null ? 0 : depth, slot, contracts, nested, opening: open);
    }

    static bool Within(Op op, Op start, Op end) => op.Offset >= start.Offset && op.Offset < end.Offset;

    // fsc emits a filter even for "with :? FormatException -> ...".
    // Only follow local type tests. The native exception pass checks
    // whether the filter can be lowered on the selected target.
    static bool TypeFilter(ExceptionHandler h) =>
        h.HandlerType == ExceptionHandlerType.Filter && h.FilterStart != null &&
        Range(h.FilterStart, h.HandlerStart).All(i => i.OpCode.Code is
            Code.Nop or Code.Castclass or Code.Isinst or Code.Endfilter or
            Code.Dup or Code.Pop or Code.Ldnull or Code.Ceq or Code.Cgt_Un or Code.Brtrue or Code.Brtrue_S or
            Code.Ldloc or Code.Ldloc_S or Code.Stloc or Code.Stloc_S or
            >= Code.Ldloc_0 and <= Code.Ldloc_3 or >= Code.Stloc_0 and <= Code.Stloc_3 or
            Code.Ldc_I4_0 or Code.Ldc_I4_1 or Code.Br or Code.Br_S or Code.Brfalse or Code.Brfalse_S);

    static bool LeavesTry(Op leave, ExceptionHandler h) =>
        Within(leave, h.TryStart, h.TryEnd) && !Within((Op)leave.Operand, h.TryStart, h.TryEnd);

    // The finally blocks a leave runs on its way, the innermost first.
    static ExceptionHandler[] Finals(List<ExceptionHandler> cleanups, Op leave) =>
        cleanups.Where(h => LeavesTry(leave, h)).OrderBy(h => h.TryEnd.Offset - h.TryStart.Offset).ToArray();

    // Moves between the stack and the locals, jumps and plain arithmetic
    // can't throw. Division and the checked forms can, and so can taking an
    // address: the check handles it together with the call that uses it.
    static bool MayThrow(Op op) => op.OpCode.FlowControl is not (FlowControl.Branch or FlowControl.Cond_Branch) &&
        op.OpCode.Code is not (Code.Nop or Code.Dup or Code.Pop or Code.Endfinally or Code.Endfilter or
        Code.Ldnull or Code.Ldstr or >= Code.Ldarg_0 and <= Code.Stloc_3 or Code.Ldarg or Code.Ldarg_S or
        Code.Starg or Code.Starg_S or Code.Ldloc or Code.Ldloc_S or
        Code.Stloc or Code.Stloc_S or >= Code.Ldc_I4_M1 and <= Code.Ldc_R8 or
        Code.Add or Code.Sub or Code.Mul or Code.And or Code.Or or Code.Xor or Code.Shl or Code.Shr or Code.Shr_Un or
        Code.Neg or Code.Not or >= Code.Conv_I1 and <= Code.Conv_U8 or Code.Conv_R_Un or Code.Conv_U2 or
        Code.Conv_U1 or Code.Conv_I or Code.Conv_U or
        Code.Ceq or Code.Cgt or Code.Cgt_Un or Code.Clt or Code.Clt_Un);

    // Which leave runs the finally block the check is in, and how many of its
    // finally blocks have started. Outer: the same for a finally around that.
    // Each way out goes through a finally on its own, so an early return
    // can't change what is known about a local on the normal path.
    sealed record Exit(Op Leave, int Started, Exit? Outer);

    // List<int>.Enumerator.get_Current is declared as !0: here it's int.
    static TypeReference ResultType(MethodReference call) => call.ReturnType switch
    {
        GenericParameter { Type: GenericParameterType.Type } p when call.DeclaringType is GenericInstanceType type => type.GenericArguments[p.Position],
        GenericParameter { Type: GenericParameterType.Method } p when call is GenericInstanceMethod method => method.GenericArguments[p.Position],
        var type => type,
    };

    // How far below the top of the stack the object that an instruction reads
    // or calls is, or -1. A store keeps its own rule, also through null.
    static int Object(Op op) => op.OpCode.Code switch
    {
        Code.Callvirt => ((MethodReference)op.Operand).Parameters.Count,
        Code.Ldfld or Code.Ldflda or Code.Ldlen => 0,
        Code.Ldelema or Code.Ldelem_Any or >= Code.Ldelem_I1 and <= Code.Ldelem_Ref => 1,
        _ => -1,
    };

    static IEnumerable<Op> Range(Op start, Op end)
    {
        for (var op = start; op != end; op = op.Next)
            yield return op;
    }

    internal static ParameterDefinition? LoadedParameter(MethodDefinition method, Op load)
    {
        if (load.OpCode.Code is Code.Ldarg or Code.Ldarg_S) return (ParameterDefinition)load.Operand;
        if (load.OpCode.Code is not (>= Code.Ldarg_0 and <= Code.Ldarg_3)) return null;
        int index = load.OpCode.Code - Code.Ldarg_0 - (method.HasThis ? 1 : 0);
        return index < 0 ? null : method.Parameters[index];
    }

    internal static int Local(Op op) => op.OpCode.Code switch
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

    static void CheckCallback(MethodDefinition method, Op at, MethodReference call, Lazy<HashSet<string>> contracts)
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
        {
            // fsc can bind Func<string>(fun () -> text.Trim()) directly
            // to Trim. Apply the same contract as for a call in a lambda.
            if (call.DeclaringType.FullName == "Temporary" && call.ReturnType.MetadataType == MetadataType.String &&
                value.Previous.Operand is MethodReference { Parameters.Count: 0 } target &&
                IsString(target) && IsTextTransform(target)) return;
            body = value.Previous.Operand as MethodDefinition;
        }
        if (body == null || !body.HasBody || body.Body.HasExceptionHandlers)
            throw Unknown(method, at, "an unresolved " + call.DeclaringType.Name + ".Run callback");
        Analyze(body, body.Body.Instructions.ToArray(), [], 0, -1, contracts);
        // Diagnose a store or unsupported call at its source first. Even
        // a safe body can retain one heap closure per round when fsc
        // leaves Delay/Run in the IL. The closure precedes Run's Open.
        if (call.DeclaringType.FullName == Builder)
            throw new Refusal(method, at, "ZERO036",
                "the F# temporary body was not inlined and can allocate a closure before the scope opens. " +
                "Use 'use scope = Temporary.Open()' or compile with optimization enabled.");
    }

    // What a null test in a program gives: a finally that an exception runs
    // often finds a variable still null.
    enum Truth { Unknown, Null, False, True }

    // x == null, x != null and the == 0 that turns a test around.
    static Truth Compare(Op op, Truth first, Truth second, bool jumpedTo)
    {
        bool equal = op.OpCode.Code == Code.Ceq;
        if (first == Truth.Null && second == Truth.Null) return equal ? Truth.True : Truth.False;
        if (!equal || jumpedTo || op.Previous.OpCode.Code != Code.Ldc_I4_0) return Truth.Unknown;
        return first switch { Truth.True => Truth.False, Truth.False => Truth.True, _ => Truth.Unknown };
    }

    readonly record struct Value(TemporaryOrigin Origin, string? Source,
        TemporaryReceiver Receiver = TemporaryReceiver.Unknown, Callback? Function = null,
        Truth Truth = Truth.Unknown)
    {
        public bool IsAllocation => Origin == TemporaryOrigin.Allocation;
        public bool Is(TemporaryReceiver type) => TemporaryFlow.CanUse(Origin, Receiver, type);
        public Value Read(bool scalar = false) => new(TemporaryFlow.Read(Origin, scalar), scalar ? null : Source);
        // The address of something in the scope, or a number calculated from one.
        public bool IsAddress => TemporaryFlow.IsAddress(Receiver);
        public Value ToAddress() => Origin == TemporaryOrigin.Outside ? this : this with { Receiver = TemporaryReceiver.Address };
        public Value From(Value source) => source.IsAddress ? this with { Receiver = TemporaryReceiver.Address } : this;
        public Value Join(Value other) =>
            // ReadLine initializes a builder lazily. On any path where a
            // call on it succeeds the receiver is the local builder.
            Receiver == TemporaryReceiver.Null && other.Is(TemporaryReceiver.StringBuilder) ? other :
            other.Receiver == TemporaryReceiver.Null && Is(TemporaryReceiver.StringBuilder) ? this :
            // Nothing can be stored through null, and it holds nothing.
            Truth == Truth.Null && other.Truth != Truth.Null ? other with { Truth = Truth.Unknown } :
            other.Truth == Truth.Null && Truth != Truth.Null ? this with { Truth = Truth.Unknown } :
            new(TemporaryFlow.Join(Origin, other.Origin), Source ?? other.Source,
                // An array a format can read stays known as one on every path.
                Receiver != other.Receiver && (IsFormatArray(this) || IsFormatArray(other)) ?
                    TemporaryReceiver.FormatArray : TemporaryFlow.JoinReceiver(Receiver, other.Receiver),
                Callback.Join(Function, other.Function), Truth == other.Truth ? Truth : Truth.Unknown);
    }

    readonly record struct Slot(Value Value, bool Written);

    sealed class Frame(Slot[] locals, List<Value> stack)
    {
        public readonly Slot[] Locals = locals;
        public readonly List<Value> Stack = stack;

        public Frame Copy() => new([.. Locals], [.. Stack]);

        // Invalidate every copy, including refs awaiting a right-hand side
        // on the evaluation stack. Keep the origin for escape diagnostics.
        public void EndDictionaryLoans()
        {
            static Value End(Value v) => v with { Receiver = TemporaryFlow.AfterCall(v.Receiver) };
            for (int i = 0; i < Locals.Length; i++)
                Locals[i] = Locals[i] with { Value = End(Locals[i].Value) };
            for (int i = 0; i < Stack.Count; i++) Stack[i] = End(Stack[i]);
        }

        // Preserve the first diagnostic name. Only changes to the lifetime
        // or definite assignment require another pass through a loop.
        public bool Merge(Frame incoming)
        {
            bool changed = false;
            for (int i = 0; i < Locals.Length; i++)
            {
                var a = Locals[i];
                var b = incoming.Locals[i];
                var merged = new Slot(a.Value.Join(b.Value), a.Written && b.Written);
                changed |= a != merged;
                Locals[i] = merged;
            }
            for (int i = 0; i < Stack.Count; i++)
            {
                var merged = Stack[i].Join(incoming.Stack[i]);
                changed |= Stack[i] != merged;
                Stack[i] = merged;
            }
            return changed;
        }
    }

    // A second Open requires a jump back before the protected body. Include
    // leave instructions inside it: an optimized loop can jump straight to
    // Open through the finally. A loop back to the first body instruction
    // stays in the same round.
    static bool CanReopen(Op first)
    {
        for (var op = first; op != null; op = op.Next)
        {
            if (op.Operand is Op target && target.Offset < first.Offset) return true;
            if (op.Operand is Op[] cases && cases.Any(t => t.Offset < first.Offset)) return true;
        }
        return false;
    }

    // Null means the only verified exits throw. It must never participate
    // in a join of values returned to the caller.
    static Value? Analyze(MethodDefinition method, Op[] body, Value[] args, int depth, int scope,
        Lazy<HashSet<string>>? contracts, List<ExceptionHandler>? nested = null, bool codec = false,
        Op? opening = null, bool scopedHelper = false)
    {
        bool library = contracts == null;
        // Innermost first, preserving the order of catches of the same try.
        var handlers = nested?.OrderBy(h => h.TryEnd.Offset - h.TryStart.Offset).ToArray();
        var cleanups = handlers?.Where(h => h.HandlerType == ExceptionHandlerType.Finally).ToList();
        var work = WorkArena(method, opening);
        if (body.Length == 0) throw Unknown(method, method.Body.Instructions.First(), "an empty body");
        var region = body.ToHashSet();
        var targets = new HashSet<Op>();
        foreach (var i in body)
        {
            if (i.Operand is Op target) targets.Add(target);
            if (i.Operand is Op[] cases) targets.UnionWith(cases);
        }
        if (nested != null)
            foreach (var h in nested)
            {
                targets.Add(h.HandlerStart);
                if (h.FilterStart != null) targets.Add(h.FilterStart);
            }

        // Only accept a direct out local. Consume both instructions as
        // one operation so the address cannot be copied or passed on.
        bool LookupOutput(Op address) =>
            address.OpCode.Code is Code.Ldloca or Code.Ldloca_S &&
            region.Contains(address) && address.Next is { } call && region.Contains(call) &&
            !targets.Contains(call) && call.OpCode.Code is Code.Call or Code.Callvirt &&
            call.Operand is MethodReference m && (IsDictionaryLookup(m) || IsHeaderLookup(m)
                || StringCacheRead(m, lookup: true) || SocketOutput(m) || TlsOutput(m) || CacheLookup(m));

        // Keep snapshots only at jump targets. Straight-line instructions
        // can reuse the current frame without copying the locals and stack.
        var entries = new Dictionary<(Op, Exit?), Frame>();
        var pending = new Queue<(Op At, Exit? Exit, Frame Frame)>();
        bool canReopen = scope >= 0 && CanReopen(body[0]);
        var readBeforeWrite = new Dictionary<int, (Op Read, string Why)>();
        var temporaryWrites = new Dictionary<int, string?>();
        // Locals that can still hold a value of the last round when the
        // scope opens again.
        var kept = new HashSet<int>();
        // A call can store through an address, so what a test of such a
        // local gives isn't known. The out arguments that are assigned
        // together with their call are.
        var addressed = method.Body.Instructions.Where(i => i.OpCode.Code is Code.Ldloca or Code.Ldloca_S &&
            !(region.Contains(i) && (LookupOutput(i) || IsTrySendOut(i) || StreamOutputs(i, region, targets))))
            .Select(Local).ToHashSet();
        HashSet<Op>? threadSteps = null;
        var formats = new FormatArrays();
        bool mayBorrow = body.Any(i => i.Operand is MethodReference { ReturnType.IsByReference: true });
        var locals = new Slot[method.Body.Variables.Count];
        if (!library)
            for (int i = 0; i < locals.Length; i++)
                if (!addressed.Contains(i) && StartsNull(method, body, region, i, canReopen, opening))
                    locals[i] = new Slot(new Value(TemporaryOrigin.Outside, null, TemporaryReceiver.Constant,
                        Truth: Truth.Null), false);
        pending.Enqueue((body[0], null, new Frame(locals, [])));
        Value? returned = null;
        bool threw = false;
        while (pending.TryDequeue(out var next))
        {
            var (op, exit, frame) = next;
            if (targets.Contains(op))
            {
                if (entries.TryGetValue((op, exit), out var saved))
                {
                    if (saved.Stack.Count != frame.Stack.Count)
                        throw Unknown(method, op, "inconsistent branch stacks");
                    if (!saved.Merge(frame)) continue;
                    frame = saved.Copy();
                }
                else entries.Add((op, exit), frame.Copy());
            }
            // Only an exception gets into a finally without a way out.
            string afterThrow = exit == null && cleanups != null && cleanups.Any(h => InHandler(op, h))
                ? " An exception can run this finally before the try has set its variables." : "";
            var stack = frame.Stack;
            // An exception runs the handler around it with the locals as they
            // are in state, which can still hold what they held before the
            // try. A typed catch may miss. A finally must run before any outer
            // handler sees the locals. Resume at its endfinally, which lies
            // outside its own try but inside the enclosing protected regions.
            void Unwind(Frame state, ExceptionHandler? rejected = null)
            {
                if (handlers == null) return;
                // A failed filter keeps its local writes. Continue with the
                // next clause of the original try, then its enclosing tries.
                var source = rejected?.TryStart ?? op;
                int first = rejected == null ? 0 : Array.IndexOf(handlers, rejected) + 1;
                for (int i = first; i < handlers.Length; i++)
                {
                    var h = handlers[i];
                    if (!Within(source, h.TryStart, h.TryEnd)) continue;
                    var unwind = new Frame([.. state.Locals], []);
                    if (mayBorrow) unwind.EndDictionaryLoans();
                    if (h.HandlerType == ExceptionHandlerType.Finally)
                    {
                        pending.Enqueue((h.HandlerStart, null, unwind));
                        return;
                    }
                    unwind.Stack.Add(new Value(TemporaryOrigin.Alias, "caught exception"));
                    // A type filter can be replaced by a direct catch.
                    if (h.FilterStart != null) pending.Enqueue((h.FilterStart, null, unwind.Copy()));
                    pending.Enqueue((h.HandlerStart, null, unwind));
                    if (h.HandlerType == ExceptionHandlerType.Catch &&
                        h.CatchType.FullName is "System.Exception" or "System.Object" && FromCore(h.CatchType))
                        return;
                }
            }
            if (MayThrow(op)) Unwind(frame);
            void Follow(Op? target, Frame state)
            {
                if (target == null || !region.Contains(target))
                    throw Unknown(method, op, "control flow outside the checked body");
                // A call can change what a local holds and then throw.
                if (nested != null && op.OpCode.FlowControl is not (FlowControl.Branch or FlowControl.Cond_Branch) &&
                    Range(op, target).Any(i => i.OpCode.FlowControl == FlowControl.Call))
                    Unwind(state);
                pending.Enqueue((target, exit, state));
            }
            // To the next finally on the way out, or to where the leave goes.
            void Leave(Exit way)
            {
                if (stack.Count != 0) throw Unknown(method, op, "a nonempty exit stack");
                var finals = Finals(cleanups ?? [], way.Leave);
                if (way.Started < finals.Length)
                {
                    pending.Enqueue((finals[way.Started].HandlerStart, way with { Started = way.Started + 1 }, frame));
                    return;
                }
                var end = (Op)way.Leave.Operand;
                if (region.Contains(end)) pending.Enqueue((end, way.Outer, frame));
                else if (way.Outer != null) throw Unknown(method, op, "a leave out of a finally block");
                else returned = default(Value);
            }
            Value Pop()
            {
                if (stack.Count == 0) throw Unknown(method, op, "an unsupported stack shape");
                var value = stack[^1];
                stack.RemoveAt(stack.Count - 1);
                return value;
            }
            Value Fresh() => new(TemporaryOrigin.Allocation, $"allocation at {method.Name} IL_{op.Offset:x4}");
            // Other code can now store any object in the array.
            Value Share(Value value)
            {
                if (!IsFormatArray(value)) return value;
                if (!formats.Change()) throw Unknown(method, op, "an array of format values that is used elsewhere");
                return value with { Receiver = TemporaryReceiver.Unknown };
            }
            Value[] Inputs(MethodReference call, bool construct = false)
            {
                var inputs = new Value[call.Parameters.Count + (call.HasThis ? 1 : 0)];
                for (int i = inputs.Length - 1; i >= (construct ? 1 : 0); --i) inputs[i] = Share(Pop());
                if (construct) inputs[0] = Fresh();
                return inputs;
            }
            void Store(Value value, string target, Value receiver = default)
            {
                if (!TemporaryFlow.CanStore(receiver.Origin, value.Origin))
                    throw new Refusal(method, op, "ZERO035", $"'{value.Source}' can outlive its temporary scope through {target}. Keep it local or copy it to longer-lived storage.{afterThrow}");
            }
            if (mayBorrow && op.OpCode.Code is Code.Call or Code.Callvirt or Code.Newobj &&
                op.Operand is MethodReference invoked && !NullRefTest(invoked))
                frame.EndDictionaryLoans();
            // Any other method is checked with its null instead: it can keep
            // an argument without using the null. So is a call that gets a
            // temporary value.
            if (Object(op) is >= 0 and var below && below < stack.Count && stack[^(below + 1)].Truth == Truth.Null &&
                (library || op.Operand is not MethodReference used || FromCore(used.DeclaringType) ||
                    used.DeclaringType.Scope is AssemblyNameReference { Name: "BflatLib" }) &&
                stack.TakeLast(below).All(v => v.Origin == TemporaryOrigin.Outside))
            {
                // This throws, but the code after it still counts: on UEFI
                // the program goes on.
                for (int i = 0; i <= below; i++) Pop();
                // A field, an element or an item is as old as the null. What
                // another method gives can be new, unless it's a number.
                if (op.Operand is not MethodReference read || op.OpCode.Code != Code.Callvirt || read.Name == "get_Item")
                    stack.Add(default);
                else if (read.ReturnType.MetadataType != MetadataType.Void)
                    stack.Add(Fresh().Read(CollectionScalar(ResultType(read))));
                Follow(op.Next, frame);
                continue;
            }
            int local = Local(op);
            void CheckRead(Op load)
            {
                int index = Local(load);
                if (index == scope && scope >= 0) throw Unknown(method, load, "a scope copy");
                if (index >= 0 && canReopen && !frame.Locals[index].Written)
                    readBeforeWrite.TryAdd(index, (load, afterThrow));
            }

            void Assign(int local, Value source)
            {
                if (local == scope) throw Unknown(method, op, "scope replacement");
                if (source.Origin != TemporaryOrigin.Outside)
                {
                    if (method.DebugInformation.TryGetName(method.Body.Variables[local], out var name))
                        source = source with { Source = name };
                    // Check outside uses and address aliases once per slot.
                    if (scope >= 0 && temporaryWrites.TryAdd(local, source.Source))
                    {
                        var read = ReadAfterScope(method, body, region, local, opening, out bool reopens);
                        if (reopens) kept.Add(local);
                        if (read != null)
                            throw new Refusal(method, read, "ZERO035",
                                $"'{source.Source}' may be used after disposal. Use it before closing the scope.");
                        if (method.Body.Instructions.Any(i => Local(i) == local &&
                            (i.OpCode.Code is Code.Ldloca or Code.Ldloca_S) && !LookupOutput(i) && !IsTrySendOut(i) &&
                            !StreamOutputs(i, region, targets) && (library || ListStep(i, region, targets) == null) &&
                            !IsOuterListStep(method, i, region) &&
                            !ProcessAddress(i, region, targets) && !TensorAddress(i, region, targets) &&
                            BigIntegerRead(i, region, targets) == null && JsonRead(i, region, targets, contracts) == null &&
                            EventProperty(i, region, targets, contracts) == null &&
                            ReaderInitialization(i, region, targets, contracts) == null && !TextLocal(method, i, region)))
                            throw Unknown(method, op, "an address-taken temporary local");
                    }
                }
                if (addressed.Contains(local)) source = source with { Truth = Truth.Unknown };
                frame.Locals[local] = new Slot(source, true);
                // A combined out call can also fail after updating its slot.
                if (op.OpCode.Code is Code.Ldloca or Code.Ldloca_S or Code.Call or Code.Callvirt)
                    Unwind(frame);
            }
            switch (op.OpCode.Code)
            {
                case Code.Nop: case Code.Tail: break;
                // Atomizing a name or replacing the default writer settings
                // leaves the parameter's lifetime and receiver unchanged.
                case Code.Starg_S or Code.Starg when library && method.DeclaringType.FullName is XR or XW &&
                    op.Operand is ParameterDefinition parameter:
                    var old = args[parameter.Index + (method.HasThis ? 1 : 0)];
                    var replacement = Pop();
                    if (old.Origin != replacement.Origin || old.Receiver != replacement.Receiver)
                        throw Unknown(method, op, "an XML argument with a different lifetime");
                    break;
                case Code.Starg_S or Code.Starg when library && op.Operand is ParameterDefinition argument &&
                    CollectionScalar(argument.ParameterType) && Pop().Origin == TemporaryOrigin.Outside:
                    break;
                case Code.Throw when library && !targets.Contains(op) &&
                    (op.Previous.OpCode.Code == Code.Call && op.Previous.Operand is MethodDefinition { FullName: WrongKind } ||
                     op.Previous.OpCode.Code == Code.Newobj && op.Previous.Operand is MethodReference error &&
                     LibraryException(error)):
                    continue;
                case Code.Ldsflda or Code.Localloc when ByteSpanLiteral(op, region, targets, out var after):
                    if (op.OpCode.Code == Code.Localloc) Pop();
                    stack.Add(default);
                    Follow(after, frame);
                    continue;
                case Code.Ldtoken when PrimitiveArrayData(op, region, targets, contracts):
                    // InitializeArray consumes the duplicate, leaving the original array.
                    Pop();
                    Follow(op.Next.Next, frame);
                    continue;
                case Code.Br_S: case Code.Br:
                    Follow((Op)op.Operand, frame);
                    continue;
                case Code.Switch:
                    Pop();
                    foreach (Op arm in ((Op[])op.Operand).Distinct()) Follow(arm, frame.Copy());
                    break;
                case Code.Brtrue: case Code.Brtrue_S: case Code.Brfalse: case Code.Brfalse_S:
                    if (stack.Count > 0 && (library ? stack[^1].Receiver == TemporaryReceiver.Null
                        : stack[^1].Truth != Truth.Unknown))
                    {
                        bool jumps = Pop().Truth == Truth.True == op.OpCode.Code is Code.Brtrue or Code.Brtrue_S;
                        Follow(jumps ? (Op)op.Operand : op.Next, frame);
                        continue;
                    }
                    Pop();
                    Follow((Op)op.Operand, frame.Copy());
                    break;
                case >= Code.Beq_S and <= Code.Blt_Un_S:
                case >= Code.Beq and <= Code.Blt_Un:
                    Pop(); Pop();
                    Follow((Op)op.Operand, frame.Copy());
                    break;
                case Code.Leave or Code.Leave_S when scope >= 0 || nested != null:
                    Leave(new Exit(op, 0, exit));
                    continue;
                case Code.Endfinally when exit != null:
                    Leave(exit);
                    continue;
                // Reached by an exception, which goes on to the next handler
                // with what this one stored.
                case Code.Endfinally when nested != null:
                    Unwind(frame);
                    continue;
                case Code.Rethrow when scope >= 0:
                    threw = true;
                    continue;
                case Code.Endfilter when scope >= 0 && nested != null &&
                    nested.FirstOrDefault(h => h.FilterStart != null &&
                        Within(op, h.FilterStart, h.HandlerStart)) is { } filter:
                    Pop();
                    Unwind(frame, filter);
                    stack.Add(new Value(TemporaryOrigin.Alias, "caught exception"));
                    Follow(filter.HandlerStart, frame);
                    continue;
                case Code.Ldarg_0: case Code.Ldarg_1: case Code.Ldarg_2: case Code.Ldarg_3:
                case Code.Ldarg_S: case Code.Ldarg:
                    int arg = op.Operand is ParameterDefinition p ? p.Index + (method.HasThis ? 1 : 0)
                        : op.OpCode.Code - Code.Ldarg_0;
                    var loadedArg = args.ElementAtOrDefault(arg);
                    if (!library && LoadedParameter(method, op)?.ParameterType.FullName == "System.String[]")
                        loadedArg = loadedArg with { Receiver = TemporaryReceiver.StringArray };
                    if (!library && LoadedParameter(method, op)?.ParameterType.MetadataType == MetadataType.String)
                        loadedArg = loadedArg with { Receiver = TemporaryReceiver.StringKey };
                    // A null argument is null in the helper too, unless that
                    // stores something else in the parameter.
                    if (loadedArg.Truth != Truth.Null || method.Body.Instructions.Any(i => i.Operand is ParameterDefinition set &&
                        set == LoadedParameter(method, op) && i.OpCode.Code is Code.Starg or Code.Starg_S or Code.Ldarga or Code.Ldarga_S))
                        loadedArg = loadedArg with { Truth = Truth.Unknown };
                    stack.Add(work != null && LoadedParameter(method, op) == work
                        ? new Value(TemporaryOrigin.Outside, null, TemporaryReceiver.WorkArena)
                        : loadedArg);
                    break;
                case Code.Ldsfld when !library && CachedAction(method, op, region, targets) is { } action:
                    stack.Add(new Value(TemporaryOrigin.Outside, null,
                        Function: new Callback(action, TemporaryOrigin.Outside)));
                    Follow((Op)op.Next.Next.Operand, frame);
                    continue;
                case Code.Ldsfld when FunctionConstructor(op) is { } singleton &&
                    FSharpInvoke(singleton) is { } invoke:
                    stack.Add(new Value(TemporaryOrigin.Outside, null,
                        Function: new Callback(invoke, TemporaryOrigin.Outside)));
                    break;
                case Code.Ldtoken when contracts != null &&
                    LocalXmlSerializer(method, op, region, targets, contracts) is { } serializer:
                    stack.Add(Fresh() with { Receiver = TemporaryReceiver.XmlSerializer });
                    if (mayBorrow) frame.EndDictionaryLoans();
                    Follow(serializer.Next, frame);
                    continue;
                case Code.Ldsfld when contracts != null && op.Operand is FieldReference
                    { FullName: "System.Net.IPAddress System.Net.IPAddress::Loopback",
                      DeclaringType.Scope: AssemblyNameReference { Name: "BflatLib" } } && contracts.Value.Contains(NewEndpoint):
                    stack.Add(new Value(TemporaryOrigin.Outside, null, TemporaryReceiver.IPAddress));
                    break;
                case Code.Ldstr when !library:
                    stack.Add(new Value(TemporaryOrigin.Outside, null, TemporaryReceiver.StringKey));
                    break;
                case Code.Ldtoken when IsCharData(op):
                case Code.Ldstr: case Code.Ldsfld:
                case Code.Ldc_I4_M1: case >= Code.Ldc_I4_0 and <= Code.Ldc_R8:
                    stack.Add(default);
                    break;
                case Code.Ldnull:
                    stack.Add(new Value(TemporaryOrigin.Outside, null,
                        library ? TemporaryReceiver.Null : TemporaryReceiver.Constant,
                        Truth: library ? Truth.Unknown : Truth.Null));
                    break;
                case Code.Ldloc: case Code.Ldloc_S: case Code.Ldloc_0: case Code.Ldloc_1:
                case Code.Ldloc_2: case Code.Ldloc_3:
                    CheckRead(op);
                    var loaded = frame.Locals[local].Value;
                    if (!library && method.Body.Variables[local].VariableType.MetadataType == MetadataType.String)
                        loaded = loaded with { Receiver = TemporaryReceiver.StringKey };
                    stack.Add(loaded);
                    break;
                case Code.Stloc: case Code.Stloc_S: case Code.Stloc_0: case Code.Stloc_1:
                case Code.Stloc_2: case Code.Stloc_3:
                    if (KeptDelegate(op) is { } store)
                    {
                        Follow(store, frame);
                        continue;
                    }
                    Assign(local, Pop());
                    break;
                // Only borrow from the very scope whose disposal we check.
                // Its arena can feed builders and synchronous helpers, but
                // the handle itself must never escape this round.
                case Code.Ldloca or Code.Ldloca_S when ScopeArena(op, scope, region, targets):
                    stack.Add(new Value(TemporaryOrigin.Alias, "scope.Arena", TemporaryReceiver.WorkArena));
                    Follow(op.Next.Next, frame);
                    continue;
                case Code.Ldarga: case Code.Ldarga_S:
                case Code.Ldloca: case Code.Ldloca_S:
                    // printf's unused arena argument.
                    if (!library && IsPrintfArena((op.Operand as VariableDefinition)?.VariableType) &&
                        region.Contains(op.Next) && !targets.Contains(op.Next) &&
                        op.Next is { OpCode.Code: Code.Initobj, Operand: TypeReference empty } && IsPrintfArena(empty))
                    {
                        Assign(local, default);
                        Follow(op.Next.Next, frame);
                        continue;
                    }
                    if (!library && NewOptional(op, region, targets) is { } filled)
                    {
                        var load = op.Next;
                        Value held = default;
                        if (Local(load) >= 0)
                        {
                            CheckRead(load);
                            held = frame.Locals[Local(load)].Value;
                        }
                        else if (LoadedParameter(method, load) is { } given)
                            held = args.ElementAtOrDefault(given.Index + (method.HasThis ? 1 : 0));
                        Assign(local, InOptional(held));
                        Follow(filled.Next, frame);
                        continue;
                    }
                    if (contracts != null && DefaultRequestToken(op, region, targets))
                    {
                        Assign(local, default);
                        Follow(op.Next.Next, frame);
                        continue;
                    }
                    // The two-argument parser reads the string synchronously.
                    // Consume the direct out local with the call so no address
                    // escapes and only the integer and success flag survive.
                    if (!library && contracts != null && op.Operand is VariableDefinition
                        { VariableType.MetadataType: MetadataType.Int32 } && region.Contains(op.Next) &&
                        !targets.Contains(op.Next) && op.Next is { OpCode.Code: Code.Call,
                            Operand: MethodReference parse } && IsIntParse(parse))
                    {
                        if (!contracts.Value.Contains(CheckedCore))
                            throw Unknown(method, op, "Int32.TryParse with an unverified core library");
                        Pop(); // text
                        Assign(local, default);
                        if (mayBorrow) frame.EndDictionaryLoans();
                        stack.Add(default);
                        Follow(op.Next.Next, frame);
                        continue;
                    }
                    if (contracts != null && op.Operand is VariableDefinition
                        { VariableType.MetadataType: MetadataType.Int32 } && region.Contains(op.Next) &&
                        !targets.Contains(op.Next) && op.Next is { OpCode.Code: Code.Call or Code.Callvirt,
                            Operand: MethodReference { HasThis: true, FullName: ImportPublicKey,
                                DeclaringType.Scope: AssemblyNameReference { Name: "BflatLib" } } })
                    {
                        Pop(); // encoded key
                        if (!Pop().Is(TemporaryReceiver.Rsa) || !contracts.Value.Contains(ImportPublicKey))
                            throw Unknown(method, op, "ImportSubjectPublicKeyInfo on an unverified RSA object");
                        Assign(local, default); // bytesRead
                        if (mayBorrow) frame.EndDictionaryLoans();
                        Follow(op.Next.Next, frame);
                        continue;
                    }
                    if (contracts != null && ChannelReceive(op, region, targets, contracts))
                    {
                        Pop(); // the channel
                        Assign(local, default);
                        if (mayBorrow) frame.EndDictionaryLoans();
                        stack.Add(default); // success
                        Follow(op.Next.Next, frame);
                        continue;
                    }
                    if (contracts != null && StreamOutputs(op, region, targets) && contracts.Value.Contains(TryOpenStream))
                    {
                        Pop(); Pop(); Pop(); // access, mode, path
                        Assign(local, Fresh() with { Receiver = TemporaryReceiver.Stream });
                        Assign(Local(op.Next), default);
                        if (mayBorrow) frame.EndDictionaryLoans();
                        stack.Add(default);
                        Follow(op.Next.Next.Next.Next, frame);
                        continue;
                    }
                    if (contracts != null && PipeCreation(op, region, targets) is { } pipe &&
                        contracts.Value.Contains(MakePipe))
                    {
                        var end = Fresh() with { Receiver = TemporaryReceiver.Process };
                        Assign(local, end);
                        Assign(Local(op.Next), end);
                        if (mayBorrow) frame.EndDictionaryLoans();
                        Follow(pipe.Next, frame);
                        continue;
                    }
                    if (contracts != null && LineRead(op, region, targets) &&
                        frame.Locals[local].Value.Is(TemporaryReceiver.Process) &&
                        op.Next.Operand is MethodReference getter && contracts.Value.Contains(getter.FullName))
                    {
                        CheckRead(op);
                        stack.Add(Fresh().Read(CollectionScalar(getter.ReturnType)));
                        if (mayBorrow) frame.EndDictionaryLoans();
                        Follow(op.Next.Next, frame);
                        continue;
                    }
                    if (contracts != null && local >= 0 && TextLocal(method, op, region))
                    {
                        CheckRead(op);
                        var text = frame.Locals[local].Value;
                        if (!text.Is(TemporaryReceiver.StrBuilder) && !text.Is(TemporaryReceiver.FormatHandler) &&
                            !text.Is(TemporaryReceiver.AppendHandler))
                            throw Unknown(method, op, "a builder from outside the scope");
                        stack.Add(text);
                        break;
                    }
                    if (contracts != null && op.Operand is VariableDefinition
                        { VariableType: { FullName: "Hex", Scope.Name: "BflatLib" } } &&
                        region.Contains(op.Next) && !targets.Contains(op.Next) &&
                        op.Next is { OpCode.Code: Code.Call, Operand: MethodReference
                            { FullName: LowerHex, DeclaringType.Scope.Name: "BflatLib" } } &&
                        contracts.Value.Contains(LowerHex))
                    {
                        CheckRead(op);
                        stack.Add(default);
                        break;
                    }
                    if (contracts != null && TensorRead(op, region, targets, out bool scalarResult) is { } tensor &&
                        contracts.Value.Contains(CheckedCore))
                    {
                        for (var load = op; load != tensor; load = load.Next) CheckRead(load);
                        if (mayBorrow) frame.EndDictionaryLoans();
                        if (((MethodReference)tensor.Operand).ReturnType.MetadataType != MetadataType.Void)
                            stack.Add(Fresh().Read(scalarResult));
                        Follow(tensor.Next, frame);
                        continue;
                    }
                    if (contracts != null && PollCancellation(op, region, targets, contracts))
                    {
                        if (mayBorrow) frame.EndDictionaryLoans();
                        stack.Add(default);
                        Follow(op.Next.Next, frame);
                        continue;
                    }
                    if (!library && ListStep(op, region, targets) is { } step)
                    {
                        CheckRead(op);
                        if (mayBorrow) frame.EndDictionaryLoans();
                        var called = (MethodReference)step.Operand;
                        // An item has the list's lifetime, as from words[i].
                        if (called.Name == "get_Current")
                            stack.Add(frame.Locals[local].Value.Read(CollectionScalar(
                                ((GenericInstanceType)called.DeclaringType).GenericArguments[0])));
                        else if (called.Name == "MoveNext") stack.Add(default);
                        Follow(step.Next, frame);
                        continue;
                    }
                    if (!library && DateRead(op, region, targets) is { } date)
                    {
                        CheckRead(op);
                        for (var load = op.Next; load != date; load = load.Next)
                        {
                            if (load.OpCode.Code is Code.Ldloca or Code.Ldloca_S)
                                Assign(Local(load), default); // TimeOnly.Add writes wrappedDays
                            else CheckRead(load);
                        }
                        if (mayBorrow) frame.EndDictionaryLoans();
                        stack.Add(default);
                        Follow(date.Next, frame);
                        continue;
                    }
                    if (!library && FormatText(method, op, region, targets) is { } formatted)
                    {
                        // Include the format and provider locals in loop lifetime checks.
                        for (var load = op; load != formatted; load = load.Next) CheckRead(load);
                        if (mayBorrow) frame.EndDictionaryLoans();
                        stack.Add(Fresh().Read());
                        Follow(formatted.Next, frame);
                        continue;
                    }
                    if (opening != null && contracts != null && op.Operand is ParameterDefinition
                        { ParameterType: { FullName: "Regex", Scope.Name: "BflatLib" } })
                    {
                        var replace = RegexReplacement(method, opening, scope, op, region, targets, contracts)
                            ?? throw Unknown(method, op, "a Regex call (pass scope.Arena or the arena parameter from Temporary.Open to Regex.Replace with text)");
                        if (mayBorrow) frame.EndDictionaryLoans();
                        stack.Add(Fresh().Read());
                        Follow(replace.Next, frame);
                        continue;
                    }
                    if (library && local >= 0 && IsSpanCopy(op, region, targets))
                    {
                        // The address is consumed by CopyTo, which copies
                        // bytes without passing on a reference to the span.
                        stack.Add(frame.Locals[local].Value.Read());
                        break;
                    }
                    if (contracts != null && WriterSetting(op, region, targets, contracts) is { } setting)
                    {
                        Follow(setting.Next, frame);
                        continue;
                    }
                    if (ReaderInitialization(op, region, targets, contracts) is { } createReader)
                    {
                        CheckRead(op.Next);
                        Assign(Local(createReader.Previous), default);
                        Assign(local, Fresh() with { Receiver = TemporaryReceiver.JsonReader });
                        if (mayBorrow) frame.EndDictionaryLoans();
                        Follow(createReader.Next, frame);
                        continue;
                    }
                    if (DefaultJsonOptions(op, region, targets) || DefaultNodeOptions(op, region, targets))
                    {
                        Assign(local, default);
                        Follow(op.Next.Next, frame);
                        continue;
                    }
                    if (!library && IsPositionRead(op, region, targets))
                    {
                        CheckRead(op);
                        stack.Add(default);
                        Follow(op.Next.Next, frame);
                        continue;
                    }
                    if (library && JsonLibraryRead(op, region, targets) is { } accessor)
                    {
                        if (accessor.HasParameters) Pop(); // TryGetInt32 receiver
                        stack.Add(Fresh().Read(CollectionScalar(accessor.ReturnType)));
                        Follow(op.Next.Next, frame);
                        continue;
                    }
                    if ((BigIntegerRead(op, region, targets) ?? JsonRead(op, region, targets, contracts) ??
                        EventProperty(op, region, targets, contracts)) is { } read)
                    {
                        CheckRead(op);
                        if (read != op.Next) CheckRead(op.Next);
                        var operation = (MethodReference)read.Operand;
                        if (operation.DeclaringType.FullName == JsonReader &&
                            (local < 0 || !frame.Locals[local].Value.Is(TemporaryReceiver.JsonReader)))
                            throw Unknown(method, read, "a JSON reader from outside the scope");
                        if (operation.FullName == WriteElement)
                        {
                            int output = Local(op.Next);
                            if (output < 0 || !frame.Locals[output].Value.Is(TemporaryReceiver.JsonWriter))
                                throw Unknown(method, read, "JsonElement.WriteTo with a nonlocal writer");
                        }
                        // Properties, enumerators and elements all carry a
                        // document reference. Even a lasting input can produce
                        // temporary text or bytes. Only scalar results may leave.
                        if (operation.ReturnType.MetadataType != MetadataType.Void)
                            stack.Add(Fresh().Read(CollectionScalar(operation.ReturnType) || operation.FullName is ValueKind or TokenType));
                        Follow(read.Next, frame);
                        continue;
                    }
                    if (op.Operand is ParameterDefinition addressedParameter)
                    {
                        string expression = op.Next?.Operand is MethodReference member
                            ? $"{addressedParameter.Name}.{member.Name}(...)" : $"a reference to parameter '{addressedParameter.Name}'";
                        throw Unknown(method, op, expression);
                    }
                    if (local < 0) throw Unknown(method, op, "an argument address");
                    // Consume the out address and call together. No other
                    // instruction may receive the address of the bool.
                    if (op.Next is { OpCode.Code: Code.Call, Operand: MethodReference add } nextCall &&
                        region.Contains(nextCall) && !targets.Contains(nextCall) &&
                        SlotCall(add, "GetValueRefOrAddDefault") &&
                        method.Body.Variables[local].VariableType.MetadataType == MetadataType.Boolean)
                    {
                        frame.EndDictionaryLoans();
                        Pop(); // alternate key
                        stack.Add(DictionarySlot(Pop(), method, op));
                        Assign(local, default);
                        Follow(nextCall.Next, frame);
                        continue;
                    }
                    if (LookupOutput(op))
                    {
                        var lookup = (MethodReference)op.Next.Operand;
                        if (lookup.FullName == TimedConnect) Pop(); // millisecondsTimeout
                        var key = Pop();
                        var lookupOwner = Pop();
                        if (SocketOutput(lookup))
                        {
                            if (lookupOwner.Receiver != TemporaryReceiver.Socket || key.Receiver != TemporaryReceiver.Endpoint ||
                                contracts == null || !contracts.Value.Contains(lookup.FullName))
                                throw Unknown(method, op, "TryConnect on an unverified socket or endpoint");
                            Assign(local, default);
                        }
                        else if (TlsOutput(lookup))
                        {
                            if (contracts == null || !contracts.Value.Contains(TlsAuthenticate) ||
                                !lookupOwner.Is(TemporaryReceiver.Tls) || !key.Is(TemporaryReceiver.TlsOptions) ||
                                method.Body.Variables[local].VariableType.MetadataType != MetadataType.String)
                                throw Unknown(method, op, "TryAuthenticateAsClient with unverified stream or options");
                            Assign(local, Fresh().Read()); // error text belongs to the scope
                        }
                        else if (StringCacheRead(lookup, lookup: true))
                        {
                            if (contracts == null || !contracts.Value.Contains(CachePackage) ||
                                lookupOwner.Receiver != TemporaryReceiver.CheckedStringCache ||
                                method.Body.Variables[local].VariableType.MetadataType != MetadataType.String)
                                throw Unknown(method, op, "a cache read without CheckedStrings");
                            Assign(local, Fresh().Read());
                        }
                        else if (CacheLookup(lookup))
                        {
                            if (contracts == null || !contracts.Value.Contains(CachePackage) ||
                                !lookupOwner.Is(TemporaryReceiver.MemoryCache) || key.Receiver != TemporaryReceiver.StringKey ||
                                method.Body.Variables[local].VariableType.MetadataType != MetadataType.Int32)
                                throw Unknown(method, op, "lookup on an unverified cache or key");
                            Assign(local, default);
                        }
                        else if (IsHeaderLookup(lookup))
                        {
                            if (!lookupOwner.Is(TemporaryReceiver.Http) ||
                                contracts == null || !contracts.Value.Contains(HttpAssembly))
                                throw Unknown(method, op, "lookup on unverified HTTP headers");
                            Assign(local, lookupOwner.Read() with { Receiver = TemporaryReceiver.HttpValues });
                        }
                        else
                        {
                            if (!lookupOwner.Is(TemporaryReceiver.Dictionary))
                                throw Unknown(method, op, "lookup on an unverified dictionary");
                            Assign(local, DictionaryValue(lookup, lookupOwner));
                        }
                        stack.Add(default); // found
                        Follow(op.Next.Next, frame);
                        continue;
                    }
                    var addressType = method.Body.Variables[local].VariableType;
                    if (local != scope && !IsTrySendOut(op) && addressType.FullName != Builder && !IsOutputHandler(addressType))
                        throw Unknown(method, op, "a local address");
                    stack.Add(default);
                    break;
                case Code.Ldobj when !library && op.Operand is TypeReference
                    { FullName: "StrBuilder", Scope.Name: "BflatLib" }:
                    var loadedBuilder = Pop();
                    if (!loadedBuilder.Is(TemporaryReceiver.StrBuilder))
                        throw Unknown(method, op, "an unverified builder reference");
                    stack.Add(loadedBuilder);
                    break;
                case Code.Ldind_I4:
                case Code.Ldobj when op.Operand is TypeReference { MetadataType: MetadataType.Int32 }:
                    if (Pop().Receiver != TemporaryReceiver.DictionarySlot)
                        throw Unknown(method, op, "a read through an unverified or stale value reference");
                    stack.Add(default);
                    break;
                case Code.Stind_I4:
                case Code.Stobj when op.Operand is TypeReference { MetadataType: MetadataType.Int32 }:
                    if (Pop().Origin != TemporaryOrigin.Outside || Pop().Receiver != TemporaryReceiver.DictionarySlot)
                        throw Unknown(method, op, "a write through an unverified or stale value reference");
                    break;
                case Code.Ldfld: case Code.Ldflda:
                    bool scalar = op.OpCode.Code == Code.Ldfld &&
                        ((FieldReference)op.Operand).FieldType.MetadataType is >= MetadataType.Boolean and <= MetadataType.Double;
                    var owner = Pop();
                    // Recover the constructor's guarantee only for the
                    // readonly field of a verified local reader.
                    if (library && op.OpCode.Code == Code.Ldfld && owner.Is(TemporaryReceiver.StreamReader) &&
                        op.Operand is FieldDefinition { IsInitOnly: true, DeclaringType.FullName: ReaderType,
                            FieldType.FullName: StreamType, Name: "_stream" })
                        stack.Add(owner with { Receiver = TemporaryReceiver.Stream });
                    else if (library && op.OpCode.Code == Code.Ldfld && owner.Is(TemporaryReceiver.JsonWriter) &&
                        op.Operand is FieldDefinition { DeclaringType.FullName: Writer, Name: "_stream" })
                        stack.Add(new Value(TemporaryOrigin.Outside, null, TemporaryReceiver.Null));
                    else if (library && op.OpCode.Code == Code.Ldfld && owner.Is(TemporaryReceiver.JsonWriter) &&
                        op.Operand is FieldDefinition { DeclaringType.FullName: Writer, Name: "_output" })
                        stack.Add(owner with { Receiver = TemporaryReceiver.ByteBuffer });
                    // Stores to such a field are checked, below.
                    else if (!library && op.OpCode.Code == Code.Ldfld && owner.IsAllocation &&
                        IsPrintfSink(((FieldReference)op.Operand).FieldType))
                        stack.Add(owner.Read() with { Receiver = TemporaryReceiver.PrintfSink });
                    else if (!library && op.OpCode.Code == Code.Ldfld && HoldsPrinter(owner, (FieldReference)op.Operand))
                        stack.Add(owner.Read() with { Receiver = TemporaryReceiver.Printer });
                    else
                        stack.Add(op.OpCode.Code == Code.Ldflda && !library ? owner.Read().ToAddress() : owner.Read(scalar));
                    break;
                case Code.Dup:
                    var copy = Pop();
                    stack.Add(copy);
                    stack.Add(copy);
                    break;
                case Code.Pop: Pop(); break;
                // Keep ldftn and the delegate constructor indivisible. A
                // function pointer cannot otherwise travel through the stack.
                case Code.Ldftn when op.Operand is MethodDefinition targetMethod &&
                    op.Next is { } create && region.Contains(create) && !targets.Contains(create) &&
                    create.OpCode.Code == Code.Newobj && create.Operand is MethodReference delegateCtor &&
                    BindsDelegate(delegateCtor, targetMethod):
                    var bound = Pop();
                    stack.Add(Fresh() with { Function = new Callback(targetMethod, bound.Origin) });
                    Follow(create.Next, frame);
                    continue;
                // F# reads the view returned by FilteredUpdate even when
                // the binding is discarded. Keep it local to the round.
                case Code.Ldobj when contracts != null && FilteredView(op, region, targets) &&
                    contracts.Value.Contains(CheckedCore):
                    Pop();
                    stack.Add(Fresh().Read());
                    break;
                // On unwind, a scope's cleanup ticket copies the escaping
                // error before disposal. Only accept a direct core throw.
                case Code.Newobj when op.Operand is MethodReference exception &&
                    (scope >= 0 || scopedHelper) && SimpleException(exception) &&
                    exception.DeclaringType.Scope is AssemblyNameReference { Name: "System.Private.CoreLib" } &&
                    op.Next is { OpCode.Code: Code.Throw } raise && region.Contains(raise) && !targets.Contains(raise):
                    if (exception.HasParameters) Pop();
                    threw = true;
                    continue;
                case Code.Newobj when op.Operand is MethodReference span && ByteArraySpan(span):
                    stack.Add(Pop().Read());
                    break;
                case Code.Newobj when op.Operand is MethodReference text && IsTextValueConstructor(text):
                    for (int i = 0; i < text.Parameters.Count; i++) Pop();
                    stack.Add(default);
                    break;
                case Code.Newobj when op.Operand is MethodReference ctorSse &&
                    ctorSse.DeclaringType.Scope is AssemblyNameReference { Name: HttpAssembly } &&
                    ctorSse.FullName == NewEvents && contracts != null && contracts.Value.Contains(HttpAssembly):
                    if (Pop().Receiver != TemporaryReceiver.StreamingReply)
                        throw Unknown(method, op, "an event reader without a local streaming reply");
                    stack.Add(Fresh());
                    break;
                case Code.Newobj when contracts != null && LocalCache(op, region, targets, contracts):
                    stack.Add(Fresh() with { Receiver = TemporaryReceiver.MemoryCache });
                    Follow(op.Next.Next, frame);
                    continue;
                // The name may be the scope's, and the number an address of it. The package copies the name with the message.
                case Code.Newobj when op.Operand is MethodReference eventId && NewEventId(eventId, contracts):
                    var eventName = Pop();
                    var eventNumber = Pop();
                    stack.Add((eventName.Origin == TemporaryOrigin.Outside ? eventNumber : eventName).Read().From(eventNumber));
                    break;
                case Code.Newobj when op.Operand is MethodReference made && IsHttpValue(made):
                    stack.Add(NewHttpValue(method, op, made, Inputs(made, construct: true)));
                    break;
                case Code.Newobj when !library && op.Operand is MethodReference newFormat &&
                    IsPrintfFormat(newFormat.DeclaringType) && contracts!.Value.Contains(PrintfAssembly):
                    if (newFormat.Parameters.Count == 3)
                    {
                        if (Pop().Receiver != TemporaryReceiver.Constant)
                            throw Unknown(method, op, "a format with %A");
                        if (Pop().Receiver != TemporaryReceiver.FormatValues || !formats.Read())
                            throw Unknown(method, op, "an interpolated string with a value whose ToString can run the program's code");
                    }
                    Pop(); // the text
                    stack.Add(Fresh() with { Receiver = TemporaryReceiver.PrintfFormat });
                    break;
                case Code.Newobj:
                    var ctor = (MethodReference)op.Operand;
                    if (!ctor.HasThis || ctor.Name != ".ctor")
                        throw Unknown(method, op, "a nonstandard constructor");
                    // newobj consumes only explicit arguments. The implicit
                    // receiver is fresh even when all arguments came from outside.
                    var init = Inputs(ctor, construct: true);
                    if (!library && IsPrintfSink(ctor.DeclaringType))
                    {
                        stack.Add(NewPrintfSink(method, op, ctor, init));
                        break;
                    }
                    if (contracts != null && ctor is MethodDefinition printer && PrinterInvoke(printer, init) is { } print)
                    {
                        stack.Add(NewPrinter(method, op, printer, print, init, depth, contracts));
                        break;
                    }
                    if (contracts != null && ctor.FullName == NewThreadSource &&
                        ctor.DeclaringType.Scope is AssemblyNameReference { Name: "BflatLib" } &&
                        contracts.Value.Contains(NewThreadSource))
                    {
                        if (!ThreadSourceSteps(op, region, targets, threadSteps ??= []))
                            throw Unknown(method, op, "ThreadCompletionSource without a joined worker and result");
                        stack.Add(init[0]);
                        break;
                    }
                    if (contracts != null && ctor.DeclaringType.Scope.Name == "BflatLib" &&
                        ctor.DeclaringType.FullName == StrHandler && contracts.Value.Contains(ctor.FullName))
                    {
                        bool format = init[3].Receiver == TemporaryReceiver.WorkArena;
                        if ((!format && !init[3].Is(TemporaryReceiver.StrBuilder)) ||
                            !HandlerLifetime(method, op, region, targets, format ? BuildText : AppendHandler))
                            throw Unknown(method, op, "an unverified builder or arena for interpolation");
                        stack.Add(init[0] with { Receiver = format ?
                            TemporaryReceiver.FormatHandler : TemporaryReceiver.AppendHandler });
                        break;
                    }
                    // F# uses newobj with a zero-initialized options local.
                    if (contracts != null && ctor.DeclaringType.Scope.Name == "BflatLib" &&
                        ctor.FullName == ReaderCtor && LocalJsonOptions(ReaderOptions, method, op, region, targets, contracts) &&
                        contracts.Value.Contains(ReaderCtor))
                    {
                        stack.Add(init[0] with { Receiver = TemporaryReceiver.JsonReader });
                        break;
                    }
                    if (library && ctor is MethodDefinition { FullName: ElementCtor })
                    {
                        // Verified separately. A struct copy still borrows the document.
                        stack.Add(init[1].Read());
                        break;
                    }
                    if (library && LibraryException(ctor))
                    {
                        stack.Add(init[0]);
                        break;
                    }
                    if (contracts != null && ctor.DeclaringType.Namespace == LinqXml &&
                        TreeCall(method, op, ctor, init, region, targets, contracts) is { } tree)
                    {
                        stack.Add(tree);
                        break;
                    }
                    if (contracts != null && NodeConstructor(ctor, init[0], contracts) is { } node)
                    {
                        stack.Add(node);
                        break;
                    }
                    if (XmlConstructor(ctor, init, contracts) is { } xml)
                    {
                        stack.Add(xml);
                        break;
                    }
                    if (contracts != null && WriterConstructor(method, op, ctor, init, region, targets, contracts) is { } writer)
                    {
                        stack.Add(writer);
                        break;
                    }
                    if (contracts != null && ctor.DeclaringType is { Scope.Name: "BflatLib", FullName: StartInfo } &&
                        ProcessEntry(ctor) && contracts.Value.Contains(ctor.FullName) && ChildArguments(init[2]))
                    {
                        stack.Add(init[0] with { Receiver = TemporaryReceiver.Process });
                        break;
                    }
                    if (contracts != null && (ArrayConstructor(ctor, init[0]) ??
                        TensorConstructor(ctor, init[0])) is { } constructed && contracts.Value.Contains(CheckedCore))
                    {
                        stack.Add(constructed);
                        break;
                    }
                    if (!library && OptionalValue(ctor.DeclaringType))
                    {
                        stack.Add(InOptional(init[1]));
                        break;
                    }
                    if (!library && DateOperation(ctor))
                    {
                        stack.Add(default);
                        break;
                    }
                    if (contracts != null && ctor.DeclaringType.Scope.Name == "BflatLib" &&
                        ctor.FullName == NewHandler && contracts.Value.Contains(NewHandler) &&
                        init[1].Function is { Target: { IsStatic: true } requestBody } &&
                        op.Previous?.Previous?.Operand == requestBody)
                    {
                        // The normal async check also verifies the handler's body.
                        stack.Add(init[0] with { Receiver = TemporaryReceiver.AsyncHandler });
                        break;
                    }
                    if (contracts != null && ChannelConstructor(ctor, init, contracts))
                    {
                        stack.Add(init[0]);
                        break;
                    }
                    if (contracts != null && ctor.DeclaringType.Scope.Name == "BflatLib" &&
                        ctor.FullName == NewPeriodic && contracts.Value.Contains(NewPeriodic))
                    {
                        stack.Add(init[0] with { Receiver = TemporaryReceiver.PeriodicTimer });
                        break;
                    }
                    if (contracts != null && CompressionConstructor(ctor, init, contracts))
                    {
                        stack.Add(init[0] with { Receiver = TemporaryReceiver.Stream });
                        break;
                    }
                    if (contracts != null && ctor.DeclaringType.Scope.Name == "BflatLib" &&
                        ctor.FullName == NewFileInfo && contracts.Value.Contains(NewFileInfo))
                    {
                        stack.Add(init[0] with { Receiver = TemporaryReceiver.FileInfo });
                        break;
                    }
                    if (contracts != null && ctor.FullName == NewCipher &&
                        ctor.DeclaringType.Scope is AssemblyNameReference { Name: "BflatLib" } &&
                        contracts.Value.Contains(NewCipher))
                    {
                        stack.Add(init[0] with { Receiver = TemporaryReceiver.MessageCipher });
                        break;
                    }
                    if (contracts != null && CertificateConstructor(ctor, contracts) is var cert &&
                        cert != TemporaryReceiver.Unknown)
                    {
                        stack.Add(init[0] with { Receiver = cert });
                        break;
                    }
                    if (contracts != null && NetworkConstructor(ctor, init, contracts) is var network &&
                        network != TemporaryReceiver.Unknown)
                    {
                        stack.Add(init[0] with { Receiver = network });
                        break;
                    }
                    if (StreamConstructor(ctor, init, contracts) is { } stream)
                    {
                        stack.Add(stream);
                        break;
                    }
                    var receiver = CollectionConstructor(ctor);
                    if (receiver != TemporaryReceiver.Unknown)
                        init[0] = init[0] with { Receiver = receiver };
                    else if (BigIntegerConstructor(ctor))
                        init[0] = init[0].Read();
                    else if (!KnownConstructor(ctor))
                    {
                        if (ctor is not MethodDefinition localCtor || !localCtor.HasBody ||
                            localCtor.Body.HasExceptionHandlers || depth >= 12 ||
                            localCtor.DeclaringType.IsValueType || localCtor.DeclaringType.IsExplicitLayout ||
                            (localCtor.DeclaringType.BaseType?.FullName != "System.Object" &&
                             FSharpInvoke(localCtor) == null) ||
                            localCtor.DeclaringType.Methods.Any(m => m.Name is ".cctor" or "Finalize"))
                            throw Unknown(method, op, ctor.DeclaringType.Name + ".ctor");
                        Analyze(localCtor, localCtor.Body.Instructions.ToArray(), init, depth + 1, -1, contracts);
                        if (FSharpInvoke(localCtor) is { } function)
                            init[0] = init[0] with { Function = new Callback(function, TemporaryOrigin.Allocation, CapturedPrinters(localCtor, init)) };
                    }
                    stack.Add(init[0]);
                    break;
                case Code.Newarr when contracts != null &&
                    CompositeFormat(method, op, frame, region, targets, contracts) is { } composite:
                    for (var load = op.Next; load != composite; load = load.Next) CheckRead(load);
                    Pop(); // length
                    Pop(); // format string
                    var signature = ((MethodReference)composite.Operand).FullName;
                    if (signature == FormatInvariant && Pop().Receiver != TemporaryReceiver.InvariantCulture)
                        throw Unknown(method, composite, "String.Format with an unverified provider");
                    if (signature != PrintComposite) stack.Add(Fresh().Read());
                    if (mayBorrow) frame.EndDictionaryLoans();
                    Follow(composite.Next, frame);
                    continue;
                case Code.Newarr when !library && op.Operand is TypeReference { MetadataType: MetadataType.String }:
                    Pop();
                    stack.Add(Fresh() with { Receiver = TemporaryReceiver.StringArray });
                    break;
                case Code.Newarr when !library && op.Operand is TypeReference { MetadataType: MetadataType.Object }:
                    Pop();
                    stack.Add(Fresh() with { Receiver = TemporaryReceiver.FormatValues });
                    break;
                case Code.Newarr: Pop(); stack.Add(Fresh()); break;
                // F#'s isNull: the box is only tested. That of a null is null,
                // but a known false makes one that isn't.
                case Code.Box when !library && !targets.Contains(op.Next) &&
                    op.Next?.OpCode.Code is Code.Brtrue or Code.Brtrue_S or Code.Brfalse or Code.Brfalse_S:
                    var tested = Pop();
                    stack.Add(tested.Truth == Truth.Null ? tested : tested with { Truth = Truth.Unknown });
                    break;
                case Code.Box when !library && op.Operand is TypeReference boxed &&
                    PlainNumber(boxed):
                    Pop();
                    stack.Add(Fresh() with { Receiver = TemporaryReceiver.BoxedScalar });
                    break;
                case Code.Ldlen: Pop(); stack.Add(default); break;
                case Code.Conv_R4 when !library:
                case Code.Conv_I: case Code.Conv_I4: case Code.Conv_I8:
                case Code.Conv_U1: case Code.Conv_U: case Code.Conv_U4: case Code.Conv_U8:
                // F# isNull emits box on a reference type. Keep its lifetime.
                case Code.Box when op.Operand is TypeReference
                    { MetadataType: MetadataType.String } or TypeReference { FullName: JNode, Scope.Name: "BflatLib" }: break;
                case Code.Unbox_Any when !library && op.Operand is TypeReference { MetadataType: MetadataType.Int32 } &&
                    stack.Count > 0 && stack[^1].Receiver == TemporaryReceiver.ReflectedValue:
                    Pop(); stack.Add(default); break;
                // F# emits unbox.any for this reference cast too.
                case Code.Unbox_Any when !library && op.Operand is TypeDefinition { IsValueType: false, IsSealed: true } &&
                    op.Previous.Operand is MethodReference { FullName: InvokeConstructor, DeclaringType.Scope.Name: ReflectionApi } &&
                    !targets.Contains(op) && region.Contains(op.Previous): break;
                // Copy a numeric scalar out of its temporary box.
                case Code.Unbox_Any when !library && !targets.Contains(op) && region.Contains(op.Previous) &&
                    op.Previous.Operand is MethodReference { FullName: DbScalar, DeclaringType.Scope.Name: DataPackage } &&
                    op.Operand is TypeReference { MetadataType: MetadataType.Int32 or MetadataType.Int64 }:
                    Pop(); stack.Add(default); break;
                // F# emits unbox.any for a cast to these reference types.
                case Code.Unbox_Any when op.Operand is TypeReference
                    { Scope.Name: "BflatLib", FullName: Node or DomElement or JsonError }:
                case Code.Castclass: case Code.Isinst: break;
                case Code.Add: case Code.Sub: case Code.Mul: case Code.Div:
                case Code.And: case Code.Or: case Code.Xor:
                case Code.Shl: case Code.Shr: case Code.Shr_Un:
                case Code.Rem: case Code.Rem_Un: case Code.Div_Un:
                    var right = Pop();
                    var left = Pop();
                    stack.Add((left.Origin == TemporaryOrigin.Outside ? right : left).Read().From(left).From(right));
                    break;
                case Code.Ldelem_Ref: case Code.Ldelem_Any:
                    Pop(); // index
                    var array = Pop();
                    stack.Add(array.Read(op.Operand is TypeReference elementType && CollectionScalar(elementType))
                        with { Receiver = TemporaryFlow.Descriptor(array.Origin, array.Receiver) });
                    break;
                case Code.Ceq: case Code.Cgt_Un:
                    var second = Pop().Truth;
                    var first = Pop().Truth;
                    stack.Add(default(Value) with { Truth = Compare(op, first, second, targets.Contains(op)) });
                    break;
                case Code.Clt: case Code.Clt_Un: case Code.Cgt:
                case >= Code.Ldelem_I1 and <= Code.Ldelem_R8:
                    Pop(); Pop(); stack.Add(default);
                    break;
                case Code.Stfld: case Code.Stsfld:
                    var value = Share(Pop());
                    if (!library && IsPrintfSink(((FieldReference)op.Operand).FieldType) &&
                        value.Receiver != TemporaryReceiver.PrintfSink)
                        throw Unknown(method, op, "an unverified printf");
                    // Fill and Dispose can dispatch through this field.
                    // Its contents must satisfy the same condition as the
                    // argument at the call site, even through a helper.
                    if (library && op.Operand is FieldReference { DeclaringType.FullName: ReaderType, Name: "_stream" } &&
                        !value.Is(TemporaryReceiver.Stream))
                        throw Unknown(method, op, "an unverified stream stored in the reader");
                    // Flush dispatches only to the original local buffer.
                    // Dispose clears both fields. No path can set a stream.
                    if (library && op.Operand is FieldReference { DeclaringType.FullName: Writer, Name: "_output" or "_stream" } f &&
                        value.Receiver != TemporaryReceiver.Null &&
                        (f.Name == "_stream" || !value.Is(TemporaryReceiver.ByteBuffer)))
                        throw Unknown(method, op, "an unverified JSON output");
                    Store(value, $"field '{((FieldReference)op.Operand).Name.Split('@')[0]}'",
                        op.OpCode.Code == Code.Stfld ? Pop() : default);
                    break;
                case >= Code.Stelem_I and <= Code.Stelem_Ref:
                case Code.Stelem_Any:
                    // Inlined F# Array.init and Array.map store each callback
                    // result directly. Only a local array can retain it.
                    var item = Share(Pop());
                    Pop(); // index
                    var items = Pop();
                    if (!FormatItem(item, op, targets)) Share(items);
                    Store(item, "an array element", items);
                    break;
                case Code.Call: case Code.Callvirt:
                    var call = (MethodReference)op.Operand;
                    var inputs = Inputs(call);
                    Value result;
                    var type = call.DeclaringType.FullName;
                    if (contracts != null && call.HasThis && call.FullName == StartRequest &&
                        call.DeclaringType.Scope.Name == "BflatLib")
                    {
                        if (JoinedRequest(method, op, inputs[0], region, targets, contracts) is not { } joined)
                            throw Unknown(method, op, "RunAsync without a local handler and immediate Result");
                        stack.Add(default); // Only the int crosses the join.
                        Follow(joined.Next, frame);
                        continue;
                    }
                    if (threadSteps?.Contains(op) == true)
                        result = call.FullName == ReadThreadResult ? default : Fresh();
                    else if (contracts != null && op.OpCode.Code == Code.Call &&
                        call is GenericInstanceMethod { HasThis: false, FullName: ThreadFunction,
                            DeclaringType.Scope: AssemblyNameReference { Name: "BflatLib" } } &&
                        contracts.Value.Contains(ThreadFunction))
                    {
                        if (inputs[0].Function is not { Bound: TemporaryOrigin.Allocation, Target: var worker } ||
                            !ScalarWorker(worker, depth) || ThreadJoin(op, ReadThreadResult) is not { } threadRead ||
                            !StraightLine(op, threadRead, region, targets))
                            throw Unknown(method, op, "Task.RunOnThread without a local numeric worker and immediate Result");
                        Apply(method, op, inputs[0], [], depth, contracts);
                        (threadSteps ??= []).Add(threadRead);
                        result = Fresh();
                    }
                    else if (!library && PrintfCall(method, op, call, inputs, depth, region, targets, contracts!, Fresh()) is { } printed)
                        result = printed;
                    else if (call.HasThis && call.Name == "Invoke" &&
                        (IsDelegate(call.DeclaringType) || IsFSharpFunction(call.DeclaringType)))
                        result = Apply(method, op, inputs[0], inputs[1..], depth, contracts);
                    else if (call.HasThis && call.Name == ".ctor" && inputs.Length == 1 &&
                             inputs[0].IsAllocation && (IsFSharpFunction(call.DeclaringType) || IsOptimizedFunction(call.DeclaringType)))
                        result = default;
                    else if (contracts != null && !call.HasThis && call.DeclaringType.Scope.Name == "BflatLib" &&
                        call.FullName == CatchAction && contracts.Value.Contains(CatchAction))
                    {
                        Apply(method, op, inputs[0], [], depth, contracts, catchAction: true);
                        // The exception and its message can belong to this scope.
                        result = Fresh().Read();
                    }
                    else if (call is GenericInstanceMethod arrayCall && IsArrayCallback(arrayCall))
                    {
                        bool initialize = call.Name == "Initialize";
                        var element = initialize ? default :
                            inputs[1].Read(CollectionScalar(arrayCall.GenericArguments[0]));
                        Apply(method, op, inputs[initialize ? 1 : 0], [element], depth, contracts);
                        result = call.Name is "Initialize" or "Map" or "Filter" or "Where" ? Fresh() : default;
                    }
                    else if (library && method.DeclaringType.FullName is XR or XW or XRSettings or XWSettings &&
                             XmlLibraryCall(call, inputs) is { } xmlLeaf)
                        result = xmlLeaf;
                    else if (contracts != null && TreeCall(method, op, call, inputs, region, targets, contracts) is { } treeResult)
                        result = treeResult;
                    else if (contracts != null && DomCall(call, inputs, contracts) is { } domResult)
                        result = domResult;
                    else if (contracts != null && XmlSerializationCall(call, inputs, contracts) is { } xmlSerialization)
                        result = xmlSerialization;
                    else if (contracts != null && XmlCall(call, inputs, contracts, Fresh()) is { } xmlResult)
                        result = xmlResult;
                    else if (library && LibraryLeaf(op, call, inputs, Fresh()) is { } leaf)
                        result = leaf;
                    else if (codec && CodecCall(call, inputs) is { } codecResult)
                        result = codecResult;
                    else if (contracts != null && SerializerCall(op, region, targets, depth, contracts) is { } serialized)
                        result = serialized;
                    else if (contracts != null && BuilderCall(call, inputs, contracts, Fresh()) is { } built)
                        result = built;
                    else if (contracts != null &&
                        DatabaseCall(method, op, call, inputs, contracts, Fresh(), cleanups, targets) is { } dbResult)
                        result = dbResult;
                    else if (contracts != null && ProcessCall(call, inputs, contracts, Fresh()) is { } processResult)
                        result = processResult;
                    else if (contracts != null && (ArrayCall(call, Fresh()) ??
                        TensorCall(call, Fresh())) is { } primitive && contracts.Value.Contains(CheckedCore))
                        result = primitive;
                    else if (!library && !call.HasThis && DateOperation(call))
                        result = default;
                    else if (!library && FromCore(call.DeclaringType) && call.FullName == InvariantGetter)
                        result = new Value(TemporaryOrigin.Outside, null, TemporaryReceiver.InvariantCulture);
                    else if (!library && FromCore(call.DeclaringType) &&
                        call.FullName == "System.String System.Object::ToString()" && inputs[0].Is(TemporaryReceiver.BoxedScalar))
                        result = Fresh().Read();
                    else if (!library && IsString(call) && call.FullName == "System.String System.String::Concat(System.String[])")
                        result = Fresh().Read();
                    else if (contracts != null && ReflectionCall(method, op, call, inputs, region, targets,
                        contracts, Fresh()) is { } reflected)
                        result = reflected;
                    else if (contracts != null && opening != null && depth == 0 && nested is { Count: 0 } &&
                        JoinedFibers(method, op, inputs, region, targets, contracts))
                        result = default;
                    else if (contracts != null && ChannelCall(call, contracts, Fresh()) is { } channelResult)
                        result = channelResult;
                    else if (contracts != null && (MillisecondClock(call) || SynchronousWait(call, inputs, contracts)))
                        result = default;
                    else if (contracts != null && ArchiveCall(call, inputs, contracts, Fresh()) is { } archiveResult)
                        result = archiveResult;
                    else if (contracts != null && !call.HasThis && call.FullName == DnsLookup &&
                        call.DeclaringType.Scope is AssemblyNameReference { Name: "BflatLib" } && contracts.Value.Contains(DnsLookup))
                        result = ReadOnlyArrayUse(method, op, region, targets)
                            ? Fresh() with { Receiver = TemporaryReceiver.Addresses } : Fresh();
                    else if (contracts != null && CryptoCall(call, inputs, contracts, Fresh()) is { } cryptoResult)
                        result = cryptoResult;
                    else if (contracts != null && CertificateCall(call, inputs, contracts, Fresh()) is { } certResult)
                        result = certResult;
                    else if (contracts != null && NetworkCall(call, op.OpCode.Code, inputs, contracts, Fresh()) is { } networkResult)
                        result = networkResult;
                    else if (contracts != null && FileCall(call, inputs, contracts, Fresh()) is { } fileResult)
                        result = fileResult;
                    else if (contracts != null && ConsoleRead(call, contracts, Fresh()) is { } inputResult)
                        result = inputResult;
                    else if (contracts != null && StreamCall(call, inputs, method, op, contracts) is { } streamResult)
                        result = streamResult;
                    else if (contracts != null && WriterCall(call, inputs, contracts) is { } writeResult)
                        result = writeResult;
                    else if (contracts != null && JsonCall(call, inputs, contracts) is { } jsonResult)
                        result = jsonResult;
                    else if (contracts != null && NodeCall(call, inputs, contracts) is { } nodeResult)
                        result = nodeResult;
                    else if (contracts != null &&
                        StreamingCall(method, op, call, inputs, cleanups, contracts, Fresh()) is { } streaming)
                        result = streaming;
                    else if (contracts != null && CacheCall(call, inputs, contracts) is { } cached)
                        result = cached;
                    else if (contracts != null && LogCall(method, op, call, inputs, contracts) is { } logged)
                        result = logged;
                    // Validation does not change ownership of the cache.
                    else if (CheckedCache(call) && contracts != null && contracts.Value.Contains(CachePackage))
                        result = inputs[0] with { Receiver = TemporaryReceiver.CheckedStringCache };
                    else if (StringCacheRead(call, lookup: false))
                    {
                        if (contracts == null || !contracts.Value.Contains(CachePackage) ||
                            inputs[0].Receiver != TemporaryReceiver.CheckedStringCache)
                            throw Unknown(method, op, "a cache read without CheckedStrings");
                        result = Fresh().Read();
                    }
                    else if (BufferedGet(call, false))
                        result = call.Name == "Get" ? Fresh() with { Receiver = TemporaryReceiver.Http } : Fresh();
                    else if (HttpStatus(call)) result = default;
                    else if (CheckHttp(method, op, call, inputs, Fresh()) is { } reply)
                    {
                        result = reply;
                        if (IsTrySend(call))
                        {
                            Assign(Local(op.Previous.Previous), Fresh() with { Receiver = TemporaryReceiver.Http });
                            Assign(Local(op.Previous), Fresh());
                        }
                    }
                    else if (StringSlice(call))
                        result = inputs[0].Read();
                    else if (SlotCall(call, "GetValueRefOrNullRef"))
                    {
                        result = DictionarySlot(inputs[0], method, op);
                    }
                    else if (NullRefTest(call) && inputs[0].Receiver == TemporaryReceiver.DictionarySlot)
                        result = default;
                    else if (call.HasThis && TryCollectionCall(call, inputs[0], out var collectionResult))
                        result = collectionResult;
                    else if (call.HasThis && inputs[0].IsAllocation && call.FullName == "System.Void System.Object::.ctor()" &&
                        call.DeclaringType.Scope.Name is "System.Private.CoreLib" or "System.Runtime")
                        result = default;
                    else if (BigIntegerOperation(call, op.Previous?.OpCode.Code == Code.Ldnull &&
                             region.Contains(op.Previous) && !targets.Contains(op)))
                        result = Fresh().Read(CollectionScalar(call.ReturnType));
                    else if (IsUriRead(call))
                        result = call.ReturnType.MetadataType == MetadataType.String ? Fresh().Read() : default;
                    else if (!library && CollationRead(call)) result = default;
                    else if (!library && IsStringList(call) && call.Name == "Sort" &&
                        call.ReturnType.MetadataType == MetadataType.Void && Takes(call, "System.Comparison`1<!0>"))
                    {
                        if (!inputs[0].IsAllocation) throw Unknown(method, op, "sorting an outer list");
                        // List.Sort invokes the comparison synchronously. Both
                        // strings are borrowed, even on a later invocation.
                        var word = inputs[0].Read();
                        Apply(method, op, inputs[1], [word, word], depth, contracts);
                        result = default;
                    }
                    else if (!library && IsList(call) && call.HasThis && call.Name == "get_Item" &&
                        Takes(call, "System.Int32") && call.ReturnType.FullName == "!0")
                        // A number read from a list is a copy, as from a dictionary.
                        result = inputs[0].Read(CollectionScalar(((GenericInstanceType)call.DeclaringType).GenericArguments[0]));
                    // foreach: ListStep checks what the loop does with it.
                    else if (!library && IsList(call) && call.HasThis && call.Name == "GetEnumerator" &&
                        call.Parameters.Count == 0)
                        result = inputs[0].Read();
                    else if (IsList(call) && call.Name == "get_Count") result = default;
                    else if (IsList(call) && call.Name == "Add" && inputs.Length == 2)
                    {
                        // A receiver reached through a temporary alias
                        // could still be a list owned by an outer object.
                        Store(inputs[1], "a list element", inputs[0]);
                        if (!inputs[0].IsAllocation)
                            throw Unknown(method, op, "growth of an outer list");
                        result = default;
                    }
                    else if (IsString(call) && (call.Name == "get_Length" || IsTextComparison(call))) result = default;
                    else if (IsString(call) && call.Name == "Concat" &&
                        call.Parameters.All(p => p.ParameterType.MetadataType == MetadataType.String))
                        result = Fresh();
                    else if (IsString(call) && (IsTextTransform(call) || !library && CultureCase(call)))
                        // Even a no-op can return its temporary receiver. Split's
                        // array carries the same lifetime to each element.
                        result = Fresh();
                    else if (IsTextOutputOrCharData(call, op.Previous))
                        result = default;
                    else if (type == "Microsoft.FSharp.Collections.ArrayModule" &&
                             call.DeclaringType.Scope.Name == "FSharp.Core" && call.Name == "ZeroCreate")
                        result = Fresh();
                    else if (type == Builder && IsTemporary(call) && call.Name is "Return" or "Zero" or "Finish")
                    {
                        if (call is GenericInstanceMethod g && !SupportedResult(g.GenericArguments[0]))
                            throw Unknown(method, op, "unverified result type " + g.GenericArguments[0].FullName);
                        // Return wraps the string. Only Finish copies it.
                        result = call.Name == "Return" ? inputs[^1] : default;
                    }
                    else if (op.OpCode.Code == Code.Call && contracts != null && depth < 12 &&
                        call is MethodDefinition { IsStatic: true, HasBody: true, Body.HasExceptionHandlers: true,
                            Parameters: [{ ParameterType.MetadataType: MetadataType.Class }],
                            ReturnType.MetadataType: MetadataType.Boolean } inner &&
                        inner.Body.Instructions.FirstOrDefault(i => i.OpCode.Code != Code.Nop) is
                            { OpCode.Code: Code.Call, Operand: MethodReference { FullName: "Temporary/Scope Temporary::Open()",
                                DeclaringType.Scope.Name: "BflatLib" } } innerOpen)
                    {
                        // Recheck in the caller's lifetime. The inner scope
                        // cannot publish a borrowed argument or own its fields.
                        CheckUsing(inner, innerOpen, contracts, [inputs[0].Read()], depth + 1);
                        result = default;
                    }
                    else if (call is MethodDefinition helper &&
                             (op.OpCode.Code == Code.Call || contracts != null && AccessorField(helper) != null) &&
                             helper.HasBody && (!helper.Body.HasExceptionHandlers ||
                                 !library && ListLoops(helper) != null) && depth < 12)
                    {
                        try
                        {
                            var normal = Analyze(helper, helper.Body.Instructions.ToArray(), inputs, depth + 1, -1,
                                contracts, helper.Body.HasExceptionHandlers ? ListLoops(helper) : null,
                                scopedHelper: scope >= 0 || scopedHelper);
                            if (normal == null)
                            {
                                // The call's exceptional edge was already followed.
                                threw = true;
                                continue;
                            }
                            result = normal.Value;
                        }
                        // F# puts an inline printf in a function of its own when it
                        // doesn't optimize.
                        catch (Refusal failure) when (helper.IsSetter || helper.Name.Contains(">__debug@"))
                        {
                            throw new Refusal(method, op, failure.Id, failure.Message + afterThrow);
                        }
                    }
                    else
                        throw Unknown(method, op, call.DeclaringType.Name + "." + call.Name);
                    if (!library && call.ReturnType.MetadataType == MetadataType.String)
                        result = result with { Receiver = TemporaryReceiver.StringKey };
                    if (call.ReturnType.MetadataType != MetadataType.Void) stack.Add(result);
                    break;
                case Code.Ret when scope < 0:
                    var resultValue = method.ReturnType.MetadataType == MetadataType.Void ? default : Share(Pop());
                    if (stack.Count != 0) throw Unknown(method, op, "a nonempty return stack");
                    returned = returned?.Join(resultValue) ?? resultValue;
                    continue;
                default:
                    throw Unknown(method, op, op.Operand is MethodReference target ?
                        target.DeclaringType.Name + "." + target.Name : op.OpCode.Name);
            }
            Follow(op.Next, frame);
        }
        // A loop around the scope can reuse a local from a disposed round.
        // The read and write can be on different paths, visited in either order.
        foreach (var (slot, (read, why)) in readBeforeWrite)
            if (kept.Contains(slot) && temporaryWrites.TryGetValue(slot, out var name))
                throw new Refusal(method, read, "ZERO035",
                    $"'{name}' may be used after disposal. Use it before closing the scope.{why}");
        if (returned == null && !threw) throw Unknown(method, body[^1], "a body without a verified exit");
        return returned;
    }

    // The stfld that CheckDelegates (DependencyInjection.cs) put a condition
    // around, from its first instruction: checked as the store alone, which
    // is what the compiler wrote.
    static Op? KeptDelegate(Op first) =>
        first.Next is { OpCode.Code: Code.Dup, Next: { Operand: MethodReference
            { Name: "KeepsDelegate" or "KeepsFactoryDelegate", DeclaringType.FullName: "Microsoft.Extensions.DependencyInjection.ServiceContract" },
            Next.Operand: Op { Next: { OpCode.Code: Code.Stfld } store } } } ? store : null;

    static bool SimpleException(MethodReference ctor) =>
        ctor.HasThis && ctor.Name == ".ctor" && ctor.DeclaringType.FullName is
            "System.Exception" or "System.InvalidOperationException" or "System.ArgumentException" or
            "System.FormatException" or "System.IO.IOException" &&
        (Takes(ctor) || Takes(ctor, "System.String"));

    static bool KnownConstructor(MethodReference ctor) =>
        IsList(ctor) && (ctor.Parameters.Count == 0 || (ctor.Parameters.Count == 1 &&
            ctor.Parameters[0].ParameterType.MetadataType == MetadataType.Int32)) ||
        ctor.DeclaringType.Scope.Name == "System.Private.CoreLib" && ctor.FullName is
            "System.Void System.Uri::.ctor(System.String)" or
            "System.Void System.Uri::.ctor(System.String,System.UriKind)" or
            "System.Void System.Uri::.ctor(System.Uri,System.String)" or
            "System.Void System.Uri::.ctor(System.Uri,System.Uri)";

    // These zerocore members only read the URI. Even an older URI can
    // produce a new string here. Never infer that the result is lasting.
    static bool IsUriRead(MethodReference call) =>
        call.DeclaringType.Scope.Name == "System.Private.CoreLib" &&
        call.DeclaringType.FullName == "System.Uri" && call.HasThis &&
        (call.Parameters.Count == 0 && call.Name is
            "get_OriginalString" or "get_IsAbsoluteUri" or "get_IsFile" or "get_IsUnc" or
            "get_LocalPath" or "get_Scheme" or "get_Host" or "get_IdnHost" or "IsWellFormedOriginalString" or
            "get_HostNameType" or "get_IsLoopback" or "get_DnsSafeHost" or "get_UserInfo" or
            "get_Port" or "get_IsDefaultPort" or "get_Authority" or "get_AbsolutePath" or
            "get_Query" or "get_Fragment" or "get_PathAndQuery" or "get_AbsoluteUri" ||
         call.FullName is "System.String System.Uri::GetComponents(System.UriComponents,System.UriFormat)" or
            "System.String System.Uri::GetLeftPart(System.UriPartial)" or "System.Boolean System.Uri::IsBaseOf(System.Uri)");

    static bool IsString(MethodReference call) =>
        call.DeclaringType.FullName == "System.String" &&
        call.DeclaringType.Scope.Name is "System.Private.CoreLib" or "System.Runtime";

    static bool IsStringList(MethodReference call) => call.HasThis && call.DeclaringType is
        { Scope.Name: "System.Private.CoreLib", FullName: "System.Collections.Generic.List`1<System.String>" };

    static bool IsList(MethodReference call) =>
        call.DeclaringType is GenericInstanceType t &&
        t.ElementType.FullName == "System.Collections.Generic.List`1" &&
        t.Scope.Name is "System.Private.CoreLib" or "System.Runtime";

    static bool SupportedResult(TypeReference type) => type.MetadataType is
        >= MetadataType.Boolean and <= MetadataType.String ||
        (type.FullName == "Microsoft.FSharp.Core.Unit" && type.Scope.Name == "FSharp.Core");
}
