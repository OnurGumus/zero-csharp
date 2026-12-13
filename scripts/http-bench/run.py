#!/usr/bin/env python3
"""Compare zero and .NET 11 HttpClient on a private HTTP/1.1 loopback peer."""

import argparse
import csv
from itertools import permutations
import os
from pathlib import Path
import platform
import shutil
import socket
from statistics import median
import subprocess
import tempfile
import time
from xml.sax.saxutils import quoteattr

HERE = Path(__file__).resolve().parent
CASES = [
    ("fresh", 64, False),
    ("pooled", 64, False),
    ("pooled", 64, True),
    ("pooled", 4096, False),
    ("pooled", 4096, True),
    ("pooled", 8193, True),
    ("pooled", 65536, False),
]


def feed_version(parser, feed):
    packages = list(feed.glob("ZeroCSharp.Sdk.*.nupkg"))
    if len(packages) != 1:
        parser.error(f"expected one ZeroCSharp.Sdk package in {feed}, run sdk/pack.sh first")
    version = packages[0].stem[len("ZeroCSharp.Sdk."):]
    for name in ("Http", "Pipelines"):
        if not (feed / f"ZeroCSharp.{name}.{version}.nupkg").exists():
            parser.error(f"missing ZeroCSharp.{name} {version} in {feed}")
    return version


def build(root, feed, version, clients):
    root.mkdir()
    (root / "NuGet.Config").write_text(f"""<configuration>
  <packageSources>
    <clear/>
    <add key="local" value={quoteattr(str(feed))}/>
    <add key="nuget" value="https://api.nuget.org/v3/index.json"/>
  </packageSources>
</configuration>""")
    commands = {}
    for name in clients:
        project = root / name
        project.mkdir()
        shutil.copy(HERE / "Client.cs", project)
        native = name != "net11"
        sdk = f"ZeroCSharp.Sdk/{version}" if native else "Microsoft.NET.Sdk"
        reference = (f'<PackageReference Include="ZeroCSharp.Http" Version="{version}"/>'
                     if native else "")
        target = "" if native else "<TargetFramework>net11.0</TargetFramework>"
        (project / "httpbench.csproj").write_text(f"""<Project Sdk="{sdk}">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <NuGetAudit>false</NuGetAudit>
    {target}
  </PropertyGroup>
  <ItemGroup>{reference}</ItemGroup>
</Project>""")
        subprocess.run(["dotnet", "build", "-c", "Release", "-v:q"], cwd=project, check=True)
        out = project / "bin/Release"
        commands[name] = ([str(out / "zero03/httpbench")] if native else
                          ["dotnet", str(out / "net11.0/httpbench.dll")])
    return commands


def response(size, chunked):
    body = (bytes(range(256)) * ((size + 255) // 256))[:size]
    status = b"HTTP/1.1 200 OK\r\n"
    if not chunked:
        return status + b"Content-Length: %d\r\n\r\n" % size + body
    chunks = []
    for offset in range(0, size, 1024):
        data = body[offset:offset + 1024]
        chunks.append(b"%x\r\n" % len(data) + data + b"\r\n")
    return status + b"Transfer-Encoding: chunked\r\n\r\n" + b"".join(chunks) + b"0\r\n\r\n"


def serve(listener, process, reply, total):
    connections = requests = 0
    listener.settimeout(1)
    deadline = time.monotonic() + 15
    while requests < total:
        try:
            conn, _ = listener.accept()
        except socket.timeout:
            if time.monotonic() >= deadline:
                raise TimeoutError(f"No connection after {requests}/{total} requests")
            if process.poll() is not None:
                raise RuntimeError(f"Client exited after {requests}/{total} requests")
            continue
        connections += 1
        with conn:
            conn.settimeout(10)
            conn.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
            while True:
                head = conn.recv(4096)
                if not head:
                    break
                while b"\r\n\r\n" not in head:
                    part = conn.recv(4096)
                    if not part or len(head) > 16384:
                        raise RuntimeError("Incomplete or oversized request")
                    head += part
                if (not head.startswith(b"GET / HTTP/1.1\r\n") or
                        head.index(b"\r\n\r\n") != len(head) - 4 or requests >= total):
                    raise RuntimeError(f"Unexpected request {head!r}")
                conn.sendall(reply)
                requests += 1
        deadline = time.monotonic() + 15
    return connections


def trial(name, command, case, warmup, count):
    mode, size, chunked = case
    load = round(os.getloadavg()[0], 2)
    reply = response(size, chunked)
    with socket.socket() as listener:
        listener.bind(("127.0.0.1", 0))
        listener.listen()
        url = f"http://127.0.0.1:{listener.getsockname()[1]}/"
        args = [url, str(size), str(warmup), str(count), mode]
        with subprocess.Popen(command + args, stdout=subprocess.PIPE, text=True,
                              env=dict(os.environ, DOTNET_TieredCompilation="0")) as process:
            try:
                connections = serve(listener, process, reply, warmup + count)
                output, _ = process.communicate(timeout=10)
            finally:
                if process.poll() is None:
                    process.kill()
            if process.returncode:
                raise subprocess.CalledProcessError(process.returncode, command)
    expected = warmup + count if mode == "fresh" else 1
    if connections != expected:
        raise RuntimeError(f"{mode} expected {expected} connections, saw {connections}")
    if name == "net11":
        runtime, output = output.splitlines()
        if not runtime.startswith("11."):
            raise RuntimeError(f"Expected .NET 11, got {runtime}")
    else:
        runtime = "native"
    hz, ticks, p50, p95, p99, heap, arena = map(int, output.split())
    return dict(client=name, runtime=runtime, mode=mode, size=size,
                framing="chunked" if chunked else "fixed", warmup=warmup,
                count=count, connections=connections, load_1m=load,
                requests_per_s=round(count * hz / ticks, 3),
                p50_us=round(p50 * 1e6 / hz, 3), p95_us=round(p95 * 1e6 / hz, 3),
                p99_us=round(p99 * 1e6 / hz, 3), heap_bytes=round(heap / count, 3),
                arena_bytes=round(arena / count, 3) if name != "net11" else None)


def report(trials):
    def mid(key):
        return median(t[key] for t in trials)

    row = trials[0]
    arena = f"{mid('arena_bytes'):.1f}" if row["client"] != "net11" else "-"
    print(f"{row['client']:6} {row['mode']:6} {row['size']:5} {row['framing']:7}"
          f" {mid('requests_per_s'):7.0f} {mid('p50_us'):8.2f} {mid('p95_us'):8.2f}"
          f" {mid('p99_us'):8.2f} {mid('heap_bytes'):10.1f} {arena:>11}", flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--rounds", type=int, default=6)
    parser.add_argument("--warmup", type=int, default=150)
    parser.add_argument("--count", type=int, default=3000, help="measured pooled GETs per trial")
    parser.add_argument("--fresh", type=int, help="fresh GETs per trial (750, or 450 with baseline)")
    parser.add_argument("--baseline-feed", type=Path, help="also time an earlier zero package feed")
    parser.add_argument("--output", type=Path, help="save trials in execution order as CSV")
    args = parser.parse_args()
    # With three clients, 6 x 3 x 900 fresh connections almost exhausts
    # macOS's 16,384 ephemeral ports before sockets leave TIME_WAIT.
    if args.fresh is None:
        args.fresh = 450 if args.baseline_feed else 750
    if min(args.rounds, args.warmup, args.count, args.fresh) <= 0:
        parser.error("rounds and request counts must be positive")
    feed = Path(os.environ.get("ZERO_FEED", HERE.parents[1] / "sdk/feed")).resolve()
    version = feed_version(parser, feed)
    if args.baseline_feed:
        baseline = feed_version(parser, args.baseline_feed)
        if baseline == version:
            parser.error("use distinct package versions so NuGet can resolve both clients")
        print(f"before: zero {baseline}")
    dotnet = subprocess.check_output(["dotnet", "--version"], text=True).strip()
    print(f"{platform.platform()}, {os.cpu_count()} CPUs, zero {version}, .NET SDK {dotnet}")
    results = []
    with tempfile.TemporaryDirectory() as root:
        commands = build(Path(root) / "current", feed, version, ["zero", "net11"])
        if args.baseline_feed:
            commands.update(build(Path(root) / "old", args.baseline_feed.resolve(), baseline, ["before"]))
        orders = list(permutations(commands))
        print("client mode   size framing   req/s   p50 us   p95 us   p99 us  heap B/op  arena B/op")
        # Spread each case over the whole run so changes in machine load
        # don't systematically favor one payload or framing.
        groups = {(case, name): [] for case in CASES for name in commands}
        for i in range(args.rounds):
            for case in (reversed(CASES) if i % 2 else CASES):
                count = args.fresh if case[0] == "fresh" else args.count
                for name in orders[i % len(orders)]:
                    row = trial(name, commands[name], case, args.warmup, count)
                    groups[case, name].append(row)
                    results.append(dict(round=i + 1, **row))
        for trials in groups.values():
            report(trials)
    if args.output:
        with args.output.open("w", newline="") as out:
            writer = csv.DictWriter(out, fieldnames=results[0], lineterminator="\n")
            writer.writeheader()
            writer.writerows(results)


if __name__ == "__main__":
    main()
