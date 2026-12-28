#!/usr/bin/env python3
"""Run after ./build.sh --gpu GpuGrep on Apple Silicon.

Compare single-file fixed-string searches with stock rg. Each fresh process
reads a cache-warm file. The optional repeated mode keeps Metal, the index
and output bitmap alive, but reopens and remaps the file on every pass.
The separate --serve measurement includes a client sending each path and
reading the full response over pipes. The first request includes startup.
Use --layout prefix or --layout suffix to control which digits are shared.
Up to 24 MiB, also measure the CPU path selected by GpuGrep --auto.
"""
import argparse
from contextlib import contextmanager
import mmap
import os
from pathlib import Path
import random
import shutil
from statistics import median
import subprocess
import tempfile
from time import perf_counter_ns

GPU = Path(__file__).resolve().parents[1] / "bin/gpu/GpuGrep"


def generate(folder, layout="random", mib=256):
    rng = random.Random(20261227)
    size_limit = mib * 1024 * 1024

    def new_id():
        raw = b"%032x" % rng.getrandbits(128)
        # Keep the same 28 varying digits and the same record lengths.
        if layout == "prefix":
            return b"abcd" + raw[4:]
        if layout == "suffix":
            return raw[4:] + b"abcd"
        return raw

    ids = [new_id() for _ in range(256)]
    patterns = folder / "ids.txt"
    patterns.write_bytes(b"\n".join(ids) + b"\n")
    log = folder / "access.log"
    # Vary request length and ID alignment. End with a complete log record.
    prefixes = [
        b'10.0.%d.%d - - [27/Dec/2026:12:00:00 +0000] "GET /api/items/%d'
        b'?q=%s HTTP/1.1" 200 1234 request_id='
        % (i // 256, i % 256, i, b"x" * (i % 49)) for i in range(1024)
    ]
    lines = hits = size = 0
    with log.open("wb") as out:
        while size < size_limit:
            prefix = prefixes[rng.randrange(len(prefixes))]
            if lines % 4096 == 0:
                rid = ids[hits % len(ids)]
                hits += 1
            else:
                rid = new_id()
            record = prefix + rid
            room = size_limit - size - len(record) - 1
            if room < 200:
                record += b" " * room
            out.write(record + b"\n")
            size += len(record) + 1
            lines += 1
    assert size == size_limit and hits > 0
    print(f"{layout}: {size} bytes, {lines} lines, {hits} hits, {len(ids)} IDs", flush=True)
    return patterns, log, hits


def commands(rg, patterns, log, count):
    flags = ["-c"] if count else []
    return ([rg, *flags, "-F", "-f", patterns, log], [GPU, *flags, patterns, log])


@contextmanager
def worker(patterns, count):
    cmd = [GPU, *(["-c"] if count else []), "--serve", patterns]
    with subprocess.Popen(cmd, stdin=subprocess.PIPE, stdout=subprocess.PIPE) as proc:
        try:
            yield proc
            proc.stdin.close()
            if proc.stdout.read() or proc.wait():
                raise RuntimeError("unexpected worker output or exit status")
        finally:
            if proc.poll() is None:
                proc.kill()


def request(proc, path, count):
    proc.stdin.write(os.fsencode(path) + b"\n")
    proc.stdin.flush()
    result = bytearray()
    while True:
        line = proc.stdout.readline()
        if not line:
            raise RuntimeError("worker closed the pipe during a request")
        if count:
            return line
        if line == b"\n":
            return result
        result.extend(line)


def check_worker(folder, patterns, cases, rg):
    log = folder / "worker ø.log"
    for count in (True, False):
        with worker(patterns, count) as proc:
            for invalid in ("", folder, folder / "missing", "x" * 4097):
                if request(proc, invalid, count) != b"-1\n":
                    raise RuntimeError("worker accepted an invalid path")
            # Change the same file between requests, shrinking after a hit
            # near the end and growing again to check bitmap reuse.
            for data in [cases[-1], *cases, b"", cases[-2]]:
                log.write_bytes(data)
                cmd, _ = commands(rg, patterns, log, count)
                ref = subprocess.run(cmd, stdout=subprocess.PIPE)
                expected = b"0\n" if count and ref.returncode == 1 else ref.stdout
                if ref.returncode not in (0, 1) or request(proc, log, count) != expected:
                    raise RuntimeError(f"worker differs for {len(data)} bytes, count={count}")


def check_edges(folder, rg):
    patterns, log = folder / "cases.txt", folder / "cases.log"
    a, b = b"a" * 32, b"a" * 31 + b"b"
    patterns.write_bytes(a + b"\r\n" + b + b"\r\n" + b)
    cases = [b"", b"x", b"a" * 31, b"a" * 31 + b"c", a,
             b"x" * 63 + b + b"\r\n" + b"a" * 128 + b"\n" + a + b]
    # Include every possible starting bit, overlapping matches, long lines
    # and starts straddling a page. Each of these records has length 128.
    cases.append(b"".join(b"." * i + a + b"-" * (95 - i) + b"\n" for i in range(64)))
    page = mmap.PAGESIZE
    cases.append(b"x" * (page - 1) + b + b"\n" + b"." * 4096 + a + b"\n")
    # One hit per eight-word block, in each word in turn, after a gap.
    cases.append(b"".join(b"." * (512 + i) + b + b"." * (479 - i) + b"\n"
                          for i in range(0, 512, 64)))
    # Last legal start in a read-only file just below, at and above a page.
    cases.extend(b"." * (page + delta - len(b)) + b for delta in (-1, 0, 1))
    for data in cases:
        log.unlink(missing_ok=True)
        log.write_bytes(data)
        log.chmod(0o444)
        for count in (True, False):
            results = []
            cpu, metal = commands(rg, patterns, log, count)
            for cmd in (cpu, metal, [*metal, "--auto"]):
                p = subprocess.run(cmd, stdout=subprocess.PIPE)
                results.append((p.returncode, p.stdout))
            if len(set(results)) != 1 or results[0][0] not in (0, 1):
                raise RuntimeError(f"output differs for {len(data)} bytes, count={count}")
        if log.read_bytes() != data:
            raise RuntimeError(f"search changed the {len(data)}-byte input")
    check_worker(folder, patterns, cases, rg)


def measure(cmd, target, expected):
    start = perf_counter_ns()
    if target is None:
        p = subprocess.run(cmd, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    else:
        with target.open("wb") as out:
            p = subprocess.run(cmd, stdout=out, stderr=subprocess.PIPE)
    ms = (perf_counter_ns() - start) / 1e6
    if p.returncode:
        raise RuntimeError(f"{cmd} exited {p.returncode}: {p.stderr!r}")
    result = p.stdout if target is None else target.read_bytes()
    if result != expected:
        raise RuntimeError(f"wrong output from {cmd}, got {len(result)} bytes")
    return ms, p.stderr


def measure_worker(patterns, log, count, expected, rounds):
    samples = []
    start = perf_counter_ns()
    with worker(patterns, count) as proc:
        for i in range(rounds + 1):
            if i:
                start = perf_counter_ns()
            data = request(proc, log, count)
            samples.append((perf_counter_ns() - start) / 1e6)
            if data != expected:
                raise RuntimeError(f"wrong worker response on request {i + 1}")
    return samples[0], median(samples[1:])


def benchmark_batch(rg, ids, log, hits, rounds):
    # Split at line boundaries. Give rg the whole batch in one invocation
    # so it can amortize startup and search files on multiple cores.
    paths = [log.with_suffix(f".part{i}") for i in range(8)]
    size = log.stat().st_size
    with log.open("rb") as src:
        for i, path in enumerate(paths, 1):
            with path.open("wb") as dest:
                dest.write(src.read(size * i // len(paths) - src.tell()))
                dest.write(src.readline())
    requests = b"".join(os.fsencode(path) + b"\n" for path in paths)
    args = [rg, "-c", "--include-zero", "-F", "-f", ids, *paths]

    def counts(data):
        return dict(line.rsplit(b":", 1) for line in data.splitlines())

    reference = counts(subprocess.check_output(args))
    if sum(map(int, reference.values())) != hits:
        raise RuntimeError("unexpected batch match count")
    expected = b"".join(reference[os.fsencode(p)] + b"\n" for p in paths)
    cmds = [args, [*args, "-j1"], [GPU, "-c", "--serve", ids]]
    times = [[] for _ in cmds]
    for i in range(rounds):
        for j in range(len(cmds)):
            k = (i + j) % len(cmds)
            start = perf_counter_ns()
            data = subprocess.check_output(cmds[k], input=requests if k == 2 else None)
            times[k].append((perf_counter_ns() - start) / 1e6)
            matches = data == expected if k == 2 else counts(data) == reference
            if not matches:
                raise RuntimeError(f"batch counts differ for {cmds[k]}")
    parallel, single, metal = map(median, times)
    print(f"8 files, one fresh process per batch, {rounds} rounds, all counts match")
    print(f"rg default {parallel:.2f} ms, rg -j1 {single:.2f} ms, Metal {metal:.2f} ms")


def benchmark(folder, rounds, layout, mib, batch):
    rg = shutil.which("rg")
    if not rg or not GPU.is_file():
        raise SystemExit("Need rg and ./build.sh --gpu GpuGrep")
    os.environ.pop("RIPGREP_CONFIG_PATH", None)
    print(subprocess.check_output([rg, "--version"]).splitlines()[0].decode())
    check_edges(folder, rg)
    ids, log, hits = generate(folder, layout, mib)
    if batch:
        return benchmark_batch(rg, ids, log, hits, rounds)
    # Pre-read the log and use rg's complete matching lines as the oracle.
    reference = subprocess.check_output([rg, "-F", "-f", ids, log])
    if reference.count(b"\n") != hits:
        raise RuntimeError("unexpected match count in generated log")
    print(f"{len(reference)} matching bytes, {rounds} fresh processes per task")
    print("Times in ms. Speedup compares fresh processes. Warm includes remapping.")
    for task in ("count", "pipe", "file"):
        cmds = list(commands(rg, ids, log, task == "count"))
        if mib <= 24:
            cmds.append([*cmds[1], "--auto"])
        expected = f"{hits}\n".encode() if task == "count" else reference
        target = folder / "matches.txt" if task == "file" else None
        times = [[] for _ in cmds]
        for i in range(rounds):
            for j in range(len(cmds)):
                k = (i + j) % len(cmds)
                ms, _ = measure(cmds[k], target, expected)
                times[k].append(ms)
        cpu, metal = map(median, times[:2])
        _, timing = measure([*cmds[1], "--repeat"], target, expected * 8)
        # First pass compiles the pipeline and faults in fresh buffers.
        runs = [list(map(float, row.split())) for row in timing.splitlines()[1:]]
        if len(runs) != 7 or any(len(row) != 4 for row in runs):
            raise RuntimeError(f"unexpected timings: {timing!r}")
        warm = median(sum(row[:3]) for row in runs) / 1e6
        mapping, scan, emit, device = map(median, zip(*runs))
        print(f"{task:5s} rg {cpu:7.2f}  Metal {metal:7.2f}  {cpu/metal:.2f}x"
              f"  warm {warm:.2f} (map {mapping/1e6:.2f}, dispatch {scan/1e6:.2f},"
              f" finish {emit/1e6:.2f}, GPU only {device:.2f})", flush=True)
        if len(times) == 3:
            auto = median(times[2])
            print(f"      --auto (CPU) {auto:.2f} ms, {cpu/auto:.2f}x vs rg")
        if task != "file":
            first, steady = measure_worker(ids, log, task == "count", expected, rounds)
            print(f"      --serve first {first:.2f} ms, subsequent {steady:.2f} ms"
                  f" ({log.stat().st_size / steady / 1e6:.2f} GB/s)", flush=True)
    print("All counts, exit codes and output bytes match rg.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--rounds", type=int, default=7)
    parser.add_argument("--batch", action="store_true",
                        help="split the log into eight files and count in one process")
    parser.add_argument("--mib", type=int, default=256, help="log size in MiB")
    parser.add_argument("--layout", choices=("random", "prefix", "suffix"),
                        default="random", help="share four digits at the start or end")
    args = parser.parse_args()
    if args.rounds < 1:
        parser.error("--rounds must be positive")
    if not 1 <= args.mib <= 1024:
        parser.error("--mib must be between 1 and 1024")
    with tempfile.TemporaryDirectory() as name:
        benchmark(Path(name), args.rounds, args.layout, args.mib, args.batch)
