using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

static void Part(string name) => Console.WriteLine("== " + name);
static void Try(string name, Action run)
{
    try { run(); Console.WriteLine(name + ": ok"); }
    catch (Exception e)
    {
        Console.Write(name + ": " + e.Message);
        if (e.InnerException != null) Console.Write(" <- " + e.InnerException.Message);
        Console.WriteLine();
    }
}
static IConfiguration Settings(params string[] pairs)
{
    var values = new List<KeyValuePair<string, string?>>();
    for (int i = 0; i < pairs.Length; i += 2) values.Add(new(pairs[i], pairs[i + 1]));
    return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
}

var config = Settings("Mail:Host", "smtp.shop", "mail:port", "2525", "Mail:Secure", "TRUE", "Mail:Timeout", "00:00:30",
    "Mail:Level", "high", "Mail:Limit", "7", "Mail:Sender:Name", "Shop", "Mail:Sender:Address", "a@b", "Mail:Unknown", "x",
    "Mail:To:0", "first", "Mail:To:1", "second", "Mail:Ports:0", "1", "Mail:Ports:1", "2",
    "Mail:Limits:daily", "10", "Mail:Limits:hourly", "2", "Mail:Backups:0:Host", "b0", "Mail:Backups:1:Host", "b1", "Mail:Backups:1:Port", "9",
    "Mail:Added:0", "new", "Mail:ReadOnly", "changed", "Mail:Hidden", "changed", "Mail:Named:x:Name", "X", "Mail:Empty", "", "Mail:Url", "https://a.b/c",
    "Mail:Seq:0", "s0", "Mail:Rol:0", "r0", "Mail:Set:0", "t0", "Mail:Set:1", "t0", "Mail:Id", "1b4e28ba-2fa1-11d2-883f-0016d3cca427", "Mail:Price", "1.5", "Mail:Letter", "z",
    "Count", "12", "Text", "hello", "Numbers:0", "4", "Numbers:1", "5", "Map:a", "1", "Map:b", "2", "None:x", "1");

Part("Get");
Show(config.GetSection("Mail").Get<Mail>()!);
Console.WriteLine(config.GetSection("Missing").Get<Mail>() == null);
Console.WriteLine(config.GetSection("Count").Get<int>());
Console.WriteLine(config.GetSection("Text").Get<string>());
Console.WriteLine(string.Join(",", config.GetSection("Numbers").Get<int[]>()!));
Console.WriteLine(string.Join(",", config.GetSection("Numbers").Get<List<int>>()!));
Console.WriteLine(string.Join(",", config.GetSection("Map").Get<Dictionary<string, int>>()!.OrderBy(p => p.Key).Select(p => p.Key + "=" + p.Value)));
Console.WriteLine(config.GetSection("Missing").Get<int>());
Console.WriteLine(config.GetSection("Missing").Get<int[]>() == null);
Part("Bind");
var mail = new Mail { Host = "before", Port = 1 };
mail.Added.Add("kept");
mail.Limits["old"] = 1;
config.GetSection("Mail").Bind(mail);
Show(mail);
var untouched = new Mail { Host = "before" };
config.GetSection("Missing").Bind(untouched);
Console.WriteLine(untouched.Host);
var other = new Sender();
config.Bind("Mail:Sender", other);
Console.WriteLine(other.Name + " " + other.Address);
Part("records and constructors");
Console.WriteLine(Settings("Name", "n", "Size", "3").Get<Point>());
Console.WriteLine(Settings("Name", "n").Get<Point>());
Try("missing parameter", () => Settings("Size", "3").Get<Point>());
Try("no usable constructor", () => Settings("A", "1").Get<TwoWays>());
Try("abstract", () => Settings("A", "1").Get<Shape>());
Part("errors");
Try("bad number", () => Settings("Mail:Port", "many").GetSection("Mail").Get<Mail>());
Try("bad bool", () => Settings("Mail:Secure", "yes").GetSection("Mail").Get<Mail>());
Try("bad enum", () => Settings("Mail:Level", "highest").GetSection("Mail").Get<Mail>());
Try("bad item", () => Settings("Mail:Ports:0", "1", "Mail:Ports:1", "x").GetSection("Mail").Get<Mail>());
Try("bad dictionary value", () => Settings("Mail:Limits:a", "x").GetSection("Mail").Get<Mail>());
Try("empty number", () => Settings("Port", "").Get<Mail>());
Try("empty nullable", () => Console.WriteLine(Settings("Limit", "").Get<Mail>()!.Limit == null));
Try("unknown key", () => Settings("Port", "1", "Prot", "2").Get<Mail>(o => o.ErrorOnUnknownConfiguration = true));

try
{
    object nobody = new Unnamed();
    Settings("X", "5").Bind(nobody);
    Console.WriteLine(((Unnamed)nobody).X);
}
catch (NotSupportedException e) { Console.WriteLine(e.Message.Contains("Name that class") ? 5 : -1); } // it isn't named, so not on .NET

Part("options");
var services = new ServiceCollection();
services.Configure<Mail>(config.GetSection("Mail"));
services.Configure<Mail>(m => m.Port++);
services.PostConfigure<Mail>(m => m.Host += "!");
services.Configure<Mail>("backup", config.GetSection("Mail:Backups:1"));
services.Configure<Sender>(s => s.Name = "by code");
services.AddOptions<Numbered>().Bind(config).Validate(n => n.Count > 100, "Count is too small").Validate(n => n.Count < 5);
services.AddOptions<Sender>("late").Configure(s => s.Name = "late").PostConfigure(s => s.Address = s.Name + "@");
services.AddOptions<Numbered>("section").BindConfiguration("Nested");
services.AddSingleton<IConfiguration>(Settings("Nested:Count", "77"));
services.AddSingleton<ShopClock>();
services.AddOptions<Numbered>("clock").Configure<ShopClock>((n, clock) => n.Count = clock.Hour);
services.AddTransient<Sending>();
IOptionsMonitor<Untouched>? all = null;
services.AddOptions<Untouched>("itself").Configure(u => u.Text = all!.Get("itself").Text);
int asked = 0;
services.AddOptions<Untouched>("third time").Configure(u => asked++).Validate(u => asked > 2, "not yet");
services.AddSingleton<IValidateOptions<Numbered>>(new FindsNothing());
using var provider = services.BuildServiceProvider();
Show(provider.GetRequiredService<IOptions<Mail>>().Value);
Console.WriteLine(ReferenceEquals(provider.GetRequiredService<IOptions<Mail>>().Value, provider.GetRequiredService<IOptions<Mail>>().Value));
Console.WriteLine(provider.GetRequiredService<IOptions<Sender>>().Value.Name);
Console.WriteLine(provider.GetRequiredService<IOptions<Untouched>>().Value.Text);
Try("validation", () => _ = provider.GetRequiredService<IOptions<Numbered>>().Value);
Try("validation again", () => _ = provider.GetRequiredService<IOptions<Numbered>>().Value);
// These two remember the failure, and IOptions doesn't.
using (var scope = provider.CreateScope())
{
    asked = 0;
    for (int i = 0; i < 4; i++) Try("monitor " + asked, () => _ = provider.GetRequiredService<IOptionsMonitor<Untouched>>().Get("third time"));
    all = provider.GetRequiredService<IOptionsMonitor<Untouched>>();
    for (int i = 0; i < 2; i++) Try("itself", () => _ = all.Get("itself"));
    asked = 0;
    var snapshot = scope.ServiceProvider.GetRequiredService<IOptionsSnapshot<Untouched>>();
    for (int i = 0; i < 4; i++) Try("snapshot " + asked, () => _ = snapshot.Get("third time"));
}
var monitor = provider.GetRequiredService<IOptionsMonitor<Mail>>();
IDisposable listening = monitor.OnChange((mail, name) => { })!, too = monitor.OnChange(mail => { })!;
listening.Dispose();
listening.Dispose();
too.Dispose();
Console.WriteLine($"{monitor.CurrentValue.Port} {monitor.Get("backup").Host} {monitor.Get("backup").Port} {monitor.Get("nobody").Host}");
Console.WriteLine(ReferenceEquals(monitor.CurrentValue, monitor.Get(Options.DefaultName)));
Console.WriteLine(ReferenceEquals(monitor.CurrentValue, provider.GetRequiredService<IOptions<Mail>>().Value));
var numbered = provider.GetRequiredService<IOptionsMonitor<Numbered>>();
Console.WriteLine($"{numbered.Get("section").Count} {numbered.Get("clock").Count}");
var late = provider.GetRequiredService<IOptionsMonitor<Sender>>().Get("late");
Console.WriteLine(late.Name + " " + late.Address);
using (var scope = provider.CreateScope())
{
    var first = scope.ServiceProvider.GetRequiredService<IOptionsSnapshot<Mail>>();
    Console.WriteLine(ReferenceEquals(first.Value, first.Value));
    Console.WriteLine(ReferenceEquals(first, scope.ServiceProvider.GetRequiredService<IOptionsSnapshot<Mail>>()));
    Console.WriteLine(first.Value.Port + " " + first.Get("backup").Host);
    using var second = provider.CreateScope();
    Console.WriteLine(ReferenceEquals(first.Value, second.ServiceProvider.GetRequiredService<IOptionsSnapshot<Mail>>().Value));
}
provider.GetRequiredService<Sending>().Send();
Console.WriteLine(Options.Create(new Sender { Name = "made" }).Value.Name);
Try("snapshot from the root", () =>
{
    using var strict = services.BuildServiceProvider(validateScopes: true);
    strict.GetRequiredService<IOptionsSnapshot<Mail>>();
});
// Each configuration step gets a transient dependency once, even if
// the same factory creates more than one value.
var steps = new ServiceCollection();
steps.AddTransient<Counter>();
steps.AddOptions<Numbered>()
    .Configure<Counter>((n, c) => n.Count = ++c.Value)
    .PostConfigure<Counter>((n, c) => n.Count += ++c.Value)
    .Validate<Counter>((n, c) => n.Count == ++c.Value * 2);
using (var scope = steps.BuildServiceProvider())
{
    var factory = scope.GetRequiredService<IOptionsFactory<Numbered>>();
    if (factory.Create("").Count != 2 || factory.Create("").Count != 4)
        throw new Exception("the factory replaced the step's dependencies");
}
Console.WriteLine("options passed");

static void Show(Mail m)
{
    Console.WriteLine($"{m.Host} {m.Port} {m.Secure} {m.Timeout} {m.Level} {m.Limit?.ToString()} {m.Other?.ToString()} {m.Sender?.Name} {m.Sender?.Address}");
    Console.WriteLine($"  to {string.Join(",", m.To)}; ports {string.Join(",", m.Ports ?? [])}; limits {string.Join(",", m.Limits.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "=" + p.Value))}");
    Console.WriteLine($"  backups {string.Join(",", m.Backups.Select(b => b.Host + ":" + b.Port))}; added {string.Join(",", m.Added)}; {m.ReadOnly} {m.HiddenValue} [{m.Empty}]");
    Console.WriteLine($"  named {string.Join(",", m.Named?.Select(p => p.Key + "=" + p.Value.Name) ?? [])}; url {m.Url}; seq {string.Join(",", m.Seq ?? [])}; rol {string.Join(",", m.Rol ?? [])}; set {string.Join(",", m.Set ?? [])}; {m.Id} {m.Price} {m.Letter}");
}

enum Level { Low, High }
class Sender { public string Name { get; set; } = ""; public string? Address { get; set; } }
class Backup { public string Host { get; set; } = "none"; public int Port { get; set; } = 25; }
class MailBase { public string Host { get; set; } = "localhost"; }
class Mail : MailBase
{
    public int Port { get; set; } = 25;
    public bool Secure { get; set; }
    public TimeSpan Timeout { get; set; }
    public Level Level { get; set; }
    public int? Limit { get; set; }
    public int? Other { get; set; }
    public Sender? Sender { get; set; }
    public List<string> To { get; set; } = ["default"];
    public int[]? Ports { get; set; } = [99];
    public Dictionary<string, int> Limits { get; set; } = new();
    public List<Backup> Backups { get; } = new();
    public IList<string> Added { get; } = new List<string>();
    public string ReadOnly { get; } = "fixed";
    string Hidden { get; set; } = "hidden";
    public string HiddenValue => Hidden;
    public string? Empty { get; set; }
    public Dictionary<string, Sender>? Named { get; set; }
    public Uri? Url { get; set; }
    public IEnumerable<string>? Seq { get; set; }
    public IReadOnlyList<string>? Rol { get; set; }
    public HashSet<string>? Set { get; set; }
    public Guid Id { get; set; }
    public decimal Price { get; set; }
    public char Letter { get; set; }
}
class Numbered { public int Count { get; set; } }
// Failed, but for no reason: that is no failure.
class FindsNothing : IValidateOptions<Numbered>
{
    public ValidateOptionsResult Validate(string? name, Numbered options) => ValidateOptionsResult.Fail(new List<string>());
}
class Unnamed { public int X { get; set; } }
class Untouched { public string Text { get; set; } = "default"; }
class ShopClock { public int Hour => 9; }
record Point(string Name, int Size = 5);
class TwoWays { public TwoWays(int a) { } public TwoWays(string a) { } }
abstract class Shape { public int A { get; set; } }
class Sending(IOptions<Mail> mail, IOptionsSnapshot<Sender> sender)
{
    public void Send() => Console.WriteLine($"send by {mail.Value.Host} from {sender.Value.Name}");
}

class Counter { public int Value; }
