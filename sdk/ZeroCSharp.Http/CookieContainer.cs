using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading;

namespace System.Net;

// The handler only needs this interface. A program that never installs
// a container can leave the cookie parser and date handling unlinked.
internal interface ICookieStore
{
    string Header(Endpoint endpoint, string topLevelSite);
    void Store(Endpoint endpoint, string field, string topLevelSite);
}

/// <summary>Bounded in-memory cookies for native HTTP. URL arguments are absolute
/// HTTP(S) strings. Each SetCookies call consumes one Set-Cookie field.</summary>
public sealed class CookieContainer : ICookieStore, IHasCollectionHome
{
    CollectionHome _home = CollectionHome.Here();
    void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);

    // All four strings share a reusable buffer owned by the container.
    // Refreshing a session must not keep any request arena alive.
    sealed class Slot
    {
        internal readonly char[] Buffer = new char[4096];
        internal int HostEnd, PathEnd, SiteEnd, NameLength, End;
        internal long Expires, Order;
        internal bool Secure, AllowsCrossSite;
        internal ReadOnlySpan<char> Host => Buffer.AsSpan(0, HostEnd);
        internal ReadOnlySpan<char> Path => Buffer.AsSpan(HostEnd, PathEnd - HostEnd);
        internal ReadOnlySpan<char> Site => Buffer.AsSpan(PathEnd, SiteEnd - PathEnd);
        internal ReadOnlySpan<char> Pair => Buffer.AsSpan(SiteEnd, End - SiteEnd);
    }

    readonly Lock _gate = new();
    readonly Slot[] _slots;
    long _order;

    public CookieContainer(int capacity = 64)
    {
        if (capacity < 1 || capacity > 1024) throw new ArgumentOutOfRangeException(nameof(capacity));
        _slots = new Slot[capacity];
    }

    public int Capacity => _slots.Length;
    public int Count
    {
        get
        {
            int count = 0;
            long now = DateTime.UtcNow.Ticks;
            lock (_gate)
                foreach (Slot entry in _slots)
                    if (entry != null && entry.Expires > now) count++;
            return count;
        }
    }

    public void SetCookies(Uri uri, string cookieHeader, string topLevelSite = null)
    {
        ArgumentNullException.ThrowIfNull(uri);
        SetCookies(Endpoint.Address(uri), cookieHeader, topLevelSite);
    }

    public string GetCookieHeader(Uri uri, string topLevelSite = null)
    {
        ArgumentNullException.ThrowIfNull(uri);
        return GetCookieHeader(Endpoint.Address(uri), topLevelSite);
    }

    public void SetCookies(string uri, string cookieHeader, string topLevelSite = null) =>
        Store(new Endpoint(uri), cookieHeader, topLevelSite);

    public string GetCookieHeader(string uri, string topLevelSite = null) =>
        Header(new Endpoint(uri), topLevelSite);

    void ICookieStore.Store(Endpoint endpoint, string field, string topLevelSite) =>
        Store(endpoint, field, topLevelSite);

    string ICookieStore.Header(Endpoint endpoint, string topLevelSite) =>
        Header(endpoint, topLevelSite);

    static string Site(Endpoint url) => (url.Secure ? "https://" : "http://") + url.Host.ToLowerInvariant();

    static string PathOf(Endpoint url)
    {
        int query = url.Path.IndexOf('?');
        return query < 0 ? url.Path : url.Path.Substring(0, query);
    }

    static bool Matches(ReadOnlySpan<char> path, ReadOnlySpan<char> prefix) =>
        path.StartsWith(prefix) && (path.Length == prefix.Length ||
            prefix[prefix.Length - 1] == '/' || path[prefix.Length] == '/');

    string Header(Endpoint url, string topLevelSite)
    {
        string host = url.Host.ToLowerInvariant(), path = PathOf(url);
        string own = Site(url), site = topLevelSite == null ? own : Site(new Endpoint(topLevelSite));
        long now = DateTime.UtcNow.Ticks;
        var result = new StringBuilder();
        lock (_gate)
        {
            // Slots are ordered by decreasing path length, then creation.
            foreach (Slot entry in _slots)
            {
                if (entry == null || entry.Expires <= now || !entry.Host.SequenceEqual(host.AsSpan()) ||
                    !Matches(path.AsSpan(), entry.Path)) continue;
                if (!CookieRules.CanSend(entry.Secure, url.Secure, entry.AllowsCrossSite, own == site,
                    !entry.Site.IsEmpty, entry.Site.SequenceEqual(site.AsSpan()))) continue;
                if (result.Length != 0) result.Append("; ");
                result.Append(entry.Pair);
            }
        }
        return result.ToString();
    }

    void Store(Endpoint url, string field, string topLevelSite)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (field.Length > 4096) return;
        foreach (char c in field)
            if (c < ' ' || c > '~') return;
        string[] parts = field.Split(';');
        string pair = parts[0].Trim();
        if (!CookieSyntax.Pair(pair, out string name, out _)) return;
        bool secure = false, httpOnly = false, partitioned = false, none = false;
        string domain = null, path = null;
        long now = DateTime.UtcNow.Ticks, expires = long.MaxValue;
        long? age = null;
        for (int i = 1; i < parts.Length; i++)
        {
            string part = parts[i];
            int eq = part.IndexOf('=');
            string key = (eq < 0 ? part : part.Substring(0, eq)).Trim().ToLowerInvariant();
            string value = eq < 0 ? "" : part.Substring(eq + 1).Trim();
            switch (key)
            {
                case "secure": secure = true; break;
                case "httponly": httpOnly = true; break;
                case "partitioned": partitioned = true; break;
                case "samesite": none = value.Equals("none", StringComparison.OrdinalIgnoreCase); break;
                case "domain": domain = value; break;
                case "path": path = value; break;
                case "max-age":
                    if (TryAge(value, out long seconds)) age = seconds;
                    break;
                case "expires":
                    if (TryDate(value, out long ticks)) expires = ticks;
                    break;
            }
        }
        if (secure && !url.Secure || !CookieSyntax.ValidFlags(name, secure, httpOnly,
            path == "/", domain != null, partitioned, none)) return;
        // No public suffix database. Never expand a host's authority to a
        // parent domain or sibling hosts.
        string host = url.Host.ToLowerInvariant();
        if (domain != null && !domain.TrimStart('.').Equals(host, StringComparison.OrdinalIgnoreCase)) return;
        string own = Site(url), site = topLevelSite == null ? own : Site(new Endpoint(topLevelSite));
        if (own != site && !none) return;
        if (!partitioned) site = "";
        if (path == null || !path.StartsWith('/'))
        {
            string target = PathOf(url);
            path = target.Substring(0, Math.Max(1, target.LastIndexOf('/')));
        }
        if (!CookieRules.Fits(4096, host.Length, path.Length, site.Length, pair.Length)) return;
        if (age.HasValue)
        {
            long seconds = age.Value;
            expires = seconds <= 0 ? 0 : seconds > (long.MaxValue - now) / TimeSpan.TicksPerSecond
                ? long.MaxValue : now + seconds * TimeSpan.TicksPerSecond;
        }
        lock (_gate)
        {
            int index = -1, oldest = 0;
            bool replace = false;
            for (int i = 0; i < _slots.Length; i++)
            {
                Slot item = _slots[i];
                if (item == null || item.Expires <= now)
                {
                    if (index == -1) index = i;
                    continue;
                }
                if (_slots[oldest] == null || item.Order < _slots[oldest].Order) oldest = i;
                if (!item.Host.SequenceEqual(host.AsSpan()) || !item.Site.SequenceEqual(site.AsSpan()) ||
                    !item.Pair.Slice(0, item.NameLength).SequenceEqual(name.AsSpan())) continue;
                if (item.Secure && !url.Secure && Matches(path.AsSpan(), item.Path)) return;
                if (!item.Path.SequenceEqual(path.AsSpan())) continue;
                index = i;
                replace = true;
                // Longer paths come first. A Secure parent path later in
                // the jar can still block an HTTP replacement or deletion.
                if (url.Secure) break;
            }
            if (expires <= now)
            {
                if (replace) _slots[index].Expires = 0;
                return;
            }
            if (index == -1) index = oldest;
            Slot slot = _slots[index];
            if (slot == null)
            {
                using var home = _home.Enter();
                slot = new Slot();
            }
            slot.HostEnd = host.Length;
            slot.PathEnd = slot.HostEnd + path.Length;
            slot.SiteEnd = slot.PathEnd + site.Length;
            slot.NameLength = name.Length;
            slot.End = slot.SiteEnd + pair.Length;
            host.AsSpan().CopyTo(slot.Buffer);
            path.AsSpan().CopyTo(slot.Buffer.AsSpan(slot.HostEnd));
            site.AsSpan().CopyTo(slot.Buffer.AsSpan(slot.PathEnd));
            pair.AsSpan().CopyTo(slot.Buffer.AsSpan(slot.SiteEnd));
            slot.Secure = secure;
            slot.AllowsCrossSite = none;
            slot.Expires = expires;
            if (!replace)
            {
                slot.Order = ++_order;
                // Remove the old position, then insert after equal paths.
                for (int i = index; i + 1 < _slots.Length; i++) _slots[i] = _slots[i + 1];
                index = _slots.Length - 1;
                while (index > 0 && (_slots[index - 1] == null || _slots[index - 1].Path.Length < path.Length))
                {
                    _slots[index] = _slots[index - 1];
                    index--;
                }
            }
            _slots[index] = slot;
        }
    }

    // Max-Age uses ASCII digits and an optional minus sign in every locale.
    // Very large ages saturate. Any negative age expires immediately.
    static bool TryAge(string value, out long seconds)
    {
        seconds = 0;
        bool negative = value.StartsWith('-');
        int start = negative ? 1 : 0;
        if (value.Length == start) return false;
        for (int i = start; i < value.Length; i++)
        {
            int digit = value[i] - '0';
            if ((uint)digit > 9) return false;
            seconds = seconds > (long.MaxValue - digit) / 10 ? long.MaxValue : seconds * 10 + digit;
        }
        if (negative) seconds = 0;
        return true;
    }

    // IMF-fixdate, the RFC 1123 form emitted by Response.Cookies.
    static int Digits(string s, int start, int length)
    {
        int n = 0;
        for (int i = 0; i < length; i++)
        {
            int d = s[start + i] - '0';
            if ((uint)d > 9) return -1;
            n = n * 10 + d;
        }
        return n;
    }

    static bool TryDate(string s, out long ticks)
    {
        ticks = 0;
        if (s.Length != 29 || s[3] != ',' || s[4] != ' ' || s[7] != ' ' || s[11] != ' ' ||
            s[16] != ' ' || s[19] != ':' || s[22] != ':' || !s.EndsWith(" GMT", StringComparison.OrdinalIgnoreCase))
            return false;
        int month = "JanFebMarAprMayJunJulAugSepOctNovDec".IndexOf(s.Substring(8, 3), StringComparison.OrdinalIgnoreCase);
        if (month < 0 || month % 3 != 0) return false;
        month = month / 3 + 1;
        int year = Digits(s, 12, 4), day = Digits(s, 5, 2), hour = Digits(s, 17, 2);
        int minute = Digits(s, 20, 2), second = Digits(s, 23, 2);
        if (year < 1601 || day < 1 || day > DateTime.DaysInMonth(year, month) ||
            (uint)hour >= 24 || (uint)minute >= 60 || (uint)second >= 60) return false;
        ticks = new DateTime(year, month, day, hour, minute, second, DateTimeKind.Utc).Ticks;
        return true;
    }
}
