using System;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

static partial class Program
{
    static void PartitionedCookies()
    {
        const string widget = "https://widget.example/api/item";
        const string first = "https://one.example";
        const string second = "https://two.example";
        const string flags = "; Secure; HttpOnly; SameSite=None; Partitioned; Path=/";
        var jar = new CookieContainer(8);
        jar.SetCookies(widget, "__Host-id=A" + flags, first);
        jar.SetCookies(widget, "__Host-id=B" + flags, second);
        jar.SetCookies(widget, "private=1; SameSite=Strict; Secure; Path=/");
        jar.SetCookies(widget, "lax=1; SameSite=Lax; Secure; Path=/");
        jar.SetCookies(widget, "global=1; Secure; SameSite=None; Path=/");
        Check(jar.GetCookieHeader(widget, first + ":443/other") == "__Host-id=A; global=1", "first partition");
        Check(jar.GetCookieHeader(widget, second) == "__Host-id=B; global=1", "second partition");
        Check(jar.GetCookieHeader(widget, "http://one.example") == "global=1", "schemeful partition");
        Check(jar.GetCookieHeader(widget) == "private=1; lax=1; global=1", "same site");
        Check(jar.GetCookieHeader("http://widget.example/") == "", "secure");
        Check(jar.GetCookieHeader("https://other.example/", first) == "", "host isolation");
        jar.SetCookies(widget, "__Host-id=" + flags + "; Max-Age=0", first);
        Check(jar.GetCookieHeader(widget, first) == "global=1" &&
            jar.GetCookieHeader(widget, second) == "__Host-id=B; global=1", "partitioned delete");
        foreach (string field in new[] { "bad=1; Partitioned", "bad=1; SameSite=None",
            "__Secure-id=1", "__Host-id=1; Secure", "__Host-id=1; Secure; Path=/; Domain=widget.example",
            "__Http-id=1; Secure", "bad=1; Domain=example", "bad=1\r\nX: forged" })
            jar.SetCookies(widget, field);
        jar.SetCookies("http://widget.example/", "global=overwrite; Path=/");
        jar.SetCookies("http://widget.example/", "bad=1; Secure");
        jar.SetCookies(widget, "private=overwrite; SameSite=Lax; Path=/", first);
        Check(jar.Count == 4 && jar.GetCookieHeader(widget) == "private=1; lax=1; global=1",
            "invalid flags and insecure overwrite");
        jar.SetCookies(widget, "x=v; Max-Age=600; Expires=Thu, 01 Jan 1970 00:00:00 GMT");
        Check(jar.GetCookieHeader(widget).StartsWith("x=v; ") &&
            !jar.GetCookieHeader("https://widget.example/apix").Contains("x=v"), "path boundary and max-age");
        jar.SetCookies(widget, "x=gone; Expires=Thu, 01 Jan 1970 00:00:00 GMT");
        Check(jar.Count == 4, "expires");

        var culture = CultureInfo.CurrentCulture;
        var custom = new CultureInfo("en-US");
        custom.NumberFormat.NegativeSign = "\u061c-";
        CultureInfo.CurrentCulture = custom;
        jar.SetCookies(widget, "lax=gone; Path=/; Secure; Max-Age=-1");
        CultureInfo.CurrentCulture = culture;
        Check(jar.Count == 3, "ASCII negative age");
        jar.SetCookies(widget, "private=1; Path=/; Secure; Max-Age=+0");
        Check(jar.Count == 3, "ignore invalid age");
        // The jar orders longer paths first. A later Secure cookie can
        // still protect a name after the scan has found an exact path.
        var paths = new CookieContainer(2);
        paths.SetCookies(widget, "sid=local; Path=/api");
        paths.SetCookies(widget, "sid=root; Secure; Path=/");
        const string plain = "http://widget.example/api/item";
        paths.SetCookies(plain, "sid=changed; Path=/api");
        Check(paths.GetCookieHeader(widget) == "sid=local; sid=root", "secure parent path");
        paths.SetCookies(plain, "sid=; Path=/api; Max-Age=0");
        Check(paths.GetCookieHeader(widget) == "sid=local; sid=root", "secure parent deletion");
        paths.SetCookies(widget, "sid=updated; Path=/api");
        Check(paths.GetCookieHeader(widget) == "sid=updated; sid=root", "HTTPS replacement");

        var small = new CookieContainer(2);
        small.SetCookies(widget, "a=1; Path=/");
        small.SetCookies(widget, "b=2");
        small.SetCookies(widget, "c=3; Path=/");
        Check(small.Count == 2 && small.GetCookieHeader(widget) == "b=2; c=3", "bounded eviction");
        var owner = Arena.Create();
        var scratch = Arena.Create();
        unsafe
        {
            // SAFETY: only the container survives a scratch scope.
            using (owner.OpenObjectScope())
            {
                var stored = new CookieContainer();
                nuint warm = 0;
                for (int i = 0; i < 100; i++)
                {
                    using (scratch.OpenObjectScope()) stored.SetCookies(widget, "a=" + i + flags, first);
                    if (i == 0) warm = owner.Used;
                }
                Check(owner.Used == warm && stored.GetCookieHeader(widget, first) == "a=99",
                    "cookie refresh retained request memory");
            }
            scratch.Destroy();
            owner.Destroy();
        }
    }

    static void ScopedCookie(HttpContext ctx)
    {
        var scratch = Arena.Create();
        unsafe
        {
            // SAFETY: serialization copies the field into the response's home.
            using (scratch.OpenObjectScope())
                ctx.Response.Cookies.Append(new string("tag".AsSpan()), "🌕 +/%",
                    new CookieOptions { SameSite = SameSiteMode.Lax });
            scratch.Destroy();
        }
    }

    sealed class Restricted { }

    static async Task CookiesAndMiddleware()
    {
        PartitionedCookies();
        using var app = WebApplication.Create();
        app.Use((ctx, next) =>
        {
            if (!ctx.Request.Path.StartsWith("/recover/")) return next(ctx);
            var failure = Catch.Run(() => next(ctx).Wait());
            if (failure == null) throw new Exception("expected a downstream exception");
            ctx.Response.StatusCode = 403;
            return ctx.Request.Path == "/recover/body"
                ? ctx.Response.WriteAsync("recovered") : Task.CompletedTask;
        });
        app.MapGet("/recover/{kind}", () => Fail());
        int order = 0;
        app.Use(async (ctx, next) =>
        {
            order = (order % 10000) * 10 + 1;
            await next(ctx);
            order = (order % 10000) * 10 + 4;
        });
        app.Use(async (ctx, next) =>
        {
            order = (order % 10000) * 10 + 2;
            if (ctx.GetEndpoint()?.Metadata.GetMetadata<Restricted>() != null &&
                ctx.Request.Cookies["tag"] != "🌕 +/%")
            {
                ctx.Response.StatusCode = 401;
                await ctx.Response.WriteAsync("missing cookie");
                Check(Catch.Run(() => ctx.Response.Cookies.Append("late", "1")) is InvalidOperationException,
                    "late cookie");
                return;
            }
            if (ctx.Request.RouteValues.TryGetValue("id", out string id))
                ctx.Response.Headers["X-Route"] = id;
            await next(ctx);
            order = (order % 10000) * 10 + 3;
        });
        // docs:cookie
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
        // docs:end
        var route = app.MapGet("/private/{id}", ctx => ctx.Request.Cookies["tag"] ?? "absent")
            .WithMetadata(new Restricted());
        app.MapGet("/login", ctx =>
        {
            var cookies = ctx.Response.Cookies;
            var options = new CookieOptions
            {
                Secure = true, HttpOnly = true, SameSite = SameSiteMode.None,
                Partitioned = true, Priority = CookiePriority.High, MaxAge = TimeSpan.FromMinutes(1)
            };
            ScopedCookie(ctx);
            cookies.Append("__Host-Http-widget", "value", options);
            cookies.Append("stale", "old", options);
            cookies.Delete("stale", options);
            return Results.Ok();
        });
        app.MapGet("/logout", ctx =>
        {
            ctx.Response.Cookies.Delete("tag");
            return Results.NoContent();
        });
        app.MapGet("/read", ctx =>
        {
            var cookies = ctx.Request.Cookies;
            return cookies["x"] + "|" + cookies["v"] + "|" + cookies["z"] + "|" + cookies.Count;
        });
        app.MapGet("/unreachable", () => "must not run");
        app.Use((ctx, next) =>
        {
            if (ctx.Request.Path != "/unreachable") return next(ctx);
            ctx.Response.StatusCode = 403;
            return Task.CompletedTask;
        });
        app.MapGet("/invalid", ctx =>
        {
            var cookies = ctx.Response.Cookies;
            foreach (var options in new[] { new CookieOptions { Partitioned = true },
                new CookieOptions { SameSite = SameSiteMode.None }, new CookieOptions { Domain = "a; Secure" },
                new CookieOptions { Path = "/\r\nBad: yes" }, new CookieOptions { Extensions = { "Partitioned" } },
                new CookieOptions { Extensions = { "x\r\nBad: yes" } } })
                Check(Catch.Run(() => cookies.Append("bad", "1", options)) is ArgumentException, "invalid attributes");
            Check(Catch.Run(() => cookies.Append("__Host-x", "1")) is ArgumentException, "host prefix");
            Check(Catch.Run(() => cookies.Append("a=b", "1")) is ArgumentException, "name");
            return Results.Ok();
        });
        Task running = app.RunAsync(0);
        string url = "http://127.0.0.1:" + app.Port;
        var handler = new SocketsHttpHandler { UseCookies = true };
        using var client = new HttpClient(handler);
        using var denied = await client.GetAsync(url + "/private/1");
        Check((int)denied.StatusCode == 401 && denied.Content.ReadAsString() == "missing cookie" && order == 124,
            "middleware short circuit");
        Check(Catch.Run(() => handler.UseCookies = false) is InvalidOperationException, "freeze cookies");
        Check(Catch.Run(() => route.WithMetadata(new Restricted())) is InvalidOperationException, "freeze endpoint");
        using var theme = await client.PostAsync(url + "/theme", new StringContent(""));
        Check(theme.Headers.Contains("X-Example") && ((string[])theme.Headers.GetValues("Set-Cookie"))[0] ==
            "__Host-theme=dark; path=/; secure; samesite=none; httponly; Partitioned", "CHIPS");
        order = 0;
        using var reply = await client.GetAsync(url + "/login", HttpCompletionOption.ResponseHeadersRead);
        Check(order == 1234, "middleware order");
        var fields = (string[])reply.Headers.GetValues("Set-Cookie");
        Check(fields.Length == 3 && fields[0] == "tag=%F0%9F%8C%95%20%2B%2F%25; path=/; samesite=lax" &&
            fields[1] == "__Host-Http-widget=value; max-age=60; path=/; secure; samesite=none; httponly; Partitioned; Priority=High" &&
            fields[2] == "stale=; expires=Thu, 01 Jan 1970 00:00:00 GMT; path=/; secure; samesite=none; httponly; Partitioned; Priority=High",
            "separate Set-Cookie fields");
        var allowed = await client.GetAsync(url + "/private/42");
        Check(allowed.Content.ReadAsString() == "🌕 +/%" && ((string[])allowed.Headers.GetValues("X-Route"))[0] == "42",
            "route and cookie");
        using var other = new HttpRequestMessage(HttpMethod.Get, url + "/private/42") { TopLevelSite = "https://other.test" };
        Check((int)(await client.SendAsync(other)).StatusCode == 401, "cross-site subrequest");
        using var request = new HttpRequestMessage(HttpMethod.Get, url + "/read");
        request.Headers.Add("Cookie", "broken; X=first; x=last; v=ab+%2F; z=bad%zz; empty=");
        Check((await client.SendAsync(request)).Content.ReadAsString() == "last|ab+/|bad%zz|3", "manual cookie");
        Check((await client.GetAsync(url + "/invalid")).IsSuccessStatusCode, "invalid cookie accepted");
        Check((int)(await client.GetAsync(url + "/missing")).StatusCode == 404, "pipeline fallback");
        Check((int)(await client.GetAsync(url + "/unreachable")).StatusCode == 403, "empty short circuit");
        using var empty = await client.GetAsync(url + "/recover/empty");
        using var body = await client.GetAsync(url + "/recover/body");
        Check((int)empty.StatusCode == 403 && empty.Content.ReadAsString() == "" &&
            (int)body.StatusCode == 403 && body.Content.ReadAsString() == "recovered",
            "middleware finished handled errors");
        await client.GetAsync(url + "/logout");
        Check(handler.CookieContainer.Count == 0 && (int)(await client.GetAsync(url + "/private/1")).StatusCode == 401,
            "cookie deletion");
        app.Stop();
        await running;
    }
}
