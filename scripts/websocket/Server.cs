using System;
using System.Net.WebSockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

using var app = WebApplication.Create();
app.MaxConcurrentRequests = int.Parse(args[0]);
app.IoTimeoutMilliseconds = 60000;
app.MapGet("/ws", async ctx =>
{
    if (!ctx.WebSockets.IsWebSocketRequest) return Results.BadRequest();
    using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
    byte[] buffer = new byte[4096];
    while (true)
    {
        var part = await socket.ReceiveAsync(buffer);
        if (part.MessageType == WebSocketMessageType.Close) break;
        await socket.SendAsync(buffer.AsMemory(0, part.Count), part.MessageType, part.EndOfMessage);
    }
    return Results.Ok();
});
var running = app.RunAsync(0);
Console.WriteLine(app.Port);
running.Wait();
