---
title: Write structured logs
index: 9
---

# Write structured logs

Alice asks what happened to order 42. Searching for “42” also finds
order 142 and messages about an amount of 42. Searching for “Alice”
finds every order she ever placed.

Give each fact its own named field. Now you can ask for events whose
`orderId` equals 42. You can change the wording of a message later
without breaking that search. `ZeroCSharp.Logging` puts one event on
each line of output as a JSON object.

Use `ZeroCSharp.Logging` from NuGet with SDK 0.26.0 or later.
The package targets zero03 and,
when packed with SDK 11, .NET 11. For a zero project running on .NET, use
`-p:ZeroTarget=dotnet -p:ZeroDotnetTypes=Net`.

```xml
<ItemGroup>
  <PackageReference Include="ZeroCSharp.Logging" Version="$(ZeroSdkVersion)" />
</ItemGroup>
```

## Write an event

Import `Zero.Logging`. Pass a writable stream as `output`. Use
`Console.OpenStandardError()` for diagnostics, or a file or memory stream.
The caller owns the stream and decides when to flush and dispose it.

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

Both programs write the same line.

```json
{"level":"info","event":"OrderCreated","orderId":42,"customer":"Alice","amount":125.5}
```

`Int` takes a signed 32- or 64-bit integer, `Float` a double, `Bool` a
Boolean and `String` a string. A null string, NaN or infinity becomes JSON
`null`. Quotes, backslashes, control characters and non-ASCII characters
use JSON Unicode escapes. An unmatched surrogate becomes U+FFFD. Choose
distinct field names. The logger reserves `level` and `event` and does
not check for duplicates among the other fields.

## Filter events and bound memory

The levels are `Trace`, `Debug`, `Info`, `Warning`, `Error` and `Critical`,
in increasing order. The default minimum is `Info`. Set `log.Minimum`
to `LogLevel.None` to silence the logger. Filtered events skip formatting.
Arguments still run, so check `log.IsEnabled(LogLevel.Debug)` before
computing an expensive diagnostic value.

Each logger reuses one buffer. Its third constructor argument, `capacity`,
defaults to 512 bytes including escapes, the closing brace and the newline.
The logger formats into that buffer without building a message string.
The stream and the expressions that compute field values can allocate.

`Write()` sends the complete line in one synchronous stream write. It
returns false without calling the stream when the event is filtered,
too large, has a null name or key, uses a reserved key, or has already
been written or superseded. Stream errors propagate to the caller.

Use one logger per independent writer. Finish an event before starting
another enabled event on the same logger. The new event replaces the old
one. Keep an event local and finish it before yielding to another fiber
or thread that uses the logger. If writers share a stream, coordinate
their writes.

[DotNetProve checks the space reserved for the end of each line and the
Unicode escape encoder](../errors/prove-with-contracts.html#prove-the-optional-libraries-size-checks).
