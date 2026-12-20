using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text;

namespace System;

public enum UriKind { RelativeOrAbsolute, Absolute, Relative }

public class UriFormatException : FormatException
{
    public UriFormatException() { }
    public UriFormatException(string message) : base(message) { }
}

/// <summary>Hierarchical network URIs and relative references.</summary>
public class Uri
{
    public const string UriSchemeHttp = "http", UriSchemeHttps = "https", UriSchemeWs = "ws",
        UriSchemeWss = "wss", UriSchemeFtp = "ftp";
    [ScopeSafe("Parse only fills a fresh URI before it leaves its construction scope.", nameof(Parse))]
    private string _scheme = "", _host = "", _path = "", _query = "", _fragment = "", _user = "";
    private int _port = -1;
    public string OriginalString { get; }
    public bool IsAbsoluteUri => _scheme.Length != 0;
    private void Absolute()
    {
        if (!IsAbsoluteUri) throw new InvalidOperationException("This operation is not supported for a relative URI.");
    }
    public string Scheme { get { Absolute(); return _scheme; } }
    public string Host { get { Absolute(); return _host; } }
    public string UserInfo { get { Absolute(); return _user; } }
    public int Port { get { Absolute(); return _port; } }
    public bool IsDefaultPort => Port == DefaultPort(Scheme);
    public string Authority => IsDefaultPort ? Host : Host + ":" + Port.ToString();
    public string AbsolutePath { get { Absolute(); return _path; } }
    public string Query { get { Absolute(); return _query; } }
    public string Fragment { get { Absolute(); return _fragment; } }
    public string PathAndQuery => AbsolutePath + Query;
    private string Origin => Scheme + "://" + (UserInfo.Length == 0 ? "" : UserInfo + "@") + Authority;
    public string AbsoluteUri => Origin + PathAndQuery + Fragment;
    public override string ToString() => IsAbsoluteUri ? Unescape(AbsoluteUri, EscapeMode.Display) : OriginalString;

    public Uri(string uriString) : this(uriString, UriKind.Absolute) { }
    public Uri(string uriString, UriKind uriKind)
    {
        OriginalString = uriString ?? throw new ArgumentNullException(nameof(uriString));
        if (!Parse(uriKind)) throw new UriFormatException("Invalid URI.");
    }
    private Uri(string text, bool _) => OriginalString = text;
    public Uri(Uri baseUri, string? relativeUri) : this(Resolve(baseUri, relativeUri ?? "")) { }
    public Uri(Uri baseUri, Uri relativeUri) : this(baseUri, relativeUri?.OriginalString) { }
    public static bool TryCreate(string? uriString, UriKind uriKind, [NotNullWhen(true)] out Uri? result)
    {
        result = null;
        if (uriString == null) return false;
        var candidate = new Uri(uriString, false);
        if (!candidate.Parse(uriKind)) return false;
        result = candidate;
        return true;
    }
    public static bool TryCreate(Uri? baseUri, string? relativeUri, [NotNullWhen(true)] out Uri? result)
    {
        result = null;
        if (relativeUri == null) return false;
        relativeUri = relativeUri.Trim();
        if (HasScheme(relativeUri)) return TryCreate(relativeUri, UriKind.Absolute, out result);
        return baseUri != null && baseUri.IsAbsoluteUri &&
            TryCreate(Resolve(baseUri, relativeUri), UriKind.Absolute, out result);
    }

    private static int DefaultPort(string scheme) => scheme switch
    {
        "http" or "ws" => 80, "https" or "wss" => 443, "ftp" => 21, _ => -1
    };
    public static bool CheckSchemeName(string? schemeName)
    {
        if (string.IsNullOrEmpty(schemeName) || !char.IsAsciiLetter(schemeName[0])) return false;
        foreach (char c in schemeName)
            if (!char.IsAsciiLetterOrDigit(c) && c != '+' && c != '-' && c != '.') return false;
        return true;
    }
    private static bool HasScheme(string text)
    {
        int colon = text.IndexOf(':');
        return colon > 0 && CheckSchemeName(text.Substring(0, colon));
    }
    private static string Resolve(Uri baseUri, string relative)
    {
        ArgumentNullException.ThrowIfNull(baseUri);
        baseUri.Absolute();
        relative = relative.Trim();
        if (HasScheme(relative)) return relative;
        if (relative.Length == 0) return baseUri.AbsoluteUri;
        if (relative.StartsWith("//", StringComparison.Ordinal)) return baseUri.Scheme + ":" + relative;
        if (relative[0] == '/') return baseUri.Origin + relative;
        if (relative[0] == '?') return baseUri.Origin + baseUri.AbsolutePath + relative;
        if (relative[0] == '#') return baseUri.Origin + baseUri.PathAndQuery + relative;
        string path = baseUri.AbsolutePath;
        return baseUri.Origin + path.Substring(0, path.LastIndexOf('/') + 1) + relative;
    }

    private bool Parse(UriKind kind)
    {
        if ((uint)kind > 2) throw new ArgumentException("Invalid URI kind.");
        string text = OriginalString.Trim();
        if (!HasScheme(text)) return kind != UriKind.Absolute;
        int colon = text.IndexOf(':');
        if (kind == UriKind.Relative || colon + 3 > text.Length ||
            text[colon + 1] != '/' || text[colon + 2] != '/') return false;
        _scheme = text.Substring(0, colon).ToLowerInvariant();
        int start = colon + 3, end = start;
        while (end < text.Length && text[end] != '/' && text[end] != '?' && text[end] != '#') end++;
        string authority = text.Substring(start, end - start);
        int at = authority.LastIndexOf('@');
        if (at >= 0)
        {
            if (authority.IndexOf('@') != at) return false;
            _user = Escape(Unescape(authority.Substring(0, at), EscapeMode.Canonical), ":[]");
            authority = authority.Substring(at + 1);
        }
        int port = authority.LastIndexOf(':');
        if (authority.Length != 0 && authority[0] == '[')
        {
            int close = authority.IndexOf(']');
            if (close < 3 || (close + 1 < authority.Length && port != close + 1)) return false;
            if (port < close) port = -1;
        }
        else if (authority.IndexOf(':') != port) return false;
        _port = DefaultPort(_scheme);
        if (port >= 0)
        {
            if (port + 1 < authority.Length)
            {
                _port = 0;
                for (int i = port + 1; i < authority.Length; i++)
                {
                    if (!char.IsAsciiDigit(authority[i])) return false;
                    _port = _port * 10 + authority[i] - '0';
                    if (_port > 65535) return false;
                }
            }
            authority = authority.Substring(0, port);
        }
        if (authority.Length == 0) return false;
        if (authority[0] == '[')
        {
            if (authority.IndexOf(':') < 0) return false;
            for (int i = 1; i < authority.Length - 1; i++)
            {
                char c = authority[i];
                if (c != ':' && c != '.' && !char.IsAsciiHexDigit(c)) return false;
            }
        }
        else
        {
            for (int i = 0; i < authority.Length; i++)
            {
                char c = authority[i];
                if (c == '.' && (i == 0 || authority[i - 1] == '.')) return false;
                if (char.IsAscii(c) && !char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_' && c != '.') return false;
                if (char.IsWhiteSpace(c) || char.IsControl(c)) return false;
            }
        }
        _host = authority.ToLowerInvariant();
        int fragment = text.IndexOf('#', end);
        if (fragment < 0) fragment = text.Length;
        else _fragment = "#" + Escape(Unescape(text.Substring(fragment + 1), EscapeMode.Canonical), ":@/?#[]");
        int query = text.IndexOf('?', end, fragment - end);
        if (query < 0) query = fragment;
        else _query = "?" + Escape(Unescape(text.Substring(query + 1, fragment - query - 1), EscapeMode.Canonical), ":@/?[]");
        _path = NormalizePath(text.Substring(end, query - end));
        return true;
    }

    private static string NormalizePath(string path)
    {
        if (path.Length == 0) return "/";
        // Decode unreserved escapes before removing dot segments. An escaped
        // slash is data and must never separate two segments.
        path = Unescape(path, EscapeMode.Canonical).Replace('\\', '/');
        var parts = path.Split('/');
        int count = 0;
        for (int i = 1; i < parts.Length; i++)
        {
            string part = parts[i];
            if (part == ".." || part == ".")
            {
                if (part == ".." && count > 0) count--;
                if (i == parts.Length - 1) parts[count++] = "";
            }
            else parts[count++] = part;
        }
        return "/" + Escape(string.Join("/", parts, 0, count), ":@/[]");
    }

    private static bool Unreserved(char c) => char.IsAsciiLetterOrDigit(c) || "-_.~".IndexOf(c) >= 0;

    public static string EscapeDataString(string stringToEscape) =>
        Escape(stringToEscape ?? throw new ArgumentNullException(nameof(stringToEscape)), "");
    internal static string Escape(string text, string allowed)
    {
        const string hex = "0123456789ABCDEF";
        var result = new StringBuilder();
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        for (int i = 0; i < bytes.Length; i++)
        {
            char c = (char)bytes[i];
            if (Unreserved(c) ||
                (allowed.Length != 0 && (allowed.IndexOf(c) >= 0 || "!$&'()*+,;=".IndexOf(c) >= 0 ||
                    (c == '%' && i + 2 < bytes.Length && char.IsAsciiHexDigit((char)bytes[i + 1]) &&
                     char.IsAsciiHexDigit((char)bytes[i + 2])))))
                result.Append(c);
            else result.Append('%').Append(hex[c >> 4]).Append(hex[c & 15]);
        }
        return result.ToString();
    }

    public static string UnescapeDataString(string stringToUnescape)
    {
        ArgumentNullException.ThrowIfNull(stringToUnescape);
        return Unescape(stringToUnescape, EscapeMode.Data);
    }

    private enum EscapeMode { Canonical, Display, Data }

    private static int EscapedByte(byte[] data, int i) =>
        i <= data.Length - 3 && data[i] == '%' && char.IsAsciiHexDigit((char)data[i + 1]) &&
        char.IsAsciiHexDigit((char)data[i + 2]) ? Hex(data[i + 1]) * 16 + Hex(data[i + 2]) : -1;

    // Leave a malformed sequence escaped, including the original hex case.
    // Decode one complete scalar at a time so a bad prefix can't swallow the next one.
    private static string Unescape(string text, EscapeMode mode)
    {
        if (text.IndexOf('%') < 0) return text;
        byte[] data = Encoding.UTF8.GetBytes(text);
        int written = 0;
        for (int i = 0; i < data.Length; i++)
        {
            int first = EscapedByte(data, i);
            if (first >= 0 && first < 128)
            {
                if (mode == EscapeMode.Data || Unreserved((char)first) ||
                    (mode == EscapeMode.Display && first >= 32 && first < 127 &&
                     ":/?#[]@!$&'()*+,;=%\\".IndexOf((char)first) < 0))
                {
                    data[written++] = (byte)first;
                    i += 2;
                    continue;
                }
            }
            else if (first >= 0xc2 && first <= 0xf4)
            {
                int width = first < 0xe0 ? 2 : first < 0xf0 ? 3 : 4;
                if (i <= data.Length - 3 * width)
                {
                    int scalar = first & (0x7f >> width);
                    int j = 1;
                    for (; j < width; j++)
                    {
                        int next = EscapedByte(data, i + 3 * j);
                        if (next < 0x80 || next > 0xbf) break;
                        scalar = (scalar << 6) | (next & 63);
                    }
                    int minimum = width == 2 ? 0x80 : width == 3 ? 0x800 : 0x10000;
                    if (j == width && scalar >= minimum && Rune.IsValid(scalar))
                    {
                        for (j = 0; j < width; j++)
                            data[written++] = (byte)EscapedByte(data, i + 3 * j);
                        i += 3 * width - 1;
                        continue;
                    }
                }
            }
            data[written++] = data[i];
        }
        return Encoding.UTF8.GetString(data, 0, written);
    }

    private static int Hex(byte c) => c <= '9' ? c - '0' : (c | 32) - 'a' + 10;
}

public class UriBuilder : IHasCollectionHome
{
    private CollectionHome _home = CollectionHome.Here();
    void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);
    private string _scheme = "http", _path = "/", _query = "", _fragment = "";
    private int _port = -1;
    public UriBuilder() { }
    public UriBuilder(string uri) : this(new Uri(uri.IndexOf("://", StringComparison.Ordinal) < 0 ? "http://" + uri : uri)) { }
    public UriBuilder(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        _scheme = uri.Scheme;
        Host = uri.Host;
        _port = uri.Port;
        _path = uri.AbsolutePath;
        _query = uri.Query;
        _fragment = uri.Fragment;
        int colon = uri.UserInfo.IndexOf(':');
        UserName = colon < 0 ? uri.UserInfo : uri.UserInfo.Substring(0, colon);
        if (colon >= 0) Password = uri.UserInfo.Substring(colon + 1);
    }
    public UriBuilder(string schemeName, string hostName, int portNumber = -1, string pathValue = "/")
    {
        Scheme = schemeName;
        Host = hostName;
        Port = portNumber;
        Path = pathValue;
    }
    public string Scheme
    {
        get => _scheme;
        set
        {
            using var scope = _home.Enter();
            int colon = value.IndexOf(':');
            string scheme = colon < 0 ? value : value.Substring(0, colon);
            if (!Uri.CheckSchemeName(scheme)) throw new ArgumentException();
            _scheme = scheme.ToLowerInvariant();
        }
    }
    public string Host { get; set; } = "localhost";
    public string UserName { get; set; } = "";
    public string Password { get; set; } = "";
    public int Port
    {
        get => _port;
        set
        {
            if (value < -1 || value > 65535) throw new ArgumentOutOfRangeException(nameof(value));
            _port = value;
        }
    }
    public string Path
    {
        get => _path;
        set
        {
            using var scope = _home.Enter();
            _path = string.IsNullOrEmpty(value) ? "/" : Uri.Escape(value.Replace('\\', '/'), ":@/");
        }
    }
    public string Query
    {
        get => _query;
        set
        {
            using var scope = _home.Enter();
            _query = string.IsNullOrEmpty(value) ? "" : value[0] == '?' ? value : "?" + value;
        }
    }
    public string Fragment
    {
        get => _fragment;
        set
        {
            using var scope = _home.Enter();
            _fragment = string.IsNullOrEmpty(value) ? "" : value[0] == '#' ? value : "#" + value;
        }
    }
    public Uri Uri => new Uri(ToString());
    public override string ToString()
    {
        string user = UserName.Length == 0 ? "" : UserName + (Password.Length == 0 ? "" : ":" + Password) + "@";
        string host = Host.IndexOf(':') >= 0 && Host[0] != '[' ? "[" + Host + "]" : Host;
        return Scheme + "://" + user + host + (Port < 0 ? "" : ":" + Port.ToString()) +
            (Path[0] == '/' ? "" : "/") + Path + Query + Fragment;
    }
}
