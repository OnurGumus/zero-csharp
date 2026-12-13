# Cross-thread pipe benchmark

Run `sdk/pack.sh` with a unique test version, then run
`python3 scripts/pipe-bench/run.py` on a Linux or macOS host with .NET 11.
The script builds the same program in Release against the local zero03
packages and the .NET 11 framework.

A worker fills each write with a sequence byte and flushes. The caller
checks every byte in order and advances to the end of each read. Both
sides wait synchronously and use the inline scheduler. Each transfer
includes worker dispatch, completion and the final join. The script
reports the median of five transfers after a 512-write warm-up.

* 4,096 writes of 64 bytes with both thresholds at one byte force a
  handoff for every write.
* 8,192 writes of 4 KiB with the default 64 KiB pause and 32 KiB resume
  thresholds let the producer run ahead.

On one arm64 Mac running macOS 27.2 and .NET SDK 11.0.100, the medians
were as follows.

| Workload | zero03 | .NET 11 |
| --- | ---: | ---: |
| 64 B per handoff | 13.91 µs/write | 2.98 µs/write |
| Buffered 4 KiB | 864.5 MiB/s | 913.7 MiB/s |

These numbers include payload validation. Scheduling and host load
affect them, especially when every write waits for the other thread.
