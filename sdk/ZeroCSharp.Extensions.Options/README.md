# ZeroCSharp.Extensions.Options

`Microsoft.Extensions.Options` for native zero03 programs, in C# and F#:
settings as classes, given to the services that need them. Reference this
package at the SDK version. On .NET 11 the same reference brings in Microsoft's own packages.

```csharp
var services = new ServiceCollection();
services.Configure<MailOptions>(config.GetSection("Mail"));
services.AddOptions<MailOptions>()
    .Validate(mail => mail.Port > 0, "Mail:Port must be positive");
services.AddTransient<MailSender>();

class MailOptions
{
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 25;
}

class MailSender(IOptions<MailOptions> options)
{
    public string Server => options.Value.Host + ":" + options.Value.Port;
}
```

`IOptions<T>` is made once. `IOptionsSnapshot<T>` is made for each scope, in
the scope's memory. `IOptionsMonitor<T>` gives the options of a name, but
settings aren't read again when a file changes.

`config.GetSection("Mail").Get<MailOptions>()` needs only ZeroCSharp.Configuration.

Guide: https://onurgumus.github.io/zero-csharp/guides/packages/options.html
