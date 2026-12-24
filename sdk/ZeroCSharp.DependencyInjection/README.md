# ZeroCSharp.DependencyInjection

`Microsoft.Extensions.DependencyInjection` for native zero03 programs, in C#
and F#. Reference this package at the SDK version. For .NET 11 use
Microsoft's own package: the same source works with both.

```csharp
var services = new ServiceCollection();
services.AddSingleton<IClock, SystemClock>();
services.AddScoped<IDb, Db>();
services.AddScoped<IOrders, Orders>();   // Orders(IDb db, IClock clock)
using var provider = services.BuildServiceProvider();

using var scope = provider.CreateScope();
var orders = scope.ServiceProvider.GetRequiredService<IOrders>();
```

The build finds the constructors, so no reflection runs in the program. Each
scope has its own memory: disposing it disposes its services and frees all of
them. Don't use an object from a scope afterwards, and copy text that a
singleton should keep.

Register classes in the program itself, not in a library. Open generics,
keyed services and async scopes are not included.

Guide: https://onurgumus.github.io/zero-csharp/how-to/libraries/dependency-injection.html
