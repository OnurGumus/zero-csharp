---
title: Optional libraries
index: 1
---

# Optional libraries

Your program needs to call a web service, make a ZIP file or use a database, and the build says that the class
doesn't exist. Those classes aren't part of the SDK. Each of these features is a NuGet package of its own, so that a
program which doesn't need it stays small. This page shows how to add such a package, and lists all of them.

An ordinary .NET package from NuGet doesn't work in a native Zero program, because it needs .NET's own library. The
packages here are made for Zero programs. Where .NET has the same feature, they use the same class names and
namespaces, so you can write the code that you already know.

## Add a package

This example adds HTTP. Without the package, `using System.Net.Http;` in C# or `open System.Net.Http` in F# is an
error. Put this in your `.csproj` or `.fsproj` file, inside `<Project>`:

```xml
<ItemGroup Condition="'$(ZeroTarget)' != 'dotnet'">
  <PackageReference Include="ZeroCSharp.Http" Version="$(ZeroSdkVersion)" />
</ItemGroup>
```

Then use `HttpClient` as in .NET. This is the whole program:

```csharp no-sample
using System;
using System.Net.Http;

using var client = new HttpClient();
string page = await client.GetStringAsync("https://example.com/");
Console.WriteLine($"{page.Length} characters");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
open System
open System.Net.Http

let client = new HttpClient()
let page = client.GetStringAsync("https://example.com/").Result
printfn "%d characters" page.Length
client.Dispose()
```

Start it with `dotnet run`. The number depends on the page. On the day this was written it was:

```text
577 characters
```

If you count characters in many pages, keep the client outside the
loop. In native Zero the answer and its text otherwise stay in memory
after each request. With a native SDK build newer than 0.27.0, make
each synchronous request in a [temporary scope](../../memory/temporary/temporary-scopes.html)
and return only the count.

<!-- sample: sdk/test/fixtures/temporaryhttpdocs/Program.cs length -->
```csharp
static int PageLength(HttpClient client, string url)
{
    using var scope = Temporary.Open();
    return client.GetString(url).Length;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryhttpdocs/Program.fs length -->
```fsharp no-check reason="the temporary_http_docs SDK test builds and runs it"
let pageLength (client: HttpClient) (url: string) =
    use scope = Temporary.Open()
    client.GetString(url).Length
```

The caller can print the count after the scope has freed the page.
For requests with `await`, see [Requests that you repeat](../network/use-httpclient.html#requests-that-you-repeat).

Two parts of the project file need an explanation:

- **`$(ZeroSdkVersion)`** is the version of the SDK that your project uses. The packages are released together with the
  SDK, and the versions must match. With this name they always do, also after you update the SDK.
- **`Condition`** matters only if you also [build the project as a .NET program](../../platforms/build-for-dotnet.html).
  .NET has its own HTTP and compression classes, so the package must be left out there. Four packages
  [need no condition](#one-reference-for-native-and.net).

To add another package, write one more `PackageReference` line in the same `ItemGroup`.

## One reference for native and .NET

These four packages have Microsoft's classes. In a native build they are our own. When you build the project as a .NET
program, each brings Microsoft's package instead. So write the `PackageReference` once, in an `ItemGroup` without a
condition:

| Package | What a .NET build gets |
|---|---|
| `ZeroCSharp.Extensions.Options` (from 0.30.0) | `Microsoft.Extensions.Options.ConfigurationExtensions`, plus the configuration and dependency injection packages below |
| `ZeroCSharp.Configuration` | `Microsoft.Extensions.Configuration.Json`, `.EnvironmentVariables`, `.CommandLine` and `.Binder` |
| `ZeroCSharp.DependencyInjection` | `Microsoft.Extensions.DependencyInjection` |
| `ZeroCSharp.Extensions.Logging` | `Microsoft.Extensions.Logging.Console`, and the two above |
| `ZeroCSharp.MemoryCache` | `Microsoft.Extensions.Caching.Memory` |

Two methods of these packages take .NET's own `Stream` or `Task`: `AddJsonStream` and `GetOrCreateAsync`. A .NET build
that calls one of them needs the property [`ZeroDotnetTypes=Net`](../../reference/glossary.html#zerodotnettypes).

One reference for both needs SDK 0.29.1 or later. With an older one, name both packages, each with a condition:

```xml
<ItemGroup Condition="'$(ZeroTarget)' != 'dotnet'">
  <PackageReference Include="ZeroCSharp.MemoryCache" Version="$(ZeroSdkVersion)" />
</ItemGroup>
<ItemGroup Condition="'$(ZeroTarget)' == 'dotnet'">
  <PackageReference Include="Microsoft.Extensions.Caching.Memory" Version="11.0.0" />
</ItemGroup>
```

<a id="http-and-https"></a>
<a id="keep-cookies-across-requests"></a>
<a id="read-server-sent-events"></a>
<a id="connect-to-a-websocket"></a>
<a id="webassembly-pages"></a>
<a id="compression-and-zip-files"></a>
<a id="cache-values"></a>

## The packages

"From SDK" is the first SDK version for which the package exists.

| What you want to do | Package | From SDK | Guide |
|---|---|---|---|
| Call a web service or download a file | `ZeroCSharp.Http` | 0.23.0 | [Send HTTP requests](../network/use-httpclient.html) |
| Receive events from a server, or talk to it over a WebSocket | `ZeroCSharp.Http` | 0.26.0 | [Read server-sent events](../network/read-server-sent-events.html), [Connect to a WebSocket](../network/use-websockets.html#connect-to-a-websocket) |
| Make a gzip or ZIP file, or read one | `ZeroCSharp.Compression` | 0.23.0 | [Compress data](compress-data.html) |
| Keep a result for some time, so that you don't compute it again | `ZeroCSharp.MemoryCache` | 0.23.0 | [Cache values](cache-values.html) |
| Answer HTTP requests | `ZeroCSharp.HttpServer` | 0.24.0 | [Serve an HTTP API](../network/serve-http.html) |
| Let users sign in | `ZeroCSharp.Authentication` | 0.26.0 | [Protect routes](../network/protect-routes.html#sign-users-in-and-protect-routes) |
| Store records in SQLite | `ZeroCSharp.Data.Sqlite` | 0.25.0 | [Use SQLite or PostgreSQL](databases.html) |
| Store records in PostgreSQL | `ZeroCSharp.Data.PostgreSql` | 0.25.0 | [Use SQLite or PostgreSQL](databases.html) |
| Read settings from a file, the environment and the command line | `ZeroCSharp.Configuration` | 0.26.0 | [Read settings](configuration.html) |
| Let a container create your objects and close them | `ZeroCSharp.DependencyInjection` | 0.28.0 | [Use dependency injection](dependency-injection.html) |
| Give settings to the classes that need them, with `IOptions` | `ZeroCSharp.Extensions.Options` | 0.30.0 | [Give settings to your classes](options.html) |
| Log what each class does, with `ILogger` | `ZeroCSharp.Extensions.Logging` | 0.29.0 | [Log messages](log-messages.html) |
| Write a log that you can search by field | `ZeroCSharp.Logging` | 0.26.0 | [Write structured logs](structured-logging.html) |
| Run a rule that is stored as text | `ZeroCSharp.Script` | 0.25.0 | [Let a script change your program's rules](../zeroscript/run-zeroscript.html) |
| Open a window, draw, and read the keyboard and mouse | `ZeroCSharp.SDL3` | 0.11.0 | [Make a game window](../libraries/make-a-game-window.html) |
| Run a small language model inside the program | `ZeroCSharp.Stories260K` | any version | [Run a language model](../speed/run-a-language-model.html) |

Two more packages are added for you, so you normally don't write them yourself:

- `ZeroCSharp.Data` has the common database classes. Both database packages bring it in.
- `ZeroCSharp.Pipelines` has a part of `System.IO.Pipelines`. Both HTTP packages bring it in. See
  [Stream uploads and responses](../network/stream-http-bodies.html#stream-uploads-and-responses).

## What needs no package

These come with the SDK, or are tools of their own:

| Feature | How to get it |
|---|---|
| Turn objects into [JSON](../formats/serialize-json.html) or [XML](../formats/serialize-xml.html) and back | in the SDK |
| [Print or hash an object](../generated-code/walk-a-type-without-reflection.html) | in the SDK |
| [Find a property by its name](../generated-code/use-reflection.html) | in SDK 0.27.0 or later; you turn it on with the property `ZeroReflection`, and it is experimental |
| Templates for `dotnet new` | install `ZeroCSharp.Templates`, see [Install the SDK](../../get-started/install-with-dotnet.html) |
| [Check whether .NET code will work here](../../from-dotnet/check-compatibility.html) | the .NET tool `ZeroCSharp.Check` |

For features that have no package, see [What to use instead](../../from-dotnet/what-to-use-instead.html).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of the repository. `sdk/pack.sh` puts the SDK
and the libraries in `sdk/feed/`. Use that folder as a NuGet source to try a local build. The code of each package
is in the folder `sdk/` or `libs/` with its name.
