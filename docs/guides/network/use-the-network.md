---
title: Use network sockets
index: 9
---

# Use network sockets

This page shows how two programs exchange bytes over the network. You will write a client that sends
a message, and a server that answers many clients at the same time. You need this for a protocol of
your own, or for one that has no library here. For web requests, use
[`HttpClient`](use-httpclient.html), and for a web server see
[Serve an HTTP API](serve-http.html).

The classes are .NET's, from `System.Net` and `System.Net.Sockets`: `TcpClient`, `TcpListener`,
`NetworkStream`, `UdpClient`, `Socket`, `IPAddress` and `Dns`. Sockets work on Linux, macOS,
Windows, Android and the iOS simulator.

<a id="an-echo-server-and-its-clients"></a>
<a id="a-server"></a>

## A server that answers many clients

We start with the server, so that the client has something to talk to. This is an *echo server*: it
sends every byte back to the client that sent it.

```csharp no-sample
using System;
using System.Net;
using System.Net.Sockets;

var listener = new TcpListener(IPAddress.Loopback, 7007);
listener.Start();
Console.WriteLine("Listening on port 7007");

Fiber.Spawn(listener, static l =>
{
    while (true)
    {
        if (l.TryAcceptTcpClient(out TcpClient? client, out _))
            Fiber.Spawn(client, static c => Serve(c));
        else
            Fiber.Sleep(10);   // too many connections: try again soon
    }
});
Fiber.Run();

static void Serve(TcpClient client)
{
    try
    {
        Echo(client);
    }
    catch (Exception e)
    {
        Console.WriteLine($"A connection failed: {e.Message}");
    }
    finally
    {
        client.Dispose();
    }
}

static void Echo(TcpClient client)
{
    NetworkStream stream = client.GetStream();
    Span<byte> buffer = stackalloc byte[512];
    int n;
    while ((n = stream.Read(buffer)) > 0)
        stream.Write(buffer[..n]);
}
```

The handler needs an SDK newer than 0.27.0. In older ones, [`catch` and `finally` never run](../../errors/without-catch-blocks.html).

`IPAddress.Loopback` is 127.0.0.1, the address of your own computer. Other machines can't connect to
it. Use `IPAddress.Any` to accept connections from everywhere.

### Why the server uses fibers

`Read` waits until the client sends something. If the server waited for one slow client, all the
others would have to wait too. So each connection gets its own **fiber**: a small thread that the
program switches itself, without the operating system. When one fiber waits for its socket, another
one runs:

```text
             time ->
 accepting   Accept ... waits ... Accept ... waits ...
 client 1        Read ... waits ...             Read  Write
 client 2                  Read  Write ... waits ...
```

- `Fiber.Spawn(value, function)` creates a fiber that will call the function with this value.
- `Fiber.Run()` runs all fibers, and returns when every one of them has finished. This server never
  finishes, because its first fiber accepts connections forever.
- `static` in front of a lambda means that it uses only its parameter and no variables from outside.
  That is why `Spawn` takes the value separately.

All fibers here share one thread, so you need no locks. [Use fibers](../concurrency/use-fibers.html) tells you more about them.

### Why the server makes no arrays

A native Zero program has no garbage collector, and this server runs for a long time. If `Echo` made its
buffer with `new byte[512]`, every client would leave 512 bytes behind for good. `stackalloc` takes the bytes
from the fiber's own stack, and they are free again when `Echo` returns.

The objects that describe a connection, such as the `TcpClient`, still stay in memory: about 200 bytes for
each client, measured on a Mac. That is 200 MB after a million clients. A connection
that fails leaves about 300 more for the exception. For a server that
takes that many, use the [HTTP server package](serve-http.html), which frees what a request creates.

<a id="why-the-server-uses-catch.run"></a>

### Why the server catches exceptions

An exception that nothing catches ends the whole program, with all its connections. With one `try`
block in each connection's fiber, a mistake in one connection ends only that connection. The
`finally` block closes the client in every case.
[Recover from errors](../../errors/recover-from-errors.html) explains both.

`TryAcceptTcpClient` returns `false` instead of throwing, for example when the system has no room
for another connection. [Handle network errors](handle-network-errors.html) shows both in more
detail.

## A client

Leave the server running, and start this program in a second project:

```csharp no-sample
using System;
using System.Net.Sockets;
using System.Text;

using var client = new TcpClient("127.0.0.1", 7007);
NetworkStream stream = client.GetStream();
stream.Write("hello"u8);

Span<byte> reply = stackalloc byte[5];   // on the stack: frees itself
stream.ReadExactly(reply);
Console.WriteLine(Encoding.UTF8.GetString(reply));
```

```text
hello
```

Disposing the client closes the socket. In a native Zero program, the
client object and the reply text stay in memory. If you connect in a loop,
[free them after each reply](#connect-again-and-again).

`"hello"u8` is the text as UTF-8 bytes. The constructor also accepts a name, such as
`"example.com"`: it looks up the addresses and tries them one after the other. A client doesn't need
a fiber. Without one, a call that waits simply stops the program until it can go on.

If the server isn't running, the program ends with `SocketException: connection refused`.

### Connect again and again

Open a [temporary scope](../../memory/temporary/temporary-scopes.html) for each
connection. Create the client inside it and print the reply before
returning. This needs a native SDK build newer than 0.27.0. Import
`System`, `System.Net`, `System.Net.Sockets` and `System.Text`.

<!-- sample: sdk/test/fixtures/temporarynetwork/Program.cs ask -->
```csharp
static void Ask(int port)
{
    Span<byte> reply = stackalloc byte[5];
    using var scope = Temporary.Open();
    using var client = new TcpClient();
    var server = new IPEndPoint(IPAddress.Loopback, port);
    if (!client.Client!.TryConnect(server, out _))
    {
        Console.WriteLine("no connection");
        return;
    }
    client.ReceiveTimeout = 5000;
    NetworkStream stream = client.GetStream();
    stream.Write("hello"u8);
    stream.ReadExactly(reply);
    Console.WriteLine(Encoding.UTF8.GetString(reply));
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarynetwork/Program.fs ask -->
```fsharp no-check reason="the temporary_network SDK test builds and runs it"
let ask (port: int) =
    use scope = Temporary.Open()
    use client = new TcpClient()
    let server = IPEndPoint(IPAddress.Loopback, port)
    match client.Client.TryConnect(server) with
    | false, _ -> Console.WriteLine("no connection")
    | true, _ ->
        client.ReceiveTimeout <- 5000
        let stream = client.GetStream()
        stream.Write(ReadOnlySpan<byte>("hello"B))
        let reply: byte[] = Array.zeroCreate 5
        stream.ReadExactly(Span<byte>(reply))
        Console.WriteLine(Encoding.UTF8.GetString(reply))
```

With the echo server running, call `Ask(7007)` in C# or `ask 7007` in F#.
Each call prints `hello`. The client closes first. Then the temporary scope
reclaims the client, the stream and the reply text. In F# it also reclaims
the byte arrays. Each call opens its own scope, including when several
fibers connect at once.

On macOS, after one warm-up call, 100 more connections to the echo
server left 0 extra bytes on the heap in both languages.

If the server isn't running, `TryConnect` returns `false` and you see
`no connection`. The five-second timeout applies to reads. If the server
stays silent or closes the connection early, `ReadExactly` throws.
See [Handle network errors](handle-network-errors.html) for ways to handle
a timeout or a failed connection.

This example uses synchronous calls. For SDK 0.27.0 or an operation the
checker can't verify, use a [manual object scope](../../memory/arenas/run-dotnet-code-in-an-arena.html#free-the-objects-of-every-round)
and give each concurrent caller its own arena. For a connection with a
time limit, see [Cancel a read or give it a time limit](#cancel-a-read-or-give-it-a-time-limit).

### Why ReadExactly, and not Read?

TCP delivers bytes in the right order, but it doesn't keep your messages together. If one side
writes 100 bytes, the other side may get 40 of them in the first `Read` and the other 60 in the
second. `Read` returns what has arrived, so always look at the number it returns.

`ReadExactly` keeps reading until it has filled the buffer. The client knows that the answer has 5
bytes, so this is the simplest way. When you design a protocol, decide how the receiver knows where
a message ends. For example, send its length first.

`Read` returns 0 when nothing more will come: the other side has closed the connection, or has
finished sending with `client.Client.Shutdown(SocketShutdown.Send)`.

## Try both sides in one program

For a test, let the server and the client run as two fibers of one program. Port 0 asks the system
for any free port, and `LocalEndpoint` tells you which one it chose:

```csharp no-sample
var listener = new TcpListener(IPAddress.Loopback, 0);
listener.Start();
int port = ((IPEndPoint)listener.LocalEndpoint).Port;

Fiber.Spawn(listener, static l =>
{
    using TcpClient connection = l.AcceptTcpClient();
    NetworkStream stream = connection.GetStream();
    Span<byte> buffer = stackalloc byte[512];
    int n;
    while ((n = stream.Read(buffer)) > 0)
        stream.Write(buffer[..n]);
});

Fiber.Spawn(port, static p =>
{
    using var client = new TcpClient();
    client.Connect(IPAddress.Loopback, p);
    NetworkStream stream = client.GetStream();
    stream.Write("hello"u8);
    byte[] reply = new byte[5];
    stream.ReadExactly(reply);
    Console.WriteLine(Encoding.UTF8.GetString(reply));
});

Fiber.Run();
listener.Stop();
```

It prints `hello`. This works only with fibers. Without them, `AcceptTcpClient` would wait for a
client that never gets its turn.

`Write` can wait as well. If you send more than the system can store, `Write` waits until the other
side reads, and the other fibers run in the meantime.

<a id="udp"></a>

## Send single messages with UDP

UDP sends separate messages, called *datagrams*, without a connection. Each one arrives complete or
not at all. It can get lost, and datagrams can arrive in a different order, so use UDP only where
that is acceptable. Here one fiber sends `ping` and the other sends it back:

<!-- sample: samples/Network.cs udp -->
```csharp
// UDP: a datagram there and back, between two fibers.
var udp = new Datagrams
{
    Server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)),
    Client = new UdpClient(),
};
udp.Port = ((IPEndPoint)udp.Server.Client!.LocalEndPoint!).Port;
Fiber.Spawn(udp, static u =>
{
    Span<byte> datagram = stackalloc byte[64];
    int n = u.Server.Receive(datagram, out IPEndPoint from);
    u.Server.Send(datagram.Slice(0, n), from);
});
Fiber.Spawn(udp, static u =>
{
    u.Client.Send("ping"u8, new IPEndPoint(IPAddress.Loopback, u.Port));
    IPEndPoint? from = null;
    byte[] reply = u.Client.Receive(ref from);
    u.Echoed = Same(reply, "ping"u8) && from.Port == u.Port;
});
Fiber.Run();
```

`Datagrams` is a small class in the sample that holds the two `UdpClient`s, the port and the result.
`Same` compares two pieces of bytes.

There are two forms of `Receive`. The one with a buffer writes into it and returns the number of
bytes. The one with only `ref from` returns a new array each time, as in .NET.
Both make a new object for the sender's address. A program that receives many datagrams should use
the form with a buffer, and handle each datagram in an [object
scope](../../memory/arenas/run-dotnet-code-in-an-arena.html#free-the-objects-of-every-round). The
address is then freed too. If the datagram is larger than the buffer, the rest of it is
lost.

<a id="addresses"></a>
<a id="names"></a>

## Addresses and names

`IPAddress` reads and prints IPv4 and IPv6 addresses. `IPEndPoint` is an address with a port:

<!-- sample: samples/Network.cs addresses -->
```csharp
// Addresses parse and print as in .NET; IPv6 prints in its
// shortest form.
IPAddress v4 = IPAddress.Parse("192.168.1.10");
IPAddress v6 = IPAddress.Parse("2001:0db8:0000:0000:0000:0000:0000:0001");
var endpoint = new IPEndPoint(IPAddress.IPv6Loopback, 8080);
// v6 prints as 2001:db8::1, endpoint as [::1]:8080
```

`Parse` throws if the text isn't an address. Use `IPAddress.TryParse` for text that a user typed.
`Parse` accepts four decimal numbers for IPv4. For IPv6 it accepts groups of hexadecimal digits,
`::`, an IPv4 address at the end, and a numeric `%scope`.

For IPv6, use `IPAddress.IPv6Any` and `IPAddress.IPv6Loopback`. `MapToIPv6` and `MapToIPv4` convert
between the two kinds. A listener on `IPv6Any` takes only IPv6 connections. `TcpListener.Create(port)`
makes one that takes both kinds.

`Dns.GetHostAddresses` finds the addresses that belong to a name:

```csharp no-sample
foreach (IPAddress address in Dns.GetHostAddresses("example.com"))
    Console.WriteLine(address);
```

If you only need one lookup, keep the result. If you look up names
repeatedly, the address arrays and the strings you print accumulate in
memory. On a native SDK build newer than 0.27.0, print the addresses in
the same temporary scope as the lookup.

<!-- sample: sdk/test/fixtures/temporarynetwork/Program.cs dns -->
```csharp
static void ShowAddresses(string host)
{
    using var scope = Temporary.Open();
    foreach (var address in Dns.GetHostAddresses(host))
        Console.WriteLine(address.ToString());
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarynetwork/Program.fs dns -->
```fsharp no-check reason="the temporary_network SDK test builds and runs it"
let showAddresses (host: string) =
    use scope = Temporary.Open()
    for address in Dns.GetHostAddresses(host) do
        Console.WriteLine(address.ToString())
```

Try `localhost` to see the addresses of your computer. Read the array
directly. The checker can verify the call to `ToString()` while it knows
the addresses came from the resolver. If you replace an element, it can
no longer tell which implementation of `ToString()` will run.

If the name doesn't exist, it throws. `Dns.TryGetHostAddresses` returns `false` with the reason:
`HostNotFound`, `NoData`, or `TryAgain` for a temporary problem.

A lookup can take seconds. In a fiber, the lookup runs on another thread, so the other fibers go on.

<a id="what-isnt-here"></a>

## Limits

| System | Sockets |
|---|---|
| Linux, macOS, Windows, Android, the iOS simulator | yes |
| WebAssembly | no. The system interface it uses (WASI preview 1) can't open sockets |
| DOS, UEFI, microcontrollers | no |

If you build a program that uses sockets for a system without them, the build fails when it links
the program.

`Socket.Select` and `SocketAsyncEventArgs` aren't available. Use fibers or the async methods.

## How it works

No socket call ever blocks the thread while fibers are running. If a call would have to wait, the
library writes down which socket the fiber is waiting for and switches to the next fiber. When no
fiber can run, `Fiber.Run` asks the system (with `poll`) to wake it up when one of the sockets is
ready, a sleeping fiber's time has come, or a timeout has run out. While fibers are busy, it checks
the sockets after every 64 switches.

An async call goes on the same list. When its socket is ready, `Fiber.Run` finishes the call and
completes the task.

See also the [`Socket`](../../reference/library/socket.html) and
[`IPAddress`](../../reference/library/ipaddress.html) references.

<a id="async-methods"></a>

## Use sockets with async and await

Every socket call that can wait also has an async form, as in .NET. This part shows an echo server
written with `async` and `await`, how to stop it, and how to cancel a call.

The first part of this page does the same work with *fibers*, small threads that the program switches itself. Both ways serve many clients on one thread, and you can mix them. Which one
should you choose?

- **Async** needs less memory. A waiting connection costs a few hundred bytes. Choose it for
  thousands of connections, or if your code is async already.
- **Fibers** let you write ordinary code without `await`, but each one needs a stack of its own.

On Windows, zero's sockets require [Windows 10 version 2004 or later](../../platforms/targets.html#windows-x64-and-arm64)
to detect refused connections reliably.

### An async echo server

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
server that runs for months, use the [server with fibers](#a-server), which leaves about
200 bytes, or the [HTTP server package](serve-http.html). [Keep an async loop from using more
memory](../concurrency/async-memory.html) explains what else you can do.

<a id="stop-an-accept-loop"></a>

### Stop the server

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

### Cancel a read, or give it a time limit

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
`OperationCanceledException`. [Catch it](../../errors/recover-from-errors.html) as in .NET. Here it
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

The handler needs an SDK newer than 0.27.0. In older ones, [`catch` and `finally` never run](../../errors/without-catch-blocks.html).

#### Connect again and again, with a time limit

In native Zero, the timer, task and any exception from the async example
stay in memory after each attempt. A [temporary scope](../../memory/temporary/temporary-scopes.html)
can't stay open across an `await`.

If you only need to find out whether a server answers, SDK builds newer
than 0.27.0 let you give `Socket.TryConnect` a time limit in milliseconds.
It waits for the socket without creating a timer or a task. In a fiber,
other fibers can run while it waits. Outside a fiber, it waits on the
calling thread.

<!-- sample: sdk/test/fixtures/temporarynetwork/Program.cs deadline -->
```csharp
static SocketError ConnectWithin(IPAddress address, int port, int milliseconds)
{
    using var scope = Temporary.Open();
    using var socket = new Socket(address.AddressFamily,
        SocketType.Stream, ProtocolType.Tcp);
    var server = new IPEndPoint(address, port);
    socket.TryConnect(server, milliseconds, out SocketError error);
    return error;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarynetwork/Program.fs deadline -->
```fsharp no-check reason="the temporary_network SDK test builds and runs it"
let connectWithin (address: IPAddress) (port: int) (milliseconds: int) =
    use scope = Temporary.Open()
    use socket = new Socket(address.AddressFamily,
                            SocketType.Stream, ProtocolType.Tcp)
    let server = IPEndPoint(address, port)
    let _, error = socket.TryConnect(server, milliseconds)
    error
```

For a 200 ms limit, call `ConnectWithin(address, 80, 200)` in C# or
`connectWithin address 80 200` in F#. Pass an `IPAddress` and a port
from 0 to 65535. The socket uses the address's family, IPv4 or IPv6.

- `SocketError.Success` means the TCP connection opened.
- `SocketError.TimedOut` means the wait ran out. The system might still
  be connecting, so close the socket before trying again.
- Other errors, such as `SocketError.ConnectionRefused`, tell you why
  the attempt failed.

The function closes the socket even on success. Only the error code
leaves the scope. To exchange data, do it inside the scope before the
socket closes.

A limit of zero returns `TimedOut` without starting a connection. A
value below -1 returns `InvalidArgument`. Use -1 or the
[overload without a limit](#connect-again-and-again)
to wait until the system finishes the attempt.

[Use async and await](../concurrency/use-async-and-await.html) explains tasks, cancellation and
`Catch.RunAsync`.

### The async methods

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

### What happens when a socket is closed

If you close a socket while a call is waiting on it, the call ends:

| What is waiting | What happens |
|---|---|
| a call on a `NetworkStream` | it returns 0, and `Error` is `OperationAborted` |
| a call on a `Socket`, `TcpListener` or `UdpClient` | its task fails with a `SocketException` (`OperationAborted`), as in .NET |

### What's different from .NET

| | Here | .NET |
|---|---|---|
| a second `ReceiveAsync` on a socket while one is waiting | ends the program. A socket can have one receive and one send at a time | waits for its turn |
| an error on a `NetworkStream` | `ReadAsync` returns 0 and sets `Error` | throws an `IOException` |
| a canceled `Dns.GetHostAddressesAsync` | the task is canceled at once. The lookup itself goes on in the background until it ends | |

### What it costs

A call that can finish immediately creates no task. For calls that must wait, each socket reuses one
task for receiving and one for sending. So a loop of `ReadAsync` and `WriteAsync` creates no new
objects once it is running.

See also: [Handle network errors](handle-network-errors.html).

<a id="timeouts"></a>
<a id="when-something-goes-wrong"></a>

## See also

- [Handle network errors](handle-network-errors.html): set timeouts, and survive broken
  connections.
- [Connect with TLS](use-https.html): encrypt a connection and check who the server is.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `sdk/test/run.sh temporary_network` runs the temporary scope examples in C# and F#.
- The types live in `lib/Net.cs`, `lib/Sockets.cs` and `lib/SocketsAsync.cs`.
- `samples/Network.cs` tests all of this over loopback, with 20 clients at once and 2 MB on one
  connection. Run it with `./run.sh Network`.
- The library calls the C library's socket functions with Linux's numbers and struct layouts.
  macOS's differ, and `lib/Sockets.cs` knows both. On Windows, `win/runtime.c` answers the
  same calls through Winsock.
