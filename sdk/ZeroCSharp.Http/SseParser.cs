using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace System.Net.ServerSentEvents;

/// <summary>Decode one event's joined UTF-8 data before the buffer is reused.</summary>
public delegate T SseItemParser<T>(string eventType, ReadOnlySpan<byte> data);

public static class SseParser
{
    public const string EventTypeDefault = "message";
    static readonly SseItemParser<string> s_text = static (_, bytes) => Encoding.UTF8.GetString(bytes);

    public static SseParser<string> Create(Stream sseStream) => Create(sseStream, s_text);

    public static SseParser<T> Create<T>(Stream sseStream, SseItemParser<T> itemParser) =>
        new(sseStream, itemParser);
}

/// <summary>Read text events from an HTTP response. The caller
/// owns the response and must keep it open until the last read. Use one reader
/// per response, with HttpCompletionOption.ResponseHeadersRead.</summary>
public sealed class SseReader
{
    readonly SseParser<string>.Cursor _events;

    public SseReader(HttpResponseMessage response)
    {
        ArgumentNullException.ThrowIfNull(response);
        var parser = SseParser.Create(response.EnsureSuccessStatusCode().Content.ReadAsStream());
        _events = new SseParser<string>.Cursor(parser, default, default);
    }

    /// <summary>Read one complete event, or return an item with null Data
    /// at end of stream. An empty data line gives an empty string. The reader
    /// keeps the reusable byte buffers, never the returned strings.</summary>
    public SseItem<string> Read() => _events.MoveNext() ? _events.TakeCurrent() : default;

    /// <summary>Read one event with cancellation. Finish the read before
    /// starting another or disposing the response.</summary>
    public async ValueTask<SseItem<string>> ReadAsync(CancellationToken cancellationToken = default) =>
        await _events.MoveNextAsync(cancellationToken) ? _events.TakeCurrent() : default;

    /// <summary>The last retry delay specified by the server, or a negative
    /// interval if it has not specified one.</summary>
    public TimeSpan ReconnectionInterval => _events.ReconnectionInterval;
}

/// <summary>Read one event stream once. The caller owns the stream and
/// decides whether to reconnect using LastEventId and ReconnectionInterval.</summary>
public sealed class SseParser<T>
{
    readonly Stream _stream;
    readonly SseItemParser<T> _parse;
    readonly Field _id = new();
    bool _started;

    internal SseParser(Stream sseStream, SseItemParser<T> itemParser)
    {
        _stream = sseStream ?? throw new ArgumentNullException(nameof(sseStream));
        _parse = itemParser ?? throw new ArgumentNullException(nameof(itemParser));
    }

    public string LastEventId => _id.Text();
    public TimeSpan ReconnectionInterval { get; private set; } = Timeout.InfiniteTimeSpan;

    public IEnumerable<SseItem<T>> Enumerate() => new Events(this, default);
    public IAsyncEnumerable<SseItem<T>> EnumerateAsync(CancellationToken cancellationToken = default) =>
        new Events(this, cancellationToken);

    sealed class Events(SseParser<T> parser, CancellationToken stop)
        : IEnumerable<SseItem<T>>, IAsyncEnumerable<SseItem<T>>
    {
        public IEnumerator<SseItem<T>> GetEnumerator() => new Cursor(parser, stop, default);
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        public IAsyncEnumerator<SseItem<T>> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
            new Cursor(parser, stop, cancellationToken);
    }

    // Reuse the high-water buffers even if each MoveNext runs in a fresh
    // object scope. Only the returned item's strings belong to that scope.
    sealed class Field
    {
        readonly CollectionHome _home = CollectionHome.Here();
        byte[] _bytes = Array.Empty<byte>();
        int _used;

        internal ReadOnlySpan<byte> Bytes => _bytes.AsSpan(0, _used);
        internal string Text() => Encoding.UTF8.GetString(Bytes);
        internal void Clear() => _used = 0;

        internal void Append(ReadOnlySpan<byte> part)
        {
            int next = EventParserBounds.AppendSize(_used, part.Length);
            if (next < 0) throw new IOException("SSE line or data exceeds 16 MiB.");
            if (next > _bytes.Length)
            {
                using var home = _home.Enter();
                var larger = new byte[Math.Max(128, Math.Max(next, _bytes.Length * 2))];
                Bytes.CopyTo(larger);
                _bytes = larger;
            }
            part.CopyTo(_bytes.AsSpan(_used));
            _used = next;
        }
    }

    internal sealed class Cursor : IEnumerator<SseItem<T>>, IAsyncEnumerator<SseItem<T>>
    {
        readonly SseParser<T> _parser;
        readonly CancellationTokenSource _linked;
        readonly CancellationToken _token;
        readonly byte[] _input = new byte[4096];
        readonly Field _line = new(), _data = new(), _type = new();
        int _offset, _length;
        bool _first = true, _skipLf, _done, _hasData, _hasId, _hasType;
        TimeSpan? _retry;

        internal Cursor(SseParser<T> parser, CancellationToken first, CancellationToken second)
        {
            if (parser._started) throw new InvalidOperationException("An SSE stream can only be enumerated once.");
            parser._started = true;
            _parser = parser;
            if (first.CanBeCanceled && second.CanBeCanceled && first != second)
            {
                _linked = CancellationTokenSource.CreateLinkedTokenSource(first, second);
                _token = _linked.Token;
            }
            else _token = first.CanBeCanceled ? first : second;
        }

        public SseItem<T> Current { get; private set; }
        object IEnumerator.Current => Current;
        public void Reset() => throw new NotSupportedException();
        public void Dispose()
        {
            _done = true;
            _linked?.Dispose();
            Current = default;
        }
        public ValueTask DisposeAsync() { Dispose(); return default; }

        // Unlike IEnumerator.Current, the result belongs to this call alone.
        // Drop every string reference before the caller can close its scope.
        internal SseItem<T> TakeCurrent()
        {
            var item = Current;
            Current = default;
            return item;
        }

        public bool MoveNext()
        {
            while (!_done)
            {
                if (Scan()) return true;
                _length = _parser._stream.Read(_input, 0, _input.Length);
                _done = _length == 0;
            }
            return false;
        }

        internal TimeSpan ReconnectionInterval => _parser.ReconnectionInterval;

        public ValueTask<bool> MoveNextAsync() => MoveNextAsync(_token);

        internal async ValueTask<bool> MoveNextAsync(CancellationToken token)
        {
            while (!_done)
            {
                token.ThrowIfCancellationRequested();
                if (Scan()) return true;
                _length = await _parser._stream.ReadAsync(_input.AsMemory(), token);
                _done = _length == 0;
            }
            return false;
        }

        // End a line immediately on CR. Waiting for a possible LF here
        // would stall a live sender using CR alone as its delimiter.
        bool Scan()
        {
            Current = default;
            while (_offset < _length)
            {
                if (_skipLf)
                {
                    _skipLf = false;
                    if (_input[_offset] == '\n') { _offset++; continue; }
                }
                int start = _offset;
                while (_offset < _length && _input[_offset] != '\r' && _input[_offset] != '\n') _offset++;
                _line.Append(_input.AsSpan(start, _offset - start));
                if (_offset == _length) break;
                _skipLf = _input[_offset++] == '\r';
                var line = _line.Bytes;
                if (_first && line.StartsWith("\uFEFF"u8)) line = line.Slice(3);
                _first = false;
                bool ready = Process(line);
                _line.Clear();
                if (ready) return true;
            }
            _offset = 0;
            return false;
        }

        bool Process(ReadOnlySpan<byte> line)
        {
            if (line.IsEmpty)
            {
                if (!_hasData) return false;
                string type = _hasType ? _type.Text() : SseParser.EventTypeDefault;
                Current = new SseItem<T>(_parser._parse(type, _data.Bytes), type)
                {
                    EventId = _hasId ? _parser.LastEventId : null,
                    ReconnectionInterval = _retry
                };
                _hasData = _hasType = _hasId = false;
                _data.Clear();
                _retry = null;
                return true;
            }
            int colon = line.IndexOf((byte)':');
            if (colon == 0) return false;
            var name = colon < 0 ? line : line.Slice(0, colon);
            var value = colon < 0 ? default : line.Slice(colon + 1);
            if (!value.IsEmpty && value[0] == ' ') value = value.Slice(1);
            if (name.SequenceEqual("data"u8))
            {
                if (_hasData) _data.Append("\n"u8);
                _data.Append(value);
                _hasData = true;
            }
            else if (name.SequenceEqual("event"u8))
            {
                _type.Clear();
                _type.Append(value);
                _hasType = true;
            }
            else if (name.SequenceEqual("id"u8) && value.IndexOf((byte)0) < 0)
            {
                _parser._id.Clear();
                _parser._id.Append(value);
                _hasId = true;
            }
            else if (name.SequenceEqual("retry"u8) && !value.IsEmpty)
            {
                long ms = 0;
                foreach (byte c in value)
                {
                    int digit = c - '0';
                    if ((uint)digit >= 10) return false;
                    ms = EventParserBounds.RetryDigit(ms, digit);
                    if (ms < 0) return false;
                }
                _retry = _parser.ReconnectionInterval = ms == EventParserBounds.MaxMilliseconds
                    ? TimeSpan.MaxValue : TimeSpan.FromTicks(ms * 10000);
            }
            return false;
        }
    }
}
