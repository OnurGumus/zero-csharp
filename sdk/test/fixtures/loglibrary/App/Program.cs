using Microsoft.Extensions.Logging;

Work.Send(new Mine(), 7);

sealed class Mine : AppLogger
{
#if KEEPS
    string _asked = "";
    public override bool IsEnabled(LogLevel level) { _asked = "asked for " + level; return true; }
#else
    public override bool IsEnabled(LogLevel level) => level >= LogLevel.Debug;
#endif
}
