using System;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace Microsoft.AspNetCore.Http;

public sealed partial class HttpContext
{
    CancellationTokenSource _aborted, _done;
    Task _watch;
    bool _disconnected, _upgraded, _parked;
    Channel<bool> _wake;

    /// <summary>Canceled when the client disconnects or the server stops.
    /// Complete all work using this token before the handler returns.</summary>
    public CancellationToken RequestAborted
    {
        get
        {
            if (_aborted == null)
            {
                using var home = Response.Home.Enter();
                _aborted = new CancellationTokenSource();
                ObserveDisconnect();
            }
            return _aborted.Token;
        }
    }

    internal bool Aborted => _aborted?.IsCancellationRequested == true;

    internal void Disconnected()
    {
        _disconnected = true;
        _aborted?.Cancel();
        Response.Connection.CancelStream?.Invoke();
    }

    // The first user can be middleware, an endpoint or an SSE result.
    // Each request has at most one pending socket receive. A helper may
    // ask for the token inside a shorter-lived allocation scope.
    internal void ObserveDisconnect()
    {
        var connection = Response.Connection;
        connection.Observed = this;
        if (_disconnected || connection.Stopping || connection.Stream.Error != SocketError.Success)
        {
            Disconnected();
            return;
        }
        if (_upgraded || _watch is { IsCompleted: false }) return;
        using var home = Response.Home.Enter();
        _done ??= new CancellationTokenSource();
        if (Request.Body is Http11.RequestBody { Finished: false }) _wake ??= Channel.CreateBounded<bool>(1);
        _watch = WatchDisconnect(connection, _done.Token);
    }

    // An idle handler may never write again. Preserve pipelined data in
    // the HTTP pipe, capped at the header limit.
    async Task WatchDisconnect(Http11.Connection connection, CancellationToken done)
    {
        var input = connection.Input;
        var socket = connection.Stream.Socket;
        var upload = Request.Body as Http11.RequestBody;
        var buffer = new byte[1024];
        while (!done.IsCancellationRequested)
        {
            // After a failed read nobody can use the rest of the upload.
            bool dropping = connection.ReadFailed;
            bool uploading = !dropping && upload is { Finished: false };
            // A read in progress notices the client leaving by itself. At
            // the limit only a read makes room, so wait for one there too.
            if (uploading && (upload.Reading || input.Buffered >= Http11.MaxHeaders))
            {
                _parked = true;
                await _wake.Reader.ReadAsync();
                continue;
            }
            // The handler can start reading its upload at any time, so never
            // wait with a receive in the pipe before the upload is complete.
            var space = dropping ? buffer : uploading ? default : input.ReserveReadAhead(Http11.MaxHeaders);
            var receive = space.IsEmpty
                ? socket.ReceiveAsync(buffer.AsMemory(0, 1), SocketFlags.Peek, done)
                : socket.ReceiveAsync(space, done);
            bool waited = !receive.IsCompleted;
            int count;
            if (receive.IsCompletedSuccessfully) count = receive.Result;
            else
            {
                var read = receive.AsTask();
                await ((Task)read).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                count = read.IsCompletedSuccessfully ? read.Result : 0;
            }
            // A successful receive can race the end of the handler.
            if (!dropping && !space.IsEmpty) input.CommitReadAhead(count);
            if (done.IsCancellationRequested) return;
            if (count == 0)
            {
                Disconnected();
                return;
            }
            if (dropping)
            {
                // Data that is always there must not keep others waiting.
                if (!waited) await Task.Yield();
            }
            else if (uploading)
            {
                // A read may have started, or taken the bytes, meanwhile.
                if (waited) continue;
                // Nobody is reading, and the bytes are here: this can't wait.
                space = input.ReserveReadAhead(Http11.MaxHeaders);
                input.CommitReadAhead(socket.Receive(space.Span, SocketFlags.None, out _));
            }
            else if (space.IsEmpty)
            {
                // A full pipeline can end an SSE feed, but is not a disconnect.
                connection.CancelStream?.Invoke();
                return;
            }
        }
    }

    // After each read of the upload. Wait for half the pipe to be free, so
    // a handler that reads byte by byte doesn't wake the watch every time.
    internal void BodyRead()
    {
        var connection = Response.Connection;
        if (_parked && (connection.ReadFailed || Request.Body is Http11.RequestBody { Finished: true } ||
            connection.Input.Buffered <= Http11.MaxHeaders / 2)) Wake();
    }

    void Wake()
    {
        if (!_parked) return;
        _parked = false;
        _wake.Writer.TryWrite(true);
    }

    internal void EndWatch(bool upgrade = false)
    {
        _upgraded = upgrade;
        if (_done != null)
        {
            _done.Cancel();
            Wake();
            _watch.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing).GetAwaiter().GetResult();
            _done.Dispose();
            _done = null;
        }
        // The WebSocket reports aborts through the connection, even
        // before the handler first asks for its cancellation token.
        Response.Connection.Observed = upgrade ? this : null;
        if (!upgrade) _aborted?.Dispose();
    }
}
