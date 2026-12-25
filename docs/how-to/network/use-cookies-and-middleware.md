---
title: Use cookies and middleware
index: 2
---

# Use cookies and middleware

This page adds two things to the server from [Serve an HTTP API](serve-http.html). A **cookie** lets
you remember something about a visitor, such as a chosen color theme. **Middleware** is code that
runs around every request, for example to write a log or to add a header.

You need `ZeroCSharp.HttpServer` 0.26.0 or later. The examples go between
`WebApplication.Create()` and `app.Run(...)`, because the server doesn't accept changes after it has
started.

<a id="cookies"></a>

## Remember a value in a cookie

A cookie is a small text that the server gives to the browser. The browser sends it back with every
later request to the same site. This server stores a theme and reads it again:

```csharp no-sample
app.MapPost("/theme", ctx =>
{
    var options = new CookieOptions
    {
        HttpOnly = true, SameSite = SameSiteMode.Lax
    };
    ctx.Response.Cookies.Append("theme", "dark", options);
    return Results.NoContent();
});
app.MapGet("/theme", ctx => ctx.Request.Cookies["theme"] ?? "light");
```

`Append` adds this header to the answer:

```text
Set-Cookie: theme=dark; path=/; samesite=lax; httponly
```

`ctx.Request.Cookies["theme"]` reads the value from a later request. It is `null` if the browser
sent no such cookie, so the example uses `"light"` in that case. Always handle the `null`: in SDK
0.27.0 and older, a handler that returns it as text ends the whole server program.

The two options protect the visitor. `HttpOnly` hides the cookie from JavaScript in the page.
`SameSite` says whether other sites may cause the browser to send it: `Lax` and `Strict` are for
cookies that only your own site uses.

To delete a cookie, call `ctx.Response.Cookies.Delete` with the same name and the same options.

Three rules:

- **Set cookies before you send any part of the answer.** This matters when a handler
  [streams its answer](stream-http-bodies.html), sends [events](send-server-sent-events.html) or
  accepts a [WebSocket](use-websockets.html).
- **Don't trust a cookie's value.** The user can change it. To know who somebody is, use the
  [sign-in cookies](protect-routes.html), which hold a random number that can't be guessed.
- **Give the cookie a time to live** with `MaxAge` or `Expires`, if it should still be there after
  the browser is closed.

## Run code around every request

Middleware is a function that gets each request before its handler does. It receives the
`HttpContext` and `next`, a function that continues with the rest. This one writes a line for each
request:

```csharp no-sample
app.Use(async (ctx, next) =>
{
    await next(ctx);
    Console.WriteLine($"{ctx.Request.Method} {ctx.Request.Path}"
        + $" {ctx.Response.StatusCode}");
});
```

```text
GET / 200
POST /theme 204
GET /none 404
```

Middleware doesn't leak. What it creates belongs to the request, and the server frees it after the answer, like the objects of
a handler. So copy what you want to keep, as in [Keep data between requests](serve-http.html#keep-data-between-requests).

The code before `next` runs before the handler, and the code after it runs after the handler. If you
add several, the first one is on the outside:

```text
 request  ->  first  ->  second  ->  handler
 answer   <-  first  <-  second  <-
```

Paths without a route go through middleware too, as `GET /none` in the output shows.

After `next`, the answer may already be on its way to the client. So set headers before you call
`next`.

If the handler throws, the exception passes through your middleware on its way to the server, which answers with
status 500. Code after `next` is skipped then, as after any other throw. Put what must always happen in a `finally`:

```csharp no-sample
app.Use(async (ctx, next) =>
{
    try { await next(ctx); }
    finally { Console.WriteLine($"finished {ctx.Request.Path}"); }
});
```

The handler needs an SDK newer than 0.27.0. In older ones, [`catch` and `finally` never run](../errors/without-catch-blocks.html).

A `catch` there gets the exception too. Use `throw;` at its end if the server should still answer with 500.

### Answer without calling the handler

If you don't call `next`, the handler doesn't run. Set the status, write a text if you like, and
return:

```csharp no-sample
app.Use(async (ctx, next) =>
{
    if (ctx.Request.Path == "/closed")
    {
        ctx.Response.StatusCode = 503;
        await ctx.Response.WriteAsync("closed");
        return;
    }
    await next(ctx);
});
```

Call `next` at most once.

### Give information to middleware

Sometimes middleware needs to know something about the route, for example that it is for internal
use. Attach an object of your own to the route, and look for it in the middleware:

```csharp no-sample
app.MapGet("/debug", () => "details")
    .WithMetadata(new InternalRoute());

app.Use((ctx, next) =>
{
    var route = ctx.GetEndpoint();
    if (route?.Metadata.GetMetadata<InternalRoute>() != null)
        ctx.Response.Headers["X-Internal"] = "yes";
    return next(ctx);
});

sealed class InternalRoute { }
```

The server chooses the route before it runs the middleware. For a path without a route,
`GetEndpoint()` returns `null`.

## Set a cookie for a page inside another site

Suppose your page is shown inside other sites, in an `iframe`, and should remember a different theme
for each of them. Browsers call this a *partitioned* cookie (its other name is CHIPS). The browser
keeps a separate copy for every surrounding site:

<!-- sample: sdk/test/fixtures/httpserver/Cookies.cs cookie -->
```csharp no-check reason="Built by the http_server SDK test with the NuGet packages"
app.Use((ctx, next) =>
{
    ctx.Response.Headers["X-Example"] = "theme";
    return next(ctx);
});
app.MapPost("/theme", ctx =>
{
    var options = new CookieOptions
    {
        Secure = true, HttpOnly = true,
        SameSite = SameSiteMode.None, Partitioned = true
    };
    ctx.Response.Cookies.Append("__Host-theme", "dark", options);
    return Results.NoContent();
});
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/httpserverfs/Program.fs cookie -->
```fsharp no-check reason="Built by the http_server SDK test with the NuGet packages"
app.Use(fun (ctx: HttpContext) (next: RequestDelegate) ->
    ctx.Response.Headers.["X-Example"] <- "theme"
    next.Invoke(ctx))
|> ignore
app.MapPost("/theme", fun (ctx: HttpContext) ->
    let options = CookieOptions(Secure = true, HttpOnly = true,
                                SameSite = SameSiteMode.None,
                                Partitioned = true)
    ctx.Response.Cookies.Append("__Host-theme", "dark", options)
    Results.NoContent())
|> ignore
```

A cookie that is sent from inside another site needs `SameSite = None`. Browsers accept that only
together with `Secure`, which means that the cookie travels only over HTTPS. The server itself
doesn't speak HTTPS, so put it behind a reverse proxy that does.

`Append` checks the combination and throws an `ArgumentException` if it breaks one of these rules:

| Cookie | What it needs |
|---|---|
| `SameSite = None` | `Secure` |
| `Partitioned = true` | `Secure` |
| a name that starts with `__Secure-` | `Secure` |
| a name that starts with `__Host-` | `Secure`, the path `/` (the default) and no domain |
| a name that starts with `__Http-` or `__Host-Http-` | `Secure` and `HttpOnly` |

Browsers check these prefixes too. A cookie named `__Host-...` can only have been
set by exactly this host, over HTTPS.

See also: [Protect routes](protect-routes.html), and [Keep cookies across
requests](configure-httpclient.html#keep-cookies) for the client side.
