// The Sun and four outer planets. With no arguments, check ten steps
// against the other implementation. For the full benchmark, run both with
//   ./run.sh NBody 50000000
//   ./run.sh NBody 50000000 scalar
// macOS arm64 and optimized Linux and Windows builds default to the
// auto-vectorized source. Use "manual" for the explicit Vector128 version.

using System;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Mos;
using Arm64 = System.Runtime.Intrinsics.Arm.AdvSimd.Arm64;
using Pair = System.Runtime.Intrinsics.Vector128<double>;

namespace NBodySample;

public static class Program
{
    const double Dt = 0.01;
    const double Year = 365.24;
    const double SolarMass = 4 * Math.PI * Math.PI;

    struct Body
    {
        public double X, Y, Z, Vx, Vy, Vz, Mass;
    }

    static Body[] SolarSystem()
    {
        Body[] bodies =
        [
            new Body { Mass = SolarMass },
            new Body // Jupiter
            {
                X = 4.84143144246472090, Y = -1.16032004402742839,
                Z = -1.03622044471123109e-1,
                Vx = 1.66007664274403694e-3 * Year,
                Vy = 7.69901118419740425e-3 * Year,
                Vz = -6.90460016972063023e-5 * Year,
                Mass = 9.54791938424326609e-4 * SolarMass
            },
            new Body // Saturn
            {
                X = 8.34336671824457987, Y = 4.12479856412430479,
                Z = -4.03523417114321381e-1,
                Vx = -2.76742510726862411e-3 * Year,
                Vy = 4.99852801234917238e-3 * Year,
                Vz = 2.30417297573763929e-5 * Year,
                Mass = 2.85885980666130812e-4 * SolarMass
            },
            new Body // Uranus
            {
                X = 1.28943695621391310e1, Y = -1.51111514016986312e1,
                Z = -2.23307578892655734e-1,
                Vx = 2.96460137564761618e-3 * Year,
                Vy = 2.37847173959480950e-3 * Year,
                Vz = -2.96589568540237556e-5 * Year,
                Mass = 4.36624404335156298e-5 * SolarMass
            },
            new Body // Neptune
            {
                X = 1.53796971148509165e1, Y = -2.59193146099879641e1,
                Z = 1.79258772950371181e-1,
                Vx = 2.68067772490389322e-3 * Year,
                Vy = 1.62824170038242295e-3 * Year,
                Vz = -9.51592254519715870e-5 * Year,
                Mass = 5.15138902046611451e-5 * SolarMass
            }
        ];

        // Give the Sun the opposite momentum to the planets.
        double px = 0, py = 0, pz = 0;
        foreach (Body p in bodies)
        {
            px += p.Vx * p.Mass;
            py += p.Vy * p.Mass;
            pz += p.Vz * p.Mass;
        }
        bodies[0].Vx = -px / SolarMass;
        bodies[0].Vy = -py / SolarMass;
        bodies[0].Vz = -pz / SolarMass;
        return bodies;
    }

    static double Energy(Body[] bodies)
    {
        double energy = 0;
        for (int i = 0; i < bodies.Length; i++)
        {
            ref Body a = ref bodies[i];
            energy += a.Mass * (a.Vx*a.Vx + a.Vy*a.Vy + a.Vz*a.Vz) / 2;
            for (int j = i + 1; j < bodies.Length; j++)
            {
                ref Body b = ref bodies[j];
                double x = a.X - b.X, y = a.Y - b.Y, z = a.Z - b.Z;
                energy -= a.Mass * b.Mass / Math.Sqrt(x*x + y*y + z*z);
            }
        }
        return energy;
    }

    // docs:dispatch
    static void Advance(Body[] bodies, int steps)
    {
        if (bodies.Length == 5 && Vector128.IsHardwareAccelerated)
            AdvanceFive(bodies, steps);
        else
            AdvanceScalar(bodies, steps);
    }
    // docs:end

    // docs:scalar
    static void AdvanceScalar(Body[] bodies, int steps)
    {
        for (int step = 0; step < steps; step++)
        {
            for (int i = 0; i < bodies.Length; i++)
            {
                ref Body a = ref bodies[i];
                for (int j = i + 1; j < bodies.Length; j++)
                {
                    ref Body b = ref bodies[j];
                    double x = a.X - b.X, y = a.Y - b.Y, z = a.Z - b.Z;
                    double d2 = x*x + y*y + z*z;
                    double scale = Dt / (d2 * Math.Sqrt(d2));
                    double fromB = b.Mass * scale, fromA = a.Mass * scale;
                    a.Vx -= x * fromB;
                    a.Vy -= y * fromB;
                    a.Vz -= z * fromB;
                    b.Vx += x * fromA;
                    b.Vy += y * fromA;
                    b.Vz += z * fromA;
                }
            }

            for (int i = 0; i < bodies.Length; i++)
            {
                ref Body a = ref bodies[i];
                a.X += a.Vx * Dt;
                a.Y += a.Vy * Dt;
                a.Z += a.Vz * Dt;
            }
        }
    }
    // docs:end

    // docs:scale
    // Pair is Vector128<double>. Each lane holds a different interaction.
    static Pair Scale(Pair x, Pair y, Pair z)
    {
        Pair d2 = x * x + y * y + z * z;
        return Vector128.Create(Dt) / (d2 * Vector128.Sqrt(d2));
    }
    // docs:end

    // Transpose two pairs. On arm64 each takes one ZIP instruction.
    static Pair Low(Pair a, Pair b) => Arm64.IsSupported
        ? Arm64.ZipLow(a, b) : a.WithElement(1, b.ToScalar());

    static Pair High(Pair a, Pair b) => Arm64.IsSupported
        ? Arm64.ZipHigh(a, b) : b.WithElement(0, a[1]);

    static Pair First(Pair a) => Arm64.IsSupported
        ? Arm64.DuplicateSelectedScalarToVector128(a, 0)
        : Vector128.Create(a.ToScalar());

    static Pair Second(Pair a) => Arm64.IsSupported
        ? Arm64.DuplicateSelectedScalarToVector128(a, 1)
        : Vector128.Create(a[1]);

    // Subtract in the scalar loop's order, including its rounding.
    static double SubtractBoth(double v, Pair delta) =>
        v - delta.ToScalar() - delta[1];

    static void AdvanceFive(Body[] b, int steps)
    {
        // Pack once. A holds Jupiter and Saturn, B Uranus and Neptune.
        double x = b[0].X, y = b[0].Y, z = b[0].Z;
        double vx = b[0].Vx, vy = b[0].Vy, vz = b[0].Vz;
        Pair ax = Vector128.Create(b[1].X, b[2].X);
        Pair ay = Vector128.Create(b[1].Y, b[2].Y);
        Pair az = Vector128.Create(b[1].Z, b[2].Z);
        Pair bx = Vector128.Create(b[3].X, b[4].X);
        Pair by = Vector128.Create(b[3].Y, b[4].Y);
        Pair bz = Vector128.Create(b[3].Z, b[4].Z);
        Pair avx = Vector128.Create(b[1].Vx, b[2].Vx);
        Pair avy = Vector128.Create(b[1].Vy, b[2].Vy);
        Pair avz = Vector128.Create(b[1].Vz, b[2].Vz);
        Pair bvx = Vector128.Create(b[3].Vx, b[4].Vx);
        Pair bvy = Vector128.Create(b[3].Vy, b[4].Vy);
        Pair bvz = Vector128.Create(b[3].Vz, b[4].Vz);
        Pair massA = Vector128.Create(b[1].Mass, b[2].Mass);
        Pair massB = Vector128.Create(b[3].Mass, b[4].Mass);
        double sun = b[0].Mass, jupiter = b[1].Mass, saturn = b[2].Mass;

        for (int step = 0; step < steps; step++)
        {
            // Sun against planets 1 and 2, then 3 and 4.
            Pair xa = Vector128.Create(x) - ax;
            Pair ya = Vector128.Create(y) - ay;
            Pair za = Vector128.Create(z) - az;
            Pair sa = Scale(xa, ya, za);
            Pair fromA = sa * massA;
            vx = SubtractBoth(vx, xa * fromA);
            vy = SubtractBoth(vy, ya * fromA);
            vz = SubtractBoth(vz, za * fromA);
            Pair toA = sa * sun;
            avx += xa * toA;
            avy += ya * toA;
            avz += za * toA;

            Pair xb = Vector128.Create(x) - bx;
            Pair yb = Vector128.Create(y) - by;
            Pair zb = Vector128.Create(z) - bz;
            Pair sb = Scale(xb, yb, zb);
            Pair fromB = sb * massB;
            vx = SubtractBoth(vx, xb * fromB);
            vy = SubtractBoth(vy, yb * fromB);
            vz = SubtractBoth(vz, zb * fromB);
            Pair toB = sb * sun;
            bvx += xb * toB;
            bvy += yb * toB;
            bvz += zb * toB;

            // Within each pair of planets, 1-2 and 3-4. Apply 1-2 now,
            // saving the high lanes (3-4) for last as in AdvanceScalar.
            Pair dx = Low(ax, bx) - High(ax, bx);
            Pair dy = Low(ay, by) - High(ay, by);
            Pair dz = Low(az, bz) - High(az, bz);
            Pair scale = Scale(dx, dy, dz);
            Pair left = -(High(massA, massB) * scale);
            Pair right = Low(massA, massB) * scale;
            Pair lx = dx * left, rx = dx * right;
            avx += Low(lx, rx);
            Pair ly = dy * left, ry = dy * right;
            avy += Low(ly, ry);
            Pair lz = dz * left, rz = dz * right;
            avz += Low(lz, rz);

            // Jupiter against both outer planets, then Saturn against both.
            Pair jx = First(ax) - bx, jy = First(ay) - by, jz = First(az) - bz;
            Pair js = Scale(jx, jy, jz);
            Pair sx = Second(ax) - bx, sy = Second(ay) - by;
            Pair sz = Second(az) - bz;
            Pair ss = Scale(sx, sy, sz);
            Pair fromJ = js * jupiter, fromS = ss * saturn;
            Pair toJ = js * massB, toS = ss * massB;

            // Transpose the contributions to A, then finish B with 3-4.
            Pair jdx = jx * toJ, sdx = sx * toS;
            avx = avx - Low(jdx, sdx) - High(jdx, sdx);
            bvx = bvx + jx * fromJ + sx * fromS + High(lx, rx);
            Pair jdy = jy * toJ, sdy = sy * toS;
            avy = avy - Low(jdy, sdy) - High(jdy, sdy);
            bvy = bvy + jy * fromJ + sy * fromS + High(ly, ry);
            Pair jdz = jz * toJ, sdz = sz * toS;
            avz = avz - Low(jdz, sdz) - High(jdz, sdz);
            bvz = bvz + jz * fromJ + sz * fromS + High(lz, rz);

            x += vx * Dt; y += vy * Dt; z += vz * Dt;
            ax += avx * Dt; ay += avy * Dt; az += avz * Dt;
            bx += bvx * Dt; by += bvy * Dt; bz += bvz * Dt;
        }

        b[0].X = x; b[0].Y = y; b[0].Z = z;
        b[0].Vx = vx; b[0].Vy = vy; b[0].Vz = vz;
        for (int i = 0; i < 2; i++)
        {
            ref Body a = ref b[i + 1], c = ref b[i + 3];
            a.X = ax[i]; a.Y = ay[i]; a.Z = az[i];
            a.Vx = avx[i]; a.Vy = avy[i]; a.Vz = avz[i];
            c.X = bx[i]; c.Y = by[i]; c.Z = bz[i];
            c.Vx = bvx[i]; c.Vy = bvy[i]; c.Vz = bvz[i];
        }
    }

    static bool Same(double a, double b) =>
        BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b);

    static bool Check(Body[] actual, int steps, bool scalar)
    {
        Body[] expected = SolarSystem();
        if (scalar)
            Advance(expected, steps);
        else
            AdvanceScalar(expected, steps);
        for (int i = 0; i < actual.Length; i++)
        {
            ref Body a = ref actual[i], b = ref expected[i];
            if (!Same(a.X, b.X) || !Same(a.Y, b.Y) || !Same(a.Z, b.Z)
                || !Same(a.Vx, b.Vx) || !Same(a.Vy, b.Vy) || !Same(a.Vz, b.Vz))
                return false;
        }

        // A different length must take the general path even with SIMD.
        Body[] two = [new Body { Mass = 1 }, new Body { X = 1, Mass = 2 }];
        Advance(two, 1);
        return two[0].Vx == 0.02 && two[1].Vx == -0.01
            && two[0].X == 0.0002 && two[1].X == 0.9999;
    }

    // Nine places for this system's energy without linking the general
    // floating-point formatter on a C64.
    static void PrintEnergy(double energy)
    {
        if (!Mos6502.IsProcessor)
        {
            Console.WriteLine(energy.ToString("F9"));
            return;
        }
        // The 6502 runs only the short test. |E| is less than one.
        int units = (int)(Math.Abs(energy) * 1_000_000_000 + 0.5);
        Span<char> fraction = stackalloc char[9];
        for (int i = fraction.Length - 1; i >= 0; i--)
        {
            fraction[i] = (char)('0' + units % 10);
            units /= 10;
        }
        Console.Write(energy < 0 ? "-0." : "0.");
        Console.WriteLine(fraction);
    }

    public static int Main()
    {
        // A 6502 has no command line. Leave out argument decoding there.
        int steps = 10;
        bool scalar = false, check = true;
        if (!Mos6502.IsProcessor)
        {
            string[] args = Environment.GetCommandLineArgs();
            check = args.Length <= 1;
            if (args.Length == 3)
                scalar = args[2] == "scalar";
#if (MACOS && ARM64) || ZERO_NATIVE_LOOPS
            else
                scalar = true;
#endif
            if (args.Length > 3 || (args.Length == 3 && !scalar && args[2] != "manual")
                || (!check && (!int.TryParse(args[1], out steps) || steps < 0)))
            {
                Console.WriteLine("Usage: NBody [steps [scalar|manual]]");
                return 1;
            }
        }

        Body[] bodies = SolarSystem();
        PrintEnergy(Energy(bodies));
        if (scalar)
            AdvanceScalar(bodies, steps);
        else
            Advance(bodies, steps);
        PrintEnergy(Energy(bodies));
        if (Vector128.IsHardwareAccelerated && check && !Check(bodies, steps, scalar))
        {
            Console.WriteLine("N-body check failed");
            return 1;
        }
        return 0;
    }
}
