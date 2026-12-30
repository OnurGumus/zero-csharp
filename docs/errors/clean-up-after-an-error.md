---
title: Clean up after an error
index: 2
---

# Clean up after an error

When code opens a connection or takes a lock, it must release it even if the work in between fails. As in
.NET, `using` and `finally` do that: they run whether the code worked or threw. This page shows both, and what
to do when cleanup should run only after a failure.

In a native library, and in the other builds [where handlers don't run](without-catch-blocks.html), a throw
skips `using` and `finally`. That page shows what to do there.

## Release what you took

Use `using` for an object with a `Dispose`, such as a file or a connection. Use `finally` for everything else.

The example is a semaphore: a counter that lets only a limited number of tasks work at once. `Wait` takes a
slot and `Release` gives it back. If the work threw between the two and nobody gave the slot back, every `Wait`
would block forever in the end.

<!-- sample: sdk/test/fixtures/cserrors/Program.cs slot -->
```csharp
static void WithSlot(SemaphoreSlim slots, Action work)
{
    slots.Wait();
    try { work(); }
    finally { slots.Release(); }
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fserrors/Program.fs slot -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let withSlot (slots: SemaphoreSlim) (work: unit -> unit) =
    slots.Wait()
    try
        work ()
    finally
        slots.Release() |> ignore
```

The handler needs an SDK newer than 0.27.0. In older ones, [`catch` and `finally` never run](without-catch-blocks.html).

`Wait` stands before the `try`. If it were inside and threw, `finally` would give back a slot that was never
taken.

After a failure, `finally` runs first, and then the exception goes on to the caller's `catch`. `WithSlot` itself
makes no objects.

### Free the memory of each connection

If the worker can accept the connection itself, open a
[temporary scope](../memory/temporary/temporary-scopes.html) around `Catch.Run`.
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

## What is released for you

| The throw left behind | What happens to it |
|---|---|
| what a `using` holds | it is disposed |
| a `lock` in your code | it is released |
| a lock that a method of the library took, such as the indexer of a `ConcurrentDictionary` for a missing key | it is released before the `catch` runs |
| an [object scope](../reference/glossary.html#object-scope) or a [temporary scope](../reference/glossary.html#temporary-scope) opened with `using` | it closes and frees its memory. The exception is copied out first |
| [scratch memory](../reference/glossary.html#scratch-memory), the short-lived memory of an `Arena.Scratch` call | it is freed |

It leaves these to you:

| The throw left behind | What to do |
|---|---|
| a file or socket opened without `using` | it stays open. Use `using`, or [`Catch.Run`](#what-catch.run-closes), which closes it |
| `use` or `finally` inside an F# `seq { }` | it runs if a `for` loop in your code reads the sequence. SDK builds also run it in [library loops](recover-from-errors.html#sequence-cleanup) such as `Seq.iter` and `Seq.toList` |
| a `SemaphoreSlim` slot | release it in a `finally`, as above |
| memory taken from an arena of yours | [free it in a `finally`](#memory-you-take-from-an-arena-yourself) |
| an arena created inside, or `NativeMemory` | destroy or free it in a `finally` |
| objects made with `new` | they stay in memory, as always in zero mode; in a loop that matters ([Free memory after an error](#free-memory-after-an-error)) |

<a id="registering-cleanup-on-failure"></a>
<a id="undo-only-after-a-failure"></a>

## Undo something only after a failure

Sometimes the cleanup is right only when the work failed. A half-written file should go, and a complete one
should stay. Do the undo in a `catch` and pass the exception on:

```csharp no-sample
static void Save(string path, Action<Stream> write)
{
    // Outside the try: if this fails, there is nothing to undo.
    var file = new FileStream(path, FileMode.Create);
    try
    {
        using (file)
            write(file);
    }
    catch
    {
        File.Delete(path);   // half written: remove it
        throw;               // the caller still gets the exception
    }
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let save (path: string) (write: Stream -> unit) =
    // Outside the try: if this fails, there is nothing to undo.
    let stream = new FileStream(path, FileMode.Create)
    try
        use file = stream
        write file
    with _ ->
        File.Delete path   // half written: remove it
        reraise ()         // the caller still gets the exception
```

The file is closed before the handler runs, so it can be deleted on Windows, too.

<a id="register-cleanup-with-catch.defer"></a>

## Register cleanup with Catch.Defer

A `catch` must stand around the code. When a method deep inside takes something and a method much further out
decides whether the whole operation worked, that is awkward. `Catch.Defer` registers a function right where the
thing is taken. It runs only if the operation fails later. The operation is the nearest `Catch.Run` or async
method, not the nearest `try`:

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

Each call allocates the callbacks and the objects they use. A failure also creates
an exception. If the caller can take the slot, [use a temporary scope for the
work](#free-the-memory-of-each-call).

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
- An ordinary `catch` that handles the exception inside the operation doesn't run them: the operation hasn't
  failed.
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

`WithSlot` gives the slot back, but not its memory. Each call leaves 136 bytes in C#, or 176 in F#, and
about 450 when the work fails (measured in a Debug build on a Mac). If you call it all day, put an
[object scope](../reference/glossary.html#object-scope) around it. What the call makes then goes into
an arena, and is freed when the scope closes:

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
[an arena of its own](../guides/concurrency/protect-shared-data.html#give-each-thread-its-own-arena).
The scope must also not be the first place where `work` fills a static field
([why](../memory/arenas/fix-objects-that-outlive-a-scope.html)).

<a id="keeping-something-open"></a>
<a id="what-exactly-is-closed"></a>
<a id="what-catch.run-cleans-up-for-you"></a>
<a id="what-catch.run-closes"></a>

## What Catch.Run closes

`Catch.Run` and async methods do more than a `catch`. When a throw reaches them, they close every file and socket
that was opened inside and is still open, also those without a `using`. They also release locks that are still held.
These details matter when you rely on it:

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

<a id="keep-a-file-open-after-a-failure"></a>

### Keep a file open after a failure

Closing files automatically is wrong for one kind of file: one that is opened inside `Catch.Run` or an async method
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

A `lock` block releases its lock in a hidden `finally`, so a throw can't leave it taken:

```csharp no-sample
try
{
    lock (gate)
        throw new IOException("while holding the lock");
}
catch (IOException)
{
    // gate is free again: another thread can take it
}
```

If you call `Monitor.Enter` or `Lock.Enter` yourself, put the `Exit` in a `finally`. Don't take a lock inside a
`try` or a `Catch.Run` and release it in the `catch` or later. After a throw, zero mode has already released a lock
that no `finally` exits, and the second `Exit` stops the program, as it does for any lock that isn't held. On .NET,
such a lock stays held after a `catch`.

A `SemaphoreSlim` is never released for you. One thread may take a slot and another give it back, so nobody can
know whether a missing `Release` was skipped by the throw or is still to come. Async code often uses a
`SemaphoreSlim` as a lock, and there this matters most. `finally` works across an `await`:

```csharp no-sample
static async Task Update(SemaphoreSlim gate)
{
    await gate.WaitAsync();
    try { await SendAsync(); }
    finally { gate.Release(); }
}
```

## Free memory after an error

A program tries to reach a server, fails, waits and tries again, for days. Each failed attempt
makes objects: at least the exception, and often a message for it. In .NET the garbage collector
removes them. [Zero mode](../reference/glossary.html#zero-mode) has no garbage collector, so what
`new` makes stays in memory until the program ends, and the program grows with every failure.

This part shows how to free everything a failed attempt made. It builds on
[Recover from errors](recover-from-errors.html), which shows how to catch what was thrown.

### Give each attempt memory you can empty

An [arena](../reference/glossary.html#arena) is a block of memory that can be freed in one step. The idea is to
let every object of one attempt go into an arena, and to free them all when the attempt is over. An
[object scope](../reference/glossary.html#object-scope) on the arena does both:

```text
 attempt 1        arena: | exception | message |      the attempt failed
 end of scope     arena: |                     |      empty again
 attempt 2        arena: | exception | message |      the same memory, used again
```

`Connect` always fails here, to show the worst case:

<!-- sample: sdk/test/fixtures/cserrors/Program.cs retry -->
```csharp
static void Connect(string host)
{
    if (host == "") throw new ArgumentException("no host");
    throw new IOException(string.Concat("no answer from ", host));
}

// Tries up to limit times. What an attempt makes, the exception and its
// message included, goes to the arena, and the end of the scope frees it:
// nothing else ever would.
static int Retry(Arena attempts, string host, int limit)
{
    int failed = 0;
    while (failed < limit)
    {
        Arena.ObjectScope scope;
        // SAFETY: only the number of failures leaves the block.
        unsafe { scope = attempts.OpenObjectScope(); }
        using (scope)
        {
            try
            {
                Connect(host);
                break;
            }
            catch (IOException)
            {
                failed++; // the exception is the arena's: use it here
            }
        }
    }
    return failed;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fserrors/Program.fs retry -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let connect (host: string) : unit =
    if host = "" then raise (ArgumentException "no host")
    raise (IOException(String.Concat("no answer from ", host)))

let tryConnect host =
    try
        connect host
        true
    with :? IOException -> false // the exception is the arena's: use it here

// Tries up to limit times. What an attempt makes, the exception and its
// message included, goes to the arena, and the end of the scope frees it:
// nothing else ever would.
[<Safety "only true or false leaves the scope">]
let retry (attempts: Arena) host limit =
    let mutable failed = 0
    while failed < limit && not (arena attempts { return tryConnect host }) do
        failed <- failed + 1
    failed
```

The handler needs an SDK newer than 0.27.0. In older ones, [`catch` and `finally` never run](without-catch-blocks.html).

Create the arena once and pass it in:

```csharp no-sample
Arena attempts = Arena.Create();
int failed = Retry(attempts, "example.org", 1000);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="the call of the function above"
let attempts = Arena.Create()
let failed = retry attempts "example.org" 1000
```

The thousand attempts leave nothing behind. A test in the repository checks that.

These are the parts that matter:

<div class="lang-text" data-lang="csharp">

- **`OpenObjectScope()`** sends every object that is made in the `using` block to the arena. Without it, `new` uses the
  ordinary heap, where nothing frees them. The end of the block frees what was made in it, also after a throw.
- **Use the exception inside the handler.** The exception and its message are in the arena as well, and are gone after the
  `using` block.
- **An exception of another type leaves `Retry`.** Here that is the `ArgumentException` for an empty name. The scope
  copies it out of the arena first, so the caller can use it.

The call stands in an `unsafe` block, because the compiler can't check that nothing from the arena is used after the
`using` block. The `// SAFETY:` comment says why it is right here.
[The memory safety rules](../memory/safety-rules.html) explains this use of `unsafe`.

</div>

<div class="lang-text" data-lang="fsharp">

- **`arena attempts { }`** sends every object that is made in the block to the arena. Without it, new objects go to the
  ordinary heap, where nothing frees them. The end of the block frees what was made in it.
- **Use the exception inside the handler.** The exception and its message are in the arena as well, and are gone after the
  block. That is why the `try` is in a function that the block calls.
- **An exception of another type leaves `retry`.** Here that is the `ArgumentException` for an empty name. The caller can
  use it.

`[<Safety "...">]` tells the build why this is right: the compiler can't check that nothing from the arena is used
after the block.

</div>

**Don't use `AllocateObjectsHere()` and `Reset()` in a `finally` for this.** An exception that no `catch` takes is still
on its way to the caller when the `finally` runs. The `Reset` would free it, and the caller would read freed memory.

SDK 0.28.0 reports `ZERO036` for a handler inside `Temporary.Open()`. With SDK 0.29.0 or later you can
[catch inside a temporary scope](../memory/temporary/temporary-scopes-newer.html#catch-an-error-inside-or-outside-the-scope)
when the checker can also follow the calls you make there.

#### Keep the exception longer

To store the last error, for example to show it later, copy it out of the arena before the scope
ends. Do it in the handler: `CopyOut` copies an object, and everything it refers to, to wherever new objects go at that
moment. Here that is a second arena, `report`, which lives longer:

```csharp no-sample
catch (IOException e)
{
    unsafe
    {
        // SAFETY: report isn't emptied while kept is in use
        using (report.AllocateObjectsHere())
            kept = attempts.CopyOut(e);       // still there after the scope
    }
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
[<Safety "report isn't emptied while the copy is in use">]
let keep (attempts: Arena) (report: Arena) (error: exn) =
    use _ = report.AllocateObjectsHere()
    attempts.CopyOut error                    // still there after the scope
```

Each error you keep takes room in `report`. Before you keep the next one, set `kept` to null and call
`report.Reset()`.

### Memory you take from an arena yourself

A throw doesn't empty an arena of yours. If the code takes memory from one directly, as
`AllocSpan` does below, that memory stays taken. The answer is the same: `Reset` in a `finally`.

```csharp no-sample
try
{
    Span<int> numbers;
    // SAFETY: not used after the Reset below
    unsafe { numbers = work.AllocSpan<int>(1000); }
    numbers.Fill(1);
    throw new IOException("the disk is full");
}
catch (IOException)
{
    failures++;
}
finally
{
    unsafe { work.Reset(); } // SAFETY: nothing from the arena is kept
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
[<Safety "nothing from the arena is used after the Reset">]
let attempt () =
    try
        try
            let numbers = work.AllocSpan<int>(1000)
            numbers.Fill(1)
            raise (IOException "the disk is full")
        with :? IOException -> false
    finally
        work.Reset()
```

The exception itself is an ordinary object here, about 300 bytes that stay on the heap. In a loop, free it as in the
first example.

Sometimes the arena also holds data you want to keep, so you can't empty it completely. Then open
a [scope](../reference/glossary.html#scope) on it with `OpenScope`. The end of a scope frees only
what was taken since it was opened, and with `using` it ends after a throw too.

If you create an arena or allocate `NativeMemory` for one attempt, destroy or free it in a `finally` as well.

<a id="state-without-a-closure"></a>

### Call Catch.Run without making objects

You need this section only if you use [`Catch.Run`](recover-from-errors.html#return-an-exception-as-a-value) in code
that runs very often. A `try` makes no object by itself. `Catch.Run` is given a function, and that can be one.

<div class="lang-text" data-lang="csharp">

A lambda that uses a variable of the method around it needs an object that holds the variable.
The compiler makes a new one each time the method runs. That is fine for a few calls. In a loop
that never ends, it is one more thing that is never freed.

So `Catch.Run` has a form that passes the variable in. You give it the variable by `ref`, and the
lambda receives it as a parameter. The word `static` makes the compiler refuse any other variable
from outside:

</div>

<div class="lang-text" data-lang="fsharp">

A function that uses a value from the code around it needs an object that holds the value, called
a closure. F# makes a new one each time the code runs. A `ref` cell, as in the example below, is
one more object. That is fine for a few calls, but in a loop that never ends these objects add up.

F# has no form of `Catch.result` that avoids them. Instead, put the whole round of the loop in an
`AllocateObjectsHere` block, and empty its arena after the round:

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
[<Safety "nothing made in a round is used after its Reset">]
let tryOnce (round: Arena) host =
    let failed =
        use _ = round.AllocateObjectsHere()
        let calls = ref 0
        let result =
            Catch.result (fun () ->
                calls.Value <- calls.Value + 1
                connect host)
        Result.isError result && calls.Value = 1
    round.Reset()
    failed
```

Here the block may be around `Catch.result`, because the function uses `calls` and `host` from
outside, so the program makes a new object for it in every round and keeps none.

This is the example with a `ref` cell:

</div>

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

The example also shows that a throw undoes nothing. What the code changed before it threw stays
changed.

<div class="lang-text" data-lang="csharp">

To pass several things in, put them in a struct, as `Counter` is one here.

If you open an `AllocateObjectsHere` block, open it inside the lambda, not around `Catch.Run`. A `static` lambda is
itself an object, which the program makes at its first use and keeps. Inside the block, it would go into the arena,
and `Reset` would free it, although the program uses it again
([more about this](../memory/index.html#ordinary-objects-in-an-arena)).

</div>

### What differs by target

On the [.NET target](../platforms/build-for-dotnet.html) (`ZeroTarget=dotnet`), ordinary objects go
to .NET's garbage collector, whatever block is open. The same code works there, and `Reset` frees
only what was taken from the arena directly.
