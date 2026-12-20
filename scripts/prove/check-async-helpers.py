"""Check the native SDK async fixtures with a request-aware DotNetProve build."""
import json
import os
from pathlib import Path
import re
import subprocess
import tempfile

root = Path(__file__).resolve().parents[2]
ref = root / "sdk/ZeroCSharp.Sdk/payload/ref"
tool = os.environ.get("DOTNET_PROVE", Path.home() / ".dotnet/tools/dotnet-prove")
core, lib = ref / "System.Private.CoreLib.dll", ref / "BflatLib.dll"
if not lib.is_file():
    raise SystemExit("Build the SDK payload first with ./build.sh --sdk-payload sdk/ZeroCSharp.Sdk/payload")
version, directory = subprocess.check_output(["dotnet", "--list-sdks"], text=True).splitlines()[-1].split(" [")
sdk = Path(directory.rstrip("]")) / version

# Keep proof annotations out of the guide excerpts. Compile the whole
# executable, including the handler registrations and unannotated helpers.
methods = ["ReadAsync", "OffsetAsync", "LoadAsync", "Handle", "LoadDishAsync", "CountOrderAsync"]


def check(work, lang, optimize, case, reason):
    fixture = root / "sdk/test/fixtures" / (lang + "temporaryasync")
    source = work / ("Program." + lang)
    assembly = work / (lang + "temporaryasync.dll")
    text = (fixture / source.name).read_text()
    if lang == "cs":
        names = methods
        compiler = [sdk / "Roslyn/bincore/csc.dll", "-noconfig", "-nostdlib",
                    "-langversion:preview", "-features:updated-memory-safety-rules", f"-r:{core}"]
        refs = []
        pattern = r"^    static async Task<int> ({})\("
        marker = "    [NoEscape]"
    else:
        names = [name[0].lower() + name[1:] for name in methods]
        compiler = [sdk / "FSharp/fsc.dll", "--noframework", "--targetprofile:netcore",
                    "--reflectionfree", "--nowarn:75", "--metadataversion:v4.0.30319",
                    f"-r:{ref}/fsharp/System.Runtime.dll"]
        refs = [ref / name for name in ("fsharp/System.Runtime.Extensions.dll", "fsharp/FSharp.Core.dll",
                                        "FSharp.Control.dll", "FSharp.Printf.dll")]
        pattern = r"^let (?:rec )?({})\b"
        marker = "[<NoEscape>]"
    source.write_text(re.sub(pattern.format("|".join(names)), lambda m: marker + "\n" + m[0], text, flags=re.M))
    prefix = "-" if lang == "cs" else "--"
    if case:
        compiler.append(prefix + "define:" + case)
    subprocess.run(["dotnet", *compiler, prefix + "nologo", prefix + "optimize" + optimize,
                    prefix + "out:" + str(assembly), f"-r:{lib}", *(f"-r:{r}" for r in refs), source], check=True)
    command = [tool, assembly, "--corelib", core, "--no-neighbours", "--ref", lib,
               "--widths", "32,64", "--report", "json"]
    for r in refs:
        command.extend(["--ref", r])
    # For a deliberate mistake, require the entry point to report the
    # escape even if it occurs inside a nested helper.
    if case:
        names = [name for name in names if name.lower() == "handle"]
        command.extend(["--only", names[0]])
    result = subprocess.run(command, stdout=subprocess.PIPE, text=True)
    report = json.loads(result.stdout)
    pending = {(name, width) for name in names for width in (32, 64)}
    for row in report["checks"]:
        key = row["method"], row["width"]
        valid = (row["status"] == "error" and reason in row["message"]
                 if case else row["status"] == "proved")
        if key not in pending or not valid:
            raise SystemExit(f"Unexpected verdict for {key} {case}: {row['message']}")
        pending.remove(key)
    if pending or result.returncode != int(bool(case)) or report["error"]:
        raise SystemExit(f"Unexpected report for {case}, missing {sorted(pending)}. {report['error'] or ''}")
    outcome = "rejected " + case if case else f"proved {len(names)} methods"
    print(f"ok   {lang} optimize{optimize}: {outcome} at 32 and 64 bits")


with tempfile.TemporaryDirectory() as folder:
    for language in ("cs", "fs"):
        for mode in ("+", "-"):
            check(Path(folder), language, mode, "", "")
            check(Path(folder), language, mode, "HELPER_LEAK", "possible arena escape through a static field")
            for case in ("HELPER_DROP", "HELPER_LATER", "HELPER_AWAITER"):
                check(Path(folder), language, mode, case, "possible unjoined request task")
