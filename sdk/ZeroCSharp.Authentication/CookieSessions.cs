using System;
using System.Buffers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;

namespace Microsoft.AspNetCore.Authentication;

/// <summary>One bounded store per application, used on its server scheduler.
/// Only the stable subject ID is copied out of a request.</summary>
public sealed class CookieSessions
{
    const string Name = "__Host-session";
    const int KeySize = 32, SubjectLimit = 128;
    readonly string _origin;
    readonly Func<string, ClaimsPrincipal> _resolve;
    readonly TimeProvider _clock;
    readonly long _lifetime;
    readonly CookieOptions _options;
    readonly Slot[] _slots;

    sealed class Slot
    {
        internal readonly byte[] Key = new byte[KeySize];
        internal readonly char[] Subject = new char[SubjectLimit];
        internal int Length;
        internal long Start;

        internal void Clear()
        {
            Key.AsSpan().Clear();
            Subject.AsSpan(0, Length).Clear();
            Length = 0;
        }
    }

    public CookieSessions(string origin, Func<string, ClaimsPrincipal> resolve,
        int capacity = 64, int lifetimeSeconds = 1800, TimeProvider clock = null)
    {
        if (origin == null || !origin.StartsWith("https://", StringComparison.Ordinal) ||
            !Http11.ValidHost(origin.Substring(8)))
            throw new ArgumentException("Expected an HTTPS origin without a path.", nameof(origin));
        if (capacity < 1 || capacity > 65536) throw new ArgumentOutOfRangeException(nameof(capacity));
        _origin = origin;
        _resolve = resolve ?? throw new ArgumentNullException(nameof(resolve));
        _clock = clock ?? TimeProvider.System;
        long frequency = _clock.TimestampFrequency;
        if (lifetimeSeconds < 1 || lifetimeSeconds > 86400 || frequency <= 0 ||
            frequency > long.MaxValue / lifetimeSeconds)
            throw new ArgumentOutOfRangeException(nameof(lifetimeSeconds));
        _lifetime = lifetimeSeconds * frequency;
        _options = new CookieOptions
        {
            Path = "/", HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict,
            MaxAge = TimeSpan.FromSeconds(lifetimeSeconds)
        };
        _slots = new Slot[capacity];
        for (int i = 0; i < capacity; i++) _slots[i] = new Slot();
    }

    internal bool Accepts(HttpRequest request) =>
        Access.AcceptOrigin(request.Method is "GET" or "HEAD" or "OPTIONS",
            request.Headers.ContainsKey("Upgrade"), SameOrigin(request));

    bool SameOrigin(HttpRequest request) =>
        request.Headers.TryGetValue("Origin", out string origin) && origin == _origin;

    // Unlike ordinary request cookies, require the exact host prefix and
    // a single, unescaped identifier. Never accept an ambiguous session.
    Slot Find(HttpRequest request, long now)
    {
        if (!request.Headers.TryGetValue("Cookie", out string field)) return null;
        string token = null;
        foreach (string part in field.Split(';'))
        {
            string pair = part.Trim(' ', '\t');
            if (!pair.StartsWith(Name + "=", StringComparison.Ordinal)) continue;
            if (token != null) return null;
            token = pair.Substring(Name.Length + 1);
        }
        Span<byte> key = stackalloc byte[KeySize];
        if (token == null || token.Length != 2 * KeySize ||
            Convert.FromHexString(token.AsSpan(), key, out _, out _) != OperationStatus.Done) return null;

        foreach (var slot in _slots)
        {
            if (slot.Length == 0) continue;
            if (!Access.Active(slot.Start, now, _lifetime)) slot.Clear();
            else if (CryptographicOperations.FixedTimeEquals(slot.Key, key)) return slot;
        }
        return null;
    }

    internal ClaimsPrincipal Authenticate(HttpRequest request)
    {
        var slot = Find(request, _clock.GetTimestamp());
        return slot == null ? null : _resolve(new string(slot.Subject, 0, slot.Length));
    }

    // Recheck the token after any awaits in the handler. A different user
    // may have taken the old slot while this request was suspended.
    internal bool Change(HttpContext context, string subject)
    {
        var request = context.Request;
        // Bearer-authenticated clients can also reach a session endpoint.
        // Cookie changes still require the configured browser origin.
        if (!SameOrigin(request)) throw new BadRequest(403);
        if (context.SessionChanged || request.Method != "POST")
            throw new InvalidOperationException("Change a session once per POST.");
        long now = _clock.GetTimestamp();
        if (now < 0) throw new InvalidOperationException("Invalid session timestamp.");
        var slot = Find(request, now);
        if (subject == null)
        {
            context.Response.Cookies.Delete(Name, _options);
            slot?.Clear();
        }
        else
        {
            if (subject.Length < 1 || subject.Length > SubjectLimit)
                throw new ArgumentOutOfRangeException(nameof(subject));
            if (slot == null)
            {
                foreach (var candidate in _slots)
                    if (candidate.Length == 0 || !Access.Active(candidate.Start, now, _lifetime))
                    {
                        slot = candidate;
                        break;
                    }
                if (slot == null) return false;
            }
            Span<byte> key = stackalloc byte[KeySize];
            RandomNumberGenerator.Fill(key);
            context.Response.Cookies.Append(Name, Convert.ToHexString(key), _options);
            slot.Clear();
            key.CopyTo(slot.Key);
            subject.AsSpan().CopyTo(slot.Subject);
            slot.Start = now;
            slot.Length = subject.Length;
        }
        context.SessionChanged = true;
        context.Response.Headers["Cache-Control"] = "no-store";
        return true;
    }
}

public static class SessionExtensions
{
    static CookieSessions Sessions(HttpContext context) => context.Sessions as CookieSessions ??
        throw new InvalidOperationException("Enable cookie sessions with UseAuthentication.");

    /// <summary>Call after verifying credentials. False means no free session slot.</summary>
    public static Task<bool> SignInAsync(this HttpContext context, string subject)
    {
        ArgumentNullException.ThrowIfNull(subject);
        return Task.FromResult(Sessions(context).Change(context, subject));
    }

    public static Task SignOutAsync(this HttpContext context)
    {
        Sessions(context).Change(context, null);
        return Task.CompletedTask;
    }
}
