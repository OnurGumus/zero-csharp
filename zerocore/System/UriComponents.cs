using System.Text;

namespace System;

[Flags]
public enum UriComponents
{
    Scheme = 1,
    UserInfo = 2,
    Host = 4,
    Port = 8,
    Path = 16,
    Query = 32,
    Fragment = 64,
    StrongPort = 128,
    NormalizedHost = 256,
    KeepDelimiter = 1 << 30,
    SerializationInfoString = int.MinValue,
    SchemeAndServer = Scheme | Host | Port,
    HostAndPort = Host | StrongPort,
    StrongAuthority = UserInfo | Host | StrongPort,
    PathAndQuery = Path | Query,
    HttpRequestUrl = SchemeAndServer | PathAndQuery,
    AbsoluteUri = HttpRequestUrl | UserInfo | Fragment
}

public enum UriFormat { UriEscaped = 1, Unescaped, SafeUnescaped }

public partial class Uri
{
    public string GetComponents(UriComponents components, UriFormat format)
    {
        bool serialize = components == UriComponents.SerializationInfoString;
        if ((int)components < 0 && !serialize)
            throw new ArgumentOutOfRangeException(nameof(components));
        if ((uint)format > 3) throw new ArgumentOutOfRangeException(nameof(format));
        if (!IsAbsoluteUri)
        {
            if (!serialize) throw new InvalidOperationException("A relative URI has no components.");
            return format switch
            {
                UriFormat.UriEscaped => Escape(Unescape(OriginalString, CanonicalMode(OriginalString)), ":@/?#[]"),
                UriFormat.Unescaped => UnescapeDataString(OriginalString),
                UriFormat.SafeUnescaped => SafeRelative(OriginalString),
                _ => throw new ArgumentOutOfRangeException(nameof(format))
            };
        }

        UriComponents parts = serialize ? UriComponents.AbsoluteUri : components;
        int port = UriComponentRules.SelectPort(parts, _port, IsDefaultPort);
        // .NET returns direct scheme, canonical host and port values
        // even for format zero. Formatting other fields requires a mode.
        // Single components omit their separators. KeepDelimiter and
        // combinations use the delimiters even for an empty query or fragment.
        switch (parts)
        {
            case UriComponents.Scheme: return _scheme;
            case UriComponents.Host when _canonicalHost || format != 0: return _host;
            case UriComponents.Port:
            case UriComponents.StrongPort: return port < 0 ? "" : port.ToString();
        }
        if (format == 0) throw new ArgumentOutOfRangeException(nameof(format));
        switch (parts)
        {
            case UriComponents.UserInfo: return FormatPart(_user, format);
            case UriComponents.Path: return FormatPart(_hasAuthority ? _path.Substring(1) : _path, format);
            case UriComponents.Query: return FormatPart(_query.Length == 0 ? "" : _query.Substring(1), format, query: true);
            case UriComponents.Fragment: return FormatPart(_fragment.Length == 0 ? "" : _fragment.Substring(1), format);
        }
        var result = new StringBuilder();
        if ((parts & UriComponents.Scheme) != 0) result.Append(_scheme).Append(Delimiter);
        if ((parts & UriComponents.UserInfo) != 0 && _hasUser)
            result.Append(FormatPart(_user, format)).Append('@');
        if ((parts & UriComponents.NormalizedHost) != 0)
            result.Append(UriHost.Normalized(_host));
        else if ((parts & UriComponents.Host) != 0)
        {
            if (serialize && _scope.Length != 0)
                result.Append(_host, 0, _host.Length - 1).Append(_scope).Append(']');
            else result.Append(_host);
        }
        if (port >= 0) result.Append(':').Append(port);
        if ((parts & UriComponents.Path) != 0) result.Append(FormatPart(_path, format));
        if ((parts & UriComponents.Query) != 0) result.Append(FormatPart(_query, format, query: true));
        if ((parts & UriComponents.Fragment) != 0) result.Append(FormatPart(_fragment, format));
        return result.ToString();
    }

    // Relative references have no parsed fields. Escape literal
    // controls and stray percent signs before safe unescaping.
    private static string SafeRelative(string text)
    {
        StringBuilder? escaped = null;
        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '%')
            {
                if (i <= text.Length - 3 && char.IsAsciiHexDigit(text[i + 1]) &&
                    char.IsAsciiHexDigit(text[i + 2])) continue;
            }
            else if (c >= 32 && c != 127) continue;
            escaped ??= new StringBuilder();
            escaped.Append(text, start, i - start).Append('%').Append(((int)c).ToString("X2"));
            start = i + 1;
        }
        if (escaped != null) text = escaped.Append(text, start, text.Length - start).ToString();
        return Unescape(text, EscapeMode.Display);
    }

    private static string FormatPart(string text, UriFormat format, bool query = false) =>
        format == UriFormat.UriEscaped ? text :
        Unescape(text, format == UriFormat.Unescaped ? EscapeMode.Data : EscapeMode.Display, query);

    // Compare escaped paths so an encoded slash never becomes a separator.
    public Uri MakeRelativeUri(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        Absolute();
        uri.Absolute();
        if (!SameServer(uri)) return uri;

        if (uri._drive && (!_drive || char.ToUpperInvariant(_path[1]) != char.ToUpperInvariant(uri._path[1])))
            return new Uri(uri.PathAndQuery + uri.Fragment, UriKind.Relative);

        string target = uri._path;
        var result = new StringBuilder();
        bool ignoreCase = _drive || IsUnc;
        if (!_path.Equals(target, ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            int start = 0;
            for (int i = 0; i < _path.Length && i < target.Length; i++)
            {
                if (_path[i] != target[i] && (!ignoreCase ||
                    char.ToUpperInvariant(_path[i]) != char.ToUpperInvariant(target[i]))) break;
                if (target[i] == '/') start = i + 1;
            }
            for (int i = start; i < _path.Length; i++)
                if (_path[i] == '/') result.Append("../");

            // An empty path would keep the base file. A colon in the
            // first segment would give the reference a scheme.
            if (result.Length == 0)
            {
                if (start == target.Length) result.Append("./");
                for (int i = start; i < target.Length && target[i] != '/'; i++)
                    if (target[i] == ':') { result.Append("./"); break; }
            }
            result.Append(target, start, target.Length - start);
        }
        result.Append(uri._query).Append(uri._fragment);
        return new Uri(result.ToString(), UriKind.Relative);
    }

    private bool SameServer(Uri other) =>
        _scheme == other._scheme && _host == other._host && _port == other._port &&
        _hasAuthority == other._hasAuthority;

    public static bool operator ==(Uri? left, Uri? right) =>
        ReferenceEquals(left, right) || (left is not null && left.Equals(right));

    public static bool operator !=(Uri? left, Uri? right) => !(left == right);

    public override bool Equals(object? comparand)
    {
        if (comparand is string text)
            return IsAbsoluteUri ? TryCreate(text, UriKind.Absolute, out var uri) && Equals(uri)
                : OriginalString == text;
        return comparand is Uri other && Equals(other);
    }

    public bool Equals(Uri? other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other is null || IsAbsoluteUri != other.IsAbsoluteUri) return false;
        if (!IsAbsoluteUri) return OriginalString == other.OriginalString;
        if (!SameServer(other) || _drive != other._drive) return false;
        if (_scheme == UriSchemeMailto && !SamePart(_user, other._user)) return false;
        if (_drive || IsUnc)
            return _path.Equals(other._path, StringComparison.OrdinalIgnoreCase) &&
                _query.Equals(other._query, StringComparison.OrdinalIgnoreCase);
        return SamePart(_path, other._path) && SamePart(_query, other._query);
    }

    public override int GetHashCode()
    {
        if (!IsAbsoluteUri) return OriginalString.GetHashCode();
        int parts = _drive || IsUnc
            ? HashCode.Combine(_path.GetHashCode(StringComparison.OrdinalIgnoreCase),
                _query.GetHashCode(StringComparison.OrdinalIgnoreCase))
            : HashCode.Combine(PartHash(_path), PartHash(_query));
        if (_scheme == UriSchemeMailto) parts = HashCode.Combine(PartHash(_user), parts);
        return HashCode.Combine(_scheme, _host, _port, parts);
    }

    // Canonical paths and queries already normalize unreserved and Unicode
    // escapes. Compare the remaining display-safe escapes without allocating
    // decoded strings. Reserved escapes such as %2f and %2F stay distinct.
    private static char IdentityChar(string text, int index)
    {
        char c = text[index];
        if (c < 'a' || c > 'f' || index < 2 || text[index - 2] != '%') return c;
        int value = Hex((byte)text[index - 1]) * 16 + Hex((byte)c);
        return DisplaySafe(value) ? (char)(c - 32) : c;
    }

    private static bool SamePart(string a, string b) =>
        a == b || (a.Length == b.Length && SamePrefix(a, b, a.Length));

    private static bool SamePrefix(string a, string b, int length)
    {
        for (int i = 0; i < length; i++)
            if (IdentityChar(a, i) != IdentityChar(b, i)) return false;
        return true;
    }

    private static int PartHash(string text)
    {
        if (text.IndexOf('%') < 0) return text.GetHashCode();
        var hash = new HashCode();
        for (int i = 0; i < text.Length; i++) hash.Add(IdentityChar(text, i));
        return hash.ToHashCode();
    }
}
