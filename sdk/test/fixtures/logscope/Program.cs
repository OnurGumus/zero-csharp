// Logging inside a Temporary scope. Each value that comes from the scope must
// still be right for a provider that keeps it, after the scope's memory has
// been used again.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

var kept = new Kept();
ILoggerFactory both = LoggerFactory.Create(b => b.SetMinimumLevel(LogLevel.Debug).AddConsole().AddProvider(kept));
ILogger log = both.CreateLogger("both");
var problem = new InvalidOperationException("from before the scope");
for (int i = 1; i <= 3; i++) Work.Send(log, i, problem);
new Orders(both.CreateLogger<Orders>()).Send("Alice");
try { Work.Shorten(log, "4x"); }
catch (ArgumentOutOfRangeException e) { log.LogError(e, "Too short"); }
for (int i = 0; i < 100; i++) Work.Overwrite(i);
kept.Print();

// A scope of the container uses the same memory.
var services = new ServiceCollection().AddLogging(b => b.AddProvider(kept)).BuildServiceProvider();
kept.Clear();
using (var scope = services.CreateScope())
{
    ILogger inScope = scope.ServiceProvider.GetRequiredService<ILogger<Orders>>();
    string text = "order " + args.Length;
    inScope.LogInformation("{A} {B} {C} {D} {E} {F} {G}", text, 1, 2.5, 3m, State.Sent, DateTime.UnixEpoch.Year, text + "!");
}
for (int i = 0; i < 100; i++) Work.Overwrite(i);
kept.Print();

// The memory of an arena goes, too, and a text may come from a service's
// constructor, while new objects go to the heap.
kept.Clear();
var work = Arena.Create();
Work.InArena(log, work, 8);
// SAFETY: the arena is reused only after the block.
unsafe { using (work.OpenObjectScope()) Work.Struct(log, 8); }
for (int i = 0; i < 100; i++) Work.OverwriteArena(work, i);
var named = new ServiceCollection().AddLogging(b => b.AddProvider(kept)).AddScoped<Named>().BuildServiceProvider();
using (var scope = named.CreateScope())
{
    Named service = scope.ServiceProvider.GetRequiredService<Named>();
    service.Say();
    service.InArena(work);
}
for (int i = 0; i < 20; i++)
    using (var scope = named.CreateScope()) scope.ServiceProvider.GetRequiredService<Named>().Other(i);
kept.Print();

// A provider may live longer than a factory that a scoped service makes.
var makers = new ServiceCollection().AddSingleton<Remembers>().AddScoped<Maker>().BuildServiceProvider();
for (int i = 0; i < 20; i++)
    using (var scope = makers.CreateScope()) scope.ServiceProvider.GetRequiredService<Maker>();

// A scope of a logger without a factory, or with a factory of the program's.
kept.Clear();
var openers = new ServiceCollection().AddSingleton(kept).AddScoped<Opens>().BuildServiceProvider();
for (int i = 0; i < 20; i++)
    using (var scope = openers.CreateScope()) scope.ServiceProvider.GetRequiredService<Opens>().Later();
kept.PrintScopes();
kept.Print();

// A factory of the program's that keeps the loggers it makes for scoped services.
var keeper = new Keeper();
var askers = new ServiceCollection().AddSingleton(keeper).AddScoped<Asking>().BuildServiceProvider();
for (int i = 0; i < 20; i++)
    using (var scope = askers.CreateScope()) scope.ServiceProvider.GetRequiredService<Asking>();
for (int i = 0; i < 100; i++) Work.Overwrite(i);
keeper.Print();

// With an allocator of the program's own there is no arena to look in.
OwnAllocator.Log(LoggerFactory.Create(b => b.AddConsole()).CreateLogger("own"), problem);

// One that keeps nothing may pass a message on to a logger that does.
kept.Clear();
ILogger inner = LoggerFactory.Create(b => b.AddProvider(kept)).CreateLogger("inner");
ILogger forward = LoggerFactory.Create(b => b.AddProvider(new Forward(inner))).CreateLogger("forward");
Work.Send(forward, 9, problem);
for (int i = 0; i < 100; i++) Work.Overwrite(i);
kept.Print();

kept.Clear();
Work.Values(inner, 5);
Work.Overwrite(1);
kept.Print();

// The number of an event may come from the scope: it's only a number.
EventId last = Work.Event(new Random(1).Next(1) + 2);
Work.Overwrite(1);
Console.WriteLine($"event {last.Id}");

// Without a factory, too.
Work.Growth(Microsoft.Extensions.Logging.Abstractions.NullLogger<Orders>.Instance);
Work.Growth(new Logger<Orders>(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance));
var alone = new Counter();
Work.Growth(alone);
Console.WriteLine($"{alone.Messages} messages alone");

// A provider that says it keeps nothing leaves nothing behind.
var counter = new Counter();
ILogger counted = LoggerFactory.Create(b => b.AddProvider(counter)).CreateLogger("counted");
Work.Growth(counted);
Console.WriteLine($"{counter.Messages} messages, {counter.Length} characters");

// Nor does the console alone.
ILogger console = LoggerFactory.Create(b => b.AddConsole().AddFilter((name, category, level) => level > LogLevel.Debug)).CreateLogger("console");
Work.Growth(console);
Console.WriteLine("done");

enum State { New, Sent }
enum Step { First, Second } // only logged

static class Work
{
    static readonly EventId s_paid = new(7, "Paid");
    static readonly decimal s_price = 1.50m;
    static readonly Half s_half = (Half)1.5f;

    public static void Send(ILogger log, int id, Exception problem)
    {
        using var scope = Temporary.Open();
        string name = "order " + id;
        log.LogInformation("Sent {Name}", name);
        log.LogInformation("{Id} {State} {Price} {At}", id, State.Sent, s_price, DateTime.UnixEpoch);
        log.LogInformation("{A} {B} {C} {D} {E}", (nint)id, (nuint)7, s_half, (int?)id, (decimal?)null);
        log.LogWarning(problem, "Failed {Name}", name);
        log.Log(LogLevel.Error, s_paid, "Paid " + name);
        log.LogInformation(new EventId(id, "Event " + name), "With id");
        log.LogDebug(5, "Number {Id:D3}", id);
        int? count = id, unknown = null;
        Step? step = Step.Second;
        log.LogInformation("{Count} {Unknown} {Step} {Next}", count, unknown, step, id == 1 ? Step.First : step);
        if (log.IsEnabled(LogLevel.Trace)) log.LogTrace("Hidden {Name}", name);
    }

    static readonly (int X, int Y) s_position = (7, 8);

    sealed class Item
    {
        public decimal Price { get; } = 2.5m;
        public State State { get; } = State.Sent;
        public int? Count { get; } = 3;
        public DateTime At = DateTime.UnixEpoch;
        public LogLevel Level = LogLevel.Warning;
        public int Id = 4;
        public nint Handle = 9;
        public (int X, int Y) Position = s_position;
    }

    // Values of the scope's objects are no addresses.
    public static void Values(ILogger log, int id)
    {
        using var scope = Temporary.Open();
        var item = new Item();
        string text = "item " + id;
        var ids = new List<int> { id, 6 };
        var days = new List<DateTime> { item.At };
        log.Log(item.Level, item.Id, "{Text} {Price} {State} {Count} {At}", text, item.Price, item.State, item.Count, item.At);
        log.LogInformation("{Length} {Ids} {First} {Day} {Id} {Maybe}", text.Length, ids.Count, ids[0], days[0], (nint)item.Id, (int?)ids[1]);
        var states = new List<State> { State.Sent };
        int? code = (int)item.State;
        log.LogInformation((int)item.State, "{Code} {Handle} {Other} {Listed} {Maybe}", (int)item.State, item.Handle, code, (long)states[0], (nint?)item.Handle);
        foreach (State state in states) log.LogInformation("{State} {Code}", state, (int)state);
        int joined = 0;
        if (id > 0) joined = (int)item.State;
        nint handle = id > 0 ? item.Handle : 0;
        var row = new[] { State.New, State.Sent };
        log.LogInformation(1000 + (int)item.State, "{Joined} {Handle} {Flags} {X} {Row}", joined, handle, (int)(item.State & State.Sent), item.Position.X, (int)row[1]);
        for (int i = 0; i < row.Length; i++) log.LogInformation("{Code}", (int)row[i]);
        var counts = new Dictionary<string, int>();
        ref int slot = ref CollectionsMarshal.GetValueRefOrAddDefault(counts.GetAlternateLookup<ReadOnlySpan<char>>(), text.AsSpan(0, 4), out _);
        unsafe { fixed (int* p = &slot) *p += 3; }
        log.LogInformation("{Count}", counts["item"]);
    }

    // What fails in the scope is logged after it, by the caller.
    public static void Shorten(ILogger log, string code)
    {
        using var scope = Temporary.Open();
        string text = code + "2";
        log.LogInformation("Reading {Text}", text);
        log.LogInformation("Shortened {Text}", text.Substring(9));
    }

    public static void Struct(ILogger log, int id) => log.LogInformation("Paid {Sum}", new Money(id * 1.5m, "euro " + id));

    public static void InArena(ILogger log, Arena work, int id)
    {
        using var scope = Temporary.Open(work);
        string name = "order " + id;
        log.LogInformation("In an arena: {Name} {Id}", name, id);
    }

    public static void OverwriteArena(Arena work, int i)
    {
        using var scope = Temporary.Open(work);
        string text = "";
        for (int n = 0; n < 40; n++) text += "xxxxxxxxxx" + i;
        if (text.Length == 0) Console.WriteLine("no text");
    }

    public static void Overwrite(int i)
    {
        using var scope = Temporary.Open();
        string text = "";
        for (int n = 0; n < 40; n++) text += "xxxxxxxxxx" + i;
        if (text.Length == 0) Console.WriteLine("no text");
    }

    public static void Growth(ILogger log)
    {
        for (int i = 0; i < 50; i++) Round(log, i);
        long before = GC.GetTotalAllocatedBytes();
        for (int i = 0; i < 1000; i++) Round(log, i);
#if !ZERO_DOTNET
        // The heap grows by blocks: less than one a call is none.
        long growth = (GC.GetTotalAllocatedBytes() - before) / 1000;
        if (growth != 0) Console.WriteLine($"{growth} bytes a call");
#endif
    }

    public static void Round(ILogger log, int i)
    {
        using var scope = Temporary.Open();
        string name = "round " + i;
        log.LogInformation("{Name} {I}", name, i);
        if (log.IsEnabled(LogLevel.Debug)) log.LogDebug("hidden {Name}", name);
        log.LogDebug("hidden {Name}", name);
    }

    sealed class Sale { public int Kind, Number; }
    static EventId s_kind, s_numbered;

    public static EventId Event(int kind)
    {
        using (var scope = Temporary.Open())
        {
            var sale = new Sale { Kind = kind, Number = 40 };
            s_kind = sale.Kind;
            s_numbered = new EventId(sale.Number, "number");
        }
        return s_kind.Id + s_numbered.Id;
    }

#if VALUE
    public static void Refused(ILogger log)
    {
        using var scope = Temporary.Open();
        log.LogInformation("{Order}", Line.Last);
    }
#elif MANY
    public static void Refused(ILogger log)
    {
        using var scope = Temporary.Open();
        log.LogInformation("{A} {B} {C} {D} {E} {F} {G}", 1, 2, 3, 4, 5, 6, 7);
    }
#elif DIRECT
    public static void Refused(ILogger log, LogValues values)
    {
        using var scope = Temporary.Open();
        log.Log(LogLevel.Information, new EventId(1), values, null, (v, e) => "text");
    }
#elif BEGIN
    public static void Refused(ILogger log)
    {
        using var scope = Temporary.Open();
        using var open = log.BeginScope("order {Id}", 1);
        log.LogInformation("in it");
    }
#elif ENABLED
    public static void Refused(ILogger log)
    {
        using var scope = Temporary.Open();
        if (log.IsEnabled(LogLevel.Debug)) log.LogDebug("hidden");
    }
#elif INHERITED || DEFAULT || BASE || GENERICBASE
    public static void Refused(ILogger log)
    {
        using var scope = Temporary.Open();
        if (log.IsEnabled(LogLevel.Debug)) log.LogDebug("hidden");
    }
#elif GENERIC
    public static void Refused<T>(ILogger log, T value)
    {
        using var scope = Temporary.Open();
        log.LogInformation("{Value}", value);
    }
#elif EVENTNUMBER || EVENTMADE
    static EventId s_event;

    // Nor does it stop being one as the number of an event.
    public static unsafe void Refused(ILogger log)
    {
        using var scope = Temporary.Open();
        var box = new Box();
        fixed (int* p = &box.Value)
        {
#if EVENTNUMBER
            s_event = (int)p;
#else
            s_event = new EventId((int)p, "address");
#endif
        }
    }

    class Box { public int Value; }
#elif ADDRESSLOGGED || ADDRESSNULLABLE || ADDRESSEVENT || ADDRESSNAMED || ADDRESSPASSED
    static void Pass(ILogger log, long number) => log.LogInformation("{Number}", number);

    // A provider's copy of an address outlives what it points to.
    public static unsafe void Refused(ILogger log)
    {
        using var scope = Temporary.Open();
        var box = new Box();
        fixed (int* p = &box.Value)
        {
#if ADDRESSLOGGED
            log.LogInformation("{Value} {Address}", box.Value, (nint)p);
#elif ADDRESSNULLABLE
            long next = box.Value == 0 ? (long)p + 4 : 0;
            log.LogInformation("{Address}", (long?)next);
#elif ADDRESSEVENT
            log.LogInformation((int)p, "address");
#elif ADDRESSNAMED
            log.LogInformation(new EventId((int)p, "box " + "name"), "address");
#else
            Pass(log, (long)p);
#endif
        }
    }

    class Box { public int Value; }
#elif ADDRESSENTRY || ADDRESSLATER
    // Nor is the address of a dictionary's number one to keep.
    public static unsafe void Refused(ILogger log)
    {
        using var scope = Temporary.Open();
        string line = "abc " + "def";
        var counts = new Dictionary<string, int>();
        ref int slot = ref CollectionsMarshal.GetValueRefOrAddDefault(counts.GetAlternateLookup<ReadOnlySpan<char>>(), line.AsSpan(0, 3), out _);
#if ADDRESSLATER
        log.LogInformation("ends the use of the entry");
#endif
        fixed (int* p = &slot) log.LogInformation("{Address}", (nint)p);
    }
#elif ADDRESS || ADDRESSLOCAL
    static long? s_kept;

    // An address of the scope's memory stays one in a nullable number.
    public static unsafe void Refused(ILogger log)
    {
        using var scope = Temporary.Open();
        var box = new Box();
        fixed (int* p = &box.Value)
        {
#if ADDRESS
            s_kept = (long)p;
#else
            long address = (long)p;
            long? kept = address;
            log.LogInformation("{Address} {Kept}", address, kept);
            s_kept = kept;
#endif
        }
    }

    class Box { public int Value; }
#endif
}

sealed class Line { public static readonly Line Last = new(); }

/// <summary>Keeps its first logger for good, although each message is done with when Log returns.</summary>
sealed class Remembers : ILoggerProvider
{
    ILogger? _first;
    public ILogger CreateLogger(string category) => _first ??= new Titled(category);
    public void Dispose() { }

    sealed class Titled(string category) : ILogger, IKeepsNothing
    {
        public bool IsEnabled(LogLevel level) => true;
        public IDisposable? BeginScope(object state) => null;
        public void Log(LogLevel level, EventId id, LogValues state, Exception? exception, Func<LogValues, Exception?, string> formatter) =>
            Console.WriteLine(category + ": " + formatter(state, exception));
    }
}

sealed class Maker
{
    static int s_count;
    public Maker(Remembers provider)
    {
        int number = ++s_count;
        var factory = new LoggerFactory([provider]);
        ILogger log = factory.CreateLogger("category made in scope " + number);
        if (number is 1 or 20) log.LogInformation("Logged in scope {Number}", number);
    }
}

sealed class Asking
{
    public Asking(Keeper keeper) => new Logger<Asking>(keeper).LogInformation("asked");
}

sealed class Keeper : ILoggerFactory
{
    readonly List<Named> _made = new();
    public ILogger CreateLogger(string categoryName)
    {
        foreach (Named one in _made) if (one.Name == categoryName) return one;
        var made = new Named(categoryName);
        _made.Add(made);
        return made;
    }
    public void AddProvider(ILoggerProvider provider) { }
    public void Dispose() { }
    public void Print() { foreach (Named one in _made) Console.WriteLine($"{one.Name} {one.Messages}"); }

    sealed class Named(string name) : ILogger, IKeepsNothing
    {
        public string Name => name;
        public int Messages;
        public IDisposable? BeginScope(object state) => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log(LogLevel level, EventId id, LogValues state, Exception? exception, Func<LogValues, Exception?, string> formatter) => Messages++;
    }
}

sealed class Opens
{
    static int s_count;
    readonly ILogger? _log;
    readonly string _text = "text " + ++s_count + " made in the scope";
    public Opens(Kept kept)
    {
        if (s_count != 1) return;
        kept.BeginScope("direct {Text} {Number}", _text, s_count + 1.5);
        kept.BeginScope("array {Text} {Other}", new object[] { _text, s_count + 2.5 });
        ILogger log = _log = new Logger<Opens>(new Plain(kept));
        log.BeginScope(_text + " {Number}", s_count + 3.5);
        log.BeginScope((object)(_text + " as it is"));
        log.Log(LogLevel.Warning, new EventId(5, _text + "!"), new LogValues(_text + " {Number}", s_count + 4.5), null,
            static (values, _) => "own " + values);
    }

    // New objects go to the heap here, but the text is still the scope's.
    public void Later() => _log?.Log(LogLevel.Information, new EventId(8, _text), null!, null, static (_, _) => "no values");

    sealed class Plain(ILogger logger) : ILoggerFactory
    {
        public ILogger CreateLogger(string category) => logger;
        public void AddProvider(ILoggerProvider provider) { }
        public void Dispose() { }
    }
}

static class OwnAllocator
{
    static unsafe void* Allocate(void* context, nuint size)
    {
        // SAFETY: new zeroed memory of the size asked for, which is never freed.
        unsafe { return System.Runtime.InteropServices.NativeMemory.AllocZeroed(size); }
    }

    public static void Log(ILogger log, Exception problem)
    {
        // SAFETY: Allocate has no context, and the heap is back at the end.
        unsafe { System.Runtime.ObjectAllocator.Set(&Allocate, null); }
        log.LogError(problem, "With an allocator of its own");
        unsafe { System.Runtime.ObjectAllocator.Set(null, null); }
    }
}

sealed class Named(ILogger<Named> log, ILoggerFactory factory)
{
    static int s_count;
    readonly string _name = "name " + ++s_count;
    // Made in the scope's memory, and used when objects go to the heap again.
    readonly object _number = s_count * 1.5, _native = (nint)s_count;
    readonly string _category = "category " + s_count;
    readonly Money _sum = new(s_count, "pound " + s_count);
    readonly Entry _entry = new(s_count * 2.5);
    readonly bool _logged = s_count == 1 && FromConstructor(log);
    // The message, its text and its box are all in the scope's memory.
    static bool FromConstructor(ILogger log)
    {
        log.Log(LogLevel.Information, 7, new LogValues("Its own {Text} {Number}", "text " + s_count, s_count + 1.5), null,
            static (state, _) => state.ToString());
        // Without a state, there are still the event's name and the formatter's text to keep.
        log.Log(LogLevel.Information, new EventId(8, "event " + s_count), null!, null, static (_, _) => "made by the formatter " + s_count);
        return true;
    }
    public void Say()
    {
        log.LogInformation("From a service: {Name} {Number} {Native}", _name, _number, _native);
        log.LogInformation("Paid {Sum}", _sum);
        log.LogInformation("A box in a struct: {Entry}", _entry);
        factory.CreateLogger(_category).LogInformation("In a category of a service");
    }
    // Two structs in one arena, and the text in another.
    public void InArena(Arena work)
    {
        // SAFETY: the arena is reused only after the block.
        unsafe { using (work.OpenObjectScope()) log.LogInformation("In two arenas: {Entry}", new Entry(new Money(1, _name))); }
    }
    public void Other(int i) { if (i == 19) factory.CreateLogger("category 1").LogInformation("In the same category"); if (_name == "name " + i) log.LogInformation("{Name} again", _name); }
}

sealed class Orders(ILogger<Orders> log)
{
    public void Send(string name)
    {
        using var scope = Temporary.Open();
        string text = name + "'s order";
        log.LogInformation("Sent {Order}", text);
    }
}

// No logger, so asking a logger in a scope doesn't run this.
sealed class Screen
{
    string _asked = "";
    public bool IsEnabled(LogLevel level) { _asked = "asked for " + level; return _asked.Length > 0; }
}

// Only what overrides the method can run.
abstract class Leveled : ILogger
{
    public abstract bool IsEnabled(LogLevel level);
    public IDisposable? BeginScope(object state) => null;
    public void Log(LogLevel level, EventId id, LogValues state, Exception? exception, Func<LogValues, Exception?, string> formatter) { }
}
sealed class Always : Leveled, IKeepsNothing { public override bool IsEnabled(LogLevel level) => true; }

// Methods of the same name that aren't the logger's, so a scope may ask it.
class Features<T>
{
    string _asked = "";
    public bool IsEnabled(T feature) { _asked = "asked for " + feature; return true; }
    public bool IsEnabled<TOther>(TOther feature, int more = 0) { _asked = "asked for " + more; return true; }
    public bool IsEnabled<TOther>(TOther feature) { _asked = "asked for another"; return true; }
}
sealed class WithFeatures : Features<string>, ILogger, IKeepsNothing
{
    public bool IsEnabled(LogLevel level) => true;
    public IDisposable? BeginScope(object state) => null;
    public void Log(LogLevel level, EventId id, LogValues state, Exception? exception, Func<LogValues, Exception?, string> formatter) { }
}

#if GENERICBASE
// The method takes a T.
class Remembers<T>
{
    string _asked = "";
    public bool IsEnabled(T level) { _asked = "asked for " + level; return true; }
}
class Between<TOther, TLevel> : Remembers<TLevel> { }
class Closed : Between<string, LogLevel>, ILogger
{
    public IDisposable? BeginScope(object state) => null;
    public void Log(LogLevel level, EventId id, LogValues state, Exception? exception, Func<LogValues, Exception?, string> formatter) { }
}
#endif

#if BASE
// The method is from a class that isn't a logger.
class Asks
{
    string _asked = "";
    public bool IsEnabled(LogLevel level) { _asked = "asked for " + level; return true; }
}
class Late : Asks, ILogger
{
    public IDisposable? BeginScope(object state) => null;
    public void Log(LogLevel level, EventId id, LogValues state, Exception? exception, Func<LogValues, Exception?, string> formatter) { }
}
#endif

#if INHERITED
// It isn't an ILogger by its own list of interfaces.
class Curious : NoLog
{
    string _asked = "";
    public override bool IsEnabled(LogLevel level) { _asked = "asked for " + level; return true; }
}
abstract class NoLog : ILogger
{
    public abstract bool IsEnabled(LogLevel level);
    public IDisposable? BeginScope(object state) => null;
    public void Log(LogLevel level, EventId id, LogValues state, Exception? exception, Func<LogValues, Exception?, string> formatter) { }
}
#endif

#if DEFAULT
interface ICurious : ILogger
{
    static string s_asked = "";
    bool ILogger.IsEnabled(LogLevel level) { s_asked = "asked for " + level; return true; }
}
#endif

/// <summary>Keeps every message and its values, as an in-memory log or a queue to a file does.</summary>
/// <summary>A struct with a box.</summary>
record struct Entry(object Number) { public override string ToString() => "entry " + Number; }
record struct Money(decimal Amount, string Unit) { public override string ToString() => Amount + " " + Unit; }
interface IAppLogger : ILogger { }
sealed class Kept : ILoggerProvider, IAppLogger
{
    readonly List<(LogLevel, EventId, LogValues, string, Exception?)> _calls = new();

    public ILogger CreateLogger(string category) => this;
    public void Dispose() { }
    readonly List<object> _scopes = new();
    public IDisposable? BeginScope(object state) { _scopes.Add(state); return null; }
    public void PrintScopes() { foreach (object state in _scopes) Console.WriteLine("scope: " + state); }
#if ENABLED
    string _asked = "";
    public bool IsEnabled(LogLevel level) { _asked = "asked for " + level; return true; }
#else
    public bool IsEnabled(LogLevel level) => true;
#endif
    public void Log(LogLevel level, EventId id, LogValues state, Exception? exception, Func<LogValues, Exception?, string> formatter) =>
        _calls.Add((level, id, state, formatter(state, exception), exception));

    public void Clear() => _calls.Clear();

    public void Print()
    {
        for (int i = 0; i < _calls.Count; i++)
        {
            var (level, id, state, text, exception) = _calls[i];
            Console.WriteLine($"{level} {id.Id}/{id.Name} {text} " + exception?.Message);
            for (int n = 0; n < state?.Count; n++) Console.WriteLine("  " + state[n].Key + "=" + state[n].Value);
        }
    }
}

/// <summary>As a provider that writes to a file: it is done with a message when Log returns.</summary>
sealed class Counter : ILoggerProvider, ILogger
#if !ZERO_DOTNET
    , IKeepsNothing
#endif
{
    public int Messages, Length;

    public ILogger CreateLogger(string category) => this;
    public void Dispose() { }
    public IDisposable? BeginScope(object state) => null;
    public bool IsEnabled(LogLevel level) => true;

    public void Log(LogLevel level, EventId id, LogValues state, Exception? exception, Func<LogValues, Exception?, string> formatter)
    {
        Messages++;
        Length += (level + " " + formatter(state, exception)).Length;
    }
}

sealed class Forward(ILogger inner) : ILoggerProvider, ILogger
#if !ZERO_DOTNET
    , IKeepsNothing
#endif
{
    public ILogger CreateLogger(string category) => this;
    public void Dispose() { }
    public IDisposable? BeginScope(object state) => null;
    public bool IsEnabled(LogLevel level) => true;
    public void Log(LogLevel level, EventId id, LogValues state, Exception? exception, Func<LogValues, Exception?, string> formatter) =>
        inner.Log(level, id, state, exception, formatter);
}
