// Test: what the program knows about the system it runs on, with .NET's
// answers: OperatingSystem, RuntimeInformation.ProcessArchitecture, and C's
// long for [DllImport]s, CLong and CULong (zerocore/System/OperatingSystem.cs,
// Runtime/InteropServices/RuntimeInformation.cs and CLong.cs).
// Exit code = number of failed checks.
// Build: ./build.sh Platform
//
// The checks hold on every system, so the expected output is one file: each
// compares two answers that come from different places. Which system it is
// comes from the target's runtime (ZeroSystem), C's long from the build of
// zerocore (-d LLP64 on Windows and UEFI), and the processor from the
// compiler, and C's own labs takes and returns a long.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace PlatformSample;

public static class Program
{
    static int s_failures;
    static int s_sectionChecks;
    static int s_sectionFailures;

    static void Section(string section)
    {
        Console.WriteLine($"{(s_sectionFailures == 0 ? "PASS" : "FAIL")} {section} ({s_sectionChecks} checks)");
        s_sectionChecks = 0;
        s_sectionFailures = 0;
    }

    static void Check(string name, bool ok)
    {
        s_sectionChecks++;
        if (!ok)
        {
            s_failures++;
            s_sectionFailures++;
            Console.WriteLine($"  FAIL: {name}");
        }
    }

    // Hides a value from the optimizer, which would otherwise do the math at
    // build time and never run the code being tested.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static int Opaque(int value) => value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static long Opaque(long value) => value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static string Opaque(string value) => value;

    // docs:clong
    // C: long labs(long value);
    // safe: it takes and returns a number, nothing to point at.
    [DllImport("libc")]
    static safe extern CLong labs(CLong value);
    // docs:end

#if !ZERO_DOTNET
    [DllImport("*")]
    static safe extern int ZeroSystem();
#endif

    // The systems .NET knows that a zero program can run on.
    static int Systems()
        => (OperatingSystem.IsWindows() ? 1 : 0) + (OperatingSystem.IsLinux() ? 1 : 0)
            + (OperatingSystem.IsMacOS() ? 1 : 0) + (OperatingSystem.IsAndroid() ? 1 : 0)
            + (OperatingSystem.IsWasi() ? 1 : 0) + (OperatingSystem.IsIOS() ? 1 : 0);

    // C's long: 32 bits on Windows, and on UEFI (a 64-bit target that is
    // none of .NET's systems), as on every 32-bit target; 64 elsewhere.
    static int LongBytes()
        => OperatingSystem.IsWindows() || nint.Size == 4 || Systems() == 0 ? 4 : 8;

    public static int Main()
    {
        Check("at most one system", Systems() <= 1);
        Check("IsOSPlatform agrees with the Is methods",
            OperatingSystem.IsOSPlatform(Opaque("Windows")) == OperatingSystem.IsWindows()
            && OperatingSystem.IsOSPlatform(Opaque("linux")) == OperatingSystem.IsLinux()
            && OperatingSystem.IsOSPlatform(Opaque("macOS")) == OperatingSystem.IsMacOS()
            && OperatingSystem.IsOSPlatform(Opaque("OSX")) == OperatingSystem.IsMacOS()
            && OperatingSystem.IsOSPlatform(Opaque("ANDROID")) == OperatingSystem.IsAndroid()
            && OperatingSystem.IsOSPlatform(Opaque("wasi")) == OperatingSystem.IsWasi());
        Check("IsOSPlatform of a system there isn't",
            !OperatingSystem.IsOSPlatform(Opaque("Amiga")) && !OperatingSystem.IsOSPlatform(Opaque("")));
        Check("systems that aren't the target's", !OperatingSystem.IsBrowser() && !OperatingSystem.IsFreeBSD()
            && !OperatingSystem.IsTvOS() && !OperatingSystem.IsWatchOS() && !OperatingSystem.IsMacCatalyst());
        Section("OperatingSystem");

        Architecture architecture = RuntimeInformation.ProcessArchitecture;
        bool processorMatches = nint.Size == 8
            ? architecture == Architecture.X64 || architecture == Architecture.Arm64
            : architecture == Architecture.X86 || architecture == Architecture.Arm || architecture == Architecture.Wasm;
#if !ZERO_DOTNET
        processorMatches = ZeroSystem() switch
        {
            8 => nint.Size == 4 && architecture == Architecture.Arm && Systems() == 0,
            12 => nint.Size == 4 && architecture == Architecture.RiscV32 && Systems() == 0,
            _ => processorMatches,
        };
#endif
        Check("a processor matching its target", processorMatches);
        Check("WebAssembly runs on Wasm", !OperatingSystem.IsWasi() || architecture == Architecture.Wasm);
        Check("macOS and Android on arm64", !(OperatingSystem.IsMacOS() || OperatingSystem.IsAndroid())
            || architecture == Architecture.Arm64);
        Section("RuntimeInformation");

        Check("CLong and CULong are C's long", Unsafe.SizeOf<CLong>() == LongBytes()
            && Unsafe.SizeOf<CULong>() == LongBytes());
        Check("CLong keeps its value", new CLong(Opaque(-5)).Value == -5
            && new CLong((nint)Opaque(int.MinValue)).Value == int.MinValue
            && new CULong((uint)Opaque(-1)).Value == uint.MaxValue);
        Check("CLong's Equals, GetHashCode, ToString", new CLong(Opaque(42)).Equals(new CLong(42))
            && !new CLong(Opaque(42)).Equals(new CLong(43)) && new CLong(Opaque(42)).Equals((object)new CLong(42))
            && new CLong(Opaque(42)).GetHashCode() == new CLong(42).GetHashCode()
            && new CLong(Opaque(-42)).ToString() == "-42" && new CULong((uint)Opaque(42)).ToString() == "42");
        Check("a 64-bit long holds 64 bits", LongBytes() == 4
            || new CLong((nint)Opaque(-(1L << 40))).Value == -(1L << 40));
        Check("labs takes and returns a CLong", labs(new CLong(Opaque(-7))).Value == 7
            && labs(new CLong((nint)Opaque(int.MinValue + 1))).Value == int.MaxValue
            && (LongBytes() == 4 || labs(new CLong((nint)Opaque(-(1L << 40)))).Value == 1L << 40));
        Section("CLong");

        // The library's type, which no line here names: build.sh has to run
        // the generator that registers the names on every sample.
        Check("a day's name", new DateTime(1969, 7, 20).DayOfWeek.ToString() == "Sunday");
        Section("names of the library's values");

        Console.WriteLine();
        if (s_failures == 0)
            Console.WriteLine("All checks passed.");
        else
            Console.WriteLine($"{s_failures} checks FAILED.");
        return s_failures;
    }
}
