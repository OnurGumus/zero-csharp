// The program's own code, called while a Round is open: the ToString() of a
// value, a list's enumerator, a filter, Exception.Message. It may keep what
// it makes, as in
//
//   public override string ToString() => _text ??= "order " + Id;
//
// and a text from the round would be gone after the call. So it runs with
// the memory that was in use when the program called the logger.
using System;
using System.Collections;
using System.Collections.Generic;

namespace Microsoft.Extensions.Logging
{
    readonly struct Caller
    {
        readonly CollectionHome _home;
        /// <summary>
        /// The sinks, if a round is open because they are all consoles. They are
        /// those Log writes to: a provider added meanwhile may keep what it gets.
        /// </summary>
        internal readonly Sink[]? Sinks;

        Caller(CollectionHome home, Sink[]? sinks)
        {
            _home = home;
            Sinks = sinks;
        }

        internal static Caller Here(Sink[]? sinks = null) => new(CollectionHome.Here(), sinks);
        internal static Caller Of(ILogger logger) => Here((logger as IFilteredLogger)?.OnlyConsoles);

        internal CollectionHome.Scope Enter() => _home.Enter();

        /// <summary>Values that only zerocore formats, which keeps nothing.</summary>
        static bool IsPlain(object value) => value is string or int or long or bool or double or float or decimal
            or char or byte or sbyte or short or ushort or uint or ulong or Enum
            or DateTime or DateTimeOffset or TimeSpan or DateOnly or TimeOnly or Guid;

        /// <summary>value as text, in the invariant culture if it has one.</summary>
        internal string Text(object value, string? format = null, IFormatProvider? culture = null)
        {
            if (value is LogValues values) return values.Text(this);
            if (IsPlain(value)) return Format(value, format, culture);
            using var own = Enter();
            return Format(value, format, culture);
        }

        static string Format(object value, string? format, IFormatProvider? culture) =>
            (culture != null && value is IFormattable formattable ? formattable.ToString(format, culture) : value.ToString()) ?? "";

        internal string Message(Exception exception)
        {
            using var own = Enter();
            return exception.Message;
        }

        // A list gets its arrays where it was made, whatever memory is in use
        // when it grows. So only what the enumerator makes is the caller's.
        internal List<object?> Items(IEnumerable source)
        {
            var items = new List<object?>();
            if (source is Array)
            {
                foreach (object? item in source) items.Add(item);
                return items;
            }
            using var own = Enter();
            foreach (object? item in source) items.Add(item);
            return items;
        }

        internal List<KeyValuePair<string, object?>> Items(IEnumerable<KeyValuePair<string, object?>> source)
        {
            var items = new List<KeyValuePair<string, object?>>();
            using var own = Enter();
            foreach (KeyValuePair<string, object?> item in source) items.Add(item);
            return items;
        }

        /// <summary>What string.Format gets for value: it asks for the text when it needs it.</summary>
        internal object Formatted(object value) => IsPlain(value) ? value : new Own(value, this);

        sealed class Own(object value, Caller caller) : IFormattable
        {
            public string ToString(string? format, IFormatProvider? culture) => caller.Text(value, format, culture);
            public override string ToString() => caller.Text(value);
        }
    }
}
