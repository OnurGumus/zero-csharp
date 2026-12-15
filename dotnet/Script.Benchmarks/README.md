# Running a precompiled rule in .NET

The two workloads here model a service that compiles a rule once, then
evaluates it for many inputs. The tier rule doubles values of 20 or more.
The sum rule uses a loop to add the integers from 1 through the input.

From the repository root, build in Release and run without tiered
compilation so the JIT does not change optimization tiers during the test.

```sh
dotnet build dotnet/Script.Benchmarks -c Release
DOTNET_TieredCompilation=0 dotnet dotnet/Script.Benchmarks/bin/Release/net11.0/Script.Benchmarks.dll
```

One local run on macOS Arm64, .NET 11.0.0, with ZeroScript 0.1.0-preview.7,
Jint 4.4.2 and MoonSharp 2.0.0 gave the following medians.

| Engine | Tier, ns/run | Tier, bytes/run | Sum, ns/run | Sum, bytes/run |
|---|---:|---:|---:|---:|
| ZeroScript | 34 | 0 | 878 | 0 |
| Jint | 200 | 368 | 2,348 | 480 |
| MoonSharp | 211 | 690 | 2,679 | 7,480 |

Each engine warms up for 32,768 calls, checking every result against C#.
Seven timed batches of 32,768 calls each cycle through inputs 0 to 31.
Each batch checks the sum of the results. Allocations count managed bytes
on the calling thread via `GC.GetAllocatedBytesForCurrentThread()`.

The timer includes passing the integer, invoking the rule and reading
its answer. Jint and MoonSharp use cached function objects and reusable
argument arrays. ZeroScript uses `Start` with its default budgets and
`Run`. No execution limits were added to Jint or MoonSharp. All three
use a single engine on a single thread.

Construction, parsing, compilation and the engine's retained storage fall
outside the measurement. These small integers give the same answers in
all three languages. Try representative inputs before extrapolating to
a workload with strings, async calls or frequent recompilation. Timings
depend on hardware, runtime configuration and other work on the machine.
