// docs:services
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
// docs:end

// docs:classes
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
// docs:end
