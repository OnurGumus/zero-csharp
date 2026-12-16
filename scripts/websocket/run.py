#!/usr/bin/env python3
"""Exercise a native zero03 echo server over private loopback connections."""

import argparse
import asyncio
import base64
import hashlib
import json
import os
from collections import Counter
from pathlib import Path
import platform
import shutil
import subprocess
import tempfile
import time
from xml.sax.saxutils import quoteattr

HERE = Path(__file__).resolve().parent
GUID = b"258EAFA5-E914-47DA-95CA-C5AB0DC85B11"


def build(root):
    feed = Path(os.getenv("ZERO_FEED", HERE.parents[1] / "sdk/feed")).resolve()
    sdk, = feed.glob("ZeroCSharp.Sdk.*.nupkg")
    version = sdk.stem[len("ZeroCSharp.Sdk."):]
    (root / "NuGet.Config").write_text(f"""<configuration>
  <packageSources>
    <clear/>
    <add key="local" value={quoteattr(str(feed))}/>
    <add key="nuget" value="https://api.nuget.org/v3/index.json"/>
  </packageSources>
</configuration>""")
    (root / "echo.csproj").write_text(f"""<Project Sdk="ZeroCSharp.Sdk/{version}">
  <PropertyGroup><OutputType>Exe</OutputType><NuGetAudit>false</NuGetAudit></PropertyGroup>
  <ItemGroup><PackageReference Include="ZeroCSharp.HttpServer" Version="{version}" /></ItemGroup>
</Project>""")
    shutil.copy(HERE / "Server.cs", root)
    subprocess.run(["dotnet", "build", "-c", "Release", "-v:q"], cwd=root, check=True)
    return root / "bin/Release/zero03/echo"


def rss(pid):
    return int(subprocess.check_output(["ps", "-o", "rss=", "-p", str(pid)])) * 1024


async def connect(port):
    reader, writer = await asyncio.open_connection("127.0.0.1", port)
    key = base64.b64encode(os.urandom(16))
    accept = base64.b64encode(hashlib.sha1(key + GUID).digest())
    writer.write(b"GET /ws HTTP/1.1\r\nHost: localhost\r\nConnection: Upgrade\r\n"
                 b"Upgrade: websocket\r\nSec-WebSocket-Version: 13\r\n"
                 b"Sec-WebSocket-Key: " + key + b"\r\n\r\n")
    reply = await reader.readuntil(b"\r\n\r\n")
    if not reply.startswith(b"HTTP/1.1 101 ") or accept not in reply:
        raise RuntimeError(reply)
    return reader, writer


async def exchange(pair, frames, expected):
    reader, writer = pair
    for frame in frames:
        writer.write(frame)
        if await reader.readexactly(len(expected)) != expected:
            raise RuntimeError("incorrect echo")


async def run(server, count, rounds):
    proc = await asyncio.create_subprocess_exec(str(server), str(count), stdout=asyncio.subprocess.PIPE)
    peers = []
    try:
        port = int(await proc.stdout.readline())
        baseline = rss(proc.pid)
        for start in range(0, count, 50):
            peers.extend(await asyncio.gather(*(connect(port) for _ in range(min(50, count - start)))))
        # Precompute a fresh mask per frame, outside the timed section.
        data = bytes(range(64))
        expected = b"\x82\x40" + data
        def frame():
            mask = os.urandom(4)
            return b"\x82\xc0" + mask + bytes(b ^ mask[i % 4] for i, b in enumerate(data))
        frames = [[frame() for _ in range(rounds + 1)] for _ in peers]
        await asyncio.gather(*(exchange(p, [f.pop()], expected) for p, f in zip(peers, frames)))
        warm = rss(proc.pid)
        started = time.perf_counter()
        await asyncio.gather(*(exchange(p, f, expected) for p, f in zip(peers, frames)))
        seconds = time.perf_counter() - started
        after = rss(proc.pid)
        await asyncio.gather(*(exchange(p, [b"\x88\x80" + os.urandom(4)], b"\x88\x00") for p in peers))
        print(json.dumps(dict(host=platform.platform(), connections=count, echoes=count * rounds,
                              seconds=round(seconds, 3), echoes_per_second=round(count * rounds / seconds),
                              binary_bytes=server.stat().st_size, baseline_rss=baseline, warm_rss=warm,
                              end_rss=after, warm_bytes_per_connection=round((warm - baseline) / count))))
    finally:
        for _, writer in peers:
            writer.close()
        if proc.returncode is None:
            proc.terminate()
        await proc.wait()


def conformance(binary, reports):
    # Run the reference client in Docker against this process's private
    # loopback server. Use a new directory to avoid reading stale results.
    reports = reports.resolve()
    reports.mkdir(parents=True, exist_ok=False)
    config = binary.parent / "config"
    config.mkdir()
    host = "127.0.0.1" if platform.system() == "Linux" else "host.docker.internal"
    network = ["--network", "host"] if platform.system() == "Linux" else []
    with subprocess.Popen([binary, "4"], stdout=subprocess.PIPE) as server:
        try:
            port = int(server.stdout.readline())
            spec = dict(outdir="/reports/servers", cases=["*"],
                        servers=[dict(agent="ZeroCSharp", url=f"ws://{host}:{port}/ws")])
            spec["exclude-cases"] = ["9.*", "12.*", "13.*"]
            spec["exclude-agent-cases"] = {}
            (config / "fuzzingclient.json").write_text(json.dumps(spec))
            subprocess.run(["docker", "run", "--rm", "--platform", "linux/amd64", *network,
                            "-v", f"{config}:/config:ro", "-v", f"{reports}:/reports",
                            "crossbario/autobahn-testsuite:25.10.1", "wstest", "-m", "fuzzingclient",
                            "-s", "/config/fuzzingclient.json"], check=True)
        finally:
            server.terminate()
    results = json.loads((reports / "servers/index.json").read_text())["ZeroCSharp"]
    outcomes = {case: (row["behavior"], row["behaviorClose"]) for case, row in results.items()}
    print(Counter(outcomes.values()))
    for case, outcome in outcomes.items():
        if outcome != ("OK", "OK"):
            print(case, outcome)
    allowed = {("OK", "OK"), ("INFORMATIONAL", "INFORMATIONAL")}
    if len(results) != 247 or not set(outcomes.values()) <= allowed:
        raise SystemExit("Unexpected conformance results. See " + str(reports / "servers/index.html"))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--connections", type=int, default=1000)
    parser.add_argument("--rounds", type=int, default=50)
    parser.add_argument("--autobahn", type=Path, metavar="REPORT_DIRECTORY",
                        help="run the conformance suite instead of the benchmark")
    args = parser.parse_args()
    if not 1 <= args.connections <= 4096 or args.rounds < 1:
        parser.error("expected 1 to 4096 connections and positive rounds")
    with tempfile.TemporaryDirectory() as tmp:
        binary = build(Path(tmp))
        if args.autobahn:
            conformance(binary, args.autobahn)
        else:
            asyncio.run(asyncio.wait_for(run(binary, args.connections, args.rounds), timeout=120))
