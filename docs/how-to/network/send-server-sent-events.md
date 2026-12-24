---
title: Send server-sent events
index: 4
---

# Send server-sent events

Use server-sent events when a server should tell a browser about something new, such as progress or
a notification, without the browser asking again and again. The browser opens one request, and the
server keeps it open and sends one event after another. Messages go only from the server to the
browser. If the browser must answer on the same connection, [use a WebSocket](use-websockets.html).

You need the [HTTP server package](serve-http.html), `ZeroCSharp.HttpServer`, 0.26.0 or later.

## Send a countdown

This program sends three events, a second apart. The class `Countdown` makes them:

```csharp no-sample
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

using var app = WebApplication.Create();
app.MapGet("/countdown",
    () => Results.ServerSentEvents(new Countdown(), "tick"));
app.Run(5080);

// Gives the server the texts "3", "2" and "1", a second apart.
sealed class Countdown : IAsyncEnumerable<string>, IAsyncEnumerator<string>
{
    int _next = 4;
    CancellationToken _left;

    // The server calls this once. The token says that the client has left.
    public IAsyncEnumerator<string> GetAsyncEnumerator(
        CancellationToken left = default)
    {
        _left = left;
        return this;
    }

    // The server calls this for each event. False means: no more events.
    public async ValueTask<bool> MoveNextAsync()
    {
        if (_next < 4)
            await Task.Delay(1000, _left);
        _next--;
        return _next > 0;
    }

    public string Current => _next.ToString();

    public ValueTask DisposeAsync() => default;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
open System.Collections.Generic
open System.Threading
open System.Threading.Tasks
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Http

// Gives the server the texts "3", "2" and "1", a second apart.
type Countdown() =
    let mutable next = 4
    let mutable left = CancellationToken.None

    interface IAsyncEnumerable<string> with
        // The server calls this once. The token says that the client has left.
        member this.GetAsyncEnumerator(token) =
            left <- token
            this

    interface IAsyncEnumerator<string> with
        // The server calls this for each event. False means: no more events.
        member _.MoveNextAsync() =
            let step = task {
                if next < 4 then
                    do! Task.Delay(1000, left)
                next <- next - 1
                return next > 0
            }
            ValueTask<bool>(step)

        member _.Current = next.ToString()
        member _.DisposeAsync() = ValueTask()

let app = WebApplication.Create()
app.MapGet("/countdown", fun () ->
    Results.ServerSentEvents(Countdown(), "tick"))
|> ignore
app.Run 5080
```

Watch it with `curl`. `-N` tells `curl` to show each event as soon as it arrives:

```bash
curl -N http://127.0.0.1:5080/countdown
```

```text
event: tick
data: 3

event: tick
data: 2

event: tick
data: 1
```

The server asks for one event at a time. It calls `MoveNextAsync`, waits until that has finished, sends
`Current`, and calls `MoveNextAsync` again. When `MoveNextAsync` returns `false`, nothing more comes and the
server ends the answer. On .NET you would write this as one `async` method with `yield return`. The library
doesn't have that yet, so you write the class yourself.

`"tick"` is the type of the event. You choose the name, and the browser uses it to pick the events
it wants.

### When the client leaves early

Somebody may close the page after the first event. The server then cancels the token that it gave to
`GetAsyncEnumerator`. The `Task.Delay` that is waiting stops, and the request ends.

**Don't make the events in a background task**, for example with `Task.Run` and a `Channel`. When the client
leaves, the server frees all the memory of the request, and it doesn't know about your task. The task then
uses memory that is gone, and the server crashes.
[Keep data between requests](serve-http.html#keep-data-between-requests) explains what belongs to a request.

## Receive the events in a browser

A page from the same server receives them with `EventSource`:

```javascript
const events = new EventSource("/countdown");
events.addEventListener("tick", event => {
    console.log(event.data);
    if (event.data === "1") events.close();
});
```

Close the `EventSource` after the last event. When a connection ends, the browser connects again by
itself and your countdown would start from the beginning.

**What a stream creates is freed when the browser leaves**, and not before. That is the usual rule for a handler: the server
frees its objects at the end of the request. A countdown is short, so it doesn't matter here. In a stream that runs for days,
the text of every event stays in memory until the end. End such a stream after some time, for example every hour, by returning
`false` from `MoveNextAsync`. The browser connects again by itself.

A Zero program can receive events too. See
[Read server-sent events](read-server-sent-events.html).

## Set an ID, or the time before a reconnect

To send more than text, use `SseItem<string>`, from `System.Net.ServerSentEvents`. This route sends one
event with all fields set. The events can also come from a `Channel`, as here. That is safe because
everything is written into the channel before the handler returns:

<!-- sample: sdk/test/fixtures/sse/Program.cs sse -->
```csharp no-check reason="Built by the http_server SDK test with the NuGet packages"
app.MapGet("/events", () =>
{
    var updates = Channel.CreateBounded<SseItem<string>>(1);
    updates.Writer.TryWrite(new SseItem<string>("ready", "progress")
    {
        EventId = "1",
        ReconnectionInterval = TimeSpan.FromSeconds(1)
    });
    updates.Writer.Complete();
    return Results.ServerSentEvents(updates.Reader.ReadAllAsync());
});
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/httpserverfs/Program.fs sse -->
```fsharp no-check reason="Built by the http_server SDK test with the NuGet packages"
app.MapGet("/events", fun () ->
    let updates = Channel.CreateBounded<SseItem<string>>(1)
    let item = SseItem<string>("ready", "progress",
                               EventId = "1",
                               ReconnectionInterval =
                                   Nullable(TimeSpan.FromSeconds(1.0)))
    updates.Writer.TryWrite(item) |> ignore
    updates.Writer.Complete()
    Results.ServerSentEvents(updates.Reader.ReadAllAsync()))
|> ignore
```

The client gets:

```text
event: progress
data: ready
id: 1
retry: 1000
```

- `EventId` lets a browser continue after a lost connection. When it connects again, it sends the
  last ID it saw in the `Last-Event-ID` header. Read it from `ctx.Request.Headers` and send what
  came after. The server itself doesn't store old events.
- `ReconnectionInterval` says how long the browser waits before it connects again.

The data can have several lines. The type and the ID can't contain a line break.

## Send the same event to many browsers

Suppose that every open page should show a new price as soon as you post one. Each browser then needs
a channel of its own. If several requests read from one channel, each event goes to only one of them,
because reading takes it out of the channel.

**Make the channels before the server starts, and not in the handler.** What a handler makes belongs to
its request, and the server frees it when the browser leaves. If you kept such a channel in a list, the
next event would be written into freed memory, and the server would crash.
[Keep data between requests](serve-http.html#keep-data-between-requests) explains this rule.

So this program has a fixed number of *seats*, each with a channel. A browser takes a free seat when it
comes, and gives it back when it leaves:

```csharp no-sample
using System.Collections.Generic;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

const int MaxBrowsers = 32;
using var app = WebApplication.Create();
app.MaxConcurrentRequests = MaxBrowsers + 8;   // 8 for other requests

// Made before the server starts, so they don't belong to a request.
var seats = new Seat[MaxBrowsers];
for (int i = 0; i < seats.Length; i++)
    seats[i] = new Seat();

app.MapGet("/prices",
    () => Results.ServerSentEvents(new Prices(seats), "price"));

app.MapPost("/prices/{price}", ctx =>
{
    int price = int.Parse(ctx.Request.RouteValues["price"]);
    foreach (Seat seat in seats)
        if (seat.Taken)
            seat.Events.Writer.TryWrite(price);
    return Results.NoContent();
});
app.Run(5080);

// Room for one browser. The next one uses it again.
sealed class Seat
{
    public readonly Channel<int> Events = Channel.CreateBounded<int>(16);
    public bool Taken;
}

// The events for one browser. This object belongs to its request.
sealed class Prices(Seat[] seats)
    : IAsyncEnumerable<string>, IAsyncEnumerator<string>
{
    Seat _seat;   // null: no seat was free
    CancellationToken _left;
    int _price;

    // The browser is here: take a free seat, and empty its channel.
    public IAsyncEnumerator<string> GetAsyncEnumerator(
        CancellationToken left = default)
    {
        _left = left;
        foreach (Seat seat in seats)
        {
            if (seat.Taken)
                continue;
            _seat = seat;
            _seat.Taken = true;
            while (_seat.Events.Reader.TryRead(out _)) { }
            break;
        }
        return this;
    }

    public async ValueTask<bool> MoveNextAsync()
    {
        if (_seat == null)
            return false;
        _price = await _seat.Events.Reader.ReadAsync(_left);
        return true;
    }

    public string Current => _price.ToString();

    // The browser has left: free the seat for the next one.
    public ValueTask DisposeAsync()
    {
        if (_seat != null)
            _seat.Taken = false;
        return default;
    }
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
open System.Collections.Generic
open System.Threading
open System.Threading.Channels
open System.Threading.Tasks
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Http

// Room for one browser. The next one uses it again.
type Seat() =
    member val Events = Channel.CreateBounded<int>(16)
    member val Taken = false with get, set

// The events for one browser. This object belongs to its request.
type Prices(seats: Seat[]) =
    let mutable seat: Seat option = None // None: no seat was free
    let mutable left = CancellationToken.None
    let mutable price = 0

    interface IAsyncEnumerable<string> with
        // The browser is here: take a free seat, and empty its channel.
        member this.GetAsyncEnumerator(token) =
            left <- token
            seat <- seats |> Array.tryFind (fun s -> not s.Taken)
            match seat with
            | Some s ->
                s.Taken <- true
                let mutable old = 0
                while s.Events.Reader.TryRead(&old) do
                    ()
            | None -> ()
            this

    interface IAsyncEnumerator<string> with
        member _.MoveNextAsync() =
            let step = task {
                match seat with
                | Some s ->
                    let! next = s.Events.Reader.ReadAsync left
                    price <- next
                    return true
                | None -> return false
            }
            ValueTask<bool>(step)

        member _.Current = price.ToString()

        // The browser has left: free the seat for the next one.
        member _.DisposeAsync() =
            match seat with
            | Some s -> s.Taken <- false
            | None -> ()
            ValueTask()

let maxBrowsers = 32
let app = WebApplication.Create()
app.MaxConcurrentRequests <- maxBrowsers + 8 // 8 for other requests

// Made before the server starts, so they don't belong to a request.
let seats = Array.init maxBrowsers (fun _ -> Seat())

app.MapGet("/prices", fun () ->
    Results.ServerSentEvents(Prices(seats), "price"))
|> ignore

app.MapPost("/prices/{price}", fun ctx ->
    let price = int ctx.Request.RouteValues["price"]
    for seat in seats do
        if seat.Taken then
            seat.Events.Writer.TryWrite price |> ignore
    Results.NoContent())
|> ignore
app.Run 5080
```

Start `curl` in two terminals, and post a price from a third one:

```bash
curl -N http://127.0.0.1:5080/prices
```

```bash
curl -X POST http://127.0.0.1:5080/prices/42
```

Both of the first two show the event:

```text
event: price
data: 42
```

- **Leave room for other requests.** Each open stream counts as one of the `MaxConcurrentRequests` until it
  ends. If browsers could take all of them, the `POST` with the next price would have to wait until a browser
  leaves. So the limit is higher than the number of seats.
- **When no seat is free,** the stream ends at once. `EventSource` tries again by itself after a few seconds.
- **The channels carry numbers.** A number is copied into the channel. A text would still belong to the
  `POST` request, which ends before the browsers have read it.
- **The server calls `DisposeAsync` when the events end**, also if the browser just disappears. That is the
  place to give the seat back.
- **A slow browser misses events.** Each channel has room for 16. When it is full, `TryWrite` returns
  `false`, and this program goes on without waiting.

### When browsers stay for a long time

Each event takes a little memory until its browser leaves: about 230 bytes in C# and 570 in F#, measured on
a Mac with SDK 0.27.0. With one event per second, that is about 20 MB or 50 MB a day for each browser that
stays.

To get the memory back, end the stream now and then. Count the events in `MoveNextAsync`, and return `false`
after, for example, 1,000 of them. `EventSource` then connects again by itself after a few seconds. The
browser misses the events that you send in between.

## When the browser goes away

The server notices when the browser closes the connection, and when you call `app.Stop()`. It then
cancels the token that it gave to `GetAsyncEnumerator`, and calls `DisposeAsync`. Pass the token to
everything that waits, as both programs above do, so that the request can end.

Every open event connection counts as an active request until it ends. By default the server handles
only four of these at once, so a fifth browser waits. Set
[`MaxConcurrentRequests`](configure-the-http-server.html#settings) higher than the number of browsers
you expect. If the streams use up the whole limit, every other request has to wait too.
