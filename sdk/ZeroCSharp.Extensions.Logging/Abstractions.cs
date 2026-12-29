// Microsoft.Extensions.Logging's names, so that code which logs is the same
// on .NET, where Microsoft's own packages are used.
//
// One thing can't be: .NET's ILogger has the generic methods Log<TState> and
// BeginScope<TState>, and zero mode can't call a generic method through an
// interface. Here Log takes the LogValues that every LogInformation(...)
// makes, and BeginScope an object. Only a class that implements ILogger
// sees the difference: it leaves out <TState>.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Microsoft.Extensions.Logging
{
    public enum LogLevel { Trace, Debug, Information, Warning, Error, Critical, None }

    public readonly struct EventId(int id, string? name = null) : IEquatable<EventId>
    {
        public int Id { get; } = id;
        public string? Name { get; } = name;

        public static implicit operator EventId(int i) => new(i);
        public static bool operator ==(EventId left, EventId right) => left.Id == right.Id;
        public static bool operator !=(EventId left, EventId right) => left.Id != right.Id;
        public bool Equals(EventId other) => Id == other.Id;
        public override bool Equals(object? obj) => obj is EventId other && Equals(other);
        public override int GetHashCode() => Id;
        public override string ToString() => Name ?? Id.ToString();
    }

    public interface ILogger
    {
        void Log(LogLevel logLevel, EventId eventId, LogValues state, Exception? exception,
            Func<LogValues, Exception?, string> formatter);
        bool IsEnabled(LogLevel logLevel);
        IDisposable? BeginScope(object state);
    }

    /// <summary>A logger whose category is T's name.</summary>
    public interface ILogger<out TCategoryName> : ILogger { }

    /// <summary>
    /// For a logger that is done with a message when Log returns, such as one that writes to a file. The memory of a
    /// call is then used again after it. So Log must not keep what it is given, nor an object made while it runs: not the
    /// message, not a new string. That goes for the program's other objects, too. Get the text from the formatter, which
    /// takes care of a ToString() that keeps its text. One that Log calls itself runs in the call's memory, and so does
    /// a formatter that this logger makes to pass a message on: the same goes for both.
    /// BeginScope, too, runs in the memory of its caller. It may keep the state and what it makes until the scope is
    /// disposed, but not longer: make a list of the open scopes in the constructor, not when the first one opens.
    /// .NET has no such interface, as its garbage collector finds out.
    /// </summary>
    public interface IKeepsNothing { }

    public interface ILoggerProvider : IDisposable
    {
        ILogger CreateLogger(string categoryName);
    }

    public interface ILoggerFactory : IDisposable
    {
        ILogger CreateLogger(string categoryName);
        void AddProvider(ILoggerProvider provider);
    }

    /// <summary>
    /// A message with its values: ("Id", 7), then ("{OriginalFormat}", "Order {Id}").
    /// ToString() is the finished text, in the invariant culture.
    /// </summary>
    public sealed class LogValues : IReadOnlyList<KeyValuePair<string, object?>>
    {
        readonly string _message;
        readonly object?[] _values;
        readonly List<string>? _names;
        readonly string? _format; // "Order {0}"
        readonly Caller _caller;
        bool _answered;

        internal LogValues(Caller caller, string? message, params object?[]? values) : this(message, values) => _caller = caller;

        /// <summary>Whose code the values are. If no round is open, whoever asks.</summary>
        internal Caller Caller => _caller.KeepsNothing ? _caller : Caller.Here();

        /// <summary>
        /// Who was asked about this message, whether or not it may be kept. For one call: a provider may
        /// keep the message and log it again later, when there are other providers and the filters answer differently.
        /// </summary>
        internal bool TakeAnswer(CategoryLogger logger, LogLevel level, out Caller asked)
        {
            asked = _caller;
            if (_answered || asked.Category != logger || asked.Level != level) return false;
            return _answered = true;
        }

        /// <summary>Whether it was made for a provider that may keep it, and not by the program or for one call.</summary>
        internal bool IsCopy => _caller.Needed && !_caller.KeepsNothing;

        /// <summary>For a provider that may keep it.</summary>
        internal LogValues Copy(Caller caller) => new(Caller.Copy(_message), caller.Copy(_values));

        /// <summary>For a logger that may keep it, although the first one said it doesn't.</summary>
        internal void LogCopy(Caller caller, ILogger logger, LogLevel level, EventId id, Exception? error, Func<LogValues, Exception?, string> formatter) =>
            caller.LogCopy(logger, level, id, error, _message, _values, formatter);

        public LogValues(string? message, params object?[]? values)
        {
            _message = message ?? "[null]";
            _values = values ?? [];
            // Without values, the message is written as it is, braces and all.
            if (message == null || _values.Length == 0) return;
            _names = new List<string>();
            _format = Number(message, _names);
        }

        public int Count => _names == null ? 1 : _names.Count + 1;

        public KeyValuePair<string, object?> this[int index]
        {
            get
            {
                if ((uint)index >= (uint)Count) throw new IndexOutOfRangeException(nameof(index));
                if (index == Count - 1) return new("{OriginalFormat}", _message);
                if (index >= _values.Length) throw TooFew();
                return new(_names![index], _values[index]);
            }
        }

        public IEnumerator<KeyValuePair<string, object?>> GetEnumerator()
        {
            for (int i = 0; i < Count; i++) yield return this[i];
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        static FormatException TooFew() => new(
            "Index (zero based) must be greater than or equal to zero and less than the size of the argument list.");

        public override string ToString() => Text(Caller);

        internal string Text(Caller caller)
        {
            if (_format == null) return _message;
            if (_values.Length < _names!.Count) throw TooFew();
            var shown = new object?[_values.Length];
            for (int i = 0; i < shown.Length; i++) shown[i] = Shown(_values[i], caller);
            return string.Format(CultureInfo.InvariantCulture, _format, shown);
        }

        // null as (null), and a list as its items: 1, 2, 3.
        static object Shown(object? value, Caller caller)
        {
            if (value == null) return "(null)";
            if (value is string || value is not IEnumerable items) return caller.Formatted(value);
            var text = new StringBuilder();
            bool first = true;
            foreach (object? item in caller.Items(items))
            {
                if (!first) text.Append(", ");
                first = false;
                text.Append(item == null ? "(null)" : caller.Text(item, null, CultureInfo.InvariantCulture));
            }
            return text.ToString();
        }

        // "{Id} costs {Price:F2}" to "{0} costs {1:F2}", and its names. As
        // .NET's LogValuesFormatter does it, down to how it reads odd braces.
        static string Number(string message, List<string> names)
        {
            var format = new StringBuilder();
            int at = 0, end = message.Length;
            while (at < end)
            {
                int open = FindBrace(message, '{', at, end);
                if (at == 0 && open == end) return message;
                int close = FindBrace(message, '}', open, end);
                if (close == end)
                {
                    format.Append(message.AsSpan(at, end - at));
                    break;
                }
                int delimiter = open;
                while (delimiter < close && message[delimiter] != ',' && message[delimiter] != ':') delimiter++;
                format.Append(message.AsSpan(at, open - at + 1));
                format.Append(names.Count);
                names.Add(message.Substring(open + 1, delimiter - open - 1));
                format.Append(message.AsSpan(delimiter, close - delimiter + 1));
                at = close + 1;
            }
            return format.ToString();
        }

        // The brace of a hole, not of a pair: {{prefix{{{Argument}}}suffix}}.
        static int FindBrace(string message, char brace, int start, int end)
        {
            int found = end, count = 0;
            for (int i = start; i < end; i++)
            {
                if (message[i] == brace)
                {
                    if (brace == '{' || count == 0) found = i;
                    count++;
                }
                else if (count > 0)
                {
                    if (count % 2 != 0) break;
                    count = 0;
                    found = end;
                }
            }
            return found;
        }
    }
}

namespace Microsoft.Extensions.Logging.Abstractions
{
    /// <summary>Writes nothing: for a class that needs a logger, in a test.</summary>
    public class NullLogger : IFilteredLogger, IKeepsNothing
    {
        public static NullLogger Instance { get; } = new();
        private protected NullLogger() { }

        public void Log(LogLevel logLevel, EventId eventId, LogValues state, Exception? exception,
            Func<LogValues, Exception?, string> formatter) { }
        public bool IsEnabled(LogLevel logLevel) => false;
        public IDisposable? BeginScope(object state) => NullScope.Instance;
        Caller IFilteredLogger.CallerAt(LogLevel level) => Caller.Nobody();
        bool IFilteredLogger.UsesScopes => false;
        ILogger IFilteredLogger.Target => this;
    }

    public sealed class NullLogger<T> : NullLogger, ILogger<T>
    {
        public static new readonly NullLogger<T> Instance = new();
    }

    public sealed class NullLoggerFactory : ILoggerFactory
    {
        public static readonly NullLoggerFactory Instance = new();
        public ILogger CreateLogger(string name) => NullLogger.Instance;
        public void AddProvider(ILoggerProvider provider) { }
        public void Dispose() { }
    }

    sealed class NullScope : IDisposable
    {
        internal static readonly NullScope Instance = new();
        public void Dispose() { }
    }
}
