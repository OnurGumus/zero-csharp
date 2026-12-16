using System;
using Microsoft.Extensions.Configuration;

static class OptionalFiles
{
    // Also runnable on DOS and UEFI, where open failures have no error code.
    public static void Check()
    {
        var config = new ConfigurationBuilder()
            .AddCommandLine(new[] { "Name=default" })
            .AddJsonFile("MISSING.JSN", optional: true)
            .Build();
        if (config["Name"] != "default") throw new Exception("optional file");
    }
}
