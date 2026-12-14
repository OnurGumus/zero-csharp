# ZeroCSharp.Pipelines

To parse records that span several reads, add `ZeroCSharp.Pipelines` at the
same version as `ZeroCSharp.Sdk`. This zero03 package implements a subset
of `System.IO.Pipelines` on the cooperative scheduler. On .NET 11 use the
framework's types. In zero mode qualify `System.IO.Pipelines.Pipe` because
the global `Pipe` is the fiber library's fixed-capacity ring buffer.

Use one producer and one consumer. They can run on separate threads on
Linux, macOS and Windows, or on the same thread. The writer reserves
space with `GetMemory` or `GetSpan`, records how much it filled with
`Advance`, then awaits `FlushAsync`. A flush pauses at 64 KiB of unexamined
data by default. The reader must run while a flush is pending. Use
`PipeOptions` to set both thresholds and the minimum segment size.

The reader awaits `ReadAsync` and parses the returned `Buffer` using
`SequenceReader<byte>` or by iterating its memory blocks. Process the final
buffer even when `IsCompleted` is set. Each successful read needs one
`AdvanceTo(consumed, examined)`. The first position releases storage and
the second says how far you looked. For an incomplete record retain the
prefix and mark the end examined. Limit the retained length yourself.
After advancing, discard all views and positions from that read.

Use `ReadAtLeastAsync` to wait for a minimum number of bytes or the end of
input. `SequenceReader<byte>.TryReadTo` can find a multi-byte delimiter
across segments. You can also read a `ReadOnlySequence<byte>` directly with
`PipeReader.Create`, expose either end with `AsStream`, or copy between pipes
and streams with `CopyToAsync`.

Create a reader or writer over an existing stream with `PipeReader.Create`
or `PipeWriter.Create`. Readers fetch data on demand. Complete both ends
of a pipe, and complete stream adapters when finished. Adapters own their
stream unless the options specify `leaveOpen: true`. A canceled in-flight
stream write can already have sent bytes, so the adapter stops on that
error. Keep all pending work within the lifetime of the pipe's object scope.
The default pool uses arena storage. Pipes reuse consumed segments locally.
You can supply a custom `MemoryPool<byte>`. A segment stays rented while a
reader holds it or the writer has reserved space in it. Complete both ends
before calling `Reset` to reuse a pipe.

## Using two threads

Give each end of a `Pipe` one owner. For example, start a producer with
`Task.RunOnThread` and read on the caller. Await each operation on the
thread that started it. Finish a read or flush before completing that end.
Wait for both owners and any completion callbacks before resetting the
pipe or leaving its object scope. Use heap storage or an arena dedicated
to the pipe. Other code must not allocate from that arena concurrently.

To interrupt a wait from a different thread, call `CancelPendingRead` or
`CancelPendingFlush`. Cancel a `CancellationTokenSource` on the thread
that issued the operation. A result already queued for delivery wins over
later token cancellation. A read canceled by `CancelPendingRead` still
needs an `AdvanceTo`.

The built-in schedulers deliver pending results on the waiting thread.
`PipeScheduler.ThreadPool` uses cooperative fibers. A custom scheduler
can receive `Schedule` on the signaling thread and must run the supplied
action exactly once. The action routes the result back to the waiting
thread. Zero mode has no synchronization context, so
`UseSynchronizationContext` has no effect.

The thread guarantee covers the two ends of a `Pipe`. Keep each stream
adapter and its underlying stream on one thread. See the C# package test
in `sdk/test/fixtures/pipelines` for examples.
