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

        /// <summary>Whether the call's memory is used again after it, because nothing listens that may keep it.</summary>
        internal readonly bool KeepsNothing;
        /// <summary>
        /// Then, those its category writes to: a provider added meanwhile may
        /// keep what it gets. Another logger that gets the message has its own.
        /// </summary>
        internal readonly CategoryLogger? Category;
        internal readonly Sink[]? Sinks;

        Caller(bool keepsNothing, CategoryLogger? category, Sink[]? sinks)
        {
            _home = CollectionHome.Here();
            _arena = Arena.Of(Arena.CurrentAllocator());
            KeepsNothing = keepsNothing;
            Category = category;
            Sinks = sinks;
        }

        internal static Caller Here() => new(false, null, null);
        internal static Caller Of(CategoryLogger? category, Sink[]? sinks) => new(sinks != null, category, sinks);
        internal static Caller Of(ILogger logger) =>
            logger is IFilteredLogger filtered ? filtered.Caller : new(logger is IKeepsNothing, null, null);

        /// <summary>The heap, for what is older than any arena: a filter, a provider.</summary>
        internal static CollectionHome.Scope EnterHeap() => default(CollectionHome).Enter();

        /// <summary>For the formatter of a direct call to Log, whose text nobody keeps.</summary>
        internal CollectionHome.Scope EnterCaller() => _home.Enter();

        /// <summary>For the code of an object the program gave the logger.</summary>
        CollectionHome.Scope Enter(object owner) => IsInArena(owner) ? _home.Enter() : EnterHeap();

        bool IsInArena(object value)
        {
            if (_home.IsHeap) return false;
            // SAFETY: only the address is used.
            unsafe { return _arena.IsLive((void*)System.Runtime.CompilerServices.Unsafe.As<object, nint>(ref value)); }
        }

        static string? Copy(string? text) => text == null ? null : new string(text.AsSpan());

        /// <summary>Log, with text and plain values that outlive the caller's. An object of a class stays as it is.</summary>
        internal void LogCopy(ILogger logger, LogLevel level, EventId id, Exception? error, string? message, object?[]? values,
            Func<LogValues, Exception?, string> formatter)
        {
            using var own = EnterHeap();
            object?[]? copies = values == null ? null : new object?[values.Length];
            for (int i = 0; i < values?.Length; i++)
                copies![i] = values[i] is string text ? Copy(text)
                    : values[i] is { } value && IsPlain(value) && IsInArena(value) ? _arena.CopyOut(value) : values[i];
            logger.Log(level, id.Name == null ? id : new EventId(id.Id, Copy(id.Name)),
                new LogValues(Copy(message), copies), error, formatter);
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
