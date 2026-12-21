using System.Net.Http.Headers;
using System.Text;

namespace System.Net.Http;

// Keep the caller's headers intact. Once a chain crosses an origin, a
// manually supplied Cookie must stay out even on a later same-origin hop.
internal struct RedirectHeaders
{
    internal bool Redirected, CrossedOrigin, DroppedBody;

    internal bool Skip(string name)
    {
        if (!Redirected) return false;
        const StringComparison ignore = StringComparison.OrdinalIgnoreCase;
        return name.Equals("Authorization", ignore) || name.Equals("Proxy-Authorization", ignore) ||
            (CrossedOrigin && name.Equals("Cookie", ignore)) ||
            (DroppedBody && (name.StartsWith("Content-", ignore) || name.Equals("Expect", ignore)));
    }
}

internal sealed partial class Endpoint
{
    internal bool SameOrigin(Endpoint other) => Secure == other.Secure && Port == other.Port &&
        Host.Equals(other.Host, StringComparison.OrdinalIgnoreCase);

    internal Endpoint RedirectTo(HttpHeaders headers)
    {
        if (!headers.TryGetValues("Location", out var values)) return null;
        string location = null;
        foreach (string value in values)
        {
            if (location != null) return null;
            location = value;
        }
        if (string.IsNullOrEmpty(location)) return null;
        // An unsupported scheme, bad authority or malformed target leaves
        // the original response available to the caller.
        var error = Catch.Run(() => new Endpoint(Resolve(location), redirect: true), out Endpoint next);
        if (error is ArgumentException) return null;
        if (error != null) throw error;
        return Secure && !next.Secure ? null : next;
    }

    string Resolve(string location)
    {
        string scheme = Secure ? "https:" : "http:";
        if (location.StartsWith("//", StringComparison.Ordinal)) return scheme + location;
        // A colon in the first segment introduces a scheme. Let Endpoint
        // validate it rather than interpreting it as part of a local path.
        foreach (char c in location)
        {
            if (c == ':') return location;
            if (c is '/' or '?' or '#') break;
        }
        string origin = scheme + "//" + Authority;
        if (location[0] == '/') return origin + location;
        if (location[0] == '#') return origin + Path + location;
        int query = Path.IndexOf('?');
        string path = query < 0 ? Path : Path.Substring(0, query);
        if (location[0] == '?') return origin + path + location;
        return origin + path.Substring(0, path.LastIndexOf('/') + 1) + location;
    }

    // As .NET's Uri, send a '%' that starts no escape as "%25".
    static string EscapePercents(string target)
    {
        StringBuilder text = null;
        int copied = 0;
        for (int i = target.IndexOf('%'); i >= 0; i = target.IndexOf('%', i + 1))
        {
            if (RedirectPolicy.ValidEscape(target, i)) continue;
            (text ??= new StringBuilder()).Append(target.AsSpan(copied, i + 1 - copied)).Append("25");
            copied = i + 1;
        }
        return text == null ? target : text.Append(target.AsSpan(copied)).ToString();
    }

    // RFC 3986 section 5.2.4. Work on the absolute path, keeping empty
    // segments, escaped separators and the complete query string intact.
    static string RemoveDotSegments(string target)
    {
        if (!target.Contains("/.") && !target.Contains("/%2")) return target;
        int end = target.IndexOf('?');
        if (end < 0) end = target.Length;
        var path = new StringBuilder();
        for (int start = 1; start <= end;)
        {
            int stop = target.IndexOf('/', start, end - start);
            if (stop < 0) stop = end;
            var part = target.AsSpan(start, stop - start);
            int dots = RedirectPolicy.DotCount(part);
            if (dots != 0)
            {
                if (dots == 2)
                {
                    int n = path.Length;
                    while (n > 0 && path[--n] != '/') { }
                    path.Length = n;
                }
                if (stop == end) path.Append('/');
            }
            else path.Append('/').Append(part);
            start = stop + 1;
        }
        return path.Append(target.AsSpan(end)).ToString();
    }
}
