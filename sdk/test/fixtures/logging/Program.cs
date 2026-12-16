using System;
using System.IO;
using System.Text;
using Zero.Logging;

static void Check(bool ok, string message)
{
    if (!ok) throw new Exception(message);
}

static long Allocated()
{
#if ZERO_DOTNET
    return GC.GetAllocatedBytesForCurrentThread();
#else
    return GC.GetTotalAllocatedBytes();
#endif
}

static bool Emit(Logger log, int i) =>
    log.Info("Test").Int("i", i).Float("v", 12.25).String("s", "ø").Write();

using var output = new MemoryStream();
// docs:order
var log = new Logger(output, LogLevel.Info);
bool written = log.Info("OrderCreated")
    .Int("orderId", 42)
    .String("customer", "Alice")
    .Float("amount", 125.50)
    .Write();
// docs:end
Check(written, "order");
Check(!log.IsEnabled(LogLevel.Debug) && !log.Debug("hidden").Write(), "filter");
Check(log.Warning("a\nb").String("\"\\", "😀\t\uD800").String("nil", null)
    .Int("min", long.MinValue).Bool("ok", false).Float("v", double.NaN)
    .Write(), "values");
Check(!log.Error("reserved").Int("level", 1).Write(), "level key");
Check(!log.Error("reserved").String("event", "x").Write(), "event key");
var first = log.Error("first");
var next = log.Critical("next");
Check(!first.Int("wrong", 1).Write() && next.Write() && !next.Write(), "stale");
log.Minimum = LogLevel.None;
Check(!log.Critical("hidden").Write(), "none");
const string expected =
    "{\"level\":\"info\",\"event\":\"OrderCreated\",\"orderId\":42," +
    "\"customer\":\"Alice\",\"amount\":125.5}\n" +
    "{\"level\":\"warning\",\"event\":\"a\\u000Ab\",\"\\u0022\\u005C\":" +
    "\"\\uD83D\\uDE00\\u0009\\uFFFD\",\"nil\":null," +
    "\"min\":-9223372036854775808,\"ok\":false,\"v\":null}\n" +
    "{\"level\":\"critical\",\"event\":\"next\"}\n";
Check(Encoding.UTF8.GetString(output.ToArray()) == expected, "JSON Lines");

const string line = "{\"level\":\"info\",\"event\":\"\\u00F8\"}\n";
using var small = new MemoryStream();
for (int i = 0; i < line.Length; i++)
    Check(!new Logger(small, LogLevel.Info, i).Info("ø").Write(), "short");
var exact = new Logger(small, LogLevel.Info, line.Length);
Check(!exact.Info("x").String("a", "too long").Bool("ok", true).Write(), "full");
Check(exact.Info("ø").Write(), "exact");
Check(Encoding.UTF8.GetString(small.ToArray()) == line, "partial line");

var discard = new Logger(Stream.Null);
Check(Emit(discard, 0), "warmup");
long before = Allocated();
for (int i = 0; i < 1000; i++)
{
    Check(Emit(discard, i), "write");
    Check(!discard.Trace("ignored").Int("i", i).Write(), "trace");
}
Check(Allocated() == before, "allocated");
Console.WriteLine("logging passed");
