// bflat resolves local calls before the Linux or Windows link step.
// Make the guarded call in a private copy of the program IL, before
// RyuJIT sees the method. The original assembly stays untouched.
using System.ComponentModel;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
using Mono.Cecil.Cil;
using C = Mono.Cecil;

namespace ZeroBitcode;

static class GuardedLoops
{
    public static void Build(string[] args)
    {
        bool wrapped = args.Length == 5 && args[4] is "--fsharp" or "--wrapped";
        bool checkHandlers = args.Length == 7 && args[6] == "--no-handlers";
        if (!wrapped && !checkHandlers && args.Length is not (4 or 6))
            throw new ToolFailure("native-loops", "expected RID ASSEMBLY OUTDIR CLANG [--fsharp | --wrapped | BFLAT ARGS [--no-handlers]]");
        string rid = args[0], input = args[1], dir = args[2], clang = args[3];
        string triple = rid switch
        {
            "linux-arm64" => "aarch64-linux-gnu",
            "linux-x64" => "x86_64-linux-gnu",
            "win-arm64" => "aarch64-pc-windows-msvc",
            "win-x64" => "x86_64-pc-windows-msvc",
            _ => throw new ToolFailure("native-loops", "expected linux-arm64, linux-x64, win-arm64 or win-x64")
        };
        Directory.CreateDirectory(dir);
        string output = Path.Combine(dir, rid.StartsWith("win-") ? "loop.obj" : "loop.o");
        File.Delete(output);
        try
        {
            if (args.Length >= 6)
            {
                // Most programs have no such method. Only recompile a
                // candidate with bflat's target-specific defines.
                using var source = File.OpenRead(input);
                using var probe = new PEReader(source);
                if (!ArrayLoops.Candidates(probe).Any()) return;
                Directory.CreateDirectory(Path.Combine(dir, "input"));
                input = Path.Combine(dir, "input", Path.GetFileNameWithoutExtension(input) + ".Numeric.dll");
                Tools.Run(args[4], ["build-il", "@" + args[5], "-o", input], "reading native C# IL");
            }
            Compile(rid, input, dir, clang, triple, output, wrapped, checkHandlers);
        }
        catch (Exception e) when (e is ToolFailure or Win32Exception or C.AssemblyResolutionException
            or NotSupportedException or BadImageFormatException)
        {
            File.Delete(output);
            Console.Error.WriteLine($"[{rid}] keeping original array loop: {e.Message}");
        }
    }

    static void Compile(string rid, string input, string dir, string clang, string triple, string output, bool wrapped, bool checkHandlers)
    {
        string copy = Path.Combine(dir, Path.GetFileName(input));
        if (Path.GetFullPath(copy) == Path.GetFullPath(input))
            throw new ToolFailure("native-loops", "output must be separate from the input assembly");
        using var stream = File.OpenRead(input);
        using var pe = new PEReader(stream);
        var md = pe.GetMetadataReader();
        foreach (var loop in ArrayLoops.Candidates(pe))
        {
            int count = NativeLoops.ConstantLength(pe, md, loop.Element);
            if (count == 0 || count * loop.Stride > 512) continue;
            string? code = NativeLoops.Lower(pe, md, loop, count, payload: true);
            if (code == null) continue;
            string basename = Path.Combine(dir, "loop");
            string packed = rid.EndsWith("-arm64") ? @"(?m)^\s*f(?:sqrt|mul|div)\s+v\d+\.2d" : @"(?m)^\s*(?:sqrt|mul|div)pd\s";
            string[] target = rid.StartsWith("win-") ? ["-target", triple] : ["-target", triple, "-fPIC"];
            if (!NativeLoops.Vectorize(clang, target, basename, code, packed)) continue;

            using var resolver = new C.DefaultAssemblyResolver();
            resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(input))!);
            using var module = CompilerCaches.ReadWithSymbols(input, resolver);
            if (module.Assembly.Name.HasPublicKey || module.EntryPoint == null) return;
            // bflat roots exports only in the compiled entry assembly.
            // Do not move a program with named exports behind a wrapper.
            if (HasNamedExports(module)) return;
            // ZERO_NATIVE_LOOPS can expose additional C# code. Never let that
            // optional compilation bypass the SDK's exception rewrite.
            if (checkHandlers && module.GetTypes().SelectMany(t => t.Methods)
                .Any(m => m.HasBody && m.Body.HasExceptionHandlers)) return;
            if (!wrapped && !WriteEntry(module, dir)) return;
            var method = (C.MethodDefinition)module.LookupToken(MetadataTokens.GetToken(loop.Method));
            Guard(module, method, "zero_simd_" + loop.Symbol, count);
            // The guard prefixes the loop. Cecil moves source locations
            // with the original instructions, including in outlined methods.
            CompilerCaches.WriteWithSymbols(module, copy);
            Tools.Run(clang, ["-target", triple, "-c", basename + ".s", "-o", output], "assembling the native loop");
            Console.WriteLine($"[{rid}] vectorized {loop.Symbol} for {count} elements");
            return;
        }
    }

    internal static bool HasNamedExports(C.ModuleDefinition module) =>
        module.GetTypes().SelectMany(t => t.Methods).SelectMany(m => m.CustomAttributes)
            .Any(a => a.AttributeType.FullName == "System.Runtime.RuntimeExportAttribute"
                || (a.AttributeType.FullName == "System.Runtime.InteropServices.UnmanagedCallersOnlyAttribute"
                    && a.Fields.Any(f => f.Name == "EntryPoint" && f.Argument.Value is string { Length: > 0 })));

    internal static bool WriteEntry(C.ModuleDefinition module, string dir)
    {
        var entry = module.EntryPoint;
        if (entry.DeclaringType.IsNested || entry.HasGenericParameters || entry.Parameters.Count > 1 ||
            entry.ReturnType.FullName is not ("System.Int32" or "System.Void") ||
            entry.Parameters.Count == 1 && entry.Parameters[0].ParameterType.FullName != "System.String[]") return false;
        string type = entry.DeclaringType.FullName + ", " + module.Assembly.Name.Name;
        if (!Regex.IsMatch(type, @"^[\w.+<>,-]+, [\w.-]+$") || !Regex.IsMatch(entry.Name, @"^[\w<>$]+$")) return false;
        string ret = entry.ReturnType.FullName == "System.Int32" ? "int" : "void";
        string parameters = entry.Parameters.Count == 1 ? "string[] args" : "";
        Files.WriteText(Path.Combine(dir, "Entry.cs"), $$"""
            using System.Runtime.CompilerServices;
            static class ZeroLoopEntry
            {
                [UnsafeAccessor(UnsafeAccessorKind.StaticMethod, Name="{{entry.Name}}")]
                static unsafe extern {{ret}} Run([UnsafeAccessorType("{{type}}")] object type{{(parameters == "" ? "" : ", " + parameters)}});
                static {{ret}} Main({{parameters}})
                {
                    unsafe
                    {
                        {{(ret == "int" ? "return " : "")}}Run(null{{(parameters == "" ? "" : ", args")}});
                    }
                }
            }
            namespace System.Runtime.CompilerServices
            {
                internal enum UnsafeAccessorKind { Constructor, Method, StaticMethod, Field, StaticField }
                [AttributeUsage(AttributeTargets.Method)]
                internal sealed class UnsafeAccessorAttribute : Attribute
                {
                    public UnsafeAccessorAttribute(UnsafeAccessorKind kind) { Kind = kind; }
                    public UnsafeAccessorKind Kind { get; }
                    public string Name { get; set; }
                }
                [AttributeUsage(AttributeTargets.Parameter | AttributeTargets.ReturnValue)]
                internal sealed class UnsafeAccessorTypeAttribute : Attribute
                {
                    public UnsafeAccessorTypeAttribute(string typeName) { TypeName = typeName; }
                    public string TypeName { get; }
                }
            }
            """);
        return true;
    }

    static void Guard(C.ModuleDefinition module, C.MethodDefinition method, string symbol, int count)
    {
        var libc = new C.ModuleReference("libc");
        module.ModuleReferences.Add(libc);
        var types = module.TypeSystem;
        var native = new C.MethodDefinition(symbol,
            C.MethodAttributes.Private | C.MethodAttributes.Static | C.MethodAttributes.PInvokeImpl, types.Void)
        {
            PInvokeInfo = new C.PInvokeInfo(C.PInvokeAttributes.CallConvCdecl, symbol, libc),
            ImplAttributes = C.MethodImplAttributes.PreserveSig
        };
        native.Parameters.Add(new C.ParameterDefinition(types.IntPtr));
        native.Parameters.Add(new C.ParameterDefinition(types.Int32));
        method.DeclaringType.Methods.Add(native);
        var body = method.Body;
        var il = body.GetILProcessor();
        var original = body.Instructions[0];
        var element = ((C.ArrayType)method.Parameters[0].ParameterType).ElementType;
        // Test null before ldlen. The original loop owns empty runs and
        // exceptional inputs. The leaf gets only a pointer to element zero.
        Mono.Cecil.Cil.Instruction[] prefix = [
            il.Create(OpCodes.Ldarg_0), il.Create(OpCodes.Brfalse, original),
            il.Create(OpCodes.Ldarg_1), il.Create(OpCodes.Ldc_I4_0), il.Create(OpCodes.Ble, original),
            il.Create(OpCodes.Ldarg_0), il.Create(OpCodes.Ldlen), il.Create(OpCodes.Conv_I4),
            il.Create(OpCodes.Ldc_I4, count), il.Create(OpCodes.Bne_Un, original),
            il.Create(OpCodes.Ldarg_0), il.Create(OpCodes.Ldc_I4_0), il.Create(OpCodes.Ldelema, element),
            il.Create(OpCodes.Conv_I), il.Create(OpCodes.Ldarg_1), il.Create(OpCodes.Call, native), il.Create(OpCodes.Ret)
        ];
        foreach (var ins in prefix) il.InsertBefore(original, ins);
    }
}
