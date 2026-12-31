---
title: Log messages with ILogger
index: 6
---

# Log what your program does

A shop's server sends an order and prints `sent`. For one order that is enough. With a thousand a day you want to
know more: which order, which class wrote the line, and whether it is news or a problem. And you want to see the
details only while you look for a mistake, without taking them out of the code afterwards.

A **logger** does this. Your code says what happened and how important it is. Settings decide what is written, and
how it looks.

`ZeroCSharp.Extensions.Logging` is such a logger. Its classes and methods have the names of .NET's
`Microsoft.Extensions.Logging`, so a class that logs in ASP.NET Core can log here as it is.

## Add the package

You need SDK 0.29.0 or later. Add this to your C# or F# project file, inside `<Project>`:

```xml
<ItemGroup>
  <PackageReference Include="ZeroCSharp.Extensions.Logging" Version="$(ZeroSdkVersion)" />
</ItemGroup>
```

`$(ZeroSdkVersion)` is the version of the SDK your project uses. The same line works when you
[build the project as a .NET program](../../platforms/build-for-dotnet.html): there the package brings Microsoft's own
logger. [SDK 0.29.0 and older need a condition](optional-libraries.html#one-reference-for-native-and.net).

The package brings the [container](dependency-injection.html) and the [configuration](configuration.html) with it.

## Ask for a logger

A class that logs asks for an `ILogger` of itself in its constructor:

<!-- sample: sdk/test/fixtures/logguide/Program.cs class -->
```csharp no-check reason="Built by the log_extensions SDK test with the NuGet package"
class Orders(ILogger<Orders> log)
{
    public void Send(int id, string customer)
    {
        log.LogInformation("Order {Id} sent to {Customer}", id, customer);
        log.LogDebug("The cart was checked");
    }
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/logguidefs/Program.fs class -->
```fsharp no-check reason="Built by the log_extensions SDK test with the NuGet package"
type Orders(log: ILogger<Orders>) =
    member _.Send(id: int, customer: string) =
        log.LogInformation("Order {Id} sent to {Customer}", id, customer)
        log.LogDebug "The cart was checked"
```

`{Id}` and `{Customer}` are places for the values that follow, in the same order. Don't use `$"..."` here: the text
would be made even when nobody reads it, and the names of the values would be lost.

`AddLogging` tells the container how to make a logger, and `AddConsole` where the messages go:

<!-- sample: sdk/test/fixtures/logguide/Program.cs setup -->
```csharp no-check reason="Built by the log_extensions SDK test with the NuGet package"
var services = new ServiceCollection();
services.AddLogging(logging => logging.AddConsole());
services.AddScoped<Orders>();

using var provider = services.BuildServiceProvider();
using (var scope = provider.CreateScope())
    scope.ServiceProvider.GetRequiredService<Orders>().Send(42, "Alice");
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/logguidefs/Program.fs setup -->
```fsharp no-check reason="Built by the log_extensions SDK test with the NuGet package"
let shop () =
    let services = ServiceCollection()
    services.AddLogging(fun logging -> logging.AddConsole() |> ignore)
    |> ignore
    services.AddScoped<Orders>() |> ignore

    use provider = services.BuildServiceProvider()
    use scope = provider.CreateScope()
    scope.ServiceProvider.GetRequiredService<Orders>().Send(42, "Alice")
```

This prints:

```text
info: Orders[0]
      Order 42 sent to Alice
```

`info` is the level. `Orders` is the **category**, the full name of the class. The number is an event number, which you
can give as the first argument: `log.LogInformation(17, "...")`. On a terminal that shows colors, the level has one.

The message of `LogDebug` is missing, because only `Information` and more important levels are written unless you say
otherwise.

## Choose what is written

The levels are, from the least to the most important: `Trace`, `Debug`, `Information`, `Warning`, `Error` and
`Critical`. There is a method for each, such as `LogWarning`. `LogError(exception, "...")` writes an exception with the
message.

`SetMinimumLevel(LogLevel.Debug)` sets the lowest level for everything. More often you want details from one part of the
program only. The settings can say so, for each category:

<!-- sample: sdk/test/fixtures/logguide/Program.cs levels -->
```csharp no-check reason="Built by the log_extensions SDK test with the NuGet package"
public static void Run()
{
    var settings = new Dictionary<string, string?>
    {
        ["Logging:LogLevel:Default"] = "Warning",
        ["Logging:LogLevel:Shop"] = "Debug"
    };
    IConfiguration config = new ConfigurationBuilder()
        .AddInMemoryCollection(settings).Build();

    using ILoggerFactory factory = LoggerFactory.Create(logging => logging
        .AddConfiguration(config.GetSection("Logging"))
        .AddConsole());
    factory.CreateLogger("Shop.Orders").LogDebug("shown");
    factory.CreateLogger("Mail").LogInformation("left out");
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/logguidefs/Program.fs levels -->
```fsharp no-check reason="Built by the log_extensions SDK test with the NuGet package"
let levels () =
    let settings = Dictionary<string, string>()
    settings["Logging:LogLevel:Default"] <- "Warning"
    settings["Logging:LogLevel:Shop"] <- "Debug"
    let config =
        ConfigurationBuilder().AddInMemoryCollection(settings).Build()

    use factory =
        LoggerFactory.Create(fun logging ->
            logging
                .AddConfiguration(config.GetSection "Logging")
                .AddConsole()
            |> ignore)
    factory.CreateLogger("Shop.Orders").LogDebug "shown"
    factory.CreateLogger("Mail").LogInformation "left out"
```

`Shop` stands for every category that starts with it, such as `Shop.Orders`. If more than one name fits, the longest
wins. `Default` is for all the others, so the line from `Mail` is left out.

In a real program these settings come from a file such as `appsettings.json`, so you can change them without a new build:

```json
{
  "Logging": {
    "LogLevel": { "Default": "Warning", "Shop": "Debug" },
    "Console": { "FormatterName": "json" }
  }
}
```

The settings are read when the program starts. In code, `AddFilter("Shop", LogLevel.Debug)` does the same as a line of
`LogLevel`.

## Write JSON for a program to read

A program that collects logs shouldn't have to take sentences apart. `AddJsonConsole` writes each message as one line of
JSON, with every value under its name:

<!-- sample: sdk/test/fixtures/logguide/Program.cs json -->
```csharp no-check reason="Built by the log_extensions SDK test with the NuGet package"
public static void Run()
{
    using ILoggerFactory factory = LoggerFactory.Create(
        logging => logging.AddJsonConsole(o => o.IncludeScopes = true));
    ILogger log = factory.CreateLogger("Shop");
    using (log.BeginScope("request {RequestId}", 7))
        log.LogInformation("Order {Id} costs {Price}", 42, 12.5);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/logguidefs/Program.fs json -->
```fsharp no-check reason="Built by the log_extensions SDK test with the NuGet package"
let json () =
    use factory =
        LoggerFactory.Create(fun logging ->
            logging.AddJsonConsole(fun o -> o.IncludeScopes <- true)
            |> ignore)
    let log = factory.CreateLogger "Shop"
    use _ = log.BeginScope("request {RequestId}", 7)
    log.LogInformation("Order {Id} costs {Price}", 42, 12.5)
```

The line it writes, here on several lines:

```json
{
  "EventId": 0,
  "LogLevel": "Information",
  "Category": "Shop",
  "Message": "Order 42 costs 12.5",
  "State": { "Id": 42, "Price": 12.5, "{OriginalFormat}": "Order {Id} costs {Price}" },
  "Scopes": [
    { "Message": "request 7", "RequestId": 7, "{OriginalFormat}": "request {RequestId}" }
  ]
}
```

`BeginScope` adds what several messages have in common. Every message until the end of the `using` carries it, also those
that other classes write, and those after an `await`. Scopes are shown only with `IncludeScopes = true`.

`AddSimpleConsole` has options for the text: `SingleLine`, `TimestampFormat = "HH:mm:ss "`, `IncludeScopes` and
`ColorBehavior`.

## Log without a container

A small program can make its loggers itself:

<!-- sample: sdk/test/fixtures/logguide/Program.cs factory -->
```csharp no-check reason="Built by the log_extensions SDK test with the NuGet package"
using ILoggerFactory factory = LoggerFactory.Create(
    logging => logging.AddConsole());
ILogger startup = factory.CreateLogger("Startup");
startup.LogInformation("Listening on port {Port}", 8080);
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/logguidefs/Program.fs factory -->
```fsharp no-check reason="Built by the log_extensions SDK test with the NuGet package"
let start () =
    use factory =
        LoggerFactory.Create(fun logging -> logging.AddConsole() |> ignore)
    let startup = factory.CreateLogger "Startup"
    startup.LogInformation("Listening on port {Port}", 8080)
```

`factory.CreateLogger<Orders>()` makes one with the name of a class. For a class in a test, `NullLogger<Orders>.Instance`
is a logger that writes nothing.

## What stays in memory

A zero program has no garbage collector, so what a call creates would stay until the program ends. A server that logs all
day must not grow from it. With the console, a call with up to six values leaves nothing behind: what it needs to build
the line is freed before it returns.

| Call | What stays |
|---|---|
| A message with up to six values, as text or JSON, with or without an exception | nothing |
| A message below the level of the settings or filters | nothing |
| A value of a class of your own, or a list | what its `ToString()` or the list creates to be read |
| More than six values, or `null` written as a value | an array and the numbers in it, about 250 bytes for seven |
| `BeginScope`, if scopes are shown | the scope, a few hundred bytes |
| A `LoggerFactory` that each request makes, with one provider of your own for all of them | the logger that the provider makes for each category. Make the factory once |

Your own `ToString()` may keep its text in a field, as `_text ??= "order " + Id` does. That is safe: the console never
runs your code in the memory that the logger frees.

If you log in an [arena](../../memory/index.html), what stays goes to that arena when the object was made there. The
text of an older object stays on the heap.

A formatter that you pass to `Log` is code of your own, like the line before the call: what it creates goes to the
memory in use there. So in an arena, an object from before it must not keep the text that its formatter creates.

### Log inside a temporary scope

A [temporary scope](../../memory/temporary/temporary-scopes.html) frees everything your code creates in it. You can log
there with `LogInformation` and the other methods:

```csharp no-sample
static void Send(ILogger log, int id)
{
    using var scope = Temporary.Open();
    string name = "order " + id;
    log.LogInformation("Sent {Name}", name);
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="The same as the C# program, which the log_extensions SDK test builds"
let send (log: ILogger) (id: int) =
    use scope = Temporary.Open()
    let name = "order " + string id
    log.LogInformation("Sent {Name}", name)
```

The build refuses these calls there with error ZERO036, because something from the scope could be kept for too long:

| Refused in the scope | Write instead |
|---|---|
| A value of a class of your own, or a list | its text or a number from it: `order.Id` |
| More than six values | two messages |
| A pointer as a number: `(nint)p` | the value it points to: `order.Id` instead of `&order.Id` |
| `BeginScope` | open it before the temporary scope |
| `log.Log(...)` with a formatter, as `ILogger` declares it | `LogInformation`, or `Log` with a message |
| `IsEnabled`, if a logger class of your own does more there than compare | the call without it: a message below the level costs little |

The build doesn't follow a pointer that you first store as a number in an object: don't log that number either.

Log an exception after the scope has ended, because it may be one of the scope's objects. Put the scope in a method of
its own, and call that method inside the `try`. The exception is copied out of the scope on its way to your `catch`.

## Send messages somewhere else

Write a class that implements `ILoggerProvider`, and one that implements `ILogger`, and add the first with
`AddProvider`. `Log` differs from .NET's in one point: .NET's has a type parameter, `Log<TState>(..., TState state, ...)`,
and here `state` is always a `LogValues`. It is a list of the names and values. `BeginScope` takes an `object`.

```csharp no-sample
public void Log(LogLevel logLevel, EventId eventId, LogValues state,
    Exception? exception, Func<LogValues, Exception?, string> formatter) =>
    _lines.Add(formatter(state, exception));
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="A fragment. The logextensions SDK test has the whole class in C#"
member _.Log(logLevel, eventId, state, error, formatter) =
    lines.Add(formatter.Invoke(state, error))
```

Your class may keep what it is given, for longer than the web request or the
[temporary scope](../../memory/temporary/temporary-scopes.html) that logged it. So it gets copies of the text,
the numbers and other structs, and nothing frees those: the program grows with each message. An object of a class is not
copied, and is gone when the memory it was made in is freed.

It gets every message that the levels and filters let through, as in .NET, also when its own `IsEnabled` says no. So
without `IKeepsNothing`, a message that it ignores leaves copies as well. Hide those with `AddFilter`.

A logger that writes to a file or a socket doesn't keep anything. Say so with `IKeepsNothing`, and a call leaves nothing
behind, as with the console. The build reminds you with the warning ZERO042 if the class doesn't have it:

```csharp no-sample
sealed class FileLogger(StreamWriter file) : ILogger, IKeepsNothing
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="A fragment. The logscope SDK test has a whole class in C#"
type FileLogger(file: StreamWriter) =
    interface IKeepsNothing
    interface ILogger with
```

It is a promise. While `Log` runs, everything it creates goes to memory that is used again after the call. So it must
not store the message, a value or a new string, and must not hand them to something that does. Get the text by calling
the formatter, as above. Don't call `ToString()` on a value of a class yourself, or `Message` on an exception: that class
may keep its text. The same goes for a formatter of your own, if your logger passes messages on to another one.

`BeginScope` runs in the memory of the code that opens the scope. The logger may keep the state and what it creates
there until the scope is disposed, but not longer. So create a list of the open scopes in the constructor, not when the
first scope opens.

On .NET, `IKeepsNothing` does nothing, so the line with the class name can stay as it is there. (With SDK 0.29.0 and older
.NET doesn't have it.) Only `Log` and `BeginScope` need .NET's form in an `#if ZERO_DOTNET`.

## What differs from .NET

- **Exception names.** From SDK 0.30.0 the console prints the type and message of built-in exceptions
  from zerocore and BflatLib, including each inner exception. For example, a failed save might show
  `System.InvalidOperationException: cannot save` followed by `---> System.FormatException: bad day`.
  Exceptions defined by the application or other packages show their message alone. The native console
  uses offsets for stack traces and does not call custom `ToString()` overrides.
- **The console writes at once.** .NET writes from a thread of its own, a little later. Here the line is out when the
  call returns.
- **`NaN` and infinity in JSON** are written as text: `"NaN"`. .NET 11.0 throws an exception for them; its next
  version writes text too.
- **Settings know the console only.** A section such as `Logging:File:LogLevel` for a provider of your own has no
  effect, because the program doesn't know the names of its classes. Write
  `AddFilter<FileProvider>("Shop", LogLevel.Error)` instead. `[ProviderAlias]` is missing for the same reason.
- **`Logger<T>` is sealed.** Write a class that implements `ILogger` and passes its calls to a `Logger<T>` instead of
  deriving from it.
- **A failing provider** makes the call throw an `InvalidOperationException`. .NET throws an `AggregateException`.
- **Not every call works in a temporary scope.** See [the list above](#log-inside-a-temporary-scope).
- **Not included:** `[LoggerMessage]`, `LoggerMessage.Define`, the systemd format, formatters of your own, and reading
  the settings again when their file changes.

## Which package to use

| You want | Package |
|---|---|
| `ILogger<T>`, levels for each class, text or JSON | `ZeroCSharp.Extensions.Logging`, this page |
| One small object that writes JSON lines to any stream, without a container | [`ZeroCSharp.Logging`](structured-logging.html) |

## In the zero-csharp repository

`sdk/test/run.sh log_extensions` builds and runs the examples above, and compares what is printed with Microsoft's logger
on .NET 11.
