// On Apple Silicon bflat and clang share the calling convention for
// static void Run(T[], int). Keep RyuJIT's method as the fallback, and
// specialize direct calls when clang can pack independent operations.
using System.ComponentModel;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.RegularExpressions;
using static System.Reflection.Metadata.ILOpCode;

namespace ZeroBitcode;

static class MacLoops
{
    public static void Build(string[] args)
    {
        if (args.Length is not (3 or 5)) throw new ToolFailure("mac-loops", "expected OBJECT ASSEMBLY CLANG");
        string obj = args[0], assembly = args[1], clang = args[2];
        string output = obj + ".simd.o";
        File.Delete(output);
        File.Delete(obj + ".loops.s");
        File.Delete(obj + ".loops.ll");
        File.Delete(obj + ".loops.c");
        try
        {
            Compile(args, obj, assembly, clang, output);
        }
        catch (Exception e) when (e is ToolFailure or Win32Exception)
        {
            // Clang is optional for the SDK. Its absence, or a version
            // without the requested passes, leaves bflat's object intact.
            File.Delete(output);
            Console.Error.WriteLine($"[mac]   keeping original array loop: {e.Message}");
        }
    }

    static void Compile(string[] args, string obj, string assembly, string clang, string output)
    {
        if (args.Length == 5)
        {
            // The SDK builds C# twice. Check for candidates in the existing
            // assembly first, then use bflat's exact defines and assembly
            // name. F# already passes its own assembly to bflat unchanged.
            using var source = File.OpenRead(assembly);
            using var probe = new PEReader(source);
            if (!ArrayLoops.Candidates(probe).Any()) return;
            assembly = Path.ChangeExtension(obj, ".dll");
            Tools.Run(args[3], ["build-il", "@" + args[4], "-o", assembly], "reading native C# IL");
        }
        using var stream = File.OpenRead(assembly);
        using var pe = new PEReader(stream);
        var md = pe.GetMetadataReader();
        var candidates = ArrayLoops.Candidates(pe).ToArray();
        if (candidates.Length == 0) return;
        var data = File.ReadAllBytes(obj);
        foreach (var loop in candidates)
        {
            var method = md.GetMethodDefinition(loop.Method);
            var owner = md.GetTypeDefinition(method.GetDeclaringType());
            if (owner.GetMethods().Any(h => md.StringComparer.Equals(md.GetMethodDefinition(h).Name, ".cctor")))
                continue;
            int count = ConstantLength(pe, md, loop.Element);
            if (count == 0 || count * loop.Stride > 512) continue;
            string? code = Lower(pe, md, loop, count);
            if (code == null) continue;
            var redirected = MachO.RedirectCalls(data, "_" + loop.Symbol, "_zero_simd_" + loop.Symbol);
            if (redirected == null) continue;

            // Leave contraction and reassociation off in both passes.
            // SLP sees the individual operations only after loop unrolling.
            string input = obj + ".loops.c", ir = obj + ".loops.ll", asm = obj + ".loops.s";
            Files.WriteText(input, code);
            string[] flags = ["-arch", "arm64", "-mmacosx-version-min=12.0", "-O3", "-ffp-contract=off",
                "-mllvm", "-unroll-threshold=2000"];
            Tools.Run(clang, [.. flags, "-fwrapv", "-fno-math-errno", "-fno-slp-vectorize",
                "-fno-vectorize", "-S", "-emit-llvm", input, "-o", ir], "unrolling the array loop");
            Tools.Run(clang, [.. flags, "-S", ir, "-o", asm], "vectorizing the array loop");
            string instructions = Files.ReadText(asm);
            if (instructions.Contains("zero_unproven_access") || !Regex.IsMatch(instructions, @"(?m)^\s*f(?:mul|div|sqrt)\.2d\s")) continue;
            Tools.Run(clang, ["-arch", "arm64", "-mmacosx-version-min=12.0", "-c", asm, "-o", output],
                "assembling the vectorized loop");
            File.WriteAllBytes(obj, redirected);
            Console.WriteLine($"[mac]   vectorized {loop.Symbol} for {count} elements");
            return;
        }
    }

    static int ConstantLength(PEReader pe, MetadataReader md, TypeDefinitionHandle element)
    {
        int count = 0;
        foreach (var handle in md.MethodDefinitions)
        {
            var method = md.GetMethodDefinition(handle);
            if (method.RelativeVirtualAddress == 0) continue;
            var body = pe.GetMethodBody(method.RelativeVirtualAddress);
            ILOpCode previous = Nop;
            foreach (var i in Instruction.Decode(body.GetILBytes()!))
            {
                if ((ILOpCode)i.Op == Newarr && MetadataTokens.EntityHandle(i.Token) == element &&
                    previous is >= Ldc_i4_3 and <= Ldc_i4_8)
                {
                    int length = previous - Ldc_i4_0;
                    if (count != 0 && count != length) return 0;
                    count = length;
                }
                previous = (ILOpCode)i.Op;
            }
        }
        return count;
    }

    // Lower just the verified IL subset. All branches have an empty stack.
    // The wrapper operates in place. Once a store runs it is too late
    // to restart the method. Emit a marker on every unsafe path and
    // reject the entire specialization unless clang eliminates them all.
    static string? Lower(PEReader pe, MetadataReader md, ArrayLoops.Candidate loop, int count)
    {
        var method = md.GetMethodDefinition(loop.Method);
        var body = pe.GetMethodBody(method.RelativeVirtualAddress);
        if (!body.LocalVariablesInitialized || body.LocalSignature.IsNil) return null;
        var sig = md.GetBlobReader(md.GetStandaloneSignature(body.LocalSignature).Signature);
        if (sig.ReadSignatureHeader().Kind != SignatureKind.LocalVariables) return null;
        int width = loop.Stride / 8;
        var code = new StringBuilder($$"""
            extern void {{loop.Symbol}}(void *, int);
            void zero_simd_{{loop.Symbol}}(unsigned char *array, int steps) {
                int n;
                if (!array || steps <= 0) goto fallback;
                __builtin_memcpy(&n, array + 8, sizeof(n));
                if (n != {{count}}) goto fallback;
                double (*data)[{{width}}] = (void *)(array + 16);
                extern void zero_unproven_access(void);

            """);
        int locals = sig.ReadCompressedInteger();
        string[] types = new string[locals];
        for (int k = 0; k < locals; k++)
        {
            string? type = sig.ReadSignatureTypeCode() switch
            {
                SignatureTypeCode.Int32 => "int",
                SignatureTypeCode.Double => "double",
                SignatureTypeCode.ByReference when sig.ReadSignatureTypeCode() == SignatureTypeCode.TypeHandle &&
                    sig.ReadTypeHandle() == loop.Element => "double *",
                _ => null
            };
            if (type == null) return null;
            types[k] = type;
            code.AppendLine($"    {type} v{k} = 0;");
        }

        var fields = md.GetTypeDefinition(loop.Element).GetFields()
            .Where(h => (md.GetFieldDefinition(h).Attributes & FieldAttributes.Static) == 0).ToArray();
        byte[] bytes = body.GetILBytes()!;
        var instructions = Instruction.Decode(bytes);
        var labels = instructions.Where(i => (ILOpCode)i.Op is Br or Br_s or Blt or Blt_s or Bne_un or Bne_un_s)
            .Select(i => i.Operand).ToHashSet();
        // Track the evaluation stack types too. For example, div on
        // integers can throw, whereas floating division is safe to move.
        var stack = new Stack<(string Type, string Expr)>();
        string Pop() => stack.Pop().Expr;
        bool Top(string type) => stack.TryPeek(out var top) && top.Type == type;
        foreach (var i in instructions)
        {
            if (labels.Contains(i.Offset))
            {
                if (stack.Count != 0) return null;
                code.AppendLine($"L{i.Offset}: ;");
            }
            string temp = $"t{i.Offset}";
            void Push(string expression, string type = "double")
            {
                string cType = type == "field" ? "double *" : type;
                code.AppendLine($"    {cType} {temp} = {expression};");
                stack.Push((type, temp));
            }
            var op = (ILOpCode)i.Op;
            int local = op switch
            {
                >= Ldloc_0 and <= Ldloc_3 => op - Ldloc_0,
                >= Stloc_0 and <= Stloc_3 => op - Stloc_0,
                _ => i.Operand
            };
            int field = op is Ldfld or Ldflda or Stfld
                ? Array.IndexOf(fields, (FieldDefinitionHandle)MetadataTokens.EntityHandle(i.Token)) : 0;
            if (field < 0) return null;
            switch (op)
            {
                case Nop: break;
                case Ldarg_0: stack.Push(("array", "data")); break;
                case Ldarg_1: stack.Push(("int", "steps")); break;
                case Ldlen:
                    if (!Top("array") || Pop() != "data") return null;
                    stack.Push(("int", count.ToString())); break;
                case Conv_i4:
                    if (!Top("int") || stack.Peek().Expr != count.ToString()) return null;
                    break;
                case Ldc_i4_0 or Ldc_i4_1: stack.Push(("int", (op - Ldc_i4_0).ToString())); break;
                case Ldc_r8:
                    long bits = BitConverter.ToInt64(bytes, i.Offset + 1);
                    Push($"__builtin_bit_cast(double, 0x{bits:x16}ULL)"); break;
                case >= Ldloc_0 and <= Ldloc_3 or Ldloc_s:
                    Push($"v{local}", types[local]); break;
                case >= Stloc_0 and <= Stloc_3 or Stloc_s:
                    if (!Top(types[local])) return null;
                    code.AppendLine($"    v{local} = {Pop()};"); break;
                case Ldelema:
                    if (!Top("int")) return null;
                    string index = Pop();
                    if (!Top("array") || Pop() != "data") return null;
                    code.AppendLine($"    if ((unsigned){index} >= {count}) {{ zero_unproven_access(); return; }}");
                    Push($"&data[{index}][0]", "double *"); break;
                case Ldfld or Ldflda:
                    if (!Top("double *")) return null;
                    string address = Pop();
                    code.AppendLine($"    if (!{address}) {{ zero_unproven_access(); return; }}");
                    if (op == Ldflda) Push($"&{address}[{field}]", "field");
                    else Push($"{address}[{field}]"); break;
                case Stfld:
                    if (!Top("double")) return null;
                    string value = Pop();
                    if (!Top("double *")) return null;
                    string ptr = Pop();
                    code.AppendLine($"    if (!{ptr}) {{ zero_unproven_access(); return; }}");
                    code.AppendLine($"    {ptr}[{field}] = {value};"); break;
                case Dup:
                    if (!Top("field")) return null;
                    stack.Push(stack.Peek()); break;
                case Ldind_r8:
                    if (!Top("field")) return null;
                    Push("*" + Pop()); break;
                case Stind_r8:
                    if (!Top("double")) return null;
                    string store = Pop();
                    if (!Top("field")) return null;
                    code.AppendLine($"    *{Pop()} = {store};"); break;
                case Call:
                    if (!Top("double")) return null;
                    Push($"__builtin_sqrt({Pop()})"); break;
                case Add or Sub or Mul or Div:
                    if (!Top("double") && !(Top("int") && op != Div)) return null;
                    var (kind, rhs) = stack.Pop();
                    if (!Top(kind)) return null;
                    string operation = op switch { Add => "+", Sub => "-", Mul => "*", _ => "/" };
                    Push($"{Pop()} {operation} {rhs}", kind); break;
                case Br or Br_s:
                    if (stack.Count != 0) return null;
                    code.AppendLine($"    goto L{i.Operand};"); break;
                case Blt or Blt_s or Bne_un or Bne_un_s:
                    if (stack.Count != 2 || stack.Any(v => v.Type != "int")) return null;
                    string right = Pop(), cmp = op is Blt or Blt_s ? "<" : "!=";
                    code.AppendLine($"    if ({Pop()} {cmp} {right}) goto L{i.Operand};"); break;
                case Ret:
                    if (stack.Count != 0) return null;
                    code.AppendLine("    return;"); break;
                default: return null;
            }
        }
        code.AppendLine($"fallback: {loop.Symbol}(array, steps); }}");
        return code.ToString();
    }
}
