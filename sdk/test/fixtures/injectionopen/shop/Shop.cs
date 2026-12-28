// Asks for services without naming the container.
using System;
using Stores;

namespace Shops;

public class Coat { }
public class Shoe { }

public static class Shop
{
    public static string Describe(IServiceProvider provider) =>
        provider.NameOfStore<Coat>() + ", " + ((IStore<Shoe>)provider.GetService(typeof(IStore<Shoe>))!).Name;
}
