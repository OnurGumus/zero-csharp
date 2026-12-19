// A project's own C and assembly (ZeroNativeSource) for the targets bflat
// links (Linux, Windows, macOS, the iOS simulator, Android, UEFI): each source
// compiled to an object by a clang found on this machine, for bflat (or, on
// Apple's targets, ld64.lld) to link with the program.
//
//   zero-bitcode native-objects TARGET OUTDIR [--clang CLANG] [--ios-minimum V]
//       [--source FILE ...] [--include DIR ...] [--mount DIR ...] [--deps FILE]
//       OUTDIR/own-N.o for the Nth source, and OUTDIR/objects listing them,
//       one full path per line. --deps writes what the sources included
//       (NativeSources.cs), for the SDK's incremental build.
//
//   zero-bitcode native-clang TARGET [CLANG]
//       The clang native-objects would use, or why there's none.
//
// CLANG is ZeroClang; without it, the first clang that has the target's
// backend: clang and clang-22 ... clang-15 on the PATH, Homebrew's llvm, and
// on Windows LLVM's installer's. Apple's (Xcode's) has both backends.
// Assembly and C that includes only its own headers (and clang's: stdint.h,
// stddef.h...) build from any host; C that includes the C library's headers
// needs them for the target, which a clang has for the system it runs on.
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace ZeroBitcode;

static class NativeObjects
{
    static ToolFailure Fail(string message) => new("zero-bitcode", message);

    // TARGET -> clang's target triple, the backend it needs (as clang
    // --print-targets names it), and flags for that system.
    static (string Triple, string Backend, string[] Flags) Target(string target, string iosMinimum) => target switch
    {
        // Position-independent: bflat links Linux programs either way, and
        // Android runs nothing else.
        "linux-x64" => ("x86_64-unknown-linux-gnu", "x86-64", ["-fPIC"]),
        "linux-arm64" => ("aarch64-unknown-linux-gnu", "aarch64", ["-fPIC"]),
        "linux-musl-x64" => ("x86_64-unknown-linux-musl", "x86-64", ["-fPIC"]),
        "linux-musl-arm64" => ("aarch64-unknown-linux-musl", "aarch64", ["-fPIC"]),
        "android-arm64" => ("aarch64-unknown-linux-android21", "aarch64", ["-fPIC"]),
        "win-x64" => ("x86_64-pc-windows-msvc", "x86-64", []),
        "win-arm64" => ("aarch64-pc-windows-msvc", "aarch64", []),
        // No C library, as for the payload's efi/ (build.sh UEFI_CFLAGS); no
        // red zone: firmware interrupts use the stack below a function's.
        "uefi-x64" => ("x86_64-pc-windows-msvc", "x86-64", ["-ffreestanding", "-mno-red-zone"]),
        "uefi-arm64" => ("aarch64-pc-windows-msvc", "aarch64", ["-ffreestanding"]),
        // macOS 12, as ld64.lld's -platform_version (Sdk.targets).
        "osx-arm64" => ("arm64-apple-macos12.0", "aarch64", []),
        "iossimulator-arm64" => ($"arm64-apple-ios{iosMinimum}-simulator", "aarch64", []),
        _ => throw Fail($"native-objects: no clang target for '{target}'"),
    };

    public static void Compile(string[] args)
    {
        var positional = new List<string>();
        var sources = new List<string>();
        var includes = new List<string>();
        string given = "", iosMinimum = "17.0";
        string? deps = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--clang" && i + 1 < args.Length)
                given = args[++i];
            else if (args[i] == "--ios-minimum" && i + 1 < args.Length)
                iosMinimum = args[++i];
            else if (args[i] == "--source" && i + 1 < args.Length)
                sources.Add(Path.GetFullPath(args[++i]));
            else if (args[i] == "--include" && i + 1 < args.Length)
                includes.Add(Path.GetFullPath(args[++i]));
            else if (args[i] == "--deps" && i + 1 < args.Length)
                deps = Path.GetFullPath(args[++i]);
            // A folder a compiler in a container must see (the SDK passes
            // it for every target); this clang runs here.
            else if (args[i] == "--mount" && i + 1 < args.Length)
                i++;
            else
                positional.Add(args[i]);
        }
        if (positional.Count != 2)
            throw Fail("usage: zero-bitcode native-objects TARGET OUTDIR [--clang CLANG] [--ios-minimum V] [--source FILE ...] [--include DIR ...] [--deps FILE]");
        string target = positional[0], work = Path.GetFullPath(positional[1]);
        var (triple, backend, flags) = Target(target, iosMinimum);
        foreach (string source in sources.Where(s => !File.Exists(s)))
            throw Fail($"no source {source}");
        string clang = FindClang(target, backend, given);
        // Apple's clang otherwise reads the macOS SDK's headers for the
        // simulator, and says so.
        if (target == "iossimulator-arm64" && OperatingSystem.IsMacOS())
        {
            var (code, sdk) = Run(Environment.CurrentDirectory, "xcrun", ["--sdk", "iphonesimulator", "--show-sdk-path"]);
            if (code == 0 && Directory.Exists(sdk.Trim()))
                flags = [.. flags, "-isysroot", sdk.Trim()];
        }

        Directory.CreateDirectory(work);
        foreach (string old in Directory.GetFiles(work, "own-*"))
            File.Delete(old);
        // Each source's folder, then ZeroNativeIncludePath's, as for the
        // microcontrollers (Arm.cs). A section per function and per variable:
        // the linker drops what nothing calls (bflat links with --gc-sections,
        // ld64.lld with -dead_strip). No stack protector: zerocore's programs
        // don't set up its guard on every system.
        var searched = sources.Select(s => Path.GetDirectoryName(s)!).Concat(includes).Distinct(StringComparer.Ordinal).ToList();
        string[] common = ["--target=" + triple, .. flags, .. searched.Select(d => "-I" + d), "-Os",
            "-ffunction-sections", "-fdata-sections", "-fno-stack-protector"];
        if (deps != null)
            NativeSources.WriteDependencies(deps, sources, work, searched, work,
                (source, depFile) => Run(work, clang, [.. common, "-M", "-MT", "x", "-MF", depFile, source]));
        var objects = new List<string>();
        for (int i = 0; i < sources.Count; i++)
        {
            string obj = Path.Combine(work, $"own-{i}.o");
            var (code, log) = Run(work, clang, [.. common, "-c", sources[i], "-o", obj]);
            if (code != 0)
                throw Fail($"compiling {Path.GetFileName(sources[i])} for {target} ({clang}) failed:\n{log}");
            if (log.Length > 0)
                Console.Error.Write(log);
            objects.Add(obj);
        }
        File.WriteAllLines(Path.Combine(work, "objects"), objects);
    }

    // zero-bitcode native-clang TARGET [CLANG]
    public static void CheckClang(string[] args)
    {
        if (args.Length is < 1 or > 2)
            throw Fail("usage: zero-bitcode native-clang TARGET [CLANG]");
        Console.WriteLine(FindClang(args[0], Target(args[0], "17.0").Backend, args.Length > 1 ? args[1] : ""));
    }

    static string FindClang(string target, string backend, string given)
    {
        if (given != "")
        {
            string? problem = Unfit(given, backend);
            if (problem != null)
                throw Fail($"ZeroClang {given}: {problem}. ZeroNativeSource for {target} needs a clang with the {backend} backend.");
            return given;
        }
        var candidates = new List<string> { "clang" };
        for (int version = 22; version >= 15; version--)
            candidates.Add($"clang-{version}");
        candidates.Add("/opt/homebrew/opt/llvm/bin/clang");
        candidates.Add("/usr/local/opt/llvm/bin/clang");
        if (OperatingSystem.IsWindows())
            foreach (string folder in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                         Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) }.Where(f => f != ""))
                candidates.Add(Path.Combine(folder, "LLVM", "bin", "clang.exe"));
        var seen = new List<string>();
        foreach (string candidate in candidates)
        {
            string? problem = Unfit(candidate, backend);
            if (problem == null)
                return candidate;
            if (problem != "not found")
                seen.Add($"{candidate}: {problem}");
        }
        throw Fail($"ZeroNativeSource for {target} needs clang (with the {backend} backend) to compile the project's C and assembly, and none was found"
            + (seen.Count > 0 ? " (" + string.Join("; ", seen) + ")" : "") + ". "
            + "Install LLVM (Linux: apt install clang; macOS: xcode-select --install; Windows: winget install LLVM.LLVM), "
            + "or set ZeroClang to a clang.");
    }

    // Why this clang won't do, or null if it will.
    static string? Unfit(string clang, string backend)
    {
        (int Code, string Log) targets;
        try
        {
            targets = Run(Environment.CurrentDirectory, clang, ["--print-targets"]);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return "not found";
        }
        if (targets.Code != 0)
            return "doesn't run";
        if (!Regex.IsMatch(targets.Log, $@"^\s*{Regex.Escape(backend)}\s", RegexOptions.Multiline))
            return $"no {backend} backend";
        return null;
    }

    static (int Code, string Log) Run(string folder, string program, IEnumerable<string> arguments)
    {
        var info = new ProcessStartInfo(program)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = folder,
        };
        foreach (string argument in arguments)
            info.ArgumentList.Add(argument);
        using Process process = Process.Start(info) ?? throw Fail($"couldn't start {program}");
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        string errors = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output.Result + errors);
    }
}
