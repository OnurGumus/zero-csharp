using System.Diagnostics.CodeAnalysis;

namespace System;

public enum UriPartial { Scheme, Authority, Path, Query }

public partial class Uri
{
    public string IdnHost => HostNameType == UriHostNameType.Dns ? UriHost.Ascii(_host) : DnsSafeHost;

    public string[] Segments
    {
        get
        {
            Absolute();
            int count = 0;
            for (int i = 0; i < _path.Length; i++)
                if (_path[i] == '/' || i == _path.Length - 1) count++;
            var segments = new string[count];
            int start = 0;
            for (int i = 0; i < count; i++)
            {
                int end = _path.IndexOf('/', start);
                int next = end < 0 ? _path.Length : end + 1;
                segments[i] = _path.Substring(start, next - start);
                start = next;
            }
            return segments;
        }
    }

    public string GetLeftPart(UriPartial part)
    {
        Absolute();
        return part switch
        {
            UriPartial.Scheme => Scheme + Delimiter,
            UriPartial.Authority => !_hasAuthority || _drive ? "" : Origin,
            UriPartial.Path => Origin + _path,
            UriPartial.Query => Origin + _path + Query,
            _ => throw new ArgumentException("The subcomponent, " + ((int)part).ToString() +
                ", of this uri is not valid.", nameof(part))
        };
    }

    public static bool TryCreate(Uri? baseUri, Uri? relativeUri, [NotNullWhen(true)] out Uri? result)
    {
        result = null;
        if (baseUri is null || !baseUri.IsAbsoluteUri || relativeUri is null) return false;
        if (!relativeUri.IsAbsoluteUri) return TryCreate(baseUri, relativeUri.OriginalString, out result);
        result = relativeUri;
        return true;
    }

    public bool IsBaseOf(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!IsAbsoluteUri) return false;
        if (!uri.IsAbsoluteUri)
        {
            if (!TryCreate(this, uri, out var absolute)) return false;
            uri = absolute;
        }
        // A bare mail address is the last component. Once a slash follows
        // it, the host and port belong to the directory being compared.
        int length = _path.LastIndexOf('/') + 1;
        bool compareServer = _hasAuthority || (_scheme == UriSchemeMailto && length != 0);
        if (compareServer ? !SameServer(uri) : _scheme != uri._scheme) return false;
        if (uri._path.Length < length) return false;
        if (_drive || IsUnc)
            return string.Compare(_path, 0, uri._path, 0, length, StringComparison.OrdinalIgnoreCase) == 0;
        return SamePrefix(_path, uri._path, length);
    }

    public static bool IsWellFormedUriString(string? uriString, UriKind uriKind) =>
        TryCreate(uriString, uriKind, out var uri) && uri.IsWellFormedOriginalString();

    public bool IsWellFormedOriginalString()
    {
        if (_implicitFile) return false;
        string text = IsAbsoluteUri ? TrimSpace(OriginalString) : OriginalString;
        int start = IsAbsoluteUri ? _scheme.Length + 1 : 0;
        bool filePath = IsAbsoluteUri && IsFile;
        if (filePath)
        {
            int firstName = start;
            while (firstName < text.Length && text[firstName] == '/') firstName++;
            int slashes = firstName - start;
            if (slashes < 2 || (_drive && slashes != 3)) return false;
            // Extra slashes before a name are repaired into a UNC authority.
            if (slashes > 3 && firstName < text.Length && text[firstName] is not ('?' or '#')) return false;
        }
        bool first = !IsAbsoluteUri, fragment = false;
        int bracket = _hostType == UriHostNameType.IPv6 ? text.IndexOf('[') : -1;
        int close = bracket < 0 ? -1 : text.IndexOf(']', bracket);
        for (int i = start; i < text.Length; i++)
        {
            char c = text[i];
            if (i == bracket || i == close) continue;
            if (c == '?' && !fragment && !HasQuery(_scheme)) return false;
            if (c is '?' or '#') filePath = false;
            if (c == '%')
            {
                int escaped = EscapedByte(text, i);
                if (escaped < 0 && !(i > bracket && i < close)) return false;
                if (filePath && escaped is '/' or '\\') return false;
                if (i >= close) i += 2;
            }
            else if (c == '#')
            {
                if (!IsAbsoluteUri || fragment) return false;
                fragment = true;
            }
            else if (c == '/' || c == '?') first = false;
            else if (c == ':' && first) return false;
            else if (char.IsAscii(c))
            {
                if (!Unreserved(c) && "!$&'()*+,;=:@".IndexOf(c) < 0) return false;
            }
            else if (!IsAbsoluteUri) return false;
        }
        return true;
    }
}
