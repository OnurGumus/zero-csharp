// zero-bitcode: the tools that turn NativeAOT-LLVM's output into sources for
// a processor it doesn't know.
//
//   zero-bitcode ll2mos OUTDIR IN.ll...         LLVM IR for the 6502 (Ll2Mos.cs)
//   zero-bitcode wasm2mos IN.o OUT MODULE.ll... a WebAssembly object file's data
//                                               and functions, for the 6502
//   zero-bitcode wasm2i386 IN.o OUT             the same, for the 386 (DOS)
//   zero-bitcode dos-bsf PROGRAM.exe ADDRESS... a DOS program's rep bsf made a 386's
//                                               bsf (DosBsf.cs)
//   zero-bitcode wasm2arm IN.o OUT              the same, for Cortex-M
//   zero-bitcode wasm2riscv IN.o OUT            the same, for 32-bit RISC-V
//   zero-bitcode elf2uf2 IN.elf OUT.uf2         a Pico 2 program as a UF2 file (Uf2.cs)
//   zero-bitcode debug-statics PROG.elf OUT.elf DLL... a debugger symbol file for a
//                                               program's static fields (DebugStatics.cs)
//   zero-bitcode ll2air OUT.ll ASSEMBLY IN.ll... an assembly's [RuntimeExport] methods
//                                               as Metal kernels (Air.cs)
//   zero-bitcode ll2ptx OUT.ll ASSEMBLY IN.ll... the same as CUDA kernels, LLVM IR
//                                               for the NVPTX backend (Ptx.cs)
//   zero-bitcode gpu-bitcode, gpu-kernels       a program's GPU kernels (Gpu.cs)
//   zero-bitcode cuda-kernels, cuda-clang       the same for NVIDIA GPUs (Cuda.cs)
//   zero-bitcode native-objects, native-clang   a project's own C and assembly for
//                                               the targets bflat links (Desktop.cs)
//   zero-bitcode exception-names REFDIR OUT.cs  names for the console logger
//   zero-bitcode feature-switches OUT DLL...    the [FeatureSwitchDefinition] names in
//                                               assemblies (FeatureSwitches.cs)
//   zero-bitcode macho-platform OBJ PLATFORM MINOS  a macOS object marked as built
//                                               for the iOS simulator (MachO.cs)
//   zero-bitcode elf-trim PROGRAM               a Linux program cut after its last
//                                               segment (Elf.cs)
//   zero-bitcode name-trace MAP [FILE]          a failing program's trace, named
//                                               from its link map (NameTrace.cs)
//   zero-bitcode run-named MAP PROGRAM [ARG...] runs a program, then names its trace
//   zero-bitcode board-run BOARD.elf BOARD.uf2  installs a Pico 2 program on a real
//                                               board and shows its console (Board.cs)
//   zero-bitcode qemu-run MACHINE PROGRAM.elf NAME  runs one in QEMU, with its
//                                               arguments (Qemu.cs)
//   zero-bitcode thread-capture PROGRAM.dll DLL...  ZERO028: arenas and collections
//                                               shared between threads (ThreadCapture.cs)
//   zero-bitcode boxed-scopes ASSEMBLY.dll DLL...  ZERO040: dependency injection scopes
//                                               copied to the heap (DependencyInjection.cs).
//                                               ZERO042: loggers that get copies (TemporaryLogging.cs)
//   zero-bitcode wasm-bitcode, wasm-link, wasm-run  a WebAssembly module, and
//                                               running one with wasmtime (WasmBuild.cs)
//
// They began as Python scripts (c64/ll2mos.py, c64/wasm2mos.py,
// dos/wasm2i386.py, removed after the port was checked to write the same
// output, byte for byte, for every C64 and DOS program).
using System.Text;

namespace ZeroBitcode;

static class Files
{
    static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>A text file, with any \r\n or \r read as \n.</summary>
    public static string ReadText(string path) =>
        File.ReadAllText(path, Utf8).Replace("\r\n", "\n").Replace('\r', '\n');

    /// <summary>Writes text as it is: UTF-8 without a byte order mark, \n line ends.</summary>
    public static void WriteText(string path, string text) => File.WriteAllText(path, text, Utf8);
}

static class Program
{
    const string Usage = """
        Usage: zero-bitcode ll2mos OUTDIR IN.ll...
               zero-bitcode wasm2mos IN.o OUT MODULE.ll...
               zero-bitcode wasm2i386 IN.o OUT
               zero-bitcode dos-bsf PROGRAM.exe ADDRESS...
               zero-bitcode wasm2arm IN.o OUT
               zero-bitcode wasm2riscv IN.o OUT
               zero-bitcode elf2uf2 IN.elf OUT.uf2
               zero-bitcode debug-statics PROGRAM.elf OUT.elf ASSEMBLY.dll... [--arm DIR]
               zero-bitcode c64-bitcode IN.dll OUTDIR CORE.dll [REF.dll...]
               zero-bitcode c64-link OBJDIR NAME RUNTIME.c OUT.prg [--llvm-mos DIR]
               zero-bitcode cx16-link OBJDIR NAME RUNTIME.c OUT.prg [--llvm-mos DIR]
               zero-bitcode wasm-bitcode IN.dll OUTDIR CORE.dll [REF.dll...] [--feature:NAME=VALUE...] [--page] [--debug]
               zero-bitcode fsharp-proof-ref INPUT OUTPUT
               zero-bitcode exception-methods ASSEMBLY.dll
               zero-bitcode exception-libraries CORE OUTDIR @REFERENCES
               zero-bitcode reflect INPUT OUTPUT API [--entry] [--full] [--fsharp] [--exceptions] [--no-reflection] [@REFERENCES]
               zero-bitcode native-loops RID ASSEMBLY OUTDIR CLANG [--fsharp | --wrapped | BFLAT ARGS [--no-handlers]]
               zero-bitcode mac-loops OBJECT ASSEMBLY CLANG
               zero-bitcode wasm-loops OBJDIR...
               zero-bitcode wasm-link OBJDIR NAME RUNTIMEDIR OUT.wasm [--page] [--debug] [--wasi-sdk DIR]
               zero-bitcode wasm-run PROGRAM.wasm [-- ARG...]
               zero-bitcode arm-bitcode IN.dll OUTDIR CORE.dll [REF.dll...]
               zero-bitcode arm-link OBJDIR NAME RUNTIMEDIR pico2|r4 QEMU.elf [BOARD.elf BOARD.uf2] [--arm DIR]
               zero-bitcode arm-ir FILE.ll...
               zero-bitcode library-enumerators PAYLOAD
               zero-bitcode library-enumerators CORE.dll LIB.dll [TARGET-CORE.dll]
               zero-bitcode compiler-caches CORE.dll OUTDIR ASSEMBLY.dll...
               zero-bitcode temporary-contracts BflatLib.dll OUTPUT [DATA.dll SQLITE.dll POSTGRES.dll] [COMPRESSION.dll [HTTP.dll]] [MEMORYCACHE.dll] [LOGGING.dll]
               zero-bitcode check-temporary ASSEMBLY.dll... [--references REFERENCE.dll...]
               zero-bitcode temporary-loops ASSEMBLY.dll OUTPUT.dll|--diagnose-only CONTROL.dll [REFERENCE.dll...]
               zero-bitcode check-volatile ASSEMBLY.dll...
               zero-bitcode tools ilc|llvm-mos|arm|wasi-sdk|wasmtime
               zero-bitcode ll2air OUT.ll ASSEMBLY IN.ll...
               zero-bitcode ll2ptx OUT.ll ASSEMBLY IN.ll...
               zero-bitcode gpu-bitcode IN.dll OUTDIR CORE.dll [REF.dll...]
               zero-bitcode gpu-kernels BITCODEDIR NAME METAL.m OUTDIR
               zero-bitcode cuda-kernels BITCODEDIR NAME ARCH OUTDIR [CLANG] [SM]
               zero-bitcode cuda-clang [CLANG]
               zero-bitcode native-objects TARGET OUTDIR [--clang CLANG] [--ios-minimum V] [--source FILE ...] [--include DIR ...] [--deps FILE]
               zero-bitcode native-clang TARGET [CLANG]
               zero-bitcode macho-platform OBJECT macos|ios|ios-simulator MINOS
               zero-bitcode elf-trim PROGRAM
               zero-bitcode name-trace MAP [FILE]
               zero-bitcode run-named MAP PROGRAM [ARG...]
               zero-bitcode board-run BOARD.elf BOARD.uf2 [--serial PORT] [--timeout SECONDS] [-- ARG...]
               zero-bitcode qemu-run MACHINE PROGRAM.elf NAME [-- ARG...]
               zero-bitcode thread-capture PROGRAM.dll [REFERENCE.dll...]
               zero-bitcode boxed-scopes ASSEMBLY.dll [REFERENCE.dll...]
        """;

    // @FILE: the arguments in FILE, separated by white space, "quoted" when
    // they hold some (no escapes: Windows paths keep their backslashes). The
    // SDK passes long lists so, past cmd.exe's 8191 characters.
    static string[] Expand(string[] args)
    {
        var expanded = new List<string>();
        foreach (string arg in args)
        {
            if (!arg.StartsWith('@') || !File.Exists(arg[1..]))
            {
                expanded.Add(arg);
                continue;
            }
            string text = File.ReadAllText(arg[1..]);
            var word = new System.Text.StringBuilder();
            bool quoted = false, any = false;
            foreach (char c in text)
            {
                if (c == '"')
                {
                    quoted = !quoted;
                    any = true;
                }
                else if (!quoted && char.IsWhiteSpace(c))
                {
                    if (any)
                        expanded.Add(word.ToString());
                    word.Clear();
                    any = false;
                }
                else
                {
                    word.Append(c);
                    any = true;
                }
            }
            if (any)
                expanded.Add(word.ToString());
        }
        return [.. expanded];
    }

    static int Main(string[] args)
    {
        try
        {
            args = Expand(args);
            switch (args.FirstOrDefault())
            {
                case "fsharp-proof-ref" when args.Length == 3:
                    ProofReference.Write(args[1], args[2]);
                    return 0;
                case "ll2mos" when args.Length >= 3:
                    Ll2Mos.Run(args[1], args[2..]);
                    return 0;
                case "wasm2mos" when args.Length >= 4:
                    Wasm2Mos.Run(args[1], args[2], args[3..]);
                    return 0;
                case "wasm2i386" when args.Length == 3:
                    Wasm.Convert(args[1], args[2], new Target());
                    return 0;
                case "dos-bsf" when args.Length >= 2:
                    DosBsf.Run(args[1], args[2..]);
                    return 0;
                case "wasm2arm" when args.Length == 3:
                    Wasm.Convert(args[1], args[2], new Arm());
                    return 0;
                case "wasm2riscv" when args.Length == 3:
                    Wasm.Convert(args[1], args[2], new RiscV());
                    return 0;
                case "elf2uf2" when args.Length == 3:
                    Uf2.Run(args[1], args[2]);
                    return 0;
                case "tools":
                    Tools.Command(args[1..]);
                    return 0;
                case "c64-bitcode":
                    C64.Bitcode(args[1..], initializers: false);
                    return 0;
                case "c64-link":
                    C64.Link(args[1..]);
                    return 0;
                case "cx16-link":
                    C64.Link(args[1..], new X16Target());
                    return 0;
                case "wasm-bitcode":
                    WasmBuild.Bitcode(args[1..]);
                    return 0;
                case "exception-methods" when args.Length == 2:
                    ExceptionRegions.ListProtectedMethods(args[1]);
                    return 0;
                case "exception-libraries" when args.Length >= 3:
                    ExceptionRegions.RewriteLibraries(args[1], args[2], args[3..]);
                    return 0;
                case "reflect":
                    Reflection.Build(args[1..]);
                    return 0;
                case "native-loops":
                    GuardedLoops.Build(args[1..]);
                    return 0;
                case "mac-loops":
                    MacLoops.Build(args[1..]);
                    return 0;
                case "wasm-loops":
                    foreach (string dir in args[1..])
                    {
                        if (!Directory.EnumerateFiles(dir, "*.loops.ll").Any()) continue;
                        WasmLoops.Plan(dir, Directory.GetFiles(dir, "*.dll"));
                        WasmLoops.Prepare(dir);
                    }
                    return 0;
                case "wasm-link":
                    WasmBuild.Link(args[1..]);
                    return 0;
                case "wasm-run":
                    return WasmBuild.Run(args[1..]);
                case "arm-bitcode":
                    ArmTarget.Bitcode(args[1..]);
                    return 0;
                case "arm-link":
                    ArmTarget.Link(args[1..]);
                    return 0;
                case "arm-ir":
                    ArmIr.Run(args[1..]);
                    return 0;
                case "debug-statics":
                    DebugStatics.Run(args[1..]);
                    return 0;
                case "exception-names" when args.Length == 3:
                    ExceptionNames.Write(args[1], args[2]);
                    return 0;
                case "feature-switches" when args.Length >= 2:
                    FeatureSwitches.Run(args[1..]);
                    return 0;
                case "temporary-loops" when args.Length >= 4:
                    return TemporaryCheck.Run(args[1], args[2] == "--diagnose-only" ? null : args[2], args[3], args[4..]);
                case "temporary-contracts" when args.Length is >= 3 and <= 10:
                    TemporaryCheck.WriteContracts(args[1], args[2], args[3..]);
                    return 0;
                case "check-temporary" when args.Length >= 2:
                    int split = Array.IndexOf(args, "--references");
                    if (split == 1 || split == args.Length - 1) throw new ToolFailure("check-temporary", Usage);
                    string[] references = split < 0 ? [] : args[(split + 1)..];
                    TemporaryCheck.s_together = [.. args[1..(split < 0 ? args.Length : split)].Distinct()];
                    return TemporaryCheck.s_together
                        .Any(file => TemporaryCheck.Run(file, references: references) != 0) ? 1 : 0;
                case "library-enumerators" when args.Length == 2:
                    LibraryEnumerators.Rewrite(args[1]);
                    return 0;
                case "library-enumerators" when args.Length is 3 or 4:
                    LibraryEnumerators.Rewrite(args[1], args[1..]);
                    return 0;
                case "compiler-caches":
                    CompilerCaches.Command(args[1..]);
                    return 0;
                case "check-volatile" when args.Length >= 2:
                    VolatileFields.Check(args[1..]);
                    return 0;
                case "ll2air" when args.Length >= 4:
                    Air.Run(args[1], args[2], args[3..]);
                    return 0;
                case "ll2ptx" when args.Length >= 4:
                    Ptx.Run(args[1], args[2], args[3..]);
                    return 0;
                case "gpu-bitcode":
                    Gpu.Bitcode(args[1..]);
                    return 0;
                case "gpu-kernels":
                    Gpu.Kernels(args[1..]);
                    return 0;
                case "cuda-kernels":
                    Cuda.Kernels(args[1..]);
                    return 0;
                case "cuda-clang":
                    Cuda.CheckClang(args[1..]);
                    return 0;
                case "native-objects":
                    NativeObjects.Compile(args[1..]);
                    return 0;
                case "native-clang":
                    NativeObjects.CheckClang(args[1..]);
                    return 0;
                case "macho-platform":
                    MachO.Platform(args[1..]);
                    return 0;
                case "elf-trim":
                    Elf.Trim(args[1..]);
                    return 0;
                case "name-trace":
                    return NameTrace.Run(args);
                case "run-named":
                    return NameTrace.RunNamed(args);
                case "board-run":
                    return Board.Run(args[1..]);
                case "qemu-run":
                    return Qemu.Run(args[1..]);
                case "boxed-scopes" when args.Length >= 2:
                    Reflection.WarnOfBoxes(args[1]);
                    TemporaryCheck.WarnOfKeptMessages(args[1], args[2..]);
                    return 0;
                case "thread-capture" when args.Length >= 2:
                    return global::ThreadCaptureCommand.Run(args[1], args[2..]);
                default:
                    Console.Error.WriteLine(Usage);
                    return 1;
            }
        }
        catch (ToolFailure failure)
        {
            Console.Error.WriteLine($"{failure.Tool}: {failure.Message}");
            return 1;
        }
    }
}
