// Test: a program that sets Arena.DebugChecks or Arena.PageProtection before its
// first arena keeps what it set, also when built with the switches that
// otherwise turn them on at the first arena (ZeroDebugChecks and
// ZeroGuardPages in an SDK project, on in Debug builds; ZERO_GUARDS=1 for
// build.sh). Prints the same with and without them; the SDK's tests check
// that they turn the checks on (sdk/test/run.sh, debug_guards).
//
// Build: ./build.sh BuildGuards
using System;

namespace BuildGuardsSample;

public static class Program
{
    public static int Main()
    {
        Arena.Diagnostics = ArenaDiagnostics.Off;
        Arena first = Arena.Create(256, "first");
        Console.WriteLine($"set off before the first arena: checks {Arena.DebugChecks}, pages {Arena.PageProtection != PageProtection.None}");
        Arena.DebugChecks = true;
        Arena second = Arena.Create(256, "second");
        Console.WriteLine($"checks set on after it: checks {Arena.DebugChecks}");
        Arena.DebugChecks = false;
        unsafe
        {
            second.Destroy();
            first.Destroy();
        }
        // A preset changes both controls. Overrides change just one.
        Arena.LeakChecks = true;
        // docs:standard
        Arena.Diagnostics = ArenaDiagnostics.Standard;
        // docs:end
        bool pages = Arena.PageProtection != PageProtection.None;
        if (!Arena.DebugChecks || (pages && Arena.PageProtection != PageProtection.UseAfterFree))
            return 1;
        Arena.Diagnostics = ArenaDiagnostics.Overruns;
        if (!Arena.DebugChecks || Arena.PageProtection != (pages ? PageProtection.Overruns : PageProtection.None))
            return 2;
        Arena.DebugChecks = false;
        if (pages && Arena.PageProtection != PageProtection.Overruns)
            return 3;
        Arena.Diagnostics = ArenaDiagnostics.Underruns;
        if (!Arena.DebugChecks || Arena.PageProtection != (pages ? PageProtection.Underruns : PageProtection.None))
            return 4;
        Arena.PageProtection = PageProtection.None;
        if (!Arena.DebugChecks || Arena.PageProtection != PageProtection.None)
            return 5;
        Arena.Diagnostics = ArenaDiagnostics.Off;
        if (Arena.DebugChecks || Arena.PageProtection != PageProtection.None || !Arena.LeakChecks)
            return 6;
        Arena.LeakChecks = false;
        return 0;
    }
}
