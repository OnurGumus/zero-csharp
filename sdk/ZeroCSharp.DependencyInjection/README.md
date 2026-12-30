# ZeroCSharp.DependencyInjection

`Microsoft.Extensions.DependencyInjection` for native zero03 programs, in C#
and F#. Reference this package at the SDK version. In a .NET 11 build the
same reference brings Microsoft's own package: the same source works with both.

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

One generic class can serve many types: `services.AddScoped(typeof(IRepository<>),
typeof(Repository<>))`. In a library, register classes with `typeof`, as in
`AddScoped(typeof(IOrders), typeof(Orders))`. Keyed services and async scopes
are not included.

Guide: https://onurgumus.github.io/zero-csharp/guides/packages/dependency-injection.html
