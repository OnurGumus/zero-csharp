---
title: Use dependency injection
index: 3
---

# Let a container create your objects

Your `Orders` class needs a store, the store needs a connection, and both need a clock. Somewhere in the
program you create all of them, in the right order, and pass each one to the next. Every new class changes
that code. In a server it's worse: each request needs its own store, which must be closed when the request
ends, also when something fails.

A dependency injection container does this work. You tell it once which classes there are. When you ask for
an `Orders`, it looks at what the constructor of `Orders` needs, creates those objects first, and then what
*they* need, all the way down. At the end it closes everything that it created.

`ZeroCSharp.DependencyInjection` is such a container. Its classes and methods have the names of .NET's
`Microsoft.Extensions.DependencyInjection`, so code that you know from ASP.NET Core looks the same here.

## Add the package

You need SDK 0.28.0 or later. Add this to your C# or F# project file, inside `<Project>`:

```xml
<ItemGroup Condition="'$(ZeroTarget)' != 'dotnet'">
  <PackageReference Include="ZeroCSharp.DependencyInjection" Version="$(ZeroSdkVersion)" />
</ItemGroup>
<ItemGroup Condition="'$(ZeroTarget)' == 'dotnet'">
  <PackageReference Include="Microsoft.Extensions.DependencyInjection" Version="11.0.0" />
</ItemGroup>
```

`$(ZeroSdkVersion)` is the version of the SDK your project uses. The second group is for when you
[build the project as a .NET program](../../platforms/build-for-dotnet.html): there you use Microsoft's own
container. If you never build for .NET, you can leave out the second group and both conditions.

## Write the classes

The classes know nothing about the container. Each one names what it needs as parameters of its constructor:

<!-- sample: sdk/test/fixtures/injectionguide/Program.cs classes -->
```csharp no-check reason="Built by the injection SDK test with the NuGet package"
interface IClock { int Hour { get; } }
sealed class ShopClock : IClock { public int Hour => 9; }

interface IStore { void Save(string line); }
sealed class Store : IStore, IDisposable
{
    public Store() => Console.WriteLine("open the store");
    public void Save(string line) => Console.WriteLine("  save: " + line);
    public void Dispose() => Console.WriteLine("close the store");
}

sealed class Orders(IStore store, IClock clock)
{
    public void Place(string item) =>
        store.Save(item + " at " + clock.Hour + ":00");
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/injectionguidefs/Program.fs classes -->
```fsharp no-check reason="Built by the injection SDK test with the NuGet package"
open System
open Microsoft.Extensions.DependencyInjection

type IClock =
    abstract Hour: int

type ShopClock() =
    interface IClock with
        member _.Hour = 9

type IStore =
    abstract Save: string -> unit

type Store() =
    do Console.WriteLine "open the store"

    interface IStore with
        member _.Save line = Console.WriteLine("  save: " + line)

    interface IDisposable with
        member _.Dispose() = Console.WriteLine "close the store"

type Orders(store: IStore, clock: IClock) =
    member _.Place(item: string) =
        store.Save(item + " at " + string clock.Hour + ":00")
```

## Register them and ask for one

<!-- sample: sdk/test/fixtures/injectionguide/Program.cs services -->
```csharp no-check reason="Built by the injection SDK test with the NuGet package"
using System;
using Microsoft.Extensions.DependencyInjection;

var services = new ServiceCollection();
services.AddSingleton<IClock, ShopClock>();
services.AddScoped<IStore, Store>();
services.AddScoped<Orders>();
using var provider = services.BuildServiceProvider();

Arena work = Arena.Create();
foreach (string item in new[] { "tea", "cake" })
    PlaceOrder(provider, work, item);
unsafe { work.Destroy(); } // SAFETY: every round has ended.

static void PlaceOrder(ServiceProvider provider, Arena work, string item)
{
    Arena.ObjectScope round;
    // SAFETY: nothing made in the round is kept.
    unsafe { round = work.OpenObjectScope(); }
    using (round)
    {
        using var scope = provider.CreateScope();
        var orders = scope.ServiceProvider.GetRequiredService<Orders>();
        orders.Place(item);
    }
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/injectionguidefs/Program.fs services -->
```fsharp no-check reason="Built by the injection SDK test with the NuGet package"
[<Safety "Nothing made in the round is kept.">]
let placeOrder (provider: ServiceProvider) (work: Arena) (item: string) =
    use _ = work.OpenObjectScope()
    use scope = provider.CreateScope()
    let orders = scope.ServiceProvider.GetRequiredService<Orders>()
    orders.Place item

[<EntryPoint>]
let main _ =
    let services = ServiceCollection()
    services.AddSingleton<IClock, ShopClock>() |> ignore
    services.AddScoped<IStore, Store>() |> ignore
    services.AddScoped<Orders>() |> ignore
    use provider = services.BuildServiceProvider()

    let work = Arena.Create()

    for item in [ "tea"; "cake" ] do
        placeOrder provider work item

    0
```

What happens here:

- `AddScoped<IStore, Store>()` says: when something needs an `IStore`, create a `Store`.
- `AddScoped<Orders>()` registers a class under its own name.
- `BuildServiceProvider()` makes the container.
- `CreateScope()` starts one unit of work. In a server that is usually one request.
- `GetRequiredService<Orders>()` creates the `Orders`. The container sees that it needs an `IStore` and an
  `IClock`, and creates those first.
- At the end of each round, the scope closes the store and frees the objects that the container created.
- `work` is a block of memory for everything else that a round makes, such as the text in `Place`.
  [Below](#free-the-rest-of-the-memory-too) is why the program needs it.

The program prints:

```text
open the store
  save: tea at 9:00
close the store
open the store
  save: cake at 9:00
close the store
```

Each round has a store of its own. The clock was created once and used in both rounds.

## Choose how long an object lives

| Method | How many are created | When it ends |
|---|---|---|
| `AddSingleton` | one for the whole program | when the container is disposed |
| `AddScoped` | one for each scope | at the end of the scope |
| `AddTransient` | a new one each time something needs it | with the object that asked for it |

There is no garbage collector in a Zero program, so this also decides when memory is freed. Each scope has a
block of memory of its own, and the end of the scope frees all of it at once:

```text
 container    [ ShopClock ]                      freed with the program

 scope 1      [ Orders | Store ]                 freed at the end of round 1
 scope 2      [ Orders | Store ]                 freed at the end of round 2
```

What a constructor creates is in that memory too, for example a list in a field of `Store`.

## Free the rest of the memory too

The scope frees what the container created. It doesn't free what your methods create later, when you use the
objects. `Place` builds a new text for each order:

```text
 item + " at " + clock.Hour + ":00"      made when Place runs, not by the container
```

In a program that ends soon this doesn't matter. In one that keeps running, each order would leave a few bytes
behind. That is why `PlaceOrder` opens an [object scope](../../reference/glossary.html#object-scope) of the arena
`work` first. Everything made inside it is freed when it ends, and the next round uses the same memory again.

The simpler `Temporary.Open()` can't be used here. The SDK checks what happens inside such a block, and it can't
follow the container's `using`. It stops the build with `ZERO036`.

## Use one scope for each request

This handler belongs to a server made with [`ZeroCSharp.HttpServer`](../network/serve-http.html). `provider` is
the container, built once before the server starts:

<!-- sample: sdk/test/fixtures/injectionhttp/Program.cs handler -->
```csharp no-check reason="Built by the injection SDK test with the NuGet packages"
app.MapGet("/orders", context =>
{
    using var scope = provider.CreateScope();
    var orders = scope.ServiceProvider.GetRequiredService<Orders>();
    return orders.Describe();
});
```

If the handler throws, the scope is still closed: the services are disposed, and the memory is freed. The same is
true for a handler that waits with `await`.

You don't need an arena here. The server frees what a handler makes, such as this text, after each request.

## Don't keep what a scope created

⚠️ **An object from a scope is gone when the scope ends.** Don't put it in a static field, in a singleton or in a
list that lives longer.

This also covers text. A string that a scoped object built is in the scope's memory, so a singleton that wants to
keep it has to make a copy that lasts:

<!-- sample: sdk/test/fixtures/injectionhttp/Program.cs history -->
```csharp no-check reason="Built by the injection SDK test with the NuGet packages"
sealed class History
{
    readonly List<string> _lines = new();
    public int Count => _lines.Count;
    public string Join() => string.Join(",", _lines);

    public void Add(string line)
    {
        using (ObjectAllocator.Lasting())
            _lines.Add(new string(line.AsSpan()));
    }
}
```

`ObjectAllocator` is in the namespace `System.Runtime`. In a debug build on Linux, macOS or
Windows, using memory that is gone usually stops the program at that line, so you see the mistake while you test.

There are eight more rules:

- **Ask a scope, not the container, for transient objects.** An object that you get from `provider` directly stays
  until the program ends if a function of yours makes it, if its class implements `IDisposable`, or if no
  [object scope](../../reference/glossary.html#object-scope) is open at that line. Otherwise it goes with that object
  scope, such as a web request's. Don't keep it for the next request.
- **Build the container once.** Its own objects stay until the program ends, also after `Dispose()`. If a test
  builds many containers, open an object scope around each one. The container and its singletons are then in the test's
  arena, which only one thread may use at a time: while another thread asks the container for objects, create nothing
  in that arena. Such a container also creates one singleton at a time, so a singleton's constructor must not wait for
  a thread that asks for another one.
- **Give the rounds inside such a test an arena of their own.** The container's memory is then in the test's arena. If
  a round opens an object scope on that same arena, a singleton that is created in the round is freed with it, and the
  next round uses freed memory.
- **Dispose the container when its work ends.** With [ordinary handlers](../../errors/recover-from-errors.html#use-ordinary-handlers),
  `using` disposes the container even if its body throws. Keep a server's container outside the request handler
  so that a failed request closes only its scope. If you disable native handlers, register
  `Catch.Defer(provider.Dispose);` inside the [Catch.Run](../../errors/clean-up-after-an-error.html#register-cleanup-with-catch.defer)
  that owns the container.
- **Dispose a scope only when nothing uses it anymore.** `Dispose` gives the memory of its objects back at once. If
  other threads or tasks ask the scope for objects, wait for them first.
- **Put values in an exception, not services.** An exception that leaves a scope keeps its text, and the
  lists, arrays and objects that you give it. Be careful with objects that were made on the heap before the scope:
  text or objects that the scope stored in them are only kept if the exception holds such an object directly, not in a
  new list or array. Even then it goes only three objects deep, and a list inside such an object isn't looked into.
  If the exception holds a dictionary from before the scope, don't use a key in it whose hash code depends on an object
  that the scope stored in the key, unless that object's class overrides `GetHashCode`: the key may not be found later.
  Give what you need later to the exception itself. Don't give it a concurrent collection: other threads may be
  changing it, so it isn't looked into either.
- **Create a singleton that can fail before you need it.** If its constructor throws, for example because a database
  is down, what it had created so far stays in memory. The next request tries again, and leaves the same amount. Ask
  for it once when the program starts, and stop there if it fails.
- **Don't register cleanup in a constructor.** A constructor or factory that calls `Catch.Defer` and doesn't cancel it
  fails with an error that names the service. The callback would run later, when its memory may be gone. Clean up in
  the service's `Dispose` instead.

A class that opens a file or a connection has to implement `IDisposable` and close it there, as in .NET. The scope
calls `Dispose`, also after an exception.

## More ways to register

```csharp no-sample
services.AddSingleton<IClock>(new ShopClock()); // an object you have
services.AddScoped<IStore>(s => new Store());   // your own code
services.TryAddScoped<IStore, Store>();         // only if there is none yet
services.AddScoped<IRule, NoTea>();             // several for one type
services.AddScoped<IRule, NoCake>();
```

A constructor parameter of type `IEnumerable<IRule>` gets all of them, in the order you added them.
`TryAddScoped` needs `using Microsoft.Extensions.DependencyInjection.Extensions;`.

If a class has several constructors, the container uses the one with the most parameters that it can provide. A
parameter with a default value may be missing.

## Register one generic class for many types

Suppose each kind of data has a store: `IStore<Order>`, `IStore<Customer>`, and more to come. The class `Store<T>` is
the same for all of them, but you would have to register it again for each type, and a type you forget fails only
when somebody asks for it.

Register the generic class once instead, without its type argument:

```csharp no-sample
services.AddScoped(typeof(IStore<>), typeof(Store<>));

sealed class Checkout(IStore<Order> orders, IStore<Customer> customers);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="A fragment. The injectionopenfs SDK test builds the same calls"
services.AddScoped(typedefof<IStore<_>>, typedefof<Store<_>>) |> ignore

type Checkout(orders: IStore<Order>, customers: IStore<Customer>) = class end
```

This is called an open generic type, and you need an SDK newer than 0.28.0 for it. `Checkout` gets a `Store<Order>`
and a `Store<Customer>`. The build sees which ones your program asks for, and prepares those:

```text
 typeof(IStore<>) -> typeof(Store<>)        you register this
           |
           +-- Checkout asks for IStore<Order>      -> new Store<Order>(...)
           +-- Checkout asks for IStore<Customer>   -> new Store<Customer>(...)
```

If one type needs something else, register that one, too: `services.AddScoped<IStore<Order>, OrderStore>()`. It is used
for `IStore<Order>`, whichever you add first, and `Store<T>` for the rest.

A library can register its generic classes this way, for example in a method `AddStores(this IServiceCollection services)`.
The classes can be internal.

## When something is wrong

| Mistake | What happens |
|---|---|
| A class needs something that isn't registered | `Unable to resolve service for type 'IStore' while attempting to activate 'Orders'.` |
| Two classes need each other | `A circular dependency was detected for the service of type 'A'.` and the chain that leads back |
| An abstract class or an interface as the class to create | The build stops with `ZERO041`. |
| `AddScoped<T, U>()` inside a generic method, where the build can't know `U` | The build stops with `ZERO041`. Call it with the real types. |
| A singleton needs a scoped object | It is created, but lives as long as the singleton. To make it an error, use `BuildServiceProvider(validateScopes: true)`. |

The first two are an `InvalidOperationException`, thrown when you ask for the object. To find them when the
program starts, set `ValidateOnBuild`:

```csharp no-sample
var options = new ServiceProviderOptions
{
    ValidateOnBuild = true,
    ValidateScopes = true
};
using var provider = services.BuildServiceProvider(options);
```

## How it works without reflection

.NET's container looks at the constructors while the program runs. A Zero program can't do that, so the build does
it. For each `AddScoped<IStore, Store>()` in your program, it writes a small function that calls `new Store()`. You
don't see this code, and you don't have to mark your classes.

A small program with a container and three classes is about 95 KB bigger than one that creates the objects by hand,
measured on Linux.

## Limits and differences from .NET

- **In a library, register classes with `typeof`:** `services.AddScoped(typeof(IStore), typeof(Store))`. The build doesn't
  see the form `AddScoped<IStore, Store>()` inside a library, and that call throws. A library can also register objects
  or functions. Don't write a lambda inside such a function: the compiler may keep it after the scope that made it is
  gone.
- **Write `typeof(Store)` in the method that registers it.** The build looks there for the classes it has to prepare. If
  the type comes from somewhere else, such as a list, the call throws. For an open generic type any place in the program
  or the library is fine. The service's own type may come from a field, as in `static readonly Type Key =
  typeof(IStore);`. From a list or a dictionary it works too, but then nothing checks that the class is an `IStore`.
- **A library can't register with `typeof` in a `[ModuleInitializer]`.** That runs before the program can say which
  types it has, and the call throws. Do it in a method that the program calls.
- **The build must see each type that you ask for.** It finds `IStore<Order>` in the parameters of constructors and in
  the code of the program and of the libraries that use the container, also in a generic method that is called with
  `Order`.
- **Not included:** keyed services, `ActivatorUtilities` and `CreateAsyncScope`. A class that has only `DisposeAsync`
  can't be closed by a scope.
- **`GetService(typeof(IEnumerable<IRule>))`** returns null if there is no `IRule`. The generic form,
  `GetService<IEnumerable<IRule>>()`, returns an empty list, as in .NET. Inside a library, use
  `GetServices<IRule>()` instead: the build doesn't change the calls in a library.
- **A generic method or class with `where T : allows ref struct`** can't ask for an `IEnumerable<T>` of its own `T`.
  The build stops with ZERO041. Remove the constraint: a ref struct can't be a service.
- **`CreateScope()` returns the struct `ServiceScope`**, and not an `IServiceScope`. Write `var`, as in the examples.
  A variable of type `IServiceScope` works too, but leaves a small object in memory for each scope, and nothing frees
  it. The build of a program or a library warns about that with `ZERO040`. If you write your own
  `IServiceScopeFactory`, its `CreateScope` must return `ServiceScope`.
- **A `decimal` parameter** can't use its default value.
- **Several errors at once** make one `InvalidOperationException` with all their messages. That happens with
  `ValidateOnBuild`, or when the `Dispose` of more than one object fails. .NET throws an `AggregateException`.
- **A C# project with native exports**, which are methods marked `[UnmanagedCallersOnly(EntryPoint = "...")]`, can't
  use the container. That includes a [native library](../libraries/build-a-native-library.html) in C#. The build stops with
  `ZERO034`. An F# library can use it.
- **Array loops aren't [vectorized](../speed/use-simd.html#vectorize-a-loop-over-a-few-objects).** With `ZeroOptimizeFor` set to `Speed`, the build can make simple loops over
  arrays process several elements at once. A program that uses the container doesn't get that.
- **A project with GPU kernels** (`ZeroGpu`) can't use the container. The build stops with `ZERO034`.
- **The Commodore 64 and the Commander X16** can't run the container. The build says so.

## In the zero-csharp repository

This section is for people with a clone of the repository.

`sdk/test/run.sh injection` builds and runs the examples above. It also compares the container with Microsoft's on
.NET 11, and opens thousands of scopes to check that nothing stays in memory. The build step is
`sdk/ZeroCSharp.Bitcode/DependencyInjection.cs`.
