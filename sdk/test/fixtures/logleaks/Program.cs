// What a call to the logger leaves in memory, and whether threads cut each
// other's lines. Its log goes to standard output, its results to the other.
using System;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

ILogger text = LoggerFactory.Create(b => b.AddConsole()).CreateLogger("text");
ILogger json = LoggerFactory.Create(b => b.AddJsonConsole()).CreateLogger("json");
Measure.Growth("plain", text, 0, static (log, i) => log.LogInformation("no values"));
Measure.Growth("values", text, 0, static (log, i) => log.LogInformation("{I} {D} {S} {B}", i, i * 0.5, "text", true));
Measure.Growth("json", json, 0, static (log, i) => log.LogInformation("{I} {D} {S} {B}", i, i * 0.5, "text", true));
Measure.Growth("date", json, 0, static (log, i) => log.LogInformation("{T:yyyy-MM-dd} {G}", DateTime.UnixEpoch, default(Guid)));
Measure.Growth("exception", json, 0, static (log, i) => log.LogError(Measure.Error, "failed {I}", i));
// .NET 11.0 throws for these in JSON, its next version writes them as text.
Measure.Growth("no numbers", json, 0, static (log, i) => log.LogInformation("{D} {F}", double.NaN, float.NegativeInfinity));
// Only the Logger itself, not its category's name again.
Measure.Growth("own factory", text, 40, static (log, i) => new Logger<Measure>(Measure.Factory).LogDebug("hidden"));
Measure.Growth("hidden", text, 0, static (log, i) => log.LogDebug("hidden {I}", i));
Measure.Growth("unused scope", text, 0, static (log, i) => { using (log.BeginScope("request {I}", i)) { } });
Measure.Growth("native numbers", json, 0, static (log, i) => log.LogInformation("{I} {U} {H}", (nint)i, (nuint)7, (Half)1.5));
Measure.Growth("nobody", Microsoft.Extensions.Logging.Abstractions.NullLogger<Measure>.Instance, 0, static (log, i) =>
{
    using (log.BeginScope("request {I}", i)) log.LogInformation("{I} {S}", i, "text");
});
// The scope is made once, and written with each message.
ILogger inside = LoggerFactory.Create(b => b.AddJsonConsole(o => o.IncludeScopes = true)).CreateLogger("inside");
using (inside.BeginScope("request {Id} {Name}", 7, "seven"))
    Measure.Growth("json scope", inside, 0, static (log, i) => log.LogInformation("{I}", i));
// The exception itself is the caller's.
Measure.Growth("too few values", text, 1500, static (log, i) =>
{
    try { log.LogInformation("{A} {B}", i); }
    catch (InvalidOperationException) { return; }
    Console.Error.WriteLine("nothing thrown");
});

// The program's own code keeps what it makes, and it must still be there
// after the next calls have used the logger's memory again.
var order = new Order();
var lines = new Lines();
var bad = new OwnError();
string? asked = null;
var errors = new System.IO.StringWriter();
Console.Error.WriteLine("own code");
ILogger careful = LoggerFactory.Create(b => b.AddSimpleConsole(o => o.IncludeScopes = true)
    .AddFilter((name, category, level) => { asked ??= "asked for " + category + category!.Length; return true; })).CreateLogger("own");
ILogger strict = LoggerFactory.Create(b => b.AddJsonConsole(o => o.IncludeScopes = true)).CreateLogger("own");
foreach (ILogger log in (ILogger[])[careful, strict])
{
    using (log.BeginScope(new Order()))
    using (log.BeginScope("order {Order}", order))
        log.LogError(bad, "{Order} {Order:x} {Lines}", order, order, lines);
    for (int i = 0; i < 100; i++) log.LogInformation("{I} {Text}", i, "other text in the same memory");
}
System.IO.TextWriter normal = Console.Error;
Console.SetError(errors);
ILogger toWriter = LoggerFactory.Create(b => b.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Error)).CreateLogger("writer");
for (int i = 0; i < 20; i++) toWriter.LogError("error number {I} is longer than the writer's first array", i);
Console.SetError(normal);
Measure.Growth("error output put back", toWriter, 0, static (log, i) => log.LogError("{I} to the normal error output", i));
using var screen = new System.IO.StreamWriter(Console.OpenStandardError()) { AutoFlush = true };
screen.WriteLine($"{order.Text}|{order.Special}|{lines.Last}|{bad.Text}|{asked}");
string written = errors.ToString()!;
int found = 0;
for (int i = 0; i < 20; i++) if (written.Contains($"error number {i} is longer")) found++;
screen.WriteLine($"{found} errors in the writer");
Console.SetError(screen);
// A class whose text is always there leaves nothing.
Measure.Growth("own class", text, 0, static (log, i) => log.LogInformation("{A}", Fixed.Value));
Measure.Growth("array", text, 0, static (log, i) => log.LogInformation("{A}", Fixed.Numbers));

// A provider that is switched off doesn't cost the others anything.
Measure.Growth("disabled provider", LoggerFactory.Create(b => b.AddConsole().AddProvider(new Asked())
    .AddFilter<Asked>(null, LogLevel.None)).CreateLogger("one"), 0, static (log, i) => log.LogInformation("{I} {S}", i, "text"));

// Nor does one whose filter says no, for a message that is passed on.
var twice = new Twice();
twice.Next = LoggerFactory.Create(b => b.AddProvider(twice).AddProvider(new Asked()).AddFilter<Asked>(null, static level => false)).CreateLogger("one");
Measure.Growth("passed on", twice.Next, 0, static (log, i) => log.LogInformation("{I} {S}", i, "text"));
screen.WriteLine($"passed on {twice.Count > 0 && twice.Count % 2 == 0}");

// The console keeps nothing either way: taken from its provider, or from a factory.
var consoles = new ServiceCollection().AddLogging(b => b.AddConsole()).BuildServiceProvider();
Measure.Growth("console provider", consoles.GetRequiredService<ILoggerProvider>().CreateLogger("direct"), 0,
    static (log, i) => log.LogInformation("{I} {S}", i, "text"));

// A factory made in a scope goes with it, and so does its provider. An older one may keep its logger and the name.
var requests = new ServiceCollection().AddSingleton<Quiet>().AddScoped<Request>().AddScoped<OlderProvider>().BuildServiceProvider();
Measure.Growth("factory in a scope", text, 0, (log, i) =>
{
    using var scope = requests.CreateScope();
    scope.ServiceProvider.GetRequiredService<Request>();
});
Measure.Growth("factory with an older provider", text, 150, (log, i) =>
{
    using var scope = requests.CreateScope();
    scope.ServiceProvider.GetRequiredService<OlderProvider>();
});

// Objects older than a scope outlive what is made in it, also in one arena.
var work = Arena.Create();
Order early;
// SAFETY: the arena is only used again after the block, and early isn't.
unsafe { using (work.AllocateObjectsHere()) early = new Order(); }
using (careful.BeginScope(early)) Rounds.In(careful, work);
for (int i = 0; i < 100; i++) Rounds.Overwrite(work, i);
screen.WriteLine($"early {early.Text}");
// What a formatter makes is gone with the call, or with the arena.
var reader = new Reader();
ILogger read = LoggerFactory.Create(b => b.AddProvider(reader)).CreateLogger("one");
foreach (ILogger log in (ILogger[])[text, read])
{
    // One that adds to the messages and passes them on.
    ILogger adding = LoggerFactory.Create(b => b.AddProvider(new Adding(log))).CreateLogger("adding");
    Measure.Growth("added to", adding, 0, static (log, i) => log.LogInformation("{I} {S}", i, "text"));
    Measure.Growth("added to in an arena", adding, 0, (log, i) => Rounds.FormatPlain(log, work));
    ILogger prefixed = LoggerFactory.Create(b => b.AddProvider(new Prefixed(log))).CreateLogger("prefixed");
    Measure.Growth("prefixed", prefixed, 0, static (log, i) => log.LogInformation("{I} {S}", i, "text"));
    Measure.Growth("prefixed in an arena", prefixed, 0, (log, i) => Rounds.LogPlain(log, work, i));
    Measure.Growth("formatter", log, 0, (log, i) => Rounds.FormatPlain(log, work));
    Measure.Growth("formatter of the arena", log, 0, (log, i) => Rounds.FormatOwn(log, work, i));
}
// One that ended by an exception doesn't count any more.
try { Rounds.Throw(work); }
catch (ArgumentOutOfRangeException) { screen.WriteLine("caught"); }
Measure.Growth("after a throw", text, 0, (log, i) =>
{
    unsafe
    {
        work.Reset();
        using (work.AllocateObjectsHere()) log.LogInformation("{Order}", new Texts());
    }
});

// A provider that may keep a message gets one copy of a struct's text (4000 bytes), not two.
Measure.Growth("struct", LoggerFactory.Create(b => b.AddProvider(new Asked())).CreateLogger("one"), 6000, (log, i) =>
{
    unsafe
    {
        work.Reset();
        using (work.AllocateObjectsHere()) log.LogInformation("{Long}", new Long(new string('x', 2000)));
    }
});

using var provider = new ServiceCollection().AddLogging(b => b.AddConsole()).BuildServiceProvider();
ILogger shared = provider.GetRequiredService<ILogger<Measure>>();
var tasks = new Task[4];
for (int t = 0; t < tasks.Length; t++)
{
    int n = t;
    tasks[t] = Task.RunOnThread(() => { for (int i = 0; i < 1000; i++) shared.LogInformation("thread {N} {I}", n, i); });
}
Task.WaitAll(tasks);
Console.Error.WriteLine("logging leaves nothing behind");

sealed class Request
{
    public Request() => new LoggerFactory([new Quiet()]).CreateLogger("a category of this request").LogInformation("{A}", 1);
}

sealed class OlderProvider
{
    public OlderProvider(Quiet provider) => new LoggerFactory([provider]).CreateLogger("a category of this request").LogInformation("{A}", 1);
}

sealed class Quiet : ILoggerProvider
{
    public ILogger CreateLogger(string category) => new Named(category);
    public void Dispose() { }

    sealed class Named(string category) : ILogger, IKeepsNothing
    {
        public bool IsEnabled(LogLevel level) => category.Length > 0;
        public IDisposable? BeginScope(object state) => null;
        public void Log(LogLevel level, EventId id, LogValues state, Exception? exception, Func<LogValues, Exception?, string> formatter) { }
    }
}

/// <summary>Logs each message once more.</summary>
sealed class Twice : ILoggerProvider, ILogger, IKeepsNothing
{
    public ILogger? Next;
    public int Count;
    bool _inside;
    public ILogger CreateLogger(string categoryName) => this;
    public void Dispose() { }
    public bool IsEnabled(LogLevel logLevel) => true;
    public IDisposable? BeginScope(object state) => null;
    public void Log(LogLevel logLevel, EventId eventId, LogValues state, Exception? exception,
        Func<LogValues, Exception?, string> formatter)
    {
        Count++;
        if (_inside) return;
        _inside = true;
        Next!.Log(logLevel, eventId, state, exception, formatter);
        _inside = false;
    }
}

sealed class Fixed
{
    public static readonly Fixed Value = new();
    public static readonly object Numbers = new[] { 1, 2, 3 };
    public override string ToString() => "fixed";
}

sealed class Order : IFormattable
{
    static int s_count;
    readonly int _id = ++s_count;
    public string? Text, Special;
    public override string ToString() => Text ??= "order " + _id;
    public string ToString(string? format, IFormatProvider? culture) =>
        format == null ? ToString() : Special ??= "order " + _id + " as " + format;
}

sealed class Rounds
{
    public static void In(ILogger log, Arena work)
    {
        using var scope = Temporary.Open(work);
        log.LogInformation("in an arena with an older object");
    }
    // SAFETY, in all of these: nothing from the arena is used after the block.
    public static void FormatPlain(ILogger log, Arena work)
    {
        unsafe { work.Reset(); using (work.AllocateObjectsHere()) log.Log(LogLevel.Information, 1, null!, null, static (_, _) => "text " + 1.5); }
    }
    public static void LogPlain(ILogger log, Arena work, int i)
    {
        unsafe { work.Reset(); using (work.AllocateObjectsHere()) log.LogInformation("{I} {S}", i, "text"); }
    }
    public static void FormatOwn(ILogger log, Arena work, int i)
    {
        unsafe
        {
            work.Reset();
            using (work.AllocateObjectsHere())
            {
                string name = "name " + i;
                log.Log(LogLevel.Information, 1, null!, null, (_, _) => name + " of the arena");
            }
        }
    }
    public static void Throw(Arena work)
    {
        using var scope = Temporary.Open(work);
        string text = "";
        for (int n = 0; n < 40; n++) text += "xxxxxxxxxx";
        Console.WriteLine(text.Substring(text.Length + 1));
    }
    public static void Overwrite(Arena work, int i)
    {
        using (var scope = Temporary.Open())
        {
            string text = "";
            for (int n = 0; n < 40; n++) text += "xxxxxxxxxx" + i;
            if (text.Length == 0) Console.WriteLine("no text");
        }
        OverwriteArena(work, i);
    }
    static void OverwriteArena(Arena work, int i)
    {
        using var scope = Temporary.Open(work);
        string text = "";
        for (int n = 0; n < 40; n++) text += "xxxxxxxxxx" + i;
        if (text.Length == 0) Console.WriteLine("no text");
    }
}

/// <summary>Reads each message and keeps none.</summary>
sealed class Reader : ILoggerProvider, ILogger, IKeepsNothing
{
    public int Length;
    public ILogger CreateLogger(string categoryName) => this;
    public void Dispose() { }
    public bool IsEnabled(LogLevel logLevel) => true;
    public IDisposable? BeginScope(object state) => null;
    public void Log(LogLevel level, EventId id, LogValues state, Exception? exception, Func<LogValues, Exception?, string> formatter) =>
        Length = (formatter(state, exception) + level + id.Id).Length;
}

/// <summary>Puts a text before each message, for another logger, with a method of its own.</summary>
sealed class Prefixed(ILogger next) : ILoggerProvider, ILogger, IKeepsNothing
{
    readonly string _prefix = "[" + 1.5 + "] ";
    string Format(LogValues values, Exception? error) => _prefix + values;
    public ILogger CreateLogger(string categoryName) => this;
    public void Dispose() { }
    public bool IsEnabled(LogLevel logLevel) => true;
    public IDisposable? BeginScope(object state) => null;
    public void Log(LogLevel level, EventId id, LogValues state, Exception? exception, Func<LogValues, Exception?, string> formatter) =>
        next.Log(level, id, state, exception, Format);
}

/// <summary>The same with a lambda, which is an object for each message.</summary>
sealed class Adding(ILogger next) : ILoggerProvider, ILogger, IKeepsNothing
{
    public ILogger CreateLogger(string categoryName) => this;
    public void Dispose() { }
    public bool IsEnabled(LogLevel logLevel) => true;
    public IDisposable? BeginScope(object state) => null;
    public void Log(LogLevel level, EventId id, LogValues state, Exception? exception, Func<LogValues, Exception?, string> formatter) =>
        next.Log(level, id, state, exception, (values, error) => "[web] " + formatter(values, error));
}

sealed class Texts { public override string ToString() => "text " + 1.5; }

readonly record struct Long(string Text);

sealed class Asked : ILogger, ILoggerProvider
{
    public bool IsEnabled(LogLevel level) => true;
    public IDisposable? BeginScope(object state) => null;
    public void Log(LogLevel level, EventId id, LogValues state, Exception? exception, Func<LogValues, Exception?, string> formatter) { }
    public ILogger CreateLogger(string category) => this;
    public void Dispose() { }
}

sealed class Lines : System.Collections.IEnumerable
{
    public string? Last;
    public System.Collections.IEnumerator GetEnumerator()
    {
        for (int i = 0; i < 3; i++) yield return Last = "line " + i;
    }
}

sealed class OwnError : Exception
{
    public string? Text;
    public override string Message => Text ??= "own error " + 1.5;
}

class Measure
{
    public static readonly Exception Error = new Exception("bad");
    public static readonly ILoggerFactory Factory = new Same();

    sealed class Same : ILoggerFactory
    {
        public ILogger CreateLogger(string categoryName) => Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
        public void AddProvider(ILoggerProvider provider) { }
        public void Dispose() { }
    }

    public static void Growth(string name, ILogger log, long allowed, Action<ILogger, int> run)
    {
        for (int i = 0; i < 50; i++) run(log, i);
        long before = GC.GetTotalAllocatedBytes();
        for (int i = 0; i < 1000; i++) run(log, i);
        // The heap grows by blocks: less than one a call is none.
        long growth = (GC.GetTotalAllocatedBytes() - before) / 1000;
        if (growth <= allowed) return;
        Console.Error.WriteLine($"{name}: {growth} bytes a call");
        Environment.Exit(1);
    }
}
