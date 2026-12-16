// A WebAssembly module from IL (ZeroTarget=wasm), as ./build.sh --wasm builds
// one:
//
//   zero-bitcode wasm-bitcode IN.dll OUTDIR CORE.dll [REF.dll...] [--feature:NAME=VALUE...] [--page] [--debug]
//       NativeAOT-LLVM, as for the C64 (C64.cs) but optimized for speed.
//       CORE.dll is zerocore's WebAssembly build (-d WASM -d WASI -d WASM_SIMD). On a
//       Mac it runs in a Linux container. --page: a page module (below): IN.dll's
//       [UnmanagedCallersOnly(EntryPoint = ...)] methods are compiled and
//       their names written to OUTDIR/exports.txt.
//
//   zero-bitcode wasm-link OBJDIR NAME RUNTIMEDIR OUT.wasm [--page] [--debug] [--wasi-sdk DIR]
//       The WASI SDK's clang: the bitcode in OBJDIR -> OUT.wasm, linked with
//       RUNTIMEDIR's runtime.c and catch.s (zerocore's native half), simd.c
//       (simd128 kernels) and WASI's C library. --page links a WASI reactor instead of
//       a command: RUNTIMEDIR's reactor.c is its zero_start, which runs Main,
//       and the module stays loaded after Main returns, for a web page to call
//       its exports (web/zero-dom.js); each name in exports.txt is exported.
//
//   --debug on both steps keeps the source locations from the input PDB
//   as DWARF in the module. Skip loop rewriting and optimization so that
//   source breakpoints and stepping follow the original code.
//
//   zero-bitcode wasm-run PROGRAM.wasm [-- ARG...]
//       Runs a module with wasmtime, which may read and write the current
//       directory, as ./run.sh --wasm does. Its exit code is the program's.
//
// The WASI SDK and wasmtime come from the cache (Tools.cs), downloaded on the
// first build; NativeAOT-LLVM too.
using System.Diagnostics;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ZeroBitcode;

static class WasmBuild
{
    static ToolFailure Fail(string message) => new("zero-bitcode", message);

    public static void Bitcode(string[] args)
    {
        bool page = args.Contains("--page");
        bool debug = args.Contains("--debug");
        string[] rest = args.Where(a => a != "--page" && a != "--debug").ToArray();
        if (rest.Length < 3)
            throw Fail("usage: zero-bitcode wasm-bitcode IN.dll OUTDIR CORE.dll [REF.dll...] [--feature:NAME=VALUE...] [--page] [--debug]");
        string name = Path.GetFileNameWithoutExtension(rest[0]);
        string outDir = Path.GetFullPath(rest[1]);
        string[] extra = page
            ? [$"--generateunmanagedentrypoints:{name}", $"--exportsfile:{Path.Combine(outDir, "exports.txt")}", "--export-unmanaged-entrypoints"]
            : [];
        C64.Bitcode(rest, "wasm-bitcode", debug ? "-g" : "-O", extra: extra);
        if (debug)
            SaveTypeNames(outDir, rest.Skip(2).Where(p => !p.StartsWith("--feature:")).Prepend(rest[0]));
        else
            WasmLoops.Plan(outDir, rest.Skip(3).Where(p => !p.StartsWith("--feature:")).Prepend(rest[0]));
    }

    // Use the same ILC name rules as debug-statics. Guessing where to
    // split a symbol on '_' loses underscores in user-defined type names.
    static void SaveTypeNames(string directory, IEnumerable<string> assemblies)
    {
        var candidates = new List<(string Symbol, string Name)>();
        foreach (string path in assemblies)
        {
            using var pe = new PEReader(File.OpenRead(path));
            var md = pe.GetMetadataReader();
            string module = Assemblies.ModuleName(md.GetString(md.GetAssemblyDefinition().Name));
            foreach (var handle in md.TypeDefinitions)
            {
                var type = md.GetTypeDefinition(handle);
                string name = md.GetString(type.Name);
                if (!Regex.IsMatch(name, @"^[A-Za-z_]\w*$")) continue;
                string symbol = Assemblies.Mangled(md, handle, module);
                candidates.Add((symbol, name));
            }
        }
        // Two distinct DWARF types with the same name could resolve to
        // each other's definitions. Leave ambiguous names qualified.
        var names = candidates.GroupBy(t => t.Name).Where(g => g.Count() == 1)
            .Select(g => g.Single()).GroupBy(t => t.Symbol).Where(g => g.Count() == 1)
            .ToDictionary(g => g.Key, g => g.Single().Name);
        names["System_String"] = "string";
        names["System_Object"] = "object";
        File.WriteAllText(Path.Combine(directory, "debug-types.json"), JsonSerializer.Serialize(names));
    }

    static string DisplayType(string name, Dictionary<string, string> names)
    {
        var match = Regex.Match(name, @"^(S_P_CoreLib_System_(ReadOnlySpan|Span)_1|__Array)<(\w+)>$");
        if (!match.Success) return names.GetValueOrDefault(name, name);
        string arg = match.Groups[3].Value;
        string element = arg switch
        {
            "Bool" or "Boolean" => "bool", "Char" => "char",
            "UInt8" or "Byte" => "byte", "Int8" or "SByte" => "sbyte",
            "Int16" => "short", "UInt16" => "ushort", "Int32" => "int", "UInt32" => "uint",
            "Int64" => "long", "UInt64" => "ulong", "Single" => "float", "Double" => "double",
            "IntPtr" => "nint", "UIntPtr" => "nuint", "String" => "string", "Object" => "object",
            _ => names.GetValueOrDefault(arg, arg)
        };
        return match.Groups[1].Value == "__Array" ? element + "[]" : $"{match.Groups[2].Value}<{element}>";
    }

    // Apply the same names to forward declarations and definitions. Only
    // edit DWARF display names, never symbols, linkage names or offsets.
    static string DebugSource(string clang, string bc, Dictionary<string, string> names)
    {
        string ir = bc + ".debug.ll";
        Tools.Run(clang, [bc, "-target", "wasm32-unknown-wasip2", "-S", "-emit-llvm", "-o", ir],
            "reading WebAssembly debug types");
        string source = File.ReadAllText(ir);
        const string type = """(?<=!DICompositeType\(tag: DW_TAG_(?:structure|enumeration)_type, name: ")[^"]+(?=")""";
        const string property = """(?<=!DIDerivedType\(tag: DW_TAG_member, name: ")<([^"<>]+)>k__BackingField(?=")""";
        string updated = Regex.Replace(source, type, m => DisplayType(m.Value, names));
        updated = Regex.Replace(updated, property, "$1");
        if (updated == source)
            return bc;
        File.WriteAllText(ir, updated);
        return ir;
    }

    public static void Link(string[] args)
    {
        bool page = false, debug = false;
        string? wasiSdk = null;
        var positional = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--page")
                page = true;
            else if (args[i] == "--debug")
                debug = true;
            else if (args[i] == "--wasi-sdk" && i + 1 < args.Length)
                wasiSdk = args[++i];
            else
                positional.Add(args[i]);
        }
        if (positional.Count != 4)
            throw Fail("usage: zero-bitcode wasm-link OBJDIR NAME RUNTIMEDIR OUT.wasm [--page] [--debug] [--wasi-sdk DIR]");
        string objDir = Path.GetFullPath(positional[0]);
        string name = positional[1];
        string runtimeDir = Path.GetFullPath(positional[2]);
        string output = Path.GetFullPath(positional[3]);
        string clang = Path.Combine(wasiSdk ?? Tools.WasiSdkFolder(), "bin", OperatingSystem.IsWindows() ? "clang.exe" : "clang");

        string map = Path.Combine(objDir, "debug-types.json");
        var names = debug && File.Exists(map)
            ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(map))!
            : new Dictionary<string, string>();
        string[] parts = Directory.GetFiles(objDir, name + ".*.bc");
        if (!debug && File.Exists(Path.Combine(objDir, "array-loops")))
        {
            foreach (string part in parts)
            {
                var bytes = File.ReadAllBytes(part).AsSpan();
                if (bytes.IndexOf("llvm.sqrt.f64"u8) >= 0 || bytes.IndexOf("RhpNewArrayFastAlign8"u8) >= 0)
                    Tools.Run(clang, [part, "-target", "wasm32-unknown-wasip2", "-S", "-emit-llvm",
                        "-o", part + ".loops.ll"], "reading numeric loops");
            }
            WasmLoops.Prepare(objDir);
        }

        // The code, one bitcode file per part. A larger unroll budget than
        // -O2's, as build.sh gives it: the null check on every ref into an
        // array (#407) makes a loop look bigger than it is.
        foreach (string bc in parts)
        {
            if (debug)
            {
                Tools.Run(clang, [DebugSource(clang, bc, names), "-c", "-o", Path.ChangeExtension(bc, ".o"),
                    "-target", "wasm32-unknown-wasip2", "-O0", "-g"], "compiling the program with debug information");
                continue;
            }
            if (File.Exists(bc + ".simd.ll"))
            {
                string[] flags = ["-target", "wasm32-unknown-wasip2", "-O3", "-msimd128", "-ffp-contract=off",
                    "-mllvm", "-combiner-global-alias-analysis=false", "-mllvm", "-disable-lsr",
                    "-mllvm", "-unroll-threshold=2000"];
                Tools.Run(clang, [.. flags, "-fno-slp-vectorize", "-fno-vectorize", "-emit-llvm", "-c",
                    bc + ".simd.ll", "-o", bc + ".unrolled"], "unrolling numeric loops");
                Tools.Run(clang, [.. flags, "-x", "ir", bc + ".unrolled", "-c", "-o", Path.ChangeExtension(bc, ".o")],
                    "vectorizing numeric loops");
                continue;
            }
            Tools.Run(clang, [bc, "-c", "-o", Path.ChangeExtension(bc, ".o"), "-target", "wasm32-unknown-wasip2", "-O2",
                "-mllvm", "-combiner-global-alias-analysis=false", "-mllvm", "-disable-lsr",
                "-mllvm", "-unroll-threshold=500"], "compiling the program's code");
        }
        // The data: a WebAssembly object file already.
        File.Copy(Path.Combine(objDir, name + ".bc"), Path.Combine(objDir, name + ".data.o"), overwrite: true);
        // simd128 is in every WebAssembly engine since 2021 (Chrome 91,
        // Firefox 89, Safari 16.4, wasmtime, Node 16.4).
        Tools.Run(clang, ["-target", "wasm32-wasip1", "-O2", "-msimd128", "-c", Path.Combine(runtimeDir, "simd.c"),
            "-o", Path.Combine(objDir, "simd.o")], "compiling simd.c");

        // Assemble separately. With the debug link's -g, clang tries to emit
        // line information for the tag section and fails in the assembler.
        Tools.Run(clang, ["-target", "wasm32-wasip1", "-mexception-handling", "-c", Path.Combine(runtimeDir, "catch.s"),
            "-o", Path.Combine(objDir, "zero-catch.o")], "assembling catch.s");

        // The program's code is compiled for wasip2, the triple NativeAOT-LLVM
        // generated it for; simd.c and the link are wasip1, as in build.sh: a
        // WASI 0.2 exit only says success or failure, and a program's exit
        // code must reach the caller. Both are wasm32 objects with the same C
        // ABI; the triple only picks the C library and start files the link
        // uses, and --fatal-warnings below turns a mismatched signature into
        // an error.
        var link = new List<string> { "-target", "wasm32-wasip1", "-Os" };
        link.AddRange(Directory.GetFiles(objDir, "*.o").Order(StringComparer.Ordinal));
        link.Add(Path.Combine(runtimeDir, "runtime.c"));
        if (page)
        {
            link.AddRange(["-mexec-model=reactor", Path.Combine(runtimeDir, "reactor.c")]);
            string exports = Path.Combine(objDir, "exports.txt");
            if (File.Exists(exports))
            {
                foreach (string line in File.ReadAllLines(exports))
                {
                    if (line.Trim().Length > 0)
                        link.Add($"-Wl,--export={line.Trim()}");
                }
            }
        }
        // --no-stack-first: WASI SDK 34 puts the stack first by default, which
        // clashes with the 1 KB global base. --fatal-warnings: a signature in
        // runtime.c that no longer matches what NativeAOT-LLVM's code calls
        // would otherwise only be a warning, and a trap when it runs.
        link.AddRange(["-lm", "-o", output, "-Wl,--no-stack-first", "-Wl,--global-base=1024", "-Wl,-z,stack-size=1048576",
            debug ? "-g" : "-Wl,--strip-all", "-Wl,--gc-sections", "-Wl,--fatal-warnings"]);
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        Tools.Run(clang, link, "linking the module");
    }

    public static int Run(string[] args)
    {
        int dashes = Array.IndexOf(args, "--");
        string[] mine = dashes < 0 ? args : args[..dashes];
        string[] programArgs = dashes < 0 ? [] : args[(dashes + 1)..];
        if (mine.Length != 1)
            throw Fail("usage: zero-bitcode wasm-run PROGRAM.wasm [-- ARG...]");
        string program = Path.GetFullPath(mine[0]);
        if (!File.Exists(program))
            throw Fail($"no {program}: build the program first");
        string wasmtime = Path.Combine(Tools.WasmtimeFolder(), OperatingSystem.IsWindows() ? "wasmtime.exe" : "wasmtime");
        var info = new ProcessStartInfo(wasmtime) { ArgumentList = { "run", "--dir=.", program } };
        foreach (string arg in programArgs)
            info.ArgumentList.Add(arg);
        using Process process = Process.Start(info) ?? throw Fail($"couldn't start {wasmtime}");
        process.WaitForExit();
        return process.ExitCode;
    }
}
