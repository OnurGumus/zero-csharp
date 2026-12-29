// The program's own code, called while a Round is open: the ToString() of a
// value, a list's enumerator, a filter, Exception.Message. It may keep what
// it makes, as in
//
//   public override string ToString() => _text ??= "order " + Id;
//
// and a text from the round would be gone after the call. So it runs with
// the memory that was in use when the program called the logger.
//
// That memory may be an arena: of a Temporary scope, a web request or the
// program. An object from before it may keep a text for longer, so then:
//
//   the code of an object made in the arena    runs with the arena's memory
//   a filter, and the code of older objects    runs with the heap
//
// The formatter of a direct call to Log is none of these, but code that the
// caller chose to run, as if it called it on the line before. So it runs with
// the memory in use at that call, whatever object it belongs to.
//
// The console is done with everything when the call returns, and so is a
// logger that says it IKeepsNothing. Any other may keep what it gets, for
// longer than whoever made it: a text can be a scoped service's, wherever new
// objects go now. So it always gets copies on the heap. What the build lets
// into a Temporary scope is in sdk/ZeroCSharp.Bitcode/TemporaryLogging.cs.
using System;
using System.Collections;
using System.Collections.Generic;

namespace Microsoft.Extensions.Logging
{
    readonly struct Caller
    {
        readonly CollectionHome _home;
        // The arena, if objects go to one.
        readonly Arena _arena;

        /// <summary>Whether anything listens. A logger without a factory decides for itself in Log, as in .NET.</summary>
        internal readonly bool Needed;
        /// <summary>Whether the call's memory is used again after it, because nothing listens that may keep it.</summary>
        internal readonly bool KeepsNothing;

        /// <summary>
        /// The category that was asked, the sinks it had and which of them want
        /// this level. Log goes by that: a filter is asked once for a message,
        /// and a provider added meanwhile may keep what it gets.
        /// </summary>
        internal readonly CategoryLogger? Category;
        internal readonly Sink[]? Sinks;
        internal readonly LogLevel Level;
        readonly ulong _wanted; // a bit for each of the first 64

        Caller(bool needed, bool keepsNothing)
        {
            _home = CollectionHome.Here();
            _arena = Arena.Of(Arena.CurrentAllocator());
            Needed = needed;
            KeepsNothing = keepsNothing;
        }

        Caller(CategoryLogger category, Sink[] sinks, LogLevel level, ulong wanted, bool needed, bool keepsNothing) : this(needed, keepsNothing)
        {
            Category = category;
            Sinks = sinks;
            Level = level;
            _wanted = wanted;
        }

        internal static Caller Here() => new(true, false);
        internal static Caller Nobody() => new(false, true);
        internal static Caller Of(CategoryLogger category, Sink[] sinks, LogLevel level)
        {
            ulong wanted = Ask(sinks, level, out bool needed, out bool keepsNothing);
            return new(category, sinks, level, wanted, needed, keepsNothing);
        }
        internal static Caller Of(ILogger logger, LogLevel level)
        {
            ArgumentNullException.ThrowIfNull(logger);
            return logger is IFilteredLogger filtered ? filtered.CallerAt(level) : new(true, logger is IKeepsNothing);
        }

        static ulong Ask(Sink[] sinks, LogLevel level, out bool needed, out bool keepsNothing)
        {
            ulong wanted = 0;
            needed = false;
            keepsNothing = true;
            using var own = EnterHeap();
            for (int i = 0; i < sinks.Length; i++)
            {
                // Those after the 64th are asked in Log.
                if (i < 64 ? !sinks[i].IsEnabled(level) : !sinks[i].MayWrite(level)) continue;
                if (i < 64) wanted |= 1UL << i;
                needed = true;
                keepsNothing &= sinks[i].KeepsNothing;
            }
            return wanted;
        }

        /// <summary>Whether the sink at i gets the message.</summary>
        internal bool Writes(int i)
        {
            if (i < 64) return (_wanted >> i & 1) != 0;
            using var own = EnterHeap();
            return Sinks![i].IsEnabled(Level);
        }

        /// <summary>The heap, for what is older than any arena: a filter, a provider.</summary>
        internal static CollectionHome.Scope EnterHeap() => default(CollectionHome).Enter();

        /// <summary>For the code of an object the program gave the logger. Its arena's, unless it is older than the scope there.</summary>
        internal CollectionHome.Scope Enter(object owner) => Owns(owner) ? _home.Enter() : EnterHeap();

        /// <summary>Whether owner was made in the caller's arena, and is gone when what is made there now is.</summary>
        internal bool Owns(object owner) => !_home.IsHeap && _arena.IsInInnermostScope(owner);

        internal static string? Copy(string? text) => text == null ? null : new string(text.AsSpan());

        /// <summary>A text or a struct that outlives the caller's. An object of a class stays as it is.</summary>
        internal object? Copy(object? value) => value is string text ? Copy(text)
            : value != null && Arena.IsBox(value) ? _arena.CopyBox(value) : value;

        /// <summary>The state of BeginScope, for a provider that may keep it.</summary>
        internal object Kept(object state)
        {
            using var own = EnterHeap();
            return state is LogValues values ? values.Copy(this) : Copy(state)!;
        }

        internal object?[]? Copy(object?[]? values)
        {
            object?[]? copies = values == null ? null : new object?[values.Length];
            for (int i = 0; i < values?.Length; i++) copies![i] = Copy(values[i]);
            return copies;
        }

        /// <summary>Log, with copies of all that.</summary>
        internal void LogCopy(ILogger logger, LogLevel level, EventId id, Exception? error, string? message, object?[]? values,
            Func<LogValues, Exception?, string> formatter)
        {
            using var own = EnterHeap();
            logger.Log(level, id.Name == null ? id : new EventId(id.Id, Copy(id.Name)),
                new LogValues(this, Copy(message), Copy(values)), error, formatter);
        }

        /// <summary>
        /// Log and BeginScope of a logger that another one passes its calls to. A factory's copies
        /// for its providers. One of the program's own may keep everything, unless it says it doesn't.
        /// </summary>
        internal static void Log(ILogger logger, LogLevel level, EventId id, LogValues state, Exception? error,
            Func<LogValues, Exception?, string> formatter)
        {
            if (logger is IFilteredLogger or IKeepsNothing) logger.Log(level, id, state, error, formatter);
            else if (state is { IsCopy: false }) state.LogCopy(Here(), logger, level, id, error, formatter);
            else
            {
                // The name may be a scoped service's, wherever new objects go now.
                using var own = EnterHeap();
                logger.Log(level, id.Name is { } name ? new EventId(id.Id, Copy(name)) : id, state, error, formatter);
            }
        }

        internal static IDisposable? Begin(ILogger logger, object state)
        {
            if (logger is IFilteredLogger or IKeepsNothing) return logger.BeginScope(state);
            object kept = Here().Kept(state);
            using var own = EnterHeap();
            return logger.BeginScope(kept);
        }

        /// <summary>Values that only zerocore formats, which keeps nothing.</summary>
        static bool IsPlain(object value) => value is string or int or long or bool or double or float or decimal
            or char or byte or sbyte or short or ushort or uint or ulong or nint or nuint or Half or Enum
            or DateTime or DateTimeOffset or TimeSpan or DateOnly or TimeOnly or Guid;

        /// <summary>value as text, in the invariant culture if it has one.</summary>
        internal string Text(object value, string? format = null, IFormatProvider? culture = null)
        {
            if (value is LogValues values) return values.Text(this);
            if (IsPlain(value)) return Format(value, format, culture);
            using var own = Enter(value);
            return Format(value, format, culture);
        }

        static string Format(object value, string? format, IFormatProvider? culture) =>
            (culture != null && value is IFormattable formattable ? formattable.ToString(format, culture) : value.ToString()) ?? "";

        internal string Message(Exception exception)
        {
            using var own = Enter(exception);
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
            using var own = Enter(source);
            foreach (object? item in source) items.Add(item);
            return items;
        }

        internal List<KeyValuePair<string, object?>> Items(IEnumerable<KeyValuePair<string, object?>> source)
        {
            var items = new List<KeyValuePair<string, object?>>();
            using var own = Enter(source);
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
