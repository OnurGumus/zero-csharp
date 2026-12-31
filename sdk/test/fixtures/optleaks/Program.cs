// What options leave in memory, and whether what outlives a request is still
// there after it: a value is made when it is first asked for, which may be in
// a request, whose memory goes with it.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

for (int i = 0; i < Shop.First.Length; i++) Shop.First[i] = Task.RunOnThread(Shop.Request);
foreach (Task task in Shop.First) task.Wait();
for (int i = 0; i < 50; i++) Shop.Request();
long before = GC.GetTotalAllocatedBytes();
for (int i = 0; i < 2000; i++) Shop.Request();
long growth = (GC.GetTotalAllocatedBytes() - before) / 2000;
if (growth != 0) return Failed(growth + " bytes a request");

IOptionsMonitor<Mail> monitor = Shop.Provider.GetRequiredService<IOptionsMonitor<Mail>>();
if (Shop.Provider.GetRequiredService<IOptions<Mail>>().Value.To[1] != "second" || monitor.Get("other").Host != "smtp.shop other" ||
    monitor.CurrentValue.Limits["daily"] != 10) return Failed("a value went with its request");

// The name that a value keeps is its own: the request's went with it.
if (monitor.Get("named 1234").Name != "named 1234") return Failed("a name went with its request");

// Several threads fill one request's memory.
for (int i = 0; i < 300; i++)
{
    using var scope = Shop.Provider.CreateScope();
    Shop.Shared = scope.ServiceProvider;
    Task.WhenAll(Task.RunOnThread(Shop.Ask<Mail>), Task.RunOnThread(Shop.Ask<More>), Task.RunOnThread(Shop.AskAgain)).Wait();
    if (!Shop.IsFull(Shop.Shared.GetRequiredService<IOptionsSnapshot<Mail>>().Value) ||
        !Shop.IsFull(Shop.Shared.GetRequiredService<IOptionsSnapshot<More>>().Value)) return Failed("threads mixed up a request's memory");
    Shop.Shared = null!;
}

// An exception outlives the request it was thrown in.
Exception? kept = null;
using (var scope = Shop.Provider.CreateScope())
    for (int i = 0; i < 3; i++) // the snapshot remembers it
        try { _ = scope.ServiceProvider.GetRequiredService<IOptionsSnapshot<Broken>>().Value; }
        catch (Exception e) { kept = e; }
for (int i = 0; i < 50; i++) Shop.Request();
if (kept is not OptionsValidationException { Message: "never right" } wrong || string.Join(",", wrong.Failures) != "never right")
    return Failed("an exception went with its request");

// Reading a value leaves nothing. The first time makes what stays.
int ports = Ports();
before = GC.GetTotalAllocatedBytes();
for (int i = 0; i < 100; i++) ports += Ports();
if (ports != 2528 * 101 || GC.GetTotalAllocatedBytes() != before) return Failed("GetValue left something");

static int Ports() => Shop.Config.GetValue<int>("Mail:Port") + Shop.Config.GetValue("Mail:Nobody", 1) +
    (Shop.Config.GetValue<int?>("Mail:Port") == 2525 ? 1 : 0) + (Shop.Config.GetValue<DayOfWeek>("Mail:Day") == DayOfWeek.Friday ? 1 : 0);

// A value that is there can be read while another is made.
if (monitor.Get("waits").Port != 2526) return Failed("no value while another was made");
// On the heap, another one can be made too: each name has its own lock.
var services = new ServiceCollection();
services.Configure<Mail>("made", mail => mail.Port = 7);
services.Configure<Mail>("needs", mail =>
{
    int port = 0;
    Task.RunOnThread(() => { port = Shop.OnHeap!.Get("made").Port; }).Wait();
    mail.Port = port + 1;
});
Shop.OnHeap = services.BuildServiceProvider().GetRequiredService<IOptionsMonitor<Mail>>();
if (Shop.OnHeap.Get("needs").Port != 8) return Failed("no value made while another was");

// Nor does a full arena leave the container locked.
Arena full = Arena.Create(4096, throwOnOutOfMemory: true, maxCapacity: 1 << 17);
IOptionsMonitor<Mail> last;
unsafe // SAFETY: the arena stays
{
    using var objects = full.AllocateObjectsHere();
    last = Shop.Services().GetRequiredService<IOptionsMonitor<Mail>>();
    _ = last.CurrentValue;
    try { while (true) _ = new byte[8]; }
    catch (OutOfMemoryException) { }
}
if (!Shop.IsFull(last, "a name")) return Failed("more in a full arena");
if (!Task.RunOnThread(() => Shop.IsFull(last, "a name")).Result) return Failed("more in a full arena, on a thread");

// A failure leaves nothing locked.
for (int i = 0; i < 3; i++)
    try
    {
        _ = Shop.Provider.GetRequiredService<IOptions<Broken>>().Value;
        return Failed("no validation");
    }
    catch (OptionsValidationException e)
    {
        if (e.Message != "never right") return Failed(e.Message);
    }

Console.WriteLine($"options leave nothing behind {Shop.Seen}");
return 0;

static int Failed(string why)
{
    Console.WriteLine(why);
    return 1;
}

static class Shop
{
    internal static readonly ServiceProvider Provider = Services();
    // The first asks come from requests, and several at once.
    internal static readonly Task[] First = new Task[4];
    internal static int Seen;
    internal static IOptionsMonitor<Mail>? OnHeap;

    internal static IServiceProvider Shared = null!; // while its scope is open
    internal static readonly IConfiguration Config = Settings();

    internal static void Ask<T>() where T : class => _ = Shared.GetRequiredService<IOptionsSnapshot<T>>().Value;
    internal static void AskAgain()
    {
        for (int i = 0; i < 20; i++) Shared.GetRequiredService<Request>();
    }

    internal static bool IsFull(IOptionsMonitor<Mail> monitor, string name)
    {
        try { _ = monitor.Get(name); }
        catch (OutOfMemoryException) { return true; }
        return false;
    }

    internal static bool IsFull(Mail mail)
    {
        if (mail.Host != "smtp.shop" || mail.To.Count != 2 || mail.To[0] != "first" || mail.Limits["daily"] != 10 || mail.Lines.Count != 40) return false;
        for (int i = 0; i < 40; i++) if (mail.Lines[i] != "line " + i) return false;
        return true;
    }

    static IConfiguration Settings() => new ConfigurationBuilder().AddInMemoryCollection(new KeyValuePair<string, string?>[]
        {
            new("Mail:Host", "smtp.shop"), new("Mail:Port", "2525"), new("Mail:To:0", "first"), new("Mail:To:1", "second"),
            new("Mail:Limits:daily", "10"), new("Mail:Day", "Friday")
        }).Build();

    internal static ServiceProvider Services()
    {
        IConfiguration config = Settings();
        var services = new ServiceCollection();
        services.Configure<Mail>(config.GetSection("Mail"));
        services.AddOptions<Mail>("other").Bind(config.GetSection("Mail")).Configure(mail => mail.Host += " other");
        services.AddOptions<Broken>().Validate(broken => broken.Asked++ > 5, "never right");
        services.AddOptions<Mail>("waits").Configure(mail =>
        {
            int port = 0;
            Task.RunOnThread(() => { port = Provider!.GetRequiredService<IOptionsMonitor<Mail>>().Get("other").Port; }).Wait();
            mail.Port = port + 1;
        });
        services.AddOptions<More>().Bind(config.GetSection("Mail")).Configure(Write);
        services.PostConfigureAll<Mail>(Write);
        services.AddSingleton<IConfigureOptions<Mail>, Naming>();
        services.AddScoped<Request>();
        return services.BuildServiceProvider();
    }

    static void Write(Mail mail)
    {
        for (int i = 0; i < 40; i++) mail.Lines.Add("line " + i);
    }

    internal static void Request()
    {
        using var scope = Provider.CreateScope();
        if (!scope.ServiceProvider.GetRequiredService<Request>().IsRight()) throw new Exception("a wrong value");
        Interlocked.Increment(ref Seen);
    }
}

class Naming : IConfigureNamedOptions<Mail>
{
    public void Configure(string? name, Mail options) => options.Name = name;
    public void Configure(Mail options) => Configure(Options.DefaultName, options);
}

class More : Mail { }

class Mail
{
    public string? Name;
    public List<string> Lines = new();
    public string Host { get; set; } = "";
    public int Port { get; set; }
    public List<string> To { get; } = new();
    public Dictionary<string, int> Limits { get; set; } = new();
}

class Broken { public int Asked; }

class Request(IOptions<Mail> options, IOptionsSnapshot<Mail> snapshot, IOptionsMonitor<Mail> monitor)
{
    // Made in the request's memory, as all that a constructor makes.
    readonly string _name = "ot" + (snapshot.Value.Port == 2525 ? "her" : "");

    readonly string _named = "named " + 1234;

    // Without making anything: outside a constructor, it would stay on the heap.
    public bool IsRight()
    {
        Mail own = snapshot.Value;
        return own.Host == "smtp.shop" && own.To.Count == 2 && own.To[1] == "second" && own.Limits["daily"] == 10 &&
            options.Value.Port == 2525 && !ReferenceEquals(own, options.Value) &&
            snapshot.Get(_name).Host == "smtp.shop other" && monitor.Get(_name).Host == "smtp.shop other" &&
            monitor.Get(_named).Lines.Count == 40;
    }
}
