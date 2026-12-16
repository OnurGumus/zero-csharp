---
title: Use the network
index: 1
---

# Use the network

A server has many connections open at once, and most of the time each one is waiting: for the
client to send the next request, or for room to send the answer. In .NET each waiting connection
takes a thread from the pool, or an `async` method. Here there is no thread pool, and a system
thread per connection is heavy.

So each connection gets a [fiber](../../concepts/glossary.html#fiber) instead. A fiber is a
function with a small stack of its own. Many fibers share one system thread and take turns: one
runs until it has to wait, and then the next one runs. A socket call such as `Read` looks like
a blocking call, but inside a fiber it lets the other fibers run while it waits. `Fiber.Spawn`
creates a fiber, and `Fiber.Run` runs the fibers until every one has ended. Socket calls only
let others run while `Fiber.Run` is running; outside a fiber, a call blocks its thread as it
would in .NET. [Run green threads](../concurrency/use-fibers.html) explains fibers in full.

The types are .NET's own: `IPAddress`, `IPEndPoint`, `Dns`, `Socket`, `TcpListener`,
`TcpClient`, `UdpClient` and `NetworkStream`, from `System.Net` and `System.Net.Sockets`. Code
written against them compiles here. Each waiting call also has its `async` twin, which costs no
fiber at all (see [Async methods](#async-methods)), and the two ways mix.

Sockets work on Linux, macOS, Windows, Android and the iOS simulator; [Limits](#limits) has the
rest. This page covers raw TCP and UDP sockets. For an HTTP server, see
[Serve an HTTP API](serve-http.html); for an HTTP client, see
[HTTP and HTTPS](../libraries/optional-libraries.html#http-and-https).

<a id="a-server"></a>

## An echo server and its clients

This program runs a server that sends back whatever each client sends, and a number of
clients that each send 100 bytes and check what comes back. Everything goes over loopback
(127.0.0.1), so it needs no network. The server and the clients share one counter object:

<!-- sample: samples/Network.cs echo-state -->
```csharp
public sealed class Echo
{
    public required TcpListener Listener;
    public int Port;
    public int Clients;     // how many connections the server takes
    public int Served;
    public int Correct;     // clients whose echo came back right
}
```

Each connection's fiber runs `Serve`. It reads what the client sends and writes it back
through a `NetworkStream`, a `Stream` like any other (see
[Use streams](../system/use-streams.html)):

<!-- sample: samples/Network.cs serve -->
```csharp
// Each connection gets a fiber: it reads what the client sends and
// writes it back, until the client shuts its sending down.
static void Serve(TcpClient client)
{
    using NetworkStream stream = client.GetStream();
    Span<byte> buffer = stackalloc byte[512];
    int n;
    while ((n = stream.Read(buffer)) > 0)
        stream.Write(buffer.Slice(0, n));
}
```

`Read` returns 0 when the other end has shut its sending down
(`Shutdown(SocketShutdown.Send)`) or closed the connection. That ends the loop.

The main program starts one fiber that accepts connections, one fiber per client, and then
`Fiber.Run`. In it, `small` is true on machines with small fiber stacks, where the sample
starts 3 clients instead of 20, and `Same` compares two byte spans:

<!-- sample: samples/Network.cs echo -->
```csharp
// A server fiber accepts connections and gives each a fiber; client
// fibers connect, send, and read the echo. Every call that waits
// lets the other fibers run.
var echo = new Echo
{
    Listener = new TcpListener(IPAddress.Loopback, 0), // any free port
    Clients = small ? 3 : 20,
};
echo.Listener.Start();
echo.Port = ((IPEndPoint)echo.Listener.LocalEndpoint).Port;
Fiber.Spawn(echo, static e =>
{
    while (e.Served < e.Clients)
    {
        // A failure (too many sockets open, say) waits and tries
        // again, rather than ending the program.
        if (!e.Listener.TryAcceptTcpClient(out TcpClient? client, out _))
        {
            Fiber.Sleep(10);
            continue;
        }
        e.Served++;
        Fiber.Spawn(client, static c => Serve(c));
    }
});
for (int id = 0; id < echo.Clients; id++)
    Fiber.Spawn((echo, id), static s =>
    {
        using var client = new TcpClient();
        client.Connect(IPAddress.Loopback, s.echo.Port);
        NetworkStream stream = client.GetStream();
        Span<byte> message = stackalloc byte[100];
        message.Fill((byte)s.id);
        stream.Write(message);
        client.Client!.Shutdown(SocketShutdown.Send);
        Span<byte> back = stackalloc byte[100];
        stream.ReadExactly(back);
        if (Same(back, message) && stream.Read(back) == 0)
            s.echo.Correct++;
    });
Fiber.Run();
echo.Listener.Stop();
```

When `Fiber.Run` returns, every fiber has ended: `echo.Served` and `echo.Correct` both equal
`echo.Clients`, so every client got its own 100 bytes back. The sample checks both. All of it
ran on one thread:

```text
             time ->
 accepting   Accept ... waits ... Accept ... waits ... Accept
 client 0        Connect Write Shutdown ReadExactly ... waits ... done
 serving 0                  Read Write Read ... waits ... Read = 0, done
 client 1            Connect Write ... (and so on)

 whenever one fiber waits for its socket, the next one in line runs
```

Things to know about this example:

- **Port 0** lets the system choose a free port; `LocalEndpoint` says which one it chose.
- **`Spawn` takes the fiber's state** (here `echo`, `client` or the tuple `(echo, id)`) and a
  `static` lambda, so the lambda captures nothing.
- **A big `Write` waits too.** A `Write` bigger than the system's buffers waits for the other
  end to read, and the other fibers run meanwhile. The sample also sends 2 MB from one fiber
  while another reads the echo on the same connection.

## Timeouts

A peer that goes silent would keep its reader waiting for ever. `ReadTimeout` and
`WriteTimeout` on a `NetworkStream` set how long, in milliseconds, a call waits.
`ReceiveTimeout` and `SendTimeout` do the same on a `Socket` or `TcpClient`.

<!-- sample: samples/Network.cs timeouts -->
```csharp
// A read that waits longer than ReadTimeout returns 0, with Error
// TimedOut. The connection stays open, and the next read goes on.
var timed = new TcpListener(IPAddress.Loopback, 0);
timed.Start();
using var silent = new TcpClient();
silent.Connect(IPAddress.Loopback, ((IPEndPoint)timed.LocalEndpoint).Port);
using TcpClient other = timed.AcceptTcpClient();
NetworkStream patient = silent.GetStream();
patient.ReadTimeout = 50; // milliseconds
Span<byte> one = stackalloc byte[1];
int got = patient.Read(one);
// got is 0, and patient.Error is SocketError.TimedOut
```

A timed-out `Read` returns 0 and sets `Error`, and leaves the connection as it was: the next
`Read` waits again. In a fiber the other fibers run during the wait; outside one the thread
waits.

| Call that times out | What you get |
|---|---|
| `NetworkStream.Read` | 0, and `Error` is `TimedOut`. The stream stays usable. |
| `NetworkStream.Write` | `Error` is `TimedOut`, and the stream drops every later write (see below). .NET's `Write` throws an `IOException`. |
| `Socket.Receive` / `Send` with `out SocketError` | `TimedOut` in the `out` value. `Send` returns how many bytes went before it gave up. |
| `Socket.Receive` / `Send` without it | a `SocketException`, as in .NET |
| connecting | no timeout of its own, as in .NET: give `ConnectAsync` a `CancellationToken` |

A `Write` that times out part way has sent part of its bytes. The other end couldn't tell
where the next write's bytes begin, so the stream sends nothing more and keeps `Error` at
`TimedOut`.

## When something goes wrong

In a zero program a `throw` ends the program unless a
[`Catch.Run`](../../concepts/glossary.html#catch.run), this library's replacement for
`try`/`catch`, is waiting for it. A server can't let one client's reset end every other
connection. So failures that are part of normal network life come back as values, and nothing
a client does can end a server.

### A broken connection ends only its own stream

When the other end resets the connection, or the socket is closed under it,
`NetworkStream.Read` returns 0, as at the end of the stream, and `Write` drops what it's
given. `NetworkStream.Error` says what happened. The connection's fiber finishes its loop, and
the others carry on. A client that closes rudely looks like this:

<!-- sample: samples/Network.cs reset -->
```csharp
// Closing with LingerOption(true, 0), or with data still unread,
// resets the connection: the other end's Read returns 0, with
// Error ConnectionReset.
var rude = new TcpClient();
rude.Connect(IPAddress.Loopback, f.Port);
rude.GetStream().Write("x"u8);
Span<byte> peek = stackalloc byte[1];
rude.Client!.Receive(peek, SocketFlags.Peek); // the greeting: left unread
rude.Client!.LingerState = new LingerOption(true, 0);
rude.Dispose();
```

| `NetworkStream.Error` | Meaning |
|---|---|
| `Success` | the other end finished normally |
| `ConnectionReset`, `ConnectionAborted` | the connection broke |
| `OperationAborted` | the socket was closed while in use |
| `TimedOut` | a timeout ran out (see [Timeouts](#timeouts)) |

### Methods that return the reason

`TryAcceptTcpClient`, `TryAccept`, `TryConnect` and `Dns.TryGetHostAddresses` return the
reason in place of ending the program. A server that runs out of sockets
(`TooManyOpenSockets`) can wait and try again, as the echo server above does. Here a connect
fails because nothing listens on the port:

<!-- sample: samples/Network.cs refused -->
```csharp
// Outside a fiber a call simply waits. TryConnect says why it
// couldn't connect, rather than ending the program.
var probe = new TcpListener(IPAddress.Loopback, 0);
probe.Start();
int closedPort = ((IPEndPoint)probe.LocalEndpoint).Port;
probe.Stop(); // nothing listens there now
using var socket = new Socket(AddressFamily.InterNetwork,
    SocketType.Stream, ProtocolType.Tcp);
bool connected = socket.TryConnect(
    new IPEndPoint(IPAddress.Loopback, closedPort),
    out SocketError error);
// connected is false, and error is SocketError.ConnectionRefused
```

`Receive` and `Send` with `out SocketError` do the same on a bare `Socket`. A failed `Send`
also returns how many bytes went out before the failure.

### Methods that throw

The methods without a `Try` or `out SocketError` form throw on failure, a `SocketException` as
in .NET. That covers `Connect`, `AcceptTcpClient`, `Dns.GetHostAddresses` and
`IPAddress.Parse`. Use them where a failure is a bug rather than a network event, or inside a
`Catch.Run`. There the throw comes back as a value, and a socket the callback opened and left
open is closed:

<!-- sample: samples/Network.cs catch -->
```csharp
// Connect throws a SocketException where TryConnect returns false.
// Catch.Run gets it back, and closes the socket the callback opened
// and left open.
Socket? attempt = null;
Exception? thrown = Catch.Run(() =>
{
    attempt = new Socket(AddressFamily.InterNetwork,
        SocketType.Stream, ProtocolType.Tcp);
    attempt.Connect(new IPEndPoint(IPAddress.Loopback, closedPort));
});
// thrown is a SocketException, and attempt.Handle is -1
```

### One Catch.Run per connection

Your own code that serves a connection may throw too, on a request it can't make sense of.
Every fiber has a stack of its own, and a `throw` comes back only to a `Catch.Run` on the same
stack. A `Catch.Run` around `Fiber.Run()` is on the main stack, so it catches nothing thrown
inside the fibers:

```text
 Catch.Run(() => Fiber.Run())         Catch.Run inside each fiber

 main stack     fiber's stack         main stack     fiber's stack
 Catch.Run                            Fiber.Run      Catch.Run   <-+
 Fiber.Run      Serve                                Serve         |
                throw  -> nothing                    throw  -------+
                          here: the                  this connection
                          program ends               ends, the rest go on
```

So give each connection's fiber a `Catch.Run` of its own:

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

In the sample, three clients connect to a server that runs `ServeGuarded` for each. The one
that sends `!` sees its connection closed with nothing echoed, and the other two get their
echo. [Recover from errors](../errors/recover-from-errors.html) explains `Catch.Run` in full.

### Closing a socket to give up on it

Closing a socket from another fiber, or another thread, wakes the call waiting on it. That call
fails with `OperationAborted`, or its stream's `Read` returns 0. The waiter never sees another
connection's data, even when the system gives the closed socket's number to a new socket.

### What still ends the program

- A `throw` outside any `Catch.Run`, which ends every fiber with it.
- A bug such as an index out of range.

To survive those, run the program under something that restarts it, such as systemd or a
container's restart policy.

Writing to a connection the other end has closed returns an error. On Unix it doesn't raise
the SIGPIPE signal, which would otherwise end the program.

## UDP

`UdpClient` sends and receives datagrams. `Receive` into a span allocates nothing and says
where the datagram came from. Here one fiber sends `ping` and another sends it back:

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

`Datagrams` holds the two clients, the server's port and whether the reply came back.

- `Receive(ref IPEndPoint)` returns a new array, as in .NET; the span form doesn't allocate.
- A datagram bigger than the buffer is cut to fit.

## Addresses

`IPAddress` parses and prints IPv4 and IPv6 addresses, and `IPEndPoint` pairs an address with
a port:

<!-- sample: samples/Network.cs addresses -->
```csharp
// Addresses parse and print as in .NET; IPv6 prints in its
// shortest form.
IPAddress v4 = IPAddress.Parse("192.168.1.10");
IPAddress v6 = IPAddress.Parse("2001:0db8:0000:0000:0000:0000:0000:0001");
var endpoint = new IPEndPoint(IPAddress.IPv6Loopback, 8080);
// v6 prints as 2001:db8::1, endpoint as [::1]:8080
```

- IPv6 prints in its shortest form (RFC 5952), as .NET's does.
- `Parse` takes four decimal numbers for IPv4. For IPv6 it takes hexadecimal groups, `::`, a
  trailing IPv4 part and a numeric `%scope`.
- Text that isn't an address makes `Parse` end the program, as a `FormatException` would. Use
  `TryParse` on input.
- `IPAddress.Any` and `IPAddress.Loopback` have IPv6 twins (`IPv6Any`, `IPv6Loopback`).
  `MapToIPv6` and `MapToIPv4` convert between the two.

## Names

`Dns.GetHostAddresses("example.com")` asks the system's resolver (`getaddrinfo`) for a host's
addresses. `TryGetHostAddresses` returns the reason (`HostNotFound`, `TryAgain`, `NoData`) in
place of ending the program. `Socket.Connect(host, port)` and `new TcpClient(host, port)` look
the name up and try each address in turn.

A lookup can take seconds, and the system's resolver can't let fibers run by itself. So in a
fiber the lookup runs on a thread of its own, and the fiber sleeps a millisecond at a time,
letting the others run, until the answer comes. Outside a fiber it's a plain call.

## Async methods

Every waiting call has its .NET async twin:

| Type | Async methods |
|---|---|
| `NetworkStream` | `ReadAsync`, `WriteAsync` |
| `Socket` | `ReceiveAsync`, `SendAsync`, `AcceptAsync`, `ConnectAsync`, `ReceiveFromAsync`, `SendToAsync` |
| `TcpListener` | `AcceptTcpClientAsync` |
| `TcpClient` | `ConnectAsync` |
| `UdpClient` | `ReceiveAsync`, `SendAsync` |
| `Dns` | `GetHostAddressesAsync` |

They take `Memory<byte>` where the blocking calls take a span, because an async method can't
keep a span across an `await`. An array converts to one, and `AsMemory` takes a piece of it.
Here is the echo server's `Serve` again, as an async method per connection in place of a
fiber:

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

The sample runs 50 clients against an accept loop that starts a `ServeAsync` for each, and
every echo comes back.

What it costs:

- A call that can finish at once does, with no task made.
- A call that has to wait costs no fiber. A waiting connection costs only its async method's
  state, a few hundred bytes, where a fiber costs a whole stack.
- Each socket reuses one task for its receives and one for its sends. Once a loop of
  `ReadAsync` and `WriteAsync` is going, it allocates nothing; the sample checks that.
- As in .NET, await each `ValueTask` once.

### Cancel and time out

A `CancellationToken` cancels the wait. On a `Socket`, `TcpListener` or `TcpClient`,
canceling cancels the task, as in .NET, and awaiting a canceled task ends the program (see
[Use async and await](../concurrency/use-async-and-await.html)). A server can't afford that
per connection. So `NetworkStream` treats a cancel the way it treats a timeout: `ReadAsync`
returns 0 and `Error` says why. Its `ReadTimeout` and `WriteTimeout` apply to the async calls
too, which .NET's don't:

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

Here `a` is the `NetworkStream` of a connected `TcpClient`, and `Check` records that the
condition holds.

### Stop an accept loop

Closing a socket wakes what waits on it:

| Waiting on | What happens when the socket is closed |
|---|---|
| a `NetworkStream` call | it returns 0, with `Error` `OperationAborted` |
| a `Socket`, `TcpListener` or `UdpClient` task | the task faults with a `SocketException` (`OperationAborted`), as in .NET |

To stop an accept loop without a throw, stop the listener (or cancel its token), and await
the accept as a plain `Task` with `SuppressThrowing`:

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

`pair` is a started `TcpListener`.

### Async differences from .NET

| | Here | .NET |
|---|---|---|
| A second `ReceiveAsync` while one waits | ends the program: a socket takes one receive and one send at a time | queues it |
| A failure on a `Socket` | faults the task with a `SocketException`; awaiting it throws, which ends the program unless a `Catch.RunAsync` around the await is waiting for it | the same, with `try`/`catch` |
| A failure on a `NetworkStream` | `ReadAsync` returns 0 and sets `Error`, as `Read` does | throws an `IOException` |
| A canceled `Dns.GetHostAddressesAsync` | the task is canceled, and the lookup itself carries on in the background on its own thread | |

<a id="what-isnt-here"></a>

## Limits

| System | Sockets |
|---|---|
| Linux, macOS, Windows, Android, the iOS simulator | yes |
| WebAssembly | no: WASI preview 1 can't open sockets |
| DOS, UEFI, microcontrollers | no |

A program that uses sockets on a system without them fails to link.

`Select` and `SocketAsyncEventArgs` aren't here: fibers and the async methods take their
place.

HTTP and TLS are on pages of their own: [Serve an HTTP API](serve-http.html) for a server,
[HTTP and HTTPS](../libraries/optional-libraries.html#http-and-https) for a client, and
[Use HTTPS](use-https.html) for TLS over a `NetworkStream`.

## How it works

Every socket is non-blocking underneath. When a call would wait, the socket and what it waits
for (to read, or to write) go on the fiber, and the fiber parks. An async operation goes on
the same list, in place of a fiber. When no fiber is ready to run, `Fiber.Run` asks the system
(`poll`) to wait until a socket is ready, the earliest sleeping fiber's time comes, or a
timeout runs out. While fibers are busy, it also checks the sockets every 64 switches, without
waiting. When an async operation's socket is ready, `Fiber.Run` finishes the operation and
completes its task.

## Where to go next

- [Run green threads](../concurrency/use-fibers.html) explains fibers.
- [Serve an HTTP API](serve-http.html) shows the HTTP server library.
- The [`Socket`](../../reference/socket.html) and
  [`IPAddress`](../../reference/ipaddress.html) reference list every member.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- The types live in `lib/Net.cs`, `lib/Sockets.cs` and `lib/SocketsAsync.cs`.
- `samples/Network.cs` runs every example on this page over loopback; run it with
  `./run.sh Network`.
- The library calls the C library's socket functions with Linux's numbers and struct layouts.
  macOS's differ, and `lib/Sockets.cs` knows both. On Windows, `win/runtime.c` answers the
  same calls through Winsock.
