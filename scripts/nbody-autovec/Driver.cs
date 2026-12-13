// Compiled alongside a temporary partial copy of samples/NBody.cs.
using System;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace NBodySample;

public static partial class Program
{
    [DllImport("libc", EntryPoint = "auto_vec")]
    static extern unsafe int Vectorized(Body* p, int n, int size, int steps);

    [DllImport("libc", EntryPoint = "no_vec")]
    static extern unsafe int Unrolled(Body* p, int n, int size, int steps);

    static void Reference(Body[] bodies, int steps)
    {
#if FSHARP
        Kernel.advance(bodies, steps);
#else
        AdvanceScalar(bodies, steps);
#endif
    }

    // Report which path ran so an accidental fallback can't pass as SIMD.
    static bool AdvanceCompiled(Body[] bodies, int steps, bool vectorize)
    {
        unsafe
        {
            fixed (Body* p = bodies)
            {
                int ok = vectorize
                    ? Vectorized(p, bodies.Length, sizeof(Body), steps)
                    : Unrolled(p, bodies.Length, sizeof(Body), steps);
                if (ok == 1)
                    return true;
            }
        }
        Reference(bodies, steps);
        return false;
    }

    static bool CheckFallback(bool vectorize)
    {
        Body[] two = [new Body { Mass = 1 }, new Body { X = 1, Mass = 2 }];
        return !AdvanceCompiled(two, 1, vectorize)
            && two[0].Vx == 0.02 && two[1].Vx == -0.01
            && two[0].X == 0.0002 && two[1].X == 0.9999;
    }

    public static int Main()
    {
        string[] args = Environment.GetCommandLineArgs();
        if (args.Length != 3 || !int.TryParse(args[2], out int steps)
            || steps < 0)
            return 1;

        Body[] bodies = SolarSystem();
        PrintEnergy(Energy(bodies));
        switch (args[1])
        {
            case "scalar": Reference(bodies, steps); break;
#if !FSHARP
            case "manual":
                if (bodies.Length != 5 || !Vector128.IsHardwareAccelerated)
                    return 4;
                AdvanceFive(bodies, steps);
                break;
#endif
            case "auto":
            case "unroll":
                bool vectorize = args[1] == "auto";
                if (!CheckFallback(vectorize))
                    return 2;
                if (!AdvanceCompiled(bodies, steps, vectorize))
                    return 3;
                break;
            default: return 1;
        }
        PrintEnergy(Energy(bodies));
        foreach (Body a in bodies)
        {
            double[] fields = [a.X, a.Y, a.Z, a.Vx, a.Vy, a.Vz, a.Mass];
            foreach (double value in fields)
            {
                ulong bits = BitConverter.DoubleToUInt64Bits(value);
                Console.WriteLine(bits.ToString("X16"));
            }
        }
        return 0;
    }
}
