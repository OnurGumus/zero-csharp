// The method names for crash traces and allocation reports.
//
// Environment.FailFast ends its message with one line, "at +0x13cc +0x1445c
// ...": the return addresses of the calls the program was in, innermost
// first, as offsets from the start of the program. Programs are built
// without their symbols; the link map the build writes beside the program
// (StackTraceSupport) has them:
//
//   lld's map of an ELF program        Linux, Android
//   lld-link's map                     Windows
//   ld64's map of a Mach-O program     macOS, the iOS simulator
//
//   zero-bitcode name-trace MAP [FILE]          FILE (or standard input) with
//                                               each trace line named
//   zero-bitcode run-named MAP PROGRAM [ARG...] runs PROGRAM as it is, then
//                                               names the trace it printed
//
// A trace line becomes one line per call, as .NET writes them ("   at Method
// +0x12"); the frames at the top that are zerocore's own way to the failure
// or allocation are left out. ./run.sh uses the same filter.
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ZeroBitcode;

static partial class NameTrace
{
    [GeneratedRegex(@"^at((?: \+0x[0-9a-f]+)+)\r?$")]
    private static partial Regex TraceLine();

    // zerocore's own frames between the failure or allocation and the
    // code that made it, and the library's between the program and where
    // the leak report listed what it made (Arena.Create, NativeMemory.Alloc
    // and the like) or its growth watch saw a Restore:
    // exact names (Mach-O's leading underscore removed), left out only at
    // the top.
    [GeneratedRegex(@"^(S_P_CoreLib_System_Environment__(FailFast|WriteTrace)" +
                    @"|S_P_CoreLib_Internal_Runtime_CompilerHelpers_ThrowHelpers__\w+" +
                    @"|S_P_CoreLib_System_Runtime_RuntimeExports__Rhp\w+" +
                    @"|S_P_CoreLib_System_Runtime_AllocationReport__\w+" +
                    @"|S_P_CoreLib_System_Runtime_RuntimeExports__Allocate\w*" +
                    @"|S_P_CoreLib_System_Runtime_RuntimeExports__(NewArray|RhBox)" +
                    @"|S_P_CoreLib_System_Runtime_ObjectAllocator__AllocateFromHeap" +
                    @"|S_P_CoreLib_System_Runtime_ExceptionTrace__Capture" +
                    @"|S_P_CoreLib_System_Runtime_CatchFrames__Throw" +
                    @"|S_P_CoreLib_System_Runtime_Platform__\w+" +
                    @"|S_P_CoreLib_System_Runtime_LeakReport__\w+" +
                    @"|S_P_CoreLib_System_Runtime_InteropServices_NativeMemory__\w+" +
                    @"|S_P_CoreLib_System_Runtime_InteropServices_Marshal__(AllocHGlobal|AllocCoTaskMem|ReAllocHGlobal|ReAllocCoTaskMem|StringToCoTaskMemUTF8|HGlobal|CoTaskMem)(_\d+)?" +
                    @"|BflatLib_Arena_ScopeRecords__Take" +
                    @"|BflatLib_Arena_(Scope|ObjectScope)__Dispose" +
                    @"|BflatLib_Arena__(Create|AllocateObjectsHere|StartObjects|OpenObjectScope|OpenObjects|OpenObjectsForBuilder|Restore|RestoreClaimed|Reset|ResetClaimed)(_\d+)?" +
                    @"|RhpThrowEx|RhpFallbackFailFast|ZeroBacktrace|ZeroFrameWalk|backtrace)$")]
    private static partial Regex ZerocoreFrame();

    // lld's ELF map: "VMA LMA Size Align" and a name, indented by what it is.
    [GeneratedRegex(@"^\s*([0-9a-f]+)\s+[0-9a-f]+\s+[0-9a-f]+\s+\d+ ( *)(\S+)")]
    private static partial Regex ElfLine();

    // lld-link's map: sections ("0001:00000000 00001950H .text CODE"), then
    // symbols ("0001:0000e210  name  000000014000f210  obj").
    [GeneratedRegex(@"^\s*([0-9a-f]{4}):[0-9a-f]{8}\s+[0-9a-f]+H\s+\S+\s+CODE\b", RegexOptions.IgnoreCase)]
    private static partial Regex CoffSection();

    [GeneratedRegex(@"^\s*([0-9a-f]{4}):[0-9a-f]{8}\s+(\S+)\s+([0-9a-f]{16})\s", RegexOptions.IgnoreCase)]
    private static partial Regex CoffSymbol();

    [GeneratedRegex(@"Preferred load address is ([0-9a-f]+)", RegexOptions.IgnoreCase)]
    private static partial Regex CoffBase();

    // ld64's map: sections ("0x100000328 0x00000010 __TEXT __text"), then
    // symbols ("0x100000328 0x00000008 [  1] _g").
    [GeneratedRegex(@"^0x([0-9a-f]+)\s+0x([0-9a-f]+)\s+(\S+)\s+(\S+)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex MachOSection();

    [GeneratedRegex(@"^0x([0-9a-f]+)\s+0x[0-9a-f]+\s+\[\s*\d+\]\s+(\S+)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex MachOSymbol();

    /// <summary>A program's code symbols, sorted, and the address of its first byte.</summary>
    sealed record Symbols(ulong[] Addresses, string[] Names, ulong Start);

    public static int Run(string[] args)
    {
        if (args.Length is < 2 or > 3)
            throw new ToolFailure("name-trace", "usage: zero-bitcode name-trace MAP [FILE]");
        var symbols = new Lazy<Symbols?>(() => TryRead(args[1]));
        using Stream input = args.Length == 3 ? File.OpenRead(args[2]) : Console.OpenStandardInput();
        using Stream output = Console.OpenStandardOutput();
        Filter(input, output, symbols);
        return 0;
    }

    // ZERO_TRACE_FILE: where a program built with the trace writes its trace
    // line as well (zerocore's Environment.FailFast or AllocationReport).
    // The program runs with the console as it is; only its trace is read
    // afterwards. Allocation-site names follow in the report's site order;
    // name-trace on a saved report keeps each site's counts with its names.
    public static int RunNamed(string[] args)
    {
        if (args.Length < 3)
            throw new ToolFailure("run-named", "usage: zero-bitcode run-named MAP PROGRAM [ARG...]");
        string traceFile = Path.Combine(Path.GetTempPath(), $"zero-trace-{Environment.ProcessId}-{Guid.NewGuid():N}.txt");
        var start = new ProcessStartInfo(args[2]) { UseShellExecute = false };
        foreach (string argument in args[3..])
            start.ArgumentList.Add(argument);
        start.Environment["ZERO_TRACE_FILE"] = traceFile;
        // Ctrl-C is for the program (the console sends it to both): this
        // waits for it to end, then names its trace.
        Console.CancelKeyPress += (_, e) => e.Cancel = true;
        int status, id;
        try
        {
            using var process = Process.Start(start)
                ?? throw new ToolFailure("run-named", $"couldn't start {args[2]}");
            id = process.Id;
            process.WaitForExit();
            status = process.ExitCode;
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            throw new ToolFailure("run-named", $"couldn't start {args[2]}: {e.Message}");
        }
        try
        {
            // No map: the build writes none when its path has a space (Sdk.targets),
            // and the trace line the program printed is all there is.
            if (File.Exists(traceFile) && File.Exists(args[1]))
            {
                Symbols? symbols = TryRead(args[1]);
                using var error = new StreamWriter(Console.OpenStandardError(), new UTF8Encoding(false)) { AutoFlush = true };
                // "<process> at +0x...": programs the program starts inherit
                // ZERO_TRACE_FILE, and their traces aren't for this map.
                string own = $"{id} ";
                foreach (string line in File.ReadAllLines(traceFile))
                {
                    if (!line.StartsWith(own, StringComparison.Ordinal))
                        continue;
                    Match m = TraceLine().Match(line[own.Length..]);
                    if (!m.Success || !OffsetsFit(m.Groups[1].Value))
                        continue;
                    error.Write(symbols is null
                        ? $"(no names: {args[1]} couldn't be read)\n"
                        : Named(m.Groups[1].Value, symbols));
                }
            }
        }
        finally
        {
            try { File.Delete(traceFile); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        return status;
    }

    // Copies input to output with each trace line named. Bytes are copied as
    // they are, as soon as they arrive; a partial line waits only while it
    // could still become a trace line.
    static void Filter(Stream input, Stream output, Lazy<Symbols?> symbols)
    {
        var buffer = new byte[65536];
        var held = new List<byte>();   // the start of a line that may be a trace line
        bool passing = false;          // in a line already known not to be one
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            var written = new MemoryStream();
            int i = 0;
            while (i < read)
            {
                int newline = Array.IndexOf(buffer, (byte)'\n', i, read - i);
                int end = newline < 0 ? read : newline + 1;
                if (passing)
                {
                    written.Write(buffer, i, end - i);
                    passing = newline < 0;
                    i = end;
                    continue;
                }
                held.AddRange(new ReadOnlySpan<byte>(buffer, i, end - i));
                i = end;
                if (newline < 0)
                {
                    if (!CouldBeTrace(held))
                    {
                        written.Write(held.ToArray());
                        held.Clear();
                        passing = true;
                    }
                    continue;
                }
                byte[] line = held.ToArray();
                held.Clear();
                Match m = TraceLine().Match(Encoding.ASCII.GetString(line, 0, line.Length - 1));
                Symbols? table = m.Success && IsAscii(line) && OffsetsFit(m.Groups[1].Value) ? symbols.Value : null;
                written.Write(table is null ? line : Encoding.UTF8.GetBytes(Named(m.Groups[1].Value, table)));
            }
            if (written.Length > 0)
            {
                written.WriteTo(output);
                output.Flush();
            }
        }
        if (held.Count > 0)
            output.Write(held.ToArray());
    }

    static bool IsAscii(byte[] line) => Array.TrueForAll(line, b => b < 0x80);

    static bool OffsetsFit(string offsets) =>
        offsets.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word =>
            ulong.TryParse(word.AsSpan(3), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _));

    // What the start of a trace line can look like before its newline arrives.
    [GeneratedRegex(@"^(|a|at|at(?: \+0x[0-9a-f]+)*(?: \+?0?x?[0-9a-f]*)?\r?)$")]
    private static partial Regex TracePrefix();

    static bool CouldBeTrace(List<byte> start) =>
        start.TrueForAll(b => b < 0x80) && TracePrefix().IsMatch(Encoding.ASCII.GetString(start.ToArray()));

    static string Named(string offsets, Symbols symbols)
    {
        var text = new StringBuilder();
        bool top = true;
        foreach (string word in offsets.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            ulong offset = ulong.Parse(word.AsSpan(3), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            // A return address is the instruction after the call: one byte
            // back is inside the call, which belongs to the caller.
            ulong address = symbols.Start + offset - 1;
            int i = Array.BinarySearch(symbols.Addresses, address);
            if (i < 0)
                i = ~i - 1;
            else
                while (i + 1 < symbols.Addresses.Length && symbols.Addresses[i + 1] == address)
                    i++;
            if (i < 0)
            {
                text.Append($"   at ? {word}\n");
                top = false;
                continue;
            }
            string name = Clean(symbols.Names[i]);
            if (top && ZerocoreFrame().IsMatch(name))
                continue;
            top = false;
            text.Append($"   at {name} +0x{address + 1 - symbols.Addresses[i]:x}\n");
        }
        return text.ToString();
    }

    // Mach-O puts an underscore before every C name; ILC names a method
    // <Assembly>_<Namespace>_<Type>__<Method>.
    static string Clean(string name) =>
        name.StartsWith('_') && !name.StartsWith("__", StringComparison.Ordinal) ? name[1..] : name;

    static Symbols? TryRead(string path)
    {
        try
        {
            return Read(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or OverflowException)
        {
            return null;
        }
    }

    static Symbols? Read(string path)
    {
        string[] lines = File.ReadAllLines(path);
        string first = lines.FirstOrDefault() ?? "";
        if (first.Contains("VMA") && first.Contains("LMA"))
            return ReadElf(lines);
        if (first.StartsWith("# Path:", StringComparison.Ordinal))
            return ReadMachO(lines);
        return ReadCoff(lines);
    }

    static ulong Hex(string text) => ulong.Parse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    static Symbols? Sorted(List<(ulong Address, string Name)> symbols, ulong? start)
    {
        if (start is null)
            return null;
        symbols.Sort((a, b) => a.Address.CompareTo(b.Address));
        return new Symbols(symbols.Select(s => s.Address).ToArray(), symbols.Select(s => s.Name).ToArray(), start.Value);
    }

    // Only symbols in code sections count. The map doesn't list
    // __ehdr_start, but the first section follows the headers at the start
    // of the image, in its first page.
    static Symbols? ReadElf(string[] lines)
    {
        var symbols = new List<(ulong, string)>();
        ulong? start = null;
        bool code = false;
        foreach (string line in lines)
        {
            Match m = ElfLine().Match(line);
            if (!m.Success)
                continue;
            ulong value = Hex(m.Groups[1].Value);
            int depth = m.Groups[2].Length;
            string name = m.Groups[3].Value;
            if (depth == 0)
            {
                if (start is null && value != 0)
                    start = value & ~0xFFFUL;
                code = name is ".text" or "__managedcode" or "__unbox" or ".init" or ".fini" or ".plt"
                    || name.StartsWith(".text.", StringComparison.Ordinal);
            }
            else if (depth >= 16 && code)
                symbols.Add((value, name));
        }
        return Sorted(symbols, start);
    }

    static Symbols? ReadCoff(string[] lines)
    {
        var symbols = new List<(ulong, string)>();
        var code = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        ulong? start = null;
        foreach (string line in lines)
        {
            Match m = CoffBase().Match(line);
            if (m.Success)
            {
                start = Hex(m.Groups[1].Value);
                continue;
            }
            m = CoffSection().Match(line);
            if (m.Success)
            {
                code.Add(m.Groups[1].Value);
                continue;
            }
            m = CoffSymbol().Match(line);
            if (m.Success && code.Contains(m.Groups[1].Value))
                symbols.Add((Hex(m.Groups[3].Value), m.Groups[2].Value));
        }
        return Sorted(symbols, start);
    }

    // The image starts at its __TEXT segment, whose first page holds the
    // headers before the first section (zerocore's ZeroImageStart is
    // __mh_execute_header, there). Symbols in __TEXT's sections are code:
    // __text, and ILC's __managedcode and __unbox.
    static Symbols? ReadMachO(string[] lines)
    {
        var symbols = new List<(ulong, string)>();
        var code = new List<(ulong From, ulong To)>();
        ulong? start = null;
        string part = "";
        foreach (string line in lines)
        {
            if (line.StartsWith('#'))
            {
                if (line.StartsWith("# Sections", StringComparison.Ordinal))
                    part = "sections";
                else if (line.StartsWith("# Symbols", StringComparison.Ordinal))
                    part = "symbols";
                else if (!line.StartsWith("# Address", StringComparison.Ordinal))
                    part = "";
                continue;
            }
            Match m = (part == "sections" ? MachOSection() : MachOSymbol()).Match(line);
            if (part == "" || !m.Success)
                continue;
            ulong address = Hex(m.Groups[1].Value);
            if (part == "sections")
            {
                if (m.Groups[3].Value != "__TEXT")
                    continue;
                start ??= address & ~0x3FFFUL;
                code.Add((address, address + Hex(m.Groups[2].Value)));
            }
            else if (code.Exists(c => address >= c.From && address < c.To))
                symbols.Add((address, m.Groups[2].Value));
        }
        return Sorted(symbols, start);
    }
}
