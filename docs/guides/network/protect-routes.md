---
title: Use cookies, middleware and sign-in
index: 2
---

# Use cookies, middleware and sign-in

A web server often has to remember who is asking. This page starts with
[cookies](#use-cookies-and-middleware), small values that the browser sends back with each request, and with
middleware, code that runs around every request. Then it uses both to
[sign users in](#sign-users-in-and-protect-routes) and decide who may use which route.

The classes have ASP.NET Core's names. If you don't have a server yet, start with
[Serve an HTTP API](serve-http.html).

## Use cookies and middleware

This part adds two things to the server from [Serve an HTTP API](serve-http.html). A **cookie** lets
you remember something about a visitor, such as a chosen color theme. **Middleware** is code that
runs around every request, for example to write a log or to add a header.

You need `ZeroCSharp.HttpServer` 0.26.0 or later. The examples go between
`WebApplication.Create()` and `app.Run(...)`, because the server doesn't accept changes after it has
started.

<a id="cookies"></a>

### Remember a value in a cookie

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
  [streams its answer](stream-http-bodies.html#stream-uploads-and-responses), sends [events](stream-http-bodies.html#send-server-sent-events) or
  accepts a [WebSocket](use-websockets.html#use-websockets).
- **Don't trust a cookie's value.** The user can change it. To know who somebody is, use the
  [sign-in cookies](#sign-users-in-and-protect-routes), which hold a random number that can't be guessed.
- **Give the cookie a time to live** with `MaxAge` or `Expires`, if it should still be there after
  the browser is closed.

### Run code around every request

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

The handler needs an SDK newer than 0.27.0. In older ones, [`catch` and `finally` never run](../../errors/without-catch-blocks.html).

A `catch` there gets the exception too. Use `throw;` at its end if the server should still answer with 500.

#### Answer without calling the handler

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

#### Give information to middleware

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

### Set a cookie for a page inside another site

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

For the client side, see [Keep cookies across requests](configure-httpclient.html#keep-cookies).

## Sign users in and protect routes

This part shows how to let only some people use a route of your
[HTTP server](serve-http.html). A user can prove who they are in two ways: a browser signs in once
and then sends a cookie, and a program sends a secret text, called a *bearer token*, with each
request. You can support both or only one.

You need SDK 0.26.0 or later. Add the package `ZeroCSharp.Authentication` to the project. It brings
the server package with it:

```xml
<ItemGroup Condition="'$(ZeroTarget)' != 'dotnet'">
  <PackageReference Include="ZeroCSharp.Authentication" Version="$(ZeroSdkVersion)" />
</ItemGroup>
```

### A complete example

<div class="lang-text" data-lang="fsharp">

The complete program is in C#. The F# code for the routes is in the
[next section](#say-who-may-use-a-route).

</div>

This server has one user, Ada, who signs in with a cookie, and one token, `test-token`, that belongs
to Bob. Your program would look them up in a database:

```csharp no-sample
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

using var app = WebApplication.Create();
var sessions = new CookieSessions("https://app.example", FindUser);
app.UseAuthentication(sessions, CheckToken);
app.UseAuthorization();

app.MapGet("/me", ctx => ctx.User.Identity.Name).RequireAuthorization();
app.MapGet("/reports", () => "reports").RequireRole("Admin");
app.MapPost("/login", async ctx =>
{
    // Check the password here. This example accepts one name.
    if (ctx.Request.ReadAsString() != "ada")
        return Results.StatusCode(401);
    bool signedIn = await ctx.SignInAsync("42");
    return signedIn ? Results.NoContent() : Results.StatusCode(503);
});
app.MapPost("/logout", async ctx =>
{
    await ctx.SignOutAsync();
    return Results.NoContent();
});
app.Run(5080);

// Called on every request that has a session cookie.
static ClaimsPrincipal FindUser(string id) =>
    id == "42" ? User("Ada", "Admin", "Cookies") : null;

// Called for the header "Authorization: Bearer <token>".
static ClaimsPrincipal CheckToken(string token) =>
    token == "test-token" ? User("Bob", "Reader", "Bearer") : null;

static ClaimsPrincipal User(string name, string role, string scheme) =>
    new ClaimsPrincipal(new ClaimsIdentity(new[]
    {
        new Claim(ClaimTypes.Name, name),
        new Claim(ClaimTypes.Role, role),
    }, scheme));
```

Try it with the token:

```bash
curl http://127.0.0.1:5080/me -H "Authorization: Bearer test-token"
```

```text
Bob
```

These are the answers for the different users:

| Request | Without a token | As Bob, a Reader | As Ada, an Admin |
|---|---|---|---|
| `/me` | 401 | `Bob` | `Ada` |
| `/reports` | 401 | 403 | `reports` |

401 means "I don't know who you are", and 403 means "I know you, but you may not do this".

`UseAuthentication` finds out who sent the request, and `UseAuthorization` checks whether that
person may use the route. Call them in this order, before the server starts.

`FindUser` and `CheckToken` make new objects for every request, and this doesn't leak: the server frees what a request created
after its answer. If you keep users in memory instead, make them before the server starts. [Keep data between
requests](serve-http.html#keep-data-between-requests) explains why.

### Describe a user

A user is a `ClaimsPrincipal`. It holds a list of *claims*. A claim is one fact about the user, with
a type and a value: a name, a role, or something of your own, such as the company they belong to.

`User(...)` in the example builds one. The last argument, `scheme`, says how the user was
recognized. It can be any text, but **it can't be empty**: a user without it counts as not signed
in.

The two functions you write, `FindUser` and `CheckToken`, return such a user, or `null` if they
don't know the ID or the token.

<div class="lang-text" data-lang="fsharp">

In F#, a function that checks a token can look like this. It accepts only the token `fixture`:

<!-- sample: sdk/test/fixtures/authenticationfs/Program.fs validate -->
```fsharp no-check reason="Built by the authentication SDK test"
let validate = Func<string, ClaimsPrincipal>(fun token ->
    if token <> "fixture" then null
    else
        let claims = [| Claim(ClaimTypes.Name, "Ada")
                        Claim(ClaimTypes.Role, "Admin")
                        Claim("tenant", "one") |]
        ClaimsPrincipal(ClaimsIdentity(claims, "Bearer")))
```

</div>

### Say who may use a route

Every route is open to everybody until you protect it. These calls go after `MapGet` and the other
`Map` methods:

<!-- sample: sdk/test/fixtures/authentication/Program.cs protect -->
```csharp no-check reason="Built by the authentication SDK test"
app.UseAuthentication(sessions, validate);
app.UseAuthorization();
app.MapGet("/me", ctx => ctx.User.Identity.Name).RequireAuthorization();
app.MapGet("/reports", () => "reports").RequireRole("Admin")
    .RequireAuthorization(user => user.HasClaim("tenant", "one"));
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/authenticationfs/Program.fs protect -->
```fsharp no-check reason="Built by the authentication SDK test"
app.UseAuthentication(sessions, validate) |> ignore
app.UseAuthorization() |> ignore
app.MapGet("/me", fun (ctx: HttpContext) -> ctx.User.Identity.Name)
    .RequireAuthorization() |> ignore
app.MapGet("/reports", fun () -> "reports").RequireRole("Admin")
    .RequireAuthorization(fun (user: ClaimsPrincipal) ->
        user.HasClaim("tenant", "one")) |> ignore
```

| Call | Who may use the route |
|---|---|
| `RequireAuthorization()` | every signed-in user |
| `RequireRole("Admin")` | users with that role |
| `RequireAuthorization(user => ...)` | users for whom your function returns `true` |
| `AllowAnonymous()` | everybody, even if another call protects the route |

If you use more than one, the user must pass all of them. Here `/reports` needs the role `Admin`
**and** the claim that the user belongs to tenant `one`.

If you protect a route but forget `UseAuthorization`, the route stays closed and answers 403.

Inside a handler, `ctx.User` is the current user. `ctx.User.Identity.Name` is the name, and
`ctx.User.HasClaim(type, value)` checks a claim.

<a id="sign-in-with-a-cookie"></a>

### Sign in from a browser

After you have checked the password, call `ctx.SignInAsync(id)`. The ID is a text of 1 to 128
characters that always means the same user, such as a number from your database. The server
remembers it and sends the browser a cookie with a long random value. On each later request it finds
the ID for that value and calls `FindUser` with it. So a user you block is blocked at the next
request.

`CookieSessions` keeps the sessions in memory:

- They end when the server restarts, and after 30 minutes. Set another time with `lifetimeSeconds`
  in the constructor, up to one day.
- There is room for 64 at once. Change it with `capacity`. When all places are taken, `SignInAsync`
  returns `false`. The example answers 503, which means "try again later".

`ctx.SignOutAsync()` ends the session and deletes the cookie.

#### The address you pass must be the public one

The first argument of `CookieSessions` is the address that users see in the browser, with `https://`
and without a path. It protects your users from other sites. A browser sends your cookie in some
cases when a page on another site starts the request, and it names that site in the `Origin` header.
So the server compares `Origin` with the address you passed. If the header is missing or different,
it answers with status 403. It checks:

- every request except `GET`, `HEAD` and `OPTIONS`
- every request to open a WebSocket

It doesn't check a request that has an `Authorization` header, unless the handler calls
`SignInAsync` or `SignOutAsync`. Other `GET` requests aren't checked, so never change data in a
`GET` handler.

To try the sign-in with `curl`, send the header yourself:

```bash
curl -i -d ada -H "Origin: https://app.example" http://127.0.0.1:5080/login
```

The answer has status 204 and a `Set-Cookie` header with `secure; samesite=strict; httponly`.
`secure` means that browsers send the cookie only over HTTPS. The server doesn't speak HTTPS itself,
so put it behind a reverse proxy that does. The proxy must pass the `Origin` header on unchanged.

Call `SignInAsync` and `SignOutAsync` only in a `POST` handler, and before you send any part of the
answer.

### Use tokens for programs

`CheckToken` gets the text after `Bearer ` in the `Authorization` header. How you check it is up to
you. If a request has this header, only the header counts: a wrong token gives 401 even if the
request also has a valid cookie.

To support only one of the two, leave the other out: `app.UseAuthentication(sessions)` or
`app.UseAuthentication(null, CheckToken)`.

### Long connections

For [server-sent events](stream-http-bodies.html#send-server-sent-events) and [WebSockets](use-websockets.html#use-websockets) the
check happens once, when the connection starts. If a user can lose their rights while the connection
is open, check again in your handler.
