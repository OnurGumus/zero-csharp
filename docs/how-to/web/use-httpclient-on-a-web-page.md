---
title: Use HttpClient on a web page
index: 4
---

# Use HttpClient on a web page

C# and F# code can run inside a web page, as [WebAssembly](build-for-webassembly.html). Such code often needs data from
the server. This page shows how to get it with the same `HttpClient` as in a native program. At the end you have a small page
that asks its server for a text and prints it.

## Make the project

The project needs three things: `wasm` as the [target](../../concepts/glossary.html#target), the setting that makes a module for
a page, and the HTTP package. You need SDK 0.23.0 or later. This is the whole file `Page.csproj`:

```xml
<Project Sdk="ZeroCSharp.Sdk/0.27.0">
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

The program asks for the file `message.txt`:

```csharp no-sample
using System;
using System.Net.Http;

using var client = new HttpClient();
using var request =
    new HttpRequestMessage(HttpMethod.Get, "/message.txt");
if (client.TrySend(request, out var reply, out string error))
    Console.WriteLine(reply.Content.ReadAsString());
else
    Console.WriteLine(error);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
open System
open System.Net.Http

let client = new HttpClient()
let request = new HttpRequestMessage(HttpMethod.Get, "/message.txt")
match client.TrySend(request) with
| true, reply, _ -> Console.WriteLine(reply.Content.ReadAsString())
| false, _, error -> Console.WriteLine(error)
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

<a id="webassembly-pages"></a>

## What is different on a page

`HttpClient` uses the browser's `fetch` there, so the rules of the browser apply:

- **The browser must have [JSPI](../../concepts/glossary.html#jspi).** With this feature, your code can wait for the answer while the
  page goes on working. Without it, loading the module fails with
  `ZeroCSharp.Http requires WebAssembly JavaScript Promise Integration (JSPI).`
- **Requests run one after another.** While one request waits, no other code of the module runs. The page itself still reacts.
- **Requests to another server** work only if that server allows them. This is the browser's CORS rule, as for JavaScript.
- **You can't see why a request failed.** The browser tells the program only that it did.
- **The whole answer is loaded first**, also with `GetStreamAsync`. So it saves no memory, and the events of a
  [feed](../network/read-server-sent-events.html) come only when the server has ended it.
- **Cookies and compression** are handled by the browser. Leave `UseCookies` and `AutomaticDecompression` as they are.
- `Timeout` is for the whole request. In builds newer than SDK 0.27.0 you can pass a `CancellationToken`. It is checked only before
  the request starts.
- **Redirects** aren't followed in SDK 0.27.0 and earlier. The request fails, so `TrySend` returns `false`. In newer builds the
  browser follows them, at most 20 in a row. With `AllowAutoRedirect = false` you get the old behaviour.

`ClientWebSocket` doesn't work on a page. A WebAssembly program that runs outside a browser, a
[WASI](../../concepts/glossary.html#wasi) program, can't send requests at all.

See also: [Send HTTP requests](../network/use-httpclient.html), and [Build a full-stack todo list](todomvc.html), an example with a page
and a server.

## In the zero-csharp repository

This section is for people working on zero-csharp itself. The JavaScript is in `sdk/ZeroCSharp.Http/zero-http.js`.
