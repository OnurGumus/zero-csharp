// On Apple Silicon bflat and clang share the calling convention for
// static void Run(T[], int). Keep RyuJIT's method as the fallback, and
// specialize direct calls when clang can pack independent operations.
using System.ComponentModel;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using static ZeroBitcode.NativeLoops;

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

            string[] target = ["-arch", "arm64", "-mmacosx-version-min=12.0"];
            if (!Vectorize(clang, target, obj + ".loops", code, @"(?m)^\s*f(?:mul|div|sqrt)\.2d\s")) continue;
            Tools.Run(clang, [.. target, "-c", obj + ".loops.s", "-o", output], "assembling the vectorized loop");
            File.WriteAllBytes(obj, redirected);
            Console.WriteLine($"[mac]   vectorized {loop.Symbol} for {count} elements");
            return;
        }
    }
}
