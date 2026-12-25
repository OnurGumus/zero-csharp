---
title: Use sockets with async and await
index: 14
---

# Use sockets with async and await

Every socket call that can wait also has an async form, as in .NET. This page shows an echo server
written with `async` and `await`, how to stop it, and how to cancel a call.

[Use network sockets](use-the-network.html) does the same work with *fibers*, small threads that the
program switches itself. Both ways serve many clients on one thread, and you can mix them. Which one
should you choose?

- **Async** needs less memory. A waiting connection costs a few hundred bytes. Choose it for
  thousands of connections, or if your code is async already.
- **Fibers** let you write ordinary code without `await`, but each one needs a stack of its own.

On Windows, zero's sockets require [Windows 10 version 2004 or later](../../concepts/targets.html#windows-x64-and-arm64)
to detect refused connections reliably.

## An async echo server

`AcceptLoop` waits for clients and starts `ServeAsync` for each one. `ServeAsync` sends everything
back until the client stops sending:

```csharp no-sample
var listener = new TcpListener(IPAddress.Loopback, 7007);
listener.Start();
await AcceptLoop(listener);

static async Task AcceptLoop(TcpListener listener)
{
    while (true)
    {
        Task<TcpClient> next = listener.AcceptTcpClientAsync();
        await ((Task)next).ConfigureAwait(
            ConfigureAwaitOptions.SuppressThrowing);
        if (!next.IsCompletedSuccessfully)
            return;                       // the listener was stopped
        _ = ServeAsync(next.Result);
    }
}
```

<!-- sample: samples/Network.cs async-serve -->
```csharp
// The async way: each connection is an async method rather than a
// fiber. A wait costs no fiber, so thousands of connections can wait
// at once.
static async Task ServeAsync(TcpClient client)
{
    using NetworkStream stream = client.GetStream();
    byte[] buffer = new byte[512];
    int n;
    while ((n = await stream.ReadAsync(buffer)) > 0)
        await stream.WriteAsync(buffer.AsMemory(0, n));
}
```

`_ = ServeAsync(...)` starts the method and doesn't wait for it, so the loop can accept the next
client immediately.

`ReadAsync` takes an array (or `Memory<byte>`), and not a span, because a span can't be kept while a
method waits at an `await`. `buffer.AsMemory(0, n)` is the part of the array that was filled.

**This server uses more memory with every client.** Nothing collects the array, the tasks and the other small
objects of a connection that has ended. That is about 2 KB for each client, measured on a Mac with SDK 0.27.0,
or 2 GB after a million clients. It is fine for a program that handles a limited number of connections. For a
server that runs for months, use the [server with fibers](use-the-network.html#a-server), which leaves about
200 bytes, or the [HTTP server package](serve-http.html). [Keep an async loop from using more
memory](../concurrency/async-memory.html) explains what else you can do.

<a id="stop-an-accept-loop"></a>

## Stop the server

To end the loop, call `listener.Stop()` from another task. The accept that is waiting then fails.
Normally an `await` on a failed task throws, and in a native Zero program an exception that nothing
handles ends the program.

`ConfigureAwaitOptions.SuppressThrowing` prevents that. The `await` returns normally, and you ask
the task whether it succeeded. .NET allows this option only on a plain `Task`, which is why the loop
converts `next` first. This is the same thing on its own, where `pair` is a `TcpListener`:

<!-- sample: samples/Network.cs stop -->
```csharp
// Stopping the listener faults the accept that waits on it. Awaited
// as a plain Task with SuppressThrowing, it doesn't throw: the loop
// looks at IsCompletedSuccessfully instead.
Task<TcpClient> next = pair.AcceptTcpClientAsync();
pair.Stop();
await ((Task)next).ConfigureAwait(
    ConfigureAwaitOptions.SuppressThrowing);
bool stopped = !next.IsCompletedSuccessfully; // true
```

If the accept can also fail for a reason you want to survive, such as too many open connections,
check whether you stopped the listener yourself before you leave the loop.

## Cancel a read, or give it a time limit

`NetworkStream` never throws when a read is canceled or takes too long. `ReadAsync` returns 0, and
the `Error` property says why. You can go on using the connection afterwards. In this example `a` is
the `NetworkStream` of a connected client, and `Check` states that its condition is true:

<!-- sample: samples/Network.cs cancel -->
```csharp
// Canceled or timed out, NetworkStream's ReadAsync returns 0, and
// Error says why; the stream stays usable. So a timeout doesn't
// need an await of a canceled task, which would end the program.
byte[] buffer = new byte[16];
using (var cts = new CancellationTokenSource(30))
{
    int n = await a.ReadAsync(buffer, cts.Token);
    // n is 0, and a.Error is SocketError.OperationAborted
    Check("canceled read", n == 0 && a.Error == SocketError.OperationAborted);
}
a.ReadTimeout = 30; // milliseconds, for ReadAsync too
int timedOut = await a.ReadAsync(buffer);
// timedOut is 0, and a.Error is SocketError.TimedOut
```

`ReadTimeout` and `WriteTimeout` also apply to the async calls. In .NET they don't.

A return value of 0 can therefore mean three things: the other side has finished, the time ran out,
or you canceled. Look at `Error` if you need to know. It is `Success` when the other side has
finished.

The other classes behave as in .NET. If you cancel a call on a `Socket`, `TcpListener` or
`TcpClient`, its task is canceled, and awaiting it throws an
`OperationCanceledException`. [Catch it](../errors/recover-from-errors.html) as in .NET. Here it
sets a time limit for connecting:

```csharp no-sample
using var limit = new CancellationTokenSource(200);   // milliseconds
using var client = new TcpClient();
try
{
    await client.ConnectAsync(address, 80, limit.Token);
}
catch (OperationCanceledException)
{
    Console.WriteLine("No answer in time.");
}
```

The handler needs an SDK newer than 0.27.0. In older ones, [`catch` and `finally` never run](../errors/without-catch-blocks.html).

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** The timer, the task and the exception stay in memory. The next section shows a function that frees them.

</div>

### Connect again and again, with a time limit

This function tries to connect, and gives up after 200 milliseconds. Everything it makes is in an
[object scope](../../concepts/glossary.html#object-scope), so it is freed when the function
returns. A scope can't stay open across an `await`, so the function waits with `Wait()`:

```csharp no-sample
static bool CanConnect(Arena work, IPAddress address, int port)
{
    Arena.ObjectScope scope;
    // SAFETY: only true or false leaves the block.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
        return ConnectInTime(address, port);
}   // the timer, the task and the exception are freed here

static bool ConnectInTime(IPAddress address, int port)
{
    using var limit = new CancellationTokenSource(200);   // milliseconds
    using var client = new TcpClient(address.AddressFamily);
    try
    {
        client.ConnectAsync(address, port, limit.Token).AsTask()
            .GetAwaiter().GetResult();
        return true;
    }
    catch (OperationCanceledException)
    {
        Console.WriteLine("No answer in time.");
        return false;
    }
    catch (SocketException)
    {
        return false;
    }
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let connectInTime (address: IPAddress) (port: int) =
    use limit = new CancellationTokenSource(200)   // milliseconds
    use client = new TcpClient(address.AddressFamily)
    try
        client.ConnectAsync(address, port, limit.Token).AsTask()
            .GetAwaiter().GetResult()
        true
    with
    | :? OperationCanceledException ->
        Console.WriteLine("No answer in time.")
        false
    | :? SocketException -> false

[<Safety "only true or false leaves the scope">]
let canConnect (work: Arena) (address: IPAddress) (port: int) =
    arena work {
        return connectInTime address port
    }   // the timer, the task and the exception are freed here
```

`address.AddressFamily` says whether the address is IPv4 or IPv6. SDK 0.27.0 and earlier need it, because `new TcpClient()`
can connect only to IPv4 addresses there. In newer builds it connects to both.

Make the arena once, for example `Arena work = Arena.Create(16 * 1024);`, and pass it to every
call. While one call waits, other tasks run, and none of them may use the same arena. Give each one
[an arena of its own](../concurrency/protect-shared-data.html#give-each-thread-its-own-arena).

`TryConnect`, from [Connect again and again](use-the-network.html#connect-again-and-again), needs
no exception, but it has no time limit of its own: it waits until the system gives up, which can
take a minute or longer.

[Use async and await](../concurrency/use-async-and-await.html) explains tasks and cancellation.

## The async methods

| Type | Methods |
|---|---|
| `NetworkStream` | `ReadAsync`, `WriteAsync` |
| `Socket` | `ReceiveAsync`, `SendAsync`, `AcceptAsync`, `ConnectAsync`, `ReceiveFromAsync`, `SendToAsync` |
| `TcpListener` | `AcceptTcpClientAsync` |
| `TcpClient` | `ConnectAsync` |
| `UdpClient` | `ReceiveAsync`, `SendAsync` |
| `Dns` | `GetHostAddressesAsync` |

Await each result only once. This rule of .NET's `ValueTask` applies here too, because a socket uses
the same object again for its next call.

## What happens when a socket is closed

If you close a socket while a call is waiting on it, the call ends:

| What is waiting | What happens |
|---|---|
| a call on a `NetworkStream` | it returns 0, and `Error` is `OperationAborted` |
| a call on a `Socket`, `TcpListener` or `UdpClient` | its task fails with a `SocketException` (`OperationAborted`), as in .NET |

## What's different from .NET

| | Here | .NET |
|---|---|---|
| a second `ReceiveAsync` on a socket while one is waiting | ends the program. A socket can have one receive and one send at a time | waits for its turn |
| an error on a `NetworkStream` | `ReadAsync` returns 0 and sets `Error` | throws an `IOException` |
| a canceled `Dns.GetHostAddressesAsync` | the task is canceled at once. The lookup itself goes on in the background until it ends | |

## What it costs

A call that can finish immediately creates no task. For calls that must wait, each socket reuses one
task for receiving and one for sending. So a loop of `ReadAsync` and `WriteAsync` creates no new
objects once it is running.

See also: [Handle network errors](handle-network-errors.html).
