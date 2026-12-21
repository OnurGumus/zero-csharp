using System;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Microsoft.AspNetCore.Http;

public sealed partial class HttpContext
{
    CancellationTokenSource _aborted, _done;
    Task _watch;
    bool _disconnected, _upgraded;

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
            connection.CancelStream?.Invoke();
            return;
        }
        if (_upgraded || _watch is { IsCompleted: false }) return;
        using var home = Response.Home.Enter();
        _done ??= new CancellationTokenSource();
        _watch = WatchDisconnect(connection, _done.Token);
    }

    // An idle handler may never write again. Preserve pipelined data in
    // the HTTP pipe, capped at the header limit.
    async Task WatchDisconnect(Http11.Connection connection, CancellationToken done)
    {
        var input = connection.Input;
        var socket = connection.Stream.Socket;
        var upload = Request.Body as Http11.RequestBody;
        var peeked = new byte[1];
        while (!done.IsCancellationRequested)
        {
            // The handler can start reading its upload at any time, so never
            // wait with a receive in the pipe before the upload is complete.
            bool uploading = upload is { Finished: false };
            var space = uploading ? default : input.ReserveReadAhead(Http11.MaxHeaders);
            var read = space.IsEmpty
                ? socket.ReceiveAsync(peeked, SocketFlags.Peek, done).AsTask()
                : socket.ReceiveAsync(space, done).AsTask();
            bool waited = !read.IsCompleted;
            await ((Task)read).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            int count = read.IsCompletedSuccessfully ? read.Result : 0;
            // A successful receive can race the end of the handler.
            if (!space.IsEmpty) input.CommitReadAhead(count);
            if (done.IsCancellationRequested) return;
            if (count == 0)
            {
                Disconnected();
                connection.CancelStream?.Invoke();
                return;
            }
            if (uploading)
            {
                // A read in progress takes these bytes, then starts a new watch.
                if (upload.Reading) return;
                // It may have taken them during the wait. Look again.
                if (waited || upload.Finished) continue;
                // Nobody is reading, and the bytes are here: this can't wait.
                // An upload nobody reads is no reason to end a feed, so at the
                // limit stop until the next read makes room. (The next event's
                // write also notices a client that has gone.)
                space = input.ReserveReadAhead(Http11.MaxHeaders);
                if (space.IsEmpty) return;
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

    internal void EndWatch(bool upgrade = false)
    {
        _upgraded = upgrade;
        if (_done != null)
        {
            _done.Cancel();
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
