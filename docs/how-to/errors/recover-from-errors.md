---
title: Recover from errors
index: 1
---

# Recover from errors

A backup tool has ten files to copy. File three has been deleted since
the list was made. You want to report its name and keep copying the other
seven. Where should the program handle the error?

Put the recovery code around **one file at a time**. If you wrap the
whole loop, a failure in the third copy jumps past the remaining copies.

In ordinary .NET, a `throw` works back through the calls to find a matching
`catch`, running the intervening `finally` blocks and `using` cleanups.
That's called *unwinding*. [Zero mode](../../concepts/glossary.html#zero-mode)
doesn't unwind. We'll first see what happens when a small program relies
on `catch`, then make the backup tool continue with `Catch.Run`.

`try`, `catch` and `finally` still compile. But the `catch` block below never runs:

<!-- sample: samples/Guards.cs throw-panic -->
```csharp
try
{
    throw new System.InvalidOperationException("the queue is empty");
}
catch (System.InvalidOperationException)
{
    // Never runs: the throw has already ended the program.
    Console.WriteLine("caught");
}
```

The program prints this on standard error and stops with a non-zero exit code:

```text
Unhandled exception: the queue is empty
at +0x1487c +0x14b60 +0x2a0c +0x2002c
```

The second line is where it stopped, printed by Debug builds on Linux, macOS, Windows, iOS and
Android. [When a program stops](debug-a-program.html#when-a-program-stops) shows how
`dotnet run` turns those numbers into method names.

What you write instead of `try`/`catch` is `Catch.Run`. It runs a callback and returns what a
`throw` inside it threw, or `null` if the callback returned. It prints nothing, so look at what
it returns. It is for failures a program should get past, such as a file that isn't there or a
connection that drops. It is not for a program's own bugs.

## From try/catch to Catch.Run

Here is a copy that reports a missing file and goes on, as .NET code would write it:

```csharp no-sample
// .NET
static Exception Copy(string from, string to)
{
    try
    {
        using var source = new FileStream(from, FileMode.Open);
        using var target = new FileStream(to, FileMode.Create);
        source.CopyTo(target);
        return null;
    }
    catch (Exception e)
    {
        return e;
    }
}
```

In zero mode the `try` block becomes a lambda, and `Catch.Run` returns the exception, or `null`:

<!-- sample: samples/Catches.cs copy -->
```csharp
// Copies a file. A failure is one to report and go on from.
static Exception? Copy(string from, string to) => Catch.Run(() =>
{
    using var source = new FileStream(from, FileMode.Open, FileAccess.Read);
    using var target = new FileStream(to, FileMode.Create);
    source.CopyTo(target);
});
```

<div class="fs-alt"></div>

<!-- sample: samples/Catches.fs copy -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Copies a file. A failure is one to report and go on from.
let copy (from: string) (``to``: string) =
    Catch.result (fun () ->
        use source = new FileStream(from, FileMode.Open, FileAccess.Read)
        use target = new FileStream(``to``, FileMode.Create)
        source.CopyTo(target))
```

For a file that isn't there, `Copy` returns an `IOException`. What .NET puts in
`catch (IOException)` and `catch (Exception)` clauses becomes an `is` test on the result. An
exception the caller doesn't expect, it can throw again. That goes to the next `Catch.Run` out,
or, with none, ends the program with the message as before:

<!-- sample: samples/Catches.cs report -->
```csharp
Exception? error = Copy("no-such-file", "copy.tmp");
if (error is IOException)
    failedCopies++;  // count it, report it, and go on
else if (error != null)
    throw error;     // not an I/O failure: pass it on
```

<div class="fs-alt"></div>

<!-- sample: samples/Catches.fs report -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
match copy "no-such-file" "copy.tmp" with
| Ok () -> ()
| Error (:? IOException) ->
    failedCopies <- failedCopies + 1  // count it, report it, and go on
| Error e -> raise e                  // not an I/O failure: pass it on
```

Each part of a `try` statement has its counterpart:

| .NET | Zero mode |
|---|---|
| `try { work } catch (Exception e) { handle }` | `var e = Catch.Run(() => { work });` then `if (e != null) { handle }` |
| `catch (IOException e)` | `if (e is IOException io)` |
| `throw;` in a `catch` | `throw e;` (the trace starts again from there) |
| `finally { cleanup }` | the code after `Catch.Run`, which always returns |
| `Exception.StackTrace` | the same, as offsets ([Debug a program](debug-a-program.html#log-where-a-caught-exception-came-from)) |

`Catch.Run` calls nest. There's also a version for a function,
`Catch.Run(() => Parse(text), out int value)`, where `value` is `default` if it threw.

The `using`s in `Copy` are skipped when the second file fails to open, but the files still get
closed. The next section says why.

## Nothing runs on the way back

`Catch.Run` isn't C#'s `try`/`catch`. A `throw` jumps straight back to it, as C's `longjmp` does.
Nothing between the `throw` and `Catch.Run` runs: no `catch` block, no `finally` block and no
`using` disposal of the methods in between.

```text
 Main
  +- Catch.Run   <-------------------------------+ returns the exception
      +- Copy's lambda    (its usings: skipped)  |
          +- new FileStream(...)                 |
              +- throw --------------------------+ one jump, no unwinding
```

When nothing is thrown, a `finally` block and a `using` run as usual. (On the
[.NET target](#what-differs-by-target) a throw unwinds as in .NET, so they run after a throw too.
Write code that works either way.)

`Catch.Run` returns either way, so the code after it is the `finally` block. What the code around
can reach, it releases there: open it before `Catch.Run`, use it inside, close it after. A server
does that with each connection, in the connection's own [fiber](../../concepts/glossary.html#fiber):

<!-- sample: samples/Network.cs serve-catch -->
```csharp
// The same with a Catch.Run of its own, which every fiber that should
// survive a throw needs: a throw while serving (here, for a message
// that starts with '!') ends this connection, not the program.
static bool ServeGuarded(TcpClient client)
{
    Exception? error = Catch.Run(ref client, static (ref TcpClient c) =>
    {
        using NetworkStream stream = c.GetStream();
        Span<byte> buffer = stackalloc byte[512];
        int n;
        while ((n = stream.Read(buffer)) > 0)
        {
            if (buffer[0] == (byte)'!')
                throw new IOException("a bad request");
            stream.Write(buffer.Slice(0, n));
        }
    });
    client.Dispose(); // runs either way: Catch.Run always returns
    return error == null;
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Catches.fs serve-catch -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Every fiber that should survive a throw needs a Catch of its own: a throw
// while serving (here, for a message that starts with '!') ends this
// connection, not the program.
let serveGuarded (client: TcpClient) =
    let served =
        Catch.result (fun () ->
            use stream = client.GetStream()
            let buffer: byte[] = Array.zeroCreate 512
            let mutable n = stream.Read(Span<byte>(buffer))
            while n > 0 do
                if buffer[0] = byte '!' then
                    raise (IOException("a bad request"))
                stream.Write(ReadOnlySpan<byte>(buffer, 0, n))
                n <- stream.Read(Span<byte>(buffer)))
    client.Dispose() // runs either way: Catch.result always returns
    Result.isOk served
```

### What Catch.Run cleans up for you

Some things are opened deep inside the callback, where the code around can't reach them. After a
throw, `Catch.Run` takes care of these:

| Left behind by the throw | After `Catch.Run` returns |
|---|---|
| A file or socket opened inside and still open | closed (see below) |
| [Scratch memory](../../concepts/glossary.html#scratch-memory) of the `Arena.Scratch` calls jumped out of | freed |
| An `AllocateObjectsHere` [object scope](../../concepts/glossary.html#object-scope) opened inside | over: objects go where they went before |
| A `Lock` or `Monitor` lock taken inside and not left | left ([Locks are left for you](#locks-are-left-for-you)) |
| Cleanup registered with `Catch.Defer` | run, newest first ([Registering cleanup on failure](#registering-cleanup-on-failure)) |
| With [debug checks](../../concepts/glossary.html#debug-checks-and-page-protection) on, the arenas and collections the jumped-out-of calls were using | given back, so another thread can use them |

And these it leaves for you:

| Left behind by the throw | What to do |
|---|---|
| Memory the callback took from an arena of yours | free it after `Catch.Run` ([Arena memory is yours to free](#arena-memory-is-yours-to-free)) |
| An arena created inside and not destroyed, `NativeMemory` not freed | lost: create and free them around `Catch.Run` |
| A `SemaphoreSlim` slot taken inside | still taken ([Locks are left for you](#locks-are-left-for-you)) |
| Objects made with `new` outside an arena | never freed, as always ([A loop that keeps failing](#a-loop-that-keeps-failing)) |

In the `Copy` above, this closes both files when the second one fails to open or the copy fails
halfway.

**Files and sockets.** A `FileStream`, a `File` handle (from the span overloads of
`File.OpenRead` and `File.Create`) or a `Socket` opened inside the callback and still open is
closed at the system's level. That is, the file or the socket is closed; the object's `Dispose`
never runs.

- The object, if something still has it, finds itself closed at its next use, and so does every
  copy of a `File` handle.
- What a `FileStream` still held in its buffer (up to 4096 bytes by default) is lost, as when a
  stream is never disposed. Call `Flush` where a partial file matters, or open the file around
  `Catch.Run`. (A `File` handle's buffer is the C library's, which writes it out on closing.)
- A stream the callback returns, or leaves open when it returns, stays open.

`Catch.Run` can't tell a stream left open by a `using` that was jumped over from one the callback
meant to keep. A socket or file opened inside and stored for later (a log file, a pooled
connection, a listener) is closed too, and its next use throws `ObjectDisposedException`. That
holds through nesting: what an inner `Catch.Run` left open when it returned is closed if the one
around it later catches a throw. So open what should outlive a failure outside any `Catch.Run`,
or tell `Catch.Run` to leave it alone with `Catch.Keep`
([Keeping something open](#keeping-something-open)).

## Locks are left for you

A `lock` block leaves its lock in a `finally` block, which a throw jumps over. A lock still held
then would stay held for good, and the next `lock` on it, on any thread or fiber, would wait
forever. So after a throw, `Catch.Run` leaves every `Lock` and `Monitor` lock its callback took
and didn't leave:

<!-- sample: samples/Catches.cs locks -->
```csharp
var gate = new System.Threading.Lock();
e = Catch.Run(() =>
{
    lock (gate)
        throw new IOException("while holding the lock");
});
// gate is free again: another thread can take it
```

It counts each time a lock was taken: one already held before `Catch.Run` and taken again inside
is held once again after it. What a `Catch.Run` that returned still holds passes to the
`Catch.Run` around it, as open files do.

- **A lock meant to be left after `Catch.Run`.** `Catch.Run` can't see `finally` blocks, so it
  leaves every lock taken inside and not left, not only those a `lock` block or a `finally` would
  have left. A lock taken inside the callback and meant to be left after `Catch.Run`, with
  `Monitor.Exit` or `Lock.Exit` there, is already left after a throw. That `Exit` then stops the
  program as one for a lock not held. Take such a lock before `Catch.Run` instead.
- **`SemaphoreSlim` is left alone.** It has no holder: a `Release` from another thread or fiber
  than the `Wait` is how it hands out work. So `Catch.Run` can't tell a `Release` a throw skipped
  from one that another thread is still to make. Releasing for you could add a slot nobody freed,
  and the next `Wait` would go through with nothing behind it. So a `Wait` inside a callback
  whose `Release` a throw jumps over stays taken, and the next `Wait` can block forever. Async
  code that uses a `SemaphoreSlim` as its lock is where this bites. Keep the pair outside the
  `Catch.Run` and only the work inside it: `Wait`, then `Catch.Run` (or `await Catch.RunAsync`)
  around the work, then `Release` whatever came back. Or register the `Release`, as the next
  section shows.

## Registering cleanup on failure

A helper may need to acquire a semaphore slot inside the operation. Register the release
immediately after the wait succeeds. If the work throws, the slot goes back before
`Catch.Run` returns. If the work succeeds, release it yourself.

<!-- sample: samples/Catches.cs defer -->
```csharp
static Exception? WithSlot(SemaphoreSlim slots, Action work) =>
    Catch.Run(() =>
    {
        slots.Wait();
        var release = Catch.Defer(() => slots.Release());
        work();
        slots.Release();
        release.Cancel(); // a later throw must not release it again
    });
```

<div class="fs-alt"></div>

<!-- sample: samples/Catches.fs defer -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let withSlot (slots: System.Threading.SemaphoreSlim) (work: unit -> unit) =
    Catch.result (fun () ->
        slots.Wait()
        let release = Catch.Defer(fun () -> slots.Release() |> ignore)
        work ()
        slots.Release() |> ignore
        release.Cancel() |> ignore)
```

`Catch.Defer` returns a registration. Its `Cancel()` removes the callback without
running it and returns `true` only on the first successful removal. Keep the registration
when you might release the resource early or hand it to another owner.

- **Each `Catch.Run` owns its registrations.** A successful return forgets them, even inside
  another `Catch.Run`.
- **On failure, the most recently registered callback runs first.** Once cleanup starts, the
  callbacks are committed to run. If one throws, the others still run and the caller gets the
  original exception.
- **Use a synchronous callback.** Keep the delegate and everything it uses alive until the
  operation finishes or you cancel the registration. In zero mode, `Arena.DebugChecks` checks
  the delegate and its direct target when an arena releases memory. It cannot see every
  reference inside a captured object.

## Keeping something open

A file or socket that should outlive a failure, opened where a `Catch.Run` is running (a log file
opened at its first line, a connection made for a pool), is taken off the list with `Catch.Keep`.
A throw caught later leaves it open, and closing it is the program's job again:

<!-- sample: samples/Catches.cs keep -->
```csharp
// A log opened at its first line, wherever that is written from:
// kept, it stays open when the work around it fails.
FileStream? log = null;
e = Catch.Run(() =>
{
    log = new FileStream("catches.log", FileMode.Create);
    Catch.Keep(log); // stored above: closing it is ours now
    log.WriteByte((byte)'1');
    throw new IOException("the work failed");
});
log!.WriteByte((byte)'2'); // still open
log.Dispose();
```

<div class="fs-alt"></div>

<!-- sample: samples/Catches.fs keep -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// A log opened at its first line, wherever that is written from: kept, it
// stays open when the work around it fails. A ref cell, since a closure
// can't change a let mutable from outside.
let log = ref (null: FileStream)
let kept: Result<unit, exn> =
    Catch.result (fun () ->
        log.Value <- new FileStream("catches.log", FileMode.Create)
        Catch.Keep(log.Value) // stored above: closing it is ours now
        log.Value.WriteByte(byte '1')
        raise (IOException("the work failed")))
log.Value.WriteByte(byte '2') // still open
log.Value.Dispose()
```

Call it once the object is stored where the program will find it: a throw between opening and
`Catch.Keep` still closes it, and one after `Catch.Keep` never does. It takes a `FileStream`, a
`File` handle or a `Socket`. For a `TcpClient`, a `TcpListener` or a `UdpClient`, keep its socket
(`Client` or `Server`).

## Arena memory is yours to free

An [arena](../../concepts/glossary.html#arena) is a block of memory that frees everything in it at
once. `Catch.Run` frees no arena memory. What the callback allocated in an arena of yours stays
until you free it. That includes an `Arena.OpenScope` jumped out of: restoring an older mark, or
`Reset`, ends it. So put the scope, or the `Reset`, around `Catch.Run`, where it runs either way:

<!-- sample: samples/Catches.cs arena -->
```csharp
// The Reset comes after Catch.Run, so it runs whether the work
// returned or threw, and frees what either left in the arena.
Arena work = Arena.Create();
int failures = 0;
for (int attempt = 0; attempt < 3; attempt++)
{
    Exception? failure = Catch.Run(ref work, static (ref Arena a) =>
    {
        Span<int> numbers;
        // SAFETY: not used after the Reset below
        unsafe { numbers = a.AllocSpan<int>(1000); }
        numbers.Fill(1);
        throw new IOException("the disk is full");
    });
    if (failure != null)
        failures++; // look at the exception here, before the Reset
    unsafe { work.Reset(); } // SAFETY: nothing from the arena is kept
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Catches.fs arena -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// The Reset comes after Catch.result, so it runs whether the work returned
// or threw, and frees what either left in the arena.
let work = Arena.Create()

[<Safety "nothing from the arena is used after the Reset">]
let attempt () =
    let failure: Result<unit, exn> =
        Catch.result (fun () ->
            let numbers = work.AllocSpan<int>(1000)
            numbers.Fill(1)
            raise (IOException("the disk is full")))
    let failed = Result.isError failure // look at it here, before the Reset
    work.Reset()
    failed

let mutable attemptsFailed = 0
for _ in 1 .. 3 do
    if attempt () then attemptsFailed <- attemptsFailed + 1
```

An arena created inside the callback and not destroyed is lost, and so is `NativeMemory` not
freed: create and free those around `Catch.Run` too.

The exception is an object like any other. Made while objects went to an arena, it lives as long
as that arena's memory, so read it before resetting the arena. To keep it longer, open
`AllocateObjectsHere()` on a longer-lived arena and call `source.CopyOut(error)` before
`source.Reset()`. Use the returned copy from then on.

## A loop that keeps failing

Nothing frees what `new` makes, and a `throw` makes an exception, often with a message built for
it. Before `Catch.Run` that didn't matter, since the program ended. A program that catches and
tries again keeps every failure's objects, so a loop that fails for days grows all the while.
Send the attempt's objects to an arena, inside the callback, and `Reset` it after `Catch.Run`:

<!-- sample: samples/Catches.cs retry -->
```csharp
static void Connect(string host)
    => throw new IOException(string.Concat("no answer from ", host));

// Tries up to limit times. What a failed attempt news, the exception
// and its message included, goes to the arena, and the Reset after the
// attempt frees it: nothing else ever would.
static int Retry(Arena attempts, int limit)
{
    int failed = 0;
    while (failed < limit)
    {
        Exception? error = Catch.Run(ref attempts, static (ref Arena a) =>
        {
            // SAFETY: nothing made in the scope is used after the Reset
            unsafe
            {
                using (a.AllocateObjectsHere())
                    Connect("example.org");
            }
        });
        if (error == null)
            break;
        failed++; // error and its Message are the arena's: use them here
        unsafe { attempts.Reset(); } // SAFETY: nothing from it is kept
    }
    return failed;
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Catches.fs retry -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let connect (host: string) : unit =
    raise (IOException(String.Concat("no answer from ", host)))

// Tries up to limit times. What a failed attempt makes, the exception and
// its message included, goes to the arena, and the Reset after the attempt
// frees it: nothing else ever would.
[<Safety "nothing made in the scope is used after the Reset">]
let retry (attempts: Arena) limit =
    let mutable failed = 0
    let mutable connected = false
    while not connected && failed < limit do
        let result =
            Catch.result (fun () ->
                use _ = attempts.AllocateObjectsHere()
                connect "example.org")
        match result with
        | Ok () -> connected <- true
        | Error _ ->
            failed <- failed + 1 // the error is the arena's: use it here
            attempts.Reset()
    failed
```

The sample runs it a thousand times and checks that not a byte stays.

Open the scope inside the callback, as here, not around `Catch.Run`. A lambda's delegate is made
the first time it's used, and one first used while objects go to the arena would be freed with it
(see [Ordinary objects in an arena](../../concepts/memory.html#ordinary-objects-in-an-arena)).

## Out of memory

A server that parses what it's sent can be made to build something huge: a list of a million
items, a string of a gigabyte. Without a limit, the program grows until the system kills it, and
every other request goes down with it.

So give each request an arena with a budget, send its objects there, and run it inside
`Catch.Run`. Past the budget, the request's next `new` throws an `OutOfMemoryException`,
`Catch.Run` returns it, and the `Reset` after it frees what the request made:

```text
request arena, maxCapacity 4 KB
+------------------------------------+
| the list's arrays ...   | no room  |  the next `new` throws
+------------------------------------+
         | Catch.Run returns OutOfMemoryException
         v
+------------------------------------+
| (empty)                            |  after Reset: ready for the next request
+------------------------------------+
```

<!-- sample: samples/Catches.cs budget -->
```csharp
Arena request = Arena.Create(1024, maxCapacity: 4096);
Exception? tooBig = Catch.Run(ref request, static (ref Arena a) =>
{
    // SAFETY: nothing made in the scope is used after the Reset
    unsafe
    {
        using (a.AllocateObjectsHere())
            Collect(100_000);   // a List<int> of 400 KB
    }
});
unsafe { request.Reset(); } // SAFETY: nothing from the arena is kept
```

<div class="fs-alt"></div>

<!-- sample: samples/Catches.fs budget -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Past the arena's 4 KB, the request's next allocation throws an
// OutOfMemoryException; the Reset frees what the request made.
[<Safety "nothing made in the scope is used after the Reset">]
let handle (request: Arena) =
    let result =
        Catch.result (fun () ->
            use _ = request.AllocateObjectsHere()
            collect 100_000)    // a list of 400 KB
    request.Reset()
    result
```

Open the object scope inside the callback, as here. `Catch.Run` puts back the allocator from
before it. With a scope around it, the full arena would still get the objects, and the first
`new` after `Catch.Run` would fail again.

Out of memory can happen in the middle of any code that allocates, so treat what the callback was
building as lost: let it live in the request's arena, and `Reset` that. Like every throw here, it
jumps over `finally` blocks; the locks the callback held are
[left for you](#locks-are-left-for-you).

### What throws OutOfMemoryException

These throw it. It comes back to a `Catch.Run`, or, with none waiting, ends the program with a
message, as before:

- **`new` when there's no memory for the object**: an object scope's arena that reached its
  `maxCapacity` or the end of its buffer, or the system out of memory.
- **An arena created with `throwOnOutOfMemory: true`**, and with it `Arena.Scratch` over
  `Arena.ScratchMaxCapacity` or past the end of its buffer
  ([Throw instead of checking for null](../memory/test-memory-usage.html#throw-instead-of-checking-for-null)).
- **An array or string longer than any can be**, such as `new byte[int.MaxValue]` or
  `"x".PadLeft(int.MaxValue)`, as in .NET on x64 (.NET 11 on arm64 throws
  `OverflowException` for the string). A negative array length is a bug instead, and throws
  `OverflowException`, as in .NET.
- **`NativeMemory.Alloc` and `Realloc`** when the size overflows or the system has no memory to
  give.

Every one throws the same exception object, made by the first `Catch.Run`, because making one
when memory has run out could fail too. So its message is always .NET's ("Insufficient memory to
continue the execution of the program."), not the arena's name, and a loop that keeps running out
leaves nothing behind.

### When running out still ends the program

- **Memory needed to carry on.** Running out of it ends the program even inside `Catch.Run`: a
  fiber's stack (`Fiber.Spawn`), a thread's own records, a static constructor's objects, the table
  of locked objects, and the records `Catch.Run` needs to clean up files, sockets, object scopes
  and `Arena.CopyOut`. If a cleanup record can't be allocated, the program stops immediately.
- **A full heap.** When the heap itself is full, rather than an arena's budget, a caught
  `OutOfMemoryException` gets you a message, not memory back: what `new` made outside arenas is
  never freed. On Linux and macOS that hardly ever happens anyway, as malloc promises memory the
  system doesn't have. A budget is what makes running out something a program sees.
- **On the .NET target** objects go to the garbage collector whatever the scope, so the budget
  above doesn't hold there: only what is allocated in the arena itself counts against it.

## State without a closure

Changes the callback made before the `throw` stay. With a state passed by `ref` and a `static`
lambda, nothing is allocated:

<!-- sample: samples/Catches.cs state -->
```csharp
var counter = new Counter();
e = Catch.Run(ref counter, static (ref Counter c) =>
{
    c.Calls++;
    c.Result = 7;
    throw new InvalidOperationException("after the changes");
});
// counter.Calls is 1 and counter.Result 7: they stay as they were
```

<div class="fs-alt"></div>

<!-- sample: samples/Catches.fs state -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// What the code changed before it threw stays changed: here, a ref cell's
// value, as C#'s state passed by ref.
let calls = ref 0
let changed: Result<unit, exn> =
    Catch.result (fun () ->
        calls.Value <- calls.Value + 1
        raise (InvalidOperationException("after the changes")))
// calls.Value is 1: it stays as it was
```

<div class="lang-text" data-lang="fsharp">

F#'s lambdas can't take a byref, so there is no `ref` state: the F# version captures a ref cell.
Each call then makes a closure, and the cell, never freed. In a loop that runs often, open an
object scope around it, as the retry above does.

</div>

## Each fiber and each thread has its own

A `throw` comes back to a `Catch.Run` on its own stack. A `Catch.Run` around `Fiber.Run()`
catches nothing thrown inside the [fibers](../concurrency/use-fibers.html). Each fiber that should
survive a throw needs one of its own, as each connection's has above. The same goes for timer
callbacks, which run on fibers, and for the bodies of `Parallel.For`, which run on other threads.
A fiber's `Catch.Run` still works after the fiber has waited.

A file or socket opened inside a `Catch.Run` may be closed on another thread: each is closed
once, whichever thread gets to it. But don't leave one in use on another thread when the
`Catch.Run` it was opened in can still catch a throw, since that closes it under the other
thread's hands. Keep it first (`Catch.Keep`), or open it on the thread that uses it.

## Async code

Each step of an async method, from its start or an `await` to its next `await` or its end, runs
as a `Catch.Run` of its own. A throw in a step faults the method's task, after closing the files
and sockets the method still owns. Awaiting the task, `Wait()` or `.Result` throws the exception
again, so it climbs the awaits until it reaches a `Catch.Run`, or ends the program from an async
`Main`.

Inside an async method an `await` can't sit in a `Catch.Run` callback, so use `Catch.RunAsync`:

<!-- sample: samples/Tasks.cs run-async -->
```csharp
Exception? error = await Catch.RunAsync(() => FailLate("late"));
// error is the IOException the method threw after its await
```

<div class="fs-alt"></div>

<!-- sample: samples/Fibers.fs run-async -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let! (error: exn) = Catch.RunAsync(fun () -> failLate "late")
// error is the IOException the task threw after its wait
```

How tasks report what was thrown:

- An `OperationCanceledException` cancels the task rather than faulting it, and
  `Catch.RunAsync` gives it back.
- `Task.Exception` is the exception itself, not an `AggregateException`.
- `WhenAll` faults with the first one.
- An `async void` method that throws ends the program, as in .NET.

### A faulted task nothing looked at

A task that faults and that nothing awaits, waits for, or asks about (`IsFaulted`, `Exception`,
`Status`) is reported on stderr when `Main` returns or `Environment.Exit` ends the program, with
the count and the first such exception's message. .NET keeps quiet about it. The exit code
doesn't change:

```text
Unobserved task exception: a task faulted and nothing awaited it: Connection refused
```

Awaiting a task after it faulted counts as looking, and so does awaiting it with
`ConfigureAwaitOptions.SuppressThrowing`, which says you chose to ignore the fault. A program that
never ends, such as a server in `Fiber.Run()`, never gets to the report, so await what you start
in it, or look at `IsFaulted`.

### Files and cleanup across awaits

In a C# async method, a file or socket opened before an `await` stays on that method's cleanup
list while it waits. If a later step throws or is canceled by an exception, the method closes the
handles still on its list. This also works when the exception comes from the awaited task. A
successful return leaves the handles open for the caller.

- Disposing a handle or calling `Catch.Keep` removes it from the list, even during the wait.
- A handle opened by the caller stays the caller's responsibility.
- In zero mode the jump still skips `finally` and `using` cleanup. Closing the underlying handle
  doesn't flush a stream's buffer or dispose arbitrary objects.

`Catch.Defer` also follows an async method across waits, including a `ValueTask` method or one
running on a dedicated fiber. A canceled method runs its callbacks too. A successful method
forgets its callbacks before notifying completion observers.

When the delegate passed to `Catch.RunAsync` returns another method's task directly, its
registrations last until that task finishes. With .NET's own task builders, register inside
`Catch.RunAsync`. Its execution context carries the registrations for the whole operation,
including calls to other async methods.

## In F#

`raise`, `failwith` and `invalidArg` throw as in .NET, and `Catch.result` turns the outcome into a
`Result`:

<!-- sample: sdk/test/fixtures/fscatch/Program.fs result -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
match Catch.result (fun () -> download url path) with
| Ok size -> printfn "%d bytes" size
| Error (:? IOException as e) -> printfn "couldn't: %s" e.Message
| Error e -> raise e
```

`Catch.Run` works from F# too, and returns the exception or `null`.

- **`try ... with` and `try ... finally`** behave as C#'s do here: the `with` part never runs, and
  a `finally` part runs only when nothing was thrown.
- **`use`** is a `using`: after a raise, `Catch.result` closes the files and sockets that were
  opened inside it.
- **Inside `async { }` and `task { }`** they work as in .NET: the builders run their pieces under
  `Catch.Run`, so `with` gets what's thrown and `finally` runs either way
  ([F# async, tasks and agents](../fsharp/fsharp-async-and-agents.html)).

## Null references and division by zero

On .NET a `catch` gets a null dereference as a `NullReferenceException`, and an integer division
by zero as a `DivideByZeroException`. Here `Catch.Run` gets them back the same way:

<!-- sample: samples/Faults.cs catch-null -->
```csharp
Exception? e = Catch.Run(static () => { s_sink = NoText()!.Length; });
// e is a NullReferenceException: the fault came back as one
```

<div class="fs-alt"></div>

<!-- sample: samples/Faults.fs catch-null -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let length: Result<int, exn> = Catch.result (fun () -> noText().Length)
// Error (NullReferenceException)
```

On Linux, macOS, Android and Windows that takes a fault handler, which the first `Catch.Run` sets.
Before it, a null dereference ends the program with a signal. UEFI can't catch one at all.
[Catch null references and faults](catch-null-references.html) says how it works, which faults it
takes, and what each target does.

## Bad indexes, casts and overflow

The other checks the compiler makes throw, as on .NET, and `Catch.Run` gets them back:

| The mistake | The exception |
|---|---|
| an array or span index out of range | `IndexOutOfRangeException` |
| a failed cast | `InvalidCastException` |
| an overflow in `checked` code | `OverflowException` |
| a store of the wrong type into an array | `ArrayTypeMismatchException` |
| a slice or range that doesn't fit its span or array | `ArgumentOutOfRangeException` |
| a span's `CopyTo` into a shorter one | `ArgumentException` |

The type is .NET's, but the message is the short line zero mode prints when nothing catches it,
such as `NullReferenceException` or `Span: slice out of range`. A small machine has no room for
.NET's wording in every program that catches.

## What an argument exception says

`ArgumentException.ParamName` and `ArgumentOutOfRangeException.ActualValue` are as on .NET: the
parameter's name (for `ThrowIfNull` and its siblings, the argument as written at the call) and the
value that was out of range:

<!-- sample: samples/Catches.cs param-name -->
```csharp
e = Catch.Run(() =>
    ArgumentOutOfRangeException.ThrowIfNegative(Opaque(-3)));
if (e is ArgumentOutOfRangeException range)
    badArgument = $"{range.ParamName} was {range.ActualValue}";
// badArgument is "Opaque(-3) was -3", as on .NET
```

(`Opaque` is a sample helper that hides a value from the compiler; see the
[glossary](../../concepts/glossary.html#opaque-and-check).) The checks inside the library's own
methods (`string.IndexOf` with a bad start, say) name their parameter as .NET's do, in the message
and in `ParamName`.

## What it doesn't catch

- **A wild pointer, a stack overflow, an endless loop.** A read or write through a pointer that
  isn't near null, in `unsafe` code or into freed memory, ends the program. With arena
  [page protection](../memory/catch-arena-mistakes.html) on, a message says which arena. Running
  out of stack ends it too. An endless loop never comes back to `Catch.Run` at all.
- **A throw out of a static constructor** ends the program even inside `Catch.Run`: jumping out
  would leave the type half made. A `Lazy<T>` caches a factory exception and throws it again on
  every read.
- **A throw in a `Parallel.For` iteration** ends the program, whichever thread it runs on, and
  also when the loop is inside `Catch.Run`: the loop's other threads would be left working for a
  loop that is gone. A `Catch.Run` inside the iteration catches as usual.
- **A throw across an interrupt boundary.** On a microcontroller, only a `Catch.Run` inside
  the handler can catch a throw there. Without one the program ends, even if the interrupted
  code was inside `Catch.Run`.

  An array index past the end, a null reference or a bad register index can fail while the
  interrupted code is allocating memory. To avoid calling the allocator again, the runtime
  reserves one exception per kind of check. Handlers on both cores share it. Its message is
  the exception type's name, so a bad register index gives `ArgumentOutOfRangeException`
  without the parameter name. Outside a handler the usual messages still apply.

  Create the callback delegate before enabling interrupts. `throw new ...` still allocates.
  Keep allocator scopes, heap guards and scratch buffers outside the handler. A handler's
  `Catch.Run` leaves those settings alone because the other core can be using them.
  If a `Lazy<T>` factory can fail a check, put the read of `Value` inside the handler's
  `Catch.Run` too. The factory's internal cleanup cannot catch the failure for you.

  [InterruptCatches](https://github.com/OnurGumus/zero-csharp/blob/master/samples/InterruptCatches.cs)
  checks both a timer and an interrupt line.
- **WebAssembly traps**, such as an out-of-bounds linear memory access, still escape the module.
  `Catch.Run` handles only exceptions raised through the zero runtime.
- **C code.** A `throw` from a C# callback that C code called (`[UnmanagedCallersOnly]`) jumps
  over the C code too, which then never finishes what it was doing.

## What differs by target

| Target | What is different |
|---|---|
| [.NET](../platforms/build-for-dotnet.html) (`ZeroTarget=dotnet`) | `Catch.Run` is a `try`/`catch`, so `catch` and `finally` blocks and `using` disposals between the throw and `Catch.Run` run. An arena's budget counts only what is allocated in the arena itself: objects go to the garbage collector. |
| WebAssembly | needs SDK 0.26.0 or later and a host with standard WebAssembly exception handling (below). WebAssembly traps escape. |
| UEFI | a null dereference can't be caught |
| Microcontrollers | an interrupt handler can catch only within its own call to `Catch.Run`, as above |

Null dereferences and divisions by zero differ by target and processor too:
[What differs by target](catch-null-references.html#what-differs-by-target) has that table.

On WebAssembly a module that uses `Catch.Run` needs a host with standard WebAssembly exception
handling (`try_table`). Support starts with SDK 0.26.0.

## How it works

A `throw` goes straight to the innermost `Catch.Run` on the same stack, or, with none, prints the
message and ends the program. Nothing unwinds either way. `Catch.Run` keeps a list of what the
callback opened (files, sockets, locks, object scopes, `Catch.Defer` registrations) and goes
through it when a throw comes back.

A program that never calls `Catch.Run` has none of its code in it.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

`Catch.Run` is in `lib/Catch.cs`, and the jump itself in zerocore's `Runtime/Catch.cs`.
`samples/Catches.cs` and `samples/Network.cs` run the examples on this page (`./run.sh Catches`),
and `tests/expected/Catches.txt` lists every case they check. The uncaught throw at the top is the
`throw` case of `samples/Guards.cs` (`./run.sh Guards throw`).
