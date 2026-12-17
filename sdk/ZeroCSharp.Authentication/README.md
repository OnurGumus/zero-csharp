# ZeroCSharp.Authentication

Protect native HTTP routes in a zero03 application. Reference this package
at the same version as ZeroCSharp.Sdk. It brings in ZeroCSharp.HttpServer.

    using System.Security.Claims;
    using Microsoft.AspNetCore.Authentication;
    using Microsoft.AspNetCore.Builder;
    using Microsoft.AspNetCore.Http;

    using var app = WebApplication.Create();
    var sessions = new CookieSessions("https://app.example", ResolveUser);
    app.UseAuthentication(sessions, ValidateBearer);
    app.UseAuthorization();
    app.MapGet("/me", ctx => ctx.User.Identity.Name).RequireAuthorization();
    app.MapGet("/billing", () => "billing").RequireRole("Admin");
    app.Run(5080);

Supply `ResolveUser(string subject)` and `ValidateBearer(string token)`.
Each returns a `ClaimsPrincipal` with a nonempty identity authentication
type on success, or null on failure. The resolver loads current roles on
each request. Use stable subject IDs that are never reassigned. Validate
credentials in your application. A bearer callback must verify the token,
including its lifetime and intended audience. This package supplies no
password database or JWT parser. Omit either scheme if unused. An explicit
Authorization header takes precedence, even when invalid.

## Sessions

Serve through a trusted HTTPS proxy. Keep the plain HTTP listener private
and forward Origin unchanged. Configure the exact public HTTPS origin
without a trailing slash. Cookie mode requires that origin for unsafe
requests and WebSocket upgrades. Keep GET, HEAD and OPTIONS read-only.
Use POST with that origin to sign in or out. Set cookies before writing
a response.

    app.MapPost("/login", async ctx =>
    {
        string subject = VerifyCredentials(ctx.Request);
        if (subject == null) return Results.StatusCode(401);
        if (!await ctx.SignInAsync(subject)) return Results.StatusCode(503);
        return Results.NoContent();
    });
    app.MapPost("/logout", async ctx =>
    {
        await ctx.SignOutAsync();
        return Results.NoContent();
    }).RequireAuthorization();

Register the routes before calling `Run`. Supply `VerifyCredentials`
to authenticate the caller. Never use a client-provided ID directly.
Sign-in rotates the presented session and issues a new 256-bit random
identifier in a Secure, HttpOnly, SameSite=Strict, host-only cookie.
Sign-out revokes it and expires the cookie. A change takes effect on
the next request. Make at most one change per request.

Keep one store per application on its server scheduler. It preallocates
64 slots by default, each holding one ID of 1 to 128 UTF-16 units and a
session key. Pass `capacity` (1 to 65536) and `lifetimeSeconds` (1 to
86400, default 1800) to configure the limits. Expiry is absolute.
A full store returns false from sign-in and preserves live sessions.
Restarting the server clears sessions. The store is local to one process.
Authenticated responses default to `Cache-Control: no-store`.

## Routes

Use `RequireAuthorization()` for any authenticated user, `RequireRole` for
an exact role or `RequireAuthorization(user => user.HasClaim("team", "ops"))`
for a policy. All requirements must pass. `AllowAnonymous()` skips the
requirements. Routes are public by default. Missing credentials yield
401, insufficient permissions yield 403. A protected route without
authorization middleware fails closed with 403.

Keep middleware callbacks and policy state alive for the application.
Principals returned by callbacks must live through the request. Check
long-lived WebSocket or event stream access again in the application
when permissions change. The middleware runs once at request entry.
