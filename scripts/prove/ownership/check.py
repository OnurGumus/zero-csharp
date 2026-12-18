"""Run the ownership trial with global DotNetProve 0.1.8 and the host zerocore."""

import argparse
import json
import os
from pathlib import Path
import subprocess
import tempfile


# Ownership diagnostics are errors, so check their exact kind as well as
# requiring a proof for each good case. A skip or a missing method fails.
expected = {
    "Take": None,
    "Transfer": None,
    "OldAlias": "possible use after move",
    "OldPeek": "possible use of a borrow after a write or mutable borrow",
    "Middle": None,
    "ResumeParent": None,
    "ExpiredChild": "possible use of an ended mutable loan",
    "ReadCount": None,
    "WriteThroughReader": "list mutation requires exclusive access",
    "KeepValue": None,
    "ExpiredList": "possible use after object scope disposal",
}


def check(report, expected):
    if report["error"]:
        raise SystemExit(report["error"])
    pending = {(name, width) for name in expected for width in (32, 64)}
    for row in report["checks"]:
        name, width = row["method"], row["width"]
        if (name, width) not in pending:
            raise SystemExit(f"Unexpected check {row['signature']} at {width} bits")
        pending.remove((name, width))
        reason = expected[name]
        if reason is None:
            valid = row["status"] == "proved"
        else:
            message = f"[Ownership] {reason} at Ownership::{name} "
            valid = row["status"] == "error" and row["message"].startswith(message)
        if not valid:
            raise SystemExit(f"FAIL {name} ({width} bits) {row['message']}")
        print(f"ok   {name} ({width} bits) {reason or 'proved'}")
    if pending:
        raise SystemExit(f"Missing checks {sorted(pending)}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--collections", action="store_true",
                        help="also test the development prover's Zero collection model")
    collections = parser.parse_args().collections
    if collections:
        expected.update({
            "GrowOutside": None,
            "OldStorage": "possible use of an ended mutable loan",
            "ArraySlice": None,
            "OldSlice": "possible use of an ended mutable loan",
            "LocalBuffer": None,
            "ExpiredBuffer": "possible use after object scope disposal",
            "PublishBuffer": "possible arena escape through a queue element store",
        })
    tool = os.environ.get("DOTNET_PROVE", Path.home() / ".dotnet/tools/dotnet-prove")
    project = Path(__file__).with_name("Ownership.csproj")
    with tempfile.TemporaryDirectory() as folder:
        out = Path(folder)
        subprocess.run([
            "dotnet", "build", project, "-c", "Release", "-o", out,
            f"-p:ZeroCollectionLoans={str(collections).lower()}",
            "-m:1", "-nologo", "-v:q", "-clp:ErrorsOnly",
        ], check=True)
        result = subprocess.run([
            tool, out / "Ownership.dll",
            "--no-neighbours", "--corelib", out / "System.Private.CoreLib.dll",
            "--ref", out / "BflatLib.dll", "--widths", "32,64", "--report", "json",
        ], stdout=subprocess.PIPE, text=True)
        if result.returncode != 1:  # The deliberate errors must be present.
            raise SystemExit(f"Unexpected prover exit {result.returncode}\n{result.stdout}")
        check(json.loads(result.stdout), expected)
