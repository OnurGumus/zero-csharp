#!/usr/bin/env python3
"""Measure dedicated producer/consumer threads on zero and .NET 11."""

from pathlib import Path
import platform
import shutil
from statistics import median
import subprocess
import tempfile
from xml.sax.saxutils import quoteattr

here = Path(__file__).resolve().parent
feed = here.parents[1] / "sdk/feed"
packages = list(feed.glob("ZeroCSharp.Sdk.*.nupkg"))
if len(packages) != 1:
    raise SystemExit("Run sdk/pack.sh first to produce one local SDK version.")
version = packages[0].stem.removeprefix("ZeroCSharp.Sdk.")


def run(root, native):
    name = "zero" if native else "net11"
    project = root / name
    project.mkdir()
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
    rows = subprocess.check_output(command, text=True, timeout=120).splitlines()
    samples = {}
    for row in rows:
        size, count, ticks, frequency = map(int, row.split())
        samples.setdefault(size, []).append(ticks / frequency / count)
    if sorted(samples) != [64, 4096] or any(len(s) != 5 for s in samples.values()):
        raise RuntimeError("Missing measurements")
    for size, times in samples.items():
        seconds = median(times)
        print(f"{name:5} {size:4} B   {seconds * 1e6:7.2f} us/write   "
              f"{size / seconds / 2**20:7.1f} MiB/s", flush=True)


with tempfile.TemporaryDirectory() as tmp:
    root = Path(tmp)
    (root / "NuGet.Config").write_text(f"""<configuration>
  <packageSources>
    <clear/>
    <add key="local" value={quoteattr(str(feed))}/>
    <add key="nuget" value="https://api.nuget.org/v3/index.json"/>
  </packageSources>
</configuration>""")
    dotnet = subprocess.check_output(["dotnet", "--version"], text=True).strip()
    print(f"{platform.platform()}, zero {version}, .NET SDK {dotnet}", flush=True)
    run(root, True)
    run(root, False)
