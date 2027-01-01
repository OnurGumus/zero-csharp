using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

// With the container in a program, a try may still store objects anywhere.
using var provider = new ServiceCollection().AddScoped<Clock>().BuildServiceProvider();
using (var scope = provider.CreateScope())
{
    var keeper = new Keeper();
    keeper.Store("text", scope.ServiceProvider.GetRequiredService<Clock>());
    keeper.Generic(5);
    keeper.Generic("five");
    Console.WriteLine(await keeper.Later(42));
}
Console.WriteLine(Clock.Closed ? "closed" : "still open");

Hidden.ByReference(provider);
Hidden.Aliased(provider);
Hidden.AliasedGeneric(() => provider.CreateScope());
Visible.Around(provider, true);
Visible.BeforeFinally<string>(provider, true, "old");
Visible.Earlier(provider);
Visible.Inspect(provider);
Visible.Overwrite(provider, false);
Visible.Overwrite(provider, true);
Visible.Early(provider, "early", true);
await Visible.EarlyAsync(provider, "later");
await Visible.Branches(provider, "branch", false);
await Visible.Branches(provider, "other", true);
Visible.CloseAll(new List<ServiceScope> { provider.CreateScope(), provider.CreateScope() });
await Hidden.Later(provider);
Hidden.Enumerate(provider);
Hidden.Old(provider);
Visible.Calls(provider);
Visible.Elements(provider);
Visible.Own(provider, true);
Visible.Own(provider, false);
Visible.Arguments(provider, true);
Visible.Arguments(provider, false);
Visible.References(provider, new[] { "" }, new object[1], "slot");

using var cache = new MemoryCache(new MemoryCacheOptions());
for (int i = 0; i < 2; i++)
    Console.WriteLine(await cache.GetOrCreateAsync("price", static async entry => { await Task.Yield(); return 300; }));
cache.Set("name", "tea");
Console.WriteLine(cache.TryGetValue("name", out string name) ? name : "none");

Services.Caught(provider);
Services.Boxed(provider);
Services.AliasRead(provider);
Services.AliasWrite(provider);
Services.InFinally(provider, false);
Services.InFinally(provider, true);
Services.Constrained<ServiceScope>(provider.CreateScope);
await Services.GenericAsync<int>(provider);
Services.After(provider);
await Services.Later(provider);
Services.Using(provider);

class Clock : IDisposable
{
    public static bool Closed;
    public string Name = new string('c', 3);
    public void Dispose() { Closed = true; Name = "disposed"; }
}

// Scopes that methods hand over as objects, for a local that the handler uses.
static class Hidden
{
    static IEnumerator<ServiceScope> s_all;
    static object Open(ServiceProvider provider) => provider.CreateScope();
    static void Open(ServiceProvider provider, out object made) { object scope = provider.CreateScope(); made = scope; }
    static Clock Get(object scope) => ((IServiceScope)scope).ServiceProvider.GetRequiredService<Clock>();

    // The build can't tell that these are scopes. The catch closes them.
    static void Check(string what, object kept)
    {
        try { string name = Get(kept).Name; Console.WriteLine($"{what}: {name}"); }
        catch (ObjectDisposedException) { Console.WriteLine($"{what}: closed"); }
    }

    public static void ByReference(ServiceProvider provider)
    {
        object kept = null;
        try { Open(provider, out kept); Console.WriteLine(Get(kept).Name); throw new Exception(); }
        catch { Check("out", kept); }
    }

    // The handler reads it with another name.
    public static void Aliased(ServiceProvider provider)
    {
        object kept = null;
        ref object other = ref kept;
        try { kept = Open(provider); throw new Exception(); }
        catch { Check("alias", other); ((IDisposable)other).Dispose(); }
    }

    public static void AliasedGeneric<T>(Func<T> open)
    {
        T kept = default;
        ref T other = ref kept;
        try { kept = open(); throw new Exception(); }
        catch { Check("generic alias", other); ((IDisposable)other).Dispose(); }
    }

    static bool TryNext(int i, ref object current) => i == 0;

    public static async Task Later(ServiceProvider provider)
    {
        for (int i = 0; i < 2; i++)
        {
            object kept = null;
            await Task.Yield();
            try { kept = Open(provider); Console.WriteLine(Get(kept).Name); throw new Exception(); }
            catch { Check("async", kept); }
            await Task.Yield();
        }
        // An old object of a closed scope may be passed on, as long as nobody looks at it.
        object current = null, old = null;
        try { using var scope = provider.CreateScope(); current = scope.ServiceProvider.GetRequiredService<Clock>(); }
        catch { }
        await Task.Yield();
        try { old = current; current = null; throw new Exception(); }
        catch { Console.WriteLine($"{old == null} {current == null}"); }
    }

    public static void Old(ServiceProvider provider)
    {
        object current = null;
        for (int i = 0; i < 3; i++)
        {
            bool found = false;
            try
            {
                found = TryNext(i, ref current);
                using (var scope = provider.CreateScope())
                    if (found) current = scope.ServiceProvider.GetRequiredService<Clock>();
                    else current = null;
                throw new Exception();
            }
            catch { Console.WriteLine($"{found} {current == null}"); }
        }
    }

    // The enumerator has a scope only as a type argument.
    public static void Enumerate(ServiceProvider provider)
    {
        using var scope = provider.CreateScope();
        var scopes = new List<ServiceScope> { scope };
        lock (scopes) s_all = scopes.GetEnumerator();
        while (s_all.MoveNext()) Console.WriteLine(Get(s_all.Current).Name);
    }
}

// Scopes in the arguments of ordinary calls, and references to something else.
static class Visible
{
    static bool Find(ServiceScope scope, out object found) { found = scope.ServiceProvider.GetRequiredService<Clock>(); return true; }
    static T Get<T>(ref T cache, ServiceScope scope) where T : class => cache ??= scope.ServiceProvider.GetRequiredService<Clock>() as T;
    static bool Handle<T>(in T request, ServiceScope scope) => scope.ServiceProvider != null;

    class Options { public string Name { get; init; } }
    static string Named(object key, ServiceScope scope, Options options, out object name) { name = options.Name; return (string)key; }

    public static void Calls(ServiceProvider provider)
    {
        var table = new Dictionary<string, string> { ["a"] = "text" };
        var request = (1, 2L);
        for (int i = 0; i < 2; i++)
        {
            Clock cached = null;
            try
            {
                using (var scope = provider.CreateScope())
                    if (Find(scope, out object found)) Console.WriteLine(((Clock)found).Name + Get(ref cached, scope).Name + Handle(in request, scope));
                // `found` is a closed scope's service now. Nothing may look at it.
                if (table.TryGetValue("a", out string text)) Console.WriteLine(text);
                using var last = provider.CreateScope();
                object key = "key ";
                Console.WriteLine(Named(key, last, new Options { Name = "name" }, out object name) + name);
                throw new Exception();
            }
            catch { }
        }
    }

    static IServiceScope Current { get; set; }

    // Scopes that were opened before the try, moved between arrays.
    public static void Elements(ServiceProvider provider)
    {
        var scopes = new IServiceScope[] { provider.CreateScope(), provider.CreateScope(), provider.CreateScope() };
        var opened = new[] { scopes[0], scopes[1], scopes[2] };
        var row = new object[3];
        var owned = new IDisposable[1];
        object single = provider.CreateScope();
        bool some = scopes.Length == 3;
        try
        {
            for (int i = 0; i < 2; i++) scopes[i] = scopes[i + 1];
            var pair = new[] { scopes[0], scopes[1] };
            row[0] = pair[0];
            row[1] = single ?? "none";
            row[2] = some ? single : "none";
            scopes[2] = Current = opened[2];
            owned[0] = scopes[0];
            throw new Exception();
        }
        catch
        {
            foreach (object scope in row) Console.Write(((IServiceScope)scope).ServiceProvider.GetRequiredService<Clock>().Name + " ");
            Console.WriteLine($"{ReferenceEquals(owned[0], opened[1])} {ReferenceEquals(scopes[2], Current)}");
        }
        foreach (var scope in opened) scope.Dispose();
        ((IDisposable)single).Dispose();
    }

    class Fake : IServiceScope
    {
        public IServiceProvider ServiceProvider => null;
        public void Dispose() { }
    }
    interface ISession { string Name { get; } }
    struct Session(ServiceScope scope) : ISession { public string Name => scope.ServiceProvider.GetRequiredService<Clock>().Name; }
    class Node<T> { public T Value; }

    // A scope class of the program's own, and a field whose type only the generic argument tells.
    public static void Own(ServiceProvider provider, bool some)
    {
        var scopes = new IServiceScope[] { provider.CreateScope(), null, null, null };
        var owned = new IDisposable[1];
        var row = new object[1];
        var session = new Session(provider.CreateScope());
        var node = new Node<ISession>();
        (ISession Session, int Number) pair = default;
        try
        {
            scopes[1] = some ? scopes[0] : new Fake();
            scopes[2] = some ? scopes[0] : scopes[1] as Fake;
            owned[0] = some ? scopes[0] : new Fake();
            row[0] = some ? scopes[0] : new Fake();
            node.Value = session;
            pair.Session = session;
            throw new Exception();
        }
        catch { }
        Console.WriteLine($"{scopes[1] is Fake} {scopes[2] is Fake} {owned[0] is Fake} {row[0] is Fake} {node.Value.Name} {pair.Session.Name}");
    }

    class Wrapper(ServiceScope scope) { public ServiceScope Scope => scope; public string Name => scope.ServiceProvider.GetRequiredService<Clock>().Name; }
    class Label(object text) { public object Text => text; }
    static bool Look(object key, ref object found) { found = key; return true; }

    // Scopes that were opened before the try, in a using and a lock.
    public static void Around(ServiceProvider provider, bool some)
    {
        using var stream = new System.IO.MemoryStream();
        object single = provider.CreateScope();
        using var scope = provider.CreateScope();
        var row = new object[1];
        object found = null;
        lock (row)
            try
            {
                row[0] = some ? single : "none";
                s_kept = new Wrapper(scope);
                object key = new Wrapper(scope);
                Look(key, ref found);
                throw new Exception();
            }
            catch
            {
                Console.WriteLine($"{((IServiceScope)row[0]).ServiceProvider.GetRequiredService<Clock>().Name} " +
                    $"{((Wrapper)s_kept).Name} {((Wrapper)found).Name}");
            }
        ((IDisposable)single).Dispose();
        try
        {
            object copy = scope;
            row[0] = some ? copy : null;
            throw new Exception();
        }
        catch { Console.WriteLine(((IServiceScope)row[0]).ServiceProvider.GetRequiredService<Clock>().Name); }
        var holder = new Wrapper(scope);
        try
        {
            var held = holder.Scope;
            object copy = held;
            object wrapper = new Wrapper(held);
            row[0] = some ? copy : null;
            found = some ? wrapper : null;
            throw new Exception();
        }
        catch
        {
            Console.WriteLine($"{((IServiceScope)row[0]).ServiceProvider.GetRequiredService<Clock>().Name} {((Wrapper)found).Name}");
        }
        var all = new List<ServiceScope> { scope };
        var table = new Dictionary<string, object> { ["open"] = scope };
        try
        {
            foreach (var one in all.ToArray()) s_kept = new Wrapper(one);
            found = new Wrapper((ServiceScope)table.GetValueOrDefault("open"));
            object first = all.ToArray()[0];
            row[0] = some ? first : null;
            throw new Exception();
        }
        catch
        {
            Console.WriteLine($"{((Wrapper)s_kept).Name} {((Wrapper)found).Name} " +
                ((IServiceScope)row[0]).ServiceProvider.GetRequiredService<Clock>().Name);
        }
        // Release does the same with the variables of two blocks.
        try
        {
            object value = provider.CreateScope();
            Console.WriteLine(value is IDisposable);
            ((IDisposable)value).Dispose();
            value = s_name;
            Look(value, ref found);
            s_kept = value;
            found = new Label(value);
            row[0] = some ? value : null;
            throw new Exception();
        }
        catch { Console.WriteLine($"{(string)s_kept} {(string)((Label)found).Text} {(string)row[0]}"); }
    }

    static object Property { get; set; }
    static object s_text;

    interface IHolder { IServiceScope Scope { get; } }
    sealed class Holder(IServiceScope scope) : IHolder { public IServiceScope Scope { get; } = scope; }
    static IServiceScope s_current, s_fallback;
    static IServiceScope Selected
    {
        get { return s_current ?? s_fallback; }
    }

    // Both the field-backed properties and the cast refer to the same earlier scope.
    public static void Earlier(ServiceProvider provider)
    {
        object earlier = provider.CreateScope();
        s_current = s_fallback = Current = (IServiceScope)earlier;
        var holder = new Holder(Current);
        try
        {
            Property = holder.Scope;
            object selected = Selected;
            if (selected != null) s_kept = selected;
            object saved = Current;
            if (saved != null) Property = saved;
        }
        finally
        {
            object copy = (IServiceScope)earlier;
            if (copy != null) s_kept = copy;
        }
        if (!ReferenceEquals(Property, earlier) || !ReferenceEquals(s_kept, earlier))
            throw new Exception("Lost the earlier scope");
        Property = s_kept = s_current = s_fallback = Current = null;
        ((IDisposable)earlier).Dispose();
    }

    // The using and lock introduce finally blocks outside the one that reads the row.
    public static void BeforeFinally<T>(ServiceProvider provider, bool some, object text)
    {
        var all = new[] { provider.CreateScope() };
        using var stream = new System.IO.MemoryStream();
        var previous = new Wrapper(provider.CreateScope());
        object single = provider.CreateScope();
        using var scope = all[0];
        var row = new object[1];
        lock (row)
        {
            try
            {
                row[0] = some ? single : null;
                s_kept = previous;
                var session = new Wrapper(all[0]);
                Property = new Wrapper(session.Scope);
                s_text = (T)text;
            }
            finally
            {
                Console.WriteLine($"{((IServiceScope)row[0]).ServiceProvider != null} " +
                    $"{((Wrapper)s_kept).Name} {((Wrapper)Property).Name} {(string)s_text}");
            }
        }
        ((IDisposable)single).Dispose();
        previous.Scope.Dispose();
    }

    static void Store(ref object kept, object inspect, object value)
    {
        // This helper has already been rewritten when Inspect is checked.
        try
        {
            object copy = value;
            if (inspect == null) throw new Exception();
            kept = copy;
        }
        finally { s_text = "done"; }
    }

    public static void Inspect(ServiceProvider provider)
    {
        object kept = null;
        try
        {
            object made = provider.CreateScope();
            object other;
            try { other = provider.CreateScope(); }
            finally { other = "value"; }
            Store(ref kept, made, other);
            throw new Exception();
        }
        catch { Console.WriteLine(kept); }
    }

    // Neither a write followed by a throw nor a value overwritten on
    // both exits from the cleanup reaches the field store.
    public static void Overwrite(ServiceProvider provider, bool some)
    {
        object other = null;
        try
        {
            try { other = provider.CreateScope(); }
            finally
            {
                if (some) other = "yes";
                else other = "no";
            }
            s_kept = other;
            try { other = "before"; }
            finally
            {
                try { s_text = "inside"; }
                finally { other = provider.CreateScope(); }
                other = "after";
            }
            s_kept = other;
            try
            {
                if (some)
                {
                    other = provider.CreateScope();
                    throw new Exception();
                }
                other = "safe";
            }
            finally { if (some) other = "also safe"; }
            s_kept = other;
        }
        catch { }
    }

    // The variable gets a scope only after it was stored.
    public static void Early(ServiceProvider provider, object value, bool some)
    {
        var row = new object[1];
        try
        {
            s_kept = value;
            row[0] = some ? value : null;
            value = provider.CreateScope();
            Console.WriteLine(value is IDisposable);
            ((IDisposable)value).Dispose();
            throw new Exception();
        }
        catch { Console.WriteLine($"{(string)s_kept} {(string)row[0]}"); }
    }

    public static async Task EarlyAsync(ServiceProvider provider, object value)
    {
        try
        {
            s_kept = value;
            await Task.Yield();
            value = provider.CreateScope();
            await Task.Yield();
            ((IDisposable)value).Dispose();
            throw new Exception();
        }
        catch { Console.WriteLine((string)s_kept); }
    }

    // Only the other branch opens a scope.
    public static async Task Branches(ServiceProvider provider, object value, bool some)
    {
        try
        {
            await Task.Yield();
            if (some) { value = provider.CreateScope(); ((IDisposable)value).Dispose(); }
            else s_kept = value;
            await Task.Yield();
            throw new Exception();
        }
        catch { Console.WriteLine((string)s_kept); }
    }

    static bool ReadProvider<T>(ref readonly T scope) where T : IServiceScope => scope.ServiceProvider != null;
    static bool HasProvider<T>(in T scope) where T : IServiceScope => scope.ServiceProvider != null;

    // Neither passing a scope by readonly reference nor iterating the list saves it.
    public static void CloseAll<T>(List<T> all) where T : struct, IServiceScope
    {
        var array = all.ToArray();
        var first = array[0];
        try
        {
            if (!HasProvider(in first) || !ReadProvider(in first)) throw new Exception();
            array[0] = array[1];
            T? last = null;
            foreach (var scope in all) { last = scope; scope.Dispose(); }
            Console.WriteLine($"{all.Count} {last.HasValue}");
        }
        catch { Console.WriteLine("WRONG"); }
    }

    static object s_kept;
    static string s_name = "name";
    static void Put(object value, string name, ref object kept) => kept = value ?? name;
    static void Put(ref object kept, object value) => kept = value;
    static ref object Same(ref object value) => ref value;
    static object Pick(string name) => name + "!";
    static T[] Make<T>(T value) => new[] { value };

    // Branches in the arguments, function pointers and arrays of a type argument.
    public static void Arguments(ServiceProvider provider, bool some)
    {
        var names = new Node<string[]> { Value = new[] { "first", "second" } };
        try
        {
            using var scope = provider.CreateScope();
            Put(some ? s_name : null, some ? "yes" : "no", ref s_kept);
            Console.Write(s_kept + " ");
            Interlocked.Exchange(ref s_kept, some ? names.Value[0] : Make("made")[0]);
            Console.Write(s_kept + " ");
            delegate*<ref object, object, void> put = &Put;
            delegate*<string, object> pick = &Pick;
            string[][] rows = { names.Value };
            object value = names.Value[1];
            Interlocked.Exchange(ref s_kept, value ?? throw new Exception("none"));
            object made = rows[0][0];
            Console.Write(some ? s_kept + " " : "- ");
            s_kept = made;
            ref object other = ref some ? ref s_kept : ref Same(ref value);
            other = ((string[])(object)rows[0])[1];
            Console.Write(s_kept + " ");
            unsafe { put(ref s_kept, some ? pick(s_name) : names.Value[1]); }
            throw new Exception();
        }
        catch { Console.WriteLine(s_kept); }
    }

    public static void References<T>(ServiceProvider provider, T[] all, object[] row, T value)
    {
        ref T slot = ref all[0];
        ref object other = ref row[0];
        try { using var scope = provider.CreateScope(); slot = value; other = value; throw new Exception(); }
        catch { Console.WriteLine(all[0] + " " + row[0]); }
    }
}

class Box<T> { public T Value; public T[] All = new T[1]; public (T, int) Pair; }

class Keeper
{
    readonly object _gate = new();
    object _last;
    IDisposable _owned;
    static object s_last;
    static object Last { get; set; }

    static bool TryFind(object value, out object found) { found = value; return true; }

    public void Store(object value, IDisposable owned)
    {
        var table = new Dictionary<string, object> { ["a"] = value };
        var row = new object[2];
        object local = null;
        ref object alias = ref row[1];
        try
        {
            lock (_gate) _last = value;
            _last = s_last = value;
            _owned = owned;
            local = value;
            alias = local;
            row[0] = value ?? "none";
            Last = _last = row[0];
            if (table.TryGetValue("a", out object found) && TryFind(found, out _last)) Interlocked.Exchange(ref s_last, found);
            Action change = () => local = "changed";
            change();
            throw new InvalidOperationException("after");
        }
        catch (InvalidOperationException e)
        {
            Console.WriteLine($"{e.Message} {(string)_last} {(string)s_last} {(string)local} {(string)row[0]} {(string)row[1]} {(string)Last} {_owned == owned}");
        }
    }

    public void Generic<T>(T value)
    {
        var box = new Box<T>();
        try { box.Value = value; box.All[0] = box.Value; box.Pair = (box.All[0], 1); throw new Exception(); }
        catch { Console.WriteLine($"{EqualityComparer<T>.Default.Equals(box.Pair.Item1, value)}"); }
    }

    public async Task<T> Later<T>(T value)
    {
        object kept = null;
        using var stream = new System.IO.MemoryStream();
        try { kept = value; T same = await Task.FromResult(value); _last = same; throw new Exception(); }
        catch { return (T)_last; }
        finally { Console.WriteLine(kept.Equals(value)); }
    }
}

// #746. The handler reads only the service. Check disposal before reading
// its memory so that Release catches the regression even without guard pages.
static class Services
{
    static void Check(Clock clock, string test = "service closed")
    {
        if (Clock.Closed || clock.Name != "ccc") throw new Exception(test);
    }

    public static void Caught(ServiceProvider provider)
    {
        Clock.Closed = false;
        Clock clock = null;
        try
        {
            var scope = provider.CreateScope();
            clock = scope.ServiceProvider.GetRequiredService<Clock>();
            throw new InvalidOperationException();
        }
        catch (InvalidOperationException) { Check(clock); }
    }

    public static void Boxed(ServiceProvider provider)
    {
        Clock.Closed = false;
        Clock clock = null;
        try
        {
            object scope = provider.CreateScope();
            clock = ((IServiceScope)scope).ServiceProvider.GetRequiredService<Clock>();
            throw new InvalidOperationException();
        }
        catch (InvalidOperationException) { Check(clock, "Boxed"); }
    }

    public static void AliasRead(ServiceProvider provider)
    {
        Clock.Closed = false;
        Clock clock = null;
        ref Clock alias = ref clock;
        try
        {
            var scope = provider.CreateScope();
            clock = scope.ServiceProvider.GetRequiredService<Clock>();
            throw new InvalidOperationException();
        }
        catch (InvalidOperationException) { Check(alias, "AliasRead"); }
    }

    public static void AliasWrite(ServiceProvider provider)
    {
        Clock.Closed = false;
        Clock clock = null;
        ref Clock alias = ref clock;
        try
        {
            var scope = provider.CreateScope();
            alias = scope.ServiceProvider.GetRequiredService<Clock>();
            throw new InvalidOperationException();
        }
        catch (InvalidOperationException) { Check(clock, "AliasWrite"); }
    }

    public static void InFinally(ServiceProvider provider, bool fail)
    {
        Clock.Closed = false;
        Clock clock = null;
        try
        {
            try { if (fail) throw new InvalidOperationException(); }
            finally
            {
                var scope = provider.CreateScope();
                clock = scope.ServiceProvider.GetRequiredService<Clock>();
            }
        }
        catch (InvalidOperationException) { }
        Check(clock, "InFinally");
    }

    public static void Constrained<T>(Func<T> make) where T : struct, IServiceScope
    {
        Clock.Closed = false;
        Clock clock = null;
        try
        {
            var scope = make();
            clock = scope.ServiceProvider.GetRequiredService<Clock>();
            throw new InvalidOperationException();
        }
        catch (InvalidOperationException) { Check(clock, "Constrained"); }
    }

    public static async Task GenericAsync<T>(ServiceProvider provider)
    {
        Clock.Closed = false;
        Clock clock = null;
        try
        {
            var scope = provider.CreateScope();
            clock = scope.ServiceProvider.GetRequiredService<Clock>();
            await Task.Yield();
            throw new InvalidOperationException();
        }
        catch (InvalidOperationException) { Check(clock, "GenericAsync"); }
    }

    public static void After(ServiceProvider provider)
    {
        Clock.Closed = false;
        Clock clock = null;
        try
        {
            try
            {
                IServiceScope scope = provider.CreateScope();
                clock = scope.ServiceProvider.GetService<Clock>();
                throw new InvalidOperationException();
            }
            finally { if (Clock.Closed) throw new Exception("closed before finally"); }
        }
        catch (InvalidOperationException) { }
        Check(clock);
    }

    public static async Task Later(ServiceProvider provider)
    {
        Clock.Closed = false;
        Clock clock = null;
        try
        {
            var scope = provider.CreateScope();
            clock = scope.ServiceProvider.GetRequiredService<Clock>();
            await Task.Yield();
            throw new InvalidOperationException();
        }
        catch (InvalidOperationException) { Check(clock); }
    }

    public static void Using(ServiceProvider provider)
    {
        Clock.Closed = false;
        Clock clock = null;
        try
        {
            using var scope = provider.CreateScope();
            clock = scope.ServiceProvider.GetRequiredService<Clock>();
            throw new InvalidOperationException();
        }
        catch (InvalidOperationException)
        {
            if (!Clock.Closed || clock == null) throw new Exception("using did not close");
        }
    }
}
