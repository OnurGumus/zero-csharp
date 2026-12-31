// Settings in a class, in a program built without exception handling.
using System;
using System.Collections.Generic;
using Microsoft.Extensions.Configuration;
#if OPTIONS
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
#endif

IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection(new KeyValuePair<string, string?>[]
{
    new("Mail:Host", "smtp.shop"), new("Mail:Port", "2525"), new("Mail:Kind", "Secure"), new("Mail:To:0", "first"), new("Mail:Inside", "x")
}).Build();
#if VALUE
Console.WriteLine($"port {config.GetValue<int>("Mail:Port")}");
#else
#if OPTIONS
var services = new ServiceCollection();
services.Configure<Mail>(config.GetSection("Mail"));
Mail mail = services.BuildServiceProvider().GetRequiredService<IOptions<Mail>>().Value;
#else
Mail mail = config.GetSection("Mail").Get<Mail>(options => options.ErrorOnUnknownConfiguration = true)!;
#endif
Console.WriteLine($"{mail.Host} {mail.Port} {mail.Kind} {mail.To[0]} [{mail.Inside}] {config.GetValue<Kind>("Mail:Kind")}");
#endif

enum Kind { Open, Secure }

class Mail
{
    public string Host { get; set; } = "";
    public int Port { get; set; }
    public Kind Kind { get; set; }
    public List<string> To { get; set; } = new();
    internal string Inside { get; set; } = "";
}
