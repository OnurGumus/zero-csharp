// What Microsoft.Extensions.Logging prints, line by line: expected.txt is
// .NET 11's output. .NET's console writes from a thread of its own, so each
// part closes its provider before anything else is printed.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;

if (args.Length > 0)
{
    // On its own: only the test knows which of the two streams a line came from.
    Part("standard error", b => b.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Error), f =>
    {
        f.CreateLogger("E").LogInformation("on standard output");
        f.CreateLogger("E").LogError("on standard error");
    });
    return;
}

var levels = Settings("""{"LogLevel":{"Default":"Information","Shop":"Debug","Shop.Quiet":"Error","Sh*Star":"trace"}}""");
Messages("simple", b => b.AddConsole());
Messages("single line", b => b.AddSimpleConsole(o => { o.SingleLine = true; o.IncludeScopes = true; o.TimestampFormat = "'T' "; }));
Messages("scopes", b => b.AddSimpleConsole(o => o.IncludeScopes = true));
Messages("json", b => b.AddJsonConsole(o => o.IncludeScopes = true));
Messages("cleared", b => b.AddConsole().ClearProviders());
Messages("minimum", b => b.AddConsole().SetMinimumLevel(LogLevel.Trace).AddFilter("Shop.Orders", LogLevel.Critical));

Part("from the settings", b => b.AddConsole().AddConfiguration(Settings(
    """{"LogLevel":{"Default":"Warning"},"Console":{"FormatterName":"json","LogLevel":{"A.B":"Debug"},"FormatterOptions":{"IncludeScopes":true}}}""")), f =>
{
    f.CreateLogger("A.B").LogDebug("shown");
    f.CreateLogger("A").LogInformation("hidden");
});
Part("code after settings", b => b.AddConfiguration(Settings("""{"Console":{"FormatterName":"json"}}"""))
    .AddSimpleConsole(o => o.SingleLine = true), f => f.CreateLogger("A").LogInformation("simple"));
Part("filters", b => b.AddConsole().AddFilter<ConsoleLoggerProvider>("X", LogLevel.Error)
    .AddFilter((category, level) => category == "Y" || level >= LogLevel.Critical), f =>
{
    f.CreateLogger("X").LogWarning("hidden");
    f.CreateLogger("X").LogError("shown");
    f.CreateLogger("Y").LogTrace("shown");
    f.CreateLogger("Z").LogError("hidden");
});
Console.WriteLine("== a provider's own logger");
using (var provider = new ServiceCollection().AddLogging(b => b.AddConsole()).BuildServiceProvider())
{
    ILogger log = provider.GetRequiredService<ILoggerProvider>().CreateLogger("Own");
    log.Log(LogLevel.None, "hidden");
    log.LogTrace("shown");
}
Part("text from outside", b => b.AddSimpleConsole(o => o.IncludeScopes = true), f =>
{
    ILogger log = f.CreateLogger("cat\u001Begory");
    using (log.BeginScope("scope\u001B[1m"))
        log.LogError("a\u001B[2J {Name}\tb" + Environment.NewLine + "c\u007F d\u0085 e\u009F f\0 g\u00A0h", "Bob\u001B[1;1H");
});
Part("arrays in scopes", b => b.AddSimpleConsole(o => o.IncludeScopes = true), f =>
{
    ILogger log = f.CreateLogger("Scopes");
    using (log.BeginScope("scope {A} {B}", new[] { "p", "q" })) Later(log, new[] { "p", "q" });
    using (log.BeginScope("none {A}", (object[]?)null)) Later(log, (string[]?)null);
});
Part("calls", b => b.AddConsole(), f =>
{
    ILogger log = f.CreateLogger("Calls");
    log.LogError(null, "null exception {A}", 5);
    log.LogError(null, "null exception");
    log.LogInformation(5, "id {A}", "x");
    log.LogInformation("array {A} {B}", new[] { "p", "q" });
    log.LogInformation("numbers {A}", new[] { 1, 2 });
    // One value, unless it is declared as an array.
    object[] pair = [5, "r"];
    log.LogInformation("array {A} {B}", pair);
    log.LogInformation("none {A}", (object[]?)null);
    log.LogInformation("one {A}", (object)pair);
    log.LogInformation("one {A}", (IEnumerable<object>)pair);
    using (log.BeginScope("one {A}", (object)pair)) log.LogInformation("one {A} {B}", (object)new[] { "p", "q" }, pair);
    log.LogInformation("seven {A}{B}{C}{D}{E}{F}{G}", 1, 2, 3, 4, 5, 6, 7);
    // Generic code doesn't know that its value is an array.
    Note(log, new[] { "p", "q" });
    Note(log, pair);
    Note(log, (string[]?)null);
    Note<object>(log, pair);
    All(log, new[] { "p", "q" });
    Texts(log, new[] { "p", "q" });
    log.LogInformation("none {A}", null);
    log.LogInformation("texts {A} {B}", ["p", "q"]);
    log.LogInformation("lists {A} {B}", new[] { new[] { 1, 2 }, new[] { 3 } });
    log.LogInformation(5, "id {A} {B}", new[] { "p", "q" });
    log.LogError(null, "null exception {A} {B}", new[] { "p", "q" });
    log.LogError(6, new Failed(), "both {A} {B}", pair);
    log.Log(LogLevel.Warning, "log {A} {B}", pair);
    log.Log(LogLevel.Warning, "log {A}", 1.5);
    log.LogInformation("{{x}} {A,-4}|{B:X4}|{{{A}}}", 1, 255, 3);
    log.LogInformation("null {A}", (string?)null);
    int? count = 5, unknown = null;
    decimal? price = 1.50m;
    log.LogInformation("nullable {A} {B} {C:F1} {D}", count, unknown, price, (LogLevel?)LogLevel.Error);
    log.LogInformation("enums {A} {B}", Stage.Sent, (Reply?)Reply.No);
    Note(log, Color.Red);
    Later(log, Rights.Read | Rights.Write);
    log.LogInformation("lists {A} {B}", new[] { Size.Small, Size.Large }, new List<Shape> { Shape.Round });
    log.LogInformation("seven {A}{B}{C}{D}{E}{F} {G}", 1, 2, 3, 4, 5, 6, new[] { Pet.Dog });
    Note(log, new[] { Month.May });
    All(log, new[] { Day.Monday });
    Wrap(log, new[] { Tree.Oak });
    Many(log, new[] { Fruit.Fig });
    All(log, [Rock.Slate]);
    Rest(log, Cloud.Cirrus);
    One(log, River.Rhine);
    var kept = new Kept<Metro>();
    kept.Add(Metro.Paris);
    kept.Dump(log);
#pragma warning disable CS0612, CS0618, X001
    Note(log, Older.Two);
    Note(log, Trial.Two);
    Past.Log(log);
#pragma warning restore CS0612, CS0618, X001
    Info(log, "info {A} {B}", new[] { Metal.Tin, Metal.Zinc }, Metal.Tin);
    log.LogInformation("own list {A}", new Birds { Bird.Owl });
    log.LogInformation("");
});
Part("colors", b => b.AddSimpleConsole(o => { o.ColorBehavior = LoggerColorBehavior.Enabled; o.SingleLine = true; })
    .SetMinimumLevel(LogLevel.Trace), f =>
{
    for (LogLevel level = LogLevel.Trace; level < LogLevel.None; level++) f.CreateLogger("C").Log(level, "color");
});

Console.WriteLine("== a provider of the program's own");
var own = new KeepProvider();
var services = new ServiceCollection();
services.AddLogging(b => b.AddProvider(own).AddFilter("Hidden", LogLevel.None));
services.AddScoped<Shop.Sender>();
using (var provider = services.BuildServiceProvider())
{
    using (var scope = provider.CreateScope()) scope.ServiceProvider.GetRequiredService<Shop.Sender>().Send(7);
    provider.GetRequiredService<ILoggerFactory>().CreateLogger("Hidden").LogCritical("hidden");
    var late = new KeepProvider();
    provider.GetRequiredService<ILoggerFactory>().AddProvider(late);
    provider.GetRequiredService<ILogger<Shop.Sender>>().LogInformation("both");
    Console.WriteLine($"late {late.Lines.Count}");
}
foreach (string line in own.Lines) Console.WriteLine(line);

Console.WriteLine("== a provider that fails");
own.Lines.Clear();
using (var factory = LoggerFactory.Create(b => b.AddProvider(new FailProvider()).AddProvider(own)))
{
    Try(() => factory.CreateLogger("F").LogInformation("kept by the other"));
    Try(() => factory.CreateLogger("F").BeginScope("seen by the other"));
}
foreach (string line in own.Lines) Console.WriteLine(line);
// Each is asked until one says yes, also after one that failed.
using (var factory = LoggerFactory.Create(b => b.AddProvider(new FailProvider(asked: "no answer")).AddProvider(new KeepProvider(enabled: false))
    .AddProvider(new FailProvider(asked: "none here")).AddProvider(new KeepProvider()).AddProvider(new FailProvider(asked: "not asked"))))
    Try(() => Console.WriteLine(factory.CreateLogger("F").IsEnabled(LogLevel.Information)));

// The rules decide, each once: not what the provider's IsEnabled says.
Console.WriteLine("== a filter that samples");
own.Lines.Clear();
int asked = 0;
using (var factory = LoggerFactory.Create(b => b.AddFilter(level => ++asked % 2 == 1).AddProvider(new KeepProvider(own.Lines, false))))
{
    ILogger log = factory.CreateLogger("S");
    for (int i = 0; i < 4; i++) log.LogInformation("sampled {I}", i);
    Console.WriteLine($"asked {asked}, enabled {log.IsEnabled(LogLevel.Information)}");
}
foreach (string line in own.Lines) Console.WriteLine(line);

// The providers and filters of now, not of when it was first logged.
Console.WriteLine("== a message logged again later");
own.Lines.Clear();
var first = new AgainProvider();
bool open = true;
using (var factory = LoggerFactory.Create(b => b.AddProvider(first).AddFilter(level => open)))
{
    ILogger log = factory.CreateLogger("L");
    log.LogInformation("kept {I}", 1);
    Action again = first.Again!;
    factory.AddProvider(own);
    first.To = log;
    again();
    open = false;
    again();
    Console.WriteLine($"first {first.Count}");
}
foreach (string line in own.Lines) Console.WriteLine(line);

Console.WriteLine("== a provider that is switched off");
own.Lines.Clear();
using (var factory = LoggerFactory.Create(b => b.AddProvider(own).AddFilter<KeepProvider>(null, LogLevel.None)))
using (factory.CreateLogger("O").BeginScope("off")) factory.CreateLogger("O").LogCritical("off");
foreach (string line in own.Lines) Console.WriteLine(line);

Console.WriteLine("== a factory without options");
own.Lines.Clear();
using (var factory = new LoggerFactory())
{
    factory.AddProvider(new KeepProvider(own.Lines));
    factory.CreateLogger("N").LogTrace("shown");
}
foreach (string line in own.Lines) Console.WriteLine(line);

var failure = new InvalidOperationException("cannot save",
    new System.IO.IOException("bad file", new FormatException("not a date")));
Part("nested exceptions", b => b.AddConsole(), f =>
{
    var log = f.CreateLogger("Orders");
    log.LogError(failure, "save");
    log.LogError(new ArgumentException(""), "empty");
});
Part("nested JSON", b => b.AddJsonConsole(), f => f.CreateLogger("Orders").LogError(failure, "save"));
Part("nested single line", b => b.AddSimpleConsole(o => o.SingleLine = true),
    f => f.CreateLogger("Orders").LogError(failure, "save"));

// A logger can pass messages on with a text of its own.
Part("another text", b => b.AddJsonConsole(o => o.IncludeScopes = true), f =>
{
    ILogger log = new Prefix(f.CreateLogger("T"));
    log.LogInformation("number {A} {B}", 1, "b");
    log.LogInformation("plain");
    log.LogError(new Failed(), "with an error {A}", 2);
    new Prefix(f.CreateLogger("T"), "").LogInformation("same {A}", 3);
    new Prefix(f.CreateLogger("T"), null).LogError(new Failed(), "none {A}", 4);
    new Prefix(f.CreateLogger("T"), null).LogError("not shown {A}", 5);
});
Part("another text, for people", b => b.AddConsole(), f => new Prefix(f.CreateLogger("T")).LogInformation("number {A}", 1));
Part("no formatter", b => b.AddConsole(), f =>
{
    ILogger log = new Prefix(f.CreateLogger("T"), none: true);
    Try(() => log.LogInformation("number {A}", 1));
    Try(() => log.LogDebug("off"));
    f.CreateLogger("T").LogInformation("after it");
});
Part("no state", b => b.AddConsole(), f => NoState(f.CreateLogger("N")));
Part("no state, JSON", b => b.AddJsonConsole(), f => NoState(f.CreateLogger("N")));

Console.WriteLine("== a provider that is added later");
own.Lines.Clear();
using (var factory = LoggerFactory.Create(b => b.AddProvider(own)))
{
    var log = factory.CreateLogger("A");
    factory.AddProvider(new FailProvider("closing failed"));
    factory.AddProvider(new KeepProvider(own.Lines));
    factory.CreateLogger("B");
    Console.WriteLine($"loggers made: {own.Made}");
}
foreach (string line in own.Lines) Console.WriteLine(line);

Console.WriteLine("== no logger");
NullLogger<int>.Instance.LogError("nothing");
new Shop.Sender(NullLogger<Shop.Sender>.Instance).Send(1);
Console.WriteLine(NullLoggerFactory.Instance.CreateLogger("x").IsEnabled(LogLevel.Critical));

Console.WriteLine("== numbers in another culture");
var before = System.Globalization.CultureInfo.CurrentCulture;
var comma = (System.Globalization.CultureInfo)before.Clone();
comma.NumberFormat.NumberDecimalSeparator = ",";
System.Globalization.CultureInfo.CurrentCulture = comma;
Console.WriteLine(1.5);
Part("lists", b => b.AddConsole(), f => f.CreateLogger("L").LogInformation("{A} {B} {C}", new[] { 1.5m, 2.5m }, new object?[] { DateTime.UnixEpoch, null, 1.5 }, 2.5));
System.Globalization.CultureInfo.CurrentCulture = before;

Console.WriteLine("== scopes across await");
await Flow();
Console.WriteLine("logging passed");

static IConfiguration Settings(string json) =>
    new ConfigurationBuilder().AddJsonStream(new MemoryStream(Encoding.UTF8.GetBytes(json))).Build();

static void Try(Action action)
{
    try { action(); }
    catch (Exception e) { Console.WriteLine(e.Message); }
}

static void NoState(ILogger log) =>
#if ZERO && !ZERO_DOTNET
    log.Log(LogLevel.Error, 3, null!, null, (_, _) => "failed");
#else
    log.Log<object?>(LogLevel.Error, 3, null, null, (_, _) => "failed");
#endif

static void Part(string title, Action<ILoggingBuilder> configure, Action<ILoggerFactory> run)
{
    Console.WriteLine("== " + title);
    using ILoggerFactory factory = LoggerFactory.Create(configure);
    run(factory);
}

static void Note<T>(ILogger log, T value) => log.LogInformation("note {A}", value);
static void All<T>(ILogger log, T[] values) => log.LogInformation("all {A}", values);
static void Texts<T>(ILogger log, T[] values) where T : class => log.LogInformation("texts {A} {B}", values);
static void Rest<T>(ILogger log, params T[] values) => log.LogInformation("rest {A}", values);
static void One<T>(ILogger log, T value) => log.LogInformation("one {A}", new[] { value });
static void Wrap<T>(ILogger log, T[] values) => Note(log, values);
static void Many<T>(ILogger log, T[] values) => log.LogInformation("many {A}{B}{C}{D}{E}{F} {G}", 1, 2, 3, 4, 5, 6, values);
static void Info(ILogger log, string message, params object[] values) => log.LogInformation(message, values);
static void Later<T>(ILogger log, T value) { using (log.BeginScope("later {A}", value)) Note(log, value); }

void Messages(string title, Action<ILoggingBuilder> add)
{
    Console.WriteLine("== " + title);
    string enabled;
    string? failed = null;
    using (var provider = new ServiceCollection().AddLogging(b => { b.AddConfiguration(levels); add(b); }).BuildServiceProvider())
    {
        var log = provider.GetRequiredService<ILogger<Shop.Orders>>();
        log.LogDebug("debug {A} and {B}", 1, "two");
        log.LogTrace("hidden");
        log.LogInformation("Order {Id} costs {Price:F2} at {When:yyyy-MM-dd} {{braces}} {Missing}", 7, 12.5, new DateTime(2026, 12, 27), null);
        log.LogInformation("list {Items} {Aligned,6}|{Left,-6}|", "1, 2", 5, "ab");
        log.LogWarning(new EventId(5, "Named"), "with id");
        log.LogCritical("line one" + Environment.NewLine + "line two"); // .NET indents after the system's line end only
        log.LogInformation("no values {Really}");
        log.LogInformation(null);
        using (log.BeginScope("request {Id}", 42))
        using (log.BeginScope("inner")) log.LogInformation("in a scope");
        log.LogInformation("after it");
        var factory = provider.GetRequiredService<ILoggerFactory>();
        var quiet = factory.CreateLogger("Shop.Quiet.Deep");
        quiet.LogWarning("hidden");
        quiet.LogError("shown");
        factory.CreateLogger("ShopX").LogDebug("shown");
        factory.CreateLogger("ShXStar.Y").LogTrace("hidden");
        factory.CreateLogger("Sh.Star").LogTrace("shown");
        factory.CreateLogger<Dictionary<string, Shop.Orders.Inner<int>>>().LogInformation("generic");
        factory.CreateLogger<Shop.Orders.Inner<int[]>>().LogInformation("nested");
        factory.CreateLogger<int[]>().LogInformation("array");
        enabled = $"{log.IsEnabled(LogLevel.Debug)} {log.IsEnabled(LogLevel.Trace)} {log.IsEnabled(LogLevel.None)} "
            + ReferenceEquals(factory.CreateLogger("a"), factory.CreateLogger("a"));
        try { log.LogInformation("{A} {B}", 1); }
        catch (Exception e) { failed = e.Message; }
    }
    Console.WriteLine(enabled);
    Console.WriteLine(failed ?? "nothing thrown");
}

static async Task Flow()
{
    using ILoggerFactory factory = LoggerFactory.Create(b => b.AddSimpleConsole(o => { o.IncludeScopes = true; o.SingleLine = true; }));
    ILogger log = factory.CreateLogger("Flow");
    using (log.BeginScope("outer"))
    {
        await Inner(log);
        log.LogInformation("back");
    }
    log.LogInformation("outside");
}

static async Task Inner(ILogger log)
{
    using (log.BeginScope("inner {N}", 1))
    {
        await Task.Delay(1);
        log.LogInformation("after a wait");
    }
}

// Each is only ever logged: its names must still be there.
// A custom exception without a built-in type name falls back to Message.
sealed class Failed() : Exception("failed") { public override string ToString() => Message; }

enum Stage { New, Sent }
enum Reply { Yes, No }
enum Color { Blue, Red }
enum Size { Small, Large }
enum Shape { Square, Round }
enum Pet { Cat, Dog }
enum Month { May = 5 }
enum Day { Sunday, Monday }
enum Tree { Elm, Oak }
enum Fruit { Pear, Fig }
enum Metal { Zinc, Tin }
enum Bird { Crow, Owl }
class Birds : List<Bird>;
enum Rock { Chalk, Slate }
enum Cloud { Cumulus, Cirrus }
enum River { Elbe, Rhine }
enum Metro { London, Paris }
[Obsolete("use Metro")] enum Older { One, Two }
[System.Diagnostics.CodeAnalysis.Experimental("X001")] enum Trial { One, Two }
[Obsolete("gone", error: true)] enum Gone { One, Two }
[Obsolete] static class Past { public static void Log(ILogger log) => log.LogInformation("gone {A}", Gone.Two); }
class Kept<T>
{
    readonly List<T> _items = new();
    public void Add(T item) => _items.Add(item);
    public void Dump(ILogger log) => log.LogInformation("kept {A}", _items);
}
[Flags] enum Rights { None, Read, Write }

class FailProvider(string? closing = null, string? asked = null) : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new Keep(categoryName, null, true, asked);
    public void Dispose() { if (closing != null) throw new InvalidOperationException(closing); }
}

/// <summary>Keeps its last message, to log it again.</summary>
class AgainProvider : ILoggerProvider, ILogger
{
    public Action? Again;
    public ILogger? To;
    public int Count;
    public ILogger CreateLogger(string categoryName) => this;
    public void Dispose() { }
    public bool IsEnabled(LogLevel logLevel) => true;

#if ZERO && !ZERO_DOTNET
    public IDisposable? BeginScope(object state) => null;
    public void Log(LogLevel logLevel, EventId eventId, LogValues state, Exception? exception,
        Func<LogValues, Exception?, string> formatter)
#else
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
#endif
    {
        Count++;
        Again = () => To!.Log(logLevel, eventId, state, exception, formatter);
    }
}

class Prefix(ILogger to, string? prefix = "mine: ", bool none = false) : ILogger
{
    public bool IsEnabled(LogLevel logLevel) => to.IsEnabled(logLevel);
#if ZERO && !ZERO_DOTNET
    public IDisposable? BeginScope(object state) => to.BeginScope(state);
    public void Log(LogLevel logLevel, EventId eventId, LogValues state, Exception? exception,
        Func<LogValues, Exception?, string> formatter)
#else
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => to.BeginScope(state);
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
#endif
        => to.Log(logLevel, eventId, state, exception, none ? null! : (s, e) => prefix == null ? null! : prefix + formatter(s, e));
}

class KeepProvider(List<string>? lines = null, bool enabled = true) : ILoggerProvider
{
    public readonly List<string> Lines = lines ?? new();
    public int Made;
    public ILogger CreateLogger(string categoryName)
    {
        Made++;
        return new Keep(categoryName, Lines, enabled);
    }
    public void Dispose() => Lines.Add("disposed");
}

class Keep(string category, List<string>? lines, bool enabled = true, string? asked = null) : ILogger
{
    public bool IsEnabled(LogLevel logLevel) => asked == null ? enabled : throw new InvalidOperationException(asked);

#if ZERO && !ZERO_DOTNET
    public IDisposable? BeginScope(object state) => Scope(state);
    public void Log(LogLevel logLevel, EventId eventId, LogValues state, Exception? exception,
        Func<LogValues, Exception?, string> formatter) => Write(logLevel, state, formatter(state, exception));
#else
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => Scope(state);
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter) => Write(logLevel, state, formatter(state, exception));
#endif

    IDisposable? Scope(object state)
    {
        if (lines == null) throw new InvalidOperationException("no scope here");
        lines.Add("scope " + state);
        return null;
    }

    void Write(LogLevel level, object? state, string text)
    {
        if (lines == null) throw new InvalidOperationException("the disk is full");
        lines.Add(category + " " + level + " " + text);
        foreach (var value in (IEnumerable<KeyValuePair<string, object?>>)state!) lines.Add("  " + value.Key + "=" + value.Value);
    }
}

namespace Shop
{
    class Orders { public class Inner<T> { } }

    class Sender(ILogger<Sender> log)
    {
        public void Send(int id)
        {
            using (log.BeginScope("order {Id}", id)) log.LogInformation("sent {Id}", id);
        }
    }
}
