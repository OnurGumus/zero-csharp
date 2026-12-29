using Microsoft.Extensions.Logging;

/// <summary>For a program that never names the logging package.</summary>
public static class Journal
{
    sealed class Lines : AppLogger { public override bool IsEnabled(LogLevel level) => true; }

    static readonly ILogger s_lines = new Lines();

    public static void Note<T>(T value) => Work.Note(s_lines, value);
}
