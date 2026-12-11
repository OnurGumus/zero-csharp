---
title: Concurrency
index: 6
---

# Concurrency

- [Choose threads, fibers or tasks](run-in-parallel.html): which tool for which job, what .NET's
  `Task.Run`, `Thread` and `Parallel` become here, `Parallel.For` with `Interlocked` and `lock`, a
  blocking call on another thread, and a task completed from another thread.
- [Run green threads](use-fibers.html): many fibers on one thread, each on its own stack, taking
  turns; channels and pipes between them, sleeping, stack sizes, and finding a fiber that never yields.
- [Use async and await](use-async-and-await.html): `Task`, `ValueTask` and `async` methods on fibers,
  awaiting a channel, `SemaphoreSlim`, cancellation, timers and `TimeProvider`, and what differs from
  .NET's thread pool.
