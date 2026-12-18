"""Check the strength of Zero's scalar proofs with DotNetProve 0.1.8.

Run python3 scripts/prove/mutate.py, optionally with one Type::Method.
The CLI checks the original implementation and its direct proof callers
before changing one operation at a time. Use the host core at both widths.
"""

import argparse
from collections import Counter
import json
import os
from pathlib import Path
import subprocess
import tempfile


# Select each implementation explicitly. An unfiltered scan also mutates
# reference functions and silently omits methods it can't analyze.
TARGETS = [
    "StrBounds::EditLength",  # The slowest proof. Start it first.
    "StrBounds::InitialCapacity",
    "StrBounds::HasRoom",
    "StrBounds::AppendCapacity",
    "StrBounds::EditCapacity",
    "StrBounds::ValidRange",
    "System.Runtime.AsyncFlowRules::Capture",
    "System.Runtime.AsyncFlowRules::MustCopy",
    "System.Runtime.AsyncFlowRules::SlotBytes",
    "Arena::ValidAlign",
    "ListStorage::IsFull",
    "ListStorage::HasRoom",
    "ListStorage::GrowthCapacity",
    "ListStorage::InRange",
    "DictStorage::Grow",
    "DictStorage::Bucket",
    "DictStorage::FreeLink",
    "InboxState::CanSpin",
    "InboxState::NeedsWake",
    "InboxState::List",
    "WorkBounds::Slot",
    "WorkBounds::Next",
    "WorkBounds::Stop",
]


def outside_domain(row):
    # DictStorage.InitialCapacity and Grow produce powers of two. Moving
    # the cutoff down one changes Grow only at 2^30 - 1. Keep this survivor
    # visible and reject any other change, including raising the cutoff.
    return (row["method"] == "DictStorage::Grow(Int32)Int32"
            and row["site"] == "IL_0001"
            and row["change"] == "1073741824 -> 1073741823"
            and row["counterexample"] == ["capacity = 1073741823 (0x3FFFFFFF)"])


def check(target, report, exit_code):
    rows = report["mutations"]
    errors = list(report["errors"])
    sites = {32: set(), 64: set()}
    counts = Counter()
    for row in rows:
        width, status = row["width"], row["status"]
        site = (row["site"], row["change"])
        if (row["method"].split("(")[0] != target or width not in sites
                or site in sites[width] or not row["specs"]):
            errors.append(f"Unexpected or uncovered mutation: {row}")
            continue
        sites[width].add(site)
        counts[status] += 1
        if status in ("killed", "equivalent"):
            continue
        detail = f"{target} ({width}) {site[0]} {site[1]} {status}"
        if status == "survived" and outside_domain(row):
            print(f"  {detail} outside the power-of-two domain")
        else:
            errors.append(f"{detail} — {row.get('failure') or row['message']}")
    if not sites[32] or sites[32] != sites[64]:
        errors.append("Expected the same nonempty set of edits at 32 and 64 bits")
    if exit_code != (1 if counts["survived"] else 0) or (
            report["expectationsMet"] != (exit_code == 0)):
        errors.append(f"Unexpected prover result (exit {exit_code})")
    for error in errors:
        print(f"FAIL {target} {error}")
    print(target, ", ".join(f"{n} {kind}" for kind, n in counts.items()), flush=True)
    return not errors


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("target", nargs="?", choices=TARGETS)
    target = parser.parse_args().target
    tool = os.environ.get("DOTNET_PROVE", Path.home() / ".dotnet/tools/dotnet-prove")
    project = Path(__file__).parent / "specs" / "Specs.csproj"
    with tempfile.TemporaryDirectory() as folder:
        out = Path(folder)
        subprocess.run([
            "dotnet", "build", project, "-c", "Release", "-o", out,
            "-m:1", "-nologo", "-v:q", "-clp:ErrorsOnly",
            "-p:DefineConstants=DEBUG%3BTRACE%3BCONTRACTS_FULL",
        ], check=True)
        ok = True
        for name in [target] if target else TARGETS:
            print(f"== Mutating {name} at 32 and 64 bits", flush=True)
            result = subprocess.run([
                tool, out / "Specs.dll", "--no-neighbours",
                "--corelib", out / "System.Private.CoreLib.dll",
                "--widths", "32,64", "--mutate", "--only", name, "--report", "json",
            ], stdout=subprocess.PIPE, text=True)
            try:
                report = json.loads(result.stdout)
            except json.JSONDecodeError:
                raise SystemExit(f"FAIL {name} invalid prover output (exit {result.returncode})\n"
                                 f"{result.stdout[:1000]}")
            if not check(name, report, result.returncode):
                ok = False
        return 0 if ok else 1


if __name__ == "__main__":
    raise SystemExit(main())
