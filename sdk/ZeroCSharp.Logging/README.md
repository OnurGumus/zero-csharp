# ZeroCSharp.Logging

Write one JSON object per line to a caller-owned stream. Import
`Zero.Logging` and create one logger per writer. The same package works in
C# and F# on zero03 and .NET 11 (ZeroDotnetTypes=Net).

C#

    var log = new Logger(Console.OpenStandardError());
    bool written = log.Info("OrderCreated").Int("orderId", 42).Write();

F#

    let log = Logger(Console.OpenStandardError())
    let written = log.Info("OrderCreated").Int("orderId", 42).Write()

Output

    {"level":"info","event":"OrderCreated","orderId":42}

Use `Int`, `Float`, `Bool` and `String` for fields. Keep keys distinct and
leave `level` and `event` to the logger. The minimum defaults to
`LogLevel.Info`. Guard expensive arguments with `log.IsEnabled(level)`.

The logger reuses one buffer (512 bytes by default, including the newline).
Finish one event before starting the next. A filtered, superseded, invalid,
oversized or already written event returns false from `Write()` without
touching the stream. Writes are synchronous. Stream errors propagate.
