using System;
using System.Collections.Generic;
using System.IO;
using System.Net.ServerSentEvents;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Microsoft.AspNetCore.Http;

public static partial class Results
{
    /// <summary>Flush each string as a UTF-8 server-sent event.</summary>
    public static IResult ServerSentEvents(IAsyncEnumerable<string> values, string eventType = null)
    {
        ArgumentNullException.ThrowIfNull(values);
        SseItem<string>.CheckField(eventType);
        return new TextEvents(values, eventType);
    }

    /// <summary>Stream named text events with optional IDs and retry delays.</summary>
    public static IResult ServerSentEvents(IAsyncEnumerable<SseItem<string>> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return new ItemEvents(values);
    }

    sealed class TextEvents(IAsyncEnumerable<string> values, string type) : Events<string>(values)
    {
        protected override SseItem<string> Item(string value) => new(value, type);
    }

    sealed class ItemEvents(IAsyncEnumerable<SseItem<string>> values) : Events<SseItem<string>>(values)
    {
        protected override SseItem<string> Item(SseItem<string> value) => value;
    }

    abstract class Events<T>(IAsyncEnumerable<T> values) : IStreamingResult
    {
        public int StatusCode => 200;
        public string ContentType => "text/event-stream";
        public byte[] Content => throw new InvalidOperationException("Event streams have no buffered body.");
        protected abstract SseItem<string> Item(T value);

        public void Execute(HttpContext context)
        {
            var response = context.Response;
            response.StatusCode = StatusCode;
            response.ContentType = ContentType;
            response.Headers["Cache-Control"] = "no-cache,no-store";
            response.Headers["Pragma"] = "no-cache";
            response.Headers["Content-Encoding"] = "identity";
            var stream = response.StartStream();
            var connection = response.Connection;
            if (context.Request.Method == "HEAD" || connection.Stopping) return;

            // A result can serve several requests. Keep the enumerator,
            // cancellation and disconnect watch local to this request.
            var stop = new CancellationTokenSource();
            var done = new CancellationTokenSource();
            bool writing = false;
            connection.CancelStream = () =>
            {
                // A peer that stopped reading can also block a write. An
                // idle stream can instead finish with the normal zero chunk.
                if (writing) connection.Stream.Socket.Close();
                stop.Cancel();
            };
            var watch = WatchDisconnect(connection, stop, done.Token);
            IAsyncEnumerator<T> items = null;
            Exception error = Catch.Run(() =>
            {
                items = values.GetAsyncEnumerator(stop.Token);
                var writer = new EventWriter(stream, stackalloc byte[4096]);
                while (!stop.IsCancellationRequested && items.MoveNextAsync().Result)
                {
                    if (stop.IsCancellationRequested) break;
                    writing = true;
                    writer.Write(Item(items.Current));
                    writing = false;
                }
            });
            // A throw skips finally in zero mode. Join the pending socket
            // operation before the request scope or HTTP connection is reused.
            done.Cancel();
            watch.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing).GetAwaiter().GetResult();
            done.Dispose();
            connection.CancelStream = null;
            bool canceled = stop.IsCancellationRequested;
            if (error != null) stop.Cancel();
            if (items != null) items.DisposeAsync().GetAwaiter().GetResult();
            stop.Dispose();
            if (error != null && !(canceled && error is OperationCanceledException)) throw error;
        }
    }

    // An idle source may never produce another write to reveal a lost peer.
    // A peek would keep returning the first pipelined byte. Save arrivals
    // in the connection's HTTP pipe and wait for more data or EOF. If the
    // next request exceeds the header budget, finish the stream so the
    // normal request parser can take over without unbounded buffering.
    static async Task WatchDisconnect(Http11.Connection connection, CancellationTokenSource stop, CancellationToken done)
    {
        var input = connection.Input;
        var socket = connection.Stream.Socket;
        while (!done.IsCancellationRequested)
        {
            var space = input.ReserveReadAhead(Http11.MaxHeaders);
            var read = space.IsEmpty
                ? socket.ReceiveAsync(new byte[1], SocketFlags.Peek, done).AsTask()
                : socket.ReceiveAsync(space, done).AsTask();
            await ((Task)read).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            int count = read.IsCompletedSuccessfully ? read.Result : 0;
            // A successful receive can race completion of the event source.
            if (!space.IsEmpty) input.CommitReadAhead(count);
            if (count == 0 || space.IsEmpty)
            {
                if (!done.IsCancellationRequested) stop.Cancel();
                return;
            }
        }
    }

    // The HTTP response stream handles chunk boundaries. Never accumulate a
    // formatted copy of an event in the long-lived request arena.
    ref struct EventWriter(Stream stream, Span<byte> buffer)
    {
        readonly Span<byte> _buffer = buffer;
        int _used;

        void Flush()
        {
            if (_used != 0) stream.Write(_buffer.Slice(0, _used));
            _used = 0;
        }

        void Bytes(scoped ReadOnlySpan<byte> bytes)
        {
            if (_buffer.Length - _used < bytes.Length) Flush();
            bytes.CopyTo(_buffer.Slice(_used));
            _used += bytes.Length;
        }

        void Text(ReadOnlySpan<char> text)
        {
            while (!text.IsEmpty)
            {
                if (_buffer.Length - _used < 6) Flush();
                int room = _buffer.Length - _used;
                int fit = room / 3;
                bool split = text.Length > fit && char.IsHighSurrogate(text[fit - 1]);
                int n = EventStreamBounds.TextCount(text.Length, room, split);
                _used += Encoding.UTF8.GetBytes(text.Slice(0, n), _buffer.Slice(_used));
                text = text.Slice(n);
            }
        }

        internal void Write(SseItem<string> item)
        {
            if (item.Type != null)
            {
                Bytes("event: "u8);
                Text(item.Type.AsSpan());
                Bytes("\n"u8);
            }
            var data = (item.Data ?? "").AsSpan();
            while (true)
            {
                int i = 0;
                while (i < data.Length && data[i] != '\r' && data[i] != '\n') i++;
                Bytes("data: "u8);
                Text(data.Slice(0, i));
                Bytes("\n"u8);
                if (i == data.Length) break;
                bool crlf = data[i] == '\r' && i + 1 < data.Length && data[i + 1] == '\n';
                data = data.Slice(EventStreamBounds.AfterBreak(i, data.Length, crlf));
            }
            if (item.EventId != null)
            {
                Bytes("id: "u8);
                Text(item.EventId.AsSpan());
                Bytes("\n"u8);
            }
            if (item.ReconnectionInterval is TimeSpan delay)
            {
                Bytes("retry: "u8);
                long ms = delay.Ticks / TimeSpan.TicksPerMillisecond;
                Span<byte> digits = stackalloc byte[20];
                int start = digits.Length;
                do
                {
                    digits[--start] = (byte)('0' + ms % 10);
                    ms /= 10;
                } while (ms != 0);
                Bytes(digits.Slice(start));
                Bytes("\n"u8);
            }
            Bytes("\n"u8);
            Flush();
        }
    }
}
