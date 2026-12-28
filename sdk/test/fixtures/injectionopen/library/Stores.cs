// A library that registers its own classes by Type. They are internal: only
// the interfaces are for its users.
using System;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Stores;

public interface IStore<T> { string Name { get; } }
public interface IClock { int Hour { get; } }
public interface IJournal<out T> { string Text { get; } }

sealed class Own { }
sealed class Clock : IClock { public int Hour => 9; }
sealed class Journal<T> : IJournal<T> { public string Text => "journal"; }
sealed class Store<T>(IClock clock, IJournal<T> journal) : IStore<T>
{
    public string Name => "store at " + clock.Hour + " with " + journal.Text;
}

// Nothing uses it in the program.
public class WithOptional : Optional.Base<int>, Optional.IPart<string>
{
    public object Make() => new Optional.Base<string> { Value = "x" };
    public void Add(IServiceCollection services) => services.AddSingleton(typeof(Optional.IPart<int>), typeof(WithOptional));
    public void AddOpen(IServiceCollection services) => services.AddSingleton(typeof(Optional.IPart<>), typeof(OptionalPart<>));
    public void AddField(IServiceCollection services) => services.AddSingleton(typeof(IClock), typeof(OptionalField));
    public void AddFields(IServiceCollection services) => services.AddSingleton(typeof(IClock), typeof(OptionalFields));
    public void AddLocal(IServiceCollection services) => services.AddSingleton(typeof(IStore<Local>), typeof(LocalStore));
    public void AddUser(IServiceCollection services) => services.AddSingleton(typeof(LocalUser));
    public void AddJournal(IServiceCollection services) => services.AddSingleton(typeof(IJournal<Local>), typeof(Journal<Local>));
}
// It is here itself, but what it is made of isn't.
class Local : Optional.Base<int> { }
class LocalStore : IStore<Local> { public string Name => "local"; }
class LocalUser(Local local) { public object Used => local; }
class OptionalPart<T> : Optional.IPart<T> { }
class OptionalField : IClock
{
    Optional.Base<int>? _value;
    public int Hour => (_value ??= new Optional.Base<int>()).Value;
}

class OptionalFields : IClock
{
    System.Collections.Generic.List<Optional.Base<int>>[]? _values;
    public int Hour => (_values ??= []).Length;
}

public static class LibraryDefaults
{
    public static readonly string Name;
    static LibraryDefaults() => Name = StoreExtensions.NameWithoutContainer();
}

public static class StoreExtensions
{
    public static IServiceCollection AddStores(this IServiceCollection services)
    {
        services.TryAddScoped(typeof(IStore<>), typeof(Store<>));
        services.TryAddSingleton(typeof(IJournal<>), typeof(Journal<>));
        return services.AddSingleton(typeof(IClock), typeof(Clock));
    }

    // Its caller doesn't see the container.
    public static string NameWithoutContainer()
    {
        using var provider = new ServiceCollection().AddStores().BuildServiceProvider();
        using var scope = provider.CreateScope();
        return scope.ServiceProvider.NameOfLibraryStore();
    }

    public static string NameOfLibraryStore(this IServiceProvider provider) => provider.GetRequiredService<IStore<Own>>().Name;
    public static string NameOfStore<T>(this IServiceProvider provider) => provider.GetRequiredService<IStore<T>>().Name;
}
