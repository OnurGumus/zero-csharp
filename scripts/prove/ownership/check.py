"""Run the ownership checks with global DotNetProve 0.1.8 and the host zerocore."""

import argparse
import json
import os
from pathlib import Path
import subprocess
import tempfile


# Ownership diagnostics are errors, so check their exact kind as well as
# requiring a proof for each good case. A skip or a missing method fails.
orders = {
    "EmptyOrder": "possible use after move",
    "CountItems": None,
    "BadCount": "list mutation requires exclusive access",
    "Send": None,
    "ClearAfterSend": "possible use after move",
    "FirstOrderSize": None,
    "LateCount": "possible use after object scope disposal",
    "CountBeforeClosing": None,
}

expected = {
    **orders,
    "FinishLine": None,
    "HasNewline": None,
    "CheckLine": None,
    "OldDraft": "possible use after move",
    "ExpiredLine": "possible use after object scope disposal",
    "Take": None,
    "Transfer": None,
    "OldAlias": "possible use after move",
    "OldPeek": "possible use of a borrow after a write or mutable borrow",
    "Middle": None,
    "ResumeParent": None,
    "ExpiredChild": "possible use of an ended mutable loan",
    "View": None,
    "WrongSource": "return outside declared [BorrowedFrom] sources",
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


def verify(tool, out, assembly, expected, references=()):
    command = [tool, assembly, "--no-neighbours", "--corelib", out / "System.Private.CoreLib.dll",
               "--ref", out / "BflatLib.dll", "--widths", "32,64", "--report", "json"]
    for reference in references:
        command.extend(["--ref", reference])
    result = subprocess.run(command, stdout=subprocess.PIPE, text=True)
    if result.returncode != 1:  # The deliberate errors must be present.
        raise SystemExit(f"Unexpected prover exit {result.returncode}\n{result.stdout}")
    check(json.loads(result.stdout), expected)


def fsharp(tool, out, source):
    # Compile against the same BflatLib as the C# cases, using Zero's FSharp.Core.
    sdk = os.environ.get("ZERO_FSHARP_SDK")
    if not sdk:
        latest = subprocess.check_output(["dotnet", "--list-sdks"], text=True).splitlines()[-1]
        version, root = latest.split(" ", 1)
        sdk = Path(root.strip("[]")) / version
    core = out / "fsharp"
    subprocess.run([
        source.resolve().parents[3] / "fsharp/build-core.sh",
        out / "System.Private.CoreLib.dll", out / "BflatLib.dll", core,
    ], check=True)
    assembly = out / "OwnershipFs.dll"
    references = [core / "System.Runtime.Extensions.dll", core / "FSharp.Core.dll",
                  out / "FSharp.Printf.dll", out / "FSharp.Control.dll", out / "Thoth.Json.dll"]
    subprocess.run([
        "dotnet", Path(sdk) / "FSharp/fsc.dll", "--nologo", "--noframework",
        "--targetprofile:netcore", "--reflectionfree", "--optimize+", "--target:library", "--nowarn:75",
        "--metadataversion:v4.0.30319", f"--out:{assembly}", f"-r:{core}/System.Runtime.dll",
        *(f"-r:{path}" for path in references),
        f"-r:{out}/BflatLib.dll", source,
    ], check=True)
    verify(tool, out, assembly, {
        **{name[0].lower() + name[1:]: reason for name, reason in orders.items()},
        "finishLine": None, "hasNewline": None, "checkLine": None,
        "oldDraft": "possible use after move",
        "expiredLine": "possible use after object scope disposal",
        "take": None, "transfer": None, "oldAlias": "possible use after move",
    }, references)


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
        verify(tool, out, out / "Ownership.dll", expected)
        fsharp(tool, out, project.with_suffix(".fs"))
