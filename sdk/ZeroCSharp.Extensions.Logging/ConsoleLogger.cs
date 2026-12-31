// The console, as text or as JSON: what .NET's simple and json formatters
// print. .NET writes from a thread of its own, up to a queue later. Here a
// line is out when LogInformation returns, in order with Console.WriteLine,
// and none is lost when the program stops.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using Microsoft.Extensions.Configuration;

namespace Microsoft.Extensions.Logging.Console
{
    public static class ConsoleFormatterNames
    {
        public const string Simple = "simple", Json = "json";
    }

    public class ConsoleLoggerOptions
    {
        /// <summary>"simple" or "json".</summary>
        public string? FormatterName { get; set; }
        /// <summary>From this level on, write to standard error.</summary>
        public LogLevel LogToStandardErrorThreshold { get; set; } = LogLevel.None;
    }

    public class ConsoleFormatterOptions
    {
        public bool IncludeScopes { get; set; }
        /// <summary>Such as "HH:mm:ss ". Null leaves the time out.</summary>
        public string? TimestampFormat { get; set; }
        public bool UseUtcTimestamp { get; set; }
    }

    /// <summary>Default: colors on a terminal that shows them, none in a file or a pipe.</summary>
    public enum LoggerColorBehavior { Default, Enabled, Disabled }

    public class SimpleConsoleFormatterOptions : ConsoleFormatterOptions
    {
        public LoggerColorBehavior ColorBehavior { get; set; }
        public bool SingleLine { get; set; }
    }

    public class JsonConsoleFormatterOptions : ConsoleFormatterOptions
    {
        public JsonWriterOptions JsonWriterOptions { get; set; }
    }

    sealed class ConsoleSettings
    {
        internal readonly ConsoleLoggerOptions Logger = new();
        internal readonly SimpleConsoleFormatterOptions Simple = new();
        internal readonly JsonConsoleFormatterOptions Json = new();

        internal bool IsJson => Logger.FormatterName == ConsoleFormatterNames.Json;
        internal ConsoleFormatterOptions Formatter => IsJson ? Json : Simple;

        // The configuration first, then the code, as .NET's options.
        internal static ConsoleSettings From(LoggingSettings settings)
        {
            var result = new ConsoleSettings();
            foreach (IConfiguration configuration in settings.Configurations) result.Read(configuration.GetSection("Console"));
            foreach (Action<ConsoleSettings> configure in settings.Console) configure(result);
            string? name = result.Logger.FormatterName;
            result.Logger.FormatterName = ConsoleFormatterNames.Json.Equals(name, StringComparison.OrdinalIgnoreCase)
                ? ConsoleFormatterNames.Json : ConsoleFormatterNames.Simple;
            return result;
        }

        void Read(IConfigurationSection console)
        {
            Logger.FormatterName = console["FormatterName"] ?? Logger.FormatterName;
            if (console["LogToStandardErrorThreshold"] is { } level)
                Logger.LogToStandardErrorThreshold = LoggingBuilderExtensions.ParseLevel(level);
            IConfigurationSection format = console.GetSection("FormatterOptions");
            foreach (ConsoleFormatterOptions options in (ConsoleFormatterOptions[])[Simple, Json])
            {
                options.IncludeScopes = format.GetValue("IncludeScopes", options.IncludeScopes);
                options.TimestampFormat = format["TimestampFormat"] ?? options.TimestampFormat;
                options.UseUtcTimestamp = format.GetValue("UseUtcTimestamp", options.UseUtcTimestamp);
            }
            Simple.SingleLine = format.GetValue("SingleLine", Simple.SingleLine);
            if (format["ColorBehavior"] is { } color)
                Simple.ColorBehavior = Enum.TryParse(color, true, out LoggerColorBehavior behavior) ? behavior
                    : throw new InvalidOperationException("Configuration value '" + color + "' is not supported.");
            JsonWriterOptions writer = Json.JsonWriterOptions;
            writer.Indented = format.GetValue("JsonWriterOptions:Indented", writer.Indented);
            Json.JsonWriterOptions = writer;
        }
    }

    public sealed class ConsoleLoggerProvider : ILoggerProvider
    {
        readonly ConsoleSettings _settings;
        readonly bool _colors, _errorColors;

        internal ConsoleLoggerProvider(ConsoleSettings settings)
        {
            _settings = settings;
            LoggerColorBehavior colors = settings.Simple.ColorBehavior;
            if (colors == LoggerColorBehavior.Disabled) return;
            // Asked in any case: a console window on Windows shows them only from then on.
            _colors = In.ShowsColors(1) || colors == LoggerColorBehavior.Enabled;
            _errorColors = In.ShowsColors(2) || colors == LoggerColorBehavior.Enabled;
        }

        public ILogger CreateLogger(string categoryName) => new ConsoleLogger(categoryName, _settings, _colors, _errorColors);
        public void Dispose() { }
    }

    sealed class ConsoleLogger(string category, ConsoleSettings settings, bool colors, bool errorColors) : ILogger, IKeepsNothing
    {
        static readonly Lock s_console = new(); // a message isn't cut in two by another thread's

        internal bool IncludeScopes => settings.Formatter.IncludeScopes;
        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;
        public IDisposable? BeginScope(object state) => Abstractions.NullScope.Instance;
        public void Log(LogLevel logLevel, EventId eventId, LogValues state, Exception? exception,
            Func<LogValues, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel)) Write(logLevel, eventId, state, exception, formatter, null);
        }

        internal void Write(LogLevel level, EventId id, LogValues state, Exception? exception,
            Func<LogValues, Exception?, string> formatter, LogScopes? scopes)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            Caller caller = state?.Caller ?? Caller.Here();
            // Not the program's: a logger that passes a message on may have made the formatter in its call.
            CollectionHome here = CollectionHome.Here();
            Temporary.Scope round = Round.Open(); // no finally: see Round
            string? message, original;
            if (ReferenceEquals(formatter, LoggerExtensions.Text)) original = message = state!.Text(caller);
            else
            {
                using (here.Enter()) message = formatter(state!, exception);
                // JSON shows the text of the message too if the formatter gives another.
                original = settings.IsJson && (message != null || exception != null) ? state?.Text(caller) : null;
            }
            if (message != null || exception != null) Print(level, id, state!, message, original, exception, scopes, caller);
            round.Dispose();
        }

        void Print(LogLevel level, EventId id, LogValues state, string? message, string? original, Exception? exception, LogScopes? scopes, Caller caller)
        {
            bool error = level >= settings.Logger.LogToStandardErrorThreshold;
            List<object>? open = IncludeScopes ? scopes?.List() : null;
            string text = settings.IsJson ? Json(level, id, state, message, original, exception, open, caller)
                : Simple(level, id, message, exception, open, error ? errorColors : colors, caller);
            lock (s_console)
            {
                if (error && System.Console.OwnError is { } writer)
                {
                    // The program's writer may keep the text, or grow to hold it.
                    using var own = Caller.EnterHeap();
                    writer.Write(new string(text.AsSpan()));
                }
                else if (error) System.Console.StandardError.Write(text);
                else System.Console.Write(text);
            }
        }

        static string? Time(ConsoleFormatterOptions options) => options.TimestampFormat == null ? null :
            (options.UseUtcTimestamp ? DateTimeOffset.UtcNow : DateTimeOffset.Now).ToString(options.TimestampFormat);

        // info: Shop.Orders[0]
        //       => request 42
        //       Order 7 was sent
        string Simple(LogLevel level, EventId id, string? message, Exception? exception, List<object>? scopes, bool colored, Caller caller)
        {
            SimpleConsoleFormatterOptions options = settings.Simple;
            string end = options.SingleLine ? "" : Environment.NewLine;
            var text = new StringBuilder();
            text.Append(Time(options));
            (string name, string color) = level switch
            {
                LogLevel.Trace => ("trce", "\e[40m\e[37m"),
                LogLevel.Debug => ("dbug", "\e[40m\e[37m"),
                LogLevel.Information => ("info", "\e[40m\e[32m"),
                LogLevel.Warning => ("warn", "\e[40m\e[1m\e[33m"),
                LogLevel.Error => ("fail", "\e[41m\e[30m"),
                _ => ("crit", "\e[41m\e[1m\e[37m")
            };
            if (colored) text.Append(color).Append(name).Append("\e[39m\e[22m\e[49m");
            else text.Append(name);
            text.Append(": ").Append(Harmless(category)).Append('[').Append(id.Id).Append(']').Append(end);
            if (scopes != null)
            {
                if (!options.SingleLine) text.Append(Padding, 0, Padding.Length - 1);
                foreach (object scope in scopes) text.Append(" => ").Append(Harmless(caller.Text(scope)));
                text.Append(end);
            }
            AddText(text, message);
            if (exception != null) AddText(text, Describe(exception, caller));
            if (options.SingleLine) text.Append(Environment.NewLine);
            return text.ToString();
        }

        const string Padding = "      "; // as wide as "info: "

        void AddText(StringBuilder text, string? message)
        {
            if (string.IsNullOrEmpty(message)) return;
            message = Harmless(message);
            string line = Environment.NewLine;
            if (settings.Simple.SingleLine) text.Append(' ').Append(message.Replace(line, " "));
            else text.Append(Padding).Append(message.Replace(line, line + Padding)).Append(line);
        }

        // A text from outside could move the cursor, clear the screen or hide lines.
        // As .NET, all control characters but tabs and line ends: \u001B.
        static string Harmless(string text)
        {
            int i = 0;
            while (i < text.Length && !IsHarmful(text[i])) i++;
            if (i == text.Length) return text;
            var shown = new StringBuilder();
            foreach (char c in text)
                if (IsHarmful(c)) shown.Append("\\u").Append(((int)c).ToString("X4"));
                else shown.Append(c);
            return shown.ToString();
        }

        static bool IsHarmful(char c) => char.IsControl(c) && c is not ('\t' or '\n' or '\r');

        static string Describe(Exception exception, Caller caller)
        {
            string text = caller.Message(exception), line = Environment.NewLine;
            if (ExceptionNames.Of(exception.GetType()) is { } name)
                text = string.IsNullOrEmpty(text) ? name : name + ": " + text;
            if (exception.InnerException is { } inner)
                text += line + " ---> " + Describe(inner, caller) + line + "   --- End of inner exception stack trace ---";
            return exception.StackTrace is { } trace ? text + line + "   " + trace : text;
        }

        string Json(LogLevel level, EventId id, LogValues? state, string? message, string? original, Exception? exception, List<object>? scopes, Caller caller)
        {
            JsonConsoleFormatterOptions options = settings.Json;
            using var bytes = new MemoryStream();
            using (var json = new Utf8JsonWriter(bytes, options.JsonWriterOptions))
            {
                json.WriteStartObject();
                if (Time(options) is { } time) json.WriteString("Timestamp", time);
                json.WriteNumber("EventId", id.Id);
                json.WriteString("LogLevel", level switch
                {
                    LogLevel.Trace => "Trace", LogLevel.Debug => "Debug", LogLevel.Information => "Information",
                    LogLevel.Warning => "Warning", LogLevel.Error => "Error", _ => "Critical"
                });
                json.WriteString("Category", category);
                json.WriteString("Message", message!);
                if (exception != null) json.WriteString("Exception", Describe(exception, caller));
                if (state != null)
                {
                    json.WriteStartObject("State");
                    if (original != message) json.WriteString("Message", original);
                    for (int i = 0; i < state.Count; i++) WriteItem(json, state[i], caller);
                    json.WriteEndObject();
                }
                if (options.IncludeScopes)
                {
                    json.WriteStartArray("Scopes");
                    if (scopes != null) foreach (object scope in scopes) WriteScope(json, scope, caller);
                    json.WriteEndArray();
                }
                json.WriteEndObject();
            }
            return Encoding.UTF8.GetString(bytes.GetBuffer(), 0, (int)bytes.Length) + Environment.NewLine;
        }

        static void WriteScope(Utf8JsonWriter json, object scope, Caller caller)
        {
            if (scope is IEnumerable<KeyValuePair<string, object?>> items)
            {
                json.WriteStartObject();
                json.WriteString("Message", caller.Text(scope));
                // Those of a message without its enumerator, which would stay in memory.
                if (scope is LogValues values)
                    for (int i = 0; i < values.Count; i++) WriteItem(json, values[i], caller);
                else
                    foreach (KeyValuePair<string, object?> item in caller.Items(items)) WriteItem(json, item, caller);
                json.WriteEndObject();
            }
            else json.WriteStringValue(caller.Text(scope, null, CultureInfo.InvariantCulture));
        }

        static void WriteItem(Utf8JsonWriter json, KeyValuePair<string, object?> item, Caller caller)
        {
            json.WritePropertyName(item.Key);
            switch (item.Value)
            {
                case null: json.WriteNullValue(); break;
                case bool value: json.WriteBooleanValue(value); break;
                case byte value: json.WriteNumberValue(value); break;
                case sbyte value: json.WriteNumberValue(value); break;
                case short value: json.WriteNumberValue(value); break;
                case ushort value: json.WriteNumberValue(value); break;
                case int value: json.WriteNumberValue(value); break;
                case uint value: json.WriteNumberValue(value); break;
                case long value: json.WriteNumberValue(value); break;
                case ulong value: json.WriteNumberValue(value); break;
                // JSON has no NaN and no infinity: they are written as text. .NET 11.0
                // throws there; its next version writes text too.
                case float value when float.IsFinite(value): json.WriteNumberValue(value); break;
                case double value when double.IsFinite(value): json.WriteNumberValue(value); break;
                case decimal value: json.WriteNumberValue(value); break;
                case { } value: json.WriteStringValue(caller.Text(value, null, CultureInfo.InvariantCulture)); break;
            }
        }
    }
}
