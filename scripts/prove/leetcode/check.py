"""Check every LeetCode 75 claim against the host Zero libraries at both widths."""
from collections import Counter
import json
import os
from pathlib import Path
import re
import subprocess
import tempfile

from instrument import prepare


here = Path(__file__).resolve().parent
tool = [os.environ.get("DOTNET_PROVE", str(Path.home() / ".dotnet/tools/dotnet-prove"))]
if dll := os.environ.get("DOTNET_PROVE_DLL"):
    tool = ["dotnet", Path(dll).resolve()]

# Catch missing examples, missing entry points and duplicate verdicts.
claims = []
for source in here.glob("*.cs"):
    for block in source.read_text().split("namespace LeetCode75Sample.")[1:]:
        problem = block.split()[0]
        for method in re.findall(r"\[Prove\b[^\]]*\]\s+static (?:void|bool) (\w+)\(", block):
            claims.append(f"LeetCode75Sample.{problem}.Proof::{method}")
if len(set(claims)) != 86 or len({c.split(".")[1] for c in claims}) != 75:
    raise SystemExit("Expected 86 distinct proof methods covering all 75 problems")
for ctor in ("RecentCounter.RecentCounter", "Trie.Trie", "StockSpan.StockSpanner",
             "SmallestInfiniteSet.SmallestInfiniteSet"):
    claims.append(f"LeetCode75Sample.{ctor}::.ctor")
expected = Counter((method, width) for method in claims for width in (32, 64))

with tempfile.TemporaryDirectory() as folder:
    out = Path(folder) / "out"
    solutions = Path(folder) / "solutions"
    prepare(here.parents[2] / "samples/LeetCode75", solutions)
    subprocess.run([*tool, "annotations", "csharp"], cwd=folder, check=True)
    subprocess.run(["dotnet", "build", here / "LeetCode75.csproj", "-c", "Release",
                    f"-p:Annotations={folder}/Prove.cs", f"-p:Solutions={solutions}", "-o", out,
                    "--disable-build-servers", "-m:1"], check=True)
    run = subprocess.run([*tool, out / "LeetCode75.dll", "--no-neighbours",
                          "--corelib", out / "System.Private.CoreLib.dll",
                          "--ref", out / "BflatLib.dll", "--widths", "32,64",
                          "--timeout", os.environ.get("PROVE_TIMEOUT", "300"),
                          "--report", "json"], stdout=subprocess.PIPE, text=True)
    report = json.loads(run.stdout)

seen = Counter()
passed = 0
for check in report["checks"]:
    key = (check["signature"].split("(")[0], check["width"])
    seen[key] += 1
    if (check["status"] == "proved" and check["expectationMet"] and
            not check["expectedFailure"] and not check["assumptions"] and
            not check["opaqueAssumptions"]):
        passed += 1
    else:
        print(*key, check["status"], check["message"], check["assumptions"],
              check["opaqueAssumptions"])
for key in expected - seen:
    print("Missing", *key)
for key in seen - expected:
    print("Unexpected or duplicate", *key)
print(f"{passed}/{sum(expected.values())} checks proved (32 and 64 bits)")
if run.returncode or report["error"] or not report["expectationsMet"] or seen != expected or passed != sum(seen.values()):
    raise SystemExit(report["error"] or 1)
