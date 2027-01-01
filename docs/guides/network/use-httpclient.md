---
title: Send HTTP requests
index: 5
---

# Send HTTP requests

A shop app might look up hundreds of items during the day. With `HttpClient` it
can reuse one connection and free each answer as soon as it has read the price
or name. The examples below also handle missing items, malformed JSON and a
server that can't be reached.

## Add the package

The HTTP package is available from SDK 0.23.0. The checked temporary scopes
shown here need a **native SDK build newer than 0.27.0**. With 0.27.0, see
[Use an arena](#use-an-arena).

Add the package inside `<Project>` in your project file.

```xml
<ItemGroup Condition="'$(ZeroTarget)' != 'dotnet'">
  <PackageReference Include="ZeroCSharp.Http" Version="$(ZeroSdkVersion)" />
</ItemGroup>
```

[Optional libraries](../packages/optional-libraries.html#add-a-package) explains the two parts with `$`. If you build your project as
a .NET program too, nothing else is needed there, because .NET has its own `HttpClient`.

## Fetch a page

**Reuse one client.** It keeps connections open for later requests to the same
server. Import `System` and `System.Net.Http`. In the function that owns the
loop, write `using var client = new HttpClient();` in C# or
`use client = new HttpClient()` in F#. Put that line before the loop so the
client is disposed after the last request.

In a native Zero program, open a [temporary scope](../../memory/temporary/temporary-scopes.html)
for each request. Read and print the page before the function returns. That frees
the response and its text while the client stays ready for the next request.

<!-- sample: sdk/test/fixtures/temporaryhttpdocs/Program.cs page -->
```csharp
static void ShowPage(HttpClient client, string url)
{
    using var scope = Temporary.Open();
    string page = client.GetString(url);
    Console.WriteLine(page);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryhttpdocs/Program.fs page -->
```fsharp no-check reason="the temporary_http_docs SDK test builds and runs it"
let showPage (client: HttpClient) (url: string) =
    use scope = Temporary.Open()
    let page = client.GetString(url)
    Console.WriteLine(page)
```

Pass a string or a `Uri`. To send several requests to one server, set
`client.BaseAddress` to an absolute `Uri` before the first request. With
`https://example.com/api/` as the base, `items` goes to `/api/items`.
With `https://example.com/api` as the base, `items` replaces the last
component and goes to `/items`. A leading slash always starts at the server
root. The resolved address is available on `HttpRequestMessage.RequestUri`.
The function prints the whole page. If the server is down or returns a status
such as 404, `GetString` throws. Use [`TrySend`](#handle-a-server-that-cant-be-reached)
when you want to keep going.

For example, call `ShowPage(client, "https://example.com/");` in C# or
`showPage client "https://example.com/"` in F#. On .NET, use
`GetStringAsync` with `await` in C# or `let!` in an F# task.

<a id="http-and-https"></a>

## Handle a server that can't be reached

A 404 is a reply from the server. A refused connection gives you no reply at all.
The native Zero method `TrySend` waits for a reply and returns `false` if there
is none. When it returns `true`, check the status before using the body.

<!-- sample: sdk/test/fixtures/temporaryhttpdocs/Program.cs try -->
```csharp
static void ShowReply(HttpClient client, string url)
{
    using var scope = Temporary.Open();
    using var request = new HttpRequestMessage(HttpMethod.Get, url);
    if (!client.TrySend(request, out var reply, out string error))
        Console.WriteLine(error);
    else if (reply.IsSuccessStatusCode)
        Console.WriteLine(reply.Content.ReadAsString());
    else
        Console.WriteLine((int)reply.StatusCode);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryhttpdocs/Program.fs try -->
```fsharp no-check reason="the temporary_http_docs SDK test builds and runs it"
let showReply (client: HttpClient) (url: string) =
    use scope = Temporary.Open()
    use request = new HttpRequestMessage(HttpMethod.Get, url)
    match client.TrySend(request) with
    | true, reply, _ when reply.IsSuccessStatusCode ->
        Console.WriteLine(reply.Content.ReadAsString())
    | true, reply, _ -> Console.WriteLine(int reply.StatusCode)
    | false, _, error -> Console.WriteLine(error)
```

| What happened | What the function prints |
|---|---|
| The server answered with a status from 200 to 299 | The text of the answer |
| The server returned an error | The status number, such as `404` |
| There was no answer | The reason, such as `SocketException: connection refused` |

The scope closes on all three paths. `TrySend` handles a failed connection without a `catch` or an `await`.
It is specific to Zero.

### With await

To let other work run while you wait, use a
[temporary async handler](../../memory/temporary/temporary-async.html). A `Temporary.Open()`
scope can't stay open across an `await`. The handler gives each call storage
that lasts across the wait and frees it when the call finishes.

Here the client and the page address are set once. In C# put `Client` and `Page`
in `static readonly` fields and import `System.Threading.Tasks`. In F# use
module values `client` and `page`. Use `new HttpClient()` and a fixed URL
such as `"https://example.com/"`. Dispose the client after the last call.
The handler takes an integer for the request number. This example asks for
the same page every time.

<!-- sample: sdk/test/fixtures/temporaryhttpdocs/Program.cs async -->
```csharp
static async Task<int> Status(int id)
{
    var reply = await Client.GetAsync(Page);
    return (int)reply.StatusCode;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryhttpdocs/Program.fs async -->
```fsharp no-check reason="the temporary_http_docs SDK test builds and runs it"
let status (id: int) = task {
    let! (reply: HttpResponseMessage) = client.GetAsync(page)
    return int reply.StatusCode
}
```

Make the handler once. Await each result exactly once before starting the
next request. This counts how many of 100 replies had status 200.

<!-- sample: sdk/test/fixtures/temporaryhttpdocs/Program.cs handler -->
```csharp
var check = new Temporary.AsyncHandler(Status);
int ok = 0;
for (int i = 0; i < 100; i++)
    if (await check.RunAsync(i) == 200) ok++;
Console.WriteLine(ok);
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryhttpdocs/Program.fs handler -->
```fsharp no-check reason="the temporary_http_docs SDK test builds and runs it"
let poll (check: Temporary.AsyncHandler) = task {
    let mutable ok = 0
    for i in 0 .. 99 do
        let! code = check.RunAsync(i)
        if code = 200 then ok <- ok + 1
    return ok
}

let check = Temporary.AsyncHandler(fun id -> status id)
```

<div class="lang-text" data-lang="fsharp">

At the entry point you can wait for the whole batch and print the count.

<!-- sample: sdk/test/fixtures/temporaryhttpdocs/Program.fs poll -->
```fsharp no-check reason="the temporary_http_docs SDK test builds and runs it"
Console.WriteLine((poll check).Result)
```

Keep the loop to the handler and the counters. Printing inside it can make the
compiler allocate a continuation on every pass. The SDK warns about that with
[`ZERO037`](../../memory/temporary/temporary-async.html#check-the-loop-that-calls-the-handler).

</div>

`GetAsync` returns a response for a 404. `GetStringAsync` and `GetByteArrayAsync`
throw an `HttpRequestException` for a 404. All three can throw if the connection
fails. An exception from the handler reaches the caller when it awaits the
result. Handle it [outside the handler](../../errors/recover-from-errors.html)
with `try` and `catch` in C# or `try ... with` in an F# task. For frequent
connection failures, the synchronous `TrySend` example above also frees the
error text with each request.

## Read JSON

<a id="read-json-again-and-again"></a>

Suppose the shop at `http://127.0.0.1:5080/items/7` returns
`{"id":7,"name":"Tea"}`. Import `System.Text.Json`. Read the name in the same
scope as the reply, so the document and all its strings go away together.

<!-- sample: sdk/test/fixtures/temporaryhttpdocs/Program.cs json -->
```csharp
static void PrintName(HttpClient client, string url)
{
    using var scope = Temporary.Open();
    using var request = new HttpRequestMessage(HttpMethod.Get, url);
    if (!client.TrySend(request, out var reply, out _) ||
        !reply.IsSuccessStatusCode ||
        !TryPrintName(reply.Content.ReadAsString()))
        Console.WriteLine("not found");
}

static bool TryPrintName(string json)
{
    return Catch.Run(() =>
    {
        var item = JsonDocument.Parse(json);
        string name = item.RootElement.GetProperty("name").GetString();
        item.Dispose();
        Console.WriteLine(name ?? "not found");
    }) == null;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryhttpdocs/Program.fs json -->
```fsharp no-check reason="the temporary_http_docs SDK test builds and runs it"
let tryPrintName (json: string) =
    let error = Catch.Run(Action(fun () ->
        let item = JsonDocument.Parse(json)
        let name = item.RootElement.GetProperty("name").GetString()
        item.Dispose()
        Console.WriteLine(if isNull name then "not found" else name)))
    match error with null -> true | _ -> false

let printName (client: HttpClient) (url: string) =
    use scope = Temporary.Open()
    use request = new HttpRequestMessage(HttpMethod.Get, url)
    match client.TrySend(request) with
    | true, reply, _ when reply.IsSuccessStatusCode &&
                          tryPrintName (reply.Content.ReadAsString()) -> ()
    | _ -> Console.WriteLine("not found")
```

The function prints the name of item 7.

```text
Tea
```

If the connection fails or the server returns a 404, the function prints
`not found`. A proxy might also return a login page with status 200.
`Catch.Run` handles errors from parsing that page or reading a missing property.
The helper creates its callback after the scope opens. The SDK checks that
the callback keeps no temporary references after the scope closes. Use the
exception inside the scope, even if you only need to check whether it is null.

To read a class of your own, see [Serialize JSON](../formats/serialize-json.html).
The .NET methods `GetFromJsonAsync` and `PostAsJsonAsync` aren't in this package.

## Send data with a POST request

<a id="send-data-again-and-again"></a>

Import `System.Text` for `Encoding.UTF8`. Set the request body with
`StringContent`. Its last argument tells the server what kind of text to expect.
Print the reply inside the scope and return just the status number. Zero means
there was no reply.

<!-- sample: sdk/test/fixtures/temporaryhttpdocs/Program.cs post -->
```csharp
static int AddItem(HttpClient client, string url, string json)
{
    using var scope = Temporary.Open();
    using var request = new HttpRequestMessage(HttpMethod.Post, url);
    request.Content = new StringContent(
        json, Encoding.UTF8, "application/json");
    if (!client.TrySend(request, out var reply, out _)) return 0;
    Console.WriteLine(reply.Content.ReadAsString());
    return (int)reply.StatusCode;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryhttpdocs/Program.fs post -->
```fsharp no-check reason="the temporary_http_docs SDK test builds and runs it"
let addItem (client: HttpClient) (url: string) (json: string) =
    use scope = Temporary.Open()
    use request = new HttpRequestMessage(HttpMethod.Post, url)
    request.Content <-
        new StringContent(json, Encoding.UTF8, "application/json")
    match client.TrySend(request) with
    | true, reply, _ ->
        Console.WriteLine(reply.Content.ReadAsString())
        int reply.StatusCode
    | _ -> 0
```

Given the address `http://127.0.0.1:5080/items` and the text `{"name":"Milk"}`,
the test server returns status 200 and the function prints the new item's ID.

```text
{"id":8}
```

Use `ByteArrayContent` to send bytes. If you build the body from values that
change each time, build it inside the scope as well.

## Send a header

For a header that belongs to one request, add it to the request's `Headers`
inside the scope. The next request can use a different value on the same client.

<!-- sample: sdk/test/fixtures/temporaryhttpdocs/Program.cs header -->
```csharp
static int WithTag(HttpClient client, string url, string tag)
{
    using var scope = Temporary.Open();
    using var request = new HttpRequestMessage(HttpMethod.Get, url);
    request.Headers.Add("X-Tag", tag);
    if (!client.TrySend(request, out var reply, out _)) return 0;
    return (int)reply.StatusCode;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryhttpdocs/Program.fs header -->
```fsharp no-check reason="the temporary_http_docs SDK test builds and runs it"
let withTag (client: HttpClient) (url: string) (tag: string) =
    use scope = Temporary.Open()
    use request = new HttpRequestMessage(HttpMethod.Get, url)
    request.Headers.Add("X-Tag", tag)
    match client.TrySend(request) with
    | true, reply, _ -> int reply.StatusCode
    | _ -> 0
```

The test server at `/tag` replies with status 200 for `shop` and 400 for other
tags. For a header that belongs on every request to a service, add it to
`client.DefaultRequestHeaders` once before sending the first request, for
example `client.DefaultRequestHeaders.Add("X-Tag", "shop")`. There is no
`Headers.Authorization` property. Use the header name `"Authorization"`.

## Don't wait too long

A request may take 100 seconds by default. Set `Timeout` before the first request to change that:

```csharp no-sample
client.Timeout = TimeSpan.FromSeconds(5);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
client.Timeout <- TimeSpan.FromSeconds(5.0)
```

What the time limit covers depends on your version of the SDK:

| | SDK 0.27.0 and earlier | Builds newer than 0.27.0 |
|---|---|---|
| The limit is for | each wait for the server. A server that sends a little every few seconds can take much longer | the whole request: finding the server, connecting, and reading the answer |
| What you get | `HttpRequestException` with the message `Invalid or incomplete HTTP response.` | `TaskCanceledException` with the message `HTTP request timed out.` |

**In newer builds, a timeout isn't an `HttpRequestException`.** Code that checks only for that type doesn't see it. This is the
same as in .NET.

<div class="lang-text" data-lang="csharp">

Newer builds also let you stop a request yourself. Pass a `CancellationToken`, which is a signal to stop. This one gives the
signal after half a second:

```csharp no-sample
using var stop = new CancellationTokenSource(500);
Exception error = await Catch.RunAsync(async () =>
{
    string page = await client.GetStringAsync(url, stop.Token);
    Console.WriteLine(page);
});
if (error is OperationCanceledException)
    Console.WriteLine("too slow");
```

</div>

<div class="lang-text" data-lang="fsharp">

Newer builds also let you stop a request yourself. Pass a `CancellationToken`, which is a signal to stop. This one gives the
signal after half a second:

```fsharp no-sample no-check reason="run by hand with a build newer than SDK 0.27.0"
let fetch (client: HttpClient) (url: string) = task {
    use stop = new CancellationTokenSource(500)
    try
        let! (page: string) = client.GetStringAsync(url, stop.Token)
        printfn "%s" page
    with :? OperationCanceledException -> printfn "too slow"
}
```

</div>

`CancellationTokenSource` is in `System.Threading`. Stopping a request closes its
connection. This example sets up a timer and a task for one request. For repeated
requests, set `Timeout` on the client once and use the [checked loop](#with-await).

## Requests that you repeat

### Use a temporary scope

In native Zero there is no garbage collector. Disposing the client closes
connections, but doesn't free all the objects made for each reply. Give
each request its own lifetime.

| What you need | Where the request lives |
|---|---|
| A page or a status code | [One synchronous scope per call](#handle-a-server-that-cant-be-reached) |
| A name from a JSON reply | [The same scope as the document and parser callback](#read-json) |
| A POST body or a header | [A fresh request inside the scope](#send-data-with-a-post-request) |
| A redirect address | [Read the reply headers inside the scope](configure-httpclient.html#read-the-location-header) |
| A large file | [Read and close the stream in one synchronous scope](download-large-files.html#download-many-files) |
| A buffered GET across an `await` | [One call to a temporary async handler](#with-await) |

Build changing addresses and bodies inside the scope. A string made in the
calling loop lives as long as that loop's allocator. Keep the client and
fixed addresses outside. You can return a number, such as the status code or
the length of a page. Use a reply, its text and any error inside the scope.

### Use an arena

With SDK 0.27.0, or for operations the checker still refuses, use an
[object scope in an arena](../../memory/arenas/run-dotnet-code-in-an-arena.html).
Keep the client outside, give each concurrent worker its own arena and
close the scope before an `await`. Nothing in the arena may be used after
the scope closes. An object scope can contain a [`try` with a handler](../../errors/recover-from-errors.html#free-the-memory-of-each-try).

For a [download with a timeout on each read](download-large-files.html#keep-the-last-good-copy-and-recover-from-errors),
keep the stream alive for the whole file and free the objects made by each
read in a second arena.

## Common error messages

| Message | What to do |
|---|---|
| `SocketException: connection refused` | The computer was found, but no program listens on that port. Check the port, and that the server runs. |
| `SocketException: host not found` | The name of the server is wrong, or you are offline. |
| `Expected an absolute, escaped HTTP or HTTPS URL.` | Write the whole address, and escape spaces as `%20`. |
| `SslStream: the server refused: handshake_failure` | The server doesn't speak TLS 1.3, the only version that the client supports. |
| `HTTP response exceeds the configured limit.` | The answer is larger than 16 MiB. [Download it in pieces](download-large-files.html), or raise `client.MaxResponseContentBufferSize`. |
| `Invalid or incomplete HTTP response.` | The server closed the connection too early or didn't send valid HTTP. In SDK 0.27.0 and earlier, also a timeout. |

[Handle network errors](handle-network-errors.html) has more about connections that fail.

## What is different from .NET

- The client speaks HTTP/1.1, not HTTP/2 or HTTP/3. For `https://` it uses [TLS 1.3](use-https.html) only.
- Text is always read as UTF-8.
- **SDK 0.27.0 and earlier don't follow redirects.** See [Redirects](configure-httpclient.html#follow-redirects).
- A failed request is never sent again automatically.

This page works on Linux, macOS, Windows and Android. In a browser, `HttpClient` works too, with a few differences. See
[Use HttpClient on a web page](../../platforms/web/use-httpclient-on-a-web-page.html). A
[WASI](../../reference/glossary.html#wasi) program can't send requests.

## Where to go next

- [Change how HttpClient works](configure-httpclient.html): redirects, cookies, compressed answers and connections.
- [Download a large file](download-large-files.html).
- [Read server-sent events](read-server-sent-events.html) and [Connect to a WebSocket](use-websockets.html#connect-to-a-websocket), for
  servers that send news by themselves.
- [Serve an HTTP API](serve-http.html), for the other side.

## In the zero-csharp repository

This section is for people working on zero-csharp itself. The code is in `sdk/ZeroCSharp.Http/`, and
`sdk/test/run.sh optional_libraries` tests it. Run `sdk/test/run.sh temporary_http_docs`
for the C# and F# examples on a local server. It checks the output, status codes and
memory use over 100 synchronous rounds after warm-up. The size checks for HTTP chunks are
[proved](../../errors/prove/library-proofs.html#prove-the-optional-libraries-size-checks) with DotNetProve.
