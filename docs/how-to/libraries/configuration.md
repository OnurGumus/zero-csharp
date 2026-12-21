---
title: Layer application settings
index: 9
---

# Layer application settings

A service needs a default port, a different one on the machine it is deployed to, and a way
to override both for one run. Writing that by hand means reading a file, then the
environment, then the arguments, and deciding each time which one wins.

`ZeroCSharp.Configuration` does it with the API of .NET's
`Microsoft.Extensions.Configuration`. Each source sets only the keys it knows, and a source
added later wins over the ones before it:

```text
 settings.json       local.json      environment variable         argument
 Server:Port=2000    (no file)       ..._Server__Port=3000        --Server:Port=4000
        │                │                    │                          │
        └────────────────┴──── later wins ────┴──────────────────────────┘
                                                              Server:Port is 4000
```

<details class="lesson">
<summary>If you remove the command-line argument, which port wins?</summary>

The environment variable still supplies 3000. Remove that too and the
service uses 2000 from the file. A value for `Server:Port` changes only
that setting. `Server:Name` can still come from the original file.

</details>

Use `ZeroCSharp.Configuration` with SDK 0.26.0 or later.

## Read a port from four places

Put a file called `settings.json` in the folder the program runs in:

```json
{
  "Server": { "Port": 2000, "Name": "demo" }
}
```

Then list the sources, least important first. `args` is the array `Main` receives.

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

What `port` and the server's name come out as:

| Besides the file above | Port | Server name |
|---|---|---|
| nothing | 2000 | demo |
| the variable `ZERO_CONFIG_TEST_Server__Port=3000` | 3000 | demo |
| that variable and the argument `--Server:Port=4000` | 4000 | demo |

The name is `demo` every time: no later source mentions it, so the file's value stays.

## Add the package

Add the reference to a C# or F# project and import `Microsoft.Extensions.Configuration`.

```xml
<ItemGroup Condition="'$(ZeroTarget)' != 'dotnet'">
  <PackageReference Include="ZeroCSharp.Configuration" Version="$(ZeroSdkVersion)" />
</ItemGroup>
```

The condition matters only if the project is also
[built as a .NET program](../platforms/build-for-dotnet.html). There, Microsoft's own packages
do this job: `Microsoft.Extensions.Configuration.Json`, `.EnvironmentVariables`,
`.CommandLine` and `.Binder`.

## The sources

A key is a path with colons, such as `Server:Port`. Keys ignore case.

| Source | Added with | How a key is written there |
|---|---|---|
| a JSON file | `AddJsonFile("settings.json")` | nested objects: `{ "Server": { "Port": 2000 } }` |
| a file that may be missing | `AddJsonFile("local.json", optional: true)` | the same |
| environment variables | `AddEnvironmentVariables("PREFIX_")` | `PREFIX_Server__Port`: the prefix is removed and `__` becomes `:` |
| the arguments | `AddCommandLine(args)` | `--Server:Port=4000` |
| pairs in the program | `AddInMemoryCollection(pairs)` | the key itself |
| JSON from a stream | `AddJsonStream(stream)` | UTF-8 JSON, as in a file |

The last two are for a program with no file system. Keep a stream open until `Build()` has
read it. The builder closes it, also when reading fails.

## Read the result

Keep the builder above and replace the line that reads `port` with these
three lines. With the file and overrides from the example, both names
are `"demo"` and the port is `4000`. To see `8080`, remove the port from
every source, including the JSON file.

```csharp no-sample
string name = settings["Server:Name"];               // "demo"
string same = settings.GetSection("server")["name"]; // keys ignore case
int port = settings.GetValue<int>("Server:Port", 8080);  // 8080 if absent
```

- **`GetValue<T>`** converts the text to strings, booleans, integers, floating-point
  numbers, decimals, GUIDs and time spans. A key that is missing or null gives the fallback.
  A value that is there but wrong, such as `eight` for a port, throws
  `InvalidOperationException`.
- **`GetSection`** on a section that doesn't exist returns one with a null value and no
  children. `GetRequiredSection` refuses it instead.
- **`GetChildren()`** lists the next level down. The children of a JSON array have numeric
  keys and come in numeric order, so item 2 comes before item 10.

## Where the settings live

Build the settings once, at startup. They are ordinary objects, so where they are made
decides how long they live: build them in an
[object scope](../../concepts/glossary.html#object-scope) that stays open until the last
read, or outside any scope if they are needed for the whole run. The result doesn't need the
builder any more once `Build()` has returned.

Two details for a program that mixes allocators:

- In-memory pairs and arguments that come from another allocator are copied when they are
  registered. Otherwise the builder reads them at `Build()`.
- Writing a setting through the indexer (`settings["key"] = value`) while another allocator
  is current copies the string into the allocator the settings were built in.

## Limits and differences

- **No file watching, no automatic reload, no binding to objects.** Read values with
  `GetValue`.
- **Malformed JSON fails `Build()`**, also in a file marked optional. Optional only covers a
  file that isn't there.
- **On DOS and UEFI** a missing file can't be told from any other failure to open it, so
  every failed open of an optional file leaves the earlier settings in place.
- **Environment variables** are read on Linux, macOS, Android and Windows. Elsewhere that
  source adds no keys.
- **The spelling of a key in `GetChildren()`** is the one from the most important source
  that has it. Adding `SERVER:PORT` after `server:port` lists the path as `SERVER:PORT`.
- **One ordering differs from .NET 11.** With both `-2147483648` and `2147483647` as keys in
  one section, the negative one comes first here, and .NET 11 can return the opposite order.
  Array indexes are never negative, so ordinary JSON isn't affected.
- **On .NET**, passing .NET's own streams to `AddJsonStream` needs the project built with
  [`ZeroDotnetTypes=Net`](../../concepts/glossary.html#zerodotnettypes).

## In the zero-csharp repository

This section is for people with a clone of the repository.

To test a local version, build it with `sdk/pack.sh` and use the folder it writes,
`sdk/feed`, as a NuGet source.

`sdk/test/run.sh configuration` builds and runs the C# and F# examples above. With the .NET
SDK 11 installed it also runs the C# checks against Microsoft's providers.
