using System;
using Microsoft.Extensions.Logging;

public abstract class AppLogger : ILogger, IKeepsNothing
{
    public abstract bool IsEnabled(LogLevel level);
    public IDisposable? BeginScope(object state) => null;
    public void Log(LogLevel level, EventId id, LogValues state, Exception? exception, Func<LogValues, Exception?, string> formatter) =>
        Console.WriteLine(formatter(state, exception));
}

/// <summary>Doesn't say that it keeps nothing, so what derives from it is warned about.</summary>
public abstract class Unmarked : ILogger
{
    public bool IsEnabled(LogLevel level) => false;
    public IDisposable? BeginScope(object state) => null;
    public virtual void Log(LogLevel level, EventId id, LogValues state, Exception? exception, Func<LogValues, Exception?, string> formatter) { }
}

public class Finished : Unmarked { }

public static class Work
{
    public static void Note<T>(ILogger log, T value) => log.LogInformation("note {Value}", value);

    // Which loggers a program passes isn't known when this is built.
    public static void Send(ILogger log, int id)
    {
        using var scope = Temporary.Open();
        string name = "order " + id;
        if (log.IsEnabled(LogLevel.Debug)) log.LogDebug("{Name}, asked in the library", name);
    }
}
