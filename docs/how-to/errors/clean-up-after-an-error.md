---
title: Clean up after an error
index: 2
---

# Clean up after an error

When code opens a connection or takes a lock, it should release it even
if the operation fails. Native SDK builds [run ordinary handlers](recover-from-errors.html#use-ordinary-handlers)
by default. Use `using` for a disposable resource and `finally` for cleanup
that should run on every exit.

With `ZeroExceptionHandling=false` or a direct bflat build, a throw jumps
to [`Catch.Run`](recover-from-errors.html) and skips intervening disposals.
The rest of this page covers cleanup in that mode.

## Open before, use inside, close after

`Catch.Run` returns whether the code inside worked or failed. So the simplest rule is: open
something before `Catch.Run`, use it inside, and close it after.

This server method handles one connection that way. It sends back every message it receives. A
message that starts with `!` counts as a bad request and makes it throw:

<!-- sample: samples/Network.cs serve-catch -->
```csharp
// The same with a Catch.Run of its own, which every fiber that should
// survive a throw needs: a throw while serving (here, for a message
// that starts with '!') ends this connection, not the program.
static bool ServeGuarded(TcpClient client)
{
    Exception? error = Catch.Run(ref client, static (ref TcpClient c) =>
    {
        Span<byte> buffer = stackalloc byte[512];
        using NetworkStream stream = c.GetStream();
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

The connection, `client`, comes from outside. After a bad request, `Catch.Run` returns the
exception, `client.Dispose()` runs on the next line, and the method returns false. The server can
go on with its other connections.

<div class="lang-text" data-lang="csharp">

The lambda is `static` and gets `client` through a `ref` parameter. That is only to save memory: a
lambda that uses a variable from outside makes an object for it. A plain
`Catch.Run(() => { ... })` that uses `client` directly works the same.
[Call Catch.Run without making objects](free-memory-after-an-error.html#call-catch.run-without-making-objects)
explains this form.

</div>

The comment mentions [fibers](../../concepts/glossary.html#fiber). A fiber is a lightweight
thread, and a server usually gives each connection its own. A throw is only caught by a
`Catch.Run` in the same fiber, so each connection needs its own call.

### Free the memory of each connection

Closing a connection releases its socket. In native Zero, a failed
`ServeGuarded` call still leaves the exception in memory. The F# version
also allocates a callback and a buffer on every call.

If the worker can accept the connection itself, open a
[temporary scope](../memory/temporary-scopes.html) around `Catch.Run`.
Keep the listener outside so it can accept the next connection. This
version needs an SDK build newer than 0.27.0 and the namespaces
`System`, `System.IO` and `System.Net.Sockets`.

<!-- sample: sdk/test/fixtures/temporarynetwork/Program.cs serve -->
```csharp
static Exception? Serve(TcpListener listener) => Catch.Run(() =>
{
    using var client = listener.AcceptTcpClient();
    var stream = client.GetStream();
    var buffer = new byte[512];
    int n;
    while ((n = stream.Read(buffer, 0, buffer.Length)) > 0)
    {
        if (buffer[0] == (byte)'!')
            throw new IOException("a bad request");
        stream.Write(buffer, 0, n);
    }
});

static bool ServeOne(TcpListener listener)
{
    using var scope = Temporary.Open();
    return Serve(listener) == null;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarynetwork/Program.fs serve -->
```fsharp no-check reason="the temporary_network SDK test builds and runs it"
let serveOne (listener: TcpListener) =
    use scope = Temporary.Open()
    let error = Catch.Run(Action(fun () ->
        use client = listener.AcceptTcpClient()
        let stream = client.GetStream()
        let buffer: byte[] = Array.zeroCreate 512
        let mutable n = stream.Read(buffer, 0, buffer.Length)
        while n > 0 do
            if buffer.[0] = byte '!' then
                raise (IOException("a bad request"))
            stream.Write(buffer, 0, n)
            n <- stream.Read(buffer, 0, buffer.Length)))
    match error with null -> true | _ -> false
```

Call `ServeOne(listener)` in C# or `serveOne listener` in F# with a
started listener. The call waits for one connection. It returns `false`
if accepting the connection or handling it throws. A read that returns
zero ends the loop. Check `stream.Error` if you need to distinguish a
broken connection from a normal end of input.

On a normal return, `using` or `use` closes the client. On a throw,
`Catch.Run` closes the socket because the callback opened it. Only the
Boolean leaves the scope, so the client, stream, buffer, callback and
any exception can all be freed together. In the SDK test, 32 bad requests
alternated with 32 successful ones. The heap stayed the same size across
each call.

If another fiber accepts the connection and passes the client to
`ServeGuarded`, the SDK cannot check that client's `GetStream()` inside
`Temporary.Open()`. For that version, use a
[manual object scope](../memory/run-dotnet-code-in-an-arena.html#free-the-objects-of-every-round)
around the call. Give each active connection its own arena. In C#, keep
the `static` lambda in a `static readonly` field so the compiler doesn't
[cache it in the first connection's scope](../memory/fix-objects-that-outlive-a-scope.html#a-lambda-that-captures-nothing-first-run-in-the-scope).

## What Catch.Run cleans up for you

Sometimes something is opened deep inside the callback, where the code after `Catch.Run` can't
reach it. After a throw, `Catch.Run` takes care of these:

| The throw left behind | After `Catch.Run` returns |
|---|---|
| a file or socket opened inside, still open | it is closed |
| a `lock`, a `Lock` or a `Monitor` lock taken inside | it is released |
| cleanup registered with [`Catch.Defer`](#register-cleanup-with-catch.defer) | it has run, the newest first |
| [scratch memory](../../concepts/glossary.html#scratch-memory), the short-lived memory of an `Arena.Scratch` call | it is freed |
| an [object scope](../../concepts/glossary.html#object-scope) opened inside with `AllocateObjectsHere` | it has ended, so new objects go where they went before |
| with [debug checks](../../concepts/glossary.html#debug-checks-and-page-protection) on, the mark that says a thread is using an arena or collection | it is removed, so another thread can use them |

It leaves these to you:

| The throw left behind | What to do |
|---|---|
| a `SemaphoreSlim` slot | register its release with [`Catch.Defer`](#register-cleanup-with-catch.defer), or take it before `Catch.Run` |
| any other object with a `Dispose` that matters | dispose it after `Catch.Run`, or register that with `Catch.Defer` |
| memory the callback took from an arena of yours | [free it after `Catch.Run`](free-memory-after-an-error.html#memory-you-take-from-an-arena-yourself) |
| an arena created inside, or `NativeMemory` | create and free it around `Catch.Run`; otherwise nothing can free it anymore |
| what an object scope opened inside with `OpenObjectScope` made | it stays in the arena, see [below](#an-error-that-leaves-an-object-scope) |
| objects made with `new` | they stay in memory, as always in zero mode; in a loop that matters ([Free memory after an error](free-memory-after-an-error.html)) |

### An error that leaves an object scope

`OpenObjectScope` frees what the code made when the scope ends. A throw jumps over that end if the
scope was opened inside the callback:

```text
Catch.Run( open scope -> make objects -> throw )    the objects stay in the arena
open scope -> Catch.Run( make objects -> throw )    the end of the scope frees them
```

In a server, every failed request would then leave a little more behind. In
a small test, one exception with its message took 80 bytes each time. Where
you open a temporary scope determines how long the exception lives.

- **Call [`Temporary.Open()`](recover-from-errors.html#free-the-memory-of-each-try)
  before `Catch.Run`.** A newer build than SDK 0.27.0 can
  check a callback that opens and copies files. Return a status and the
  scope frees even the exception. If you need to print its message, use
  [a manual object scope](recover-from-errors.html#print-the-original-message).
- **If the temporary scope is inside the callback**, the runtime copies the
  exception out before freeing the scope. The caller can still read it, but
  each failure leaves a copy. The SDK must be able to check the callback's
  scoped code. It still refuses an explicit `throw` there.

<div class="lang-text" data-lang="csharp">

With SDK 0.27.0 and earlier, a lambda that runs for the first time inside a scope can crash the
program later. Keep the lambda that you give to `Catch.Run` in a `static readonly` field, so that it
is made before the scope opens
([why](../memory/fix-objects-that-outlive-a-scope.html#a-lambda-that-the-compiler-keeps)).

</div>

<a id="registering-cleanup-on-failure"></a>

## Register cleanup with Catch.Defer

Sometimes you can't take a thing before `Catch.Run`, because a method deep inside takes it. Then
tell `Catch.Run` how to give it back, right after taking it. `Catch.Defer` registers a function
that runs only if something throws later.

The example is a semaphore: a counter that lets only a limited number of tasks work at once.
`Wait` takes a slot and `Release` gives it back. If the work throws between the two, the slot
would stay taken, and in the end every `Wait` would block forever.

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

The callbacks and any exception take memory on each call. For work such
as copying a file, [take the slot before the temporary scope](#free-the-memory-of-each-call)
and release it when the copy returns a status.

There are two ways through this code:

```text
 work() throws                          work() returns
 -------------                          --------------
 Catch.Run runs the registered          slots.Release() gives the slot back
 function: the slot is given back       release.Cancel() forgets the function
 Catch.Run returns the exception        Catch.Run returns null
```

`Cancel` is needed because `Release` has already happened: without it, a later throw in the same
callback would release the slot a second time. `Cancel` returns `true` if it removed the function,
and `false` if there was nothing left to remove.

Some details:

- `Catch.Defer` only works inside a `Catch.Run` or an async method. Elsewhere it throws an
  `InvalidOperationException` with the message `Catch.Defer needs a Catch.Run or an async method.`
- When the callback returns normally, its registered functions are forgotten without running. This
  is also true for a `Catch.Run` inside another one.
- After a throw, all of them run, the newest first. If one throws itself, the others still run,
  and you still get the first exception.
- The function must finish its work before it returns; it can't be an `async` one.
- Whatever the function uses must still be in memory when it runs. If it, or the object it belongs
  to, lives in an arena, don't free that arena before the callback ends. In a Debug build
  `Arena.DebugChecks` finds a function or object freed too early, but not everything the object
  refers to.

### Free the memory of each call

If the caller can take the slot, put the work that can fail in a
[temporary scope with `Catch.Run`](recover-from-errors.html#free-the-memory-of-each-try).
The backup function there returns a status even when a file is missing, so
the next line can release the slot. You need `System.Threading` and a target
with fibers.

<!-- sample: sdk/test/fixtures/temporaryrecovery/Program.cs slot -->
```csharp
static BackupStatus BackUpWithSlot(SemaphoreSlim slots, string name)
{
    slots.Wait();
    var status = BackUp(name);
    slots.Release();
    return status;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryrecovery/Program.fs slot -->
```fsharp no-check reason="the temporary_recovery SDK test builds and runs it"
let backUpWithSlot (slots: SemaphoreSlim) name =
    slots.Wait()
    let status = backUp name
    slots.Release() |> ignore
    status
```

Make the semaphore once, before the loop. In the test, the slot was
available on every call. The heap stayed the same size after warm-up.
Waiting for a busy slot can allocate a waiter outside the scope.

The backup function handles file errors itself. If you replace it with
work that can throw past the call, the release line can be skipped.

### When only the worker can take the slot

Keep `Catch.Defer` if the worker has to register its own cleanup. The SDK
cannot check an arbitrary `work` callback or a deferred release inside
`Temporary.Open()`. For this version of `WithSlot`, use a manual
[object scope](../../concepts/glossary.html#object-scope) around the call.
Each unscoped call left 136 bytes in C#, 176 in F# and about 450 on
failure in a Debug build on a Mac.

```csharp no-sample
static bool TryWithSlot(Arena own, SemaphoreSlim slots, Action work)
{
    Arena.ObjectScope scope;
    // SAFETY: only true or false leaves the block.
    unsafe { scope = own.OpenObjectScope(); }
    using (scope)
        return WithSlot(slots, work) == null;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
[<Safety "only true or false leaves the scope">]
let tryWithSlot (own: Arena) slots work =
    arena own {
        return Result.isOk (withSlot slots work)
    }
```

Now a call leaves nothing behind. Make the arena once, before your loop, and pass it to every call. The
function can't return the exception, because that is freed too. If you need its message, print it
inside the scope.

**Calls that use the same arena must run one after another**, or one frees what another still uses.
Several tasks that wait for a slot are such calls, so give each of them
[an arena of its own](../concurrency/protect-shared-data.html#give-each-thread-its-own-arena).
The scope must also not be the first place where `work` fills a static field
([why](../memory/fix-objects-that-outlive-a-scope.html)).

<a id="keeping-something-open"></a>

## Keep a file open after a failure

Closing files automatically is wrong for one kind of file: one that is opened inside `Catch.Run`
but should live longer. A log file that is opened when the first line is written is an example,
and so is a connection saved for later use. `Catch.Run` can't know that you want to keep it, so it
closes it too, and the next use throws `ObjectDisposedException`.

The simplest fix is to open such a file before any `Catch.Run`. When that isn't possible, call
`Catch.Keep`. From then on, closing the file is your job again:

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

First store the file where the program will find it, then call `Catch.Keep`. If something throws
before `Catch.Keep`, the file is closed.

`Catch.Keep` takes a `FileStream`, a `File` handle or a `Socket`. For a `TcpClient` or a
`UdpClient`, pass its `Client`, and for a `TcpListener` its `Server`.

## Locks

A `lock` block releases its lock in a hidden `finally` block, and a throw skips that. If the lock
stayed taken, the next `lock` on it would wait forever. So `Catch.Run` releases every lock that was
taken inside and not released:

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

If the same thread already held the lock before `Catch.Run`, it holds it after too: only what was
taken inside is released.

One pattern goes wrong: taking a lock inside the callback and releasing it after `Catch.Run` with
`Monitor.Exit` or `Lock.Exit`. After a throw the lock is already released, so that `Exit` stops
the program, as it does for any lock that isn't held. Take the lock before `Catch.Run` instead.

A `SemaphoreSlim` isn't released for you. One thread may take a slot and another give it back, so
`Catch.Run` can't know whether a missing `Release` was skipped by the throw or is still to come
from elsewhere. Async code often uses a `SemaphoreSlim` as a lock, and there this matters most.
Keep `Wait` and `Release` outside and only the work inside, or use `Catch.Defer` as above.

## What exactly is closed

These details matter when a half-written file or a shared connection matters.

- **What was written may be incomplete.** A `FileStream` collects small writes in a buffer (4096
  bytes unless you choose another size) before it sends them to the system. After a throw the file
  is closed but its `Dispose` doesn't run, so what is still in the buffer is lost. Call `Flush`
  after the parts that must reach the file, or open the file before `Catch.Run`. A `File` handle,
  from the span versions of `File.OpenRead` and `File.Create`, does write its buffer when it is
  closed.
- **An object that is still around finds itself closed.** Its next use throws
  `ObjectDisposedException`.
- **A stream the callback returns stays open.** So does one it leaves open when it finishes
  normally. But if that `Catch.Run` ran inside another one, and the outer one later catches a
  throw, the outer one closes it.
- **Another thread may still need it.** A file or socket opened inside is closed even if you gave
  it to a different thread that isn't finished with it. If you hand one to another thread, call `Catch.Keep` first,
  or open it on the thread that uses it.

On the [.NET target](../platforms/build-for-dotnet.html) (`ZeroTarget=dotnet`), `Catch.Run` is a
real `try`/`catch`. There `finally` blocks and `using` disposals run after a throw too, before the
code that follows `Catch.Run`.
