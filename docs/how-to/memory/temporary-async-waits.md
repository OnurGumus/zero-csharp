---
title: Wait for files, timers and web requests in a handler
index: 3
---

# Wait for files, timers and web requests in a handler

[`Temporary.AsyncHandler`](temporary-async.html) runs one of your async functions, keeps the objects it
makes until it has finished, and then frees them. The function can wait in the middle. This page shows how
it can wait for a file, for a time or for a web server.

**This page needs a build newer than SDK 0.27.0.** Version 0.27.0 has no `Temporary.Delay`, and reports
`ZERO036` for the file calls, the web requests and most calls that work with text.

The rule is the same in all three cases: **await the call directly**, where you make it. Then the build can
see that the work has ended before the handler frees the memory.

<a id="save-an-order-and-print-the-ticket"></a>

## Read and write files

A shop gets orders as text, such as `apple, 3`. For each order, the kitchen needs a file with `APPLE x 3`,
and the cashier wants a message when that file is written. The text `APPLE x 3` is therefore needed before
and after the wait for the file.

This program writes `order.txt` and `ticket.txt` in the current folder, so run it in an empty one:

<!-- sample: sdk/test/fixtures/temporarydocs/SendOrder.cs file -->
```csharp
using System;
using System.Threading.Tasks;

static class Program
{
    static async Task<int> SendOrder(int id)
    {
        string line = await File.ReadAllTextAsync("order.txt");
        string[] fields = line.Trim().Split(',');
        if (fields.Length != 2)
            return 0;

        string label = fields[0].ToUpper() + " x " + fields[1].Trim();
        await File.WriteAllTextAsync("ticket.txt", label);
        Console.WriteLine($"Sent order {id}: {label}");
        return 1;
    }

    static async Task Main()
    {
        File.WriteAllText("order.txt", "  apple, 3 ");
        var kitchen = new Temporary.AsyncHandler(SendOrder);
        if (await kitchen.RunAsync(7) == 0)
            Console.WriteLine("Expected an item and a quantity.");
    }
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/SendOrder.fs file -->
```fsharp no-check reason="The temporary_docs SDK test builds and runs both programs"
open System

let sendOrder (id: int) = task {
    let! (line: string) = File.ReadAllTextAsync("order.txt")
    let fields = line.Trim().Split(',')
    if fields.Length <> 2 then
        return 0
    else
        let label = fields[0].ToUpper() + " x " + fields[1].Trim()
        do! File.WriteAllTextAsync("ticket.txt", label)
        Console.Write("Sent order ")
        Console.Write(id)
        Console.Write(": ")
        Console.WriteLine(label)
        return 1
}

let run () = task {
    File.WriteAllText("order.txt", "  apple, 3 ")
    let kitchen = Temporary.AsyncHandler(fun id -> sendOrder id)
    let! sent = kitchen.RunAsync(7)
    if sent = 0 then
        Console.WriteLine("Expected an item and a quantity.")
}

(run ()).Wait()
```

```text
Sent order 7: APPLE x 3
```

`ticket.txt` now contains `APPLE x 3`.

The function makes several objects: the text of the file, the array from `Split`, and the strings for the
label. All of them live in the handler's memory, through both waits, and are freed when the function has
returned. Only a number leaves the function: 1 if the ticket was written, and 0 if the order wasn't valid.
That is why the caller, and not the function, prints `Expected an item and a quantity.` To see that, replace
`"  apple, 3 "` with `"apple"` and run it again. The file `ticket.txt` then stays as it was.

The function may change and print text with the [same calls as a temporary
scope](temporary-scopes.html#process-text-inside-a-scope). These are the file calls it can await:

| What you want | Call |
|---|---|
| Read a whole file | `File.ReadAllTextAsync`, `File.ReadAllBytesAsync` |
| Write a whole file | `File.WriteAllTextAsync`, `File.WriteAllBytesAsync` with a byte array |
| Add text to the end of a file | `File.AppendAllTextAsync` |

In F#, use `let!` for the calls that read and `do!` for the calls that write.

Another thread does the reading and writing, and it uses your text or your array until it has finished. So
you can't start a write, do something else, and await it later:

```csharp no-sample
var writing = File.WriteAllTextAsync("ticket.txt", label);
await Task.Yield();
await writing;
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="the build refuses it: ZERO036"
let writing = File.WriteAllTextAsync("ticket.txt", label)
do! Task.Yield()
do! writing
```

```text
error ZERO036: ... cannot verify temporary scope through a file operation
without a direct await, let! or do!. Move it outside the scope or use an
explicit arena.
```

You get the same error when you never await the call.

If you cancel the handler, it still waits for the file operation to finish. The file may therefore be
written although the caller gets an `OperationCanceledException`.

You can also [create the byte array in the handler](../system/read-files-with-async.html#reuse-the-writer)
before calling `WriteAllBytesAsync`.
To read a big file piece by piece, see [Read a large file in
pieces](../system/read-files-with-async.html#read-a-large-file-in-pieces).

<a id="wait-for-a-timer"></a>

## Wait for a time

Use `Temporary.Delay` with a number of milliseconds. This function waits for 10 milliseconds between the two
portions:

```csharp no-sample
static async Task<int> CountAsync(int dish)
{
    var order = new List<int> { dish };
    await Temporary.Delay(10);
    order.Add(dish);
    return order.Count;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="built by hand with a build newer than SDK 0.27.0"
let countAsync (dish: int) = task {
    let order = ResizeArray<int>()
    order.Add(dish)
    do! Temporary.Delay(10)
    order.Add(dish)
    return order.Count
}
```

You can use it in a [child function](temporary-async.html#wait-for-every-child) too.

Why not `Task.Delay`? It starts its timer as soon as you call it. If you then forget to await it, the timer
could try to continue a function whose memory is already gone, so the build refuses `Task.Delay` in a
handler. `Temporary.Delay` starts the timer only when you await it. Without `await`, it does nothing.

- `Temporary.Delay(0)` continues at once. A negative number, also `-1`, throws an
  `ArgumentOutOfRangeException`.
- Canceling the handler doesn't end the wait early. If your program must react to a cancellation quickly,
  wait for a short time.

To give each call a time limit, [check the elapsed time after the delay](../concurrency/cancel-work-and-set-timeouts.html#free-what-a-timeout-leaves-behind).

If the caller must return before the delay ends, see how a
[ZeroScript rule handles a late price](../libraries/call-your-code-from-a-rule.html#keep-the-deadline).
It lets the handler finish and checks whether it is busy before starting another lookup.

### Advance time in a test

Pass a clock to `Temporary.Delay(10, clock)`. Store it outside the handler in a
`static readonly ITimeProvider` field or an F# module binding typed as `ITimeProvider`.
Its `Schedule(int milliseconds)` returns a fresh task that completes successfully
when you advance the clock far enough. Each await schedules once. Zero, discarding
the value and asking for its awaiter schedule nothing.

Prepare the clock and its completion sources outside the request. Native builds run
`Schedule` outside the temporary allocator so the clock can keep its state. Reuse
storage where possible. A callback on another thread must use a
`ThreadCompletionSource` created on the handler's thread. Cancellation waits for
the scheduled task, including in a child. The SDK still refuses manual continuation
registration inside the handler.

<a id="read-a-buffered-http-response"></a>

## Read a web page or its status

Your program asks a web server for something in every round, and needs only the status or the length of the
answer. You need the package `ZeroCSharp.Http`, also in a version newer than 0.27.0.

Make one `HttpClient` before the first round, use it in every round, and dispose it after the last one. It
keeps its connections between the rounds, while each answer is freed with its round. It ignores cookies unless you
[turn them on](../network/configure-httpclient.html). Then it keeps those between the rounds as well.

In a handler, the client must belong to the whole program: a `static readonly` field in C#, or a top-level value in
F#. The address can be a fixed value too, or a string that you make in the function, such as
`"http://localhost:8080/" + name`. It can't come from a static field that can change. The function then looks like
this:

```csharp no-sample
const string Url = "http://localhost:8080/menu.txt";
static readonly HttpClient Client = new HttpClient();

static async Task<int> MenuLength(int id)
{
    string menu = await Client.GetStringAsync(Url);
    return menu.Length;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="needs a newer build than SDK 0.27.0; the fstemporaryhttp fixture makes the same calls"
let url = "http://localhost:8080/menu.txt"
let client = new HttpClient()

let menuLength (id: int) = task {
    let! (menu: string) = client.GetStringAsync(url)
    return menu.Length
}
```

If the server answers with an error such as 404, `GetStringAsync` throws an `HttpRequestException`. If you want to know
only whether the page is there, ask for the response and read its status:

```csharp no-sample
static async Task<int> MenuExists(int id)
{
    var response = await Client.GetAsync(Url);
    if (!response.IsSuccessStatusCode)
        return 0;
    return 1;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="needs a newer build than SDK 0.27.0; the fstemporaryhttp fixture makes the same calls"
let menuExists (id: int) = task {
    let! (response: HttpResponseMessage) = client.GetAsync(url)
    return if response.IsSuccessStatusCode then 1 else 0
}
```

Each of these calls sends a request of its own, so use only one of them for each question.

<div class="lang-text" data-lang="fsharp">

Your program needs a main function marked `[<EntryPoint>]`. Without one, the F# compiler stores the
top-level values in another way, and the build refuses the client with `ZERO036` and the name `get_client`.

</div>

The build accepts `GetAsync`, `GetStringAsync` and `GetByteArrayAsync`, and from the response `StatusCode`
and `IsSuccessStatusCode`. As with files, await each call directly. Otherwise you get `ZERO036` with the
words `an HTTP request without a direct await or let!`.

These calls read the whole answer before they return. If you want to read a long answer piece by piece, you
can't do that in a handler. Use an [object scope](run-dotnet-code-in-an-arena.html), and close it only after
you have disposed the stream.

### Web requests without `await`

In code that may wait without `await`, use an ordinary [temporary scope](temporary-scopes.html) and `Get`,
`GetString` or `GetByteArray`:

```csharp no-sample
static int MenuLength(HttpClient client, string url)
{
    using var scope = Temporary.Open();
    return client.GetString(url).Length;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="built and run by hand with a build newer than SDK 0.27.0"
let menuLength (client: HttpClient) (url: string) =
    use scope = Temporary.Open()
    client.GetString(url).Length
```

Here the client can be an ordinary parameter. If you return the response itself, or store it in a field, the
build stops with `ZERO035`, because the response is freed with the scope.

### Handle a request that fails

`Get` and `GetString` throw if there is no answer. `TrySend` returns `false` instead, with the reason in `error`. The
request, the answer and its text are all freed at the end of the function:

<!-- sample: sdk/test/fixtures/cstemporaryhttp/Program.cs try-send -->
```csharp no-check reason="Built by the temporary_http SDK test with the NuGet packages"
static void ShowMessage(HttpClient client, string url)
{
    using var scope = Temporary.Open();
    using var request = new HttpRequestMessage(HttpMethod.Get, url);
    if (client.TrySend(request, out var reply, out string error))
        Console.WriteLine(reply.Content.ReadAsString());
    else
        Console.WriteLine(error);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fstemporaryhttp/Program.fs try-send -->
```fsharp no-check reason="Built by the temporary_http SDK test with the NuGet packages"
let showMessage (client: HttpClient) (url: string) =
    use scope = Temporary.Open()
    use request = new HttpRequestMessage(HttpMethod.Get, url)
    match client.TrySend(request) with
    | true, reply, _ -> Console.WriteLine(reply.Content.ReadAsString())
    | false, _, error -> Console.WriteLine(error)
```

Make the request inside the scope. The build refuses one from outside, because it could keep something that is freed
here. In the scope you can add headers to the request, give it a `StringContent` or `ByteArrayContent` as its body, and
read the status and the text or bytes of the answer.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The accepted calls are listed in `sdk/ZeroCSharp.Bitcode/TemporaryAsyncCheck.cs` (files and timers) and
`TemporaryHttp.cs`. The tests are `sdk/test/run.sh temporary_files temporary_http temporary_async`.
