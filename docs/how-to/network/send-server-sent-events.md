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

This route sends three events, a second apart:

```csharp no-sample
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

using var app = WebApplication.Create();
app.MapGet("/countdown", () =>
{
    var numbers = Channel.CreateBounded<string>(1);
    _ = Task.Run(async () =>
    {
        for (int i = 3; i > 0; i--)
        {
            await numbers.Writer.WriteAsync(i.ToString());
            await Task.Delay(1000);
        }
        numbers.Writer.Complete();
    });
    return Results.ServerSentEvents(numbers.Reader.ReadAllAsync(), "tick");
});
app.Run(5080);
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

A `Channel` connects the two sides. The task writes texts into it, and the server reads them out and
sends each one as an event. `CreateBounded<string>(1)` makes a channel with room for one text, so
`WriteAsync` waits until the server has taken the previous one. `Complete()` says that nothing more
comes, and the server then ends the answer.

`"tick"` is the type of the event. You choose the name, and the browser uses it to pick the events
it wants.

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

A Zero program can receive events too. See
[Read server-sent events](../libraries/optional-libraries.html#read-server-sent-events).

## Set an ID, or the time before a reconnect

To send more than text, use a channel of `SseItem<string>`, from `System.Net.ServerSentEvents`. This
route sends one event with all fields set:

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

Create one channel for each browser. If several requests read from one channel, each event goes to
only one of them, because reading takes it out of the channel.

Write to every channel when something happens. A text you put in a channel must stay valid until the
server has sent it. This matters if the text comes from another request, because the server
frees a request's data when that request is answered. See
[Keep data between requests](serve-http.html#what-a-request-may-keep).

## When the browser goes away

The server notices when the browser closes the connection, and when you call `app.Stop()`. It then
stops reading from the channel. If you write your own `IAsyncEnumerable` instead of using a
channel, accept its `CancellationToken` and stop when it is canceled.

Every open event connection counts as an active request until it ends. By default the server handles
only four of these at once, so a fifth browser waits. Set
[`MaxConcurrentRequests`](configure-the-http-server.html#settings) to the number of browsers you
expect.
