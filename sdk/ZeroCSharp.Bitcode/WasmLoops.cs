// Specialize a small, constant-sized array loop before LLVM's SLP pass.
// Keep the original function for every other length. Only match managed
// methods with a known layout and the leaf IR emitted by NativeAOT-LLVM.
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;

namespace ZeroBitcode;

static class WasmLoops
{
    const string Signature = "(ptr %0, ptr %1, i32 %2)";
    const string Throw = "S_P_CoreLib_Internal_Runtime_CompilerHelpers_ThrowHelpers__ThrowNullReferenceException";

    static IEnumerable<string> Candidates(string path)
    {
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        foreach (var loop in ArrayLoops.Candidates(pe))
            yield return $"{loop.Symbol} {loop.Array} {loop.Stride}";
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
        // A bulk copy back can overwrite unrelated fields. Mirror only
        // the stores the managed loop executes, at their actual offsets.
        // Keep the local array for alias analysis and register promotion.
        const string store = @"^  store double (%\d+), ptr (%\d+), align 8$";
        int stores = 0;
        fast = Regex.Replace(fast, store, m =>
        {
            int id = stores++;
            return $$"""
                {{m.Value}}
                  %addr{{id}} = ptrtoint ptr {{m.Groups[2].Value}} to i32
                  %offset{{id}} = sub i32 %addr{{id}}, %base
                  %out{{id}} = getelementptr i8, ptr %original, i32 %offset{{id}}
                  store double {{m.Groups[1].Value}}, ptr %out{{id}}, align 8
                """;
        }, RegexOptions.Multiline);
        if (stores != Regex.Matches(body, @"\bstore\b").Count || !fast.StartsWith("BB01:\n")) return null;
        fast = fast.Replace("BB01:\n", "BB01:\n  %base = ptrtoint ptr %1 to i32\n");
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
              call void @{{symbol}}.fixed(ptr %0, ptr %local, i32 %2, ptr %1)
              ret void
            fallback:
              call void @{{symbol}}.generic(ptr %0, ptr %1, i32 %2)
              ret void
            }
            define internal void @{{symbol}}.fixed(ptr %0, ptr %1, i32 %2, ptr %original) alwaysinline {
            {{fast}}}
            define internal void @{{symbol}}.generic{{Signature}} noinline {
            {{body}}}
            """;
    }
}
