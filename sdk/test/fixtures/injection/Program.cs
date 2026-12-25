// The same source builds against Microsoft's package on .NET, and the test
// compares the two outputs.
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Shop
{
    public interface IClock { int Hour { get; } }
    public sealed class FixedClock : IClock { public int Hour => 9; }
    public sealed class LateClock : IClock { public int Hour => 21; }

    public interface IDb { int Id { get; } }
    public sealed class Db : IDb, IDisposable
    {
        static int s_made;
        public int Id { get; } = ++s_made;
        public Db() => Log.Add("open db " + Id);
        public void Dispose() => Log.Add("close db " + Id);
    }

    public interface IOrders { string Describe(); }
    public sealed class Orders(IDb db, IClock clock, IAudit audit) : IOrders, IDisposable
    {
        public string Describe() => "db " + db.Id + " at " + clock.Hour + ", audit db " + audit.Db.Id;
        public void Dispose() => Log.Add("dispose orders with db " + db.Id);
    }

    public interface IAudit { IDb Db { get; } }
    public sealed class Audit(IDb db) : IAudit { public IDb Db => db; }

    public sealed class Box<T>(T item) { public T Item => item; }

    // The compiler makes this lambda once and keeps it in a hidden static.
    public sealed class Doubles
    {
        readonly Func<int, int> _twice = x => x * 2;
        public int Of(int x) => _twice(x);
    }

    public class Many
    {
        public string Used;
        public Many() => Used = "none";
        public Many(IClock clock) => Used = "clock";
        public Many(IClock clock, IDb db) => Used = "clock, db";
        public Many(IClock clock, IDb db, Missing missing) => Used = "all";
    }
    // A span can't be a service: the other constructor is used.
    public class Parser
    {
        public string Used;
        public Parser(IClock clock) => Used = "clock " + clock.Hour;
        public Parser(ReadOnlySpan<char> text, int start) => Used = "span";
    }

    // Services with files. The first to ask for one may fail afterwards.
    public sealed class AuditLog : IDisposable
    {
        readonly FileStream _file = new("injection-audit.txt", FileMode.Create);
        public void Line(string text)
        {
            foreach (char c in text) _file.WriteByte((byte)c);
            _file.Flush();
        }
        public void Dispose() => _file.Dispose();
    }
    public sealed class Report : IDisposable
    {
        readonly FileStream _first = new("injection-first.txt", FileMode.Create);
        readonly List<string> _lines = new();
        FileStream _second;
        public void Add(string line)
        {
            _second ??= new FileStream("injection-second.txt", FileMode.Create);
            _lines.Add(line);
        }
        // What was collected is written here, also after a throw.
        public void Dispose()
        {
            foreach (string line in _lines)
                foreach (char c in line)
                {
                    _first.WriteByte((byte)c);
                    _second.WriteByte((byte)c);
                }
            _first.Dispose();
            _second.Dispose();
            Log.Add("report written");
        }
    }
    public sealed class ReportUser
    {
        public ReportUser(AuditLog log, Report report)
        {
            log.Line("[user]");
            throw new InvalidOperationException("no report user" + (report == null));
        }
    }

    // Only the constructor without T& and T[,] can be used.
    public sealed class Cell<T>
    {
        public string Used { get; }
        public Cell(IClock clock) => Used = "clock " + clock.Hour;
        public Cell(in T value) => Used = "ref";
        public Cell(T[,] values, IClock clock) => Used = "matrix";
    }

    // Texts that belong to a scope, in exceptions that outlive it.
    public sealed class Tenant
    {
        public string Name { get; } = "tenant " + Environment.NewLine.Length / 3;
    }
    public sealed class Numbered
    {
        static int s_made;
        public string Name { get; } = "tenant number " + ++s_made;
    }
    public sealed class Asks(Func<string> ask)
    {
        public string Now => ask();
        public static string Twice(Func<string, string> of) => of(" once, ") + of(" twice");
    }
#if ZERO && !ZERO_DOTNET
    public sealed class Defers
    {
        public static int Ran;
        public Defers() => Catch.Defer(Count);
        void Count() => Ran++;
    }
#endif
    public sealed class Work : IDisposable
    {
        bool _closed;
        public void Rollback() => Log.Add(_closed ? "rollback too late" : "rollback");
        public void Dispose() { _closed = true; Log.Add("close the work"); }
    }
    public sealed class Around : IDisposable
    {
        public void Dispose() => Log.Add("close the outer scope");
    }
    public sealed class Wraps
    {
        public Wraps(Numbered tenant)
        {
            Exception inner;
#if ZERO && !ZERO_DOTNET
            using (System.Runtime.ObjectAllocator.Lasting())
#endif
            inner = new InvalidOperationException(tenant.Name);
            throw new InvalidOperationException("wrapped", inner);
        }
    }
    public sealed class OrderInfo { public string Name { get; set; } }
    public sealed class Details
    {
        public OrderInfo Info { get; set; }
        public Dictionary<Numbered, int> Orders { get; } = new();
        public List<string> Lines { get; } = new();
        public Dictionary<string, int> Table { get; set; }
        public ImmutableDictionary<Numbered, int> Frozen { get; set; } = ImmutableDictionary<Numbered, int>.Empty;
        public LinkedList<string> Chain { get; } = new();
        public SortedDictionary<int, string> Sorted { get; } = new();
        public PriorityQueue<string, int> Queue { get; } = new();
        public ImmutableStack<string> Stack { get; set; } = ImmutableStack<string>.Empty;
    }
    public sealed class CountsHashes : IEqualityComparer<string>
    {
        public int Count;
        public bool Equals(string a, string b) => a == b;
        public int GetHashCode(string text) { Count++; return text.Length; }
    }
    public sealed class DetailedException(Details details, string text = "details") : InvalidOperationException(text)
    {
        public Details Details => details;
        // Held by the exception itself, as they are on the heap.
        readonly object[] _lists = [details.Orders, details.Lines, details.Frozen, details.Chain, details.Sorted, details.Queue, details.Stack];
        public int Lists => _lists.Length;
    }
    public sealed class CacheException(object[] cache, string text) : Exception(text)
    {
        public object[] Cache => cache;
    }
    public sealed class VersionsException(ImmutableDictionary<Numbered, int>[] maps, ImmutableHashSet<Numbered>[] sets) : Exception("versions")
    {
        public ImmutableDictionary<Numbered, int>[] Maps => maps;
        public ImmutableHashSet<Numbered>[] Sets => sets;
    }
    public sealed class TenantClose(Tenant tenant) : IDisposable
    {
        readonly string _text = tenant.Name + " won't close";
        public void Dispose() => throw new InvalidOperationException(_text);
    }
    public sealed class OrderException(string message, Tenant tenant) : InvalidOperationException(message)
    {
        public Tenant Tenant => tenant;
    }

    // One object under several types.
    public interface IReader { }
    public interface IWriter { }
    public sealed class Store : IReader, IWriter, IDisposable { public void Dispose() => Log.Add("close the store"); }
    public sealed class Middle(IReader reader) : IDisposable
    {
        public void Dispose() => Log.Add("close the middle, reader " + (reader != null));
    }

    // Waits for threads that ask for another singleton.
    public sealed class Slow
    {
        public int Sum;
        public Slow(IServiceProvider services)
        {
            var sums = new int[4];
            Parallel.For(0, 4, i => sums[i] = services.GetRequiredService<FixedClock>().Hour);
            foreach (int sum in sums) Sum += sum;
        }
    }

    public class Missing { }
    public class NeedsMissing(Missing missing) { public Missing M => missing; }

    public class Defaults(IClock clock, Missing missing = null, int count = 5, string text = "hi",
        double ratio = 1.5, long big = 1L << 40, bool on = true, int? maybe = 7, int? none = null,
        DayOfWeek day = DayOfWeek.Friday, char letter = 'x')
    {
        public string Text => (clock != null) + " " + (missing == null) + " " + count + " " + text + " " + (ratio == 1.5)
            + " " + (big == 1L << 40) + " " + on + " " + maybe.Value + " " + none.HasValue + " " + (int)day + " " + letter;
    }

    // How many times a loop makes its lambda: once, also in a scope's memory.
    public sealed class Loops(IClock clock)
    {
        public readonly int Made = Count(clock.Hour);
        public static int Count(int hour)
        {
            int made = 0;
            Func<int, int> last = null;
            for (int i = 0; i < 3; i++)
            {
                Func<int, int> next = x => x + hour;
                if (!ReferenceEquals(next, last)) made++;
                last = next;
            }
            return made;
        }
    }

    // The constant is an int, the parameter an object.
    public class BoxedDefaults([Optional, DefaultParameterValue(42)] object number,
        [Optional, DefaultParameterValue("text")] object text, [Optional, DefaultParameterValue(1L << 40)] object big,
        [Optional, DefaultParameterValue('x')] object letter, object nothing = null)
    {
        public string Text => (number is int) + " " + number + " " + text + " " + (big is long) + " " + big
            + " " + (letter is char) + " " + letter + " " + (nothing == null);
    }

    public interface IPlugin { string Name { get; } }
    public class First : IPlugin { public string Name => "first"; }
    public class Second(IClock clock) : IPlugin { public string Name => "second at " + clock.Hour; }
    public class Host(IEnumerable<IPlugin> plugins, IEnumerable<Missing> nothing)
    {
        public string Names
        {
            get
            {
                string text = "";
                foreach (var p in plugins) text += p.Name + "; ";
                foreach (var _ in nothing) text += "nothing?";
                return text;
            }
        }
    }

    public class A(B b) { public B B => b; }
    public class B(IC c) { public IC C => c; }
    public interface IC { }
    public sealed class OwnFactory(IServiceScopeFactory inner) : IServiceScopeFactory
    {
#if ZERO && !ZERO_DOTNET
        public ServiceScope CreateScope() => inner.CreateScope();
#else
        public IServiceScope CreateScope() => inner.CreateScope();
#endif
    }
    public interface INobody { }
    public interface INobodyElse { }
    public sealed class UnreadableException : Exception
    {
        public override string Message => throw new InvalidOperationException("no message");
    }
    public sealed class Unreadable : IDisposable { public void Dispose() => throw new UnreadableException(); }
    public sealed class WontClose : IDisposable { public void Dispose() => throw new InvalidOperationException("one"); }
    public sealed class WontCloseEither : IDisposable { public void Dispose() => throw new InvalidOperationException("two"); }
    public sealed class ClosesOther(IServiceScopeFactory scopes) : IDisposable
    {
        readonly IServiceScope _scope = scopes.CreateScope();
        public string Text => _scope.ServiceProvider.GetRequiredService<Numbered>().Name;
        public void Dispose() => _scope.Dispose();
    }
    public sealed class ThrowsOther(ClosesOther other) : IDisposable
    {
        public void Dispose() => throw new InvalidOperationException(other.Text);
    }
    public sealed class UsesFactory(IServiceScopeFactory scopes) { public bool Own => scopes is OwnFactory; }
    public class C(A a) : IC { public A A => a; }

    public class ByFirst { public ByFirst(IClock c) { } public ByFirst(IDb d) { } }
    public class Hidden { private Hidden() { } }
    public class UsesProvider(IServiceProvider provider, IServiceScopeFactory scopes)
    {
        public bool Same(IServiceProvider other) => ReferenceEquals(provider, other);
        public int Hour => provider.GetRequiredService<IClock>().Hour;
        public string InScope()
        {
            using var scope = scopes.CreateScope();
            return scope.ServiceProvider.GetRequiredService<IOrders>().Describe();
        }
    }
    public class HoldsScoped(IDb db) { public IDb Db => db; }
    public class Outer { public class Nested(Missing m) { public Missing M => m; } }
    public class Fails { public Fails(IDb db) => throw new InvalidOperationException("no luck with db " + db.Id); }
    public class BadClose(IDb db) : IDisposable
    {
        public int Id => db.Id;
        public void Dispose() { Log.Add("bad close"); throw new InvalidOperationException("can't close with db " + db.Id); }
    }
    public class SlowToClose(string name) : IDisposable { public void Dispose() => Log.Add("dispose " + name); }
}

static class Log
{
    static readonly List<string> s_lines = new();
    // The text may come from a scoped service's constructor, whose memory
    // goes with the scope. What outlives a scope keeps a copy of its own.
    public static void Add(string line)
    {
#if ZERO && !ZERO_DOTNET
        using (System.Runtime.ObjectAllocator.Lasting())
#endif
            lock (s_lines) s_lines.Add(string.Concat(line, " "));
    }
#if ZERO && !ZERO_DOTNET
    public static bool CheckWork(bool failed)
    {
        bool ok = s_lines.Count == (failed ? 4 : 2) && s_lines[0] == "caught " &&
            (!failed || s_lines[1] == "first " && s_lines[2] == "rollback ") &&
            s_lines[s_lines.Count - 1] == "close the work ";
        if (!ok) Flush("wrong retained callback order");
        s_lines.Clear();
        return ok;
    }

    public static void CheckRollback()
    {
        if (s_lines.Count != 3 || s_lines[0] != "rollback " ||
            s_lines[1] != "close the work " || s_lines[2] != "finished ")
            Flush("wrong rollback order");
        s_lines.Clear();
    }
#endif
    // Sorted where .NET's threads decide the order.
    public static void Flush(string title, bool sorted = false)
    {
        if (sorted) s_lines.Sort(string.CompareOrdinal);
        Console.WriteLine(title);
        foreach (var line in s_lines) Console.WriteLine("  " + line);
        s_lines.Clear();
    }
}

static partial class Program
{
    static void Fails(string what, Action body)
    {
#if ZERO && !ZERO_DOTNET
        Exception error = Catch.Run(body);
#else
        Exception error = null;
        try { body(); } catch (Exception e) { error = e; }
#endif
        string kind = error is ObjectDisposedException ? "ObjectDisposed"
            : error is InvalidOperationException ? "InvalidOperation" : error == null ? "no error" : "other";
        Console.WriteLine(what + ": " + kind + (error == null ? "" : ": " + error.Message)
            + (error?.InnerException == null ? "" : " (" + error.InnerException.Message + ")")
            + (error is Shop.OrderException order ? " of " + order.Tenant.Name : ""));
    }

    static IServiceCollection Common()
    {
        var services = new ServiceCollection();
        services.AddSingleton<Shop.IClock, Shop.FixedClock>();
        services.AddScoped<Shop.IDb, Shop.Db>();
        return services;
    }

    // Registered through a helper and in a branch, as in larger programs.
    static IServiceCollection AddShop(this IServiceCollection services, bool audit)
    {
        services.AddScoped<Shop.IOrders, Shop.Orders>();
        if (audit) services.AddTransient<Shop.IAudit, Shop.Audit>();
        return services;
    }

    static void Lifetimes()
    {
        using (var provider = Common().AddShop(true).BuildServiceProvider())
        {
            for (int i = 0; i < 2; i++)
                using (var scope = provider.CreateScope())
                {
                    var services = scope.ServiceProvider;
                    var orders = services.GetRequiredService<Shop.IOrders>();
                    Console.WriteLine(orders.Describe());
                    Console.WriteLine(ReferenceEquals(orders, services.GetService<Shop.IOrders>()) + " "
                        + ReferenceEquals(services.GetService<Shop.IAudit>(), services.GetService<Shop.IAudit>()) + " "
                        + ReferenceEquals(services.GetService<Shop.IClock>(), provider.GetService<Shop.IClock>()));
                }
            Console.WriteLine(provider.GetService<Shop.Missing>() == null);
        }
        Log.Flush("lifetimes");
    }

    static void Choices()
    {
        var services = Common();
        services.AddTransient<Shop.Many>();
        services.AddTransient<Shop.Defaults>();
        services.AddTransient<Shop.BoxedDefaults>();
        services.AddSingleton<Shop.Box<Shop.IClock>>();
        services.AddSingleton<Shop.IPlugin, Shop.First>();
        services.AddTransient<Shop.IPlugin, Shop.Second>();
        services.AddScoped<Shop.Host>();
        services.TryAddSingleton<Shop.IClock, Shop.LateClock>();
        services.AddTransient<Shop.UsesProvider>();
        services.AddShop(true);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var p = scope.ServiceProvider;
        Console.WriteLine(p.GetRequiredService<Shop.Many>().Used);
        Console.WriteLine(p.GetRequiredService<Shop.Defaults>().Text);
        Console.WriteLine("as objects: " + p.GetRequiredService<Shop.BoxedDefaults>().Text);
        Console.WriteLine(p.GetRequiredService<Shop.Box<Shop.IClock>>().Item.Hour);
        Console.WriteLine(p.GetRequiredService<Shop.Host>().Names);
        Console.WriteLine(p.GetRequiredService<Shop.IPlugin>().Name);
        int count = 0;
        foreach (var plugin in p.GetServices<Shop.IPlugin>()) count += plugin.Name.Length;
        foreach (var missing in p.GetServices<Shop.Missing>()) count += 1000;
        Console.WriteLine(count);
        var uses = p.GetRequiredService<Shop.UsesProvider>();
        Console.WriteLine(uses.Same(p) + " " + uses.Hour + " " + uses.InScope());
        Console.WriteLine(ReferenceEquals(p.GetService<IServiceProvider>(), p));
    }

    static void Factories()
    {
        var services = Common();
        var given = new Shop.SlowToClose("instance");
        services.AddSingleton(given);
        services.AddSingleton<Shop.IPlugin>(s => new Shop.Second(s.GetRequiredService<Shop.IClock>()));
        services.AddScoped(s => new Shop.SlowToClose("factory"));
        services.AddTransient<Shop.IAudit, Shop.Audit>(s => new Shop.Audit(s.GetRequiredService<Shop.IDb>()));
        using (var provider = services.BuildServiceProvider())
        {
            using (var scope = provider.CreateScope())
            {
                Console.WriteLine(scope.ServiceProvider.GetRequiredService<Shop.IPlugin>().Name);
                Console.WriteLine(scope.ServiceProvider.GetRequiredService<Shop.IAudit>().Db.Id > 0);
                Console.WriteLine(ReferenceEquals(scope.ServiceProvider.GetRequiredService<Shop.SlowToClose>(), given));
            }
            Log.Flush("factories");
        }
        Log.Flush("factories, provider");
    }

    static void Errors()
    {
        var services = Common();
        services.AddSingleton<Shop.NeedsMissing>();
        services.AddScoped<Shop.A>();
        services.AddScoped<Shop.B>();
        services.AddScoped<Shop.IC, Shop.C>();
        services.AddScoped<Shop.ByFirst>();
        services.AddScoped<Shop.Hidden>();
        services.AddSingleton<Shop.HoldsScoped>();
        services.AddTransient<Shop.Outer.Nested>();
        services.AddTransient<Shop.Box<Shop.Missing>>();
        services.AddTransient<Shop.Fails>();
        services.AddTransient<Shop.IAudit, Shop.Audit>();
        using (var provider = services.BuildServiceProvider())
        using (var scope = provider.CreateScope())
        {
            var p = scope.ServiceProvider;
            Fails("required", () => p.GetRequiredService<Shop.Missing>());
            Fails("missing", () => p.GetService<Shop.NeedsMissing>());
            Fails("missing again", () => p.GetService<Shop.NeedsMissing>());
            Fails("cycle", () => p.GetService<Shop.A>());
            Fails("cycle by interface", () => p.GetService<Shop.IC>());
            Fails("ambiguous", () => p.GetService<Shop.ByFirst>());
            Fails("no constructor", () => p.GetService<Shop.Hidden>());
            Fails("nested", () => p.GetService<Shop.Outer.Nested>());
            Fails("generic", () => p.GetService<Shop.Box<Shop.Missing>>());
            Fails("constructor throws", () => p.GetService<Shop.Fails>());
            Fails("after errors", () => p.GetRequiredService<Shop.IDb>());
            // Not validated: the root owns the scoped service.
            var root = provider.GetRequiredService<Shop.HoldsScoped>();
            Console.WriteLine(ReferenceEquals(root.Db, provider.GetService<Shop.IDb>()) + " " + ReferenceEquals(root.Db, p.GetService<Shop.IDb>()));
        }
        Log.Flush("errors");

        using (var provider = services.BuildServiceProvider(validateScopes: true))
        {
            Fails("captive", () => provider.GetService<Shop.HoldsScoped>());
            Fails("scoped from root", () => provider.GetService<Shop.IDb>());
            Fails("through a transient", () => provider.GetService<Shop.IAudit>());
        }
        var closed = Common().BuildServiceProvider();
        var open = closed.CreateScope();
        var kept = open.ServiceProvider;
        kept.GetService<Shop.IDb>();
        open.Dispose();
        open.Dispose();
        Fails("scope after dispose", () => open.ServiceProvider.GetService<Shop.IDb>());
        closed.Dispose();
        closed.Dispose();
        Fails("provider after dispose", () => closed.GetService<Shop.IClock>());
        Fails("scope of a disposed provider", () => closed.CreateScope());
        Log.Flush("disposed");
    }

    // `using` in a handler that throws: the services are disposed, and the
    // exception is readable afterwards though its text came from the scope.
    static void Throws()
    {
        using var provider = Common().AddShop(true).BuildServiceProvider();
        for (int i = 0; i < 2; i++)
        {
            Fails("handler", () =>
            {
                using var scope = provider.CreateScope();
                var orders = scope.ServiceProvider.GetRequiredService<Shop.IOrders>();
                throw new InvalidOperationException("while serving " + orders.Describe());
            });
            Log.Flush("after the handler");
        }
        Fails("constructor", () =>
        {
            var services = Common();
            services.AddScoped<Shop.Fails>();
            using var inner = services.BuildServiceProvider();
            using var scope = inner.CreateScope();
            scope.ServiceProvider.GetRequiredService<Shop.Fails>();
        });
        Log.Flush("after the constructor");
    }

    static void Files()
    {
        var services = Common();
        services.AddSingleton<Shop.AuditLog>();
        services.AddScoped<Shop.Report>();
        services.AddScoped<Shop.ReportUser>();
        services.AddTransient<Shop.Parser>();
        using (var provider = services.BuildServiceProvider())
        {
            Console.WriteLine(provider.GetRequiredService<Shop.Parser>().Used);
            // The first request makes the singleton, then fails.
            for (int i = 0; i < 3; i++)
            {
                Fails("request", () =>
                {
                    using var scope = provider.CreateScope();
                    scope.ServiceProvider.GetRequiredService<Shop.AuditLog>().Line("[" + i + "]");
                    scope.ServiceProvider.GetRequiredService<Shop.Report>().Add("[" + i + "]");
                    throw new InvalidOperationException("request " + i);
                });
                Log.Flush("after the request");
                Console.WriteLine(File.ReadAllText("injection-first.txt") + File.ReadAllText("injection-second.txt"));
            }
            // A scope outlives the failure of one service, and so do the
            // others that were made for it.
            using (var scope = provider.CreateScope())
            {
                var inner = scope.ServiceProvider;
                Fails("a service of it", () => inner.GetRequiredService<Shop.ReportUser>());
                inner.GetRequiredService<Shop.Report>().Add("[after]");
                inner.GetRequiredService<Shop.AuditLog>().Line("[after]");
            }
            Log.Flush("after the scope");
            Console.WriteLine(File.ReadAllText("injection-first.txt") + File.ReadAllText("injection-second.txt"));
        }
        Console.WriteLine(File.ReadAllText("injection-audit.txt"));
        foreach (string name in new[] { "audit", "first", "second" }) File.Delete("injection-" + name + ".txt");
    }

    static void Texts()
    {
        var services = Common();
        services.AddScoped<Shop.Tenant>();
        services.AddScoped<Shop.TenantClose>();
        using var provider = services.BuildServiceProvider();
        // The generated finally closes the service scope before the
        // local handler reads the exception, without an outer Catch.Run.
        try
        {
            using var scope = provider.CreateScope();
            throw new InvalidOperationException(scope.ServiceProvider.GetRequiredService<Shop.Tenant>().Name);
        }
        catch (InvalidOperationException e)
        {
            if (e.Message != "tenant 0") throw;
        }
        for (int i = 0; i < 2; i++)
        {
            Fails("a scope's text", () =>
            {
                using var scope = provider.CreateScope();
                throw new InvalidOperationException(scope.ServiceProvider.GetRequiredService<Shop.Tenant>().Name);
            });
            Fails("in an inner exception", () =>
            {
                using var scope = provider.CreateScope();
                string name = scope.ServiceProvider.GetRequiredService<Shop.Tenant>().Name;
                throw new InvalidOperationException("outer", new InvalidOperationException(name));
            });
            Fails("an object of it", () =>
            {
                using var scope = provider.CreateScope();
                var tenant = scope.ServiceProvider.GetRequiredService<Shop.Tenant>();
                throw new Shop.OrderException("order", tenant);
            });
            Fails("from Dispose", () =>
            {
                using var scope = provider.CreateScope();
                scope.ServiceProvider.GetRequiredService<Shop.TenantClose>();
            });
        }
    }

    static void SharedObjects()
    {
        var services = Common();
        services.AddScoped<Shop.Store>();
        services.AddScoped<Shop.IReader>(p => p.GetRequiredService<Shop.Store>());
        services.AddScoped<Shop.IWriter>(p => p.GetRequiredService<Shop.Store>());
        services.AddScoped<Shop.Middle>();
        services.AddSingleton<Shop.FixedClock>();
        services.AddSingleton<Shop.Slow>();
        using var provider = services.BuildServiceProvider();
        using (var scope = provider.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<Shop.Middle>();
            scope.ServiceProvider.GetRequiredService<Shop.IWriter>();
        }
        Log.Flush("one store");
        Console.WriteLine("slow " + provider.GetRequiredService<Shop.Slow>().Sum);
    }

    // Explicit failure cleanup can coexist with the generated using disposal.
    static void ProviderFails()
    {
        for (int i = 0; i < 2; i++)
            Fails("with a container", () =>
            {
                var services = Common();
                services.AddSingleton<Shop.AuditLog>();
                services.AddSingleton<Shop.IDb, Shop.Db>();
                using var provider = services.BuildServiceProvider();
#if ZERO && !ZERO_DOTNET
                Catch.Defer(provider.Dispose);
#endif
                provider.GetRequiredService<Shop.AuditLog>().Line("opened");
                throw new InvalidOperationException("after " + (provider.GetRequiredService<Shop.IDb>() != null));
            });
        Log.Flush("no container left");
        Console.WriteLine(File.ReadAllText("injection-audit.txt"));
        File.Delete("injection-audit.txt");
    }

#if ZERO && !ZERO_DOTNET
    [ScopeSafe("no object scope is open", nameof(KeptProvider))]
#endif
    static ServiceProvider s_kept;

    // The request that makes it fails, and the next ones still use it.
    static void KeptProvider()
    {
        for (int i = 0; i < 3; i++)
        {
            int request = i;
            Fails("request " + i, () =>
            {
                s_kept ??= Common().BuildServiceProvider();
                using var scope = s_kept.CreateScope();
                int hour = scope.ServiceProvider.GetRequiredService<Shop.IClock>().Hour;
                if (request == 0) throw new InvalidOperationException("at " + hour);
            });
        }
    }

    // A factory's null is an answer: it isn't asked again.
    static void Nulls()
    {
        int scoped = 0, single = 0, transient = 0;
        var services = Common();
        services.AddScoped<Shop.Store>(_ => { scoped++; return null; });
        services.AddSingleton<Shop.IPlugin>(_ => { single++; return null; });
        services.AddTransient<Shop.Tenant>(_ => { transient++; return null; });
        using var provider = services.BuildServiceProvider();
        for (int i = 0; i < 2; i++)
        {
            using var scope = provider.CreateScope();
            for (int k = 0; k < 3; k++)
                if (scope.ServiceProvider.GetService<Shop.Store>() != null
                    || scope.ServiceProvider.GetService<Shop.IPlugin>() != null
                    || scope.ServiceProvider.GetService<Shop.Tenant>() != null)
                    Console.WriteLine("not null");
        }
        Console.WriteLine("null from factories: scoped " + scoped + ", singleton " + single + ", transient " + transient);
    }

    static void TryAddFactories()
    {
        var services = new ServiceCollection();
        services.TryAddSingleton((IServiceProvider _) => new Shop.FixedClock());
        services.TryAddSingleton<Shop.IClock>(p => p.GetRequiredService<Shop.FixedClock>());
        services.TryAddSingleton<Shop.IClock>(_ => null);
        services.TryAddScoped<Shop.Tenant>(_ => new Shop.Tenant());
        services.TryAddTransient<Shop.Store>(_ => new Shop.Store());
        services.TryAddTransient<Shop.Store>(_ => null);
        services.AddSingleton<Shop.Cell<int>>();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var inner = scope.ServiceProvider;
        Console.WriteLine("TryAdd: " + services.Count + " " + inner.GetRequiredService<Shop.IClock>().Hour
            + " " + (inner.GetRequiredService<Shop.Tenant>() == inner.GetRequiredService<Shop.Tenant>())
            + " " + (inner.GetRequiredService<Shop.Store>() == inner.GetRequiredService<Shop.Store>())
            + " " + inner.GetRequiredService<Shop.Cell<int>>().Used);
    }

    // The callback isn't async: the scope is still open when its task fails.
    static async Task TextFromTask()
    {
        using var provider = Common().AddScoped<Shop.Numbered>().BuildServiceProvider();
        Func<Task> request = () =>
        {
            var scope = provider.CreateScope();
            return Late(scope.ServiceProvider.GetRequiredService<Shop.Numbered>());
        };
        for (int i = 0; i < 2; i++)
        {
#if ZERO && !ZERO_DOTNET
            Exception error = await Catch.RunAsync(request);
#else
            Exception error = null;
            try { await request(); } catch (Exception e) { error = e; }
#endif
            // The next scope gets the same memory.
            using var next = provider.CreateScope();
            Console.WriteLine("from a task: " + error.Message + ", then " + next.ServiceProvider.GetRequiredService<Shop.Numbered>().Name);
        }
    }

    // Cleanup after a throw, for a scope opened before it.
    static void ClosedByCleanup()
    {
        using var provider = Common().AddScoped<Shop.Numbered>().BuildServiceProvider();
        for (int i = 0; i < 2; i++)
        {
            Shop.Numbered tenant = null;
            var scope = provider.CreateScope();
            Exception error = null;
#if ZERO && !ZERO_DOTNET
            error = Catch.Run(() =>
            {
                Catch.Defer(scope.Dispose);
                tenant = scope.ServiceProvider.GetRequiredService<Shop.Numbered>();
                throw new InvalidOperationException(tenant.Name);
            });
#else
            try
            {
                try
                {
                    tenant = scope.ServiceProvider.GetRequiredService<Shop.Numbered>();
                    throw new InvalidOperationException(tenant.Name);
                }
                finally { scope.Dispose(); }
            }
            catch (Exception e) { error = e; }
#endif
            using var next = provider.CreateScope();
            next.ServiceProvider.GetRequiredService<Shop.Numbered>();
            Console.WriteLine("closed by cleanup: " + error.Message);
        }
    }

    // The callback uses a service, so it runs before the scope closes.
    static void RollsBack()
    {
        using var provider = new ServiceCollection().AddScoped<Shop.Work>().AddScoped<Shop.Around>().BuildServiceProvider();
        Fails("rolled back", () =>
        {
            using var outer = provider.CreateScope();
            outer.ServiceProvider.GetRequiredService<Shop.Around>();
            using var scope = provider.CreateScope();
            var work = scope.ServiceProvider.GetRequiredService<Shop.Work>();
#if ZERO && !ZERO_DOTNET
            Catch.Defer(work.Rollback);
            throw new InvalidOperationException("no order");
#else
            try { throw new InvalidOperationException("no order"); }
            catch { work.Rollback(); throw; }
#endif
        });
        Log.Flush("work");
#if ZERO && !ZERO_DOTNET
        var error = Catch.Run(() => RollbackAfterAwait(provider).GetAwaiter().GetResult());
        if (error?.Message != "no order") Console.WriteLine("missing async failure");
        Log.CheckRollback();
#endif
    }

#if ZERO && !ZERO_DOTNET
    // The inner try owns both the scope and its rollback when the task
    // suspends. The resumed step must run the rollback before disposal.
    static async Task RollbackAfterAwait(IServiceProvider provider)
    {
        try
        {
            using var scope = provider.CreateScope();
            var work = scope.ServiceProvider.GetRequiredService<Shop.Work>();
            Catch.Defer(work.Rollback);
            await Task.Yield();
            throw new InvalidOperationException("no order");
        }
        finally { Log.Add("finished"); }
    }
#endif

    // The callback comes from a factory in the factory that has the scope.
    static void RollsBackInFactories()
    {
        using var provider = new ServiceCollection().AddScoped<Shop.Work>().BuildServiceProvider();
        for (int i = 0; i < 2; i++)
            Fails("rolled back", () =>
            {
                var made = new Lazy<int>(() =>
                {
                    using var scope = provider.CreateScope();
                    var work = scope.ServiceProvider.GetRequiredService<Shop.Work>();
#if ZERO && !ZERO_DOTNET
                    var begun = new Lazy<int>(() => { Catch.Defer(work.Rollback); return 1; });
                    throw new InvalidOperationException("no order " + begun.Value);
#else
                    try { throw new InvalidOperationException("no order 1"); }
                    catch { work.Rollback(); throw; }
#endif
                });
                Console.WriteLine(made.Value);
            });
        Log.Flush("work in factories");
    }

    // A service's callback would outlive the memory it is in: refused, and run.
    static void DefersInService()
    {
        string refused = "refused, 2 ran, 1 cancelled";
#if ZERO && !ZERO_DOTNET
        int ran = 0, cancelled = 0;
        using var provider = new ServiceCollection()
            .AddScoped<Shop.Tenant>(_ => { Catch.Defer(() => ran++); return new Shop.Tenant(); })
            .AddScoped<Shop.Asks>(_ =>
            {
                var ticket = Catch.Defer(() => ran = 100);
                if (ticket.Cancel()) cancelled++;
                return new Shop.Asks(null);
            }).BuildServiceProvider();
        refused = "";
        for (int i = 0; i < 2; i++)
        {
            Exception error = Catch.Run(() =>
            {
                using var scope = provider.CreateScope();
                if (i == 0) scope.ServiceProvider.GetRequiredService<Shop.Asks>();
                scope.ServiceProvider.GetRequiredService<Shop.Tenant>();
            });
            refused = error != null && error.Message.Contains("left a Catch.Defer callback") ? "refused, " : "not refused, ";
        }
        refused += ran + " ran, " + cancelled + " cancelled";
        // Made in the object scope open here, not in the container's memory.
        Arena work = Arena.Create();
        using var direct = new ServiceCollection().AddTransient<Shop.Defers>().BuildServiceProvider();
        for (int i = 0; i < 2; i++)
        {
            Exception error = Catch.Run(() =>
            {
                Arena.ObjectScope objects;
                unsafe { objects = work.OpenObjectScope(); } // SAFETY: nothing in it is kept
                using (objects) direct.GetRequiredService<Shop.Defers>();
            });
            if (error == null || !error.Message.Contains("'Shop.Defers' left a Catch.Defer callback")) refused = "a transient's was kept";
        }
        if (Shop.Defers.Ran != 2) refused = "a transient's ran " + Shop.Defers.Ran + " times";
        unsafe { work.Destroy(); } // SAFETY: the scopes are closed
#endif
        Console.WriteLine("a service's callback: " + refused);
    }

    // The compiler keeps the inner delegate in the object that holds prefix.
    static void LambdaInFactory()
    {
        int asked = 0;
        string prefix = "number " + Common().Count;
        using var provider = new ServiceCollection()
            .AddScoped<Shop.Asks>(_ => new Shop.Asks(() => prefix + ", asked " + ++asked)).BuildServiceProvider();
        for (int i = 0; i < 3; i++)
        {
            using var scope = provider.CreateScope();
            Console.WriteLine("a factory's lambda: " + scope.ServiceProvider.GetRequiredService<Shop.Asks>().Now);
        }
        // The same, for a lambda in the factory's lambda.
        using var deeper = new ServiceCollection().AddScoped<Shop.Asks>(_ =>
        {
            Func<string> twice = () => Shop.Asks.Twice(text => prefix + text);
            string now = twice();
            return new Shop.Asks(() => now);
        }).BuildServiceProvider();
        for (int i = 0; i < 3; i++)
        {
            using var scope = deeper.CreateScope();
            Console.WriteLine("a lambda in it: " + scope.ServiceProvider.GetRequiredService<Shop.Asks>().Now);
        }
    }

    // The factory calls a lambda from outside, whose own inner lambda the
    // compiler keeps there, too.
    static void LambdaFromOutside()
    {
        string prefix = "number " + Common().Count;
        Func<Shop.Asks> build = () => new Shop.Asks(() => prefix + ", from outside");
        using var provider = new ServiceCollection().AddScoped<Shop.Asks>(_ => build()).BuildServiceProvider();
        for (int i = 0; i < 3; i++)
        {
            using var scope = provider.CreateScope();
            Console.WriteLine("a lambda it calls: " + scope.ServiceProvider.GetRequiredService<Shop.Asks>().Now);
        }
    }

    // A method that takes the provider isn't always a factory. On the heap a
    // loop makes such a lambda once, not one each time round.
    static void LambdaInHelper()
    {
        using var provider = Common().BuildServiceProvider();
        Console.WriteLine("in a helper: made " + MadeInLoop(provider));
    }

    static int MadeInLoop(IServiceProvider provider)
    {
        int hour = provider.GetRequiredService<Shop.IClock>().Hour, made = 0;
        Func<int, int> last = null;
        for (int i = 0; i < 3; i++)
        {
            Func<int, int> next = x => x + hour;
            if (!ReferenceEquals(next, last)) made++;
            last = next;
        }
        return made;
    }

    // Each round frees what the factory made, but not the object that holds
    // prefix, though both are in one arena: the lambda isn't kept there.
    static void LambdaInRounds()
    {
        string prefix = "number " + Common().Count;
#if ZERO && !ZERO_DOTNET
        Arena work = Arena.Create();
        Arena.ObjectScope objects;
        unsafe { objects = work.AllocateObjectsHere(); } // SAFETY: destroyed below, when nothing in it is used anymore
        using (objects) Rounds(prefix, work);
        unsafe { work.Destroy(); } // SAFETY: as above
#else
        Rounds(prefix);
#endif
    }

#if ZERO && !ZERO_DOTNET
    static void Rounds(string prefix, Arena work)
#else
    static void Rounds(string prefix)
#endif
    {
        var provider = new ServiceCollection().AddTransient<Shop.Asks>(_ => new Shop.Asks(() => prefix)).BuildServiceProvider();
        provider.GetRequiredService<IServiceScopeFactory>(); // outside the rounds: the first request plans it
        for (int i = 0; i < 3; i++)
        {
#if ZERO && !ZERO_DOTNET
            Arena.ObjectScope round;
            unsafe { round = work.OpenObjectScope(); } // SAFETY: nothing made in a round is used after it
            using (round)
#endif
                Console.WriteLine("in a round: " + provider.GetRequiredService<Shop.Asks>().Now + ", " + Local(provider).Now);
        }
        // Never made a delegate of, but it doesn't own what holds prefix. The
        // compiler keeps its lambda because of the loop.
        Shop.Asks Local(IServiceProvider _)
        {
            var last = new Shop.Asks(() => "");
            for (int i = 0; i < 2; i++) last = new Shop.Asks(() => prefix);
            return last;
        }
    }

    // The factory calls a lambda from outside, which makes another one: that
    // one goes with the round's memory, so the next round makes its own. The
    // object that would hold it is on the heap, or in the arena since before.
    static void LambdaFromOutsideRounds()
    {
        string prefix = "number " + Common().Count;
#if ZERO && !ZERO_DOTNET
        Arena work = Arena.Create(4096, "temporary"); // the library's own have that name, too
        InArena(work, Builds(prefix));
        Arena.ObjectScope objects;
        unsafe { objects = work.AllocateObjectsHere(); } // SAFETY: destroyed below, when nothing in it is used anymore
        using (objects) InArena(work, Builds(prefix));
        unsafe { work.Destroy(); } // SAFETY: as above
#else
        for (int i = 0; i < 6; i++) FromOutside(Builds(prefix));
#endif
    }

    static Func<Shop.Asks> Builds(string prefix) => () => new Shop.Asks(() => prefix);

#if ZERO && !ZERO_DOTNET
    static void InArena(Arena work, Func<Shop.Asks> build)
    {
        for (int i = 0; i < 3; i++)
        {
            Arena.ObjectScope round;
            unsafe { round = work.OpenObjectScope(); } // SAFETY: nothing made in a round is used after it
            using (round) FromOutside(build);
        }
    }
#endif

    static void FromOutside(Func<Shop.Asks> build)
    {
        using var provider = new ServiceCollection().AddSingleton<Shop.Asks>(_ => build()).BuildServiceProvider();
        Console.WriteLine("from outside the rounds: " + provider.GetRequiredService<Shop.Asks>().Now);
    }

    // A factory waits for an async method that asks for a transient, too.
    static void FactoryWaits()
    {
        using var provider = Common().AddTransient<Shop.Doubles>()
            .AddScoped<Shop.Asks>(p => new Shop.Asks(Loaded(p).GetAwaiter().GetResult())).BuildServiceProvider();
        using var scope = provider.CreateScope();
        Console.WriteLine("a factory waits: " + scope.ServiceProvider.GetRequiredService<Shop.Asks>().Now);
    }

    static async Task<Func<string>> Loaded(IServiceProvider provider)
    {
        await Task.Delay(1);
        int found = provider.GetRequiredService<Shop.Doubles>().Of(21);
        return () => "found " + found;
    }

    // A lambda that uses no variables is made once, inside the first scope,
    // and used by the scopes after it.
    static void LambdaWithoutVariables()
    {
        using var provider = new ServiceCollection().AddScoped<Shop.Doubles>()
            .AddScoped<Shop.Asks>(_ => new Shop.Asks(() => "always the same")).BuildServiceProvider();
        for (int i = 1; i <= 3; i++)
        {
            using var scope = provider.CreateScope();
            Console.WriteLine("without variables: " + scope.ServiceProvider.GetRequiredService<Shop.Doubles>().Of(i) + ", " +
                scope.ServiceProvider.GetRequiredService<Shop.Asks>().Now);
        }
    }

    // Outside the container's scopes such a lambda is kept as ever: a loop
    // doesn't make one each time round.
    static void LambdaInLoop()
    {
        using var provider = Common().AddScoped<Shop.Loops>().BuildServiceProvider();
        using var scope = provider.CreateScope();
        int round = 9;
#if ZERO && !ZERO_DOTNET
        round = InRound("3");
#endif
        Console.WriteLine("a loop's lambda: made " + Shop.Loops.Count(8) + ", in a service "
            + scope.ServiceProvider.GetRequiredService<Shop.Loops>().Made + ", " + round);
    }
#if ZERO && !ZERO_DOTNET
    static int Apply(Func<int, int> of) => of(0);
    sealed class Asked(Func<string> ask)
    {
        public readonly Func<string> Ask = ask;
    }
    // The build checks this body after the container's own changes to it.
    static int InRound(string name)
    {
        int length = 0, more = name.Length;
        using (Temporary.Open())
        {
            string text = "n" + name; // in an object made here, after Open
            var seen = new Dictionary<string, int>();
            var keys = seen.GetAlternateLookup<ReadOnlySpan<char>>();
            for (int i = 0; i < 3; i++)
            {
                ref int count = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(keys, name.AsSpan(), out _);
                Func<string> ask = () => text;
                count++;
                if (new Asked(ask).Ask != null) length += 2;
            }
        }
        for (int i = 0; i < 3; i++) length += Apply(x => x + more);
        return length;
    }
#endif

    // The scope is closed by a cleanup that another cleanup, which failed,
    // had registered. The error has the scope's text.
    static void LateDisposal()
    {
        using var provider = Common().AddScoped<Shop.Numbered>().BuildServiceProvider();
        for (int i = 0; i < 2; i++)
        {
            var scope = provider.CreateScope();
#if ZERO && !ZERO_DOTNET
            Exception error = Catch.Run(() =>
            {
                Catch.Defer(() =>
                {
                    Catch.Defer(scope.Dispose);
                    throw new InvalidOperationException("no cleanup");
                });
                throw new InvalidOperationException(scope.ServiceProvider.GetRequiredService<Shop.Numbered>().Name);
            });
#else
            var error = new InvalidOperationException(scope.ServiceProvider.GetRequiredService<Shop.Numbered>().Name);
            scope.Dispose();
#endif
            using var next = provider.CreateScope(); // in the memory that was freed
            next.ServiceProvider.GetRequiredService<Shop.Numbered>();
            Console.WriteLine("closed late: " + error.Message);
        }
    }

#if ZERO && !ZERO_DOTNET
    static T Recover<T>(Func<T> open)
    {
        T saved = default;
        try
        {
            saved = open();
            throw new InvalidOperationException();
        }
        catch (InvalidOperationException) { return saved; }
    }

    static bool GenericScopes(ServiceProvider provider)
    {
        using var scope = Recover(() => provider.CreateScope());
        using var boxed = (IServiceScope)Recover(() => BoxObject(provider));
        return scope.ServiceProvider != null && boxed.ServiceProvider != null &&
            Recover(() => 42) == 42;
    }

    static object BoxObject(ServiceProvider provider) => provider.CreateScope();
    static IDisposable BoxDisposable(ServiceProvider provider) => provider.CreateScope();
    static IServiceScope BoxInterface(ServiceProvider provider) => provider.CreateScope();

    static bool BoxedScopes(ServiceProvider provider, bool factory)
    {
        object saved = null;
        IDisposable disposable = null;
        IServiceScope typed = null;
        object other = null;
        try
        {
            object copy = factory ? BoxObject(provider) : provider.CreateScope();
            saved = copy;
            disposable = factory ? BoxDisposable(provider) : provider.CreateScope();
            typed = factory ? BoxInterface(provider) : provider.CreateScope();
            other = provider;
            throw new InvalidOperationException();
        }
        catch (InvalidOperationException)
        {
            return ((IServiceScope)saved).ServiceProvider != null &&
                ((IServiceScope)disposable).ServiceProvider != null &&
                typed.ServiceProvider != null && ReferenceEquals(other, provider);
        }
        finally
        {
            typed?.Dispose();
            disposable?.Dispose();
            ((IDisposable)saved)?.Dispose();
        }
    }

    static bool SeparateRollbacks(ServiceProvider provider)
    {
        int first = 0, second = 0;
        var error = Catch.Run(() =>
        {
            var a = provider.CreateScope();
            Catch.Defer(() => first++);
            var b = provider.CreateScope();
            Catch.Defer(() => second++);
            try
            {
                try { throw new InvalidOperationException(); }
                finally { a.Dispose(); }
            }
            catch (InvalidOperationException)
            {
                _ = b.ServiceProvider;
                b.Dispose();
            }
        });
        return error == null && first == 1 && second == 0;
    }

    static ServiceScope BeginWork(ServiceProvider provider)
    {
        var scope = provider.CreateScope();
        var work = scope.ServiceProvider.GetRequiredService<Shop.Work>();
        Catch.Defer(work.Rollback);
        Catch.Defer(() => Log.Add("first"));
        return scope;
    }

    static ServiceScope RecoverWork(ServiceProvider provider, bool fail)
    {
        ServiceScope scope = default;
        try
        {
            scope = BeginWork(provider);
            throw new InvalidOperationException("local");
        }
        catch
        {
            Log.Add("caught");
            if (fail) throw;
            return scope;
        }
    }

    static bool RetainedWork(ServiceProvider provider)
    {
        if (Catch.Run(() => RecoverWork(provider, false), out ServiceScope kept) != null)
            return false;
        kept.Dispose();
        if (!Log.CheckWork(false)) return false;
        var error = Catch.Run(() => RecoverWork(provider, true));
        return error?.Message == "local" && Log.CheckWork(true);
    }

    static IServiceProvider ReadNow(Func<IServiceProvider> read) => read();

    static bool LocalCallbacks(ServiceProvider provider)
    {
        try
        {
            using var scope = provider.CreateScope();
            Func<IServiceProvider> read = () => scope.ServiceProvider;
            return ReferenceEquals(read(), ReadNow(() => scope.ServiceProvider));
        }
        catch { return false; }
    }

    static bool ScopeInHandler(ServiceProvider provider)
    {
        ServiceScope scope = default;
        Shop.Work original = null;
        try
        {
            scope = provider.CreateScope();
            original = scope.ServiceProvider.GetRequiredService<Shop.Work>();
            throw new InvalidOperationException("retry");
        }
        catch (InvalidOperationException)
        {
            var work = scope.ServiceProvider.GetRequiredService<Shop.Work>();
            if (!ReferenceEquals(original, work)) return false;
            work.Rollback();
            return true;
        }
        finally
        {
            scope.Dispose();
            Log.Add("finished");
        }
    }

    static void Abandon(ServiceProvider provider)
    {
        // No using. The caller's recovery point closes this scope.
        var scope = provider.CreateScope();
        var tenant = scope.ServiceProvider.GetRequiredService<Shop.Numbered>();
        throw new InvalidOperationException(tenant.Name);
    }

    static string RecoverMessage(ServiceProvider provider, Arena child)
    {
        // SAFETY: close this scope before constructing the exception.
        Arena.ObjectScope inner;
        unsafe { inner = child.AllocateObjectsHere(); }
        try
        {
            inner.Dispose();
            Abandon(provider);
            return null;
        }
        catch (InvalidOperationException e) { return e.Message; }
    }

    static bool RecoveryArena()
    {
        using var provider = Common().AddScoped<Shop.Numbered>().BuildServiceProvider();
        var parent = Arena.Create();
        var child = Arena.Create();
        string message;
        // SAFETY: only the comparison result outlives these arenas.
        unsafe
        {
            using (parent.AllocateObjectsHere())
            {
                RecoverMessage(provider, child); // warm up the provider and copy helpers
                using (Arena.GuardHeapAllocations())
                    message = RecoverMessage(provider, child);
            }
            bool copied = message != null && !ReferenceEquals(message, parent.CopyOut(message));
            child.Destroy();
            parent.Destroy();
            return copied;
        }
    }
#endif

    // The inner exception is on the heap, and its text in the scope.
    static void HeapInner()
    {
        using var provider = Common().AddScoped<Shop.Numbered>().AddScoped<Shop.Wraps>().BuildServiceProvider();
        for (int i = 0; i < 2; i++)
        {
            Exception error = null;
            using (var scope = provider.CreateScope())
            {
                // Caught inside the scope, and read after it.
#if ZERO && !ZERO_DOTNET
                error = Catch.Run(() => scope.ServiceProvider.GetRequiredService<Shop.Wraps>());
#else
                try { scope.ServiceProvider.GetRequiredService<Shop.Wraps>(); }
                catch (Exception e) { error = e; }
#endif
            }
            using var next = provider.CreateScope();
            next.ServiceProvider.GetRequiredService<Shop.Numbered>();
            Console.WriteLine(error.Message + ": " + error.InnerException.Message);
        }
    }

    // What the exception holds is outside the scope, and points into it.
    static void Details()
    {
        using var provider = Common().AddScoped<Shop.Numbered>().BuildServiceProvider();
        for (int i = 0; i < 2; i++)
        {
            Exception error = null;
#if ZERO && !ZERO_DOTNET
            error = Catch.Run(() => FailWithDetails(provider));
#else
            try { FailWithDetails(provider); } catch (Exception e) { error = e; }
#endif
            using var next = provider.CreateScope();
            next.ServiceProvider.GetRequiredService<Shop.Numbered>();
            var details = ((Shop.DetailedException)error).Details;
            bool found = false;
            foreach (var tenant in details.Orders.Keys) found = details.Orders.ContainsKey(tenant);
            bool alsoFound = true;
            foreach (var key in details.Frozen.Keys) alsoFound &= details.Frozen.ContainsKey(key);
            string deepest = "";
            foreach (string name in details.Stack) deepest = name;
            Console.WriteLine("also: " + details.Sorted[5] + ", " + details.Queue.Dequeue() + ", " + deepest);
            Console.WriteLine("details: " + details.Info.Name + ", " + details.Lines[0] + ", key found " + found +
                " " + alsoFound + ", " + details.Chain.Last.Value);
        }
    }

    // Each version shares most of its nodes with the others.
    static void Versions()
    {
        using var provider = Common().AddScoped<Shop.Numbered>().BuildServiceProvider();
        Exception error = null;
#if ZERO && !ZERO_DOTNET
        error = Catch.Run(() => FailWithVersions(provider));
#else
        try { FailWithVersions(provider); } catch (Exception e) { error = e; }
#endif
        using var next = provider.CreateScope();
        next.ServiceProvider.GetRequiredService<Shop.Numbered>();
        var versions = (Shop.VersionsException)error;
        int keys = 0, found = 0;
        foreach (var map in versions.Maps)
            foreach (var key in map.Keys) { keys++; if (map.ContainsKey(key)) found++; }
        foreach (var set in versions.Sets)
            foreach (var key in set) { keys++; if (set.Contains(key)) found++; }
        Console.WriteLine("versions: " + found + " of " + keys + " keys found");
    }

    // A dictionary on the heap outlives the arena that the exception goes to.
    static void OutlivesTheArena()
    {
        using var provider = Common().AddScoped<Shop.Numbered>().BuildServiceProvider();
        var mine = new List<Shop.Numbered>();
        var map = ImmutableDictionary<Shop.Numbered, int>.Empty;
        for (int i = 0; i < 12; i++)
        {
            mine.Add(new Shop.Numbered());
            map = map.Add(mine[i], i);
        }
        Action fail = () =>
        {
            using var scope = provider.CreateScope();
            var key = scope.ServiceProvider.GetRequiredService<Shop.Numbered>();
#if ZERO && !ZERO_DOTNET
            using (System.Runtime.ObjectAllocator.Lasting())
#endif
                map = map.Add(key, 12);
            throw new Shop.VersionsException([map], []);
        };
#if ZERO && !ZERO_DOTNET
        Arena arena = Arena.Create();
        unsafe { using (arena.AllocateObjectsHere()) Catch.Run(fail); } // SAFETY: only the error is made there, and it isn't used
#else
        try { fail(); } catch (Exception) { }
#endif
        foreach (var key in map.Keys)
            if (!mine.Contains(key)) { map = map.Remove(key); break; }
#if ZERO && !ZERO_DOTNET
        unsafe { arena.Destroy(); } // SAFETY: the error in it isn't used
#endif
        int found = 0;
        foreach (var key in mine) if (map.ContainsKey(key)) found++;
        Console.WriteLine("after the arena: " + found + " of " + map.Count);
    }

    static void FailWithVersions(IServiceProvider provider)
    {
        using var scope = provider.CreateScope();
        var keys = new Shop.Numbered[12];
        var map = ImmutableDictionary<Shop.Numbered, int>.Empty;
        var set = ImmutableHashSet<Shop.Numbered>.Empty;
        for (int i = 0; i < keys.Length; i++)
        {
            keys[i] = i == 6 ? scope.ServiceProvider.GetRequiredService<Shop.Numbered>() : new Shop.Numbered();
            map = map.Add(keys[i], i);
            set = set.Add(keys[i]);
        }
        var maps = new ImmutableDictionary<Shop.Numbered, int>[keys.Length];
        var sets = new ImmutableHashSet<Shop.Numbered>[keys.Length];
        for (int i = 0; i < keys.Length; i++)
        {
            maps[i] = map.SetItem(keys[i], 100);
            sets[i] = set.Remove(keys[i]);
        }
        throw new Shop.VersionsException(maps, sets);
    }

    static void FailWithDetails(IServiceProvider provider)
    {
        using var scope = provider.CreateScope();
        var tenant = scope.ServiceProvider.GetRequiredService<Shop.Numbered>();
        var details = new Shop.Details { Info = new Shop.OrderInfo { Name = tenant.Name } };
        details.Orders[tenant] = 1;
        details.Lines.Add(tenant.Name);
        for (int i = 0; i < 6; i++) details.Frozen = details.Frozen.Add(i == 3 ? tenant : new Shop.Numbered(), i);
        for (int i = 0; i < 6; i++) details.Sorted[i] = tenant.Name;
        for (int i = 0; i < 6; i++) details.Queue.Enqueue(tenant.Name, i);
        for (int i = 0; i < 6; i++) details.Stack = details.Stack.Push(tenant.Name);
        for (int i = 0; i < 6; i++) details.Chain.AddLast(i == 5 ? tenant.Name : "");
        throw new Shop.DetailedException(details);
    }

    static int Count<T>(IServiceProvider provider) where T : class
    {
        int count = 0;
        foreach (var item in provider.GetRequiredService<IEnumerable<T>>()) count++;
        foreach (var item in provider.GetService<IEnumerable<T>>()) count += 100;
        // A jump to the call itself.
        foreach (var item in (count == 0 ? provider : null).GetRequiredService<IEnumerable<T>>()) count += 1000;
        return count;
    }

    static string MessageOf(Action action)
    {
#if ZERO && !ZERO_DOTNET
        return Catch.Run(action)?.Message ?? "none";
#else
        try { action(); return "none"; } catch (Exception e) { return e.Message; }
#endif
    }

    // More than one service's Dispose throws.
    static void DisposeErrors()
    {
        var services = Common().AddScoped<Shop.Numbered>().AddScoped<Shop.WontClose>().AddScoped<Shop.WontCloseEither>()
            .AddScoped<Shop.ClosesOther>().AddScoped<Shop.ThrowsOther>();
        using var provider = services.BuildServiceProvider();
        Console.WriteLine("two errors: " + MessageOf(() =>
        {
            using var scope = provider.CreateScope();
            scope.ServiceProvider.GetRequiredService<Shop.WontClose>();
            scope.ServiceProvider.GetRequiredService<Shop.WontCloseEither>();
        }));
        // The first error's text is in a scope that a later one closes.
        for (int i = 0; i < 2; i++)
        {
            string message = MessageOf(() =>
            {
                using var scope = provider.CreateScope();
                scope.ServiceProvider.GetRequiredService<Shop.ThrowsOther>();
            });
            using var next = provider.CreateScope();
            next.ServiceProvider.GetRequiredService<Shop.Numbered>();
            Console.WriteLine("other scope's text: " + message);
        }
    }

    static int FailingValue(IServiceProvider provider)
    {
        using var scope = provider.CreateScope();
        var work = scope.ServiceProvider.GetRequiredService<Shop.Work>();
#if ZERO && !ZERO_DOTNET
        Catch.Defer(work.Rollback);
        lock (work) throw new InvalidOperationException("no value");
#else
        try { lock (work) throw new InvalidOperationException("no value"); }
        catch { work.Rollback(); throw; }
#endif
    }

    static void LazyRollback()
    {
        using var provider = Common().AddScoped<Shop.Work>().BuildServiceProvider();
        Fails("lazy", () => new Lazy<int>(() => FailingValue(provider)).Value.ToString());
        Log.Flush("lazy");
    }

    // An error whose Message throws doesn't keep the others from closing.
    static void UnreadableError()
    {
        using var provider = Common().AddScoped<Shop.Work>().AddScoped<Shop.Unreadable>().BuildServiceProvider();
        Exception error = null;
        Action action = () =>
        {
            using var scope = provider.CreateScope();
            scope.ServiceProvider.GetRequiredService<Shop.Work>();
            scope.ServiceProvider.GetRequiredService<Shop.Unreadable>();
        };
#if ZERO && !ZERO_DOTNET
        error = Catch.Run(action);
#else
        try { action(); } catch (Exception e) { error = e; }
#endif
        Log.Flush("unreadable: " + (error is Shop.UnreadableException));
    }

    // The container's own can't be replaced.
    static void BuiltIns()
    {
        using var provider = Common().AddSingleton<IServiceScopeFactory>(p =>
            new Shop.OwnFactory(p.GetRequiredService<IServiceScopeFactory>())).AddTransient<Shop.UsesFactory>().BuildServiceProvider();
        int count = 0, none = 0;
        foreach (var item in provider.GetServices<IServiceScopeFactory>()) if (item is not Shop.OwnFactory) count++;
        foreach (var item in provider.GetServices<IServiceProvider>()) none++;
        Console.WriteLine("built in: " + (provider.GetRequiredService<IServiceScopeFactory>() is Shop.OwnFactory) + " " +
            provider.GetRequiredService<Shop.UsesFactory>().Own + " " + count + " " + none);
        // One that the program registers gives way to the scope's own, also in a list.
        using var registered = new ServiceCollection().AddSingleton<IServiceProvider>(provider)
            .AddSingleton<IServiceProvider>(provider).AddScoped<Shop.Tenant>().BuildServiceProvider();
        using var scope = registered.CreateScope();
        foreach (var item in scope.ServiceProvider.GetServices<IServiceProvider>())
            Console.WriteLine("listed: " + (ReferenceEquals(item, provider) ? "the registered one" : "the scope's " +
                ReferenceEquals(item.GetService<Shop.Tenant>(), scope.ServiceProvider.GetService<Shop.Tenant>())));
    }

    static int Both<A, B>(IServiceProvider provider) where A : class where B : class =>
        (provider.GetRequiredService<A>() != null ? 1 : 0) + (provider.GetRequiredService<B>() != null ? 1 : 0);

    static T Resolve<T>(IServiceProvider provider) => provider.GetRequiredService<T>();

    // Holds T's provider, and asks later.
    sealed class Later<T>(IServiceProvider provider)
    {
        public T Value => provider.GetRequiredService<T>();
    }

    delegate T Ask<T>(IServiceProvider provider);

    class Asker<T> { public virtual T For(IServiceProvider provider) => provider.GetRequiredService<T>(); }

    // Nothing to do with services, whose items can't be spans.
    sealed class Lines : IEnumerable<ReadOnlySpan<char>>, IEnumerator<ReadOnlySpan<char>>
    {
        int _line;
        public ReadOnlySpan<char> Current => "ab".AsSpan(0, _line);
        object System.Collections.IEnumerator.Current => null;
        public bool MoveNext() => ++_line < 3;
        public void Reset() => _line = 0;
        public void Dispose() { }
        public IEnumerator<ReadOnlySpan<char>> GetEnumerator() => this;
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => this;
    }
    sealed class Reader(IEnumerable<ReadOnlySpan<char>> lines) { public int Length => Characters(lines); }
    static IServiceCollection AddLines<T>(IServiceCollection services, Func<IServiceProvider, IEnumerable<T>> make)
        where T : allows ref struct => services.AddTransient<IEnumerable<T>>(make);
    static int Characters<T>(T lines)
    {
        int count = 0;
        foreach (var line in (IEnumerable<ReadOnlySpan<char>>)(object)lines) count += line.Length;
        return count;
    }
    static int Count<T>(T lines) => lines is null ? 0 : 1;
    static int Through<T>(IEnumerable<T> lines) where T : allows ref struct => Count<IEnumerable<T>>(lines);

    static void Helpers()
    {
        using var provider = Common().BuildServiceProvider();
        int count = 0;
        foreach (var item in Resolve<IEnumerable<Shop.IPlugin>>(provider)) count++;
        foreach (var item in new Later<IEnumerable<Shop.IReader>>(provider).Value) count++;
        Func<IServiceProvider, IEnumerable<Shop.IWriter>> ask = Resolve<IEnumerable<Shop.IWriter>>;
        foreach (var item in ask(provider)) count++;
        Ask<IEnumerable<Shop.INobody>> own = p => p.GetRequiredService<IEnumerable<Shop.INobody>>();
        foreach (var item in own(provider)) count += 100;
        own = Resolve<IEnumerable<Shop.INobody>>;
        foreach (var item in own(provider)) count += 100;
        Asker<IEnumerable<Shop.IC>> asker = new();
        Ask<IEnumerable<Shop.IC>> through = asker.For;
        foreach (var item in through(provider)) count++;
        Console.WriteLine("both: " + Both<IEnumerable<Shop.INobody>, IEnumerable<Shop.INobodyElse>>(provider));
        int none = 0;
        foreach (int item in Resolve<IEnumerable<int>>(provider)) none++;
        Console.WriteLine("no numbers: " + none);
        using var spans = AddLines<ReadOnlySpan<char>>(new ServiceCollection(), _ => new Lines())
            .AddTransient<Reader>().BuildServiceProvider();
        Console.WriteLine("lines from services: " + Characters(spans.GetRequiredService<IEnumerable<ReadOnlySpan<char>>>()) + " " +
            spans.GetRequiredService<Reader>().Length + " " + Characters(Resolve<IEnumerable<ReadOnlySpan<char>>>(spans)));
        Console.WriteLine("lines: " + Characters<IEnumerable<ReadOnlySpan<char>>>(new Lines()) + " " + Through<ReadOnlySpan<char>>(new Lines()));
        Console.WriteLine("helpers: " + count + " " + Resolve<Shop.IClock>(provider).Hour);
    }

    static void FailWithCache(IServiceProvider provider, object[] cache)
    {
        using var scope = provider.CreateScope();
        throw new Shop.CacheException(cache, scope.ServiceProvider.GetRequiredService<Shop.Numbered>().Name);
    }

    // An exception with a scope's text, that also leads to a dictionary the
    // program uses: that one is left alone.
    static void SharedTable()
    {
        using var provider = Common().AddScoped<Shop.Numbered>().BuildServiceProvider();
        var hashes = new Shop.CountsHashes();
        var details = new Shop.Details { Table = new Dictionary<string, int>(hashes) { ["a"] = 1, ["b"] = 2 } };
        int before = hashes.Count;
        Fails("shared table", () =>
        {
            using var scope = provider.CreateScope();
            throw new Shop.DetailedException(details, scope.ServiceProvider.GetRequiredService<Shop.Numbered>().Name);
        });
        // A cache: the dictionary's values are the list's nodes.
        var order = new LinkedList<string>();
        var nodes = new Dictionary<string, LinkedListNode<string>>(hashes) { ["a"] = order.AddLast("a"), ["b"] = order.AddLast("b") };
        before += 2;
        Fails("shared cache", () => FailWithCache(provider, [nodes, order]));
        Fails("shared cache", () => FailWithCache(provider, [order, nodes]));
        Console.WriteLine("hashed again: " + (hashes.Count - before));
    }

    // The report opens its second file after the callback is registered.
    static void LateFile()
    {
        using var provider = Common().AddScoped<Shop.Report>().AddScoped<Shop.Work>().BuildServiceProvider();
        Fails("late file", () =>
        {
            using var scope = provider.CreateScope();
            var report = scope.ServiceProvider.GetRequiredService<Shop.Report>();
            var work = scope.ServiceProvider.GetRequiredService<Shop.Work>();
#if ZERO && !ZERO_DOTNET
            Catch.Defer(work.Rollback);
            report.Add("[late]");
            throw new InvalidOperationException("no report");
#else
            try
            {
                report.Add("[late]");
                throw new InvalidOperationException("no report");
            }
            catch { work.Rollback(); throw; }
#endif
        });
        Log.Flush("late");
        Console.WriteLine(File.ReadAllText("injection-first.txt") + File.ReadAllText("injection-second.txt"));
        File.Delete("injection-first.txt");
        File.Delete("injection-second.txt");
    }

    // A factory gives the same object again, with few and with many others.
    static void Repeats()
    {
        foreach (int others in new[] { 1, 40 })
        {
            using var provider = new ServiceCollection().AddScoped<Shop.Work>().AddTransient<Shop.Around>(_ => new Shop.Around())
                .AddTransient<IDisposable>(p => p.GetRequiredService<Shop.Work>()).BuildServiceProvider();
            using (var scope = provider.CreateScope())
            {
                scope.ServiceProvider.GetRequiredService<Shop.Work>();
                for (int i = 0; i < others; i++)
                {
                    scope.ServiceProvider.GetRequiredService<Shop.Around>();
                    scope.ServiceProvider.GetRequiredService<IDisposable>();
                }
            }
            Log.Flush("repeats");
        }
        Console.WriteLine("generic: " + Count<Shop.IPlugin>(Common().BuildServiceProvider()));
    }

    static async Task Late(Shop.Numbered tenant)
    {
        await Task.Delay(1);
        throw new InvalidOperationException(tenant.Name); // the scope's own text
    }

    static void NoItems()
    {
        using var provider = Common().BuildServiceProvider();
        int count = 0;
        foreach (var plugin in provider.GetRequiredService<IEnumerable<Shop.IPlugin>>()) count++;
        foreach (var plugin in provider.GetService<IEnumerable<Shop.IPlugin>>()) count++;
        foreach (var plugin in provider.GetServices<Shop.IPlugin>()) count++;
        using var scope = provider.CreateScope();
        foreach (var plugin in scope.ServiceProvider.GetService<IEnumerable<Shop.IPlugin>>()) count++;
        Console.WriteLine("no plugins: " + count);
    }

    static void DisposeThrows()
    {
        var services = Common();
        services.AddScoped<Shop.BadClose>();
        using var provider = services.BuildServiceProvider();
        Fails("dispose throws", () =>
        {
            using var scope = provider.CreateScope();
            Console.WriteLine(scope.ServiceProvider.GetRequiredService<Shop.BadClose>().Id > 0);
        });
        Log.Flush("after a failed dispose");
    }

    static void Validation()
    {
        var services = Common();
        services.AddSingleton<Shop.HoldsScoped>();
        services.AddSingleton<Shop.IPlugin, Shop.First>();
        services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true }).Dispose();
        services.AddScoped<Shop.A>();
        bool refused = false;
#if ZERO && !ZERO_DOTNET
        refused = Catch.Run(() => services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true })) != null;
#else
        try { services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true }); }
        catch (AggregateException) { refused = true; }
#endif
        Console.WriteLine("validated on build: " + refused);
    }

    // A scope held across awaits, in handlers of which some throw.
    static async Task<string> Handle(IServiceProvider provider, int request)
    {
        using var scope = provider.CreateScope();
        var orders = scope.ServiceProvider.GetRequiredService<Shop.IOrders>();
        await Task.Delay(5 + request);
        var again = scope.ServiceProvider.GetRequiredService<Shop.IOrders>();
        if (!ReferenceEquals(orders, again)) return "another scope's";
        await Task.Yield();
        if (request % 2 == 1) throw new InvalidOperationException("request " + request + " failed at " + orders.Describe().Length);
        return "request " + request + " served, " + orders.Describe().Length;
    }

    static void Async()
    {
        using var provider = Common().AddShop(true).BuildServiceProvider();
        var tasks = new Task<string>[4];
        for (int i = 0; i < tasks.Length; i++) tasks[i] = Handle(provider, i);
        for (int i = 0; i < tasks.Length; i++)
        {
            var task = tasks[i];
            if (i % 2 == 0) Console.WriteLine(task.GetAwaiter().GetResult());
            else Fails("async", () => task.GetAwaiter().GetResult());
        }
        Log.Flush("async", sorted: true);
    }

    static int Main()
    {
        Lifetimes();
        Choices();
        Factories();
        Errors();
        Throws();
        DisposeThrows();
        Files();
        Texts();
        SharedObjects();
        ProviderFails();
        KeptProvider();
        Nulls();
        TryAddFactories();
        TextFromTask().GetAwaiter().GetResult();
        ClosedByCleanup();
        RollsBack();
        RollsBackInFactories();
        DefersInService();
        LambdaInFactory();
        LambdaFromOutside();
        LambdaInLoop();
        LambdaInHelper();
        LambdaInRounds();
        LambdaFromOutsideRounds();
        FactoryWaits();
        LambdaWithoutVariables();
        LateDisposal();
        HeapInner();
        Details();
        Versions();
        OutlivesTheArena();
        Repeats();
        Helpers();
        SharedTable();
        LateFile();
        DisposeErrors();
        BuiltIns();
        LazyRollback();
        UnreadableError();
        NoItems();
        Validation();
        Async();
#if ZERO && !ZERO_DOTNET
        if (!RecoveryArena()) return 1;
        using (var provider = new ServiceCollection().AddScoped<Shop.Work>().BuildServiceProvider())
        {
            for (int i = 0; i < 2; i++)
            {
                if (!GenericScopes(provider)) return 7;
                if (!BoxedScopes(provider, i == 0)) return 6;
                if (!SeparateRollbacks(provider)) return 5;
                if (!LocalCallbacks(provider)) return 4;
                if (!RetainedWork(provider)) return 3;
                if (!ScopeInHandler(provider)) return 2;
                Log.CheckRollback();
            }
        }
#endif
        Console.WriteLine("injection passed");
        return 0;
    }
}
