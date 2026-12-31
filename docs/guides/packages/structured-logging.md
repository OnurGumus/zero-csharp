---
title: Write structured logs
index: 7
---

# Write structured logs

Suppose a shop writes `Order 42 created for Alice` to its log. Later you want every line about
order 42. A search for `42` also finds order 142, and lines about an amount of 42. The number is in
the line, but nothing says what the number means.

A **structured log** gives each fact a name. The same event becomes one line of JSON:

```json
{"level":"info","event":"OrderCreated","orderId":42,"customer":"Alice","amount":125.5}
```

Now a log tool, or a short script, can ask for the lines where `orderId` is 42 and get only those.
If you want .NET's `ILogger<T>` and a level for each class, see [Log messages with ILogger](log-messages.html).
The `ZeroCSharp.Logging` package on this page is smaller: one object that writes such lines. It writes them to any stream: the terminal, a
file or memory.

## Add the package

You need SDK 0.26.0 or later. Add this to your project file, inside `<Project>`:

```xml
<ItemGroup>
  <PackageReference Include="ZeroCSharp.Logging" Version="$(ZeroSdkVersion)" />
</ItemGroup>
```

`$(ZeroSdkVersion)` is the version of the SDK your project uses. The packages have the same version
numbers as the SDK, so this always picks the one that fits.

## Write an event

Import `Zero.Logging`, and choose where the lines go. For a command-line program that is usually
standard error, so that the log doesn't mix with the program's normal output:

```csharp no-sample
Stream output = Console.OpenStandardError();
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="one line of the program that follows"
let output = Console.OpenStandardError()
```

Then make one logger for that stream, and write an event:

<!-- sample: sdk/test/fixtures/logging/Program.cs order -->
```csharp no-check reason="Built by the logging SDK test from the package"
var log = new Logger(output, LogLevel.Info);
bool written = log.Info("OrderCreated")
    .Int("orderId", 42)
    .String("customer", "Alice")
    .Float("amount", 125.50)
    .Write();
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/loggingfs/Program.fs order -->
```fsharp no-check reason="Built by the logging SDK test from the package"
let log = Logger(output, LogLevel.Info)
let written =
    log.Info("OrderCreated")
        .Int("orderId", 42)
        .String("customer", "Alice")
        .Float("amount", 125.50)
        .Write()
```

This writes the line you saw at the top of the page:

```json
{"level":"info","event":"OrderCreated","orderId":42,"customer":"Alice","amount":125.5}
```

The parts are:

- `log.Info("OrderCreated")` starts an event. `Info` is its level, which says how important it is,
  and `OrderCreated` is its name. Keep the name the same for every event of this kind, and put what
  changes into fields. Then you can search for the name.
- Each call after it adds one field, with its name first and its value second.
- `Write()` ends the line and sends it to the stream. Until you call it, nothing is written.

Make the logger once, when the program starts, and pass it to the code that writes. A function like this can then run
for every order:

```csharp no-sample
static void OrderCreated(Logger log, int id, string customer) =>
    log.Info("OrderCreated")
        .Int("orderId", id)
        .String("customer", customer)
        .Write();
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let orderCreated (log: Logger) (id: int) (customer: string) =
    log.Info("OrderCreated")
        .Int("orderId", id)
        .String("customer", customer)
        .Write()
    |> ignore
```

A zero program has no garbage collector, so anything this function created would stay in memory until the program ends.
But an event creates no objects: 100 calls grew the heap by 0 bytes. A new logger takes about 600 bytes, mostly for its
buffer, so don't make one for each event. And pass the values as fields. If you join them into one string first, that
string stays.

There is one method for each kind of value:

| Method | Value |
|---|---|
| `Int` | a signed 32-bit or 64-bit integer |
| `Float` | a `double` |
| `Bool` | `true` or `false` |
| `String` | a string |

The logger adds the fields `level` and `event` itself, so you can't use those two names. It doesn't
check whether you use another name twice in one event, so choose different names.

## Leave out the less important events

The levels are, from the least to the most important: `Trace`, `Debug`, `Info`, `Warning`, `Error`
and `Critical`. The second argument of the constructor is the lowest level to write. In the example
it is `LogLevel.Info`, so a `Debug` event is skipped. `Info` is also what you get when you leave
the argument out.

You can change the level while the program runs. Setting it to `LogLevel.None` turns the logger off:

```csharp no-sample
log.Minimum = LogLevel.Debug;   // write Debug events too
log.Minimum = LogLevel.None;    // write nothing
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="two calls on the logger above"
log.Minimum <- LogLevel.Debug // write Debug events too
log.Minimum <- LogLevel.None  // write nothing
```

A skipped event costs almost nothing in the logger, but C# and F# still work out the arguments of
the call before the logger sees them. If a value takes time to compute, ask first whether the event
will be written:

```csharp no-sample
if (log.IsEnabled(LogLevel.Debug))
    log.Debug("CartChecked").Int("total", AddUpCart()).Write();
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="addUpCart stands for a slow function"
if log.IsEnabled LogLevel.Debug then
    log.Debug("CartChecked").Int("total", addUpCart ()).Write() |> ignore
```

## When Write returns false

`Write()` returns `true` when it has sent the line. It returns `false`, and sends nothing, in these
cases:

| Cause | What to do |
|---|---|
| The level is below `Minimum` | Nothing. This is how filtering works. |
| The line is longer than the logger's buffer, 512 bytes by default | Give the logger a larger buffer, as shown below. |
| A field is called `level` or `event`, or a name is null | Rename the field. |
| You called `Write()` twice for one event | Call it once. |
| Another event was started on this logger before this one was written | Finish one event before you start the next. |

The buffer is the logger's own block of memory, in which it builds the line. It holds the whole line,
with the closing brace and the line ending. If your events carry long texts, set its size with the
third argument:

```csharp no-sample
var log = new Logger(output, LogLevel.Info, 4096);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="the constructor with its third argument"
let log = Logger(output, LogLevel.Info, 4096)
```

If the stream itself fails, for example because the disk is full, the stream's exception reaches
your code. `Write()` doesn't hide it.

## Close the stream yourself

The logger doesn't own the stream. You open it, and you decide when to flush and close it. If you log
to a file, close or flush the file before the program ends.

Each line goes to the stream in one call, and that call finishes before `Write()` returns.

## Use one logger in each thread

A logger has only one buffer, and builds one event at a time in it. If two threads used the same
logger, they would write into each other's line. The same can happen with two
[fibers](../../reference/glossary.html#fiber), the lightweight threads that `Task.Run` and `await` use
here, if one of them waits in the middle of an event.

So make one logger for each thread or fiber that writes. When several loggers write to the same
stream, use a lock around `Write()`, because the logger doesn't coordinate them.

## How values are written

Letters outside ASCII, quotes, backslashes and control characters are written as JSON escapes, such
as `\u00F8` for `ø`. Any JSON reader turns them back into the original text.

JSON has no way to write some values, so they are replaced. A null string, `NaN` and infinity become
`null`. Half of a surrogate pair, which is a broken character in a .NET string, becomes U+FFFD, the
Unicode replacement character.

The logger makes no strings while it works, because it formats each value straight into its buffer.
That matters in zero mode, where [nothing frees a string](../../memory/index.html) until the
program ends. The stream you write to, and the code that computes your values, may still allocate.

## Use it in a program built for .NET

The package also has a .NET 11 version. If you
[build the project as a .NET program](../../platforms/build-for-dotnet.html), use .NET's own library
types, so that the logger and your streams agree on what a `Stream` is:

```bash
dotnet build -p:ZeroTarget=dotnet -p:ZeroDotnetTypes=Net
```

## In the zero-csharp repository

The .NET 11 version is in the package only when the package is made with the .NET SDK 11.

[DotNetProve](../../reference/glossary.html#dotnetprove) checks two parts of the logger for every
possible input: the space it keeps free for the end of each line, and the code that writes Unicode
escapes. [Prove the optional libraries' size checks](../../errors/prove/library-proofs.html#prove-the-optional-libraries-size-checks)
shows how.
