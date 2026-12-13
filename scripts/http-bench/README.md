# HTTP/1.1 client benchmark

How much does a warm connection save on a small GET? How does the client
handle larger responses and chunked transfer encoding? This harness builds
[one client](Client.cs) twice in Release, once with ZeroCSharp.Http and
once with the .NET 11 BCL. A Python process serves precomputed responses
on IPv4 loopback. Each client makes one synchronous request at a time.

## Run

Use macOS or Linux with Python 3.9+, the .NET 11 SDK and a [local Zero
package feed](../../sdk/pack.sh) for this host. From the repository root,
on an Apple Silicon Mac with the bflat layouts available, run

```sh
ZERO_HOSTS="linux-arm64 osx-arm64" ZERO_SDK_VERSION=0.24.0-test.bench1 sdk/pack.sh
python3 scripts/http-bench/run.py --output /tmp/http-bench.csv
```

If you already have a feed, set `ZERO_FEED` to its directory and skip
packing. Keep one SDK version there. Use a new test version for each build
to prevent NuGet from reusing a previous package with the same version.
For a quick functional check, pass `--rounds 1 --warmup 4 --count 30 --fresh 10`.

For a paired comparison, point `--baseline-feed` at a second feed built
from the earlier revision with a distinct test version. For example,

```sh
python3 scripts/http-bench/run.py --baseline-feed ../before/sdk/feed --output /tmp/paired.csv
```

The CSV labels the previous build `before`, the current build `zero` and
the .NET client `net11`. All three use the same client source and peer.

## What gets measured

- Six rounds alternate case order and cycle through every ordering of
  the clients. Every trial starts a new process on a new loopback port
  and warms up with 150 GETs. The client uses one handler throughout.
  Fresh trials set `PooledConnectionLifetime` to zero. The peer requires
  one connection per fresh request and one per pooled trial, including
  warmup. Each trial measures 3,000 pooled or 750 fresh GETs. Paired runs
  measure 450 fresh GETs per trial to leave ephemeral ports available
  while earlier connections are in TIME_WAIT. Reduce `--fresh` further
  or let the sockets expire between back-to-back runs.
- Timings include request construction, send, buffering, body validation,
  disposal and the native request scope reset. Every response must have
  status 200, the expected bytes and EOF. The 4 KiB chunked case uses four
  1 KiB chunks. The 64-byte chunked case fits a short block and the
  8,193-byte case crosses two full blocks. The server sends each complete
  response with one `sendall`.
- Throughput divides the measured count by elapsed time. Latencies use the
  nearest rank within each trial. Each printed column is the median across
  trials. The CSV keeps every trial in order, including the one-minute load
  average at launch. .NET tiered compilation is disabled for the client.
- These timings include Python, loopback TCP and scheduling. Run on a quiet
  host and check trial variation before comparing small differences.
  The workload excludes TLS, concurrent requests and remote network latency.

## Reading memory counters

`heap_bytes` is the change in `GC.GetTotalAllocatedBytes(true)` per measured
GET. .NET counts process-wide managed allocations. Zero counts ordinary
heap allocations and excludes arena storage. On zero, `arena_bytes` is
the average `Arena.Used` just before the request scope resets. Each request
reuses the same 512 KiB arena. The reading excludes padding, temporary
storage already released and the separate connection arena, which starts
with a 16 KiB block for each new connection. Neither counter measures
socket buffers or process memory. A zero heap reading can accompany
substantial arena use.

## Buffer reuse on Apple M2 Max

The [paired run](m2-max-buffers.csv) compares ZeroCSharp 0.24.0-test.pool1
(`e6552677`) and 0.24.0-test.buffers2 (`0355aa2d`) with .NET 11.0.0 on
macOS 27.2 arm64, SDK 11.0.100 and Python 3.13.4. The seven cases covered
332,100 measured GETs plus 18,900 warmups across 126 trials.

The table shows median request arena bytes per GET and throughput.
The final column counts rounds in which the new zero client completed
more GETs per second than the previous client on the same workload.

| TCP, bytes, framing | Old B/GET | New B/GET | Reduction | Old GET/s | New GET/s | .NET GET/s | New faster |
|---|---:|---:|---:|---:|---:|---:|---:|
| fresh 64 fixed | 10,748 | 2,533 | 76.4% | 8,835 | 8,153 | 5,540 | 2/6 |
| pooled 64 fixed | 10,719 | 2,503 | 76.6% | 22,121 | 21,681 | 13,335 | 3/6 |
| pooled 64 chunked | 15,233 | 2,545 | 83.3% | 20,003 | 20,243 | 13,977 | 3/6 |
| pooled 4096 fixed | 14,765 | 6,549 | 55.6% | 21,032 | 20,007 | 14,002 | 1/6 |
| pooled 4096 chunked | 26,227 | 6,579 | 74.9% | 19,134 | 19,036 | 13,982 | 3/6 |
| pooled 8193 chunked | 54,947 | 19,051 | 65.3% | 16,388 | 16,135 | 12,454 | 2/6 |
| pooled 65536 fixed | 76,210 | 67,995 | 10.8% | 10,893 | 10,846 | 10,053 | 3/6 |

For pooled 4 KiB chunked responses, median request arena use fell 74.9%.
Median latency moved from 46.7 to 45.9 µs and p95 from 95.1 to 92.1 µs.
Throughput showed no consistent improvement. The 4 KiB fixed case
was slower in five of six rounds and its median throughput fell 4.9%.
Host load ranged from 15.46 to 18.12 on 12 logical CPUs. The CSV includes
the individual latency percentiles and load for every trial.

The native client now keeps the 8 KiB line buffer in the connection arena.
The server allocates one on the first chunked upload. For a fresh connection
the line buffer still costs 8 KiB per connection. The request arena counter
excludes that cost. Pooled requests reuse the same storage.

[HttpInput](../../sdk/ZeroCSharp.Http.Shared/HttpInput.cs) decodes chunked
bodies directly into blocks up to 4 KiB. A single exact block becomes the
returned array. A partial block or several blocks require one final copy
to produce the exact length. Streaming uploads can still read directly
into the caller's destination.

## Original Apple M2 Max baseline

[All 60 trials](m2-max.csv) ran on macOS 27.2 arm64 with Python 3.13.4,
.NET SDK 11.0.100, runtime 11.0.0 and ZeroCSharp 0.24.0-test.pool1 from
`e6552677`. The original five cases checked 153,000 measured requests plus 9,000
warmups. The one-minute host load ranged from 19.32 to 22.27 on 12 logical
CPUs. Background work affected the timings. The range column shows the
lowest and highest throughput from the six trials of each case.

| Client | TCP | Body (B) | GET/s | Range (GET/s) | p50 µs | p95 µs | p99 µs | Heap B/GET | Request arena B/GET |
|---|---|---|---:|---:|---:|---:|---:|---:|---:|
| zero | fresh | 64 fixed | 8,543 | 5,074–10,005 | 99.6 | 197.5 | 270.0 | 0 | 10,752 |
| net11 | fresh | 64 fixed | 6,306 | 4,672–6,977 | 139.1 | 248.4 | 418.9 | 14,158 | — |
| zero | pooled | 64 fixed | 19,820 | 9,477–25,802 | 34.5 | 97.2 | 219.9 | 0 | 10,720 |
| net11 | pooled | 64 fixed | 14,113 | 5,506–17,119 | 56.9 | 133.8 | 203.1 | 1,304 | — |
| zero | pooled | 4096 fixed | 21,980 | 15,753–23,593 | 39.0 | 86.7 | 141.0 | 0 | 14,765 |
| net11 | pooled | 4096 fixed | 15,693 | 13,568–21,482 | 53.5 | 114.1 | 174.3 | 5,336 | — |
| zero | pooled | 4096 chunked | 19,744 | 16,667–22,441 | 42.0 | 94.3 | 153.9 | 0 | 26,227 |
| net11 | pooled | 4096 chunked | 14,384 | 9,238–16,843 | 61.9 | 126.0 | 185.9 | 5,264 | — |
| zero | pooled | 65536 fixed | 10,148 | 7,559–11,406 | 82.3 | 161.5 | 272.2 | 0 | 76,211 |
| net11 | pooled | 65536 fixed | 10,479 | 7,467–12,525 | 80.3 | 173.0 | 310.5 | 66,776 | — |

On the 64-byte GET, pooling improved zero throughput and reduced p50 and
p95 latency in every round. The ratio of median throughputs was 2.32×
for zero and 2.24× for .NET. The 64 KiB throughput ranges overlap enough
that this run cannot establish which client is faster for that case.

The original pooled client allocated an 8 KiB line buffer per request.
For chunked bodies it also copied data through a 4 KiB scratch buffer,
a growing MemoryStream and a final array.
