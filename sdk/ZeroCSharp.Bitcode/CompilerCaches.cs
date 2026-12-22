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
                File.Copy(assembly, copy, overwrite: true);
            return copy;
        }).ToArray();
    }

    // False if the assembly has no such code: nothing is written then.
    static bool Change(string assembly, string output, MethodDefinition next, IAssemblyResolver resolver)
    {
        // The debug information (in the assembly itself, from bflat) moves
        // with the code: a debugger on a board reads it.
        using var module = ModuleDefinition.ReadModule(assembly, new ReaderParameters
        {
            AssemblyResolver = resolver,
            ReadSymbols = true,
            SymbolReaderProvider = new DefaultSymbolReaderProvider(throwIfNoSymbol: false),
        });
        MethodReference? call = null;
        foreach (TypeDefinition type in module.GetTypes())
            foreach (MethodDefinition method in type.Methods)
            {
                // Static constructors make their objects on the heap already.
                if (!method.HasBody || (method.IsConstructor && method.IsStatic))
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
        for (int i = 0; i + 4 < code.Count; i++)
        {
            if (code[i].OpCode != OpCodes.Ldsfld || code[i + 1].OpCode != OpCodes.Dup
                || (code[i + 2].OpCode != OpCodes.Brtrue && code[i + 2].OpCode != OpCodes.Brtrue_S) || code[i + 3].OpCode != OpCodes.Pop)
                continue;
            var cache = (FieldReference)code[i].Operand;
            IL? store = ((IL)code[i + 2].Operand).Previous;
            if (IsCompilerCache(cache) && store?.OpCode == OpCodes.Stsfld && store.Previous.OpCode == OpCodes.Dup
                && ((FieldReference)store.Operand).FullName == cache.FullName)
                places.Add(code[i + 4]);
        }
        return places;
    }

    // Names C# code can't have.
    static bool IsCompilerCache(FieldReference field)
    {
        string type = field.DeclaringType.Name;
        return type is "<>O" or "<PrivateImplementationDetails>"
            || (type.StartsWith("<>c", StringComparison.Ordinal) && field.Name.StartsWith("<>9__", StringComparison.Ordinal));
    }
}
