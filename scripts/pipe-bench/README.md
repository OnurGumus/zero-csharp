# Cross-thread pipe benchmark

Run `sdk/pack.sh` with a unique test version, then run
`python3 scripts/pipe-bench/run.py` on Linux or macOS with .NET 11. The
script builds the same Release program against the local zero03 packages
and the .NET 11 framework. To compare two zero builds, keep the older
feed in another directory and use distinct versions for the NuGet cache.

```sh
python3 scripts/pipe-bench/run.py --baseline-feed /path/to/old/feed --rounds 9
```

Each worker fills every write with a sequence byte and flushes. The caller
validates every byte in order and advances to the end of each read. Both
sides wait synchronously with the inline scheduler. Each transfer includes
worker dispatch, completion and the final join.

| Workload | Per producer | Behavior |
| --- | --- | --- |
| handoff | 4,096 × 64 B | Pause and resume thresholds of one byte force a round trip per write. |
| buffered | 8,192 × 4 KiB | The default 64 KiB pause and 32 KiB resume thresholds let the producer run ahead. |
| burst | 4,096 × 64 B | Request a 100 µs sleep before each group of 32 handoffs. |
| delayed | 1,024 × 64 B | Request a 100 µs sleep before every handoff. |
| contended | 2,048 × 64 B | Four producers each have a pipe. One thread reads all four in rotation. |

Each round runs one process per runtime and workload. The order rotates
between rounds. Each process warms up with 512 writes per producer (64 for
delayed), then times five transfers. The reported elapsed time per write
is the median of the per-process medians. Throughput includes validation.
For the four-pipe case these are aggregate costs across all producers.

CPU time sums user and system time across all threads in the process and
divides by total writes, including warm-up. It includes startup and JIT
costs, so use it primarily to compare builds of the same runtime. Sleep
duration depends on the OS. Neither measurement predicts HTTP latency.

## Adaptive inbox results

On one arm64 Mac running macOS 27.2 with .NET SDK 11.0.100, nine rotated
rounds compared the same program on the SDK from 648064f2, the adaptive
inbox and .NET 11. All figures are microseconds per write.

| Workload | Previous | Adaptive | .NET 11 | Previous CPU | Adaptive CPU |
| --- | ---: | ---: | ---: | ---: | ---: |
| handoff | 7.17 | 0.91 | 1.71 | 7.60 | 1.89 |
| buffered | 3.74 | 3.74 | 3.32 | 4.08 | 4.05 |
| burst | 11.40 | 7.80 | 5.30 | 7.94 | 4.84 |
| delayed | 138.54 | 138.55 | 126.47 | 12.33 | 12.54 |
| contended | 5.26 | 3.58 | 1.66 | 12.83 | 9.48 |

The largest gain came when the next post could arrive within the short
spin window. In the delayed case, the requested sleeps dominate the
elapsed time. Four producers still cost more per write than on .NET 11.
Scheduling and machine load affect these results.

As a cross-check, the unchanged benchmark source from 648064f2 ran in
nine rotated rounds with five timed transfers each. The median over all
45 handoff transfers was 7.17 µs on the previous SDK, 1.07 µs with the
adaptive inbox and 1.73 µs on .NET 11. The corresponding buffered times
were 3.36, 3.33 and 3.36 µs.
