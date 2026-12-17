using System;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;

namespace Microsoft.AspNetCore.Builder;

public static class AuthenticationExtensions
{
    /// <summary>Resolve a cookie session or let the application verify a bearer token.
    /// An explicit Authorization header always takes precedence over cookies.</summary>
    public static WebApplication UseAuthentication(this WebApplication app,
        CookieSessions sessions = null, Func<string, ClaimsPrincipal> validateBearer = null)
    {
        if (sessions == null && validateBearer == null)
            throw new ArgumentException("Configure a session store or a bearer validator.");
        return app.Use((context, next) =>
        {
            if (context.Sessions != null || context.BearerEnabled || context.Authorized)
                throw new InvalidOperationException("Register authentication once, before authorization.");
            var request = context.Request;
            context.Sessions = sessions;
            context.BearerEnabled = validateBearer != null;
            ClaimsPrincipal user = null;
            if (request.Headers.TryGetValue("Authorization", out string header))
            {
                if (validateBearer != null && header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                {
                    string token = header.Substring(7).TrimStart(' ');
                    if (token.Length > 0 && !token.Contains(' ') && !token.Contains('\t'))
                        user = validateBearer(token);
                }
            }
            else if (sessions != null)
            {
                if (!sessions.Accepts(request))
                {
                    context.Response.StatusCode = 403;
                    return Task.CompletedTask;
                }
                user = sessions.Authenticate(request);
            }
            if (user != null && user.Identity.IsAuthenticated)
            {
                context.User = user;
                context.Response.Headers["Cache-Control"] = "no-store";
            }
            return next(context);
        });
    }

    sealed class Anonymous { }

    sealed class Requirement
    {
        internal readonly Func<ClaimsPrincipal, bool> Policy;
        internal Requirement(Func<ClaimsPrincipal, bool> policy) => Policy = policy;
    }

    public static RouteHandlerBuilder RequireAuthorization(this RouteHandlerBuilder route) =>
        Require(route, null);

    public static RouteHandlerBuilder RequireAuthorization(this RouteHandlerBuilder route,
        Func<ClaimsPrincipal, bool> policy) =>
        Require(route, policy ?? throw new ArgumentNullException(nameof(policy)));

    public static RouteHandlerBuilder RequireRole(this RouteHandlerBuilder route, string role)
    {
        if (string.IsNullOrEmpty(role)) throw new ArgumentException("Expected a role.", nameof(role));
        return Require(route, user => user.IsInRole(role));
    }

    static RouteHandlerBuilder Require(RouteHandlerBuilder route, Func<ClaimsPrincipal, bool> policy)
    {
        route.WithMetadata(new Requirement(policy));
        route.Endpoint.RequiresAuthorization = true;
        return route;
    }

    public static RouteHandlerBuilder AllowAnonymous(this RouteHandlerBuilder route) =>
        route.WithMetadata(new Anonymous());

    static bool Allowed(EndpointMetadataCollection metadata, ClaimsPrincipal user)
    {
        foreach (object item in metadata.Items)
            if (item is Requirement rule && rule.Policy != null && !rule.Policy(user)) return false;
        return true;
    }

    public static WebApplication UseAuthorization(this WebApplication app) =>
        app.Use((context, next) =>
        {
            var endpoint = context.GetEndpoint();
            if (endpoint == null || !endpoint.RequiresAuthorization) return next(context);
            var metadata = endpoint.ExistingMetadata;
            if (metadata.GetMetadata<Anonymous>() == null)
            {
                var user = context.User;
                bool authenticated = user.Identity.IsAuthenticated;
                int status = Access.Decision(authenticated, authenticated && Allowed(metadata, user));
                if (status != 0)
                {
                    if (status == 401 && context.BearerEnabled)
                        context.Response.Headers["WWW-Authenticate"] = "Bearer";
                    context.Response.StatusCode = status;
                    return Task.CompletedTask;
                }
            }
            context.Authorized = true;
            return next(context);
        });
}
