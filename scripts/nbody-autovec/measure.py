"""Compare identical workloads in rotating order and check every result."""

import argparse
from pathlib import Path
import statistics
import subprocess
import time

BENCH = Path("bin/nbody-autovec/bench")


def run(mode, steps, rust):
    if mode == "rust":
        command = [rust, "fixed"]
    elif mode.startswith("fs-"):
        command = [BENCH.parent / "fs" / "bench", mode[3:]]
    else:
        command = [BENCH, mode]
    start = time.perf_counter()
    output = subprocess.check_output([*command, str(steps)], text=True).split()
    elapsed = time.perf_counter() - start
    if mode == "rust":
        output = output[1:]  # Discard Rust's internal timer, use wall time for all.
    if len(output) != (32 if mode == "rust" else 37):
        raise SystemExit(f"Unexpected output for {mode} at {steps} steps")
    return elapsed, output


def compare(steps, order, rust):
    results = {}
    times = {}
    for name in order:
        times[name], results[name] = run(name, steps, rust)

    scalar = results["scalar"]
    for name, values in results.items():
        expected = scalar
        if name == "rust":
            # Rust prints only the six changing fields per body.
            expected = scalar[:2] + [v for i, v in enumerate(scalar[2:]) if i % 7 != 6]
        if values != expected:
            i = next(j for j, v in enumerate(values) if v != expected[j])
            raise SystemExit(f"{name} at {steps} steps, output {i + 1} differs "
                             f"from scalar ({values[i]} vs {expected[i]})")
    return times, scalar[1]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--steps", type=int, default=50_000_000)
    parser.add_argument("--rounds", type=int, default=5)
    parser.add_argument("--fsharp", action="store_true", help="Include F# scalar and LLVM builds")
    parser.add_argument("--rust", type=Path, help="Path to the optional bench.rs executable")
    args = parser.parse_args()
    if args.rounds < 1 or not 1 <= args.steps <= 2_147_483_647:
        parser.error("Use positive rounds and a positive Int32 step count")
    modes = ["scalar", "unroll", "auto", "manual"]
    if args.fsharp:
        modes.extend(["fs-scalar", "fs-unroll", "fs-auto"])
    if args.rust:
        args.rust = args.rust.resolve(strict=True)
        modes.append("rust")

    for steps in (0, 1, 10, 10_000, 1_000_000):
        compare(steps, modes, args.rust)
    print("State matched through warmup. Comparing every timed run.", flush=True)
    print(f"{args.steps:,} steps  " + "  ".join(f"{m:>9}" for m in modes), flush=True)
    samples = []
    for rep in range(args.rounds):
        pivot = rep % len(modes)
        row, energy = compare(args.steps, modes[pivot:] + modes[:pivot], args.rust)
        samples.append(row)
        print(f"{rep + 1:>16}  " + "  ".join(f"{row[m]:9.4f}" for m in modes), flush=True)
    medians = [statistics.median(row[m] for row in samples) for m in modes]
    print("   median wall s  " + "  ".join(f"{t:9.4f}" for t in medians))
    print(f"All states matched. Final energy {energy}")


if __name__ == "__main__":
    main()
