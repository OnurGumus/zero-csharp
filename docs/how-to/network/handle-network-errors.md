---
title: Handle network errors
index: 15
---

# Handle network errors

Networks fail all the time. A computer is switched off, a cable is pulled out, a server is too busy.
This page shows how to notice these problems and keep your program running. It uses the classes from
[Use network sockets](use-the-network.html).

One difference from .NET matters here. In a native Zero program an exception ends the whole program,
unless a `Catch.Run` handles it. A `catch` block never runs. For a server that would be dangerous,
because one client could end the connections of all others. So this library reports the most common
network problems **without an exception**, and you check for them.

<a id="timeouts"></a>

## Don't wait forever

If the other side stops sending, `Read` waits without an end. Set `ReadTimeout`, in milliseconds. In
this example one side connects and the other never sends anything:

<!-- sample: samples/Network.cs timeouts -->
```csharp
// A read that waits longer than ReadTimeout returns 0, with Error
// TimedOut. The connection stays open, and the next read goes on.
var timed = new TcpListener(IPAddress.Loopback, 0);
timed.Start();
Span<byte> one = stackalloc byte[1];
using var silent = new TcpClient();
silent.Connect(IPAddress.Loopback, ((IPEndPoint)timed.LocalEndpoint).Port);
using TcpClient other = timed.AcceptTcpClient();
NetworkStream patient = silent.GetStream();
patient.ReadTimeout = 50; // milliseconds
int got = patient.Read(one);
// got is 0, and patient.Error is SocketError.TimedOut
```

After 50 milliseconds `Read` returns 0. The connection is still open, so you can call `Read` again.

`WriteTimeout` does the same for `Write`. But after a write has timed out, you can't send any more
on this stream. A part of the bytes may have been sent already, and the other side couldn't tell
where the next message begins. The stream therefore ignores all later writes.

This is what each call does when its time runs out:

| Call | Result |
|---|---|
| `NetworkStream.Read` | returns 0, and `Error` is `TimedOut`. You can read again |
| `NetworkStream.Write` | `Error` is `TimedOut`, and later writes are ignored. In .NET it throws an `IOException` |
| `Socket.Receive` or `Send` with `out SocketError` | gives `TimedOut` in the `out` value. `Send` returns how many bytes were sent |
| `Socket.Receive` or `Send` without it | throws a `SocketException`, as in .NET |

On a `Socket` or `TcpClient`, the properties are called `ReceiveTimeout` and `SendTimeout`.

Connecting has no timeout of its own, as in .NET. Use `ConnectAsync` with a `CancellationToken`:
[Cancel a read, or give it a time
limit](use-async-sockets.html#cancel-a-read-or-give-it-a-time-limit) has an example.

<a id="a-broken-connection-ends-only-its-own-stream"></a>

## Find out why a read returned 0

`NetworkStream.Read` returns 0 when the other side has finished sending. It also returns 0 when the
connection is broken. `Error` tells you which it was:

```csharp no-sample
int n = stream.Read(buffer);
if (n == 0 && stream.Error != SocketError.Success)
    Console.WriteLine("The connection broke.");
```

| `stream.Error` | Meaning |
|---|---|
| `Success` | the other side finished normally |
| `ConnectionReset`, `ConnectionAborted` | the connection broke |
| `OperationAborted` | your own program closed the socket during the call |
| `TimedOut` | the time ran out |

`Write` doesn't throw on a broken connection either. It ignores the bytes and sets `Error`. **So
check `Error` after a write if you must know that the data was sent.** Even without an error you
only know that the system has accepted the bytes. To be sure that the other program got them, let it
answer.

This is how a client can break a connection. It closes the socket although there is data it hasn't
read. The server's `Read` then returns 0 with `ConnectionReset`:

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

A `SocketError` prints as a number here, not as a name. Compare it with the names, as above.

<a id="methods-that-return-the-reason"></a>

## Try to connect without an exception

`Socket.TryConnect` returns `false` and gives you the reason. Here nothing listens on the port:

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

For repeated attempts, open a [temporary scope](../memory/temporary-scopes.html)
inside the function that connects. Each call closes the socket, frees
the socket and endpoint objects and returns just the error code. This
needs a native SDK build newer than 0.27.0.

<!-- sample: sdk/test/fixtures/temporarynetwork/Program.cs connect -->
```csharp
static SocketError ConnectOnce(int port)
{
    using var scope = Temporary.Open();
    using var socket = new Socket(AddressFamily.InterNetwork,
        SocketType.Stream, ProtocolType.Tcp);
    var server = new IPEndPoint(IPAddress.Loopback, port);
    socket.TryConnect(server, out SocketError error);
    return error;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarynetwork/Program.fs connect -->
```fsharp no-check reason="the temporary_network SDK test builds and runs it"
let connectOnce (port: int) =
    use scope = Temporary.Open()
    use socket = new Socket(AddressFamily.InterNetwork,
                            SocketType.Stream, ProtocolType.Tcp)
    let server = IPEndPoint(IPAddress.Loopback, port)
    let _, error = socket.TryConnect(server)
    error
```

Pass `closedPort` from the example above to get `SocketError.ConnectionRefused`.
A successful connection returns `SocketError.Success`. This function
checks whether a server accepts a connection and closes it immediately.
To send a message before closing it, see
[Connect again and again](use-the-network.html#connect-again-and-again).

These methods work in the same way:

| Method | Common reason for `false` |
|---|---|
| `Socket.TryConnect` | `ConnectionRefused` |
| `TcpListener.TryAcceptTcpClient`, `Socket.TryAccept` | `TooManyOpenSockets`. Wait a moment and try again |
| `Dns.TryGetHostAddresses` | `HostNotFound` |

`Socket.Receive` and `Send` have forms with `out SocketError`. If `Send` fails, its return value is
the number of bytes that were sent before.

<a id="methods-that-throw"></a>

## Handle a call that throws

Methods without `Try` in their name, such as `Connect`, `AcceptTcpClient`, `Dns.GetHostAddresses`
and `IPAddress.Parse`, throw when they fail. Put the call in a
[`Catch.Run`](../errors/recover-from-errors.html). It runs your code and returns the exception, or
`null` if there was none. It also closes a socket that your code opened and left open:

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

### Free the exception after each attempt

If the call you need throws, create the socket and the callback inside
a temporary scope. Here the caller only needs to know whether the
connection succeeded. This needs a native SDK build newer than 0.27.0.

<!-- sample: sdk/test/fixtures/temporarynetwork/Program.cs catch -->
```csharp
static Exception? Attempt(int port) => Catch.Run(() =>
{
    using var socket = new Socket(AddressFamily.InterNetwork,
        SocketType.Stream, ProtocolType.Tcp);
    socket.Connect(new IPEndPoint(IPAddress.Loopback, port));
});

static bool Connected(int port)
{
    using var scope = Temporary.Open();
    return Attempt(port) == null;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarynetwork/Program.fs catch -->
```fsharp no-check reason="the temporary_network SDK test builds and runs it"
let connected (port: int) =
    use scope = Temporary.Open()
    let error = Catch.Run(Action(fun () ->
        use socket = new Socket(AddressFamily.InterNetwork,
                                SocketType.Stream, ProtocolType.Tcp)
        socket.Connect(IPEndPoint(IPAddress.Loopback, port))))
    match error with null -> true | _ -> false
```

On success, the callback closes the socket. If the connection fails,
`Catch.Run` closes it and returns the exception. The temporary scope
then frees the callback, the socket object and any exception. Only
the boolean leaves the function.

<span class="lang-text" data-lang="csharp">Keep `Attempt` separate.
The compiler can allocate the object that holds `port` at the start of
the method. Calling `Attempt` after `Temporary.Open()` puts that object
inside the scope.</span>

Use `TryConnect` above if you need to distinguish a refusal from other
connection failures.

<a id="one-catch.run-per-connection"></a>
<a id="one-catchrun-per-connection"></a>

## Protect a server from one bad connection

Your own code can throw too, for example when a request makes no sense. In a server with fibers, put
a `Catch.Run` **inside each connection's fiber**. One `Catch.Run` around `Fiber.Run()` isn't enough.
Every fiber has its own stack, the memory where its method calls are kept, and an exception can only
go to a `Catch.Run` on the same stack:

```text
 Catch.Run(() => Fiber.Run())         Catch.Run inside each fiber

 main stack     fiber's stack         main stack     fiber's stack
 Catch.Run                            Fiber.Run      Catch.Run   <-+
 Fiber.Run      Serve                                Serve         |
                throw  -> nothing                    throw  -------+
                          here: the                  this connection
                          program ends               ends, the rest go on
```

This server treats a message that starts with `!` as a mistake:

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

A client that sends `!` sees its connection close. All other clients are still served.

`client.Dispose()` comes after `Catch.Run`, not inside it, because an exception jumps over
everything that is left in the callback, including the end of a `using`.

<div class="lang-text" data-lang="csharp">

This form of `Catch.Run` takes `client` as a `ref` argument, so that the `static` lambda needs no
variables from outside. The simpler `Catch.Run(() => Serve(client))` does the same and creates one
small object.

</div>

## Wake up a call that is waiting

You can close a socket from another fiber or another thread. A call that is waiting on it then ends:
it fails with `OperationAborted`, or `NetworkStream.Read` returns 0. Use this to stop a connection
you no longer want. The waiting call never gets data that belongs to another connection, even if the
system gives the number of the closed socket to a new one.

## What still ends the program

- an exception outside every `Catch.Run`
- a mistake that the library can't report as an exception, such as using memory that was already
  freed

Run a server under something that starts it again, for example systemd, or a container with a
restart policy.

Writing to a connection that the other side has closed doesn't end the program. On Linux and macOS
the system can send a signal called SIGPIPE in that case, and the library turns it off.
