// A C# native library with a container: refused, the exports would be lost.
using System.Runtime.InteropServices;
using Microsoft.Extensions.DependencyInjection;

interface IClock { int Hour { get; } }
sealed class ShopClock : IClock { public int Hour => 9; }
sealed class Orders(IClock clock) { public int Total(int count) => count * 10 + clock.Hour; }

public static class Library
{
    [UnmanagedCallersOnly(EntryPoint = "shop_total")]
    public static int Total(int count)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IClock, ShopClock>();
        services.AddScoped<Orders>();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        return scope.ServiceProvider.GetRequiredService<Orders>().Total(count);
    }
}
