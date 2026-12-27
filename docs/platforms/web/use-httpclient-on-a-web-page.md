---
title: Use HttpClient on a web page
index: 4
---

# Use HttpClient on a web page

C# and F# code can run inside a web page, as [WebAssembly](build-for-webassembly.html). Such code often needs data from
the server. This page shows how to get it with the same `HttpClient` as in a native program. At the end you have a small page
that asks its server for a text and prints it.

## Make the project

The project needs three things: `wasm` as the [target](../../reference/glossary.html#target), the setting that makes a module for
a page, and the HTTP package. You need SDK 0.23.0 or later. This is the whole file `Page.csproj`:

```xml
<Project Sdk="ZeroCSharp.Sdk/0.28.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <ZeroTarget>wasm</ZeroTarget>
    <ZeroWasmModule>page</ZeroWasmModule>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="ZeroCSharp.Http" Version="$(ZeroSdkVersion)" />
  </ItemGroup>
</Project>
```

For F#, name it `Page.fsproj` and add `<Compile Include="Program.fs" />` to the `ItemGroup`.

The function `ShowMessage` asks for the file `message.txt` and prints it:

```csharp no-sample
using System;
using System.Net.Http;

static class Program
{
    // Made once, used by every call.
    static readonly HttpClient s_client = new();

    static void ShowMessage()
    {
        using var request =
            new HttpRequestMessage(HttpMethod.Get, "/message.txt");
        if (s_client.TrySend(request, out var reply, out string error))
            Console.WriteLine(reply.Content.ReadAsString());
        else
            Console.WriteLine(error);
    }

    static void Main() => ShowMessage();
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
open System
open System.Net.Http

// Made once, used by every call.
let client = new HttpClient()

let showMessage () =
    use request = new HttpRequestMessage(HttpMethod.Get, "/message.txt")
    match client.TrySend(request) with
    | true, reply, _ -> Console.WriteLine(reply.Content.ReadAsString())
    | false, _, error -> Console.WriteLine(error)

showMessage ()
```

The address can start with `/` here. It then means the server that the page came from. In a native program you need the whole
address.

## Make the page

Make a folder `wwwroot` next to the project file. Put this in `wwwroot/index.html`:

```html
<!DOCTYPE html>
<meta charset="utf-8">
<title>Fetch from Zero</title>
<script type="module">
  import { load } from './zero-dom.js';
  import { http } from './zero-http.js';

  await load('Page.wasm', { http });
</script>
```

A WebAssembly module can't use the network by itself. JavaScript has to give it that ability, and `{ http }` does so. **If you
leave it out, the module can't send requests.** You don't write the two JavaScript files. The build puts them next to the module.

Also make a file `wwwroot/message.txt` with the text `hello from the server`.

## Run it

```bash
dotnet build
python3 -m http.server -d bin/Debug/zero03/wasm
```

The build copies the module, the two JavaScript files and everything from `wwwroot` into one folder. The second command
starts a small web server that comes with Python. Open `http://localhost:8000/` and look at the console of the browser (press F12):

```text
hello from the server
```

`dotnet run` doesn't work for a page. [Make web components](make-web-components.html) shows how to put text into the page
instead of the console.

## Free the memory of each request

The program above sends one request, so it needs nothing more. But suppose that the page calls `ShowMessage` on every click, or
every second. Each call makes a request, a reply and a text, and Zero has no garbage collector that frees them later. They stay in
memory until the page is closed. `using` in C# and `use` in F# don't change that: they close an object, but don't free its memory.
Here, each call leaves about 10.7 KB behind (measured with SDK 0.27.0 in Chrome).

There are two ways to free this memory. Use the first one if your SDK accepts it.

### Use a temporary scope

A [temporary scope](../../memory/temporary/temporary-scopes.html) frees everything that was created in it when the function ends, and the build
checks that nothing is used after that. **It accepts `TrySend` only in builds newer than SDK 0.27.0.** You add one line to the
function:

```csharp no-sample
static void ShowMessage()
{
    using var scope = Temporary.Open();
    using var request =
        new HttpRequestMessage(HttpMethod.Get, "/message.txt");
    if (s_client.TrySend(request, out var reply, out string error))
        Console.WriteLine(reply.Content.ReadAsString());
    else
        Console.WriteLine(error);
}   // the request, the reply and its text are freed here
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with a build newer than SDK 0.27.0"
let showMessage () =
    use scope = Temporary.Open()
    use request = new HttpRequestMessage(HttpMethod.Get, "/message.txt")
    match client.TrySend(request) with
    | true, reply, _ -> Console.WriteLine(reply.Content.ReadAsString())
    | false, _, error -> Console.WriteLine(error)
    // the request, the reply and its text are freed here
```

It prints the same text. In our test in Chrome, hundreds of calls left nothing in memory.

SDK 0.27.0 stops with the error `ZERO036` here. Use an arena then.

### Use an arena

This works with every version, and also when you want to [return the text](#return-the-text). Open an **object scope**: while it is
open, new objects go into an [arena](../../reference/glossary.html#arena), a block of memory that you made before. When the scope
closes, they are all freed together.

```csharp no-sample
using System;
using System.Net.Http;

static class Program
{
    // Made once, used by every call.
    static readonly HttpClient s_client = new();
    static readonly Arena s_requests = Arena.Create(64 * 1024);

    static void ShowMessage()
    {
        Arena.ObjectScope scope;
        // SAFETY: nothing from the request leaves the block.
        unsafe { scope = s_requests.OpenObjectScope(); }
        using (scope)
        {
            using var request =
                new HttpRequestMessage(HttpMethod.Get, "/message.txt");
            if (s_client.TrySend(request, out var reply, out string error))
                Console.WriteLine(reply.Content.ReadAsString());
            else
                Console.WriteLine(error);
        }   // the request, the reply and its text are freed here
    }

    static void Main() => ShowMessage();
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
open System
open System.Net.Http

// Made once, used by every call.
let client = new HttpClient()
let requests = Arena.Create(64un * 1024un)

[<Safety "nothing from the request leaves the function">]
let showMessage () =
    use _ = requests.OpenObjectScope()
    use request = new HttpRequestMessage(HttpMethod.Get, "/message.txt")
    match client.TrySend(request) with
    | true, reply, _ -> Console.WriteLine(reply.Content.ReadAsString())
    | false, _, error -> Console.WriteLine(error)
    // the request, the reply and its text are freed here

showMessage ()
```

A call leaves nothing behind here either. The client and the arena are outside the function, because every call
uses them again. Two calls must never use one arena at the same time. On a page they can't, because the module sends its requests
one after another. In a native program, calls can overlap, so give each thread or task an arena of its own there.

The build can't check that nothing uses the reply after the scope has closed. <span class="lang-text" data-lang="csharp">You promise it
with `unsafe` and the `SAFETY` comment.</span><span class="lang-text" data-lang="fsharp">You promise it with `[<Safety "...">]`.</span>

### Return the text

If the caller needs the text, copy it before the scope closes. `scope.CopyOut` makes a copy outside the arena. This function goes
into the same program:

```csharp no-sample
static string Fetch(string url)
{
    Arena.ObjectScope scope;
    // SAFETY: only the copied string leaves the block.
    unsafe { scope = s_requests.OpenObjectScope(); }
    using (scope)
    {
        using var request =
            new HttpRequestMessage(HttpMethod.Get, url);
        if (!s_client.TrySend(request, out var reply, out _))
            return null;
        return scope.CopyOut(reply.Content.ReadAsString());
    }
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
[<Safety "only the copied string leaves the function">]
let fetch (url: string) =
    use scope = requests.OpenObjectScope()
    use request = new HttpRequestMessage(HttpMethod.Get, url)
    match client.TrySend(request) with
    | true, reply, _ -> scope.CopyOut(reply.Content.ReadAsString())
    | false, _, _ -> null
```

It returns `null` if there was no answer. The copy itself stays in memory, 56 bytes for `hello from the server`. For large texts that you
fetch again and again, use the text inside the scope instead, as `ShowMessage` does.

[Run ordinary .NET code in an arena](../../memory/arenas/run-dotnet-code-in-an-arena.html) explains object scopes from the start.

<a id="webassembly-pages"></a>

## What is different on a page

`HttpClient` uses the browser's `fetch` there, so the rules of the browser apply:

- **The browser must have [JSPI](../../reference/glossary.html#jspi).** With this feature, your code can wait for the answer while the
  page goes on working. Without it, loading the module fails with
  `ZeroCSharp.Http requires WebAssembly JavaScript Promise Integration (JSPI).`
- **Requests run one after another.** While one request waits, no other code of the module runs. The page itself still reacts.
- **Requests to another server** work only if that server allows them. This is the browser's CORS rule, as for JavaScript.
- **You can't see why a request failed.** The browser tells the program only that it did.
- **The whole answer is loaded first**, also with `GetStreamAsync`. So it saves no memory, and the events of a
  [feed](../../guides/network/read-server-sent-events.html) come only when the server has ended it.
- **Cookies and compression** are handled by the browser. Leave `UseCookies` and `AutomaticDecompression` as they are.
- `Timeout` is for the whole request. In builds newer than SDK 0.27.0 you can pass a `CancellationToken`. It is checked only before
  the request starts.
- **Redirects** aren't followed in SDK 0.27.0 and earlier. The request fails, so `TrySend` returns `false`. In newer builds the
  browser follows them, at most 20 in a row. With `AllowAutoRedirect = false` you get the old behaviour.

`ClientWebSocket` doesn't work on a page. A WebAssembly program that runs outside a browser, a
[WASI](../../reference/glossary.html#wasi) program, can't send requests at all.

See also: [Send HTTP requests](../../guides/network/use-httpclient.html), and [Build a full-stack todo list](todomvc.html), an example with a page
and a server.

## In the zero-csharp repository

This section is for people working on zero-csharp itself. The JavaScript is in `sdk/ZeroCSharp.Http/zero-http.js`.
