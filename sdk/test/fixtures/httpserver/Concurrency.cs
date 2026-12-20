using System;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

static partial class Program
{
    const string Alive = "HTTP/1.1 200 OK\r\nConnection: keep-alive\r\n" +
        "Content-Type: text/plain; charset=utf-8\r\nContent-Length: 2\r\n\r\nok";

    static TcpClient Peer(int port) => new TcpClient("127.0.0.1", port) { ReceiveTimeout = 2500 };

    static async Task IdleConnections()
    {
        using var app = WebApplication.Create();
        app.MaxConcurrentRequests = 1;
        app.MaxIdleConnections = 2;
        Check(Catch.Run(() => app.MaxIdleConnections = -1) is ArgumentOutOfRangeException, "negative idle");
        Check(Catch.Run(() => app.MaxIdleConnections = 4097) is ArgumentOutOfRangeException, "idle cap");
        var entered = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        int calls = 0;
        app.MapGet("/wait", async ctx =>
        {
            entered.SetResult();
            await release.Task;
            return Results.Text("ok");
        });
        app.MapGet("/", () => { calls++; return "ok"; });
        Task running = app.RunAsync(0);
        Check(Catch.Run(() => app.MaxIdleConnections = 3) is InvalidOperationException, "idle frozen");
        await Task.Run(() =>
        {
            using var first = Peer(app.Port);
            using var second = Peer(app.Port);
            using var third = Peer(app.Port);
            var a = first.GetStream();
            var b = second.GetStream();
            var c = third.GetStream();
            a.Write("GET / HTTP/1.1\r\nHost: a\r\n\r\n"u8);
            Expect(a, Alive);
            b.Write("GET / HTTP/1.1\r\nHost: b\r\n\r\n"u8);
            Expect(b, Alive);
            c.Write("GET /wait HTTP/1.1\r\nHost: c\r\n\r\n"u8);
            entered.Task.Wait();
            // The old connection has new bytes, but no permit yet.
            b.Write("GET / HTTP/1.1\r\nHost: b\r\n\r\n"u8);
            Task.Delay(20).Wait();
            Check(calls == 2, "active request limit");
            release.SetResult();
            Expect(c, Alive);
            Expect(b, Alive);
            Check(calls == 3, "queued request resumed");
            Check(a.ReadByte() == -1 && a.Error == SocketError.Success, "oldest idle evicted");
            c.Write("GET / HTTP/1.1\r\nHost: c\r\n\r\n"u8);
            Expect(c, Alive);
            app.Stop();
            Check(b.ReadByte() == -1 && b.Error == SocketError.Success, "idle shutdown");
        });
        await running;

        using var single = WebApplication.Create();
        single.MaxIdleConnections = 0;
        single.MapGet("/", () => "ok");
        running = single.RunAsync(0);
        await Task.Run(() =>
        {
            using var peer = Peer(single.Port);
            var wire = peer.GetStream();
            wire.Write("GET / HTTP/1.1\r\nHost: example\r\n\r\n"u8);
            Expect(wire, "HTTP/1.1 200 OK\r\nConnection: close\r\n" +
                "Content-Type: text/plain; charset=utf-8\r\nContent-Length: 2\r\n\r\nok");
            Check(wire.ReadByte() == -1 && wire.Error == SocketError.Success, "reuse disabled");
        });
        single.Stop();
        await running;
    }

    static async Task RequestAborts()
    {
        using var app = WebApplication.Create();
        app.MaxConcurrentRequests = 1;
        app.StreamRequestBodies = true;
        var entered = new FiberChannel<bool>(1);
        int canceled = 0;
        // The handler reuses this delegate across requests. Allocate it
        // with the application, outside the first request's scope.
        Action countCancel = () => canceled++;
        app.Use(async (ctx, next) =>
        {
            var token = ctx.RequestAborted;
            Check(token.CanBeCanceled && token == ctx.RequestAborted, "stable request token");
            await next(ctx);
        });
        app.MapGet("/wait", async ctx =>
        {
            var token = ctx.RequestAborted;
            token.Register(countCancel);
            entered.Send(true);
            await Task.Delay(5000, token);
            return Results.Text("late");
        });
        app.MapPost("/echo", async ctx =>
        {
            entered.Send(true);
            string value = ctx.Request.ReadAsString();
            await Task.Delay(15, ctx.RequestAborted);
            return Results.Text(value);
        });
        app.MapGet("/", ctx => ctx.RequestAborted.IsCancellationRequested ? "bad" : "ok");
        app.MapGet("/fail", ctx => Results.Text(Fail()));
        var running = app.RunAsync(0);
        await Task.Run(() =>
        {
            using (var peer = Peer(app.Port))
            {
                var wire = peer.GetStream();
                wire.Write("GET /wait HTTP/1.1\r\nHost: a\r\n\r\n"u8);
                entered.Receive(out _);
                wire.Write("GET / HTTP/1.1\r\nHost: a\r\n\r\n"u8);
                Task.Delay(15).Wait();
                Check(canceled == 0, "pipelining is not cancellation");
            }
            using (var peer = Peer(app.Port))
            {
                var wire = peer.GetStream();
                wire.Write("GET / HTTP/1.1\r\nHost: a\r\n\r\n"u8);
                Expect(wire, Alive);
                Check(canceled == 1, "disconnect releases active permit");
                // The watch must not compete with the body reader or lose
                // a pipelined request when the handler returns.
                wire.Write("POST /echo HTTP/1.1\r\nHost: a\r\nContent-Length: 2\r\n\r\n"u8);
                entered.Receive(out _);
                wire.Write("okGET / HTTP/1.1\r\nHost: a\r\n\r\n"u8);
                Expect(wire, Alive + Alive);
                wire.Write("POST /echo HTTP/1.1\r\nHost: a\r\nTransfer-Encoding: chunked\r\n\r\n"u8);
                entered.Receive(out _);
                wire.Write("2\r\nok\r\n0\r\n\r\n"u8);
                Task.Delay(5).Wait();
                wire.Write("GET / HTTP/1.1\r\nHost: a\r\n\r\n"u8);
                Expect(wire, Alive + Alive);
                wire.Write("GET /fail HTTP/1.1\r\nHost: a\r\n\r\n"u8);
                Expect(wire, "HTTP/1.1 500 Internal Server Error\r\n");
            }
            using (var peer = Peer(app.Port))
            {
                var wire = peer.GetStream();
                wire.Write("GET /wait HTTP/1.1\r\nHost: a\r\n\r\n"u8);
                entered.Receive(out _);
                using var queued = Peer(app.Port);
                queued.GetStream().Write("GET / HTTP/1.1\r\nHost: a\r\n\r\n"u8);
                Task.Delay(10).Wait();
                app.Stop();
                Check(wire.ReadByte() == -1 && wire.Error == SocketError.Success, "stop without 500");
            }
        });
        await running;
        Check(canceled == 2, "Stop cancels once");
    }
}
