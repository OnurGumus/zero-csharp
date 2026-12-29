using System;
using System.Collections.Generic;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

// docs:setup
var services = new ServiceCollection();
services.AddLogging(logging => logging.AddConsole());
services.AddScoped<Orders>();

using var provider = services.BuildServiceProvider();
using (var scope = provider.CreateScope())
    scope.ServiceProvider.GetRequiredService<Orders>().Send(42, "Alice");
// docs:end

// docs:factory
using ILoggerFactory factory = LoggerFactory.Create(
    logging => logging.AddConsole());
ILogger startup = factory.CreateLogger("Startup");
startup.LogInformation("Listening on port {Port}", 8080);
// docs:end

Json.Run();
Levels.Run();

// docs:class
class Orders(ILogger<Orders> log)
{
    public void Send(int id, string customer)
    {
        log.LogInformation("Order {Id} sent to {Customer}", id, customer);
        log.LogDebug("The cart was checked");
    }
}
// docs:end

static class Json
{
    // docs:json
    public static void Run()
    {
        using ILoggerFactory factory = LoggerFactory.Create(
            logging => logging.AddJsonConsole(o => o.IncludeScopes = true));
        ILogger log = factory.CreateLogger("Shop");
        using (log.BeginScope("request {RequestId}", 7))
            log.LogInformation("Order {Id} costs {Price}", 42, 12.5);
    }
    // docs:end
}

static class Levels
{
    // docs:levels
    public static void Run()
    {
        var settings = new Dictionary<string, string?>
        {
            ["Logging:LogLevel:Default"] = "Warning",
            ["Logging:LogLevel:Shop"] = "Debug"
        };
        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(settings).Build();

        using ILoggerFactory factory = LoggerFactory.Create(logging => logging
            .AddConfiguration(config.GetSection("Logging"))
            .AddConsole());
        factory.CreateLogger("Shop.Orders").LogDebug("shown");
        factory.CreateLogger("Mail").LogInformation("left out");
    }
    // docs:end
}
