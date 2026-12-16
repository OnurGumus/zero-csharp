---
title: Layer application settings
index: 9
---

# Layer application settings

A service needs a default port, a different one on a deployed host and a
way to override it for one run. With `ZeroCSharp.Configuration`, each source
can set just the keys it knows. The last source that sets a key wins.

## Add the package

Use the local feed from `sdk/pack.sh` until the package is released. In a
C# or F# project, add the following reference and import
`Microsoft.Extensions.Configuration`.

```xml
<ItemGroup Condition="'$(ZeroTarget)' != 'dotnet'">
  <PackageReference Include="ZeroCSharp.Configuration" Version="$(ZeroSdkVersion)" />
</ItemGroup>
```

For a [build on .NET](../platforms/build-for-dotnet.html), use Microsoft's
`Microsoft.Extensions.Configuration.Json`, `.EnvironmentVariables`,
`.CommandLine` and `.Binder` packages. To pass .NET streams to
`AddJsonStream`, build with `ZeroDotnetTypes=Net`.

## Choose the order

Put a file called `settings.json` in the working directory.

```json
{
  "Server": { "Port": 2000, "Name": "demo" }
}
```

Here `args` is the argument array passed to the program. The second file is
optional. If it is missing, earlier settings stay in place. DOS and UEFI
cannot distinguish a missing file from other open failures, so any failed
open of an optional file on these targets leaves earlier settings in place.
Once a file opens, malformed JSON fails `Build()` even for an optional file.

<!-- sample: sdk/test/fixtures/configuration/Program.cs configuration -->
```csharp no-check reason="Built by the configuration SDK test with the NuGet package"
var settings = new ConfigurationBuilder()
    .SetBasePath(Directory.GetCurrentDirectory())
    .AddJsonFile("settings.json")
    .AddJsonFile("local.json", optional: true)
    .AddEnvironmentVariables("ZERO_CONFIG_TEST_")
    .AddCommandLine(args)
    .Build();
int port = settings.GetValue<int>("Server:Port", 8080);
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/configurationfs/Program.fs configuration -->
```fsharp no-check reason="Built by the configuration SDK test with the NuGet package"
let settings =
    ConfigurationBuilder()
        .SetBasePath(Directory.GetCurrentDirectory())
        .AddJsonFile("settings.json")
        .AddJsonFile("local.json", optional = true)
        .AddEnvironmentVariables("ZERO_CONFIG_TEST_")
        .AddCommandLine(args)
        .Build()
let port = settings.GetValue<int>("Server:Port", 8080)
```

| Inputs, in addition to the file above | Port | Server name |
|---|---|---|
| None | 2000 | demo |
| `ZERO_CONFIG_TEST_Server__Port=3000` | 3000 | demo |
| The same variable and `--Server:Port=4000` | 4000 | demo |

The environment source strips the prefix and turns double underscores into
colons. It reads the process environment on Linux, macOS, Android and Windows.
It contributes no keys elsewhere. For a program without a filesystem,
`AddInMemoryCollection` accepts key/value pairs and `AddJsonStream` reads a
UTF-8 stream. Keep that stream alive until `Build()` consumes it. The
builder closes it even if reading fails.

## Read the result

Keys ignore case. `settings["Server:Name"]` and
`settings.GetSection("server")["name"]` read the same value in C#.
`GetChildren()` lists the next level down. The highest-priority source
that supplies a child determines the spelling of its key. For example,
adding `SERVER:PORT` after `server:port` gives the path `SERVER:PORT`
during enumeration. An array's children have numeric
keys, so item 2 comes before item 10. For a missing section, `GetSection` returns
a view with a null value and no children. Use `GetRequiredSection` to reject it.

One edge case differs from .NET 11. Zero compares numeric keys without
subtracting them. When a section contains both `-2147483648` and
`2147483647`, zero orders the negative key first. .NET 11 can return the
opposite order. Ordinary JSON array indexes are nonnegative.

A missing or null port gives the fallback 8080. A present value such as
`eight` throws `InvalidOperationException`. Use `GetValue` for strings,
booleans, integers, floating-point numbers, decimals, GUIDs and time spans.

Build once at startup in an [object scope](../../concepts/memory.html)
that lasts through the final read. The result can outlive the builder.
If you register in-memory settings or arguments from another allocator,
the builder copies them at registration. Otherwise it reads them at
`Build()`. Indexer writes through the root or a section copy temporary
strings into the root's allocator when the allocator changes.
There is no file watching, automatic reload or object binding.

Run `sdk/test/run.sh configuration` to check the C# and F# examples and,
with SDK 11 installed, the C# assertions against Microsoft's providers.
