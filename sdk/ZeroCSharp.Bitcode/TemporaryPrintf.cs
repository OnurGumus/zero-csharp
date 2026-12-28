using Mono.Cecil;
using Mono.Cecil.Cil;
using Op = Mono.Cecil.Cil.Instruction;
using R = ZeroBitcode.TemporaryReceiver;

namespace ZeroBitcode;

// F#'s printf, printfn and sprintf (fsharp/printf/Printf.fs). They are
// inline: a call site makes a PrintfFormat and a PrintfSink, and either calls
// PrintfRun.RunN with the values or makes a function that does. All of that
// belongs to the scope. RunN formats in a buffer of the thread's own and
// keeps nothing, which VerifyPrintf checks when the SDK is packed.
static partial class TemporaryCheck
{
    const string PrintfAssembly = "FSharp.Printf";
    const string PrintfCore = "FSharp.Core printf";
    const string FSharpNamespace = "Microsoft.FSharp.Core.";
    const string OptimizedFunction = FSharpNamespace + "OptimizedClosures/FSharpFunc`";

    // Which object[] a format reads its values from ($"..." makes one), and
    // whether one of them can hold something else than checked values. The
    // two can't both happen in a method, in either order: the arrays are the
    // method's own, so no path and no alias between them has to be followed.
    sealed class FormatArrays
    {
        bool _read, _changed;
        public bool Read() { _read = true; return !_changed; }
        public bool Change() { _changed = true; return !_read; }
    }

    static bool IsFormatArray(Value value) => value.Receiver is R.FormatValues or R.FormatArray;

    // The compiler boxes a string as well, which names its type.
    static bool FormatItem(Value item, Op store, HashSet<Op> targets) =>
        item.Receiver is R.BoxedScalar or R.StringKey or R.Constant ||
        !targets.Contains(store) && store.Previous is
            { OpCode.Code: Code.Box, Operand: TypeReference { MetadataType: MetadataType.String } };

    static bool IsPrintfFormat(TypeReference type) => type is GenericInstanceType
        { Scope.Name: "FSharp.Core", ElementType.FullName: FSharpNamespace + "PrintfFormat`4" or FSharpNamespace + "PrintfFormat`5" };

    static bool IsPrintfSink(TypeReference type) => type is GenericInstanceType
        { Scope.Name: PrintfAssembly, ElementType.FullName: FSharpNamespace + "PrintfSink`2" };

    static bool IsPrintfArena(TypeReference? type) => type is { FullName: "Arena", Scope.Name: "BflatLib" };

    // Zerocore's own numbers, char and bool.
    static bool PlainNumber(TypeReference type) => FromCore(type) &&
        (CollectionScalar(type) || type.FullName is "System.Decimal" or "System.IntPtr" or "System.UIntPtr");

    // Formatting these runs only the library's code. Any other value is
    // formatted by a ToString of the program's, or is a function to call.
    static void CheckPrintfValue(MethodDefinition method, Op op, TypeReference type)
    {
        if (PlainNumber(type) || FromCore(type) && type.MetadataType == MetadataType.String) return;
        throw Unknown(method, op, IsFSharpFunction(type) ? "a function given to printf (%a or %t)"
            : $"printf of a value of type {type.Name}, whose ToString can run the program's code");
    }

    static Value? PrintfResult(TypeReference type, Value fresh) =>
        type is { FullName: FSharpNamespace + "Unit", Scope.Name: "FSharp.Core" } ? default(Value) :
        type.MetadataType == MetadataType.String ? fresh.Read() with { Receiver = R.StringKey } :
        IsFSharpFunction(type) ? fresh with { Receiver = R.Printer } : null;

    static Refusal PrintfCallback(MethodDefinition method, Op op) =>
        Unknown(method, op, "a printf that calls the program with its text (ksprintf or failwithf)");

    // The console and the text of sprintf. A program can declare an output of
    // its own, also under one of these names.
    static bool IsPrintfTarget(TypeReference type) => type.Scope.Name == PrintfAssembly && type.FullName is
        FSharpNamespace + "PrintfToOut" or FSharpNamespace + "PrintfToOutLine" or FSharpNamespace + "PrintfToString";

    static Value NewPrintfSink(MethodDefinition method, Op op, MethodReference ctor, Value[] init)
    {
        var types = ((GenericInstanceType)ctor.DeclaringType).GenericArguments;
        // A program can declare a type of the same name.
        switch (types[1].Scope.Name == PrintfAssembly ? types[1].FullName : null)
        {
            case FSharpNamespace + "PrintfToOut" or FSharpNamespace + "PrintfToOutLine": break;
            // sprintf gives its text to a function that returns it as it is.
            case FSharpNamespace + "PrintfToString" when types[0].MetadataType == MetadataType.String &&
                init[3].Function is { Target: { HasBody: true } then } &&
                then.Body.Instructions.Where(i => i.OpCode.Code != Code.Nop).ToArray() is
                    [{ OpCode.Code: Code.Ldarg_1 }, { OpCode.Code: Code.Ret }]: break;
            case FSharpNamespace + "PrintfToString":
                throw PrintfCallback(method, op);
            case FSharpNamespace + "PrintfToError" or FSharpNamespace + "PrintfToErrorLine":
                throw Unknown(method, op, "eprintf, which writes to a Console.Error the program can replace");
            default:
                throw Unknown(method, op, "a printf to " + types[1].Name);
        }
        if (init[2].Receiver != R.FormatCaptures)
            throw Unknown(method, op, "a printf with a format from outside the scope");
        return init[0] with { Receiver = R.PrintfSink };
    }

    // A function the compiler made for a printf call: it holds the sink, and
    // maybe the first values.
    static MethodDefinition? PrinterInvoke(MethodDefinition ctor, Value[] init)
    {
        var type = ctor.DeclaringType;
        if (!init.Skip(1).Any(v => v.Receiver == R.PrintfSink) || !type.IsSealed || type.HasGenericParameters ||
            !IsFSharpFunction(type.BaseType) && !IsOptimizedFunction(type.BaseType) ||
            !ctor.CustomAttributes.Any(a => a.AttributeType.FullName ==
                "System.Runtime.CompilerServices.CompilerGeneratedAttribute") ||
            type.Methods.Any(m => m.HasOverrides || m.Name is ".cctor" or "Finalize")) return null;
        var invokes = type.Methods.Where(m => m.Name == "Invoke").ToArray();
        return invokes is [{ IsVirtual: true, IsNewSlot: false, HasBody: true } invoke] &&
            !invoke.Body.HasExceptionHandlers && invoke.Parameters.Count ==
                ((GenericInstanceType)type.BaseType).GenericArguments.Count - 1 ? invoke : null;
    }

    static bool IsOptimizedFunction(TypeReference? type) => type is GenericInstanceType
        { Scope.Name: "FSharp.Core" } g && g.ElementType.FullName.StartsWith(OptimizedFunction, StringComparison.Ordinal);

    // Check the function's body where it's made, for any values. A call of it
    // then only needs its result type, also when it gets its values in parts.
    static Value NewPrinter(MethodDefinition method, Op op, MethodDefinition ctor, MethodDefinition invoke,
        Value[] init, int depth, Lazy<HashSet<string>> contracts)
    {
        // From five values on, each value has a function that makes the next:
        // up to 12 of them, on top of the calls around the printf.
        if (!ctor.HasBody || ctor.Body.HasExceptionHandlers || depth >= 24)
            throw Unknown(method, op, "a printf with too many values");
        Analyze(ctor, ctor.Body.Instructions.ToArray(), init, depth + 1, -1, contracts);
        Value[] args = [init[0], .. invoke.Parameters.Select(p => CollectionScalar(p.ParameterType)
            ? default : new Value(TemporaryOrigin.Alias, p.Name))];
        var result = Analyze(invoke, invoke.Body.Instructions.ToArray(), args, depth + 1, -1, contracts);
        if (IsFSharpFunction(invoke.ReturnType) && result?.Receiver != R.Printer)
            throw Unknown(method, op, "a printf function that returns another");
        return init[0] with { Receiver = R.Printer };
    }

    // The fields in which the compiler's constructor of a function puts a
    // checked printf function, if nothing else writes them.
    static ulong CapturedPrinters(MethodDefinition ctor, Value[] init)
    {
        var type = ctor.DeclaringType;
        if (!init.Any(v => v.Receiver == R.Printer) || type.Fields.Count > 64) return 0;
        var il = ctor.Body.Instructions.Where(i => i.OpCode.Code != Code.Nop).ToArray();
        ulong printers = 0;
        if (il.Length % 3 != 0 || il[0].OpCode.Code != Code.Ldarg_0 || il[1].OpCode.Code != Code.Call ||
            il[^1].OpCode.Code != Code.Ret) return 0;
        for (int i = 2; i < il.Length - 1; i += 3)
        {
            if (il[i].OpCode.Code != Code.Ldarg_0 || LoadedParameter(ctor, il[i + 1]) is not { } captured ||
                il[i + 2] is not { OpCode.Code: Code.Stfld, Operand: FieldDefinition field } ||
                field.DeclaringType != type) return 0;
            if (init[captured.Index + 1].Receiver == R.Printer) printers |= 1ul << type.Fields.IndexOf(field);
        }
        foreach (var other in type.Module.GetTypes().SelectMany(t => t.Methods))
            if (other != ctor && other.HasBody)
                foreach (var op in other.Body.Instructions)
                    if (op.OpCode.Code is Code.Stfld or Code.Ldflda && op.Operand is FieldReference written &&
                        written.DeclaringType.GetElementType() == type &&
                        type.Fields.FirstOrDefault(f => f.Name == written.Name) is { } changed)
                        printers &= ~(1ul << type.Fields.IndexOf(changed));
        return printers;
    }

    static bool HoldsPrinter(Value owner, FieldReference field) =>
        owner.Function is { Printers: not 0 } function && function.Target.DeclaringType == field.DeclaringType &&
        function.Target.DeclaringType.Fields.IndexOf((FieldDefinition)field) is >= 0 and < 64 and var index &&
        (function.Printers >> index & 1) != 0;

    // The array a format reads is public. Only the compiler's own use of it
    // is safe: straight into the sink, after loading the other two arguments.
    // Anything else could put another value in it after the check.
    static bool CapturesForSink(Op read, HashSet<Op> region, HashSet<Op> targets)
    {
        var next = read.Next;
        for (int i = 0; i < 3; i++, next = next.Next)
        {
            if (next == null || !region.Contains(next) || targets.Contains(next)) return false;
            if (i == 2) return next.OpCode.Code == Code.Newobj && IsPrintfSink(((MethodReference)next.Operand).DeclaringType);
            if (next.OpCode.Code is not (>= Code.Ldarg_0 and <= Code.Ldloc_3 or
                Code.Ldarg or Code.Ldarg_S or Code.Ldloc or Code.Ldloc_S)) return false;
        }
        return false;
    }

    static Value? PrintfCall(MethodDefinition method, Op op, MethodReference call, Value[] inputs, int depth,
        HashSet<Op> region, HashSet<Op> targets, Lazy<HashSet<string>> contracts, Value fresh)
    {
        string scope = call.DeclaringType.Scope.Name;
        if (IsFSharpFunction(call.DeclaringType))
        {
            var generic = call as GenericInstanceMethod;
            bool several = !call.HasThis && call.Name == "InvokeFast" && generic != null;
            if (!several && !(call.HasThis && call.Name == "Invoke" && inputs.Length == 2)) return null;
            var function = inputs[0];
            if (several && inputs.Skip(1).Any(v => v.Receiver == R.PrintfFormat))
            {
                // An inline helper: a function of the format, and of what the
                // helper takes around it, that makes the printer. It gets as
                // many arguments at a time as it takes, like InvokeFast does.
                // Name the printf call, not the generated function, in an error.
                int next = 1;
                try
                {
                    while (next < inputs.Length && function is { Receiver: not R.Printer, Function.Target.Parameters.Count: > 0 and var takes } &&
                        takes <= inputs.Length - next)
                    {
                        function = Apply(method, op, function, inputs[next..(next + takes)], depth, contracts);
                        next += takes;
                    }
                }
                catch (Refusal failure) { throw new Refusal(method, op, failure.Id, failure.Message); }
                if (next == inputs.Length) return function;
                // A format that no known function took.
                if (inputs.Skip(next).Any(v => v.Receiver == R.PrintfFormat)) throw PrintfCallback(method, op);
            }
            return function.Receiver != R.Printer ? null : PrintfResult(several ? generic!.GenericArguments[^1]
                : ((GenericInstanceType)call.DeclaringType).GenericArguments[1], fresh);
        }
        if (scope == "FSharp.Core")
        {
            if (inputs is not [{ Receiver: R.PrintfFormat }]) return null;
            if (IsPrintfFormat(call.DeclaringType))
                return call.Name switch
                {
                    "get_Value" => inputs[0].Read(),
                    "get_Captures" when CapturesForSink(op, region, targets) => inputs[0].Read() with { Receiver = R.FormatCaptures },
                    _ => null
                };
            // A typed hole of $"..." where a string is wanted.
            return call is GenericInstanceMethod { Name: "PrintFormatToStringThen",
                    DeclaringType.FullName: FSharpNamespace + "ExtraTopLevelOperators" } text &&
                text.GenericArguments[0].MetadataType == MetadataType.String ? PrintfResult(text.GenericArguments[0], fresh) : null;
        }
        if (scope != PrintfAssembly || call.HasThis || call is not GenericInstanceMethod { GenericArguments: var types } ||
            !contracts.Value.Contains(PrintfAssembly)) return null;
        if (call.DeclaringType.FullName == FSharpNamespace + "PrintfRun")
        {
            if (call.Name == "Keep") return inputs[0];
            if (!call.Name.StartsWith("Run", StringComparison.Ordinal) || inputs[0].Receiver != R.PrintfSink) return null;
            if (!IsPrintfTarget(types[1])) throw Unknown(method, op, "a printf to " + types[1].Name);
            foreach (var type in types.Skip(2)) CheckPrintfValue(method, op, type);
            return PrintfResult(types[0], fresh);
        }
        if (call.DeclaringType.FullName != FSharpNamespace + "PrintfBuilder" || call.Name != "Make" ||
            inputs[^1].Receiver != R.PrintfSink) return null;
        if (!IsPrintfTarget(types[^1])) throw Unknown(method, op, "a printf to " + types[^1].Name);
        foreach (var type in types.SkipLast(2)) CheckPrintfValue(method, op, type);
        return types.Count == 2 ? PrintfResult(types[0], fresh) : fresh with { Receiver = R.Printer };
    }
}
