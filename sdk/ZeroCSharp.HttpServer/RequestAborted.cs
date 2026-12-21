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

    bool UploadReaderActive => Response.Connection.CancelStream == null &&
        Request.Body is Http11.RequestBody { Finished: false };

    // An idle handler may never write again. Preserve pipelined data in
    // the HTTP pipe, capped at the header limit. While the upload reader
    // owns the pipe, only peek. Resume read-ahead when the upload is
    // complete or the handler hands the connection to an SSE result.
    async Task WatchDisconnect(Http11.Connection connection, CancellationToken done)
    {
        var input = connection.Input;
        var socket = connection.Stream.Socket;
        while (!done.IsCancellationRequested)
        {
            bool uploading = UploadReaderActive;
            var space = uploading ? default : input.ReserveReadAhead(Http11.MaxHeaders);
            var read = space.IsEmpty
                ? socket.ReceiveAsync(new byte[1], SocketFlags.Peek, done).AsTask()
                : socket.ReceiveAsync(space, done).AsTask();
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
                // SSE may have started while the peek was pending. In that
                // case consume the peeked data on the next iteration.
                if (UploadReaderActive) return;
                continue;
            }
            if (space.IsEmpty)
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
