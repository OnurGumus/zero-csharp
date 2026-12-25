// zero-bitcode compiler-caches CORE.dll OUTDIR ASSEMBLY.dll...
//
// Copies the assemblies to OUTDIR, for NativeAOT-LLVM to compile. In the
// copies, each object that the C# compiler makes the first time the code runs
// and keeps in a hidden static field (a lambda that captures nothing, a static
// method used as a delegate, the array behind some constant ReadOnlySpans) is
// made after a call to zerocore's CompilerCache.NextObject, which keeps it out
// of an object scope's arena:
//
//     ldsfld <>c.<>9__0_0
//     dup
//     brtrue.s done
//     pop
//     call System.Runtime.CompilerCache.NextObject()    <- added
//     ldsfld <>c.<>9
//     ldftn <>c.<Main>b__0_0
//     newobj Func<int, int>
//     dup
//     stsfld <>c.<>9__0_0
//     done:
//
// zerocore/Runtime/CompilerCache.cs says why. For native programs bflat does
// the same while compiling (the fork's CompilerCacheILProvider.cs): keep the
// two alike.
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;
using IL = Mono.Cecil.Cil.Instruction;

namespace ZeroBitcode;

static class CompilerCaches
{
    public static void Command(string[] args)
    {
        if (args.Length < 3)
            throw new ToolFailure("zero-bitcode", "usage: zero-bitcode compiler-caches CORE.dll OUTDIR ASSEMBLY.dll...");
        Copy(args[0], args[1], args[2..]);
    }

    /// <summary>Copies the assemblies to the folder, and returns the copies' paths.</summary>
    public static string[] Copy(string core, string folder, IReadOnlyList<string> assemblies)
    {
        Directory.CreateDirectory(folder);
        using var system = ModuleDefinition.ReadModule(core);
        MethodDefinition? next = system.GetType("System.Runtime.CompilerCache")?.Methods.Single(m => m.Name == "NextObject");
        using var resolver = new DefaultAssemblyResolver();
        foreach (string directory in assemblies.Prepend(core).Select(a => Path.GetDirectoryName(Path.GetFullPath(a))!).Distinct())
            resolver.AddSearchDirectory(directory);
        return assemblies.Select(assembly =>
        {
            string copy = Path.Combine(folder, Path.GetFileName(assembly));
            if (next == null || !Change(assembly, copy, next, resolver))
                CopyWithSymbols(assembly, copy);
            return copy;
        }).ToArray();
    }

    public static void CopyWithSymbols(string assembly, string copy)
    {
        // (Not File.Copy: ModuleInitializers.Drop says why.)
        File.WriteAllBytes(copy, File.ReadAllBytes(assembly));
        string symbols = Path.ChangeExtension(assembly, ".pdb");
        if (File.Exists(symbols))
            File.WriteAllBytes(Path.ChangeExtension(copy, ".pdb"), File.ReadAllBytes(symbols));
    }

    // bflat embeds debug information. fsc and csc also write sidecar PDBs.
    public static ModuleDefinition ReadWithSymbols(string assembly, IAssemblyResolver resolver) =>
        ModuleDefinition.ReadModule(assembly, new ReaderParameters
        {
            AssemblyResolver = resolver,
            ReadSymbols = true,
            SymbolReaderProvider = new DefaultSymbolReaderProvider(throwIfNoSymbol: false),
            ThrowIfSymbolsAreNotMatching = false, // a .pdb of another build
        });

    // False if the assembly has no such code: nothing is written then.
    static bool Change(string assembly, string output, MethodDefinition next, IAssemblyResolver resolver)
    {
        using var module = ReadWithSymbols(assembly, resolver);
        MethodReference? call = null;
        foreach (TypeDefinition type in module.GetTypes())
            foreach (MethodDefinition method in type.Methods)
            {
                // Static constructors make their objects on the heap already, and
                // ILC can run them at build time only without the call. But not
                // one that opens a scope of its own (using keeps it in a local).
                if (!method.HasBody || (method.IsConstructor && method.IsStatic
                    && !method.Body.Variables.Any(v => v.VariableType.Name.EndsWith("Scope", StringComparison.Ordinal))))
                    continue;
                List<IL> places = Places(method.Body.Instructions);
                if (places.Count == 0)
                    continue;
                call ??= module.Assembly.Name.Name == next.Module.Assembly.Name.Name
                    ? module.GetType(next.DeclaringType.FullName).Methods.Single(m => m.Name == next.Name)
                    : module.ImportReference(next);
                // Long branches while the code moves, and short ones again after.
                method.Body.SimplifyMacros();
                ILProcessor il = method.Body.GetILProcessor();
                foreach (IL place in places)
                    il.InsertBefore(place, IL.Create(OpCodes.Call, call));
                method.Body.OptimizeMacros();
            }
        if (call == null)
            return false;
        WriteWithSymbols(module, output);
        return true;
    }

    /// <summary>Writes the assembly, with its debug information if it was read with it.</summary>
    public static void WriteWithSymbols(ModuleDefinition module, string output)
    {
        // Cecil sizes the debug information's header by the assembly's own
        // version text. bflat's is empty (zerocore gives none), and the header
        // then loses its last name, which makes the whole of it unreadable.
        module.RuntimeVersion = "v4.0.30319";
        module.Write(output, new WriterParameters { WriteSymbols = module.HasSymbols });
    }

    // The first instruction of each piece of code that makes such an object.
    static List<IL> Places(IList<IL> code)
    {
        var places = new List<IL>();
        for (int i = 0; i + 2 < code.Count; i++)
        {
            // ldsfld; dup; brtrue; pop, or ldsfld; brtrue when nothing uses
            // the object (Func<int, int> unused = Method;).
            if (code[i].OpCode != OpCodes.Ldsfld)
                continue;
            bool used = code[i + 1].OpCode == OpCodes.Dup;
            IL branch = code[used ? i + 2 : i + 1];
            if ((branch.OpCode != OpCodes.Brtrue && branch.OpCode != OpCodes.Brtrue_S) || (used && branch.Next?.OpCode != OpCodes.Pop))
                continue;
            var cache = (FieldReference)code[i].Operand;
            IL? first = used ? branch.Next.Next : branch.Next;
            if (first == null || !IsCompilerCache(cache))
                continue;
            // The store isn't always the last thing before the target: in
            // b ? x => 1 : x => 2, the first one's is where both end.
            for (IL? next = first; next != null && next != branch.Operand; next = next.Next)
            {
                if (next.OpCode != OpCodes.Stsfld || ((FieldReference)next.Operand).FullName != cache.FullName)
                    continue;
                places.Add(first);
                break;
            }
        }
        return places;
    }

    // Names C# code can't have: <>c and <>c__1`1 (lambdas), <>O and
    // <Method>O__1_0`1 (static methods), <PrivateImplementationDetails>
    // (arrays). Not a file-local type's <File>F0123__Name: its fields are the
    // program's.
    static bool IsCompilerCache(FieldReference field)
    {
        string type = field.DeclaringType.Name;
        return type.StartsWith("<>", StringComparison.Ordinal) || type == "<PrivateImplementationDetails>"
            || (type.StartsWith('<') && type.Contains(">O__", StringComparison.Ordinal));
    }
}
