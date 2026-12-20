# Temporary storage across awaits and child tasks

**Design proposal, 2026-12-20.** The API names below are illustrative.
[Synchronous scopes](../../how-to/memory/temporary-scopes.md)
keep their existing contract, including the refusal of `Task.Run` and
`Fiber.Spawn` inside a checked scope.

## Running the spike

The spike uses `Temporary.AsyncHandler` in both languages. Preparing it
once puts the callback and the reusable completion outside the request
loop. Supply the parent and child functions at preparation time so the
SDK can inspect both. Each call to `group.Run` starts a child on the
same scheduler thread. Inputs and results are integers.

- Run `sdk/test/run.sh temporary_async temporary_dotnet` on macOS ARM64
  and `sdk/test/linux.sh temporary_async` on Linux ARM64 via Docker.
  Both native runs build C# and F# with `Optimize=true` and
  `ZeroOptimizeFor=Speed`, then `Optimize=false` and `ZeroOptimizeFor=None`.
  Each pair runs once with debug checks and guard pages and once with
  normal pooling. The .NET 11 run checks behavior under the GC.
- The pooled tests compare two batches of 10,000 requests after warm-up,
  first with one handler and then with two children per request. The
  C# caller uses `await`. The F# caller uses `let!` inside a `task` loop.
  Its first iteration warms the driver. Checkpoints after iterations
  10,001 and 20,001 include the caller's continuation allocations.
  Check that the process-wide count of new async arenas stays flat
  as well. A stable heap alone can hide repeated native arena creation.
  A separate conditional loop checks `while` and a captured counter.
  The measurement excludes repeated fault promotion and
  creating a new handler or cancellation source per request.
- The timer case uses two batches of 32 one-millisecond waits in each
  language to keep slow clocks practical in CI. Set `ZERO_TIMER_STRESS=1`
  when running `temporary_async` for two batches of 10,000 timer waits
  per language and optimization level. It checks cancellation
  while waiting, fault promotion, reuse and a child the parent ignores.
  The checker rejects both a discarded `Task.Delay` and direct callback
  registration. Only suspension starts a `Temporary.Delay` timer.
  The F# fixture also checks 305 consecutive zero delays for synchronous
  completion. It varies the arena budget during a positive wait and
  checks that failed setup leaves no timer fiber to drain. The runner
  must attach its continuation before adding the timer to the queue.
- Run `sdk/test/run.sh temporary_vector` and
  `sdk/test/linux.sh temporary_vector` with Clang installed. An unrelated
  array kernel must vectorize while the request loop keeps its checked
  iteration storage. The async tests also check integer remainder and
  expect warning `ZERO037` for a loop that deliberately retains a list.
- Run `scripts/prove/check.sh TemporaryJoin` to check admission and fault
  precedence. The proof does not model scheduling or arena reclamation.

## The problem

An order handler builds a list, waits for a price and then counts the
items. The list must survive the wait. Once the count is available, the
server should be able to reuse the storage for the next order.

A different handler starts two lookups in parallel and returns as soon as
one fails. The other lookup may still read the order. Canceling it only
requests that it stop. Freeing its inputs immediately can leave a dangling
reference. These two handlers need different guarantees.

## First experiment — one computation across waits

Try a C# call shaped like `await Temporary.RunAsync(orderId, HandleAsync)`
and an F# expression shaped like `temporaryTask { ... }`. Pass the state
and a reusable function separately so a caller can avoid allocating a
capturing closure on each request. Start with a supported integer result
and one genuinely suspending operation. Defer arbitrary awaiters and
parallel work.

```text
start(id) -> open -> build list -> suspend
                                      |
                            dispatcher runs other work
                                      |
           read count <- close <- copy result <- resume and count
```

1. Keep the completion signal and cleanup state in storage that outlives
   the round. Open the arena **before** invoking the handler factory.
   Passing an already-started task is too late. Inspect the generated IL
   in both languages for closures allocated before entry.
2. Install the round's allocator only while running a step of the handler.
   Restore the dispatcher's allocator when the step suspends, finishes or
   throws. Resume with the same arena. Interleaved handlers must never
   allocate into one another's storage.
3. Allow only waits whose continuation, cancellation and registration
   lifetimes are understood. Reject detached tasks, fibers, threads and
   unverified calls. An ignored task or the losing task in `WhenAny` can
   still use the arena after the body returns.
4. On success, fault or cancellation, stop accepting work. Finish or
   detach registrations safely and wait for all callbacks that can still
   touch the arena to finish. Run final cleanup from outside the arena
   after the last step has unwound. Preserve the result or promote a
   supported exception into the caller's storage, reclaim the arena once,
   then notify the caller. Never publish a reference into freed storage.
   A failed copy must leave a valid error owned outside the round.

The public result and its lifetime are part of the experiment. A fresh
heap task per request can grow memory indefinitely in native Zero mode.
A task allocated inside the round can dangle as soon as the caller reads
it. Compare a caller-owned completion with a reusable, single-consumer
operation. Reuse requires proof that the previous result has been consumed
and that a late completion cannot complete the next request. Leave the
return type open until this is measured.

## Second experiment — explicitly owned children

Only after the first experiment passes, try a group whose `group.Run`
registers each child **before** scheduling it. Give each concurrent child
its own arena. Start with copied scalar inputs and results. Sharing a
mutable arena across threads or borrowing a parent object would need a
separate ownership argument.

- When the body exits, seal the group against new registrations. A failed
  launch must release its registration. Each child reports completion
  exactly once after its last access to scoped storage.
- On fault or cancellation, request cancellation of remaining children
  and asynchronously join every registered child, including any the
  caller forgot to await. Keep the parent alive through the join.
- Release each child arena after preserving its outcome. Release the
  parent only when the body, children and callbacks have finished. Do
  not block in `Dispose()` or drain unrelated fibers. A child that ignores
  cancellation can delay completion. A timeout cannot authorize freeing
  memory the child can still reach.

Arena cleanup reclaims storage. Acquired resources such as streams still
need their own disposal. The classic unsafe arena APIs retain their
existing caller obligations.

## Acceptance criteria

Run C# and F# on a native target with real suspension, with optimization
on and off. Record compiler settings and target. Use deterministic gates
to force interleavings. Run lifetime cases again with arena debug checks
and guard pages where supported. Use normal pooling for memory measurements.

| Stage | Exercise | Required observation |
|---|---|---|
| One computation | Suspend twice with a live list. Interleave a second request and unrelated dispatcher work. | Each request reads its original data and uses its original allocator after each resume. The dispatcher regains its own allocator between steps. |
| One computation | Complete synchronously, throw before the first wait, throw after resuming, and cancel while suspended. | Every admitted round closes exactly once. Results and exception messages remain readable after reuse. No timer, observer or callback retains round storage. |
| One computation | Race cancellation against completion, then reuse the same storage and deliver a late callback. | Exactly one outcome reaches the caller. The late callback cannot touch freed storage or complete the next request. |
| One computation | Save a scoped list in a static, queue detached work or pass it to an unknown helper. | The native build rejects each unsafe or unverified case. A supported awaited handler builds and runs. |
| One computation | Warm up and run two batches of 10,000 fixed-size requests with fixed concurrency and scalar results. | Check heap bytes outside arenas, live arena capacity, peak usage and outstanding operations separately. After warm-up, no per-request heap growth, no increasing retained capacity between batches and no outstanding work after draining. Include the caller, closures, tasks and timers in the measurement. |
| Child group | Hold a child at a gate while the parent succeeds, fails or cancels. Release it last. | No parent completion or parent reset before the last child finishes. Each child uses independent storage. Unrelated workers need not finish. |
| Child group | Fail one launch and one running child. Let a sibling ignore cancellation until released. | No lost or duplicate registrations. The group waits for the sibling, reports the failure and reclaims all admitted arenas once. Repeat the memory test with bounded fan-out. |

A successful .NET run checks observable results under the GC. A
`NoEscape` proof covers the paths the prover models. Neither establishes
native allocation stability or that every callback has finished.

## Existing code to investigate

- [C# async method boxes](../../../lib/Tasks.cs) already save an allocator
  across steps. Inspect task creation and the completion queues separately.
- [F# arena computations and scoped agents](../../../fsharp/control/Arena.fs)
  show how to restore a runner, open before handler construction and reuse
  a signal. The current `Async.InArena` fault path deliberately leaves the
  arena allocated because the exception may refer to it.
- [Temporary scope cleanup](../../../lib/Temporary.cs) and
  [exception recovery](../../../lib/Catch.cs) are starting points for
  preserving faults. Verify the asynchronous handoff independently.
