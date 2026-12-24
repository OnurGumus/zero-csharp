// A C64 program from IL, in two steps:
//
//   zero-bitcode c64-bitcode IN.dll OUTDIR CORE.dll [REF.dll...]
//       NativeAOT-LLVM: IN.dll -> OUTDIR/<name>.bc (the data, a WebAssembly
//       object file), OUTDIR/<name>.<n>.bc (the code) and maybe
//       OUTDIR/<name>.external.o. CORE.dll is zerocore built for bitcode
//       targets (-d WASM). On a Mac it runs in a Linux container. ILC's
//       output goes to OUTDIR/ilc.log, with --verbose: it says why ILC
//       couldn't run a static constructor while compiling, for the SDK's
//       [Comptime] check (ZERO017), which finds the static constructors
//       that are left in the linked program's symbols (ILC's map lists no
//       methods when it compiles to bitcode).
//
//   zero-bitcode c64-link OBJDIR NAME RUNTIME.c OUT.prg [--llvm-mos DIR] [--source FILE.c|FILE.s ...] [--include DIR ...]
//                         [--libm DIR] [--shadow-stack BYTES] [--stack-reserve BYTES] [--fast-multiply] [--stack-check 1|2]
//       llvm-mos: the bitcode in OBJDIR -> OUT.prg, through ll2mos and
//       wasm2mos, linked with RUNTIME.c (c64/runtime.c, zerocore's native
//       half), musl's math functions from --libm (efi/libm; by default a
//       libm folder beside RUNTIME.c, as the SDK ships it) and llvm-mos's C
//       library. --shadow-stack sizes the stack
//       compiled C# keeps object references on (2048 by default);
//       --stack-reserve the room the heap leaves for the 6502's soft stack
//       (1024 by default); --fast-multiply multiplies 32-bit numbers with a
//       1 KB table of quarter squares, about twice as fast; --stack-check
//       measures how deep the stacks went (zerocore/native/stack-check.h).
//
// Tools come from the cache (Tools.cs) unless given.
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace ZeroBitcode;

static class C64
{
    static ToolFailure Fail(string message) => new("zero-bitcode", message);

    // A size in bytes, as given: a whole number from 64 to 32768.
    static int Bytes(string text) =>
        int.TryParse(text, out int bytes) && bytes >= 64 && bytes <= 32768
            ? bytes
            : throw Fail($"'{text}' isn't a size in bytes (64 to 32768)");

    // ---- NativeAOT-LLVM -----------------------------------------------------------

    // optimize: --Os for the C64 (50 KB for everything), -O for the
    // microcontrollers (Arm.cs), whose flash has room for speed, and for the
    // GPU; entryPoints: also compile IN.dll's [RuntimeExport] methods, called
    // or not (the GPU's kernels); extra: more of ILC's arguments (WasmBuild.cs's
    // for a page module's exports); initializers: whether the target runs
    // [ModuleInitializer] methods.
    public static void Bitcode(string[] args, string command = "c64-bitcode", string optimize = "--Os", bool entryPoints = false,
        IEnumerable<string>? extra = null, bool initializers = true)
    {
        if (args.Length < 3)
            throw Fail($"usage: zero-bitcode {command} IN.dll OUTDIR CORE.dll [REF.dll...] [--feature:NAME=VALUE...]");
        string input = Path.GetFullPath(args[0]);
        string outDir = Path.GetFullPath(args[1]);
        string core = Path.GetFullPath(args[2]);
        // (Arguments starting --feature: are ILC's feature switches.)
        string[] features = args[3..].Where(a => a.StartsWith("--feature:")).ToArray();
        string[] references = args[3..].Where(a => !a.StartsWith("--feature:")).Select(Path.GetFullPath).ToArray();
        string name = Path.GetFileNameWithoutExtension(input);
        string ilcFolder = Tools.Ilc();

        // Emptied rather than deleted: Docker Desktop can briefly hold a folder
        // it mounted for the last build, and then refuses to let it go.
        Directory.CreateDirectory(outDir);
        foreach (string file in Directory.GetFiles(outDir))
            File.Delete(file);
        foreach (string folder in Directory.GetDirectories(outDir))
            Directory.Delete(folder, recursive: true);

        if (!initializers)
        {
            string copies = Path.Combine(outDir, "il");
            input = ModuleInitializers.Drop(input, copies);
            references = references.Select(r => ModuleInitializers.Drop(r, copies)).ToArray();
        }
        string[] assemblies = CompilerCaches.Copy(core, Path.Combine(outDir, "assemblies"), [input, core, .. references]);
        input = assemblies[0];
        core = assemblies[1];
        references = assemblies[2..];

        // As ./build.sh compiles for the C64 and the microcontrollers
        // (compile_bitcode); [DllImport("libc")] and ("libm.so.6") bound at
        // link time.
        var ilcArgs = new List<string> { input };
        foreach (string reference in references)
            ilcArgs.AddRange(["-r", reference]);
        ilcArgs.AddRange(["-r", core, "--reflectiondata:none",
            "--generateunmanagedentrypoints:System.Private.CoreLib",
            "--targetos:wasi", "--targetarch:wasm", optimize, "--wasm-global-base:1024",
            "--codegenopt:Target=wasm32-unknown-wasip2", "--codegenopt:LlvmExceptionHandlingModel=emulated",
            "--directpinvoke:libc", "--directpinvoke:libm.so.6"]);
        if (entryPoints)
            ilcArgs.Add($"--generateunmanagedentrypoints:{name}");
        else
            ilcArgs.Add("--verbose");
        ilcArgs.AddRange(features);
        if (extra != null)
            ilcArgs.AddRange(extra);
        ilcArgs.Add($"-o:{Path.Combine(outDir, name + ".bc")}");
        if (OperatingSystem.IsMacOS())
        {
            // Microsoft publishes no NativeAOT-LLVM for Apple Silicon: Linux
            // arm64's runs in a container, with every folder it reads or
            // writes mounted at the same path, so paths need no translating.
            CheckDocker();
            var docker = new List<string> { "run", "--rm" };
            var folders = new[] { ilcFolder, outDir, Path.GetDirectoryName(input)!, Path.GetDirectoryName(core)! }
                .Concat(references.Select(r => Path.GetDirectoryName(r)!))
                // outDir's folders come with it. Mounted on their own, Docker
                // Desktop could refuse the next build to delete them (above).
                .Where(folder => !folder.StartsWith(outDir + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                .Distinct(StringComparer.Ordinal);
            foreach (string folder in folders)
                docker.AddRange(["-v", $"{folder}:{folder}"]);
            // The tools are Linux arm64 builds: say so, or a local ubuntu:24.04
            // pulled for amd64 (for another tool) would run them under emulation,
            // which fails with "no such file or directory".
            docker.AddRange(["--platform", "linux/arm64", "ubuntu:24.04"]);
            docker.Add(Path.Combine(ilcFolder, "tools", "ilc"));
            docker.AddRange(ilcArgs);
            RunLogged("docker", docker, Path.Combine(outDir, "ilc.log"), "NativeAOT-LLVM (in Docker)");
        }
        else
        {
            string ilc = Path.Combine(ilcFolder, "tools", OperatingSystem.IsWindows() ? "ilc.exe" : "ilc");
            RunLogged(ilc, ilcArgs, Path.Combine(outDir, "ilc.log"), "NativeAOT-LLVM");
        }
    }

    public static void CheckDocker()
    {
        bool running;
        try
        {
            var info = new ProcessStartInfo("docker") { RedirectStandardOutput = true, RedirectStandardError = true };
            info.ArgumentList.Add("info");
            using Process process = Process.Start(info)!;
            process.StandardOutput.ReadToEnd();
            process.StandardError.ReadToEnd();
            process.WaitForExit();
            running = process.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            throw Fail("building for the C64, a microcontroller, WebAssembly or the GPU on a Mac needs Docker, to run NativeAOT-LLVM's Linux build. "
                       + "Install Docker Desktop, or a free alternative such as Colima (brew install colima docker) or Podman, and start it.");
        }
        if (!running)
            throw Fail("Docker is installed but not running: start Docker Desktop (or colima start, or podman machine start) and build again.");
    }

    public static void RunLogged(string program, IEnumerable<string> arguments, string log, string what)
    {
        var info = new ProcessStartInfo(program) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in arguments)
            info.ArgumentList.Add(argument);
        using Process process = Process.Start(info) ?? throw Fail($"couldn't start {program}");
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        string errors = process.StandardError.ReadToEnd();
        process.WaitForExit();
        File.WriteAllText(log, output.Result + errors);
        // With --verbose, without its lines ("ILC: Compiling 13 methods..."),
        // which are for the [Comptime] check, not for reading: errors and
        // warnings stay, and the log has the rest.
        bool verbose = arguments.Contains("--verbose");
        string said = !verbose ? output.Result : string.Join('\n', output.Result.Split('\n').Where(line => !line.StartsWith("ILC: ")
            || line.Contains("error", StringComparison.OrdinalIgnoreCase) || line.Contains("warning", StringComparison.OrdinalIgnoreCase)));
        if (process.ExitCode != 0)
            throw Fail($"{what} failed (all it said: {log}):\n{said}{errors}");
    }

    // ---- llvm-mos -----------------------------------------------------------------

    // target: the C64, or another 6502 machine (MosTarget.cs).
    public static void Link(string[] args, MosTarget? target = null)
    {
        target ??= new MosTarget();
        string? llvmMos = null;
        var positional = new List<string>();
        // The program's own C or assembly (ZeroNativeSource in a project): 6502
        // code for what the IL is too big or too slow for, compiled and
        // optimized with the rest.
        var sources = new List<string>();
        var searched = new List<string>();
        string? deps = null;
        // The memory a program keeps for its two stacks, when it says how
        // much: its heap gets the rest.
        var sizes = new List<string>();
        string? libm = null;
        bool stackCheck = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--llvm-mos" && i + 1 < args.Length)
                llvmMos = args[++i];
            else if (args[i] == "--libm" && i + 1 < args.Length)
                libm = Path.GetFullPath(args[++i]);
            // Its .include looks in its own folder too (clang's assembler
            // looks only in -I folders and where it runs).
            else if (args[i] == "--source" && i + 1 < args.Length)
            {
                string source = Path.GetFullPath(args[++i]);
                sources.Add(source);
                sizes.Add($"-I{Path.GetDirectoryName(source)}");
                searched.Add(Path.GetDirectoryName(source)!);
            }
            // A folder the sources' #include and .include look in.
            else if (args[i] == "--include" && i + 1 < args.Length)
            {
                string folder = Path.GetFullPath(args[++i]);
                sizes.Add($"-I{folder}");
                searched.Add(folder);
            }
            // The file to list what the sources include in, for the SDK's
            // incremental build.
            else if (args[i] == "--deps" && i + 1 < args.Length)
                deps = Path.GetFullPath(args[++i]);
            // A folder of the project's that the compiler must see (only
            // where it runs in a container, which the C64's doesn't).
            else if (args[i] == "--mount" && i + 1 < args.Length)
                i++;
            else if (args[i] == "--shadow-stack" && i + 1 < args.Length)
                sizes.Add($"-DZERO_SHADOW_STACK={Bytes(args[++i])}");
            else if (args[i] == "--stack-reserve" && i + 1 < args.Length)
                sizes.Add($"-Wl,--defsym,__stack_reserve_size={Bytes(args[++i])}");
            else if (args[i] == "--fast-multiply")
                sizes.Add("-DZERO_FAST_MULTIPLY");
            // The stack check (zerocore/native/stack-check.h, which must sit
            // in the runtime's folder or in ../zerocore/native next to it):
            // 1 stops a program that left less than an eighth of a stack, 2
            // also says how much of each it used.
            else if (args[i] == "--stack-check" && i + 1 < args.Length)
            {
                sizes.Add($"-DZERO_STACK_CHECK={args[++i]}");
                stackCheck = true;
            }
            else
                positional.Add(args[i]);
        }
        if (positional.Count != 4)
            throw Fail($"usage: zero-bitcode {target.Name}-link OBJDIR NAME RUNTIME.c OUT.prg [--llvm-mos DIR] [--source FILE ...] [--include DIR ...] [--deps FILE]");
        string obj = positional[0], name = positional[1], runtime = positional[2], output = positional[3];
        if (stackCheck)
        {
            string here = Path.GetDirectoryName(Path.GetFullPath(runtime))!;
            sizes.Add($"-I{here}");
            sizes.Add($"-I{Path.Combine(here, "..", "zerocore", "native")}");
        }
        llvmMos ??= Tools.LlvmMosFolder();
        string clang = Path.Combine(llvmMos, "bin", OperatingSystem.IsWindows() ? "clang.exe" : "clang");
        libm ??= Path.Combine(Path.GetDirectoryName(Path.GetFullPath(runtime))!, "libm");

        string outDir = Path.Combine(obj, "mos");
        if (Directory.Exists(outDir))
            Directory.Delete(outDir, recursive: true);
        Directory.CreateDirectory(Path.Combine(outDir, "ir"));

        // Bitcode -> text (any target will do for reading it) -> rewritten text.
        var bitcode = Directory.GetFiles(obj, name + ".*.bc")
            .Where(f => Regex.IsMatch(Path.GetFileName(f), @"\.\d+\.bc$"))
            .Order(StringComparer.Ordinal)
            .ToList();
        if (bitcode.Count == 0)
            throw Fail($"no bitcode for {name} in {obj}");
        var ir = new List<string>();
        foreach (string bc in bitcode)
        {
            string ll = Path.Combine(outDir, "ir", Path.GetFileNameWithoutExtension(bc) + ".ll");
            Tools.Run(clang, ["--target=wasm32", "-Wno-override-module", "-S", "-emit-llvm", bc, "-o", ll], $"reading {Path.GetFileName(bc)}");
            ir.Add(ll);
        }
        string[] irFiles = ir.ToArray();
        CheckFatPointers(name, irFiles);
        Ll2Mos.Run(outDir, irFiles);
        Wasm.Convert(Path.Combine(obj, name + ".bc"), Path.Combine(outDir, "data"), new Mos(irFiles));
        CheckFatPointerData(name, Path.Combine(outDir, "data.s"));
        string external = Path.Combine(obj, name + ".external.o");
        if (File.Exists(external))
            Wasm.Convert(external, Path.Combine(outDir, "external"), new Mos(irFiles));

        // One compilation of everything: llvm-mos optimizes the whole program
        // at link time, which is where it decides what can live at fixed
        // addresses instead of on a stack, and makes it a fifth smaller.
        // -Os: there are 50 KB for it all.
        //
        // The 6502 has three registers, and now and then a method made larger
        // by that optimization (others get folded into it) is more than
        // llvm-mos can fit into them: "ran out of registers". The module with
        // that method is then compiled on its own, where the method stays as
        // it was written, and the link is tried again. Other failures of the
        // 6502 backend ("Scavenger spill for register not yet implemented")
        // don't name the method: the link is then run again with the
        // compiler saying which method each step works on, and the last one
        // named is where it stopped.
        var whole = Directory.GetFiles(outDir, "*.ll").Order(StringComparer.Ordinal).ToList();
        var separate = new List<string>();
        var extra = Directory.GetFiles(outDir, "*.s").Order(StringComparer.Ordinal)
            .Concat(new[] { "data.c", "external.c" }.Select(f => Path.Combine(outDir, f)).Where(File.Exists))
            .Concat(sources)
            .Concat(target.MuslMath ? MathObjects(clang, libm, Path.Combine(Path.GetDirectoryName(Path.GetFullPath(obj))!, "libm-mos")) : [])
            .ToList();
        //
        // -mlto-zp=0: no zero page for the optimizer's variables and stack
        // frames. NativeAOT-LLVM checks for null as "address below 1024",
        // so a C# local the 6502 compiler put in the zero page would be null
        // to C# as soon as its address was taken (a NullReferenceException
        // from `&local`, or `fixed`, in a method it proved isn't re-entered).
        string[] mos = ["--config", $"mos-{target.Name}.cfg", "-Os", "-mlto-zp=0", "-Wall", "-Wno-override-module", "-Wno-unused-command-line-argument", .. sizes];
        if (deps != null)
            NativeSources.WriteDependencies(deps, sources, Environment.CurrentDirectory, searched, outDir,
                (source, depFile) => Capture(clang, [.. mos, "-M", "-MT", "x", "-MF", depFile, source]));
        // save-basic.o: by default an llvm-mos program never returns (it has
        // overwritten memory BASIC uses). This saves that memory at the start
        // and puts it back at the end, so the program ends at BASIC's READY.
        string saveBasic = Path.Combine(llvmMos, "mos-platform", "commodore", "lib", "save-basic.o");
        // The soft stack's room: llvm-mos's malloc (and c64/runtime.c's) ends
        // the heap __stack_reserve_size below the stack pointer, but the
        // linker only checks that the program fits. A program whose
        // statics end closer to the stack (at $D000 on the C64) than that has
        // its soft stack run over them: SmallDoubles had 482 bytes and used
        // 672, passing because what it overwrote was the unused top of its
        // shadow stack. Read as one of the inputs, this makes it a link error.
        string[] room = [];
        if (target.ChecksSoftStackRoom)
        {
            room = [Path.Combine(outDir, "room.ld")];
            File.WriteAllText(room[0], "ASSERT(__heap_start + __stack_reserve_size <= __stack, \"ZERO_SOFT_STACK_ROOM\")\n");
        }

        // The target's own compiler options, and what it needs to link again.
        var options = new List<string>();
        var link = new LinkContext(clang, mos, whole, separate, extra, runtime, saveBasic, output, outDir, name, llvmMos);
        target.Prepare(link, options);

        while (true)
        {
            var (code, log) = Capture(clang, [.. mos, .. options, .. whole, .. separate, .. extra, runtime, saveBasic, .. room, "-o", output]);
            File.WriteAllText(Path.Combine(outDir, "link.log"), log);
            if (code == 0)
            {
                if (target.Linked(link, options))
                    continue;
                return;
            }
            if (target.FallBack(link, log))
                return;

            Match registers = Regex.Match(log, @"ran out of registers during register allocation in function '(.*?)'");
            string? method = registers.Success ? registers.Groups[1].Value : null;
            // A crash of the backend (a segmentation fault in the register
            // allocator, seen with an F# hash table lookup) names the
            // function in LLVM's stack dump.
            Match crash = Regex.Match(log, @"Running pass '.*?' on function '@(.*?)'");
            if (method == null && crash.Success)
                method = crash.Groups[1].Value.Trim('"');
            if (method == null && log.Contains("LLVM ERROR", StringComparison.Ordinal))
            {
                var (_, trace) = Capture(clang, [.. mos, .. options, .. whole, .. separate, .. extra, runtime, saveBasic, .. room, "-o", output,
                    "-Wl,-mllvm,-debug-pass=Executions"]);
                MatchCollection steps = Regex.Matches(trace, @"Executing Pass '.*?' on Function '(.*?)'");
                if (steps.Count > 0)
                    method = steps[^1].Groups[1].Value;
            }
            string? module = null;
            if (method != null)
            {
                foreach (string candidate in whole)
                {
                    if (File.ReadLines(candidate).Any(line => line.StartsWith("define ", StringComparison.Ordinal)
                            && (line.Contains($"@{method}(", StringComparison.Ordinal) || line.Contains($"@\"{method}\"(", StringComparison.Ordinal))))
                        module = candidate;
                }
            }
            if (module != null)
            {
                Console.Error.WriteLine($"[{target.Name}]   {name}: {method} is too much for the 6502's registers once optimized with the rest; compiling its module on its own");
                Tools.Run(clang, [.. mos, .. options, "-fno-lto", "-c", module, "-o", module + ".o"], $"compiling {Path.GetFileName(module)}");
                separate.Add(module + ".o");
                whole.Remove(module);
                continue;
            }

            if (log.Contains("ZERO_SOFT_STACK_ROOM", StringComparison.Ordinal))
                throw Fail($"{name} doesn't fit in {target.Memory} memory with room for its soft stack:\n"
                    + "  its code and statics end less than the stack reserve (1024 bytes, or --stack-reserve) below the stack");
            Match tooBig = Regex.Match(log, @"will not fit in region.*?overflowed by (.*)");
            if (tooBig.Success)
            {
                Overflow overflow = target.Overflowed(link, log, options);
                if (overflow == Overflow.Retry)
                    continue;
                if (overflow == Overflow.Done)
                    return;
                string hints = string.Concat(target.Hints.Select(line => "\n  " + line));
                throw Fail($"{name} doesn't fit in {target.Memory} memory:\n  too big by {tooBig.Groups[1].Value.Trim()}{hints}");
            }
            var missing = Regex.Matches(log, @"undefined symbol: cs_([A-Za-z0-9_]*)").Select(m => m.Groups[1].Value).Distinct().Order(StringComparer.Ordinal).ToList();
            if (missing.Count > 0)
                throw Fail($"{name} calls functions {target.Runtime} doesn't have:\n  {string.Join(" ", missing)}\n"
                    + "  (a project's own C or assembly for this target, ZeroNativeSource, can define them, as cs_NAME)");
            if (method != null)
                throw Fail($"{method} is too complex for llvm-mos (the 6502 has three registers). Split it into smaller methods.\n{log}");
            throw Fail($"linking {name} failed:\n{log}");
        }
    }

    // musl's math functions the runtime doesn't have itself (it has floor,
    // ceil, trunc, fabs, fmod, sqrt, and smaller versions of pow and of
    // __rem_pio2_large, sin's reduction of huge arguments, than musl's
    // 6 KB and 2.7 KB of tables): what Math.Sin, Math.Exp and the rest
    // call through c64/runtime.c's cs_ functions. Each file is compiled on
    // its own (musl reuses static names from file to file) into an object
    // the link-time optimizer reads like the rest, so a program keeps only
    // the functions it calls.
    static readonly string[] MathFiles =
    [
        "sin", "cos", "tan", "__sin", "__cos", "__tan", "__rem_pio2",
        "sinf", "cosf", "__sindf", "__cosdf", "__rem_pio2f", "atan2", "atan",
        "exp", "exp_data", "expf", "exp2f_data", "log", "log_data", "log10", "log2", "log2_data",
        "logf", "logf_data", "powf", "powf_data", "rint", "rintf",
        "tanhf", "expm1f", "scalbn",
        "__math_oflow", "__math_uflow", "__math_xflow", "__math_oflowf", "__math_uflowf", "__math_xflowf",
        "__math_divzero", "__math_divzerof", "__math_invalid", "__math_invalidf",
    ];

    // dir: beside the program's object folder, shared by the programs built
    // there; a file is compiled again only when its source is newer.
    static List<string> MathObjects(string clang, string libm, string dir)
    {
        if (!File.Exists(Path.Combine(libm, "sin.c")))
            throw Fail($"no math functions in {libm} (musl's, efi/libm in the repository): pass --libm");
        Directory.CreateDirectory(dir);
        var objects = new List<string>();
        DateTime headers = Directory.GetFiles(libm, "*.h").Concat(Directory.GetFiles(Path.Combine(libm, "include"), "*.h"))
            .Select(File.GetLastWriteTimeUtc).DefaultIfEmpty(DateTime.MinValue).Max();
        foreach (string file in MathFiles)
        {
            string c = Path.Combine(libm, file + ".c"), o = Path.Combine(dir, file + ".o");
            if (!File.Exists(o) || File.GetLastWriteTimeUtc(o) < File.GetLastWriteTimeUtc(c) || File.GetLastWriteTimeUtc(o) < headers)
                Tools.Run(clang, ["--config", "mos-c64.cfg", "-Os", "-mlto-zp=0", "-std=c99", "-w",
                    "-I", Path.Combine(libm, "include"), "-c", c, "-o", o], $"compiling libm/{file}.c");
            objects.Add(o);
        }
        return objects;
    }

    // A pointer to a generic method over a class (&Method<SomeClass>) is
    // "fat": it points at the shared code and which class it's for, and is
    // told apart from a plain pointer by the top bit of 32, which a C64's
    // 16-bit pointer can't keep. A call through one jumps into data, so a
    // program that makes one doesn't build.
    static void CheckFatPointers(string name, string[] irFiles)
    {
        var use = new Regex(@"@""?__fatpointer_([^""\s,)]+)");
        var found = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string file in irFiles)
            foreach (string line in File.ReadLines(file))
                if (!line.StartsWith(';') && !line.StartsWith("@\"__fatpointer_") && !line.StartsWith("@__fatpointer_"))
                    foreach (Match m in use.Matches(line))
                        found.Add(m.Groups[1].Value);
        if (found.Count > 0)
            throw Fail($"{name} takes pointers to generic methods over classes (&Method<SomeClass>), which a C64's 16-bit pointers can't hold: call through a generic class's virtual method instead:\n  {string.Join("\n  ", found)}");
    }

    // The same pointers kept in data: a generic dictionary holds one for
    // shared code to call, as a struct over a class (S<string>) implementing
    // IEquatable<S<string>> does through EqualityComparer<S<string>>.Default.
    // The check above sees only the code; this one the data, where the tag
    // (sym-2147483648) is cut to 16 bits, and the call hangs the program.
    static void CheckFatPointerData(string name, string dataFile)
    {
        var use = new Regex(@"^\s*\.(short|long|word)\s+""?__fatpointer_([^""\s+-]+)");
        var found = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string line in File.ReadLines(dataFile))
        {
            Match m = use.Match(line);
            if (m.Success)
                found.Add(m.Groups[2].Value);
        }
        if (found.Count > 0)
            throw Fail($"{name} calls generic methods over classes from shared code (through a generic dictionary). Those calls go through \"fat\" pointers, told apart by bit 31, a tag a C64's 16-bit pointers lose: the program would jump into data and hang, so it isn't built. A generic struct over a class that implements IEquatable<T> or IComparable<T>, compared through EqualityComparer<T>.Default or Comparer<T>.Default, gets there: a tuple holding a class, such as (string, int), as a Dictionary or HashSet key, or sorted. Use a struct of your own with IEquatable<T> instead:\n  {string.Join("\n  ", found)}");
    }

    public static (int Code, string Log) Capture(string program, IEnumerable<string> arguments)
    {
        var info = new ProcessStartInfo(program) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in arguments)
            info.ArgumentList.Add(argument);
        using Process process = Process.Start(info) ?? throw Fail($"couldn't start {program}");
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        string errors = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output.Result + errors);
    }
}
