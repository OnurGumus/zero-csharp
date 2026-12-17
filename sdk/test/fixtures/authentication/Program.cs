using System;
using System.Net.Http;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

static class Program
{
    const string Origin = "https://app.example";
    sealed class Clock : TimeProvider
    {
        public long Now;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => Now;
    }

    static ClaimsPrincipal Principal(string name, string role, string scheme) =>
        new(new ClaimsIdentity([new Claim(ClaimTypes.Name, name),
            new Claim(ClaimTypes.Role, role), new Claim("tenant", "one")], scheme));

    static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    static void ConfigureInScratch(WebApplication app, CookieSessions sessions,
        Func<string, ClaimsPrincipal> validate)
    {
        var restricted = app.MapGet("/restricted", ctx => ctx.User.Identity.Name);
        var open = app.MapGet("/public", () => "public");
        Func<ClaimsPrincipal, bool> policy = user => user.HasClaim("tenant", "one");
        var scratch = Arena.Create();
        unsafe
        {
            // SAFETY: the app, routes and caller-supplied callbacks outlive scratch.
            // Only the role text and the call to register middleware are temporary.
            using (scratch.OpenObjectScope())
            {
                app.UseAuthentication(sessions, validate).UseAuthorization();
                restricted.RequireRole(new string("Reader".AsSpan())).RequireAuthorization(policy);
                open.RequireAuthorization().AllowAnonymous();
            }
            scratch.Destroy();
        }
    }

    static async Task Main()
    {
        var identity = Principal("Ada", "Admin", "Cookies");
        Check(identity.HasClaim("TENANT", "one") && !identity.HasClaim("tenant", "ONE") &&
            identity.FindFirst(ClaimTypes.Name).Value == "Ada", "claim comparison");
        Check(Catch.Run(() => new CookieSessions("http://app.example", id => null))
            is ArgumentException, "HTTPS required");
        using var app = WebApplication.Create();
        var clock = new Clock();
        string role = "Admin";
        var sessions = new CookieSessions(Origin, id => id == "42" ?
            Principal("Ada", role, "Cookies") : null, 1, 10, clock);
        Func<string, ClaimsPrincipal> validate = token => token == "test-token"
            ? Principal("Bob", "Reader", "Bearer") : null;
        // Exercise the first authorization registration in a temporary scope.
        using (var scoped = WebApplication.Create())
        {
            ConfigureInScratch(scoped, sessions, validate);
            var serving = scoped.RunAsync(0);
            using var probe = new HttpClient();
            string address = "http://127.0.0.1:" + scoped.Port;
            Check(await probe.GetStringAsync(address + "/public") == "public", "scoped anonymous");
            using var denied = await probe.GetAsync(address + "/restricted");
            Check((int)denied.StatusCode == 401, "scoped requirement");
            probe.DefaultRequestHeaders.Add("Authorization", "Bearer test-token");
            Check(await probe.GetStringAsync(address + "/restricted") == "Bob", "scoped role");
            scoped.Stop();
            await serving;
        }
        // docs:protect
        app.UseAuthentication(sessions, validate);
        app.UseAuthorization();
        app.MapGet("/me", ctx => ctx.User.Identity.Name).RequireAuthorization();
        app.MapGet("/reports", () => "reports").RequireRole("Admin")
            .RequireAuthorization(user => user.HasClaim("tenant", "one"));
        // docs:end
        app.MapGet("/other", () => "other").RequireAuthorization(user =>
            user.HasClaim("tenant", "two")).RequireRole("Admin");
        app.MapGet("/open", ctx => ctx.User.Identity.IsAuthenticated ? "user" : "guest")
            .RequireRole("Admin").AllowAnonymous();
        app.MapPost("/login", async ctx =>
        {
            // Only this fixture treats a constant as a verified credential.
            if (ctx.Request.ReadAsString() != "test-credential") return Results.StatusCode(401);
            string subject = new string(new char[] { '4', '2' });
            return await ctx.SignInAsync(subject) ? Results.NoContent() : Results.StatusCode(503);
        });
        app.MapPost("/logout", async ctx =>
        {
            await ctx.SignOutAsync();
            return Results.NoContent();
        }).RequireAuthorization();
        var running = app.RunAsync(0);
        using var client = new HttpClient();
        string url = "http://127.0.0.1:" + app.Port;

        string Send(string path, int expected, string cookie = null, string origin = null,
            string authorization = null, bool upgrade = false, string credential = "test-credential")
        {
            bool post = path == "/login" || path == "/logout";
            using var request = new HttpRequestMessage(post ? HttpMethod.Post : HttpMethod.Get, url + path);
            if (post) request.Content = new StringContent(credential);
            if (cookie != null) request.Headers.Add("Cookie", cookie);
            if (origin != null) request.Headers.Add("Origin", origin);
            if (authorization != null) request.Headers.Add("Authorization", authorization);
            if (upgrade) request.Headers.Add("Upgrade", "websocket");
            using var reply = client.SendAsync(request).Result;
            Check((int)reply.StatusCode == expected, path + " expected " + expected +
                " got " + (int)reply.StatusCode);
            if (expected == 401 && path != "/login")
                Check(((string[])reply.Headers.GetValues("WWW-Authenticate"))[0] == "Bearer", "challenge");
            if (path == "/me" && expected == 200)
                Check(((string[])reply.Headers.GetValues("Cache-Control"))[0] == "no-store",
                    "identity response caching");
            if (post && expected == 204)
            {
                Check(reply.Headers.Contains("Cache-Control"), "session caching");
                string field = ((string[])reply.Headers.GetValues("Set-Cookie"))[0];
                Check(field.StartsWith("__Host-session=") &&
                    field.EndsWith("; path=/; secure; samesite=strict; httponly"), "cookie flags");
                Check(path == "/login" ? field.Contains("max-age=10") : field.Contains("1970"), "lifetime");
                return field.Split(';')[0];
            }
            return reply.Content.ReadAsString();
        }

        Check(Send("/open", 200) == "guest", "anonymous");
        Send("/me", 401);
        Send("/login", 403);
        Send("/login", 403, authorization: "Bearer test-token");
        Send("/login", 403, origin: Origin + ".invalid");
        Send("/login", 401, origin: Origin, credential: "wrong");
        string first = Send("/login", 204, origin: Origin);
        Check(first.Length == "__Host-session=".Length + 64, "session key");
        Send("/login", 503, origin: Origin);
        Check(Send("/me", 200, first) == "Ada", "session");
        Send("/reports", 200, first);
        Send("/other", 403, first);
        Send("/me", 401, first + "; " + first);
        Send("/me", 401, first.Replace("__Host-", "__host-"));
        Send("/me", 401, first.Substring(0, first.Length - 1) + "Z");
        Send("/me", 401, first, authorization: "Bearer invalid");
        Check(Send("/me", 200, first, authorization: "bearer test-token") == "Bob", "priority");
        Send("/reports", 403, authorization: "Bearer test-token");
        Send("/me", 403, first, upgrade: true);
        Send("/me", 200, first, Origin, upgrade: true);
        role = "admin";
        Send("/reports", 403, first);
        string second = Send("/login", 204, first, Origin);
        Check(first != second, "rotation");
        Send("/me", 401, first);
        Send("/logout", 403, second);
        Send("/me", 200, second);
        Send("/logout", 204, second, Origin);
        Send("/me", 401, second);
        string last = Send("/login", 204, origin: Origin);
        clock.Now = 9;
        Send("/me", 200, last);
        clock.Now = 10;
        Send("/me", 401, last);
        Send("/login", 204, origin: Origin);
        app.Stop();
        await running;

        using var api = WebApplication.Create();
        api.UseAuthentication(validateBearer: validate).UseAuthorization();
        api.MapGet("/me", ctx => ctx.User.Identity.Name).RequireAuthorization();
        running = api.RunAsync(0);
        url = "http://127.0.0.1:" + api.Port;
        Send("/me", 401, last);
        Check(Send("/me", 200, authorization: "Bearer test-token") == "Bob", "bearer only");
        api.Stop();
        await running;

        using var missing = WebApplication.Create();
        missing.MapGet("/guard", () => "private").RequireAuthorization();
        running = missing.RunAsync(0);
        url = "http://127.0.0.1:" + missing.Port;
        Send("/guard", 403);
        missing.Stop();
        await running;
        Console.WriteLine("Authentication passed");
    }
}
