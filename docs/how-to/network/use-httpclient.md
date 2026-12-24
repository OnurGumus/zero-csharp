---
title: Send HTTP requests
index: 8
---

# Send HTTP requests

Your program needs something from a web server: a page, some JSON, or the answer to a form. This page shows how to do that
with `HttpClient`, as in .NET. You will send a GET and a POST request, read JSON from the answer, and handle the case
that the server can't be reached.

## Add the package

You need SDK 0.23.0 or later. Add this to your project file, inside `<Project>`:

```xml
<ItemGroup Condition="'$(ZeroTarget)' != 'dotnet'">
  <PackageReference Include="ZeroCSharp.Http" Version="$(ZeroSdkVersion)" />
</ItemGroup>
```

[Optional libraries](../libraries/optional-libraries.html#add-a-package) explains the two parts with `$`. If you build your project as
a .NET program too, nothing else is needed there, because .NET has its own `HttpClient`.

## Fetch a page

```csharp no-sample
using System;
using System.Net.Http;

using var client = new HttpClient();
string page = await client.GetStringAsync("https://example.com/");
Console.WriteLine(page.Substring(0, 15));
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
open System
open System.Net.Http

let client = new HttpClient()
let page = client.GetStringAsync("https://example.com/").Result
printfn "%s" (page.Substring(0, 15))
client.Dispose()
```

```text
<!doctype html>
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** The answer and its text stay in memory. For more than a few requests, see [Requests that you repeat](#requests-that-you-repeat).

</div>

`GetStringAsync` returns the text of the answer. The `await` in C# lets other tasks run until the answer is there. In F#,
`.Result` waits for it at the top level of a program. Inside a `task { }` you would write `let!`.

Write the whole address, with `http://` or `https://`. Characters that aren't allowed in an address, such as a space, must be
written in their escaped form, `%20`.

**Create one client and use it for all requests.** It keeps the connection to the server open for a while, so the next request
to the same server starts faster.

<a id="http-and-https"></a>

## Handle a server that can't be reached

A request can fail in two different ways, and you have to handle both:

- **There is no answer.** The computer is offline, the name is wrong, or the server is down. `GetStringAsync` throws an
  exception then.
- **The answer is an error.** The server replies with a status such as 404 (not found). There is an answer, but not
  the one you wanted.

In a native Zero program a `catch` block never runs. So the package has a method that .NET doesn't have, `TrySend`. It returns
`false` if there is no answer, and puts the reason into `error`. In this example, `url` is the address as a string:

<!-- sample: sdk/test/fixtures/http/Program.cs http -->
```csharp no-check reason="Built by the optional_libraries SDK test with the NuGet packages"
using var client = new HttpClient();
using var request = new HttpRequestMessage(HttpMethod.Get, url);
if (client.TrySend(request, out var reply, out string error))
{
    if (reply.IsSuccessStatusCode)
        Console.WriteLine(reply.Content.ReadAsString());
    else
        Console.WriteLine((int)reply.StatusCode);
}
else
    Console.WriteLine(error);
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/optionalfs/Program.fs http -->
```fsharp no-check reason="Built by the optional_libraries SDK test with the NuGet packages"
use client = new HttpClient()
use request = new HttpRequestMessage(HttpMethod.Get, url)
match client.TrySend(request) with
| true, reply, _ when reply.IsSuccessStatusCode ->
    Console.WriteLine(reply.Content.ReadAsString())
| true, reply, _ -> Console.WriteLine(int reply.StatusCode)
| false, _, error -> Console.WriteLine(error)
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** Put the request in a function with a temporary scope or an arena. [Requests that you repeat](#requests-that-you-repeat) has both versions. Make the client once, outside the function.

</div>

It prints one of these three:

| What happened | What you see |
|---|---|
| the server answered with success (a status from 200 to 299) | the text of the answer |
| the server answered with an error | the number of the status, such as `404` |
| there was no answer | the reason, such as `SocketException: connection refused` |

`TrySend` waits until the answer is there, so it isn't used with `await`.

### With await

The async methods throw an exception of the type `HttpRequestException` if there is no answer.

<div class="lang-text" data-lang="csharp">

`Catch.RunAsync` runs your async code and returns the exception, or `null` if there was none:

```csharp no-sample
Exception error = await Catch.RunAsync(async () =>
{
    string page = await client.GetStringAsync(url);
    Console.WriteLine(page);
});
if (error is HttpRequestException problem)
    Console.WriteLine($"failed: {problem.Message}");
else if (error != null)
    throw error;    // not a network problem: don't hide it
```

</div>

<div class="lang-text" data-lang="fsharp">

Inside a `task { }` you can use `try ... with`, as in .NET:

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let show (url: string) = task {
    try
        let! (page: string) = client.GetStringAsync(url)
        printfn "%s" page
    with
    | :? HttpRequestException as e -> printfn "failed: %s" e.Message
}
```

</div>

`GetStringAsync` and `GetByteArrayAsync` also throw if the status is an error, because they can return only the content. For a
page that doesn't exist, this prints:

```text
failed: Response status code does not indicate success: 404 (Not Found).
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** The tasks, the answer and the exception stay in memory, and no scope can stay open across an `await`. For requests all day, use `TrySend` as in [Requests that you repeat](#requests-that-you-repeat).

</div>

`GetAsync`, `PostAsync`, `PutAsync`, `DeleteAsync` and `SendAsync` return the whole response, so they don't throw for a 404.
Look at `IsSuccessStatusCode` or `StatusCode` there.

## Read JSON

Get the text and give it to `JsonDocument`. This asks a server for one item of a shop, and the server answers
`{"id":7,"name":"Tea"}`. Replace the address with one of your own service:

```csharp no-sample
using System;
using System.Net.Http;
using System.Text.Json;

using var client = new HttpClient();
string json =
    await client.GetStringAsync("http://127.0.0.1:5080/items/7");
using JsonDocument item = JsonDocument.Parse(json);
Console.WriteLine(item.RootElement.GetProperty("name").GetString());
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
open System
open System.Net.Http
open System.Text.Json

let client = new HttpClient()
let json = client.GetStringAsync("http://127.0.0.1:5080/items/7").Result
let item = JsonDocument.Parse(json)
printfn "%s" (item.RootElement.GetProperty("name").GetString())
item.Dispose()
client.Dispose()
```

```text
Tea
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** One such request leaves about 4 KB. [Read JSON again and again](#read-json-again-and-again) shows a function that frees it.

</div>

To turn the text into an object of your own class, see [Serialize JSON](../text/serialize-json.html). The methods
`GetFromJsonAsync` and `PostAsJsonAsync` from .NET aren't in this package.

## Send data with a POST request

`StringContent` holds the text to send. Its last argument tells the server what kind of text it is:

```csharp no-sample
using System;
using System.Net.Http;
using System.Text;

using var client = new HttpClient();
using var content = new StringContent(
    "{\"name\":\"Milk\"}", Encoding.UTF8, "application/json");
using HttpResponseMessage reply =
    await client.PostAsync("http://127.0.0.1:5080/items", content);
Console.WriteLine((int)reply.StatusCode);
string answer = await reply.Content.ReadAsStringAsync();
Console.WriteLine(answer);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
open System
open System.Net.Http
open System.Text

let send = task {
    use client = new HttpClient()
    use content =
        new StringContent("""{"name":"Milk"}""", Encoding.UTF8,
                          "application/json")
    use! (reply: HttpResponseMessage) =
        client.PostAsync("http://127.0.0.1:5080/items", content)
    printfn "%d" (int reply.StatusCode)
    let! (answer: string) = reply.Content.ReadAsStringAsync()
    printfn "%s" answer
}
send.Wait()
```

The server in this test answered with the number of the new item:

```text
200
{"id":8}
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** [Send data again and again](#send-data-again-and-again) shows a function that frees each request.

</div>

For bytes, use `ByteArrayContent`. In the F# version, the types after `use!` and `let!` are needed. Without them, the compiler
reports the error FS0072, because it doesn't know the type when it reaches `reply.StatusCode`.

## Send a header

Some services want a key or a token in a header. If it is the same for each request, set it on the client:

```csharp no-sample
client.DefaultRequestHeaders.Add("X-Api-Key", "secret");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
client.DefaultRequestHeaders.Add("X-Api-Key", "secret")
```

For one request only, make an `HttpRequestMessage` and add the header to it. This also works for a POST: set `Content` too.

```csharp no-sample
using var request = new HttpRequestMessage(
    HttpMethod.Get, "http://127.0.0.1:5080/items/7");
request.Headers.Add("Authorization", "Bearer my-token");
using HttpResponseMessage reply = await client.SendAsync(request);
Console.WriteLine((int)reply.StatusCode);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let ask (client: HttpClient) = task {
    use request =
        new HttpRequestMessage(
            HttpMethod.Get, "http://127.0.0.1:5080/items/7")
    request.Headers.Add("Authorization", "Bearer my-token")
    use! (reply: HttpResponseMessage) = client.SendAsync(request)
    printfn "%d" (int reply.StatusCode)
}
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** For many requests, add the header to the `request` in one of the functions of [Requests that you repeat](#requests-that-you-repeat). A header of the client is set only once and leaves nothing.

</div>

There is no `Headers.Authorization` property. Write the header as text, as above.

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

`CancellationTokenSource` is in `System.Threading`. Stopping a request closes its connection.

## Requests that you repeat

A native Zero program has no garbage collector, so the objects of each request stay in memory until the program ends. For
a few requests this doesn't matter. A program that asks a server every second for weeks needs more and more memory. A
request with a very short answer uses about 3 KB (measured with SDK 0.27.0 on a Mac).

There are two ways to free this memory. Use the first one if your SDK accepts it.

### Use a temporary scope

A [temporary scope](../memory/temporary-scopes.html) frees everything that was created in it when the function ends. The
SDK checks during the build that nothing is used after that. **It accepts `TrySend` only in builds newer than SDK 0.27.0**:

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

You can call this function as often as you like, also from several tasks at the same time, because each call gets memory of
its own. In our test, hundreds of calls left nothing in memory, with an answer and without one.

SDK 0.27.0 stops with the error `ZERO036` here. Use an arena then.

### Use an arena

This works with every version, and for code that the SDK can't check, such as reading JSON. Make the request inside an
**object scope**. While it is open, new objects go into an
[arena](../../concepts/glossary.html#arena), a block of memory that is freed as a whole. This function returns the length of a
page and keeps nothing else:

```csharp no-sample
using System;
using System.Net.Http;

using var client = new HttpClient();
Arena replies = Arena.Create(64 * 1024);
for (int round = 1; round <= 3; round++)
    Console.WriteLine(LengthOf(replies, client,
        "https://example.com/"));
Console.WriteLine($"Arena bytes in use: {replies.Used}");

static int LengthOf(Arena arena, HttpClient client, string url)
{
    Arena.ObjectScope scope;
    // SAFETY: only the length leaves the block.
    unsafe { scope = arena.OpenObjectScope(); }
    using (scope)
    {
        string page = client.GetString(url);
        return page.Length;
    }   // the response and its text are freed here
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
open System
open System.Net.Http

[<Safety "only the length leaves the scope">]
let lengthOf (workspace: Arena) (client: HttpClient) (url: string) =
    arena workspace {
        let page = client.GetString(url)
        return page.Length
    }   // the response and its text are freed here

let client = new HttpClient()
let replies = Arena.Create(64un * 1024un)
for round in 1 .. 3 do
    Console.WriteLine(lengthOf replies client "https://example.com/")
printfn "Arena bytes in use: %d" replies.Used
client.Dispose()
```

```text
577
577
577
Arena bytes in use: 0
```

Create the client outside the scope, as here, because its open connections must live longer. `GetString` is the version of
`GetStringAsync` without `await`. [Run ordinary .NET code in an arena](../memory/run-dotnet-code-in-an-arena.html) explains
object scopes, and how to take a string out of one.

Three rules keep this safe:

- **Calls that use the same arena must run one after another.** While one call waits for its server, other tasks and fibers
  run. If one of them used the same arena, the first call to end would free memory that the other still needs, and the
  program would crash. Give each thread, and each task or fiber that sends requests, [an arena of its own](../concurrency/protect-shared-data.html#give-each-thread-its-own-arena).
- **Nothing made in the scope may be used after it.** A number can leave, and a string only as a copy.
- **An exception must not leave the scope.** `GetString` throws if there is no answer, and what the scope created then stays
  in the arena. `TrySend` doesn't throw. For a call that can throw,
  write a method with a [`Catch.Run`](../errors/recover-from-errors.html) and
  call it inside the scope. It must be a method of its own: C# makes the object for a lambda's variables at the start of the
  method, and here that would be before the scope opens. `ReadName` below shows it.

### Read JSON again and again

This function prints the name of an item. It prints `not found` if there is no such item, no answer, or an answer that isn't
the JSON we expect, such as the login page of a proxy:

```csharp no-sample
static void PrintName(Arena work, HttpClient client, int id)
{
    Arena.ObjectScope scope;
    // SAFETY: the name is printed here, and nobody keeps it.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
        Console.WriteLine(ReadName(client, id) ?? "not found");
}   // the request, the answer and the document are freed here

static string ReadName(HttpClient client, int id)
{
    string name = null;
    Catch.Run(() =>   // the answer may not be the JSON we expect
    {
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"http://127.0.0.1:5080/items/{id}");
        if (!client.TrySend(request, out var reply, out _)
            || !reply.IsSuccessStatusCode)
            return;
        using var item = JsonDocument.Parse(reply.Content.ReadAsString());
        name = item.RootElement.GetProperty("name").GetString();
    });
    return name;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let readName (client: HttpClient) (id: int) =
    let work () =
        let url = "http://127.0.0.1:5080/items/" + id.ToString()
        use request = new HttpRequestMessage(HttpMethod.Get, url)
        match client.TrySend(request) with
        | true, reply, _ when reply.IsSuccessStatusCode ->
            use item = JsonDocument.Parse(reply.Content.ReadAsString())
            item.RootElement.GetProperty("name").GetString()
        | _ -> null
    match Catch.result work with
    | Ok name -> name
    | Error _ -> null   // the answer wasn't the JSON we expect

[<Safety "the name is printed here, and nobody keeps it">]
let printName (work: Arena) (client: HttpClient) (id: int) =
    arena work {
        match readName client id with
        | null -> Console.WriteLine("not found")
        | name -> Console.WriteLine(name)
    }   // the request, the answer and the document are freed here
```

`JsonDocument.Parse` and `GetProperty` throw if the answer is wrong. The `Catch.Run` in `ReadName` handles that, inside the
scope. Create the client and the arena once, before your loop:

```csharp no-sample
var client = new HttpClient();
Arena work = Arena.Create(64 * 1024);
for (int id = 7; id <= 8; id++)
    PrintName(work, client, id);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let client = new HttpClient()
let work = Arena.Create(64un * 1024un)
for id in 7 .. 8 do
    printName work client id
```

If the server has only item 7, this prints:

```text
Tea
not found
```

A call leaves nothing in memory. The function gets the number and builds the address itself, inside the scope. An address built
in the loop would stay in memory after every call.

If the caller needs the name, copy it out of the scope. <span class="lang-text" data-lang="csharp">Let the function return
`scope.CopyOut(ReadName(client, id))`.</span><span class="lang-text" data-lang="fsharp">Write `return readName client id` in
`arena`, which copies it.</span> The copy stays in memory, 28 bytes for `Tea`.

### Send data again and again

This function sends a new item and returns the status, or 0 if there was no answer:

```csharp no-sample
static int AddItem(Arena work, HttpClient client, string url, string json)
{
    Arena.ObjectScope scope;
    // SAFETY: only a number leaves the block.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Content = new StringContent(
            json, Encoding.UTF8, "application/json");
        if (client.TrySend(request, out var reply, out string error))
            return (int)reply.StatusCode;
        Console.WriteLine(error);
        return 0;
    }   // the request and the answer are freed here
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
[<Safety "only a number leaves the scope">]
let addItem (work: Arena) (client: HttpClient) (url: string) (json: string) =
    arena work {
        use request = new HttpRequestMessage(HttpMethod.Post, url)
        request.Content <-
            new StringContent(json, Encoding.UTF8, "application/json")
        match client.TrySend(request) with
        | true, reply, _ -> return int reply.StatusCode
        | false, _, error ->
            Console.WriteLine(error)
            return 0
    }   // the request and the answer are freed here
```

In a build newer than SDK 0.27.0, a temporary scope accepts this request too. Then you need no arena.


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

- Addresses are strings. There are no versions of the methods that take a `Uri`, and there is no `BaseAddress`.
- The client speaks HTTP/1.1, not HTTP/2 or HTTP/3. For `https://` it uses [TLS 1.3](use-https.html) only.
- Text is always read as UTF-8.
- **SDK 0.27.0 and earlier don't follow redirects.** See [Redirects](configure-httpclient.html#follow-redirects).
- A failed request is never sent again automatically.

This page works on Linux, macOS, Windows and Android. In a browser, `HttpClient` works too, with a few differences. See
[Use HttpClient on a web page](../web/use-httpclient-on-a-web-page.html). A
[WASI](../../concepts/glossary.html#wasi) program can't send requests.

## Where to go next

- [Change how HttpClient works](configure-httpclient.html): redirects, cookies, compressed answers and connections.
- [Download a large file](download-large-files.html).
- [Read server-sent events](read-server-sent-events.html) and [Connect to a WebSocket](connect-to-a-websocket.html), for
  servers that send news by themselves.
- [Serve an HTTP API](serve-http.html), for the other side.

## In the zero-csharp repository

This section is for people working on zero-csharp itself. The code is in `sdk/ZeroCSharp.Http/`, and
`sdk/test/run.sh optional_libraries` tests it. The size checks for HTTP chunks are
[proved](../errors/library-proofs.html#prove-the-optional-libraries-size-checks) with DotNetProve.
