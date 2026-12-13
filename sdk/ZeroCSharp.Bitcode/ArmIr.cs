// The code of a microcontroller program, between NativeAOT-LLVM and clang:
// each <name>.<n>.ll, rewritten in place (zero-bitcode arm-ir FILE.ll...).
//
//   Thread-local variables become ordinary ones. There is one thread, and
//   bare metal has no thread-local storage; the flag compiled code checks
//   after every call (RhpExceptionThrown) is declared thread-local.
//
//   NativeAOT-LLVM's code generator drops `volatile`, so the accesses that
//   need it are calls to functions named below, and each call becomes the
//   instruction it stands for, of exactly that width:
//
//     ZeroRegisterRead32/Write32  Board.Read/Write: load/store volatile
//                                 (ldr/str): never merged, narrowed, moved
//                                 past another, or removed
//     ZeroVolatileRead8/16/32     Volatile.Read: load atomic volatile acquire
//                                 (lda on ARMv8-M, ldr + dmb on ARMv7-M)
//     ZeroVolatileWrite8/16/32    Volatile.Write: store atomic volatile
//                                 release (stl; dmb + str)
//     ZeroAtomicCompareExchange32 Interlocked: cmpxchg / atomicrmw seq_cst,
//     ZeroAtomicExchange32        a full fence, as in .NET (ldaex/stlex;
//     ZeroAtomicAdd32             ldrex/strex + dmb). Each returns the old
//                                 value, as the C# side expects.
//     ZeroReadBarrier             Volatile.ReadBarrier: fence acquire
//     ZeroWriteBarrier            Volatile.WriteBarrier: fence release
//     ZeroMemoryBarrier           Interlocked.MemoryBarrier: fence seq_cst
//                                 (dmb). What a driver puts between filling
//                                 a buffer and the Board.Write that starts
//                                 DMA on it.
//
//   Until this pass, each is a call through a pointer the optimizer can't
//   see into, with no memory attributes (nounwind only): it may read or
//   write anything, so no plain load or store has been moved across one.
//   The 64-bit ones stay calls (arm/runtime.c: interrupts off around them).
//
// The functions also exist (arm/runtime.c), for code this pass hasn't seen.
using System.Text;
using System.Text.RegularExpressions;

namespace ZeroBitcode;

static class ArmIr
{
    static ToolFailure Fail(string message) => new("zero-bitcode", message);

    static readonly Regex ThreadLocal = new(@"^(@[A-Za-z0-9_.$]+ = external) thread_local ", RegexOptions.Compiled);

    // An imported function is called through its "cell", a slot holding its
    // address: "  %4 = load ptr, ptr @cell.ZeroVolatileRead32, align 4", then
    // "  %5 = call i32 %4(i32 %1) #1" or "  call void %4(ptr %2, i32 %7) #1".
    static readonly Regex Cell = new(
        @"^(\s*)(%[A-Za-z0-9_.$]+) = load ptr, ptr @cell\.Zero(RegisterRead|RegisterWrite|VolatileRead|VolatileWrite|AtomicCompareExchange|AtomicExchange|AtomicAdd)(8|16|32), align \d+\s*$",
        RegexOptions.Compiled);
    static readonly Regex Barrier = new(
        @"^(\s*)(%[A-Za-z0-9_.$]+) = load ptr, ptr @cell\.Zero(MemoryBarrier|ReadBarrier|WriteBarrier), align \d+\s*$", RegexOptions.Compiled);
    static readonly Regex Call = new(
        @"^(\s*)(?:(%[A-Za-z0-9_.$]+) = )?(?:tail |notail )?call \w+ (%[A-Za-z0-9_.$]+)\((.*)\)(?: #\d+)?\s*$",
        RegexOptions.Compiled);

    // Before such a call, compiled code checks whether the garbage collector
    // wants the thread stopped: "  %2 = load i32, ptr @RhpTrapThreads, align 4".
    // There is no collector and nothing ever sets the flag (arm/runtime.c), so
    // it reads as zero, and the optimizer removes the check.
    static readonly Regex Trap = new(
        @"^(\s*)(%[A-Za-z0-9_.$]+) = load i32, ptr @RhpTrapThreads, align \d+\s*$", RegexOptions.Compiled);

    static readonly Regex Attribute = new(@"^(noundef|zeroext|signext|nonnull) ", RegexOptions.Compiled);

    public static void Run(string[] files)
    {
        if (files.Length == 0)
            throw Fail("usage: zero-bitcode arm-ir FILE.ll...");
        foreach (string file in files)
            Files.WriteText(file, Rewrite(Files.ReadText(file), file));
    }

    public static string Rewrite(string text, string file)
    {
        var result = new StringBuilder(text.Length + 256);
        int temporaries = 0;
        string Temporary() => $"%zero.v{temporaries++}";

        // The values that hold one of the functions' addresses, in the
        // function being read: each numbers its unnamed values from 0 again.
        var cells = new Dictionary<string, (string Kind, int Bits)>();
        foreach (string line in text.Split('\n'))
        {
            string l = ThreadLocal.Replace(line, "$1 ");
            if (l.StartsWith("define ", StringComparison.Ordinal))
                cells.Clear();
            Match m = l.Contains("@RhpTrapThreads", StringComparison.Ordinal) ? Trap.Match(l) : Match.Empty;
            if (m.Success)
            {
                result.Append($"{m.Groups[1].Value}{m.Groups[2].Value} = add i32 0, 0\n");
                continue;
            }
            m = l.Contains("Barrier,", StringComparison.Ordinal) ? Barrier.Match(l) : Match.Empty;
            if (m.Success)
            {
                cells[m.Groups[2].Value] = (m.Groups[3].Value, 0);
                result.Append($"{m.Groups[1].Value}{m.Groups[2].Value} = inttoptr i32 0 to ptr\n");
                continue;
            }
            m = l.Contains("@cell.Zero", StringComparison.Ordinal) ? Cell.Match(l) : Match.Empty;
            if (m.Success)
            {
                // The value keeps its number (they must stay in sequence);
                // nothing uses it once the calls below are gone.
                cells[m.Groups[2].Value] = (m.Groups[3].Value, int.Parse(m.Groups[4].Value));
                result.Append($"{m.Groups[1].Value}{m.Groups[2].Value} = inttoptr i32 0 to ptr\n");
                continue;
            }
            m = cells.Count > 0 && l.Contains("call ", StringComparison.Ordinal) ? Call.Match(l) : Match.Empty;
            if (!m.Success || !cells.TryGetValue(m.Groups[3].Value, out (string Kind, int Bits) access))
            {
                result.Append(l).Append('\n');
                continue;
            }
            string indent = m.Groups[1].Value, to = m.Groups[2].Value;
            if (access.Kind is "MemoryBarrier" or "ReadBarrier" or "WriteBarrier")
            {
                if (m.Groups[4].Value.Trim().Length != 0 || to.Length != 0)
                    throw Fail($"{file}: unexpected call in '{l.Trim()}'");
                string order = access.Kind switch
                {
                    "ReadBarrier" => "acquire",
                    "WriteBarrier" => "release",
                    _ => "seq_cst",
                };
                result.Append($"{indent}fence {order}\n");
                continue;
            }
            int bits = access.Bits, align = bits / 8;
            List<(string Type, string Value)> arguments = Arguments(m.Groups[4].Value);
            int expected = access.Kind switch { "VolatileRead" or "RegisterRead" => 1, "AtomicCompareExchange" => 3, _ => 2 };
            if (arguments.Count != expected || arguments.Skip(1).Any(a => a.Type != "i32"))
                throw Fail($"{file}: unexpected arguments in '{l.Trim()}'");

            // The address: a pointer, or a number (Board.Read takes a nuint).
            string address = arguments[0].Value;
            if (arguments[0].Type == "i32")
            {
                string pointer = Temporary();
                result.Append($"{indent}{pointer} = inttoptr i32 {address} to ptr\n");
                address = pointer;
            }
            else if (arguments[0].Type != "ptr")
                throw Fail($"{file}: unexpected address in '{l.Trim()}'");
            if (to.Length == 0)     // the result is unused; the access still happens
                to = Temporary();

            // "load volatile" for a register, "load atomic volatile ... acquire"
            // for Volatile.Read; the same for stores, with release.
            string loadKind = access.Kind == "VolatileRead" ? "atomic volatile" : "volatile";
            string loadOrder = access.Kind == "VolatileRead" ? " acquire" : "";
            string storeKind = access.Kind == "VolatileWrite" ? "atomic volatile" : "volatile";
            string storeOrder = access.Kind == "VolatileWrite" ? " release" : "";
            switch (access.Kind)
            {
                case "VolatileRead" or "RegisterRead" when bits == 32:
                    result.Append($"{indent}{to} = load {loadKind} i32, ptr {address}{loadOrder}, align 4\n");
                    break;
                case "VolatileRead" or "RegisterRead":
                {
                    string narrow = Temporary();
                    result.Append($"{indent}{narrow} = load {loadKind} i{bits}, ptr {address}{loadOrder}, align {align}\n");
                    result.Append($"{indent}{to} = zext i{bits} {narrow} to i32\n");
                    break;
                }
                case "VolatileWrite" or "RegisterWrite" when bits == 32:
                    result.Append($"{indent}store {storeKind} i32 {arguments[1].Value}, ptr {address}{storeOrder}, align 4\n");
                    break;
                case "VolatileWrite" or "RegisterWrite":
                {
                    string narrow = Temporary();
                    result.Append($"{indent}{narrow} = trunc i32 {arguments[1].Value} to i{bits}\n");
                    result.Append($"{indent}store {storeKind} i{bits} {narrow}, ptr {address}{storeOrder}, align {align}\n");
                    break;
                }
                // (location, value, comparand) -> what the variable held
                case "AtomicCompareExchange" when bits == 32:
                {
                    string pair = Temporary();
                    result.Append($"{indent}{pair} = cmpxchg ptr {address}, i32 {arguments[2].Value}, i32 {arguments[1].Value} seq_cst seq_cst\n");
                    result.Append($"{indent}{to} = extractvalue {{ i32, i1 }} {pair}, 0\n");
                    break;
                }
                case "AtomicExchange" when bits == 32:
                    result.Append($"{indent}{to} = atomicrmw xchg ptr {address}, i32 {arguments[1].Value} seq_cst\n");
                    break;
                case "AtomicAdd" when bits == 32:
                    result.Append($"{indent}{to} = atomicrmw add ptr {address}, i32 {arguments[1].Value} seq_cst\n");
                    break;
                default:
                    throw Fail($"{file}: no Zero{access.Kind}{bits}");
            }
        }
        if (result.Length > 0)
            result.Length--;    // the '\n' after the last piece, which Split made of the text's end
        string rewritten = result.ToString();
        if (Regex.IsMatch(rewritten, @"\bthread_local\b"))
            throw Fail($"thread-local variables left in {file}");
        return rewritten;
    }

    // "ptr inttoptr (i32 -805306344 to ptr), i32 noundef %7" -> (ptr, inttoptr (...)), (i32, %7)
    static List<(string Type, string Value)> Arguments(string text)
    {
        var arguments = new List<(string, string)>();
        int depth = 0, start = 0;
        for (int i = 0; i <= text.Length; i++)
        {
            char c = i < text.Length ? text[i] : ',';
            if (c == '(')
                depth++;
            else if (c == ')')
                depth--;
            else if (c == ',' && depth == 0)
            {
                string argument = text[start..i].Trim();
                start = i + 1;
                if (argument.Length == 0)
                    continue;
                int space = argument.IndexOf(' ');
                if (space < 0)
                    throw Fail($"unexpected argument '{argument}'");
                string type = argument[..space], value = argument[(space + 1)..].Trim();
                while (Attribute.IsMatch(value))    // between the type and the value
                    value = value[(value.IndexOf(' ') + 1)..];
                arguments.Add((type, value));
            }
        }
        return arguments;
    }
}
