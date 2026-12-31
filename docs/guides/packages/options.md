---
title: Give settings to your classes
index: 5
---

# Give settings to the classes that need them

A class that sends mail has to know the mail server and its port. It could read them from the settings by itself,
with `settings["Mail:Host"]`. Then each such class needs all the settings, and it knows how your settings file is laid
out. A mistyped name gives you `null` while the program runs, not an error when you build it.

With **options**, you describe the settings a class needs as a class of its own. The
[container](dependency-injection.html) fills it from the settings and hands it to whoever asks:

```text
 settings.json                    class Mail             class Sender
 "Mail": {                        ┌───────────────┐      ┌─────────────────────────────┐
   "Host": "smtp.shop",   ─────►  │ Host  Port    │ ───► │ Sender(IOptions<Mail> mail) │
   "Port": 2525                   └───────────────┘      └─────────────────────────────┘
 }                    Configure<Mail>            the container
```

`ZeroCSharp.Extensions.Options` does this. Its classes and methods have the names of .NET's
`Microsoft.Extensions.Options`, so a class that asks for `IOptions<Mail>` in ASP.NET Core can be used here as it is.

## Add the package

With SDK 0.30.0 or later, add this inside `<Project>` in your C# or F# project file.

```xml
<ItemGroup>
  <PackageReference Include="ZeroCSharp.Extensions.Options" Version="$(ZeroSdkVersion)" />
</ItemGroup>
```

The same reference brings in Microsoft's packages when you
[build for .NET](../../platforms/build-for-dotnet.html).

The package brings the container and the [settings](configuration.html) with it.

## Describe the settings, and ask for them

Write a class with a property for each setting. What a property starts with is its value when the settings don't
mention it:

<!-- sample: sdk/test/fixtures/optguide/Program.cs class -->
```csharp no-check reason="Built by the options SDK test with the NuGet package"
class Mail
{
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 25;
    public List<string> To { get; } = new();
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/optguidefs/Program.fs class -->
```fsharp no-check reason="Built by the options SDK test with the NuGet package"
type Mail() =
    member val Host = "localhost" with get, set
    member val Port = 25 with get, set
    member val To = List<string>() with get
```

The class that sends mail asks for `IOptions<Mail>` in its constructor, and reads `Value`:

<!-- sample: sdk/test/fixtures/optguide/Program.cs service -->
```csharp no-check reason="Built by the options SDK test with the NuGet package"
class Sender(IOptions<Mail> options)
{
    public void Send(string text)
    {
        Mail mail = options.Value;
        Console.WriteLine($"{mail.Host}:{mail.Port} sends: {text}");
    }
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/optguidefs/Program.fs service -->
```fsharp no-check reason="Built by the options SDK test with the NuGet package"
type Sender(options: IOptions<Mail>) =
    member _.Send(text: string) =
        let mail = options.Value
        printfn "%s:%d sends: %s" mail.Host mail.Port text
```

`Configure` connects the two. It says which part of the settings a `Mail` is filled from:

<!-- sample: sdk/test/fixtures/optguide/Program.cs setup -->
```csharp no-check reason="Built by the options SDK test with the NuGet package"
var services = new ServiceCollection();
services.Configure<Mail>(settings.GetSection("Mail"));
services.AddTransient<Sender>();

using var provider = services.BuildServiceProvider();
provider.GetRequiredService<Sender>().Send("Your order is on its way");
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/optguidefs/Program.fs setup -->
```fsharp no-check reason="Built by the options SDK test with the NuGet package"
let services = ServiceCollection()
services.Configure<Mail>(settings.GetSection("Mail")) |> ignore
services.AddTransient<Sender>() |> ignore

use provider = services.BuildServiceProvider()
provider.GetRequiredService<Sender>().Send("Your order is on its way")
```

With `smtp.shop` and `2525` in the settings, it prints:

```text
smtp.shop:2525 sends: Your order is on its way
```

[Fill a class with settings](configuration.html#fill-a-class-with-settings) says which properties a class can have,
and what happens to a value that can't be converted.

`Configure` also takes a function: `services.Configure<Mail>(mail => mail.Port = 2526)`. You can call it more than once.
The calls run in their order, so a later one wins. What `PostConfigure` is given runs after all of them.

## Check the settings

A wrong setting should say so, and not end as a connection that never opens. `AddOptions` starts a chain of steps for
one class. `Validate` adds a check, and the message for when it fails:

<!-- sample: sdk/test/fixtures/optguide/Program.cs validate -->
```csharp no-check reason="Built by the options SDK test with the NuGet package"
var services = new ServiceCollection();
services.AddOptions<Mail>()
    .Bind(settings.GetSection("Bad"))
    .Validate(mail => mail.Port > 0, "Mail:Port must be above 0");
using var provider = services.BuildServiceProvider();
try
{
    Mail mail = provider.GetRequiredService<IOptions<Mail>>().Value;
    Console.WriteLine(mail.Port);
}
catch (OptionsValidationException e)
{
    Console.WriteLine(e.Message);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/optguidefs/Program.fs validate -->
```fsharp no-check reason="Built by the options SDK test with the NuGet package"
let services = ServiceCollection()
services
    .AddOptions<Mail>()
    .Bind(settings.GetSection("Bad"))
    .Validate((fun mail -> mail.Port > 0), "Mail:Port must be above 0")
|> ignore
use provider = services.BuildServiceProvider()
try
    let mail = provider.GetRequiredService<IOptions<Mail>>().Value
    printfn "%d" mail.Port
with :? OptionsValidationException as e ->
    printfn "%s" e.Message
```

The settings here have the port 0, so it prints `Mail:Port must be above 0`. The checks run when a class first reads
`Value`, not in `BuildServiceProvider`. To find a mistake when the program starts, read `Value` once at the start. If
more than one check fails, the message has all of them.

## Have more than one of a kind

A program may have two mail servers. Give each a name when you configure it, and ask for `IOptionsMonitor<Mail>`, which
has a `Get` that takes the name:

<!-- sample: sdk/test/fixtures/optguide/Program.cs named -->
```csharp no-check reason="Built by the options SDK test with the NuGet package"
var services = new ServiceCollection();
services.Configure<Mail>("main", settings.GetSection("Mail"));
services.Configure<Mail>("backup", settings.GetSection("Backup"));
using var provider = services.BuildServiceProvider();

var all = provider.GetRequiredService<IOptionsMonitor<Mail>>();
Console.WriteLine(all.Get("main").Host);
Console.WriteLine(all.Get("backup").Host);
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/optguidefs/Program.fs named -->
```fsharp no-check reason="Built by the options SDK test with the NuGet package"
let services = ServiceCollection()
services.Configure<Mail>("main", settings.GetSection("Mail")) |> ignore
services.Configure<Mail>("backup", settings.GetSection("Backup"))
|> ignore
use provider = services.BuildServiceProvider()

let all = provider.GetRequiredService<IOptionsMonitor<Mail>>()
printfn "%s" (all.Get("main").Host)
printfn "%s" (all.Get("backup").Host)
```

It prints `smtp.shop` and `smtp.backup`.

## Choose which of the three to ask for

| Ask for | You get | It lives |
|---|---|---|
| `IOptions<T>` | One object for the program | Until the program ends |
| `IOptionsMonitor<T>` | One object for each name | Until the program ends |
| `IOptionsSnapshot<T>` | A new object for each scope, such as a request | Until the scope is disposed |

Start with `IOptions<T>`. A snapshot is for options that a request changes for itself. Here each request adds its own
number to the port, and the next one starts with 2525 again:

<!-- sample: sdk/test/fixtures/optguide/Program.cs snapshot -->
```csharp no-check reason="Built by the options SDK test with the NuGet package"
for (int request = 1; request <= 2; request++)
{
    using var scope = provider.CreateScope();
    Mail mail = scope.ServiceProvider
        .GetRequiredService<IOptionsSnapshot<Mail>>().Value;
    mail.Port += request;
    Console.WriteLine(mail.Port);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/optguidefs/Program.fs snapshot -->
```fsharp no-check reason="Built by the options SDK test with the NuGet package"
for request in 1..2 do
    use scope = provider.CreateScope()
    let snapshot =
        scope.ServiceProvider.GetRequiredService<IOptionsSnapshot<Mail>>()
    let mail = snapshot.Value
    mail.Port <- mail.Port + request
    printfn "%d" mail.Port
```

It prints `2526` and `2527`. A snapshot is in the memory of its scope, so it is freed when the scope ends, and a server
that makes one for each request doesn't grow. Don't keep it for longer than the scope.

## Limits and differences from .NET

- **Changes to a file are not noticed.** The settings are read once: start the program again to use a changed file. What
  you give to `OnChange` of an `IOptionsMonitor<T>` never runs, and the build says so with the warning ZERO043 (FS0044 in
  F#). `IOptionsSnapshot<T>` fills its object from the same settings each time.
- **`ValidateOnStart` and `ValidateDataAnnotations`** aren't there. Read `Value` when the program starts, and write the
  checks with `Validate`.
- **An exception from your own property or constructor** arrives as it is. .NET puts a `TargetInvocationException`
  around it.
- **`Configure<TOptions, TDep>` of `OptionsBuilder` can't be overridden** in a class derived from it.
- **On the Commodore 64 and the Commander X16** the container isn't available, and so options aren't either.
