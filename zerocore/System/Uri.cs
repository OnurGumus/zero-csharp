using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Text;

namespace System;

public enum UriKind { RelativeOrAbsolute, Absolute, Relative }

public class UriFormatException : FormatException
{
    public UriFormatException() { }
    public UriFormatException(string message) : base(message) { }
}

/// <summary>Network and file URIs, opaque schemes and relative references.</summary>
public partial class Uri : IEquatable<Uri>, ISpanFormattable
{
    public const string UriSchemeHttp = "http", UriSchemeHttps = "https", UriSchemeWs = "ws",
        UriSchemeWss = "wss", UriSchemeFtp = "ftp", UriSchemeFile = "file",
        UriSchemeMailto = "mailto", UriSchemeNews = "news";
    [ScopeSafe("Parse only fills a fresh URI before it leaves its construction scope.", nameof(Parse))]
    private string _scheme = "", _path = "", _query = "", _fragment = "";
    [ScopeSafe("Only called by Parse while constructing a fresh URI.", nameof(ParseAuthority))]
    private string _host = "", _scope = "", _user = "";
    private int _port = -1;
    public string OriginalString { get; }
    public bool IsAbsoluteUri => _scheme.Length != 0;
    private void Absolute()
    {
        if (!IsAbsoluteUri) throw new InvalidOperationException("This operation is not supported for a relative URI.");
    }
    public string Scheme { get { Absolute(); return _scheme; } }
    public string Host { get { Absolute(); return _host; } }
    private UriHostNameType _hostType;
    private bool _loopback, _hasUser, _canonicalHost;
    public UriHostNameType HostNameType { get { Absolute(); return _hostType; } }
    public bool IsLoopback { get { Absolute(); return _loopback; } }
    public string DnsSafeHost => HostNameType == UriHostNameType.IPv6
        ? _host.Substring(1, _host.Length - 2) + _scope : _host;
    public static UriHostNameType CheckHostName(string? name)
    {
        if (string.IsNullOrEmpty(name)) return UriHostNameType.Unknown;
        Span<ushort> groups = stackalloc ushort[8];
        var type = UriHost.Classify(name, groups, false, out _, out _);
        return type == UriHostNameType.Basic ? UriHostNameType.Unknown : type;
    }
    public string UserInfo { get { Absolute(); return _user; } }
    public int Port { get { Absolute(); return _port; } }
    public bool IsDefaultPort => Port == DefaultPort(Scheme);
    public string Authority => IsDefaultPort ? Host : Host + ":" + Port.ToString();
    // _path keeps the leading slash for serialization, including /C:/...
    private bool _hasAuthority, _drive, _implicitFile, _bareShare;
    public bool IsFile => Scheme == UriSchemeFile;
    public bool IsUnc => IsFile && _host.Length != 0;
    public string AbsolutePath { get { Absolute(); return _drive ? _path.Substring(1) : _path; } }
    public string LocalPath
    {
        get
        {
            string path = UnescapeDataString(AbsolutePath);
            // Only a file URI's %2F was a separator when the dots were resolved.
            // .NET leaves a lone dot between two of them.
            if (_drive && !IsFile)
            {
                string slashed = "/" + path.Replace('\\', '/');
                if ((slashed + "/").Contains("/../") || slashed.EndsWith("/.", StringComparison.Ordinal))
                    path = RemoveDots(slashed, true).Substring(1);
            }
            if (IsUnc) path = @"\\" + _host + (_bareShare ? "" : path);
            return _drive || IsUnc ? path.Replace('/', '\\') : path;
        }
    }
    public string Query { get { Absolute(); return _query; } }
    public string Fragment { get { Absolute(); return _fragment; } }
    public string PathAndQuery => AbsolutePath + Query;
    private string Delimiter => _hasAuthority ? "://" : ":";
    private string Origin => Scheme + Delimiter + (_hasUser ? UserInfo + "@" : "") + Authority;
    // A reference that inherits this authority keeps its interface, even though
    // the public Authority and AbsoluteUri omit an IPv6 zone.
    private string ResolutionOrigin => _scope.Length == 0 ? Origin :
        Scheme + Delimiter + (_hasUser ? UserInfo + "@" : "") + "[" + DnsSafeHost + "]" +
        (IsDefaultPort ? "" : ":" + Port.ToString());
    public string AbsoluteUri => Origin + _path + Query + Fragment;
    public override unsafe string ToString()
    {
        if (!IsAbsoluteUri) return OriginalString;
        char* stack = stackalloc char[128];
        int length = Format(stack, 128);
        if (length <= 128) return Number.FromChars(stack, length);
        char* heap = (char*)HeldMemory.Alloc(length, sizeof(char));
        try
        {
            Format(heap, length);
            return Number.FromChars(heap, length);
        }
        finally { HeldMemory.Free(heap); }
    }
    // A URI has only one text: as in .NET, the format and the provider don't matter.
    string IFormattable.ToString(string? format, IFormatProvider? provider) => ToString();
    bool ISpanFormattable.TryFormat(Span<char> destination, out int charsWritten,
        ReadOnlySpan<char> format, IFormatProvider? provider) => TryFormat(destination, out charsWritten);

    /// <summary>Writes the text of ToString, without making a string. False if it doesn't fit.</summary>
    public unsafe bool TryFormat(Span<char> destination, out int charsWritten)
    {
        // Measured first: as in .NET, a buffer that is too small stays as it was.
        charsWritten = 0;
        if (Format(null, 0) > destination.Length) return false;
        fixed (char* chars = destination) charsWritten = Format(chars, destination.Length);
        return true;
    }

    // Writes what fits and returns the length of the whole text. It makes no
    // strings on the way: nothing would free them after a $"{uri}". The parts
    // can be unescaped one by one, because no escape reaches into the next part.
    private unsafe int Format(char* chars, int capacity)
    {
        var sink = new Number.Sink(chars, capacity);
        if (!IsAbsoluteUri)
        {
            sink.Add(OriginalString);
            return sink.Length;
        }
        sink.Add(_scheme);
        sink.Add(Delimiter);
        if (_hasUser)
        {
            Unescape(ref sink, _user, EscapeMode.Display);
            sink.Add('@');
        }
        sink.Add(_host);
        if (!IsDefaultPort)
        {
            sink.Add(':');
            int place = 1;
            while (_port / place >= 10) place *= 10;
            for (; place != 0; place /= 10) sink.Add((char)('0' + _port / place % 10));
        }
        Unescape(ref sink, _path, EscapeMode.Display);
        Unescape(ref sink, _query, EscapeMode.Display, query: true);
        Unescape(ref sink, _fragment, EscapeMode.Display);
        return sink.Length;
    }

    public Uri(string uriString) : this(uriString, UriKind.Absolute) { }
    public Uri(string uriString, UriKind uriKind)
    {
        OriginalString = uriString ?? throw new ArgumentNullException(nameof(uriString));
        if (!Parse(uriKind)) throw new UriFormatException("Invalid URI.");
    }
    private Uri(string text, bool _) => OriginalString = text;
    public Uri(Uri baseUri, string? relativeUri) : this(Resolve(baseUri, relativeUri ?? "")) { }
    public Uri(Uri baseUri, Uri relativeUri) : this(Join(baseUri, relativeUri)) { }
    // An absolute URI stays what it is: as text, /x?q could be a reference.
    private static string Join(Uri baseUri, Uri relativeUri)
    {
        ArgumentNullException.ThrowIfNull(baseUri);
        ArgumentNullException.ThrowIfNull(relativeUri);
        baseUri.Absolute();
        return relativeUri.IsAbsoluteUri ? relativeUri.OriginalString : Resolve(baseUri, relativeUri.OriginalString);
    }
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
        relativeUri = TrimSpace(relativeUri);
        if (baseUri == null || !baseUri.IsAbsoluteUri)
            return TryCreate(relativeUri, UriKind.Absolute, out result);
        return TryCreate(Resolve(baseUri, relativeUri), UriKind.Absolute, out result);
    }

    private static int DefaultPort(string scheme) => scheme switch
    {
        "http" or "ws" => 80, "https" or "wss" => 443, "ftp" => 21, "mailto" => 25,
        "gopher" => 70, "nntp" => 119, "telnet" => 23, "ldap" => 389, "net.tcp" => 808, _ => -1
    };
    public static bool CheckSchemeName(string? schemeName)
    {
        if (string.IsNullOrEmpty(schemeName) || !char.IsAsciiLetter(schemeName[0])) return false;
        foreach (char c in schemeName)
            if (!char.IsAsciiLetterOrDigit(c) && c != '+' && c != '-' && c != '.') return false;
        return true;
    }
    internal static int SchemeEnd(string text)
    {
        int colon = text.IndexOf(':');
        return colon > 0 && CheckSchemeName(text.Substring(0, colon)) ? colon : -1;
    }
    // A backslash counts as a slash here (http:\\host), but doesn't end the host.
    internal static bool HasAuthority(string text, int colon) =>
        colon >= 0 && colon <= text.Length - 3 && Separator(text[colon + 1]) && Separator(text[colon + 2]);

    internal static bool RequiresAuthority(string scheme) => scheme is
        "http" or "https" or "ws" or "wss" or "ftp" or "gopher" or "telnet" or
        "ldap" or "nntp" or "net.tcp" or "net.pipe";

    // These schemes have no query: a '?' is part of the path.
    private static bool HasQuery(string scheme) => scheme is not
        ("ftp" or "gopher" or "telnet" or "nntp" or "news" or "uuid");
    // These have no host, whatever follows the colon.
    internal static bool Opaque(string scheme) => scheme is "news" or "uuid" or "mailto";
    // These paths stay as written, with their backslashes and dot segments.
    private static bool RawPath(string scheme) => scheme is "gopher" or "telnet" or "nntp" or "ldap";

    private static bool Separator(char c) => c == '/' || c == '\\';
    private static bool DrivePrefix(string text, int start) =>
        start <= text.Length - 2 && char.IsAsciiLetter(text[start]) && text[start + 1] is ':' or '|';

    private static string Resolve(Uri baseUri, string relative)
    {
        ArgumentNullException.ThrowIfNull(baseUri);
        baseUri.Absolute();
        relative = TrimSpace(relative);
        if (relative.StartsWith(@"\\", StringComparison.Ordinal) ||
            (DrivePrefix(relative, 0) && relative.Length > 2 && Separator(relative[2])))
            return relative;
        bool raw = RawPath(baseUri._scheme) || Opaque(baseUri._scheme), plain = false;
        int colon = SchemeEnd(relative);
        if (colon >= 0)
        {
            // With the same scheme but no authority, .NET resolves the
            // remainder against the base directory, even for a bare query.
            if (HasAuthority(relative, colon) || !baseUri._hasAuthority ||
                !relative.Substring(0, colon).Equals(baseUri.Scheme, StringComparison.OrdinalIgnoreCase))
                return relative;
            relative = relative.Substring(colon + 1);
        }
        else if (relative.Length != 0)
        {
            if (baseUri._implicitFile)
            {
                int slashes = 0;
                while (slashes < relative.Length && Separator(relative[slashes])) slashes++;
                // Another host's path: read as if it were given alone.
                if (slashes > 1) return @"\\" + relative.Substring(slashes);
                // .NET joins the texts of two names given without file:, and reads
                // the result as one. But /x?q after a Unix path is a URI's text.
                plain = slashes == 0 || baseUri._drive || baseUri.IsUnc;
            }
            if (relative.StartsWith("//", StringComparison.Ordinal) ||
                (!raw && relative.StartsWith(@"\/", StringComparison.Ordinal)) ||
                (baseUri.IsFile && relative.StartsWith(@"/\", StringComparison.Ordinal)))
                return baseUri.Scheme + ":" + relative;
            if (baseUri._implicitFile)
            {
                if (baseUri.IsUnc) relative = relative.Replace('\\', '/');
            }
            else if (relative[0] == '?' && HasQuery(baseUri._scheme)) return baseUri.ResolutionOrigin + baseUri._path + relative;
            else if (relative[0] == '#') return baseUri.ResolutionOrigin + baseUri._path + baseUri.Query + relative;
        }
        if (relative.Length == 0)
            return baseUri.ResolutionOrigin + baseUri._path + baseUri.Query + baseUri.Fragment;
        string path = plain ? UnescapeDataString(baseUri._path) : baseUri._path;
        if (relative[0] == '/' || (relative[0] == '\\' && !raw))
        {
            // A rooted reference starts at the volume or share root.
            int root = baseUri._drive ? 3 : 0;
            if (baseUri.IsUnc)
            {
                root = path.IndexOf('/', 1);
                if (root < 0) root = path.Length;
            }
            path = path.Substring(0, root) + "/";
            relative = relative.Substring(1);
            if (!plain) return baseUri.ResolutionOrigin + path + relative;
        }
        else path = path.Substring(0, path.LastIndexOf('/') + 1);
        if (plain)
        {
            if (baseUri._drive) return path.Substring(1) + relative;
            if (baseUri.IsUnc) return @"\\" + baseUri._host + path + relative;
            // Two separators would start a host.
            path += relative;
            return path.Length > 1 && Separator(path[1]) ? "/." + path : path;
        }
        // Parse resolves the dot segments of the other schemes itself.
        if (baseUri._hasAuthority && !raw)
            return baseUri.ResolutionOrigin + path + relative;
        int end = relative.IndexOf('#');
        if (end < 0) end = relative.Length;
        int query = HasQuery(baseUri._scheme) ? relative.IndexOf('?', 0, end) : -1;
        if (query >= 0) end = query;
        path += relative.Substring(0, end);
        if (!raw) path = path.Replace('\\', '/');
        // An opaque path keeps its first segment, as in urn:a/b.
        int first = path.IndexOf('/');
        if (first >= 0) path = path.Substring(0, first) + RemoveDots(path.Substring(first), false);
        return baseUri.ResolutionOrigin + path + relative.Substring(end);
    }

    // Any other white space is part of the address.
    private static string TrimSpace(string text)
    {
        int start = 0, end = text.Length;
        while (start < end && text[start] is (' ' or '\t' or '\r' or '\n')) start++;
        while (end > start && text[end - 1] is (' ' or '\t' or '\r' or '\n')) end--;
        return text.Substring(start, end - start);
    }

    private bool Parse(UriKind kind)
    {
        if ((uint)kind > 2) throw new ArgumentException("Invalid URI kind.");
        string text = TrimSpace(OriginalString);
        int colon = SchemeEnd(text);
        bool drive = DrivePrefix(text, 0);
        bool unc = text.StartsWith(@"\\", StringComparison.Ordinal);
        bool unix = !OperatingSystem.IsWindows() && text.StartsWith("/", StringComparison.Ordinal);
        if (drive && text.Length > 2 && !Separator(text[2])) return false;
        _implicitFile = (drive && text.Length > 2) || unc || (unix && kind == UriKind.Absolute);
        if (!_implicitFile && colon <= 1) return kind != UriKind.Absolute;
        if (_implicitFile && kind == UriKind.Relative) return true;

        string scheme = _implicitFile ? UriSchemeFile : text.Substring(0, colon).ToLowerInvariant();
        bool file = scheme == UriSchemeFile;
        bool mail = scheme == UriSchemeMailto;
        _hasAuthority = file || (!Opaque(scheme) && HasAuthority(text, colon));
        if (!_hasAuthority && RequiresAuthority(scheme)) return kind != UriKind.Absolute;
        int start = _implicitFile ? 0 : colon + 1;
        if (file)
        {
            int first = start;
            while (first < text.Length && Separator(text[first])) first++;
            int separators = first - start;
            _drive = DrivePrefix(text, first) && (!unix || !_implicitFile);
            if (_drive)
            {
                if (first + 2 >= text.Length || !Separator(text[first + 2])) return false;
                text = "/" + text[first] + ":" + text.Substring(first + 2);
                start = 0;
            }
            else if (_implicitFile)
            {
                if (separators >= 2 && (first == text.Length || text[first] is '?' or '#')) return false;
                start = separators >= 2 ? first : 0;
            }
            else
            {
                if (separators < 2) return kind != UriKind.Absolute;
                start = separators >= 4 && first < text.Length ? first : start + 2;
            }
        }
        else if (_hasAuthority)
        {
            start += 2;
            // An unknown scheme can have a drive's path too: app://c:/data.
            int first = start < text.Length && Separator(text[start]) ? start + 1 : start;
            _drive = !RequiresAuthority(scheme) && DrivePrefix(text, first) &&
                first + 2 < text.Length && Separator(text[first + 2]);
            if (_drive)
            {
                text = "/" + text[first] + ":" + text.Substring(first + 2);
                start = 0;
            }
        }
        if (kind == UriKind.Relative) return false;
        _scheme = scheme;
        EscapeMode mode = CanonicalMode(text, _implicitFile);
        int end = start;
        if (_hasAuthority || mail)
        {
            while (end < text.Length && text[end] != '/' && text[end] != '?' && text[end] != '#' &&
                   !(file && text[end] == '\\')) end++;
            if (!ParseAuthority(text.Substring(start, end - start), mode)) return false;
        }
        else _canonicalHost = true;

        // For a path supplied without file:, all three characters %, ? and #
        // are file name data. Only explicit URIs have a query and fragment.
        int fragment = _implicitFile ? -1 : text.IndexOf('#', end);
        if (fragment < 0) fragment = text.Length;
        else _fragment = "#" + Escape(Unescape(text.Substring(fragment + 1), mode), ":@/?#[]");
        int query = _implicitFile || !HasQuery(scheme) ? -1 : text.IndexOf('?', end, fragment - end);
        if (query < 0) query = fragment;
        else _query = "?" + Escape(Unescape(text.Substring(query + 1, fragment - query - 1), mode, query: true), ":@/?[]");
        string path = text.Substring(end, query - end);
        _bareShare = file && _host.Length != 0 && path.Length == 0;
        if (_implicitFile) path = FileName(path, mode);
        _path = _hasAuthority ? NormalizePath(path, mode) : Escape(Unescape(path, mode), ":@/[]");
        return true;
    }

    private bool ParseAuthority(string authority, EscapeMode mode)
    {
        _port = DefaultPort(_scheme);
        if (authority.Length == 0)
        {
            // ldap:///dc=example leaves the choice of the server to the client.
            if (RequiresAuthority(_scheme) && _scheme != "ldap") return false;
            _hostType = UriHostNameType.Basic;
            _loopback = _canonicalHost = true;
            return true;
        }
        // Browsers end the host at a backslash: in http://a\@b it would be a
        // for one reader and b for another.
        if (authority.IndexOf('\\') >= 0) return false;
        int at = authority.LastIndexOf('@');
        if (at >= 0)
        {
            if (IsFile || _scheme is "net.pipe" or "net.tcp" || authority.IndexOf('@') != at) return false;
            _hasUser = true;
            _user = Escape(Unescape(authority.Substring(0, at), mode), ":[]");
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
        if (port >= 0)
        {
            if (IsFile || _scheme == "net.pipe") return false;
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
        Span<ushort> groups = stackalloc ushort[8];
        // An unknown scheme's host can be any name, such as an app's record
        // number. Only a full dotted address is IPv4 there.
        bool dotted = !IsFile && !RequiresAuthority(_scheme) && _scheme != UriSchemeMailto;
        _hostType = UriHost.Classify(authority, groups, dotted, out uint address, out int scope);
        switch (_hostType)
        {
            case UriHostNameType.Unknown:
                return false;
            case UriHostNameType.IPv4:
                _host = UriHost.FormatIPv4(address);
                _loopback = address >> 24 == 127;
                break;
            case UriHostNameType.IPv6:
                _host = UriHost.FormatIPv6(groups, out _loopback);
                // The zone is part of DnsSafeHost only. The classifier
                // reports its offset inside the brackets.
                if (scope >= 0) _scope = authority.Substring(1 + scope, authority.Length - 2 - scope);
                break;
            default:
                _host = authority.ToLowerInvariant();
                if (_host == "loopback") _host = "localhost";
                _loopback = _host == "localhost";
                break;
        }
        _canonicalHost = authority == _host;
        return true;
    }

    private string NormalizePath(string path, EscapeMode mode)
    {
        if (path.Length == 0) return "/";
        // A '?' can follow the host directly in a scheme without queries,
        // and a backslash in a file URI.
        if (path[0] != '/') path = "/" + (path[0] == '\\' ? path.Substring(1) : path);
        // File and net.* URIs treat encoded separators as directory boundaries.
        path = Unescape(path, mode);
        bool net = _scheme is "net.tcp" or "net.pipe";
        if (IsFile || net)
        {
            path = path.Replace("%2F", "/").Replace("%2f", "/");
            if (_drive || net) path = path.Replace("%5C", "/").Replace("%5c", "/");
        }
        if (RawPath(_scheme)) return Escape(path, ":@/[]");
        if (!IsFile || _drive || _implicitFile && IsUnc || OperatingSystem.IsWindows())
            path = path.Replace('\\', '/');
        return Escape(RemoveDots(path, _drive), ":@/[]");
    }

    // The path starts with a slash.
    private static string RemoveDots(string path, bool drive)
    {
        var parts = path.Split('/');
        int count = 0;
        for (int i = 1; i < parts.Length; i++)
        {
            string part = parts[i];
            if (part == ".." || part == ".")
            {
                if (part == "..") count = UriComponentRules.ParentDepth(count, drive);
                if (i == parts.Length - 1) parts[count++] = "";
            }
            else parts[count++] = part;
        }
        return "/" + string.Join("/", parts, 0, count);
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

    private static bool DisplaySafe(int value) => value >= 32 && value < 127 &&
        ":/?#[]@!$&'()*+,;=%\\".IndexOf((char)value) < 0;

    private static int EscapedByte(string text, int i) =>
        i <= text.Length - 3 && text[i] == '%' && char.IsAsciiHexDigit(text[i + 1]) &&
        char.IsAsciiHexDigit(text[i + 2]) ? Hex((byte)text[i + 1]) * 16 + Hex((byte)text[i + 2]) : -1;

    // RFC 3987 ucschar. Private-use characters are also allowed in a query.
    private static bool DisplayScalar(int scalar, bool query)
    {
        if (scalar < 0xa0) return false;
        if (scalar < 0x10000)
            return scalar <= 0xd7ff || (query && scalar <= 0xf8ff) ||
                scalar is >= 0xf900 and <= 0xfdcf or >= 0xfdf0 and <= 0xffef;
        if ((scalar & 0xffff) >= 0xfffe) return false;
        return scalar < 0xe0000 || (scalar >= 0xe1000 && (query || scalar < 0xf0000));
    }

    // When a URI needs Unicode or unreserved escape normalization,
    // .NET re-escapes display-safe punctuation too, preserving reserved bytes.
    private static EscapeMode CanonicalMode(string text, bool plain = false)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (!char.IsAscii(text[i])) return EscapeMode.Display;
            if (text[i] != '%') continue;
            // .NET doesn't see a '%' in the last two characters of a plain path.
            if (plain && i > text.Length - 3) continue;
            if (i > text.Length - 3 || !char.IsAsciiHexDigit(text[i + 1]) ||
                !char.IsAsciiHexDigit(text[i + 2])) return EscapeMode.Display;
            int value = Hex((byte)text[i + 1]) * 16 + Hex((byte)text[i + 2]);
            if (value >= 128 || Unreserved((char)value)) return EscapeMode.Display;
            i += 2;
        }
        return EscapeMode.Canonical;
    }

    // Leave a malformed sequence escaped, including the original hex case.
    // Decode one complete scalar at a time so a bad prefix can't swallow the next one.
    // Other characters stay as they are, also half of a surrogate pair. But in
    // a URI, a '%' that starts no escape becomes one, and an escape that starts
    // in the two characters after it isn't decoded: %2%46 has no slash in it.
    // A dot is, where .NET lets a .. hide: 100%/%2e%2e is one folder up.
    private static string Unescape(string text, EscapeMode mode, bool query = false) =>
        Unescape(text, mode, query, name: false);

    // The text of a path given without file:. .NET decodes the escapes that
    // stand for ordinary characters, and takes every other '%' for itself.
    private static string FileName(string text, EscapeMode mode) => Unescape(text, mode, query: false, name: true);

    private static unsafe string Unescape(string text, EscapeMode mode, bool query, bool name)
    {
        if (text.IndexOf('%') < 0) return text;
        // Only a '%' that becomes %25 makes the text longer.
        int size = text.Length;
        if (mode != EscapeMode.Data)
            for (int i = 0; i < text.Length; i++)
                if (text[i] == '%' && (name || EscapedByte(text, i) < 0)) size = checked(size + 2);
        char* data = (char*)HeldMemory.Alloc(size, sizeof(char));
        try
        {
            var sink = new Number.Sink(data, size);
            Unescape(ref sink, text, mode, query, name);
            return Number.FromChars(data, sink.Length);
        }
        finally { HeldMemory.Free(data); }
    }

    private static void Unescape(ref Number.Sink sink, string text, EscapeMode mode, bool query = false, bool name = false)
    {
        int kept = -1;
        for (int i = 0; i < text.Length; i++)
        {
            int first = EscapedByte(text, i);
            if (i <= kept && first >= 0 && (name || first != '.'))
            {
                sink.Add(name ? "%25" : "%");
                continue;
            }
            if (first >= 0 && first < 128)
            {
                if (mode == EscapeMode.Data || Unreserved((char)first) ||
                    (mode == EscapeMode.Display && DisplaySafe(first)))
                {
                    sink.Add((char)first);
                    i += 2;
                    continue;
                }
            }
            else if (first >= 0xc2 && first <= 0xf4)
            {
                int width = first < 0xe0 ? 2 : first < 0xf0 ? 3 : 4;
                if (i <= text.Length - 3 * width)
                {
                    int scalar = first & (0x7f >> width);
                    int j = 1;
                    for (; j < width; j++)
                    {
                        int next = EscapedByte(text, i + 3 * j);
                        if (next < 0x80 || next > 0xbf) break;
                        scalar = (scalar << 6) | (next & 63);
                    }
                    int minimum = width == 2 ? 0x80 : width == 3 ? 0x800 : 0x10000;
                    if (j == width && scalar >= minimum && Rune.IsValid(scalar) &&
                        (mode == EscapeMode.Data || DisplayScalar(scalar, query)))
                    {
                        if (scalar >= 0x10000)
                        {
                            sink.Add((char)(0xd7c0 + (scalar >> 10)));
                            scalar = 0xdc00 | (scalar & 0x3ff);
                        }
                        sink.Add((char)scalar);
                        i += 3 * width - 1;
                        continue;
                    }
                }
            }
            sink.Add(text[i]);
            if (mode != EscapeMode.Data && text[i] == '%' && (first < 0 || name))
            {
                sink.Add("25");
                if (first < 0) kept = i + 2;
            }
        }
    }

    private static int Hex(byte c) => c <= '9' ? c - '0' : (c | 32) - 'a' + 10;
}

public class UriBuilder : IHasCollectionHome
{
    private CollectionHome _home = CollectionHome.Here();
    void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);
    private string _scheme = "http", _path = "/", _query = "", _fragment = "";
    private string _host = "localhost", _user = "", _password = "";
    private int _port = -1;
    private Uri? _uri;

    public UriBuilder() { }
    public UriBuilder(string uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        var parsed = new Uri(uri, UriKind.RelativeOrAbsolute);
        Load(parsed.IsAbsoluteUri ? parsed : new Uri("http://" + uri));
    }
    public UriBuilder(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        Load(uri);
    }

    private void Load(Uri uri)
    {
        using var scope = _home.Enter();
        _scheme = uri.Scheme;
        _host = uri.Host;
        _port = uri.Port;
        _path = uri.AbsolutePath;
        _query = uri.Query;
        _fragment = uri.Fragment;
        int colon = uri.UserInfo.IndexOf(':');
        _user = colon < 0 ? uri.UserInfo : uri.UserInfo.Substring(0, colon);
        _password = colon < 0 ? "" : uri.UserInfo.Substring(colon + 1);
    }

    public UriBuilder(string? schemeName, string? hostName)
        : this(schemeName, hostName, -1, "/") { }
    public UriBuilder(string? scheme, string? host, int portNumber)
        : this(scheme, host, portNumber, "/") { }
    public UriBuilder(string? scheme, string? host, int port, string? pathValue)
    {
        Scheme = scheme;
        Host = host;
        Port = port;
        Path = pathValue;
    }
    public UriBuilder(string? scheme, string? host, int port, string? path, string? extraValue)
        : this(scheme, host, port, path)
    {
        if (string.IsNullOrEmpty(extraValue)) return;
        if (extraValue[0] != '?' && extraValue[0] != '#')
            throw new ArgumentException("Expected a query or fragment.", nameof(extraValue));
        int hash = extraValue.IndexOf('#');
        if (hash >= 0 && hash + 1 < extraValue.Length) Fragment = extraValue.Substring(hash);
        int end = hash < 0 ? extraValue.Length : hash;
        if (end > 1) Query = extraValue.Substring(0, end);
    }

    [AllowNull]
    public string Scheme
    {
        get => _scheme;
        set
        {
            using var scope = _home.Enter();
            value ??= "";
            int colon = value.IndexOf(':');
            string scheme = colon < 0 ? value : value.Substring(0, colon);
            if (value.Length != 0 && !Uri.CheckSchemeName(scheme)) throw new ArgumentException();
            _scheme = scheme.ToLowerInvariant();
            _uri = null;
        }
    }

    [AllowNull]
    public string Host
    {
        get => _host;
        set
        {
            value ??= "";
            bool literal = value.IndexOf(':') >= 0;
            bool bracketed = literal && value[0] == '[' && value[value.Length - 1] == ']';
            for (int i = 0; i < value.Length; i++)
            {
                if (bracketed && (i == 0 || i == value.Length - 1)) continue;
                if ("/\\?#@[]".IndexOf(value[i]) >= 0)
                    throw new ArgumentException("Invalid host.", nameof(value));
            }
            using var scope = _home.Enter();
            _host = literal && !bracketed ? "[" + value + "]" : value;
            _uri = null;
        }
    }

    [AllowNull]
    public string UserName
    {
        get => _user;
        set { _user = value ?? ""; _uri = null; }
    }
    [AllowNull]
    public string Password
    {
        get => _password;
        set { _password = value ?? ""; _uri = null; }
    }
    public int Port
    {
        get => _port;
        set
        {
            if (value < -1 || value > 65535) throw new ArgumentOutOfRangeException(nameof(value));
            _port = value;
            _uri = null;
        }
    }
    [AllowNull]
    public string Path
    {
        get => _path;
        set
        {
            using var scope = _home.Enter();
            _path = string.IsNullOrEmpty(value) ? "/" : Uri.Escape(value.Replace('\\', '/'), ":@/[]");
            _uri = null;
        }
    }
    [AllowNull]
    public string Query
    {
        get => _query;
        set
        {
            using var scope = _home.Enter();
            _query = string.IsNullOrEmpty(value) ? "" : value[0] == '?' ? value : "?" + value;
            _uri = null;
        }
    }
    [AllowNull]
    public string Fragment
    {
        get => _fragment;
        set
        {
            using var scope = _home.Enter();
            _fragment = string.IsNullOrEmpty(value) ? "" : value[0] == '#' ? value : "#" + value;
            _uri = null;
        }
    }

    public Uri Uri
    {
        get
        {
            if (_uri != null) return _uri;
            // Parsing also normalizes the builder's fields. Keep the
            // result in the builder's allocator across temporary scopes.
            using var scope = _home.Enter();
            var uri = new Uri(ToString());
            Load(uri);
            return _uri = uri;
        }
    }

    public override bool Equals(object? rparam) => rparam is not null && Uri.Equals(rparam.ToString());
    public override int GetHashCode() => Uri.GetHashCode();

    private static string EscapeUser(string value) =>
        value.Replace("@", "%40").Replace("/", "%2F").Replace("\\", "%5C")
            .Replace("?", "%3F").Replace("#", "%23");

    public override string ToString()
    {
        if (UserName.Length == 0 && Password.Length != 0) throw new UriFormatException();
        string user = UserName.Length == 0 ? "" : EscapeUser(UserName) +
            (Password.Length == 0 ? "" : ":" + EscapeUser(Password)) + "@";
        bool authority = Uri.RequiresAuthority(Scheme) || Scheme == Uri.UriSchemeFile ||
            (Host.Length > 0 && !Uri.Opaque(Scheme));
        return (Scheme.Length == 0 ? "" : Scheme + (authority ? "://" : ":")) + user + Host +
            (Port < 0 || Host.Length == 0 ? "" : ":" + Port.ToString()) +
            (Host.Length == 0 || Path.Length == 0 || Path[0] == '/' ? "" : "/") + Path + Query + Fragment;
    }
}
