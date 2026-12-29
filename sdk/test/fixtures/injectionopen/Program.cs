// Registrations by Type, open generic ones included. The same source builds
// against Microsoft's package on .NET, and the test compares the outputs.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Stores;

interface IRepo<T> { string Name { get; } }
class Repo<T> : IRepo<T> { public string Name => "repo"; }
class Other<T> : IRepo<T> { public string Name => "other"; }
class Exact : IRepo<int> { public string Name => "exact"; }
class Cache<T>(IRepo<T> repo) { public string Text => "cache of " + repo.Name; }
class All<T>(IEnumerable<IRepo<T>> repos)
{
    public string Text { get { string text = ""; foreach (var repo in repos) text += repo.Name + " "; return text; } }
}
class Uses(Cache<string> cache, All<double> all) { public string Text => cache.Text + ", " + all.Text; }
class Captive(IRepo<int> repo) { public string Text => repo.Name; }
class Maybe(IRepo<byte>? repo = null) { public string Text => repo?.Name ?? "none"; }

interface IPair<A, B> { string Name { get; } }
class Pair<A, B> : IPair<A, B> { public string Name => "pair"; }
class Swapped<A, B> : IPair<B, A> { public string Name => "swapped"; }

class OnlyStruct<T> : IRepo<T> where T : struct { public string Name => "struct"; }
class OnlyClass<T> : IRepo<T> where T : class { public string Name => "class"; }
class OnlyNew<T> : IRepo<T> where T : new() { public string Name => "new"; }
class OnlyAnimal<T> : IRepo<T> where T : IAnimal { public string Name => "animal"; }
class OnlyDog<T> : IRepo<T> where T : Dog { public string Name => "dog"; }
class OnlySame<T> : IRepo<T> where T : IEquatable<T> { public string Name => "same"; }
class OnlySorted<T> : IRepo<T> where T : IComparable<T> { public string Name => "sorted"; }
class OnlyList<T> : IRepo<T> where T : IEnumerable<IAnimal> { public string Name => "list"; }
class OnlyPlain<T> : IRepo<T> where T : unmanaged { public string Name => "plain"; }
interface IAnimal { }
class Dog : IAnimal { }
class Puppy(int age) : Dog { public int Age => age; }
struct Bee : IAnimal { }

class Base<T> { public virtual string Name => "base"; }
class Derived<T> : Base<T> { public override string Name => "derived"; }

class Outer
{
    public interface INested<T> { string Name { get; } }
    public class Nested<T> : INested<T> { public string Name => "nested"; }
}

class LoopA<T>(LoopB<T> b) { public LoopB<T> B => b; }
class LoopB<T>(LoopA<T> a) { public LoopA<T> A => a; }

class Counted<T>(IRepo<T> repo) : IDisposable
{
    readonly List<int> _items = [1, 2, 3];
    public int Count => _items.Count + repo.Name.Length;
    public void Dispose() => Interlocked.Increment(ref Program.Closed);
}

// Asks in its own code, not in its constructor.
interface IAudit<T> { string Text { get; } }
class Audit<T>(IServiceProvider provider) : IAudit<T>
{
    public string Text => "audits " + provider.GetRequiredService<IRepo<T>>().Name + " " + Later()();
    Func<int> Later() => () => { int n = 0; foreach (var repo in provider.GetServices<IRepo<List<T>>>()) n++; return n; };
}

// Each method returns a longer type. Nothing calls them: reading them all would take for ever.
class Parser<T>
{
    public Parser<List<T>> Many() => new();
    public Parser<T[]> Array() => new();
    public Parser<(T, T)> Twice() => new();
    public virtual Parser<(T, T, T, T, T)> Five() => new();
    public Parser<IRepo<T>> Store() => new();
    public string Name(IServiceProvider provider) => provider.GetRequiredService<IRepo<T>>().Name;
}
interface IBatches<T> { string Name { get; } }
class Batches<T>(IRepo<List<T>> repo) : IBatches<T>
{
    public string Name => "batches of " + repo.Name;
}

interface ILevel<T> { string Name { get; } }
class Level<T>(ILevel<List<T>> next) : ILevel<T> { public string Name => "level, " + next.Name; }
class LastLevel : ILevel<List<List<int>>> { public string Name => "last"; }

// The code of an interface that nothing names.
interface IAsks { string Run(IServiceProvider provider); }
interface IAsks<T> : IAsks { string IAsks.Run(IServiceProvider provider) => provider.GetRequiredService<IRepo<T>>().Name; }
class Asks : IAsks<decimal> { }

class Grid<T> : ISource<T[,]> { public string Name => "grid"; }
// (Zero mode can't make such an array, so nothing can register one.)
class Cells<T>(T[,] cells) { public int Count => cells == null ? 0 : 1; }
interface IJob { static abstract string Run(IServiceProvider provider); }
class Job<T> : IJob { public static string Run(IServiceProvider provider) => provider.GetRequiredService<IRepo<T>>().Name; }
interface IHandler<T> where T : allows ref struct { string Name { get; } }
class Handler<T> : IHandler<T> { public string Name => "handler"; }
class SpanHandler : IHandler<ReadOnlySpan<byte>> { public string Name => "span handler"; }
interface ISource<T> { string Name { get; } }
interface IMap<T, U> { string Name { get; } }
class Map<T, U> : IMap<T, U> where T : U { public string Name => "map"; }

static class Early
{
    public static readonly string Name;
    static Early() => Name = LibraryDefaults.Name;
}

interface INode<in T> { }
class Node : INode<INode<Node>> { }

class Unrelated { }
class UnrelatedOpen<T> { }
class NeedsPair(IPair<int, string> pair) { public string Text => pair.Name; }

readonly struct Point(IRepo<int> repo) : IAnimal { public override string ToString() => "point " + repo.Name; }
struct NoConstructor : IAnimal { }
readonly struct Small<T>(IRepo<T> repo) : IPlace<T> { public string Name => "small " + repo.Name; }
interface IPlace<T> { string Name { get; } }

class Table { public Table(ReadOnlySpan<byte> bytes) => Length = bytes.Length; public int Length { get; } }

static class Program
{
    public static int Closed;

    static void Case(string name, Func<string> run)
    {
        string text;
        try { text = run(); }
        catch (ArgumentException e) { text = "ArgumentException: " + e.Message; }
        // .NET's AggregateException for several is an InvalidOperationException here.
        catch (Exception e) { text = "failed: " + e.Message; }
        Console.WriteLine(name + ": " + text);
    }

    static ServiceProvider Build(Action<IServiceCollection> add, bool validate = false)
    {
        var services = new ServiceCollection();
        add(services);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = validate, ValidateScopes = validate });
    }

    static string Names<T>(IEnumerable<IRepo<T>> repos)
    {
        string text = "";
        foreach (var repo in repos) text += (text == "" ? "" : ",") + repo.Name;
        return text;
    }

    // The types come from the callers.
    static void Register(IServiceCollection services, Type service, Type implementation) =>
        services.AddSingleton(service, implementation);

    static IServiceCollection AddExact<T>(IServiceCollection services) => services.AddSingleton(typeof(IRepo<T>), typeof(Repo<T>));
    static IServiceCollection AddPair<TService, TImplementation>(IServiceCollection services) =>
        services.AddSingleton(typeof(TService), typeof(TImplementation));

    static string Go<TJob>(IServiceProvider provider) where TJob : IJob => TJob.Run(provider);
    static T Resolve<T>(IServiceProvider provider) where T : notnull => provider.GetRequiredService<T>();

    static string With<T>(Type implementation)
    {
        using var provider = Build(s => s.AddSingleton(typeof(IRepo<>), implementation));
        return Names(provider.GetServices<IRepo<T>>());
    }

    static void Lifetimes()
    {
        Case("singleton", () =>
        {
            using var p = Build(s => s.AddSingleton(typeof(IRepo<>), typeof(Repo<>)));
            return p.GetRequiredService<IRepo<int>>().Name + " " + p.GetRequiredService<IRepo<string>>().Name + " " +
                ReferenceEquals(p.GetRequiredService<IRepo<int>>(), p.GetRequiredService<IRepo<int>>());
        });
        Case("scoped", () =>
        {
            using var p = Build(s => s.AddScoped(typeof(IRepo<>), typeof(Repo<>)), true);
            using var a = p.CreateScope();
            using var b = p.CreateScope();
            var x = a.ServiceProvider.GetRequiredService<IRepo<int>>();
            return ReferenceEquals(x, a.ServiceProvider.GetRequiredService<IRepo<int>>()) + " " +
                ReferenceEquals(x, b.ServiceProvider.GetRequiredService<IRepo<int>>());
        });
        Case("scoped from the root", () =>
        {
            using var p = Build(s => s.AddScoped(typeof(IRepo<>), typeof(Repo<>)), true);
            return p.GetRequiredService<IRepo<int>>().Name;
        });
        Case("transient", () =>
        {
            using var p = Build(s => s.AddTransient(typeof(IRepo<>), typeof(Repo<>)));
            return "" + ReferenceEquals(p.GetRequiredService<IRepo<int>>(), p.GetRequiredService<IRepo<int>>());
        });
        Case("captive", () => { using var p = Build(s => { s.AddScoped(typeof(IRepo<>), typeof(Repo<>)); s.AddSingleton<Captive>(); }, true); return "built"; });
        Case("disposed", () =>
        {
            Closed = 0;
            using (var p = Build(s => { s.AddSingleton(typeof(IRepo<>), typeof(Repo<>)); s.AddScoped(typeof(Counted<>)); }))
            using (var scope = p.CreateScope())
                scope.ServiceProvider.GetRequiredService<Counted<int>>();
            return "" + Closed;
        });
    }

    static void Order()
    {
        Case("last open", () => { using var p = Build(s => { s.AddSingleton(typeof(IRepo<>), typeof(Repo<>)); s.AddSingleton(typeof(IRepo<>), typeof(Other<>)); }); return p.GetRequiredService<IRepo<int>>().Name; });
        Case("exact, open", () => { using var p = Build(s => { s.AddSingleton<IRepo<int>, Exact>(); s.AddSingleton(typeof(IRepo<>), typeof(Repo<>)); }); return p.GetRequiredService<IRepo<int>>().Name + " of " + Names(p.GetServices<IRepo<int>>()); });
        Case("open, exact", () => { using var p = Build(s => { s.AddSingleton(typeof(IRepo<>), typeof(Repo<>)); s.AddSingleton<IRepo<int>, Exact>(); }); return p.GetRequiredService<IRepo<int>>().Name + " of " + Names(p.GetServices<IRepo<int>>()); });
        Case("mixed", () =>
        {
            using var p = Build(s =>
            {
                s.AddSingleton(typeof(IRepo<>), typeof(Repo<>));
                s.AddScoped<IRepo<int>, Exact>();
                s.AddTransient(typeof(IRepo<>), typeof(Other<>));
                s.AddSingleton<IRepo<int>>(_ => new Exact());
                s.AddSingleton(typeof(IRepo<>), typeof(Repo<>));
            });
            using var scope = p.CreateScope();
            return scope.ServiceProvider.GetRequiredService<IRepo<int>>().Name + " of " + Names(scope.ServiceProvider.GetServices<IRepo<int>>());
        });
        Case("same object", () =>
        {
            using var p = Build(s => { s.AddSingleton(typeof(IRepo<>), typeof(Other<>)); s.AddSingleton(typeof(IRepo<>), typeof(Repo<>)); });
            IRepo<int>? last = null;
            foreach (var repo in p.GetServices<IRepo<int>>()) last = repo;
            return "" + ReferenceEquals(last, p.GetRequiredService<IRepo<int>>());
        });
        Case("try", () =>
        {
            var s = new ServiceCollection();
            s.TryAddSingleton(typeof(IRepo<>), typeof(Repo<>));
            s.TryAddSingleton(typeof(IRepo<>), typeof(Other<>));
            s.TryAddSingleton<IRepo<int>, Exact>();
            using var p = s.BuildServiceProvider();
            return s.Count + " " + p.GetRequiredService<IRepo<int>>().Name + " " + p.GetRequiredService<IRepo<long>>().Name;
        });
    }

    static void Requests()
    {
        Case("the class itself", () => { using var p = Build(s => s.AddSingleton(typeof(Repo<>))); return p.GetRequiredService<Repo<int>>().Name; });
        Case("a base class", () => { using var p = Build(s => s.AddSingleton(typeof(Base<>), typeof(Derived<>))); return p.GetRequiredService<Base<int>>().Name; });
        Case("nested", () => { using var p = Build(s => s.AddSingleton(typeof(Outer.INested<>), typeof(Outer.Nested<>))); return p.GetRequiredService<Outer.INested<int>>().Name; });
        Case("two parameters", () => { using var p = Build(s => s.AddSingleton(typeof(IPair<,>), typeof(Pair<,>))); return p.GetRequiredService<IPair<int, string>>().Name; });
        Case("needs others", () =>
        {
            using var p = Build(s => { s.AddSingleton(typeof(IRepo<>), typeof(Repo<>)); s.AddSingleton(typeof(IRepo<>), typeof(Other<>)); s.AddSingleton(typeof(Cache<>)); s.AddSingleton(typeof(All<>)); s.AddSingleton<Uses>(); }, true);
            return p.GetRequiredService<Uses>().Text;
        });
        Case("optional, there", () => { using var p = Build(s => { s.AddSingleton(typeof(IRepo<>), typeof(Repo<>)); s.AddSingleton<Maybe>(); }); return p.GetRequiredService<Maybe>().Text; });
        Case("optional, missing", () => { using var p = Build(s => s.AddSingleton<Maybe>()); return p.GetRequiredService<Maybe>().Text; });
        Case("by type", () => { using var p = Build(s => s.AddSingleton(typeof(IRepo<>), typeof(Repo<>))); return ((IRepo<int>)p.GetService(typeof(IRepo<int>))!).Name; });
        Case("from a helper", () => { using var p = Build(s => Register(s, typeof(IRepo<>), typeof(Repo<>))); return Resolve<IRepo<ushort>>(p).Name; });
        Case("arrays and nested arguments", () => { using var p = Build(s => s.AddSingleton(typeof(IRepo<>), typeof(Repo<>))); return p.GetRequiredService<IRepo<int[]>>().Name + " " + p.GetRequiredService<IRepo<IRepo<int>>>().Name; });
        Case("none", () => { using var p = Build(s => s.AddSingleton(typeof(IRepo<>), typeof(Repo<>))); return "" + (p.GetService<IPair<int, int>>() == null) + Names(p.GetServices<IRepo<int>>()); });
        Case("not registered", () => { using var p = Build(s => { }); return p.GetRequiredService<IRepo<int>>().Name; });
        Case("missing need", () => { using var p = Build(s => s.AddSingleton(typeof(Cache<>)), true); return p.GetRequiredService<Cache<int>>().Text; });
        Case("two arguments, one swapped class", () => { using var p = Build(s => s.AddSingleton(typeof(IPair<,>), typeof(Swapped<,>))); return p.GetRequiredService<IPair<int, int>>().Name; });
    }

    static void InCode()
    {
        Case("asked in its code", () => { using var p = Build(s => { s.AddSingleton(typeof(IRepo<>), typeof(Repo<>)); s.AddSingleton(typeof(IAudit<>), typeof(Audit<>)); }); return p.GetRequiredService<IAudit<sbyte>>().Text; });
        Case("generic registration", () => { using var p = Build(s => AddExact<Puppy>(s)); return p.GetRequiredService<IRepo<Puppy>>().Name + (p.GetService<IRepo<Bee>>() == null); });
        Case("both types from the caller", () => { using var p = Build(s => AddPair<IRepo<uint>, Other<uint>>(s)); return p.GetRequiredService<IRepo<uint>>().Name; });
        Case("only the library asks", () => { using var p = Build(s => s.AddStores()); using var scope = p.CreateScope(); return scope.ServiceProvider.NameOfLibraryStore() + ", " + scope.ServiceProvider.NameOfStore<Bee>(); });
        Case("ends in an exact one", () => { using var p = Build(s => { s.AddSingleton(typeof(ILevel<>), typeof(Level<>)); s.AddSingleton<ILevel<List<List<int>>>, LastLevel>(); }); return p.GetRequiredService<ILevel<int>>().Name; });
        Case("only what is called", () => { using var p = Build(s => s.AddSingleton(typeof(IRepo<>), typeof(Repo<>))); return new Parser<short>().Name(p); });
        Case("needs a longer one", () => { using var p = Build(s => { s.AddSingleton(typeof(IRepo<>), typeof(Repo<>)); s.AddSingleton(typeof(IBatches<>), typeof(Batches<>)); }); return p.GetRequiredService<IBatches<int>>().Name; });
        Case("in an interface's code", () => { using var p = Build(s => s.AddSingleton(typeof(IRepo<>), typeof(Repo<>))); IAsks asks = new Asks(); return asks.Run(p); });
        Case("an array of T in its interface", () => { using var p = Build(s => { s.AddSingleton(typeof(Grid<>)); s.AddSingleton(typeof(IRepo<>), typeof(Repo<>)); }); return p.GetRequiredService<Grid<int>>().Name + " " + p.GetRequiredService<IRepo<int>>().Name; });
        Case("an array of T in its constructor", () => { using var p = Build(s => s.AddSingleton(typeof(Cells<>))); return "" + p.GetRequiredService<Cells<int>>().Count; });
        Case("in a static abstract method", () => { using var p = Build(s => s.AddSingleton(typeof(IRepo<>), typeof(Repo<>))); return Go<Job<char>>(p); });
        Case("a service of a span", () => { using var p = Build(s => s.AddSingleton(typeof(IHandler<>), typeof(Handler<>))); IHandler<ReadOnlySpan<byte>> own = new SpanHandler(); return p.GetRequiredService<IHandler<int>>().Name + " " + own.Name; });
        Case("delegates", () => { Func<int> make = () => 7; Action act = () => { }; using var p = Build(s => { s.AddSingleton(typeof(Func<int>), make); s.AddSingleton(typeof(Action), (object)act); s.AddSingleton(typeof(IRepo<>), typeof(Repo<>)); }); return p.GetRequiredService<Func<int>>()() + " " + (p.GetRequiredService<Action>() == act) + (typeof(Func<>) == typeof(Action)); });
        Case("nullables", () => { using var p = Build(s => s.AddSingleton(typeof(IMap<,>), typeof(Map<,>))); return p.GetRequiredService<IMap<int?, int?>>().Name + " " + p.GetRequiredService<IMap<int, ValueType>>().Name; });
        Case("not a value type", () => { using var p = Build(s => s.AddSingleton(typeof(IMap<,>), typeof(Map<,>))); return p.GetRequiredService<IMap<string, ValueType>>().Name; });
        Case("types that can't be services", () => { using var p = Build(s => { if (s.GetType() != typeof(void) && s.GetType() != typeof(System.Text.Json.Utf8JsonReader)) s.AddSingleton(typeof(IRepo<int>), typeof(Exact)); }); return p.GetRequiredService<IRepo<int>>().Name; });
        Case("a library that doesn't name the container", () => { using var p = Build(s => s.AddStores()); using var scope = p.CreateScope(); return Shops.Shop.Describe(scope.ServiceProvider); });
        Case("an interface of itself", () => { using var p = Build(s => { s.AddSingleton(typeof(INode<INode<Node>>), typeof(Node)); s.AddSingleton(typeof(INode<Node>), _ => new Unrelated()); }); return "" + (p.GetRequiredService<INode<INode<Node>>>() is Node); });
        Case("a struct", () => { using var p = Build(s => { s.AddSingleton(typeof(IRepo<>), typeof(Repo<>)); s.AddSingleton(typeof(IAnimal), typeof(Point)); }, true); return p.GetRequiredService<IAnimal>() + " " + ReferenceEquals(p.GetRequiredService<IAnimal>(), p.GetRequiredService<IAnimal>()); });
        Case("an open struct", () => { using var p = Build(s => { s.AddSingleton(typeof(IRepo<>), typeof(Repo<>)); s.AddSingleton(typeof(IPlace<>), typeof(Small<>)); }); return p.GetRequiredService<IPlace<int>>().Name; });
        Case("a struct without a constructor", () => { using var p = Build(s => s.AddSingleton(typeof(IAnimal), typeof(NoConstructor))); return "" + p.GetRequiredService<IAnimal>(); });
        Case("an object of a class that can't be made", () => { using var p = Build(s => s.Add(new ServiceDescriptor(typeof(Table), new Table([1, 2])))); return "" + p.GetRequiredService<Table>().Length; });
        Case("a string", () => { using var p = Build(s => s.AddSingleton(typeof(string), "text")); return p.GetRequiredService<string>(); });
        Case("a span's type", () => { Span<int> span = [1, 2]; return typeof(Span<>).IsGenericTypeDefinition + " " + span.Length; });
    }

    static void Mismatches()
    {
        Case("swapped", () => { using var p = Build(s => s.AddSingleton(typeof(IPair<,>), typeof(Swapped<,>))); return "" + p.GetService<IPair<int, string>>(); });
        Case("swapped in a list", () => { using var p = Build(s => { s.AddSingleton(typeof(IPair<,>), typeof(Pair<,>)); s.AddSingleton(typeof(IPair<,>), typeof(Swapped<,>)); }); int n = 0; foreach (var pair in p.GetServices<IPair<int, string>>()) n++; return "" + n; });
        Case("swapped, then right", () => { using var p = Build(s => { s.AddSingleton(typeof(IPair<,>), typeof(Swapped<,>)); s.AddSingleton(typeof(IPair<,>), typeof(Pair<,>)); }); return p.GetRequiredService<IPair<int, string>>().Name; });
        Case("needs a swapped one", () => { using var p = Build(s => { s.AddSingleton(typeof(IPair<,>), typeof(Swapped<,>)); s.AddSingleton<NeedsPair>(); }, true); return p.GetRequiredService<NeedsPair>().Text; });
        Case("unrelated, open", () => { using var p = Build(s => s.AddSingleton(typeof(IRepo<>), typeof(UnrelatedOpen<>))); return "" + p.GetService<IRepo<int>>(); });
        Case("unrelated", () => { using var p = Build(s => s.AddSingleton(typeof(IRepo<int>), typeof(Unrelated))); return "" + p.GetService(typeof(IRepo<int>)); });
        Case("unrelated, validated", () => { using var p = Build(s => s.AddSingleton(typeof(IRepo<int>), typeof(Unrelated)), true); return "built"; });
        Case("unrelated in a list", () => { using var p = Build(s => { s.AddSingleton(typeof(IRepo<int>), typeof(Exact)); s.AddSingleton(typeof(IRepo<int>), typeof(Unrelated)); }); return Names(p.GetServices<IRepo<int>>()); });
        Case("an unrelated object", () => { using var p = Build(s => s.AddSingleton(typeof(IRepo<int>), new Unrelated())); return "" + p.GetService(typeof(IRepo<int>)); });
        Case("an unrelated object in a list", () => { using var p = Build(s => { s.AddSingleton(typeof(IRepo<int>), typeof(Exact)); s.AddSingleton(typeof(IRepo<int>), new Unrelated()); }); return Names(p.GetServices<IRepo<int>>()); });
        Case("an object of a derived class", () => { using var p = Build(s => { s.AddSingleton(typeof(Dog), new Puppy(3)); s.AddSingleton(typeof(int), 5); }, true); return p.GetRequiredService<Dog>().GetType() == typeof(Puppy) ? "puppy " + p.GetService(typeof(int)) : "dog"; });
        Case("as object", () => { using var p = Build(s => s.AddSingleton(typeof(object), typeof(Unrelated))); return "" + (p.GetRequiredService<object>() is Unrelated); });
    }

    static void Constraints()
    {
        Case("struct", () => With<int>(typeof(OnlyStruct<>)) + "|" + With<string>(typeof(OnlyStruct<>)) + "|" + With<int?>(typeof(OnlyStruct<>)));
        Case("class", () => With<int>(typeof(OnlyClass<>)) + "|" + With<string>(typeof(OnlyClass<>)) + "|" + With<int[]>(typeof(OnlyClass<>)));
        Case("new", () => With<int>(typeof(OnlyNew<>)) + "|" + With<Dog>(typeof(OnlyNew<>)) + "|" + With<Puppy>(typeof(OnlyNew<>)) + "|" + With<IAnimal>(typeof(OnlyNew<>)));
        Case("interface", () => With<Bee>(typeof(OnlyAnimal<>)) + "|" + With<Puppy>(typeof(OnlyAnimal<>)) + "|" + With<IAnimal>(typeof(OnlyAnimal<>)) + "|" + With<int>(typeof(OnlyAnimal<>)));
        Case("base", () => With<Puppy>(typeof(OnlyDog<>)) + "|" + With<Dog>(typeof(OnlyDog<>)) + "|" + With<string>(typeof(OnlyDog<>)));
        Case("itself", () => With<int>(typeof(OnlySame<>)) + "|" + With<Dog>(typeof(OnlySame<>)));
        Case("sorted", () => With<int>(typeof(OnlySorted<>)) + "|" + With<string>(typeof(OnlySorted<>)) + "|" + With<Dog>(typeof(OnlySorted<>)) + "|" + With<int?>(typeof(OnlySorted<>)));
        Case("list", () => With<Dog[]>(typeof(OnlyList<>)) + "|" + With<List<Dog>>(typeof(OnlyList<>)) + "|" + With<IReadOnlyList<Puppy>>(typeof(OnlyList<>)) + "|" + With<Bee[]>(typeof(OnlyList<>)) + "|" + With<List<int>>(typeof(OnlyList<>)));
        Case("unmanaged", () => With<int>(typeof(OnlyPlain<>)) + "|" + With<Bee>(typeof(OnlyPlain<>)) + "|" + With<KeyValuePair<int, string>>(typeof(OnlyPlain<>)) + "|" + With<string>(typeof(OnlyPlain<>)));
        Case("one that can't", () => { using var p = Build(s => { s.AddSingleton(typeof(IRepo<>), typeof(Repo<>)); s.AddSingleton(typeof(IRepo<>), typeof(OnlyStruct<>)); }); return p.GetRequiredService<IRepo<string>>().Name; });
    }

    static void Closeds()
    {
        Case("closed", () => { using var p = Build(s => s.AddSingleton(typeof(IRepo<int>), typeof(Exact))); return p.GetRequiredService<IRepo<int>>().Name + " " + Names(p.GetServices<IRepo<int>>()); });
        Case("closed class itself", () => { using var p = Build(s => s.AddTransient(typeof(Exact))); return p.GetRequiredService<Exact>().Name; });
        Case("an object", () => { using var p = Build(s => s.AddSingleton(typeof(IRepo<int>), new Exact())); return p.GetRequiredService<IRepo<int>>().Name; });
        Case("a factory", () => { using var p = Build(s => s.AddScoped(typeof(IRepo<int>), _ => new Exact())); return p.GetRequiredService<IRepo<int>>().Name; });
        Case("descriptors", () =>
        {
            var s = new ServiceCollection();
            s.Add(ServiceDescriptor.Scoped(typeof(IRepo<>), typeof(Repo<>)));
            s.Add(new ServiceDescriptor(typeof(IRepo<int>), typeof(Exact), ServiceLifetime.Transient));
            return s[0] + " | " + s[1] + " " + (s[0].ServiceType == typeof(IRepo<>)) + (s[0].ImplementationType == typeof(Repo<>));
        });
        Case("factory descriptors", () =>
        {
            Func<IServiceProvider, object> make = _ => new Exact();
            var s = new ServiceCollection();
            s.Add(ServiceDescriptor.Singleton(typeof(IRepo<int>), make));
            s.Add(ServiceDescriptor.Scoped(typeof(IRepo<int>), make));
            s.Add(ServiceDescriptor.Transient(typeof(IRepo<int>), make));
            using var p = s.BuildServiceProvider();
            return Names(p.GetServices<IRepo<int>>()) + " " + s[0].Lifetime + s[1].Lifetime + s[2].Lifetime + (s[0].ImplementationFactory != null);
        });
        Case("missing", () => { using var p = Build(s => s.AddSingleton(typeof(Captive))); return p.GetRequiredService<Captive>().Text; });
    }

    static void Mistakes()
    {
        Case("arity", () => { using var p = Build(s => s.AddSingleton(typeof(IRepo<>), typeof(Pair<,>))); return "built"; });
        Case("open and closed", () => { using var p = Build(s => s.AddSingleton(typeof(IRepo<>), typeof(Exact))); return "built"; });
        Case("closed and open", () => { using var p = Build(s => s.AddSingleton(typeof(IRepo<int>), typeof(Repo<>))); return "built"; });
        Case("an open factory", () => { using var p = Build(s => s.AddSingleton(typeof(IRepo<>), _ => new Exact())); return "built"; });
        Case("an interface", () => { using var p = Build(s => s.AddSingleton(typeof(IRepo<int>), typeof(IRepo<int>))); return "built"; });
        Case("an open interface", () => { using var p = Build(s => s.AddSingleton(typeof(IRepo<>))); return "built"; });
        Case("a circle", () =>
        {
            using var p = Build(s => { s.AddSingleton(typeof(LoopA<>)); s.AddSingleton(typeof(LoopB<>)); });
            // The rest of the message spells the types differently.
            try { return "" + p.GetRequiredService<LoopA<int>>(); }
            catch (InvalidOperationException e) { return "" + e.Message.StartsWith("A circular dependency was detected"); }
        });
    }

    static void Types()
    {
        Type open = typeof(Repo<>), closed = typeof(Repo<int>), pair = typeof(Pair<int, string>);
        Console.WriteLine($"{open.IsGenericType} {open.IsGenericTypeDefinition} {closed.IsGenericType} {closed.IsGenericTypeDefinition} {typeof(Exact).IsGenericType} {typeof(Repo<int>[]).IsGenericType}");
        Console.WriteLine($"{closed.GetGenericTypeDefinition() == open} {open.GetGenericTypeDefinition() == open} {pair.GetGenericTypeDefinition() == typeof(Pair<,>)} {typeof(Repo<string>).GetGenericTypeDefinition() == open} {typeof(int?).GetGenericTypeDefinition() == typeof(Nullable<>)}");
        Case("not generic", () => { try { return "" + typeof(Exact).GetGenericTypeDefinition(); } catch (InvalidOperationException e) { return e.Message; } });
    }

    // Each scope frees what it made, and closes it.
    static bool Rounds()
    {
        using var p = Build(s => { s.AddSingleton(typeof(IRepo<>), typeof(Repo<>)); s.AddScoped(typeof(Counted<>)); s.AddTransient(typeof(Cache<>)); });
        Closed = 0;
        long before = 0;
        for (int i = 0; i < 2000; i++)
        {
            using (var scope = p.CreateScope())
            {
                if (scope.ServiceProvider.GetRequiredService<Counted<int>>().Count != 7) return false;
                scope.ServiceProvider.GetRequiredService<Cache<int>>();
            }
            if (i == 10) before = GC.GetTotalAllocatedBytes();
        }
#if ZERO && !ZERO_DOTNET
        if (GC.GetTotalAllocatedBytes() != before) { Console.WriteLine("grew " + (GC.GetTotalAllocatedBytes() - before)); return false; }
#endif
        return Closed == 2000 && before >= 0;
    }

    static int Main()
    {
        Console.WriteLine(Early.Name);
        Lifetimes();
        Order();
        Requests();
        InCode();
        Mismatches();
        Constraints();
        Closeds();
        Mistakes();
        Types();
        Case("library", () =>
        {
            using var p = Build(s => s.AddStores(), true);
            using var scope = p.CreateScope();
            return scope.ServiceProvider.GetRequiredService<IStore<Dog>>().Name;
        });
        // Only the types say which code runs.
        Case("static interface method", () =>
        {
            using var p = Build(s => s.AddSingleton(typeof(IRepo<>), typeof(Repo<>)));
            return GenericJobs.Static<StaticJob>(p);
        });
        Case("struct visitor", () =>
        {
            using var p = Build(s => s.AddSingleton(typeof(IRepo<>), typeof(Repo<>)));
            return GenericJobs.Visit(p, new Visitor());
        });
        // The service's type is written down somewhere else.
        Case("a type from a field", () =>
        {
            using var p = Build(s => s.AddSingleton(Keys.Service, typeof(Unrelated)));
            return p.GetService(Keys.Service)!.GetType() == typeof(Unrelated) ? "an unrelated object" : "another";
        });
        Case("an object for a type from a field", () =>
        {
            using var p = Build(s => s.AddSingleton(Keys.Other, new Unrelated()));
            return p.GetService(Keys.Other) == null ? "none" : "an unrelated object";
        });
        Case("swapped, with a constraint", () =>
        {
            using var p = Build(s => s.AddSingleton(typeof(IPair<,>), typeof(SwappedStruct<,>)));
            return "" + p.GetServices<IPair<string, long>>().Count();
        });
        Case("swapped, with a constraint, alone", () =>
        {
            using var p = Build(s => s.AddSingleton(typeof(IPair<,>), typeof(SwappedStruct<,>)));
            return p.GetRequiredService<IPair<string, long>>().Name;
        });
        Case("a list of the program's own", () =>
        {
            using var p = Build(s => s.AddSingleton(typeof(IEnumerable<>), typeof(Many<>)));
            return "" + p.GetServices<AskedInList>().Count();
        });
        // A class that has nothing to do with the service: its constraint comes first.
        Case("another class, with a constraint", () =>
        {
            using var p = Build(s => s.AddSingleton(typeof(IRepo<>), typeof(Repo<>)).AddSingleton(typeof(IRepo<>), typeof(NoRepo<>)));
            return "" + p.GetServices<IRepo<string>>().Count();
        });
        Case("long type", () =>
        {
            using var p = Build(s => s.AddSingleton(typeof(IRepo<>), typeof(Repo<>)));
            return "" + (p.GetRequiredService<IRepo<int[][][][][][][][][][][][][][]>>() != null);
        });
        Case("long type through generic code", () =>
        {
            using var p = Build(s => s.AddSingleton(typeof(IRepo<>), typeof(Repo<>)).AddSingleton(typeof(LongShop)));
            return "" + (GenericJobs.Repo<List<int[][][][][][][][][][][][][]>>(p) != null) + (GenericJobs.LongRepo<long>(p) != null) +
                p.GetRequiredService<LongShop>().HasRepo;
        });
        Case("variance, a delegate", () =>
        {
            Func<string> text = () => "a text";
            using var p = Build(s => s.AddSingleton<Func<object>>(text).AddSingleton(typeof(Func<IComparable>), text));
            return "" + p.GetRequiredService<Func<object>>()() + p.GetRequiredService<Func<IComparable>>()();
        });
        Case("an overload that isn't called", () =>
        {
            using var p = Build(s => GenericJobs.Register(s, new Registers()));
            return p.GetRequiredService<Holder<int>>().Name;
        });
        // An IShow<object> is an IShow<string>.
        Case("variance, an object", () =>
        {
            using var p = Build(s => s.AddSingleton(typeof(IShow<string>), new ShowAny()));
            return p.GetRequiredService<IShow<string>>().Show("text");
        });
        Case("variance, an array", () =>
        {
            IShow<object>[] shows = [new ShowAny()];
            using var p = Build(s => s.AddSingleton(typeof(IShow<string>[]), shows).AddSingleton<ShowAll>());
            return p.GetRequiredService<IShow<string>[]>()[0].Show("text") + p.GetRequiredService<ShowAll>().Text +
                p.GetServices<IShow<string>[]>().First().Length;
        });
        Case("variance, null in a list", () =>
        {
            using var p = Build(s => s.AddSingleton(typeof(IShow<string>), _ => null!).AddSingleton(typeof(IShow<string>), new ShowAny()));
            return string.Join(",", p.GetServices<IShow<string>>().Select(s => s == null));
        });
        Case("variance, a class", () =>
        {
            using var p = Build(s => s.AddSingleton(typeof(IShow<string>), typeof(ShowAny)));
            return p.GetRequiredService<IShow<string>>().Show("text") + p.GetServices<IShow<string>>().Single().Show(" in a list");
        });
        Console.WriteLine(Rounds() ? "open generics passed" : "scopes failed");
        return 0;
    }
}

class NoRepo<T> where T : struct { }
interface IShow<in T> { string Show(T value); }
class ShowAny : IShow<object> { public string Show(object value) => "shown: " + value; }
class LongShop(IRepo<byte[][][][][][][][][][][][][][]> repo) { public bool HasRepo => repo != null; }
class ShowAll(IShow<string>[] shows) { public string Text => shows[0].Show(" in a class"); }
class Holder<T> where T : struct { public string Name => "holds a struct"; }
class ClassHolder<T> where T : class { }
interface IRegisters
{
    void Add<T>(IServiceCollection s, T value) where T : struct;
    void Add<T>(IServiceCollection s, T[] value) where T : class;
}
struct Registers : IRegisters
{
    public void Add<T>(IServiceCollection s, T value) where T : struct => s.AddSingleton(typeof(Holder<T>), typeof(Holder<T>));
    public void Add<T>(IServiceCollection s, T[] value) where T : class => s.AddSingleton(typeof(ClassHolder<T>), typeof(ClassHolder<T>));
}
interface IKeyed { }
interface IOtherKeyed { }
static class Keys
{
    public static readonly Type Service = typeof(IKeyed);
    public static Type Other => typeof(IOtherKeyed);
}
class SwappedStruct<A, B> : IPair<B, A> where A : struct where B : struct { public string Name => "swapped"; }
struct AskedInList { }
class Many<T> : List<T> { public Many() => Add(default!); }
struct AskedByStatic { }
struct AskedByVisitor { }
interface IGenericJob { static abstract string Run<T>(IServiceProvider p); }
interface IVisitor { string Visit<T>(IServiceProvider p); }
class StaticJob : IGenericJob
{
    public static string Run<T>(IServiceProvider p) => "" + (p.GetRequiredService<IRepo<T>>() is Repo<T>);
}
struct Visitor : IVisitor
{
    string IVisitor.Visit<T>(IServiceProvider p) => "" + (p.GetRequiredService<IRepo<T>>() is Repo<T>);
}
static class GenericJobs
{
    public static string Static<J>(IServiceProvider p) where J : IGenericJob => J.Run<AskedByStatic>(p);
    public static IRepo<T> Repo<T>(IServiceProvider p) => p.GetRequiredService<IRepo<T>>();
    public static object LongRepo<T>(IServiceProvider p) => p.GetRequiredService<IRepo<T[][][][][][][][][][][][][]>>();
    public static void Register<R>(IServiceCollection s, R registers) where R : struct, IRegisters => registers.Add(s, 1);
    public static string Visit<V>(IServiceProvider p, V visitor) where V : struct, IVisitor => visitor.Visit<AskedByVisitor>(p);
}
