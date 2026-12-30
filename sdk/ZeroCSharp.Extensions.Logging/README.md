# ZeroCSharp.Extensions.Logging

`Microsoft.Extensions.Logging` and its console for native zero03 programs, in
C# and F#. Reference this package at the SDK version. In a .NET 11 build the
same reference brings Microsoft's own package: code that logs is the same.

```csharp
var services = new ServiceCollection();
services.AddLogging(logging => logging
    .AddConfiguration(config.GetSection("Logging"))
    .AddConsole());
services.AddScoped<Orders>();

class Orders(ILogger<Orders> log)
{
    public void Send(int id) => log.LogInformation("Order {Id} sent", id);
}
```

`AddJsonConsole` writes one JSON object a line. With the console, a call with
up to six values leaves nothing in memory, and may be made in a `Temporary`
scope. A class that implements `ILogger` writes `Log` and `BeginScope` without
.NET's `<TState>`. Add `IKeepsNothing` to one that is done with a message when
`Log` returns: any other gets copies that nothing frees (warning ZERO042).

For small targets and logs of a fixed size, see ZeroCSharp.Logging.

Guide: https://onurgumus.github.io/zero-csharp/guides/packages/log-messages.html
