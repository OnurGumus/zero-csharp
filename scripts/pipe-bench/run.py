#!/usr/bin/env python3
"""Measure pipe handoffs, process CPU and throughput on zero and .NET 11."""

import argparse
from pathlib import Path
import resource
import platform
import shutil
from statistics import median
import subprocess
import tempfile
from xml.sax.saxutils import quoteattr

here = Path(__file__).resolve().parent
cases = ["handoff", "buffered", "burst", "delayed", "contended"]


def version_in(feed):
    packages = list(feed.glob("ZeroCSharp.Sdk.*.nupkg"))
    if len(packages) != 1:
        raise SystemExit(f"Expected one SDK version in {feed}. Run sdk/pack.sh first.")
    version = packages[0].stem.removeprefix("ZeroCSharp.Sdk.")
    if not (feed / f"ZeroCSharp.Pipelines.{version}.nupkg").exists():
        raise SystemExit(f"Missing Pipelines {version} in {feed}")
    return version


def build(root, name, feed):
    native = name != "net11"
    version = version_in(feed)
    project = root / name
    project.mkdir()
    (project / "NuGet.Config").write_text(f"""<configuration>
  <packageSources>
    <clear/>
    <add key="local" value={quoteattr(str(feed))}/>
    <add key="nuget" value="https://api.nuget.org/v3/index.json"/>
  </packageSources>
</configuration>""")
    shutil.copy(here / "Program.cs", project)
    sdk = f"ZeroCSharp.Sdk/{version}" if native else "Microsoft.NET.Sdk"
    target = "" if native else "<TargetFramework>net11.0</TargetFramework>"
    reference = (f'<PackageReference Include="ZeroCSharp.Pipelines" Version="{version}"/>'
                 if native else "")
    (project / "bench.csproj").write_text(f"""<Project Sdk="{sdk}">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <NuGetAudit>false</NuGetAudit>
    {target}
  </PropertyGroup>
  <ItemGroup>{reference}</ItemGroup>
</Project>""")
    subprocess.run(["dotnet", "build", "-c", "Release", "-v:q"], cwd=project, check=True)
    out = project / "bin/Release"
    command = ([out / "zero03/bench"] if native else
               ["dotnet", out / "net11.0/bench.dll"])
    return command


def measure(command, case):
    before = resource.getrusage(resource.RUSAGE_CHILDREN)
    rows = subprocess.check_output([*command, case], text=True, timeout=120).splitlines()
    after = resource.getrusage(resource.RUSAGE_CHILDREN)
    if len(rows) != 5:
        raise RuntimeError(f"Missing measurements for {case}")
    times = []
    for row in rows:
        size, count, ticks, frequency, warmup = map(int, row.split())
        times.append(ticks / frequency / count)
    cpu = (after.ru_utime - before.ru_utime) + (after.ru_stime - before.ru_stime)
    return size, median(times), cpu / (count * len(rows) + warmup)


parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--baseline-feed", type=Path, help="an older feed with a distinct version")
parser.add_argument("--rounds", type=int, default=3)
args = parser.parse_args()
if args.rounds < 1:
    parser.error("expected a positive round count")
feed = here.parents[1] / "sdk/feed"
feeds = {"zero": feed, "net11": feed}
if args.baseline_feed:
    feeds["before"] = args.baseline_feed.resolve()
    if version_in(feeds["before"]) == version_in(feed):
        parser.error("use distinct versions to prevent NuGet cache collisions")
    print(f"Baseline {version_in(feeds['before'])}")
with tempfile.TemporaryDirectory() as tmp:
    dotnet = subprocess.check_output(["dotnet", "--version"], text=True).strip()
    print(f"{platform.platform()}, zero {version_in(feed)}, .NET SDK {dotnet}", flush=True)
    commands = {name: build(Path(tmp), name, path) for name, path in feeds.items()}
    print("workload    runtime   us/write   CPU us/write    MiB/s")
    names = list(commands)
    for case in cases:
        samples = {name: [] for name in names}
        for _ in range(args.rounds):
            for name in names:
                samples[name].append(measure(commands[name], case))
            names = names[1:] + names[:1]
        for name, results in samples.items():
            size, elapsed, cpu = map(median, zip(*results))
            print(f"{case:11} {name:7} {elapsed * 1e6:9.2f} {cpu * 1e6:14.2f} "
                  f"{size / elapsed / 2**20:8.1f}", flush=True)
