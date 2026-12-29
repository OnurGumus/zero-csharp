using System;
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

sealed class Overrides : Unmarked
{
    public override void Log(LogLevel level, EventId id, LogValues state, Exception? exception, Func<LogValues, Exception?, string> formatter) { }
}

// The library's build has warned of its base.
sealed class Derived : Finished { }

sealed class Marked : Unmarked, IKeepsNothing { }
