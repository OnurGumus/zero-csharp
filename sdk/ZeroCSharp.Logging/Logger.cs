using System;
using System.Globalization;
using System.IO;

namespace Zero.Logging;

public enum LogLevel { Trace, Debug, Info, Warning, Error, Critical, None }

/// <summary>
/// One reusable JSON Lines buffer. Use one logger per writer and finish
/// each event before starting another. The caller owns the stream.
/// </summary>
public sealed class Logger
{
    readonly Stream _output;
    readonly byte[] _buffer;
    int _used;
    long _generation;

    public Logger(Stream output, LogLevel minimum = LogLevel.Info, int capacity = 512)
    {
        if (output == null) throw new ArgumentNullException(nameof(output));
        if (!output.CanWrite) throw new ArgumentException("Stream is not writable.", nameof(output));
        if (capacity < 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        _output = output;
        _buffer = new byte[capacity];
        Minimum = minimum;
    }

    public LogLevel Minimum { get; set; }

    public bool IsEnabled(LogLevel level) =>
        level >= Minimum && (uint)level < (uint)LogLevel.None;

    public LogEvent Trace(string name) => Start(LogLevel.Trace, "trace", name);
    public LogEvent Debug(string name) => Start(LogLevel.Debug, "debug", name);
    public LogEvent Info(string name) => Start(LogLevel.Info, "info", name);
    public LogEvent Warning(string name) => Start(LogLevel.Warning, "warning", name);
    public LogEvent Error(string name) => Start(LogLevel.Error, "error", name);
    public LogEvent Critical(string name) => Start(LogLevel.Critical, "critical", name);

    LogEvent Start(LogLevel level, string label, string name)
    {
        if (!IsEnabled(level)) return default;
        _generation++;
        _used = 0;
        Ascii("{\"level\":\"");
        Ascii(label);
        Ascii("\",\"event\":");
        Quoted(name);
        return new LogEvent(this, _generation);
    }

    // Bytes before the cursor are private until the complete line fits.
    int Reserve(int count)
    {
        int start = _used;
        _used = LogBuffer.Advance(start, count, _buffer.Length);
        return _used < 0 ? -1 : start;
    }

    void Ascii(ReadOnlySpan<char> text)
    {
        int start = Reserve(text.Length);
        if (start >= 0)
            for (int i = 0; i < text.Length; i++)
                _buffer[start + i] = (byte)text[i];
    }

    void Quoted(string text)
    {
        if (text == null) { _used = -1; return; }
        Ascii("\"");
        for (int i = 0; i < text.Length && _used >= 0; i++)
        {
            char c = text[i];
            if (c >= ' ' && c <= '~' && c != '"' && c != '\\')
            {
                int pos = Reserve(1);
                if (pos >= 0) _buffer[pos] = (byte)c;
            }
            else
            {
                // JSON escapes are UTF-16 code units. Preserve pairs and
                // replace an unmatched half so strict decoders accept it.
                if ((char.IsHighSurrogate(c) &&
                    (i + 1 == text.Length || !char.IsLowSurrogate(text[i + 1]))) ||
                    (char.IsLowSurrogate(c) &&
                    (i == 0 || !char.IsHighSurrogate(text[i - 1]))))
                    c = '\uFFFD';
                int pos = Reserve(6);
                if (pos >= 0) LogBuffer.Escape(_buffer.AsSpan(pos, 6), c);
            }
        }
        Ascii("\"");
    }

    // Copies of the same event share the cursor. A stale copy must never
    // append to, or publish, the next event in the same buffer.
    bool Key(long generation, string key)
    {
        if (generation != _generation || _used < 0) return false;
        if (key == "level" || key == "event") { _used = -1; return false; }
        Ascii(",");
        Quoted(key);
        Ascii(":");
        return _used >= 0;
    }

    /// <summary>A synchronous event. Write returns false for a filtered,
    /// superseded, invalid, oversized or already written event.</summary>
    public readonly ref struct LogEvent
    {
        readonly Logger? _log;
        readonly long _generation;

        internal LogEvent(Logger log, long generation)
        {
            _log = log;
            _generation = generation;
        }

        public LogEvent String(string key, string? value)
        {
            if (_log != null && _log.Key(_generation, key))
            {
                if (value == null) _log.Ascii("null");
                else _log.Quoted(value);
            }
            return this;
        }

        public LogEvent Bool(string key, bool value)
        {
            if (_log != null && _log.Key(_generation, key))
                _log.Ascii(value ? "true" : "false");
            return this;
        }

        public LogEvent Int(string key, int value) => Int(key, (long)value);

        public LogEvent Int(string key, long value)
        {
            if (_log != null && _log.Key(_generation, key))
            {
                // Keep integer-only programs independent of the general
                // number formatter, especially on the C64.
                Span<char> digits = stackalloc char[20];
                int start = digits.Length;
                ulong n = value < 0 ? unchecked(0UL - (ulong)value) : (ulong)value;
                do
                {
                    digits[--start] = (char)('0' + (int)(n % 10));
                    n /= 10;
                } while (n != 0);
                if (value < 0) digits[--start] = '-';
                _log.Ascii(digits.Slice(start));
            }
            return this;
        }

        public LogEvent Float(string key, double value)
        {
            if (_log != null && _log.Key(_generation, key))
            {
                Span<char> digits = stackalloc char[32];
                if (double.IsFinite(value) && value.TryFormat(digits, out int length,
                    default, CultureInfo.InvariantCulture))
                    _log.Ascii(digits.Slice(0, length));
                else
                    _log.Ascii("null");
            }
            return this;
        }

        public bool Write()
        {
            if (_log == null || _generation != _log._generation || _log._used < 0)
                return false;
            int end = _log._used;
            _log._used = -1;
            _log._buffer[end] = (byte)'}';
            _log._buffer[end + 1] = (byte)'\n';
            _log._output.Write(_log._buffer, 0, end + 2);
            return true;
        }
    }
}
