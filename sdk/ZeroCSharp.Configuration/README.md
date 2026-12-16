# ZeroCSharp.Configuration

Read startup settings from C# or F# in a zero03 program. Reference this
package at the SDK version and import `Microsoft.Extensions.Configuration`.
For .NET 11 use Microsoft's Configuration.Json, Configuration.EnvironmentVariables,
Configuration.CommandLine and Configuration.Binder packages in that namespace.

```csharp
var config = new ConfigurationBuilder()
    .AddJsonFile("appsettings.json", optional: true)
    .AddEnvironmentVariables("APP_")
    .AddCommandLine(args)
    .Build();
int port = config.GetValue<int>("Server:Port", 8080);
```

Keys ignore case. Later sources override individual keys. For example,
`--Server:Port=9000` overrides `APP_Server__Port` and the nested JSON value.
Relative JSON paths start at the executable directory when available.
Use `SetBasePath` to choose another directory. On DOS and UEFI an optional
file is skipped on any open failure because the host cannot distinguish the
cause. Keep an `AddJsonStream` input alive until `Build()`, which closes it
even if a read fails. Environment enumeration uses the
process environment on Linux, macOS, Windows and Android. Other platforms
contribute no variables.

Use `AddInMemoryCollection` for defaults. Read sections with `GetSection`,
`GetRequiredSection` and `GetChildren`. Scalar conversion covers strings,
booleans, signed and unsigned 8 to 64 bit integers, float, double, decimal,
Guid and TimeSpan. Missing or null values use the default. Invalid values
throw. Build once in an object scope that outlives all readers. The result
can outlive the builder. The builder copies in-memory data and arguments
registered from a different allocator. Indexer writes copy strings from
another allocator into the root's storage.

This is a startup snapshot. Custom providers, reload, change notifications,
switch mappings, special connection-string prefixes and object binding are
outside this subset.
