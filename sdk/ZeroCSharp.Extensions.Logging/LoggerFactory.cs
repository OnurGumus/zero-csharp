// The factory, its loggers and the filters.
//
//   ILogger<Orders> --- CategoryLogger "Shop.Orders" --- a sink per provider,
//                                                        with its level
//
// Memory: a program may log millions of lines, and nothing frees a box or a
// string here. So while only the built-in console listens, or a provider that
// says it keeps nothing, a call puts its values and text in a Round, which is
// freed when the call returns. Any other provider may keep what it is given.
// Then they are made where the caller's objects are, as any other object, or
// on the heap if those are in a scope (Caller.cs).
using System;
using System.Collections.Generic;
using System.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Microsoft.Extensions.Logging
{
    // What the extension methods ask before they make any object.
    interface IFilteredLogger : ILogger
    {
        /// <summary>For a message made here, with the sinks it goes to if none of them keeps it.</summary>
        Caller CallerAt(LogLevel level);
        /// <summary>Whether anything shows the scopes.</summary>
        bool UsesScopes { get; }
    }

    /// <summary>A category for a class: ILogger&lt;Orders&gt; writes as Shop.Orders.</summary>
    // Sealed, not as in .NET: a class that derives from it and has a Log of its
    // own would get a message without the copies that it may keep.
    public sealed class Logger<T> : ILogger<T>, IFilteredLogger
    {
        readonly ILogger _logger;

        public Logger(ILoggerFactory factory)
        {
            ArgumentNullException.ThrowIfNull(factory);
            string category = s_category ?? Category();
            // It may keep the logger for longer than the scoped service that asks for one.
            using var own = Caller.Here().Enter(factory);
            _logger = factory.CreateLogger(category);
        }

        static string? s_category; // made once, as a factory may keep it

        static string Category()
        {
            using var own = Caller.EnterHeap();
            // The build writes down the name of each ILogger<...> it finds.
            return s_category = CategoryName.Of(ServiceContract.NameOf<ILogger<T>>());
        }

        Caller IFilteredLogger.CallerAt(LogLevel level) => Caller.Of(_logger, level);
        bool IFilteredLogger.UsesScopes => _logger is not IFilteredLogger { UsesScopes: false };
        public bool IsEnabled(LogLevel logLevel)
        {
            // Another factory's logger may keep what it makes to answer.
            using (Caller.EnterHeap()) return _logger.IsEnabled(logLevel);
        }
        public IDisposable? BeginScope(object state) => Caller.Begin(_logger, state);
        public void Log(LogLevel logLevel, EventId eventId, LogValues state, Exception? exception,
            Func<LogValues, Exception?, string> formatter) => Caller.Log(_logger, logLevel, eventId, state, exception, formatter);
    }

    static class CategoryName
    {
        // From Microsoft.Extensions.Logging.ILogger`1[Shop.Pair`2+Part[System.Int32,...]]
        // to Shop.Pair.Part, as .NET names a category.
        internal static string Of(string? service)
        {
            if (service == null) return "Unknown";
            int start = service.IndexOf('[') + 1;
            ReadOnlySpan<char> type = service.AsSpan(start, service.Length - start - 1);
            int bracket = type.IndexOf('[');
            ReadOnlySpan<char> name = bracket < 0 ? type : type.Slice(0, bracket);
            ReadOnlySpan<char> ranks = bracket < 0 ? default : type.Slice(bracket);
            if (name.IndexOf('`') >= 0)
            {
                // The type arguments are left out. After them may come [] of an array.
                int depth = 0, i = 0;
                do
                {
                    if (ranks[i] == '[') depth++;
                    else if (ranks[i] == ']') depth--;
                    i++;
                } while (depth > 0);
                ranks = ranks.Slice(i);
            }
            else if (Keyword(name) is { } keyword) name = keyword;
            var text = new System.Text.StringBuilder();
            for (int i = 0; i < name.Length; i++)
            {
                if (name[i] == '`')
                    while (i + 1 < name.Length && char.IsAsciiDigit(name[i + 1])) i++;
                else text.Append(name[i] == '+' ? '.' : name[i]);
            }
            return text.Append(ranks).ToString();
        }

        static string? Keyword(ReadOnlySpan<char> name) => name switch
        {
            "System.Boolean" => "bool", "System.Byte" => "byte", "System.Char" => "char",
            "System.Decimal" => "decimal", "System.Double" => "double", "System.Single" => "float",
            "System.Int32" => "int", "System.Int64" => "long", "System.Object" => "object",
            "System.SByte" => "sbyte", "System.Int16" => "short", "System.String" => "string",
            "System.UInt32" => "uint", "System.UInt64" => "ulong", "System.UInt16" => "ushort",
            _ => null
        };
    }

    /// <summary>One line of the levels: which provider and category, and what to write.</summary>
    public class LoggerFilterRule(string? providerName, string? categoryName, LogLevel? logLevel,
        Func<string?, string?, LogLevel, bool>? filter)
    {
        internal Type? ProviderType; // of AddFilter<TProvider>: a Type has no name here
        public string? ProviderName { get; } = providerName;
        public string? CategoryName { get; } = categoryName;
        public LogLevel? LogLevel { get; } = logLevel;
        public Func<string?, string?, LogLevel, bool>? Filter { get; } = filter;

        internal bool ForProvider => ProviderName != null || ProviderType != null;
    }

    public class LoggerFilterOptions
    {
        public LogLevel MinLevel { get; set; }
        public IList<LoggerFilterRule> Rules { get; } = new List<LoggerFilterRule>();

        /// <summary>The rule for a category: one for this provider first, then the longest name, then the last.</summary>
        internal LoggerFilterRule? Select(ILoggerProvider provider, string category)
        {
            LoggerFilterRule? best = null;
            foreach (LoggerFilterRule rule in Rules)
                if (Applies(rule, provider, category) && IsBetter(rule, best)) best = rule;
            return best;
        }

        static bool Applies(LoggerFilterRule rule, ILoggerProvider provider, string category)
        {
            if (rule.ProviderType != null && rule.ProviderType != provider.GetType()) return false;
            if (rule.ProviderName != null && !(provider is Console.ConsoleLoggerProvider &&
                rule.ProviderName is "Console" or "Microsoft.Extensions.Logging.Console.ConsoleLoggerProvider")) return false;
            if (rule.CategoryName is not { } name) return true;
            int star = name.IndexOf('*');
            if (star >= 0 && name.IndexOf('*', star + 1) >= 0)
                throw new InvalidOperationException("Only one wildcard character is allowed in category name.");
            ReadOnlySpan<char> prefix = star < 0 ? name : name.AsSpan(0, star), suffix = star < 0 ? default : name.AsSpan(star + 1);
            return category.AsSpan().StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                category.AsSpan().EndsWith(suffix, StringComparison.OrdinalIgnoreCase);
        }

        static bool IsBetter(LoggerFilterRule rule, LoggerFilterRule? best)
        {
            if (best == null) return true;
            if (best.ForProvider != rule.ForProvider) return rule.ForProvider;
            return best.CategoryName == null ||
                rule.CategoryName != null && rule.CategoryName.Length >= best.CategoryName.Length;
        }
    }

    public class LoggerFactory : ILoggerFactory
    {
        readonly CollectionHome _home = CollectionHome.Here();
        readonly Lock _gate = new();
        readonly LoggerFilterOptions _filters;
        readonly List<ILoggerProvider> _providers = new();
        readonly List<ILoggerProvider> _owned = new();
        readonly Dictionary<string, CategoryLogger> _loggers = new(StringComparer.Ordinal);
        internal readonly LogScopes Scopes = new();
        bool _disposed;

        public LoggerFactory() : this([]) { }
        public LoggerFactory(IEnumerable<ILoggerProvider> providers) : this(providers, new LoggerFilterOptions()) { }

        /// <summary>Whoever made the providers disposes them. The factory disposes those of AddProvider.</summary>
        public LoggerFactory(IEnumerable<ILoggerProvider> providers, LoggerFilterOptions filterOptions)
        {
            ArgumentNullException.ThrowIfNull(providers);
            ArgumentNullException.ThrowIfNull(filterOptions);
            _filters = filterOptions;
            foreach (ILoggerProvider provider in providers) _providers.Add(provider);
        }

        /// <summary>A factory without a container: dispose it when the program ends.</summary>
        public static ILoggerFactory Create(Action<ILoggingBuilder> configure)
        {
            var provider = new ServiceCollection().AddLogging(configure).BuildServiceProvider();
            return new OwnFactory(provider, provider.GetRequiredService<ILoggerFactory>());
        }

        sealed class OwnFactory(ServiceProvider provider, ILoggerFactory factory) : ILoggerFactory
        {
            public ILogger CreateLogger(string categoryName) => factory.CreateLogger(categoryName);
            public void AddProvider(ILoggerProvider added) => factory.AddProvider(added);
            public void Dispose() => provider.Dispose();
        }

        public ILogger CreateLogger(string categoryName)
        {
            ArgumentNullException.ThrowIfNull(categoryName);
            lock (_gate)
            {
                if (_disposed) throw new ObjectDisposedException(nameof(LoggerFactory));
                if (_loggers.TryGetValue(categoryName, out CategoryLogger? known)) return known;
                // It lives as long as the factory, whatever scope is open here.
                // The name may be of a service whose scope ends before.
                using var home = _home.Enter();
                categoryName = new string(categoryName.AsSpan());
                var logger = new CategoryLogger(Scopes);
                logger.Sinks = Sinks(categoryName);
                _loggers.Add(categoryName, logger);
                return logger;
            }
        }

        Sink[] Sinks(string category)
        {
            var sinks = new Sink[_providers.Count];
            for (int i = 0; i < sinks.Length; i++) sinks[i] = NewSink(_providers[i], category);
            return sinks;
        }

        Sink NewSink(ILoggerProvider provider, string category)
        {
            LoggerFilterRule? rule = _filters.Select(provider, category);
            return new Sink(LoggerOf(provider, category), category,
                rule == null ? _filters.MinLevel : rule.LogLevel ?? LogLevel.Trace, rule?.Filter);
        }

        // A scoped service may make a factory. A provider from before the scope
        // lives longer, and may keep the logger, the name or what it makes now,
        // such as a file. So those stay.
        ILogger LoggerOf(ILoggerProvider provider, string category)
        {
            if (_home.IsHeap || provider is Console.ConsoleLoggerProvider || Caller.Here().Owns(provider))
                return provider.CreateLogger(category);
            using var own = Caller.EnterHeap();
            return provider.CreateLogger(new string(category.AsSpan()));
        }

        public void AddProvider(ILoggerProvider provider)
        {
            ArgumentNullException.ThrowIfNull(provider);
            lock (_gate)
            {
                if (_disposed) throw new ObjectDisposedException(nameof(LoggerFactory));
                using var home = _home.Enter();
                _providers.Add(provider);
                _owned.Add(provider);
                // The loggers of the other providers stay: one may hold a file.
                foreach (var logger in _loggers)
                    Volatile.Write(ref logger.Value.Sinks, [.. logger.Value.Sinks, NewSink(provider, logger.Key)]);
            }
        }

        static readonly CatchAction<ILoggerProvider> s_dispose = static (ref ILoggerProvider provider) => provider.Dispose();

        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true; // nobody adds to _owned from here on
            }
            foreach (ILoggerProvider provider in _owned)
            {
                // One that fails doesn't keep the others open. As in .NET, nobody hears of it.
                ILoggerProvider closing = provider;
                Catch.Run(ref closing, s_dispose);
            }
        }
    }

    /// <summary>One provider's logger for one category, with what it wants to see.</summary>
    sealed class Sink(ILogger logger, string category, LogLevel minimum, Func<string?, string?, LogLevel, bool>? filter)
    {
        internal readonly ILogger Logger = logger;
        internal readonly Console.ConsoleLogger? Console = logger as Console.ConsoleLogger;
        internal readonly bool KeepsNothing = logger is IKeepsNothing;

        /// <summary>LogLevel.None: it doesn't get scopes either.</summary>
        internal bool IsOff => minimum >= LogLevel.None;
        /// <summary>Never at levels below its minimum, whatever the filter says.</summary>
        internal bool MayWrite(LogLevel level) => level >= minimum && level < LogLevel.None;
        internal bool IsEnabled(LogLevel level) => MayWrite(level) &&
            (filter == null || filter(Console == null ? null : "Microsoft.Extensions.Logging.Console.ConsoleLoggerProvider", category, level));
    }

    sealed class CategoryLogger(LogScopes scopes) : IFilteredLogger
    {
        internal Sink[] Sinks = [];

        public Caller CallerAt(LogLevel level) => Caller.Of(this, Volatile.Read(ref Sinks), level);

        public bool UsesScopes
        {
            get
            {
                foreach (Sink sink in Volatile.Read(ref Sinks))
                    if (sink.Console == null ? !sink.IsOff : sink.Console.IncludeScopes) return true;
                return false;
            }
        }

        struct Question
        {
            internal ILogger Logger;
            internal LogLevel Level;
            internal bool Yes;
        }
        static readonly CatchAction<Question> s_ask = static (ref Question question) => question.Yes = question.Logger.IsEnabled(question.Level);

        // One yes is enough, but a provider that failed before it is reported.
        public bool IsEnabled(LogLevel logLevel)
        {
            using var own = Caller.EnterHeap();
            Exception? failed = null;
            string? errors = null;
            var question = new Question { Level = logLevel };
            foreach (Sink sink in Volatile.Read(ref Sinks))
            {
                if (!sink.IsEnabled(logLevel)) continue;
                question.Logger = sink.Logger;
                if (sink.Console != null) question.Yes = sink.Logger.IsEnabled(logLevel);
                else if (Catch.Run(ref question, s_ask) is { } error)
                {
                    failed ??= error;
                    errors += " (" + error.Message + ")";
                }
                if (question.Yes) break;
            }
            return failed == null ? question.Yes : throw Failure(failed, errors);
        }

        struct Call
        {
            internal Sink Sink;
            internal LogLevel Level;
            internal EventId Event;
            internal LogValues State;
            internal Exception? Exception;
            internal Func<LogValues, Exception?, string> Formatter;
            internal LogScopes Scopes;
        }

        static readonly CatchAction<Call> s_write = static (ref Call call) =>
        {
            if (call.Sink.Console is { } console)
                console.Write(call.Level, call.Event, call.State, call.Exception, call.Formatter, call.Scopes);
            else if (call.Sink.KeepsNothing) call.Sink.Logger.Log(call.Level, call.Event, call.State, call.Exception, call.Formatter);
            else
                // It may also keep the formatter's text, and what it makes for itself.
                using (Caller.EnterHeap()) call.Sink.Logger.Log(call.Level, call.Event, call.State, call.Exception, call.Formatter);
        };

        // Every provider gets the message, even after another one failed.
        public void Log(LogLevel logLevel, EventId eventId, LogValues state, Exception? exception,
            Func<LogValues, Exception?, string> formatter)
        {
            Exception? failed = null;
            string? errors = null;
            var call = new Call { Level = logLevel, Event = eventId, State = state, Exception = exception, Formatter = formatter, Scopes = scopes };
            Caller caller = state?.Caller ?? Caller.Here();
            if (state == null || !state.TakeAnswer(this, logLevel, out Caller asked))
            {
                asked = Caller.Of(this, Volatile.Read(ref Sinks), logLevel);
                if (!asked.Needed) return;
                // The program's own, or from a logger that keeps nothing but passes its messages on.
                if (!asked.KeepsNothing && state is { IsCopy: false })
                {
                    state.LogCopy(asked, this, logLevel, eventId, exception, formatter);
                    return;
                }
                if (!asked.KeepsNothing && eventId.Name is { } name)
                    using (Caller.EnterHeap()) call.Event = new EventId(eventId.Id, Caller.Copy(name));
            }
            Sink[] sinks = asked.Sinks!;
            for (int i = 0; i < sinks.Length; i++)
            {
                if (!asked.Writes(i)) continue;
                call.Sink = sinks[i];
                if (Catch.Run(ref call, s_write) is not { } error) continue;
                failed ??= error;
                errors += " (" + caller.Message(error) + ")";
            }
            if (failed != null) throw Failure(failed, errors);
        }

        // .NET throws an AggregateException, which there is none of here.
        static InvalidOperationException Failure(Exception failed, string? errors) =>
            new("An error occurred while writing to logger(s)." + errors, failed);

        struct Opening
        {
            internal ILogger Logger;
            internal object State;
            internal IDisposable? Scope;
        }
        static readonly CatchAction<Opening> s_open = static (ref Opening opening) => opening.Scope = opening.Logger.BeginScope(opening.State);
        // As in Log: a provider that may keep the state may keep what it makes for it.
        static readonly CatchAction<Opening> s_openOnHeap = static (ref Opening opening) =>
        {
            IDisposable? scope;
            using (Caller.EnterHeap()) scope = opening.Logger.BeginScope(opening.State);
            opening.Scope = scope;
        };
        static readonly CatchAction<IDisposable> s_close = static (ref IDisposable scope) =>
        {
            using (Caller.EnterHeap()) scope.Dispose();
        };

        public IDisposable? BeginScope(object state)
        {
            ArgumentNullException.ThrowIfNull(state);
            if (!UsesScopes) return NullScope.Instance;
            var others = new List<IDisposable>();
            Exception? failed = null;
            string? errors = null;
            Caller caller = Caller.Here();
            object? copy = null;
            foreach (Sink sink in Volatile.Read(ref Sinks))
            {
                if (sink.Console != null || sink.IsOff) continue;
                var opening = new Opening { Logger = sink.Logger, State = sink.KeepsNothing ? state : copy ??= caller.Kept(state) };
                if (Catch.Run(ref opening, sink.KeepsNothing ? s_open : s_openOnHeap) is { } error)
                {
                    failed ??= error;
                    errors += " (" + caller.Message(error) + ")";
                }
                else if (opening.Scope != null) others.Add(opening.Scope);
            }
            if (failed == null) return scopes.Push(state, others);
            // The caller gets no scope to close.
            for (int i = 0; i < others.Count; i++)
            {
                IDisposable other = others[i];
                Catch.Run(ref other, s_close);
            }
            throw Failure(failed, errors);
        }
    }

    /// <summary>The scopes open now. Each async flow and thread has its own.</summary>
    sealed class LogScopes
    {
        readonly AsyncLocal<Open?> _current = new();

        sealed class Open(LogScopes scopes, object state, Open? outer, List<IDisposable> others) : IDisposable
        {
            internal readonly object State = state;
            internal readonly Open? Outer = outer;
            bool _closed;

            public void Dispose()
            {
                if (_closed) return;
                _closed = true;
                scopes._current.Value = Outer;
                using var own = Caller.EnterHeap();
                foreach (IDisposable other in others) other.Dispose();
            }
        }

        internal IDisposable Push(object state, List<IDisposable> others)
        {
            var scope = new Open(this, state, _current.Value, others);
            _current.Value = scope;
            return scope;
        }

        /// <summary>From the outermost to the innermost, or null.</summary>
        internal List<object>? List()
        {
            Open? scope = _current.Value;
            if (scope == null) return null;
            var states = new List<object>();
            for (; scope != null; scope = scope.Outer) states.Add(scope.State);
            states.Reverse();
            return states;
        }
    }

    /// <summary>
    /// The memory of one call, freed when it returns. Disposed without a
    /// finally: a throw then leaves it to the Catch.Run or try it goes to,
    /// which copies the exception out of the round first. That is for native
    /// targets only: on .NET a skipped Dispose stops the program later, and
    /// there the package is Microsoft's logger, without this code.
    /// </summary>
    static class Round
    {
        internal static Temporary.Scope Open() => new(Arena.TemporaryPool.Take());
    }
}
