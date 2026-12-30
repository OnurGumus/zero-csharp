using System;
using System.Collections.Generic;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

// The logging package brings the settings and the container with it.
IConfiguration config = new ConfigurationBuilder()
    .AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Shop:Name"] = "none",
        ["Logging:LogLevel:Default"] = "Information"
    })
    .AddJsonFile("missing.json", optional: true)
    .AddEnvironmentVariables("ONE_REFERENCE_")
    .AddCommandLine(["--Shop:Name=Tea"])
    .Build();

var services = new ServiceCollection();
services.AddSingleton<ILoggerProvider, LineProvider>();
services.AddLogging(logging =>
    logging.AddConfiguration(config.GetSection("Logging")));
services.AddTransient<Shop>();
using var provider = services.BuildServiceProvider();
provider.GetRequiredService<Shop>().Open(config["Shop:Name"]!);

Console.WriteLine(config.GetValue<int>("Shop:Seats", 4));

class Shop(ILogger<Shop> log)
{
    public void Open(string name)
    {
        log.LogInformation("{Name} is open", name);
        log.LogDebug("left out");
    }
}

sealed class LineProvider : ILoggerProvider
{
    public ILogger CreateLogger(string name) => new LineLogger(name);
    public void Dispose() { }
}

sealed class LineLogger(string name) : ILogger, IKeepsNothing
{
#if ZERO_DOTNET
    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;
    public void Log<TState>(LogLevel level, EventId id, TState state,
        Exception? error, Func<TState, Exception?, string> formatter)
#else
    public IDisposable? BeginScope(object state) => null;
    public void Log(LogLevel level, EventId id, LogValues state,
        Exception? error, Func<LogValues, Exception?, string> formatter)
#endif
        => Console.WriteLine($"{name}: {formatter(state, error)}");

    public bool IsEnabled(LogLevel level) => true;
}
