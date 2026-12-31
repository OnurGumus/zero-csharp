using System.Collections.Generic;
using Microsoft.Extensions.Configuration;

public class Settings
{
    public int Port { get; set; }
}

public static class Startup
{
    public static readonly int Port;
    static Startup()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new[] { new KeyValuePair<string, string?>("Port", "2525") })
            .Build();
        Port = config.Get<Settings>()!.Port;
    }
}
