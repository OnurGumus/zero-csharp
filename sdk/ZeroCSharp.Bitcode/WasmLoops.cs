// Specialize a small, constant-sized array loop before LLVM's SLP pass.
// Keep the original function for every other length. Only match managed
// methods with a known layout and the leaf IR emitted by NativeAOT-LLVM.
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;

namespace ZeroBitcode;

static class WasmLoops
{
    const string Signature = "(ptr %0, ptr %1, i32 %2)";
    const string Throw = "S_P_CoreLib_Internal_Runtime_CompilerHelpers_ThrowHelpers__ThrowNullReferenceException";

    // NativeAOT's simple names only. Skip overloads, generics, explicit
    // layouts and any element type with a reference or padding.
    static string Name(MetadataReader md, TypeDefinition type)
    {
        var parent = type.GetDeclaringType();
        string prefix = parent.IsNil ? md.GetString(type.Namespace) : Name(md, md.GetTypeDefinition(parent));
        return (prefix.Length == 0 ? "" : prefix.Replace('.', '_') + "_") + md.GetString(type.Name);
    }

    // Only managed element and field access. In particular an Unsafe helper
    // could disappear during inlining, leaving IR that looks like a normal
    // field access but observes the array header or an unrelated address.
    static bool IsNumericLoop(PEReader pe, MetadataReader md, MethodDefinition method, EntityHandle element)
    {
        var body = pe.GetMethodBody(method.RelativeVirtualAddress);
        if (!body.ExceptionRegions.IsEmpty) return false;
        bool sqrt = false;
        foreach (var instruction in Instruction.Decode(body.GetILBytes()!))
        {
            switch ((ILOpCode)instruction.Op)
            {
                case ILOpCode.Nop or ILOpCode.Ldarg_0 or ILOpCode.Ldarg_1:
                case >= ILOpCode.Ldloc_0 and <= ILOpCode.Stloc_3:
                case ILOpCode.Ldloc_s or ILOpCode.Stloc_s or ILOpCode.Dup:
                case ILOpCode.Ldc_i4_0 or ILOpCode.Ldc_i4_1 or ILOpCode.Ldc_r8:
                case ILOpCode.Ldlen or ILOpCode.Conv_i4 or ILOpCode.Ldind_r8 or ILOpCode.Stind_r8:
                case ILOpCode.Add or ILOpCode.Sub or ILOpCode.Mul or ILOpCode.Div:
                case ILOpCode.Br or ILOpCode.Br_s or ILOpCode.Blt or ILOpCode.Blt_s:
                case ILOpCode.Bne_un or ILOpCode.Bne_un_s or ILOpCode.Ret:
                    break;
                case ILOpCode.Ldelema:
                    if (MetadataTokens.EntityHandle(instruction.Token) != element) return false;
                    break;
                case ILOpCode.Ldflda or ILOpCode.Ldfld or ILOpCode.Stfld:
                    var field = MetadataTokens.EntityHandle(instruction.Token);
                    if (field.Kind != HandleKind.FieldDefinition ||
                        md.GetFieldDefinition((FieldDefinitionHandle)field).GetDeclaringType() != element)
                        return false;
                    break;
                case ILOpCode.Call:
                    var target = MetadataTokens.EntityHandle(instruction.Token);
                    if (target.Kind != HandleKind.MemberReference || sqrt) return false;
                    var call = md.GetMemberReference((MemberReferenceHandle)target);
                    if (call.Parent.Kind != HandleKind.TypeReference || !md.StringComparer.Equals(call.Name, "Sqrt"))
                        return false;
                    var owner = md.GetTypeReference((TypeReferenceHandle)call.Parent);
                    if (!md.StringComparer.Equals(owner.Namespace, "System") || !md.StringComparer.Equals(owner.Name, "Math"))
                        return false;
                    sqrt = true;
                    break;
                default:
                    return false;
            }
        }
        return sqrt;
    }

    static IEnumerable<string> Candidates(string path)
    {
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        if (!pe.HasMetadata) yield break;
        var md = pe.GetMetadataReader();
        string assembly = md.GetString(md.GetAssemblyDefinition().Name).Replace('.', '_');
        foreach (var handle in md.MethodDefinitions)
        {
            var method = md.GetMethodDefinition(handle);
            if ((method.Attributes & MethodAttributes.Static) == 0 || method.RelativeVirtualAddress == 0)
                continue;
            // static void Run(T[] items, int iterations)
            var sig = md.GetBlobReader(method.Signature);
            if (sig.RemainingBytes < 7 || sig.ReadByte() != 0 || sig.ReadCompressedInteger() != 2
                || sig.ReadByte() != 1 || sig.ReadByte() != 0x1d || sig.ReadByte() != 0x11)
                continue;
            var element = sig.ReadTypeHandle();
            if (element.Kind != HandleKind.TypeDefinition || sig.RemainingBytes != 1 || sig.ReadByte() != 8)
                continue;
            var type = md.GetTypeDefinition((TypeDefinitionHandle)element);
            if ((type.Attributes & TypeAttributes.LayoutMask) != TypeAttributes.SequentialLayout
                || !type.GetLayout().IsDefault || type.GetGenericParameters().Count != 0)
                continue;
            var fields = type.GetFields().Select(md.GetFieldDefinition)
                .Where(f => (f.Attributes & FieldAttributes.Static) == 0).ToArray();
            if (fields.Length is < 2 or > 16 ||
                fields.Any(f => !md.GetBlobBytes(f.Signature).AsSpan().SequenceEqual(new byte[] { 6, 13 })))
                continue;
            var owner = md.GetTypeDefinition(method.GetDeclaringType());
            if (owner.GetGenericParameters().Count != 0 ||
                owner.GetMethods().Count(h => md.GetMethodDefinition(h).Name == method.Name) != 1 ||
                !IsNumericLoop(pe, md, method, element))
                continue;
            string symbol = assembly + "_" + Name(md, owner) + "__" + md.GetString(method.Name);
            string array = assembly + "_" + Name(md, type);
            if (Regex.IsMatch(symbol, @"^\w+$") && Regex.IsMatch(array, @"^\w+$"))
                yield return $"{symbol} {array} {fields.Length * 8}";
        }
    }

    public static void Plan(string directory, IEnumerable<string> assemblies)
    {
        var candidates = assemblies.SelectMany(Candidates).GroupBy(s => s.Split(' ')[0])
            .Where(g => g.Count() == 1).Select(g => g.Single()).ToArray();
        string plan = Path.Combine(directory, "array-loops");
        if (candidates.Length > 0) File.WriteAllLines(plan, candidates);
        else File.Delete(plan);
    }

    public static void Prepare(string directory)
    {
        string plan = Path.Combine(directory, "array-loops");
        foreach (string old in Directory.GetFiles(directory, "*.bc.simd.ll")) File.Delete(old);
        if (!File.Exists(plan)) return;
        var modules = Directory.GetFiles(directory, "*.loops.ll").ToDictionary(p => p, Files.ReadText);
        var changed = new Dictionary<string, string>();
        foreach (string line in File.ReadLines(plan))
        {
            string[] parts = line.Split(' ');
            string symbol = parts[0], type = parts[1];
            int stride = int.Parse(parts[2]);
            string pattern = @"call ptr @RhpNewArrayFastAlign8\(ptr %\d+, ptr @""__MethodTable___Array<"
                + type + @">"", i32 ([3-8])\)";
            var counts = modules.Values.SelectMany(m => Regex.Matches(m, pattern))
                .Select(m => int.Parse(m.Groups[1].Value)).Distinct().ToArray();
            if (counts.Length != 1 || stride * counts[0] > 512) continue;
            foreach (var (path, ir) in modules)
            {
                string header = "define void @" + symbol + Signature;
                var match = Regex.Match(ir, "^" + Regex.Escape(header) + @" \{\n(.*?)^\}",
                    RegexOptions.Multiline | RegexOptions.Singleline);
                if (!match.Success) continue;
                string? replacement = Specialize(symbol, match.Groups[1].Value, counts[0], stride);
                if (replacement == null) continue;
                string output = path[..^".loops.ll".Length] + ".simd.ll";
                string module = changed.GetValueOrDefault(output, ir);
                if (!module.Contains("@llvm.memcpy.p0.p0.i32("))
                    module += "\ndeclare void @llvm.memcpy.p0.p0.i32(ptr, ptr, i32, i1)\n";
                changed[output] = module.Replace(match.Value, replacement);
                Console.WriteLine($"[wasm]  specializing {symbol} for {counts[0]} elements");
            }
        }
        foreach (var (path, module) in changed) Files.WriteText(path, module);
    }

    static string? Specialize(string symbol, string body, int count, int stride)
    {
        // A numeric leaf. Its only runtime call is the null check. No
        // pointers can escape the scratch array or be compared for identity.
        if (!Regex.Matches(body, @"@([\w.]+)").Select(m => m.Groups[1].Value)
                .SequenceEqual(["llvm.sqrt.f64", Throw, "RhpExceptionThrown"])
            || !body.Contains($"call void @{Throw}(ptr %0)")
            || Regex.Matches(body, @"%0\b").Count != 1
            || !body.Contains("fdiv double ") || !body.Contains("store double ")
            || !Regex.IsMatch(body, $@"mul i32 %\d+, {stride}\n"))
            return null;
        if (Regex.Matches(body, @"\bload i32, ptr %").Count != 1 ||
            body.Contains("volatile ") || body.Contains("atomic ") || body.Contains("ptrtoint "))
            return null;

        // First eight bytes are the wasm32 array header. Keep the real
        // shadow stack and exception path. Work on a local array so LLVM
        // can see all accesses and promote the fields to registers.
        var length = Regex.Matches(body, @"(%\d+) = getelementptr inbounds i8, ptr %1, i32 4\n  %\d+ = (load i32, ptr \1, align 4)\n");
        if (length.Count != 1) return null;
        int size = stride * count;
        string fast = body.Replace(length[0].Groups[2].Value, "add i32 0, " + count);
        return $$"""
            define void @{{symbol}}{{Signature}} {
              %valid = icmp uge ptr %1, inttoptr (i32 1024 to ptr)
              %positive = icmp sgt i32 %2, 0
              %check = and i1 %valid, %positive
              br i1 %check, label %length, label %fallback
            length:
              %len = getelementptr inbounds i8, ptr %1, i32 4
              %n = load i32, ptr %len, align 4
              %known = icmp eq i32 %n, {{count}}
              br i1 %known, label %run, label %fallback
            run:
              %local = alloca [{{size + 8}} x i8], align 8
              %fields = getelementptr inbounds i8, ptr %local, i32 8
              %data = getelementptr inbounds i8, ptr %1, i32 8
              call void @llvm.memcpy.p0.p0.i32(ptr %fields, ptr %data, i32 {{size}}, i1 false)
              call void @{{symbol}}.fixed(ptr %0, ptr %local, i32 %2)
              call void @llvm.memcpy.p0.p0.i32(ptr %data, ptr %fields, i32 {{size}}, i1 false)
              ret void
            fallback:
              call void @{{symbol}}.generic(ptr %0, ptr %1, i32 %2)
              ret void
            }
            define internal void @{{symbol}}.fixed{{Signature}} alwaysinline {
            {{fast}}}
            define internal void @{{symbol}}.generic{{Signature}} noinline {
            {{body}}}
            """;
    }
}
