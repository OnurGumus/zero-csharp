// Name constraints (RFC 5280 4.2.1.10): a CA certificate can say which names
// the certificates under it may have (permitted subtrees) and which they may
// not (excluded subtrees). A company's private root limited to its own domain
// is the usual case. Without the check, such a root could vouch for any site.
//
// Checked as OpenSSL checks them (x509_vfy.c check_name_constraints and
// v3_ncons.c), since that is what .NET on Linux reports:
//
// - Every certificate in the path is checked against the constraints of every
//   certificate above it, the trusted root included. A self-issued
//   certificate other than the leaf isn't checked (a key rollover).
// - The subject (as a directoryName), the subject's e-mail attributes (as
//   rfc822Names) and every subject alternative name are checked. A name is
//   checked only against subtrees of its own kind; if there are permitted
//   subtrees of that kind, one must match, and no excluded one may.
// - The leaf's common names are checked as DNS names too when it has no DNS
//   alternative name, but only those that look like a DNS name with two or
//   more labels.
// - DNS names match a subtree's name or any name under it ("example.com"
//   matches "www.example.com"; ".example.com" only the names under it),
//   ignoring ASCII case. E-mail addresses match a whole address (local part
//   case-sensitive), a host, or with a leading '.' any host under it. URIs
//   match by the host OpenSSL's URL parser finds (no user information, up to
//   ':', '/', '?' or '#'), as DNS names do. IP addresses match by address
//   and mask. Directory names match when the subtree's name is a prefix of
//   the subject, both in OpenSSL's canonical form: strings as UTF-8,
//   lowercase ASCII, spaces trimmed and runs of spaces made one.
// - What .NET reports: a name outside the permitted subtrees is
//   HasNotPermittedNameConstraint, one inside an excluded subtree
//   HasExcludedNameConstraint, a subtree with a minimum or maximum, or of a
//   kind there is no matching rule for (otherName, x400Address, ediPartyName,
//   registeredID), HasNotSupportedNameConstraint, and a name that can't be
//   read for the comparison (an e-mail without '@', a URI without "//host",
//   an IP address that isn't 4 or 16 bytes) InvalidNameConstraints. The flag
//   goes on the certificate whose name broke the rule.
//
// Differs from .NET: name constraints that can't be read make every
// certificate under them InvalidNameConstraints (OpenSSL reports an invalid
// extension); an SmtpUTF8Mailbox alternative name (an internationalized
// e-mail address) under e-mail subtrees is refused as
// HasNotSupportedNameConstraint, where OpenSSL compares it; and a certificate
// with more names times constraints than OpenSSL's limit (2^20), which OpenSSL
// reports as an unspecified error, is refused the same way.

#nullable enable annotations
using System;
using System.Security.Cryptography;

namespace System.Security.Cryptography.X509Certificates;

internal static class NameConstraints
{
    enum Result { Ok, NotPermitted, Excluded, NotSupported, BadSyntax }

    // GeneralName kinds: the context tag numbers.
    const int OtherName = 0, Rfc822Name = 1, DnsName = 2, DirectoryName = 4, Uri = 6, IPAddress = 7;

    const int MaxChecks = 1 << 20; // OpenSSL's NAME_CHECK_MAX

    // 1.3.6.1.5.5.7.8.9, id-on-SmtpUTF8Mailbox
    static ReadOnlySpan<byte> SmtpUtf8Mailbox => [0x2b, 0x06, 0x01, 0x05, 0x05, 0x07, 0x08, 0x09];

    /// <summary>
    /// Checks each certificate of the path (leaf first) against the name
    /// constraints of every certificate above it, and adds what it finds to
    /// that certificate's flags.
    /// </summary>
    internal static void Check(X509Certificate2[] path, int count, X509ChainStatusFlags[] flags)
    {
        bool any = false;
        for (int j = 1; j < count; j++)
            any |= path[j].HasNameConstraints;
        if (!any)
            return;
        for (int i = count - 2; i >= 0; i--)
        {
            X509Certificate2 x = path[i];
            byte[]? subject = Canonical(x.SubjectEncoded);
            if (i != 0 && subject != null && Canonical(x.IssuerEncoded) is byte[] issuer && Same(subject, issuer))
                continue; // self-issued: not checked
            for (int j = count - 1; j > i; j--)
            {
                if (!path[j].HasNameConstraints)
                    continue;
                if (!path[j].NameConstraintsReadable)
                {
                    flags[i] |= X509ChainStatusFlags.InvalidNameConstraints;
                    continue;
                }
                ReadOnlySpan<byte> nc = path[j].NameConstraintsEncoded;
                // Each directory-name subtree in canonical form, made once
                // (on first use) for every name compared with it.
                byte[][] bases = new byte[CountSubtrees(nc, 0) + CountSubtrees(nc, 1)][];
                Result r = subject == null ? Result.BadSyntax : CheckNames(x, subject, nc, bases);
                if (r == Result.Ok && i == 0 && !HasDnsName(x.SubjectAlternativeNames))
                    r = CheckCommonNames(x, nc, bases);
                flags[i] |= ToFlag(r);
            }
        }
    }

    static X509ChainStatusFlags ToFlag(Result r) => r switch
    {
        Result.Ok => X509ChainStatusFlags.NoError,
        Result.NotPermitted => X509ChainStatusFlags.HasNotPermittedNameConstraint,
        Result.Excluded => X509ChainStatusFlags.HasExcludedNameConstraint,
        Result.BadSyntax => X509ChainStatusFlags.InvalidNameConstraints,
        _ => X509ChainStatusFlags.HasNotSupportedNameConstraint,
    };

    // OpenSSL's NAME_CONSTRAINTS_check: the subject, its e-mail attributes,
    // then the alternative names; the first broken rule is the answer.
    static Result CheckNames(X509Certificate2 x, byte[] subject, ReadOnlySpan<byte> nc, byte[][] bases)
    {
        int subjectEntries = CountEntries(x.SubjectEncoded);
        int names = subjectEntries + CountElements(x.SubjectAlternativeNames);
        int constraints = CountSubtrees(nc, 0) + CountSubtrees(nc, 1);
        if (names > 0 && constraints > MaxChecks / names)
            return Result.NotSupported;

        if (subjectEntries > 0)
        {
            Result r = Match(DirectoryName, subject, default, nc, bases);
            if (r != Result.Ok)
                return r;
            DerReader outer = new DerReader(x.SubjectEncoded);
            DerReader rdns = outer.ReadSequence();
            while (rdns.HasData)
            {
                DerReader set = new DerReader(rdns.Read(DerReader.Set));
                while (set.HasData)
                {
                    DerReader attribute = set.ReadSequence();
                    ReadOnlySpan<byte> oid = attribute.ReadOid();
                    ReadOnlySpan<byte> value = attribute.ReadAny(out int tag, out _);
                    if (attribute.Failed || !DerReader.Same(oid, DistinguishedName.Email))
                        continue;
                    if (tag != DerReader.Ia5String)
                        return Result.BadSyntax;
                    r = Match(Rfc822Name, value, default, nc, bases);
                    if (r != Result.Ok)
                        return r;
                }
            }
        }

        DerReader list = new DerReader(x.SubjectAlternativeNames);
        while (list.HasData)
        {
            ReadOnlySpan<byte> value = list.ReadAny(out int tag, out _);
            int kind = tag & 0x1F;
            ReadOnlySpan<byte> otherType = default;
            if (kind == OtherName)
            {
                DerReader other = new DerReader(value);
                otherType = other.ReadOid();
                if (DerReader.Same(otherType, SmtpUtf8Mailbox))
                {
                    // Compared as an e-mail address by OpenSSL; refused here
                    // when there are e-mail subtrees to compare it with.
                    if (HasSubtrees(nc, Rfc822Name))
                        return Result.NotSupported;
                    continue;
                }
            }
            Result r;
            if (kind == DirectoryName)
            {
                // [4] holds a Name, compared in canonical form as the subject is.
                byte[]? canonical = Canonical(value);
                r = canonical == null ? Result.BadSyntax : Match(kind, canonical, default, nc, bases);
            }
            else
            {
                r = Match(kind, value, otherType, nc, bases);
            }
            if (r != Result.Ok)
                return r;
        }
        return Result.Ok;
    }

    // OpenSSL's NAME_CONSTRAINTS_check_CN: the common names that look like DNS names.
    static Result CheckCommonNames(X509Certificate2 x, ReadOnlySpan<byte> nc, byte[][] bases)
    {
        DerReader outer = new DerReader(x.SubjectEncoded);
        DerReader rdns = outer.ReadSequence();
        while (rdns.HasData)
        {
            DerReader set = new DerReader(rdns.Read(DerReader.Set));
            while (set.HasData)
            {
                DerReader attribute = set.ReadSequence();
                ReadOnlySpan<byte> oid = attribute.ReadOid();
                ReadOnlySpan<byte> value = attribute.ReadAny(out int tag, out _);
                if (attribute.Failed || !DerReader.Same(oid, DistinguishedName.CommonName))
                    continue;
                byte[]? utf8 = ToUtf8(tag, value);
                if (utf8 == null)
                    return Result.BadSyntax;
                int length = utf8.Length;
                while (length > 0 && utf8[length - 1] == 0)
                    length--; // trailing NULs some CAs put in
                ReadOnlySpan<byte> name = new ReadOnlySpan<byte>(utf8, 0, length);
                if (name.IndexOf((byte)0) >= 0)
                    return Result.BadSyntax;
                if (!LooksLikeDnsName(name))
                    continue;
                Result r = Match(DnsName, name, default, nc, bases);
                if (r != Result.Ok)
                    return r;
            }
        }
        return Result.Ok;
    }

    // OpenSSL's cn2dnsid: letters, digits, '_', inner '-' and '.', with no
    // '-' or '.' next to a '.', and at least two labels.
    static bool LooksLikeDnsName(ReadOnlySpan<byte> s)
    {
        bool dns = false;
        for (int i = 0; i < s.Length; i++)
        {
            byte c = s[i];
            if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_')
                continue;
            if (i > 0 && i < s.Length - 1)
            {
                if (c == '-')
                    continue;
                if (c == '.' && s[i + 1] != '.' && s[i - 1] != '-' && s[i + 1] != '-')
                {
                    dns = true;
                    continue;
                }
            }
            return false;
        }
        return dns;
    }

    // OpenSSL's nc_match: subtrees of the name's kind only.
    static Result Match(int kind, ReadOnlySpan<byte> name, ReadOnlySpan<byte> otherType, ReadOnlySpan<byte> nc,
        byte[][] bases)
    {
        DerReader outer = new DerReader(nc);
        DerReader constraints = outer.ReadSequence();
        int match = 0; // 0: no subtree of this kind, 1: none matched yet, 2: matched
        int k = -1;    // the subtree's place, permitted then excluded
        // What an e-mail address or a URI is split into, once per name,
        // not once per subtree: a peer's chain may hold thousands of them.
        int emailAt = kind == Rfc822Name ? name.LastIndexOf((byte)'@') : -1;
        ReadOnlySpan<byte> uriHost = default;
        bool uriRead = kind == Uri && UriHost(name, out uriHost);
        if (constraints.TryRead(DerReader.Context(0), out ReadOnlySpan<byte> permitted))
        {
            DerReader subtrees = new DerReader(permitted);
            while (subtrees.HasData)
            {
                k++;
                if (!ReadSubtree(ref subtrees, kind, otherType, out ReadOnlySpan<byte> b, out bool minMax))
                    continue;
                if (minMax)
                    return Result.NotSupported;
                if (match == 2)
                    continue;
                match = 1;
                Result r = MatchOne(kind, name, b, bases, k, emailAt, uriRead, uriHost);
                if (r == Result.Ok)
                    match = 2;
                else if (r != Result.NotPermitted)
                    return r;
            }
        }
        if (match == 1)
            return Result.NotPermitted;
        if (constraints.TryRead(DerReader.Context(1), out ReadOnlySpan<byte> excluded))
        {
            DerReader subtrees = new DerReader(excluded);
            while (subtrees.HasData)
            {
                k++;
                if (!ReadSubtree(ref subtrees, kind, otherType, out ReadOnlySpan<byte> b, out bool minMax))
                    continue;
                if (minMax)
                    return Result.NotSupported;
                Result r = MatchOne(kind, name, b, bases, k, emailAt, uriRead, uriHost);
                if (r == Result.Ok)
                    return Result.Excluded;
                if (r != Result.NotPermitted)
                    return r;
            }
        }
        return Result.Ok;
    }

    // The next GeneralSubtree; true if its base is of this kind (and for an
    // otherName, of the same type). minMax: it has a minimum other than 0, or
    // a maximum, which OpenSSL doesn't support.
    static bool ReadSubtree(ref DerReader subtrees, int kind, ReadOnlySpan<byte> otherType,
        out ReadOnlySpan<byte> baseName, out bool minMax)
    {
        DerReader subtree = subtrees.ReadSequence();
        baseName = subtree.ReadAny(out int tag, out _);
        minMax = false;
        if (subtree.TryRead(DerReader.ContextPrimitive(0), out ReadOnlySpan<byte> minimum))
            minMax = !(minimum.Length == 1 && minimum[0] == 0);
        if (subtree.PeekTag() == DerReader.ContextPrimitive(1))
            minMax = true;
        if ((tag & 0x1F) != kind || subtree.Failed)
            return false;
        if (kind == OtherName)
        {
            DerReader other = new DerReader(baseName);
            if (!DerReader.Same(other.ReadOid(), otherType))
                return false;
        }
        return true;
    }

    // OpenSSL's nc_match_single.
    static Result MatchOne(int kind, ReadOnlySpan<byte> name, ReadOnlySpan<byte> baseName, byte[][] bases, int k,
        int emailAt, bool uriRead, ReadOnlySpan<byte> uriHost)
    {
        switch (kind)
        {
            case Rfc822Name: return MatchEmail(name, emailAt, baseName);
            case DnsName: return MatchDns(name, baseName);
            case Uri: return uriRead ? MatchUriHost(uriHost, baseName) : Result.BadSyntax;
            case IPAddress: return MatchAddress(name, baseName);
            case DirectoryName:
            {
                byte[] b = bases[k] ??= Canonical(baseName) ?? Array.Empty<byte>();
                if (b.Length == 0 && !IsEmptyName(baseName))
                    return Result.BadSyntax;
                return b.Length <= name.Length && name.Slice(0, b.Length).SequenceEqual(b)
                    ? Result.Ok : Result.NotPermitted;
            }
            default: return Result.NotSupported;
        }
    }

    // nc_dns
    static Result MatchDns(ReadOnlySpan<byte> dns, ReadOnlySpan<byte> b)
    {
        if (b.IsEmpty)
            return Result.Ok;
        if (dns.Length < b.Length)
            return Result.NotPermitted;
        // Labels may be added on the left: "www.example.com" is under
        // "example.com", "badexample.com" isn't.
        if (dns.Length > b.Length)
        {
            if (b[0] != '.' && dns[dns.Length - b.Length - 1] != '.')
                return Result.NotPermitted;
            dns = dns.Slice(dns.Length - b.Length);
        }
        return SameIgnoringCase(dns, b) ? Result.Ok : Result.NotPermitted;
    }

    // nc_email
    static Result MatchEmail(ReadOnlySpan<byte> email, int emailAt, ReadOnlySpan<byte> b)
    {
        int baseAt = b.LastIndexOf((byte)'@');
        if (emailAt < 0)
            return Result.BadSyntax;
        if (baseAt < 0 && b.Length > 0 && b[0] == '.')
        {
            return email.Length > b.Length && SameIgnoringCase(email.Slice(email.Length - b.Length), b)
                ? Result.Ok : Result.NotPermitted;
        }
        ReadOnlySpan<byte> baseHost = b;
        if (baseAt >= 0)
        {
            if (baseAt != 0)
            {
                if (baseAt != emailAt)
                    return Result.NotPermitted;
                if (b.Slice(0, baseAt).IndexOf((byte)0) >= 0 || email.Slice(0, emailAt).IndexOf((byte)0) >= 0)
                    return Result.BadSyntax;
                if (!b.Slice(0, baseAt).SequenceEqual(email.Slice(0, emailAt)))
                    return Result.NotPermitted; // the local part is case-sensitive
            }
            baseHost = b.Slice(baseAt + 1);
        }
        ReadOnlySpan<byte> emailHost = email.Slice(emailAt + 1);
        return SameIgnoringCase(baseHost, emailHost) ? Result.Ok : Result.NotPermitted;
    }

    // nc_uri: the host OpenSSL's URL parser (http_lib.c OSSL_parse_url) finds,
    // compared as a DNS name is, or with a leading '.' any host under it.
    static Result MatchUriHost(ReadOnlySpan<byte> host, ReadOnlySpan<byte> b)
    {
        if (b.Length > 0 && b[0] == '.')
        {
            return host.Length > b.Length && SameIgnoringCase(host.Slice(host.Length - b.Length), b)
                ? Result.Ok : Result.NotPermitted;
        }
        return SameIgnoringCase(host, b) ? Result.Ok : Result.NotPermitted;
    }

    // OSSL_parse_url as nc_uri uses it in OpenSSL 3.5.5 (what .NET's Linux
    // images have): "scheme://[userinfo@]host[:port]" then nothing or '/',
    // '?' or '#'. The text ends at a NUL (strndup). The userinfo runs to the
    // first '@' anywhere after "://"; the host to the first of ':', '/', '?'
    // and '#'; an IPv6 host is "[...]". False where OpenSSL's parse fails or
    // there is no scheme. (OpenSSL 3.6 looks for '@' only before the path.)
    static bool UriHost(ReadOnlySpan<byte> uri, out ReadOnlySpan<byte> host)
    {
        host = default;
        int nul = uri.IndexOf((byte)0);
        if (nul >= 0)
            uri = uri.Slice(0, nul);
        int schemeEnd = uri.IndexOf("://"u8);
        if (schemeEnd <= 0)
            return false; // no "://" (no scheme), or an empty scheme
        ReadOnlySpan<byte> rest = uri.Slice(schemeEnd + 3);
        int at = rest.IndexOf((byte)'@');
        if (at >= 0)
            rest = rest.Slice(at + 1);
        int hostEnd;
        if (rest.Length > 0 && rest[0] == '[')
        {
            int close = rest.Slice(1).IndexOf((byte)']');
            if (close < 0)
                return false;
            hostEnd = close + 2;
        }
        else
        {
            hostEnd = rest.IndexOfAny(":/?#"u8);
            if (hostEnd < 0)
                hostEnd = rest.Length;
        }
        host = rest.Slice(0, hostEnd);
        ReadOnlySpan<byte> after = rest.Slice(hostEnd);
        if (after.Length > 0 && after[0] == ':')
        {
            // A decimal port up to 65535, right after the ':'.
            int digits = 0, port = 0;
            while (digits < after.Length - 1 && after[1 + digits] >= '0' && after[1 + digits] <= '9')
            {
                port = Math.Min(port * 10 + (after[1 + digits] - '0'), 65536);
                digits++;
            }
            if (digits == 0 || port > 65535)
                return false;
            after = after.Slice(1 + digits);
        }
        return after.IsEmpty || after[0] == '/' || after[0] == '?' || after[0] == '#';
    }

    // nc_ip: base is an address and a mask of the same length.
    static Result MatchAddress(ReadOnlySpan<byte> address, ReadOnlySpan<byte> b)
    {
        if (address.Length != 4 && address.Length != 16)
            return Result.BadSyntax;
        if (b.Length != 8 && b.Length != 32)
            return Result.BadSyntax;
        if (address.Length * 2 != b.Length)
            return Result.NotPermitted;
        ReadOnlySpan<byte> mask = b.Slice(address.Length);
        for (int i = 0; i < address.Length; i++)
            if ((address[i] & mask[i]) != (b[i] & mask[i]))
                return Result.NotPermitted;
        return Result.Ok;
    }

    static bool SameIgnoringCase(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        if (a.Length != b.Length)
            return false;
        for (int i = 0; i < a.Length; i++)
            if (Lower(a[i]) != Lower(b[i]))
                return false;
        return true;
    }

    static byte Lower(byte c) => c >= 'A' && c <= 'Z' ? (byte)(c + 32) : c;

    static bool Same(byte[] a, byte[] b) => new ReadOnlySpan<byte>(a).SequenceEqual(b);

    static bool HasDnsName(ReadOnlySpan<byte> names)
    {
        DerReader list = new DerReader(names);
        while (list.HasData)
        {
            list.ReadAny(out int tag, out _);
            if (tag == DerReader.ContextPrimitive(DnsName))
                return true;
        }
        return false;
    }

    static bool HasSubtrees(ReadOnlySpan<byte> nc, int kind)
    {
        DerReader outer = new DerReader(nc);
        DerReader constraints = outer.ReadSequence();
        while (constraints.HasData)
        {
            DerReader subtrees = new DerReader(constraints.ReadAny(out _, out _));
            while (subtrees.HasData)
            {
                DerReader subtree = subtrees.ReadSequence();
                subtree.ReadAny(out int tag, out _);
                if ((tag & 0x1F) == kind)
                    return true;
            }
        }
        return false;
    }

    // A Name with no RDNs: canonically empty, which every name starts with.
    static bool IsEmptyName(ReadOnlySpan<byte> name)
    {
        DerReader outer = new DerReader(name);
        DerReader rdns = outer.ReadSequence();
        outer.End();
        return !outer.Failed && !rdns.HasData;
    }

    static int CountSubtrees(ReadOnlySpan<byte> nc, int which)
    {
        DerReader outer = new DerReader(nc);
        DerReader constraints = outer.ReadSequence();
        if (which == 1)
            constraints.TryRead(DerReader.Context(0), out _);
        return constraints.TryRead(DerReader.Context(which), out ReadOnlySpan<byte> list) ? CountElements(list) : 0;
    }

    static int CountElements(ReadOnlySpan<byte> contents)
    {
        int n = 0;
        DerReader list = new DerReader(contents);
        while (list.HasData)
        {
            list.ReadAny(out _, out _);
            n++;
        }
        return n;
    }

    static int CountEntries(ReadOnlySpan<byte> name)
    {
        int n = 0;
        DerReader outer = new DerReader(name);
        DerReader rdns = outer.ReadSequence();
        while (rdns.HasData)
            n += CountElements(rdns.Read(DerReader.Set));
        return n;
    }

    // A Name in OpenSSL's canonical encoding (x_name.c x509_name_canon): each
    // RDN as a SET of SEQUENCE { type, value }, values of the string kinds as
    // UTF8String, trimmed, inner runs of spaces made one, ASCII lowercased; the
    // SETs one after the other, without the outer SEQUENCE. Null if the name
    // can't be read.
    internal static byte[]? Canonical(ReadOnlySpan<byte> name)
    {
        DerReader outer = new DerReader(name);
        DerReader rdns = outer.ReadSequence();
        outer.End();
        if (outer.Failed)
            return null;
        Bytes result = new Bytes(name.Length * 2 + 16);
        while (rdns.HasData)
        {
            ReadOnlySpan<byte> set = rdns.Read(DerReader.Set);
            int entries = CountElements(set);
            if (entries == 0)
                return null;
            Bytes encoded = new Bytes(set.Length * 2 + 16);
            int[] starts = new int[entries + 1];
            DerReader reader = new DerReader(set);
            for (int e = 0; e < entries; e++)
            {
                starts[e] = encoded.Length;
                DerReader attribute = reader.ReadSequence();
                attribute.Read(DerReader.ObjectIdentifier, out ReadOnlySpan<byte> oid);
                ReadOnlySpan<byte> value = attribute.ReadAny(out int tag, out ReadOnlySpan<byte> whole);
                attribute.End();
                if (attribute.Failed)
                    return null;
                Bytes entry = new Bytes(oid.Length + value.Length * 2 + 8);
                entry.Add(oid);
                if (IsCanonicalKind(tag))
                {
                    byte[]? text = ToUtf8(tag, value);
                    if (text == null)
                        return null;
                    int length = Squeeze(text);
                    entry.Header(DerReader.Utf8String, length);
                    entry.Add(new ReadOnlySpan<byte>(text, 0, length));
                }
                else
                {
                    entry.Add(whole);
                }
                encoded.Header(DerReader.Sequence, entry.Length);
                encoded.Add(entry.Span);
            }
            starts[entries] = encoded.Length;
            result.Header(DerReader.Set, encoded.Length);
            AddSorted(ref result, encoded.Span, starts, entries);
        }
        if (rdns.Failed)
            return null;
        return result.Span.ToArray();
    }

    // A SET OF's elements in DER order (OpenSSL's der_cmp: bytes, then
    // length), by merge sort: an RDN can hold thousands of attributes.
    static void AddSorted(ref Bytes result, ReadOnlySpan<byte> encoded, int[] starts, int count)
    {
        int[] order = new int[count];
        int[] spare = new int[count];
        for (int i = 0; i < count; i++)
            order[i] = i;
        for (int width = 1; width < count; width *= 2)
        {
            for (int left = 0; left < count; left += 2 * width)
            {
                int middle = Math.Min(left + width, count), right = Math.Min(left + 2 * width, count);
                int a = left, b = middle, to = left;
                while (a < middle && b < right)
                    spare[to++] = Compare(Element(encoded, starts, order[b]), Element(encoded, starts, order[a])) < 0
                        ? order[b++] : order[a++];
                while (a < middle)
                    spare[to++] = order[a++];
                while (b < right)
                    spare[to++] = order[b++];
            }
            (order, spare) = (spare, order);
        }
        for (int i = 0; i < count; i++)
            result.Add(Element(encoded, starts, order[i]));
    }

    static ReadOnlySpan<byte> Element(ReadOnlySpan<byte> encoded, int[] starts, int i) =>
        encoded.Slice(starts[i], starts[i + 1] - starts[i]);

    static int Compare(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        int common = Math.Min(a.Length, b.Length);
        for (int i = 0; i < common; i++)
            if (a[i] != b[i])
                return a[i] - b[i];
        return a.Length - b.Length;
    }

    // ASN1_MASK_CANON: the string kinds the canonical form converts.
    static bool IsCanonicalKind(int tag) => tag == DerReader.Utf8String || tag == DerReader.BmpString
        || tag == DerReader.UniversalString || tag == DerReader.PrintableString
        || tag == DerReader.TeletexString || tag == DerReader.Ia5String || tag == VisibleString;

    const int VisibleString = 0x1A;

    // ASN1_STRING_to_UTF8: one byte per character for the 8-bit kinds (as
    // Latin-1), two for BMPString, four for UniversalString. Null if it can't.
    static byte[]? ToUtf8(int tag, ReadOnlySpan<byte> value)
    {
        if (tag == DerReader.Utf8String)
            return value.ToArray();
        // log2 of the bytes a character takes, or -1. A shift, not a
        // division by the width: LLVM divides by a power of two it doesn't
        // know with tzcnt, which a 386 (the DOS target) doesn't have.
        int shift = tag == DerReader.BmpString ? 1 : tag == DerReader.UniversalString ? 2
            : tag == DerReader.PrintableString || tag == DerReader.TeletexString || tag == DerReader.Ia5String
                || tag == VisibleString || tag == NumericString ? 0
            : -1;
        if (shift < 0 || (value.Length & ((1 << shift) - 1)) != 0)
            return null;
        int width = 1 << shift;
        Bytes utf8 = new Bytes((value.Length >> shift) * 4);
        for (int i = 0; i < value.Length; i += width)
        {
            int c = 0;
            for (int k = 0; k < width; k++)
                c = c << 8 | value[i + k];
            if (c > 0x10FFFF)
                return null;
            utf8.AddUtf8(c);
        }
        return utf8.Span.ToArray();
    }

    const int NumericString = 0x12;

    // asn1_string_canon's clean-up, in place: leading and trailing spaces
    // gone, each inner run of spaces one ' ', ASCII lowercased. The new length.
    static int Squeeze(byte[] s)
    {
        int from = 0, length = s.Length;
        while (length > 0 && IsSpace(s[from]))
        {
            from++;
            length--;
        }
        while (length > 0 && IsSpace(s[from + length - 1]))
            length--;
        int to = 0, end = from + length;
        while (from < end)
        {
            byte c = s[from];
            if (c >= 0x80)
            {
                s[to++] = c;
                from++;
            }
            else if (IsSpace(c))
            {
                s[to++] = (byte)' ';
                do from++; while (from < end && IsSpace(s[from]));
            }
            else
            {
                s[to++] = Lower(c);
                from++;
            }
        }
        return to;
    }

    static bool IsSpace(byte c) => c == ' ' || (c >= '\t' && c <= '\r');

    // A growing byte buffer for the canonical form.
    struct Bytes
    {
        [ScopeSafe("a local buffer of one Canonical or ToUtf8 call (CryptoX509NameConstraints.cs: `Bytes result = new Bytes(...)`), passed by ref and gone when it returns", nameof(Reserve))]
        byte[] _data;
        int _length;

        internal Bytes(int capacity) => _data = new byte[Math.Max(capacity, 16)];

        internal int Length => _length;
        internal ReadOnlySpan<byte> Span => new ReadOnlySpan<byte>(_data, 0, _length);

        void Reserve(int more)
        {
            if (_length + more <= _data.Length)
                return;
            byte[] grown = new byte[Math.Max(_data.Length * 2, _length + more)];
            new ReadOnlySpan<byte>(_data, 0, _length).CopyTo(grown);
            _data = grown;
        }

        internal void Add(ReadOnlySpan<byte> bytes)
        {
            Reserve(bytes.Length);
            bytes.CopyTo(new Span<byte>(_data, _length, bytes.Length));
            _length += bytes.Length;
        }

        internal void AddByte(byte b)
        {
            Reserve(1);
            _data[_length++] = b;
        }

        // A DER tag and length.
        internal void Header(int tag, int length)
        {
            AddByte((byte)tag);
            if (length < 0x80)
                AddByte((byte)length);
            else if (length < 0x100)
            {
                AddByte(0x81);
                AddByte((byte)length);
            }
            else if (length < 0x10000)
            {
                AddByte(0x82);
                AddByte((byte)(length >> 8));
                AddByte((byte)length);
            }
            else
            {
                AddByte(0x83);
                AddByte((byte)(length >> 16));
                AddByte((byte)(length >> 8));
                AddByte((byte)length);
            }
        }

        internal void AddUtf8(int c)
        {
            if (c < 0x80)
                AddByte((byte)c);
            else if (c < 0x800)
            {
                AddByte((byte)(0xC0 | c >> 6));
                AddByte((byte)(0x80 | (c & 0x3F)));
            }
            else if (c < 0x10000)
            {
                AddByte((byte)(0xE0 | c >> 12));
                AddByte((byte)(0x80 | (c >> 6 & 0x3F)));
                AddByte((byte)(0x80 | (c & 0x3F)));
            }
            else
            {
                AddByte((byte)(0xF0 | c >> 18));
                AddByte((byte)(0x80 | (c >> 12 & 0x3F)));
                AddByte((byte)(0x80 | (c >> 6 & 0x3F)));
                AddByte((byte)(0x80 | (c & 0x3F)));
            }
        }
    }
}
