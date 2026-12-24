---
title: Use network sockets
index: 13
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
    Exception? error = Catch.Run(ref client,
        static (ref TcpClient c) => Echo(c));
    client.Dispose();
    if (error != null)
        Console.WriteLine($"A connection failed: {error.Message}");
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

For the same reason `Catch.Run` gets the client as a value of its own, with `ref client`. With the shorter
`Catch.Run(() => Echo(client))`, the lambda has to remember `client`, and C# makes a new object for that
each time.

The objects that describe a connection, such as the `TcpClient`, still stay in memory: about 200 bytes for
each client, measured on a Mac with SDK 0.27.0. That is 200 MB after a million clients. For a server that
takes that many, use the [HTTP server package](serve-http.html), which frees what a request creates.

### Why the server uses Catch.Run

In a native Zero program an exception that nothing handles ends the whole program, with all its
connections. A `catch` block doesn't help, because it never runs.
[`Catch.Run`](../errors/recover-from-errors.html) takes its place: it runs your code and returns the
exception, or `null`. With one `Catch.Run` in each connection's fiber, a mistake in one connection
ends only that connection.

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

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** The client and the text of the reply stay in memory. [Connect again and again](#connect-again-and-again) shows a function that frees them.

</div>

`"hello"u8` is the text as UTF-8 bytes. The constructor also accepts a name, such as
`"example.com"`: it looks up the addresses and tries them one after the other. A client doesn't need
a fiber. Without one, a call that waits simply stops the program until it can go on.

If the server isn't running, the program ends with `SocketException: connection refused`.

### Connect again and again

A program that asks a server every second should free what each connection creates. Open an
[object scope](../../concepts/glossary.html#object-scope). Everything made in it goes into an
[arena](../../concepts/glossary.html#arena), a block of memory that is freed when the scope closes:

```csharp no-sample
static void Ask(Arena work, int port)
{
    Arena.ObjectScope scope;
    // SAFETY: the reply is printed here, and nobody keeps it.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
    {
        using var client = new TcpClient();
        if (!client.Client.TryConnect(
            new IPEndPoint(IPAddress.Loopback, port), out _))
        {
            Console.WriteLine("no connection");
            return;
        }
        client.ReceiveTimeout = 5000;   // milliseconds
        NetworkStream stream = client.GetStream();
        stream.Write("hello"u8);
        Span<byte> reply = stackalloc byte[5];
        stream.ReadExactly(reply);
        Console.WriteLine(Encoding.UTF8.GetString(reply));
    }   // the client and the text are freed here
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
[<Safety "the reply is printed here, and nobody keeps it">]
let ask (work: Arena) (port: int) =
    arena work {
        use client = new TcpClient()
        let server = IPEndPoint(IPAddress.Loopback, port)
        match client.Client.TryConnect(server) with
        | false, _ -> Console.WriteLine("no connection")
        | true, _ ->
            client.ReceiveTimeout <- 5000   // milliseconds
            let stream = client.GetStream()
            stream.Write(ReadOnlySpan<byte>("hello"B))
            let reply: byte[] = Array.zeroCreate 5
            stream.ReadExactly(Span<byte>(reply))
            Console.WriteLine(Encoding.UTF8.GetString(reply))
    }   // the client, the array and the text are freed here
```

Make the arena once, before the loop:

```csharp no-sample
Arena work = Arena.Create(16 * 1024);
for (int i = 0; i < 3; i++)
    Ask(work, 7007);     // prints hello
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let work = Arena.Create(16un * 1024un)
for _ in 1 .. 3 do
    ask work 7007     // prints hello
```

A call leaves nothing in memory. In a program with fibers or threads, each one that connects needs [an arena of its own](../concurrency/protect-shared-data.html#give-each-thread-its-own-arena),
because the others run while this one waits. `TryConnect` returns `false` if the server isn't running. But `ReadExactly` throws if the server closes the connection too early
or is silent for 5 seconds. If your program should go on then, write a method with a [`Catch.Run`](../errors/recover-from-errors.html) and
call it inside the scope. It must be a method of its own: C# makes the object for a lambda's variables at the start of the
method, and here that would be before the scope opens.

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
scope](../../concepts/glossary.html#object-scope), as [above](#connect-again-and-again). The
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

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** The list of addresses and the texts stay in memory. Look a name up once and keep the address, or call this inside an object scope, as in [Connect again and again](#connect-again-and-again).

</div>

If the name doesn't exist, it throws. `Dns.TryGetHostAddresses` returns `false` with the reason:
`HostNotFound`, `NoData`, or `TryAgain` for a temporary problem.

A lookup can take seconds. In a fiber, the lookup runs on another thread, so the other fibers go on.

<a id="async-methods"></a>
<a id="timeouts"></a>
<a id="when-something-goes-wrong"></a>

## Where to go next

- [Handle network errors](handle-network-errors.html): set timeouts, and survive broken
  connections.
- [Use sockets with async and await](use-async-sockets.html): the same work with `async` methods.
  A waiting connection then needs much less memory.
- [Connect with TLS](use-https.html): encrypt a connection and check who the server is.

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

See also the [`Socket`](../../reference/socket.html) and
[`IPAddress`](../../reference/ipaddress.html) references.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- The types live in `lib/Net.cs`, `lib/Sockets.cs` and `lib/SocketsAsync.cs`.
- `samples/Network.cs` tests all of this over loopback, with 20 clients at once and 2 MB on one
  connection. Run it with `./run.sh Network`.
- The library calls the C library's socket functions with Linux's numbers and struct layouts.
  macOS's differ, and `lib/Sockets.cs` knows both. On Windows, `win/runtime.c` answers the
  same calls through Winsock.
