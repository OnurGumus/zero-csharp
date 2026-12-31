// The examples of docs/guides/packages/options.md and configuration.md.
using System;
using System.Collections.Generic;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

IConfiguration settings = Shop.Settings();

// docs:get
Mail mail = settings.GetSection("Mail").Get<Mail>() ?? new Mail();
Console.WriteLine($"{mail.Host}:{mail.Port}, {mail.To.Count} addresses");
// docs:end

// docs:setup
var services = new ServiceCollection();
services.Configure<Mail>(settings.GetSection("Mail"));
services.AddTransient<Sender>();

using var provider = services.BuildServiceProvider();
provider.GetRequiredService<Sender>().Send("Your order is on its way");
// docs:end

Checked.Run(settings);
Named.Run(settings);
PerRequest.Run(settings);

// docs:class
class Mail
{
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 25;
    public List<string> To { get; } = new();
}
// docs:end

// docs:service
class Sender(IOptions<Mail> options)
{
    public void Send(string text)
    {
        Mail mail = options.Value;
        Console.WriteLine($"{mail.Host}:{mail.Port} sends: {text}");
    }
}
// docs:end

static class Shop
{
    public static IConfiguration Settings() => new ConfigurationBuilder()
        .AddInMemoryCollection(new KeyValuePair<string, string?>[]
        {
            new("Mail:Host", "smtp.shop"), new("Mail:Port", "2525"),
            new("Mail:To:0", "ann@shop"), new("Mail:To:1", "bob@shop"),
            new("Backup:Host", "smtp.backup"), new("Bad:Port", "0")
        }).Build();
}

static class Checked
{
    public static void Run(IConfiguration settings)
    {
        // docs:validate
        var services = new ServiceCollection();
        services.AddOptions<Mail>()
            .Bind(settings.GetSection("Bad"))
            .Validate(mail => mail.Port > 0, "Mail:Port must be above 0");
        using var provider = services.BuildServiceProvider();
        try
        {
            Mail mail = provider.GetRequiredService<IOptions<Mail>>().Value;
            Console.WriteLine(mail.Port);
        }
        catch (OptionsValidationException e)
        {
            Console.WriteLine(e.Message);
        }
        // docs:end
    }
}

static class Named
{
    public static void Run(IConfiguration settings)
    {
        // docs:named
        var services = new ServiceCollection();
        services.Configure<Mail>("main", settings.GetSection("Mail"));
        services.Configure<Mail>("backup", settings.GetSection("Backup"));
        using var provider = services.BuildServiceProvider();

        var all = provider.GetRequiredService<IOptionsMonitor<Mail>>();
        Console.WriteLine(all.Get("main").Host);
        Console.WriteLine(all.Get("backup").Host);
        // docs:end
    }
}

static class PerRequest
{
    public static void Run(IConfiguration settings)
    {
        var services = new ServiceCollection();
        services.Configure<Mail>(settings.GetSection("Mail"));
        using var provider = services.BuildServiceProvider();
        // docs:snapshot
        for (int request = 1; request <= 2; request++)
        {
            using var scope = provider.CreateScope();
            Mail mail = scope.ServiceProvider
                .GetRequiredService<IOptionsSnapshot<Mail>>().Value;
            mail.Port += request;
            Console.WriteLine(mail.Port);
        }
        // docs:end
    }
}
