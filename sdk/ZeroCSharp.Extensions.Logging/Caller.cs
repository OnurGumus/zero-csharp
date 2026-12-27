// The program's own code, called while a Round is open: the ToString() of a
// value, a list's enumerator, a filter, Exception.Message. It may keep what
// it makes, as in
//
//   public override string ToString() => _text ??= "order " + Id;
//
// and a text from the round would be gone after the call. So it runs with
// the memory that was in use when the program called the logger.
//
// That memory may be a Temporary scope's, or a service scope's, and go soon.
// An object from before it may keep a text for longer, so then:
//
//   the code of an object made in the scope    runs with the scope's memory
//   a filter, and the code of older objects    runs with the heap
//   a provider of the program's own            gets copies on the heap
//
// The console is done with everything when the call returns. What the build
// lets into a Temporary scope is in sdk/ZeroCSharp.Bitcode/TemporaryLogging.cs.
using System;
using System.Collections;
using System.Collections.Generic;

namespace Microsoft.Extensions.Logging
{
    readonly struct Caller
    {
        readonly CollectionHome _home;
        /// <summary>
        /// The sinks, if a round is open because none of them keeps anything. They are
        /// those Log writes to: a provider added meanwhile may keep what it gets.
        /// </summary>
        internal readonly Sink[]? Sinks;

        // The scope's memory, if the program called the logger in a scope.
        readonly Arena _scope;
        readonly bool _inScope;

        Caller(CollectionHome home, Sink[]? sinks, Arena memory)
        {
            _home = home;
            Sinks = sinks;
            _inScope = Arena.TemporaryPool.Owns(memory);
            _scope = memory;
        }

        internal static Caller Here(Sink[]? sinks = null) =>
            new(CollectionHome.Here(), sinks, Arena.Of(Arena.CurrentAllocator()));
        internal static Caller Of(ILogger logger) => Here((logger as IFilteredLogger)?.NothingKept);

        /// <summary>For what is older than any scope: a filter, a provider. default is the heap.</summary>
        internal CollectionHome.Scope EnterLogger() => _inScope ? default(CollectionHome).Enter() : _home.Enter();

        /// <summary>For the formatter of a direct call to Log, whose text nobody keeps.</summary>
        internal CollectionHome.Scope EnterCaller() => _home.Enter();

        /// <summary>For the code of an object the program gave the logger.</summary>
        CollectionHome.Scope Enter(object owner) => !_inScope || IsInScope(owner) ? _home.Enter() : EnterLogger();

        bool IsInScope(object value)
        {
            // SAFETY: only the address is used.
            unsafe { return _scope.IsLive((void*)System.Runtime.CompilerServices.Unsafe.As<object, nint>(ref value)); }
        }

        /// <summary>Whether a provider that may keep what it gets is called in a scope.</summary>
        internal bool MustCopy => _inScope && Sinks == null;

        static string? Copy(string? text) => text == null ? null : new string(text.AsSpan());

        /// <summary>Log, with text and plain values that outlive the scope. An object of a class stays as it is.</summary>
        internal void LogCopy(ILogger logger, LogLevel level, EventId id, Exception? error, string? message, object?[]? values)
        {
            using var own = EnterLogger();
            object?[]? copies = values == null ? null : new object?[values.Length];
            for (int i = 0; i < values?.Length; i++)
                copies![i] = values[i] is string text ? Copy(text)
                    : values[i] is { } value && IsPlain(value) ? _scope.CopyOut(value) : values[i];
            logger.Log(level, id.Name == null ? id : new EventId(id.Id, Copy(id.Name)),
                new LogValues(Copy(message), copies), error, LoggerExtensions.Text);
        }

        /// <summary>Values that only zerocore formats, which keeps nothing.</summary>
        static bool IsPlain(object value) => value is string or int or long or bool or double or float or decimal
            or char or byte or sbyte or short or ushort or uint or ulong or Enum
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
