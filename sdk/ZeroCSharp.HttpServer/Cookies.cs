using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;

namespace Microsoft.AspNetCore.Http;

public enum SameSiteMode { Unspecified = -1, None, Lax, Strict }
public enum CookiePriority { Unspecified, Low, Medium, High }

public sealed class CookieOptions
{
    public string Domain { get; set; }
    public string Path { get; set; } = "/";
    public DateTimeOffset? Expires { get; set; }
    public TimeSpan? MaxAge { get; set; }
    public bool Secure { get; set; }
    public bool HttpOnly { get; set; }
    public SameSiteMode SameSite { get; set; } = SameSiteMode.Unspecified;
    public bool Partitioned { get; set; }
    public CookiePriority Priority { get; set; }
    public IList<string> Extensions { get; } = new List<string>();
}

public sealed class RequestCookies : IEnumerable<KeyValuePair<string, string>>
{
    readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);

    internal RequestCookies(string header)
    {
        if (header == null) return;
        foreach (string part in header.Split(';'))
        {
            if (!CookieSyntax.Pair(part.Trim(' ', '\t'), out string name, out string value) ||
                value.Length == 0) continue;
            _values[name] = Decode(value);
        }
    }

    public int Count => _values.Count;
    public string this[string key] => _values.TryGetValue(key, out string value) ? value : null;
    public bool ContainsKey(string key) => _values.ContainsKey(key);
    public bool TryGetValue(string key, out string value) => _values.TryGetValue(key, out value);
    public IEnumerator<KeyValuePair<string, string>> GetEnumerator() => _values.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    static int Hex(char c) => char.IsAsciiDigit(c) ? c - '0' :
        (c | 32) >= 'a' && (c | 32) <= 'f' ? (c | 32) - 'a' + 10 : -1;

    // Unlike form data, '+' is literal. Keep malformed escapes intact.
    static string Decode(string value)
    {
        if (!value.Contains('%')) return value;
        byte[] bytes = new byte[value.Length];
        int n = 0;
        for (int i = 0; i < value.Length; i++)
        {
            if (value[i] == '%' && i + 2 < value.Length)
            {
                int high = Hex(value[i + 1]), low = Hex(value[i + 2]);
                if (high >= 0 && low >= 0)
                {
                    bytes[n++] = (byte)(high * 16 + low);
                    i += 2;
                    continue;
                }
            }
            bytes[n++] = (byte)value[i];
        }
        return Encoding.UTF8.GetString(bytes, 0, n);
    }
}

public sealed class ResponseCookies
{
    readonly HttpResponse _response;
    readonly List<Field> _fields = new();
    sealed record Field(string Name, string Path, string Domain, bool Partitioned, string Text);

    internal ResponseCookies(HttpResponse response) => _response = response;

    public void Append(string key, string value, CookieOptions options = null) =>
        Set(key, value, options ?? new CookieOptions(), false);
    public void Delete(string key, CookieOptions options = null) =>
        Set(key, "", options ?? new CookieOptions(), true);

    static void ValidateAttribute(string value)
    {
        if (value == null) return;
        foreach (char c in value)
            if (c is < ' ' or > '~' or ';') throw new ArgumentException("Invalid cookie attribute.");
    }

    static void Escape(StringBuilder line, string value)
    {
        const string hex = "0123456789ABCDEF";
        foreach (byte b in Encoding.UTF8.GetBytes(value))
        {
            char c = (char)b;
            if (char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_' or '~') line.Append(c);
            else line.Append('%').Append(hex[b >> 4]).Append(hex[b & 15]);
        }
    }

    void Set(string name, string value, CookieOptions options, bool delete)
    {
        if (_response.HasStarted) throw new InvalidOperationException("Response already started.");
        if (!HttpHeaders.Token(name)) throw new ArgumentException("Invalid cookie name.");
        ArgumentNullException.ThrowIfNull(value);
        string path = options.Path, domain = options.Domain;
        ValidateAttribute(path);
        ValidateAttribute(domain);
        bool partitioned = options.Partitioned;
        foreach (string field in options.Extensions)
        {
            ValidateAttribute(field);
            if (string.IsNullOrEmpty(field)) throw new ArgumentException("Empty cookie extension.");
            int eq = field.IndexOf('=');
            string key = eq < 0 ? field : field.Substring(0, eq);
            if (!HttpHeaders.Token(key)) throw new ArgumentException("Invalid cookie extension.");
            switch (key.ToLowerInvariant())
            {
                case "partitioned":
                    if (eq >= 0) throw new ArgumentException("Partitioned takes no value.");
                    partitioned = true;
                    break;
                case "path": case "domain": case "secure": case "httponly":
                case "samesite": case "expires": case "max-age":
                    throw new ArgumentException("Use the corresponding cookie option.");
            }
        }
        if (!CookieSyntax.ValidFlags(name, options.Secure, options.HttpOnly, path == "/",
            !string.IsNullOrEmpty(domain), partitioned, options.SameSite == SameSiteMode.None))
            throw new ArgumentException("Incompatible cookie attributes or prefix.");

        var line = new StringBuilder().Append(name).Append('=');
        Escape(line, value);
        DateTimeOffset? expires = delete ? DateTimeOffset.UnixEpoch : options.Expires;
        if (expires.HasValue) line.Append("; expires=").Append(expires.Value.ToString("R", CultureInfo.InvariantCulture));
        if (!delete && options.MaxAge.HasValue)
            line.Append("; max-age=").Append((options.MaxAge.Value.Ticks / TimeSpan.TicksPerSecond).ToString(CultureInfo.InvariantCulture));
        if (!string.IsNullOrEmpty(domain)) line.Append("; domain=").Append(domain);
        if (!string.IsNullOrEmpty(path)) line.Append("; path=").Append(path);
        if (options.Secure) line.Append("; secure");
        line.Append(options.SameSite switch
        {
            SameSiteMode.Unspecified => "", SameSiteMode.Strict => "; samesite=strict",
            SameSiteMode.Lax => "; samesite=lax", SameSiteMode.None => "; samesite=none",
            _ => throw new ArgumentOutOfRangeException(nameof(options.SameSite))
        });
        if (options.HttpOnly) line.Append("; httponly");
        if (partitioned) line.Append("; Partitioned");
        line.Append(options.Priority switch
        {
            CookiePriority.Unspecified => "", CookiePriority.Low => "; Priority=Low",
            CookiePriority.Medium => "; Priority=Medium", CookiePriority.High => "; Priority=High",
            _ => throw new ArgumentOutOfRangeException(nameof(options.Priority))
        });
        foreach (string field in options.Extensions)
            if (!field.Equals("Partitioned", StringComparison.OrdinalIgnoreCase))
                line.Append("; ").Append(field);

        // Do not retain options or strings from a handler's scratch scope.
        using var home = _response.Home.Enter();
        if (delete)
            for (int i = _fields.Count - 1; i >= 0; i--)
            {
                Field old = _fields[i];
                if (old.Name == name && old.Path == path && old.Partitioned == partitioned &&
                    string.Equals(old.Domain, domain, StringComparison.OrdinalIgnoreCase))
                    _fields.RemoveAt(i);
            }
        _fields.Add(new Field(new string(name.AsSpan()), path == null ? null : new string(path.AsSpan()),
            domain == null ? null : new string(domain.AsSpan()), partitioned, line.ToString()));
    }

    internal void WriteTo(StringBuilder headers)
    {
        foreach (var field in _fields)
            headers.Append("Set-Cookie: ").Append(field.Text).Append("\r\n");
    }
}
