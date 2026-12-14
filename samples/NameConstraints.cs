// Example: name constraints (lib/CryptoX509NameConstraints.cs). A CA
// certificate can limit the names of the certificates under it: a company's
// root for its own domain only, say. Each case builds a chain to a root with
// such constraints and checks the flags each certificate gets against what
// .NET 11 on Linux reported for the same chain (scripts/name-constraints/,
// OpenSSL 3.5). The certificates are P-256 ones made by
// scripts/name-constraints/make-certs.sh.
// Exit code = number of failed checks.
// Build: ./build.sh NameConstraints

using System;
using System.Security.Cryptography.X509Certificates;
using F = System.Security.Cryptography.X509Certificates.X509ChainStatusFlags;

namespace NameConstraintsSample;

public static class Program
{
    static int s_failures;
    static int s_checks;

    public static int Main()
    {
        // name, then the chain from the root down to the leaf, then each
        // certificate's flags from the leaf up, as .NET 11 reported them.

        Case("dns-www.example.com", C.rDns, C.lDns1,
            [F.NoError, F.NoError]);
        Case("dns-example.com", C.rDns, C.lDns2,
            [F.NoError, F.NoError]);
        Case("dns-badexample.com", C.rDns, C.lDns3,
            [F.HasNotPermittedNameConstraint, F.NoError]);
        Case("dns-other.org", C.rDns, C.lDns4,
            [F.HasNotPermittedNameConstraint, F.NoError]);
        Case("dns-WWW.EXAMPLE.COM", C.rDns, C.lDns5,
            [F.NoError, F.NoError]);
        Case("dns-two", C.rDns, C.lDnsTwo,
            [F.HasNotPermittedNameConstraint, F.NoError]);
        Case("dns-ip-only", C.rDns, C.lDnsIp,
            [F.NoError, F.NoError]);
        Case("dot-apex", C.rDot, C.lDot1,
            [F.HasNotPermittedNameConstraint, F.NoError]);
        Case("dot-sub", C.rDot, C.lDot2,
            [F.NoError, F.NoError]);
        Case("excl-sub", C.rExcl, C.lExcl1,
            [F.HasExcludedNameConstraint, F.NoError]);
        Case("excl-other", C.rExcl, C.lExcl2,
            [F.NoError, F.NoError]);
        Case("excl-same", C.rExcl, C.lExcl3,
            [F.HasExcludedNameConstraint, F.NoError]);
        Case("both-excl", C.rBoth, C.lBoth1,
            [F.HasExcludedNameConstraint, F.NoError]);
        Case("both-notperm", C.rBoth, C.lBoth2,
            [F.HasNotPermittedNameConstraint, F.NoError]);
        Case("ip-in", C.rIp, C.lIp1,
            [F.NoError, F.NoError]);
        Case("ip-out", C.rIp, C.lIp2,
            [F.HasNotPermittedNameConstraint, F.NoError]);
        Case("ip-v6", C.rIp, C.lIp3,
            [F.HasNotPermittedNameConstraint, F.NoError]);
        Case("ip-dns", C.rIp, C.lIp4,
            [F.NoError, F.NoError]);
        Case("mail-host", C.rMail, C.lMail1,
            [F.NoError, F.NoError]);
        Case("mail-sub", C.rMail, C.lMail2,
            [F.HasNotPermittedNameConstraint, F.NoError]);
        Case("mail-subject", C.rMail, C.lMail3,
            [F.HasNotPermittedNameConstraint, F.NoError]);
        Case("mail-case", C.rMail, C.lMail4,
            [F.NoError, F.NoError]);
        Case("maildot-sub", C.rMailDot, C.lMailDot1,
            [F.NoError, F.NoError]);
        Case("maildot-apex", C.rMailDot, C.lMailDot2,
            [F.HasNotPermittedNameConstraint, F.NoError]);
        Case("mailat-domaincase", C.rMailAt, C.lMailAt1,
            [F.NoError, F.NoError]);
        Case("mailat-localcase", C.rMailAt, C.lMailAt2,
            [F.HasNotPermittedNameConstraint, F.NoError]);
        Case("dir-in", C.rDir, C.lDir1,
            [F.NoError, F.NoError]);
        Case("dir-canon", C.rDir, C.lDir2,
            [F.NoError, F.NoError]);
        Case("dir-out", C.rDir, C.lDir3,
            [F.HasNotPermittedNameConstraint, F.NoError]);
        Case("dir-empty", C.rDir, C.lDir4,
            [F.NoError, F.NoError]);
        Case("dir-equal", C.rDir, C.lDir5,
            [F.NoError, F.NoError]);
        Case("dir-shorter", C.rDir2, C.lDir6,
            [F.HasNotPermittedNameConstraint, F.NoError]);
        Case("uri-sub", C.rUri, C.lUri1,
            [F.NoError, F.NoError]);
        Case("uri-apex", C.rUri, C.lUri2,
            [F.HasNotPermittedNameConstraint, F.NoError]);
        Case("uri-urn", C.rUri, C.lUri3,
            [F.InvalidNameConstraints, F.NoError]);
        Case("urihost-port", C.rUriHost, C.lUri4,
            [F.NoError, F.NoError]);
        Case("urihost-sub", C.rUriHost, C.lUri5,
            [F.HasNotPermittedNameConstraint, F.NoError]);
        Case("cn-dns-out", C.rDns, C.lCn1,
            [F.HasNotPermittedNameConstraint, F.NoError]);
        Case("cn-plain", C.rDns, C.lCn2,
            [F.NoError, F.NoError]);
        Case("cn-with-san", C.rDns, C.lCn3,
            [F.NoError, F.NoError]);
        Case("cn-dns-in", C.rDns, C.lCn4,
            [F.NoError, F.NoError]);
        Case("cn-one-label", C.rDns, C.lCn5,
            [F.NoError, F.NoError]);
        Case("cn-bad-hyphen", C.rDns, C.lCn6,
            [F.NoError, F.NoError]);
        Case("cn-ip-san", C.rDns, C.lCn7,
            [F.HasNotPermittedNameConstraint, F.NoError]);
        Case("cn-underscore", C.rDns, C.lCn8,
            [F.HasNotPermittedNameConstraint, F.NoError]);
        Case("cn-trailing-dot", C.rDns, C.lCn9,
            [F.NoError, F.NoError]);
        Case("cn-wildcard", C.rDns, C.lCn10,
            [F.NoError, F.NoError]);
        Case("cn-long-s", C.rDns, C.lCnLongS,
            [F.NoError, F.NoError]);
        Case("cn-two", C.rDns, C.lCnTwo,
            [F.HasNotPermittedNameConstraint, F.NoError]);
        Case("cn-multi-valued", C.rDns, C.lCnMulti,
            [F.HasNotPermittedNameConstraint, F.NoError]);
        Case("dns-trailing-dot", C.rDns, C.lDnsDot,
            [F.HasNotPermittedNameConstraint, F.NoError]);
        Case("dns-wildcard", C.rDns, C.lDnsStar,
            [F.HasNotPermittedNameConstraint, F.NoError]);
        Case("inter-ok", C.rDns, C.iNc2, C.lI1,
            [F.NoError, F.NoError, F.NoError]);
        Case("inter-out", C.rDns, C.iNc2, C.lI2,
            [F.HasNotPermittedNameConstraint, F.NoError, F.NoError]);
        Case("inter-excl", C.rPlain, C.iP, C.lI3,
            [F.HasExcludedNameConstraint, F.NoError, F.NoError]);
        Case("inter-cn-not-checked", C.rDns, C.iName, C.lI4,
            [F.NoError, F.NoError, F.NoError]);
        Case("inter-dir-out", C.rDir, C.iDir, C.lI5,
            [F.NoError, F.HasNotPermittedNameConstraint, F.NoError]);
        Case("dir-san-in", C.rDir, C.lDirSan1,
            [F.NoError, F.NoError]);
        Case("dir-san-out", C.rDir, C.lDirSan2,
            [F.HasNotPermittedNameConstraint, F.NoError]);
        Case("dir-san-excluded", C.rDirEx, C.lDirEx1,
            [F.HasExcludedNameConstraint, F.NoError]);
        Case("dir-subject-excluded", C.rDirEx, C.lDirEx2,
            [F.HasExcludedNameConstraint, F.NoError]);
        Case("dir-excluded-other", C.rDirEx, C.lDirEx3,
            [F.NoError, F.NoError]);
        Case("multi-rdn-in", C.rMulti, C.lMulti1,
            [F.NoError, F.NoError]);
        Case("multi-rdn-out", C.rMulti, C.lMulti2,
            [F.HasNotPermittedNameConstraint, F.NoError]);
        Case("uri-query", C.rUri, C.lUri6,
            [F.HasNotPermittedNameConstraint, F.NoError]);
        Case("uri-fragment", C.rUri, C.lUri7,
            [F.HasNotPermittedNameConstraint, F.NoError]);
        Case("uri-userinfo", C.rUri, C.lUri8,
            [F.NoError, F.NoError]);
        Case("uri-query-in", C.rUri, C.lUri9,
            [F.NoError, F.NoError]);
        Case("uri-colon-in-path", C.rUri, C.lUri12,
            [F.NoError, F.NoError]);
        Case("uri-at-in-path", C.rUri, C.lUri13,
            [F.HasNotPermittedNameConstraint, F.NoError]);
        Case("uri-ipv6", C.rUri, C.lUri10,
            [F.HasNotPermittedNameConstraint, F.NoError]);
        Case("uri-port-path", C.rUri, C.lUri11,
            [F.NoError, F.NoError]);
        Case("excl-mail", C.rExMail, C.lExM1,
            [F.HasExcludedNameConstraint, F.NoError]);
        Case("excl-uri", C.rExMail, C.lExM2,
            [F.HasExcludedNameConstraint, F.NoError]);
        Case("excl-ip", C.rExMail, C.lExM3,
            [F.HasExcludedNameConstraint, F.NoError]);
        Case("excl-uri-userinfo", C.rExMail, C.lExM5,
            [F.HasExcludedNameConstraint, F.NoError]);
        Case("excl-uri-query", C.rExMail, C.lExM6,
            [F.HasExcludedNameConstraint, F.NoError]);
        Case("excl-uri-colon-in-path", C.rExMail, C.lExM7,
            [F.HasExcludedNameConstraint, F.NoError]);
        Case("excl-uri-colon-in-query", C.rExMail, C.lExM8,
            [F.HasExcludedNameConstraint, F.NoError]);
        Case("excl-none", C.rExMail, C.lExM4,
            [F.NoError, F.NoError]);
        Case("subtree-min", C.rMin, C.lM1,
            [F.HasNotSupportedNameConstraint, F.NoError]);
        Case("subtree-max", C.rMax, C.lM2,
            [F.HasNotSupportedNameConstraint, F.NoError]);
        Case("subtree-min-other-type", C.rMin, C.lM3,
            [F.NoError, F.NoError]);
        Case("mail-no-at", C.rMail, C.lMail5,
            [F.InvalidNameConstraints, F.NoError]);
        Case("mail-no-at-dns-root", C.rDns, C.lMail6,
            [F.NoError, F.NoError]);
        Case("othername", C.rOther, C.lO1,
            [F.HasNotSupportedNameConstraint, F.NoError]);
        Case("othername-dns", C.rOther, C.lO2,
            [F.NoError, F.NoError]);
        Case("rid", C.rRid, C.lO3,
            [F.HasNotSupportedNameConstraint, F.NoError]);

        // As on .NET, a common name stands for a host only as it is: no
        // wildcard and no final dot, names the constraints leave unchecked.
        X509Certificate2 dot = X509Certificate2.CreateFromPem(C.lCn9);
        X509Certificate2 star = X509Certificate2.CreateFromPem(C.lCn10);
        Check("common name with a final dot", !dot.MatchesHostname("www.other.org"));
        Check("common name with a wildcard", !star.MatchesHostname("www.other.org"));
        Check("common name with a long s", !X509Certificate2.CreateFromPem(C.lCnLongS).MatchesHostname("microsoft.com"));
        Check("two common names", !X509Certificate2.CreateFromPem(C.lCnTwo).MatchesHostname("www.other.org"));
        Check("common name in a multi-valued RDN", !X509Certificate2.CreateFromPem(C.lCnMulti).MatchesHostname("www.other.org"));
        Check("common name as it is", X509Certificate2.CreateFromPem(C.lCn1).MatchesHostname("WWW.OTHER.ORG"));

        // IgnoreInvalidName overlooks every name constraint flag, as on .NET,
        // and the elements still say what was found.
        using (X509Chain chain = NewChain(C.rDns))
        {
            chain.ChainPolicy.VerificationFlags = X509VerificationFlags.IgnoreInvalidName;
            bool built = chain.Build(X509Certificate2.CreateFromPem(C.lDns4));
            Check("IgnoreInvalidName", built
                && chain.ChainElements[0].ChainElementStatus.Length == 1
                && chain.ChainElements[0].ChainElementStatus[0].Status == F.HasNotPermittedNameConstraint);
        }

        Out.Line($"{(s_failures == 0 ? "PASS" : "FAIL")} Name constraints ({s_checks} checks)");
        return s_failures;
    }

    static X509Chain NewChain(string rootPem)
    {
        X509Chain chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(X509Certificate2.CreateFromPem(rootPem));
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.VerificationTime = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        return chain;
    }

    static void Case(string name, string root, string leaf, F[] expected) =>
        Case(name, root, null, leaf, expected);

    static void Case(string name, string root, string? intermediate, string leaf, F[] expected)
    {
        using X509Chain chain = NewChain(root);
        if (intermediate != null)
            chain.ChainPolicy.ExtraStore.Add(X509Certificate2.CreateFromPem(intermediate));
        bool built = chain.Build(X509Certificate2.CreateFromPem(leaf));
        bool same = chain.ChainElements.Count == expected.Length;
        F all = F.NoError;
        for (int i = 0; same && i < expected.Length; i++)
        {
            all |= expected[i];
            same = Status(chain.ChainElements[i].ChainElementStatus) == expected[i];
        }
        Check(name, same && built == (all == F.NoError));
        if (!same)
        {
            Out.Write("    got     ");
            for (int i = 0; i < chain.ChainElements.Count; i++)
                Out.Write($" {(int)Status(chain.ChainElements[i].ChainElementStatus):X}");
            Out.Write("\n    expected");
            for (int i = 0; i < expected.Length; i++)
                Out.Write($" {(int)expected[i]:X}");
            Out.Line("");
        }
    }

    static F Status(X509ChainStatus[] status)
    {
        F flags = F.NoError;
        foreach (X509ChainStatus s in status)
            flags |= s.Status;
        return flags;
    }

    static void Check(string name, bool ok)
    {
        s_checks++;
        if (!ok)
        {
            s_failures++;
            Out.Line($"  failed: {name}");
        }
    }
}


// The certificates (scripts/name-constraints/make-certs.sh).
static class C
{
    internal const string rDns = """
-----BEGIN CERTIFICATE-----
MIIBVjCB/aADAgECAgFkMAoGCCqGSM49BAMCMBMxETAPBgNVBAMMCFJvb3QgRE5T
MB4XDTI2MDEwMTAwMDAwMFoXDTM2MDEwMTAwMDAwMFowEzERMA8GA1UEAwwIUm9v
dCBETlMwWTATBgcqhkjOPQIBBggqhkjOPQMBBwNCAAQg7+SfDL33qKZOIo1ojg/g
BMSfzezQGFbW/2C1pn8tBel9+HSxP7mQcPuPxikBrRcN3T5drY0u9Xg5llz31ySO
o0IwQDAPBgNVHRMBAf8EBTADAQH/MA4GA1UdDwEB/wQEAwIBBjAdBgNVHR4BAf8E
EzARoA8wDYILZXhhbXBsZS5jb20wCgYIKoZIzj0EAwIDSAAwRQIgdllq0T8DAU/E
ubzKk8h52nTu5RlN6tHDNQMOyq8TpVECIQD7Fj4C5ZsB0vPDUX8g/60UjmbItpen
20jvm9XsIEcQEw==
-----END CERTIFICATE-----
""";
    internal const string lDns1 = """
-----BEGIN CERTIFICATE-----
MIIBYjCCAQigAwIBAgIBZTAKBggqhkjOPQQDAjATMREwDwYDVQQDDAhSb290IERO
UzAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMA8xDTALBgNVBAMMBGxl
YWYwWTATBgcqhkjOPQIBBggqhkjOPQMBBwNCAATJ+6GE5c94ws/EuIZdHDhk8DIA
vSZPj8iqkXU3TMNrvTEIiDTifPclSNNAHiGpxinQ/Z1xckEpdH5nXjrgnaEwo1Ew
TzAMBgNVHRMBAf8EAjAAMA4GA1UdDwEB/wQEAwIHgDATBgNVHSUEDDAKBggrBgEF
BQcDATAaBgNVHREEEzARgg93d3cuZXhhbXBsZS5jb20wCgYIKoZIzj0EAwIDSAAw
RQIgMu1mlaMV+Q+8nNDXnIWMiLGDDJEGz3le2qGR9qzEyRcCIQDi+8Ocx39n8Uay
1+Sqd+HWstX4kseQLVRxZRbZdY9D5Q==
-----END CERTIFICATE-----
""";
    internal const string lDns2 = """
-----BEGIN CERTIFICATE-----
MIIBXjCCAQSgAwIBAgIBZjAKBggqhkjOPQQDAjATMREwDwYDVQQDDAhSb290IERO
UzAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMA8xDTALBgNVBAMMBGxl
YWYwWTATBgcqhkjOPQIBBggqhkjOPQMBBwNCAAQ5US4VFSGknOs4PNYV/cB7C+Jl
uuWPTA+sykYUT0xoErTiDXvb5kPJBL/mHsIEfNl36lCsnnNyoycdQ+J+xVjZo00w
SzAMBgNVHRMBAf8EAjAAMA4GA1UdDwEB/wQEAwIHgDATBgNVHSUEDDAKBggrBgEF
BQcDATAWBgNVHREEDzANggtleGFtcGxlLmNvbTAKBggqhkjOPQQDAgNIADBFAiAE
z/fmcIg6+7QVq0F4gsa1juNdBNZ3k3l0KtnzKvffhwIhAL0mUhXY93v+UZgsfc8R
t1Cy0ARKpDGjbcVoEe7KwXe/
-----END CERTIFICATE-----
""";
    internal const string lDns3 = """
-----BEGIN CERTIFICATE-----
MIIBYTCCAQegAwIBAgIBZzAKBggqhkjOPQQDAjATMREwDwYDVQQDDAhSb290IERO
UzAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMA8xDTALBgNVBAMMBGxl
YWYwWTATBgcqhkjOPQIBBggqhkjOPQMBBwNCAATjhQaD45cazjAJ+8nGcVWs+yXY
MC/jv7ynl5hqs+MdwCfGfxJF2x0zXVObACnMiNIev9gBiKInSMCu/xrKSaS+o1Aw
TjAMBgNVHRMBAf8EAjAAMA4GA1UdDwEB/wQEAwIHgDATBgNVHSUEDDAKBggrBgEF
BQcDATAZBgNVHREEEjAQgg5iYWRleGFtcGxlLmNvbTAKBggqhkjOPQQDAgNIADBF
AiEAjXRLV/8OJDCg4gp0SdB+/rsirXLwwkkuLuOX7FHPOGsCIG9Xe38o4h425pgI
XQsmW2eogR0PqUtBipT5uhlJ5i/j
-----END CERTIFICATE-----
""";
    internal const string lDns4 = """
-----BEGIN CERTIFICATE-----
MIIBWzCCAQKgAwIBAgIBaDAKBggqhkjOPQQDAjATMREwDwYDVQQDDAhSb290IERO
UzAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMA8xDTALBgNVBAMMBGxl
YWYwWTATBgcqhkjOPQIBBggqhkjOPQMBBwNCAAQXjvZhO9kAf3mCDcnri057a3NA
21Uky3wYss5d1EH0zLLpDgbi8UXco84szfCqMMhTlGL6vhx2gc14PeL47VpXo0sw
STAMBgNVHRMBAf8EAjAAMA4GA1UdDwEB/wQEAwIHgDATBgNVHSUEDDAKBggrBgEF
BQcDATAUBgNVHREEDTALgglvdGhlci5vcmcwCgYIKoZIzj0EAwIDRwAwRAIgLwBT
wLLYRyGrJ6EKmyydXdiBtYXx3y2FJy9Vd8sadNsCIHXx6ARm6sauaB9jMK5axjBD
PdEHc7XTteATS5kx9JSB
-----END CERTIFICATE-----
""";
    internal const string lDns5 = """
-----BEGIN CERTIFICATE-----
MIIBYzCCAQigAwIBAgIBaTAKBggqhkjOPQQDAjATMREwDwYDVQQDDAhSb290IERO
UzAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMA8xDTALBgNVBAMMBGxl
YWYwWTATBgcqhkjOPQIBBggqhkjOPQMBBwNCAAQYdqefuVhyiRiRLTrVPEy+4CGB
7THskLm83G+HxCsrXjA3kVWF8xpzNgkdH/xC9iCHX5zzuXbrd67NSWpeQBHgo1Ew
TzAMBgNVHRMBAf8EAjAAMA4GA1UdDwEB/wQEAwIHgDATBgNVHSUEDDAKBggrBgEF
BQcDATAaBgNVHREEEzARgg9XV1cuRVhBTVBMRS5DT00wCgYIKoZIzj0EAwIDSQAw
RgIhAJKuV27m9Jvu/sRTjSVLy7BMhdBtfIbdO4KhSGCE8eCCAiEAj4xW6hcVoFJv
tUnBrCjr5coYK9l/sUuMPKyjhe2+q3Q=
-----END CERTIFICATE-----
""";
    internal const string lDnsTwo = """
-----BEGIN CERTIFICATE-----
MIIBbTCCAROgAwIBAgIBajAKBggqhkjOPQQDAjATMREwDwYDVQQDDAhSb290IERO
UzAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMA8xDTALBgNVBAMMBGxl
YWYwWTATBgcqhkjOPQIBBggqhkjOPQMBBwNCAATpyIQs5xePVnkeYVqea85s0AdI
59r8Gl2741RVF36ybuAvf9DI7XV3fRrSnfnpuv9ikVaJy4DcjShOVvVw39xMo1ww
WjAMBgNVHRMBAf8EAjAAMA4GA1UdDwEB/wQEAwIHgDATBgNVHSUEDDAKBggrBgEF
BQcDATAlBgNVHREEHjAcgg93d3cuZXhhbXBsZS5jb22CCW90aGVyLm9yZzAKBggq
hkjOPQQDAgNIADBFAiBd0c/pFx/kzab6Y12klfqpxqmklww4cQXod8eGqbhd1wIh
APA6TE0dHQz5U0WSIWPcN3LKnupE3icvWW5V39ntO2iD
-----END CERTIFICATE-----
""";
    internal const string lDnsIp = """
-----BEGIN CERTIFICATE-----
MIIBVTCB/aADAgECAgFrMAoGCCqGSM49BAMCMBMxETAPBgNVBAMMCFJvb3QgRE5T
MB4XDTI2MDEwMTAwMDAwMFoXDTM2MDEwMTAwMDAwMFowDzENMAsGA1UEAwwEbGVh
ZjBZMBMGByqGSM49AgEGCCqGSM49AwEHA0IABMO+Hk+fmjg/HNLFsUx6LLUbPJJ6
k9kTWkLpfyIwUCSna1oocNx1bN7XwdfL6pN6otWJWuC2eD0Aywa3675t8JCjRjBE
MAwGA1UdEwEB/wQCMAAwDgYDVR0PAQH/BAQDAgeAMBMGA1UdJQQMMAoGCCsGAQUF
BwMBMA8GA1UdEQQIMAaHBAoAAAEwCgYIKoZIzj0EAwIDRwAwRAIgYtFz3yKw65PO
BH6uZkpGqOWQaON09Ip1dAyLqSVoguQCIAd3Igh21PHkHfwrC/kqXg3ztohv3T8K
AXb3vX1DWnbK
-----END CERTIFICATE-----
""";
    internal const string rDot = """
-----BEGIN CERTIFICATE-----
MIIBWDCB/qADAgECAgFsMAoGCCqGSM49BAMCMBMxETAPBgNVBAMMCFJvb3QgRG90
MB4XDTI2MDEwMTAwMDAwMFoXDTM2MDEwMTAwMDAwMFowEzERMA8GA1UEAwwIUm9v
dCBEb3QwWTATBgcqhkjOPQIBBggqhkjOPQMBBwNCAAS2Zs4quFsoJIQKPqZXCpY/
lacODUpTCZmHlopN3BeYdcBTbWRxdM/JMBniyqyA9G8PygdnsjHfAjjUwjxwsSRa
o0MwQTAPBgNVHRMBAf8EBTADAQH/MA4GA1UdDwEB/wQEAwIBBjAeBgNVHR4BAf8E
FDASoBAwDoIMLmV4YW1wbGUuY29tMAoGCCqGSM49BAMCA0kAMEYCIQDjPUYGU9ZF
ljaP04fpNvAeFb/w0tOyBugIGGyE+vgXIgIhAIC6ZbAaO6/VXaal4KT+5wPhQ5Ph
phHUbNpqtVQOOa9Z
-----END CERTIFICATE-----
""";
    internal const string lDot1 = """
-----BEGIN CERTIFICATE-----
MIIBXzCCAQSgAwIBAgIBbTAKBggqhkjOPQQDAjATMREwDwYDVQQDDAhSb290IERv
dDAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMA8xDTALBgNVBAMMBGxl
YWYwWTATBgcqhkjOPQIBBggqhkjOPQMBBwNCAAQ8QAvnmP8Nl7qlVgyYNzPgAY5v
UAdgGxKcLjACYtq2iI7XYwthqLNbE7hule+6bPDeLsQ0VueamjfC9DRH1QV8o00w
SzAMBgNVHRMBAf8EAjAAMA4GA1UdDwEB/wQEAwIHgDATBgNVHSUEDDAKBggrBgEF
BQcDATAWBgNVHREEDzANggtleGFtcGxlLmNvbTAKBggqhkjOPQQDAgNJADBGAiEA
noYAzMG3qHPi9dULZcsypL90zOh4NZ5/O9T32GwU778CIQCxnxN5jcX8ldvx4sx4
ZbSSuXwayHMQBs4Rk0ZY7Mnt6A==
-----END CERTIFICATE-----
""";
    internal const string lDot2 = """
-----BEGIN CERTIFICATE-----
MIIBXzCCAQagAwIBAgIBbjAKBggqhkjOPQQDAjATMREwDwYDVQQDDAhSb290IERv
dDAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMA8xDTALBgNVBAMMBGxl
YWYwWTATBgcqhkjOPQIBBggqhkjOPQMBBwNCAAS5y2X8lJz4cwRQ6LqJuDjD1N+I
kSJpNzY3wS9fiM8YFBCJc//FzZ6baMwh3/GuZz4GJ+E1ghMhY5i6wPCa+ly9o08w
TTAMBgNVHRMBAf8EAjAAMA4GA1UdDwEB/wQEAwIHgDATBgNVHSUEDDAKBggrBgEF
BQcDATAYBgNVHREEETAPgg1hLmV4YW1wbGUuY29tMAoGCCqGSM49BAMCA0cAMEQC
IBh02KhdTE4PntnF8piDA3IK3DbvBU9VYc4LJU2G9FQzAiAYhcKofwEN2dsbtkHR
G8UOcnRzbOf7ttnR40DwmhkFDg==
-----END CERTIFICATE-----
""";
    internal const string rExcl = """
-----BEGIN CERTIFICATE-----
MIIBXjCCAQOgAwIBAgIBbzAKBggqhkjOPQQDAjAUMRIwEAYDVQQDDAlSb290IEV4
Y2wwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAUMRIwEAYDVQQDDAlS
b290IEV4Y2wwWTATBgcqhkjOPQIBBggqhkjOPQMBBwNCAASrNkVJ2JMO0FKbPENp
6vfzDwVKIP2kUD6Hk7FdOAPknGPmf4JCOPuxKrM8I+j8Z70HqEyxFRD/NGR4ZpJu
nlxFo0YwRDAPBgNVHRMBAf8EBTADAQH/MA4GA1UdDwEB/wQEAwIBBjAhBgNVHR4B
Af8EFzAVoRMwEYIPYmFkLmV4YW1wbGUuY29tMAoGCCqGSM49BAMCA0kAMEYCIQCs
DBGIGnlFrNVgN7U5rqAYX44LYT676LkEDwdIpD1BFQIhAORB6oGmVA6UtAwSpRwX
MR7AFIfzbqDQxoySyKcVgGZd
-----END CERTIFICATE-----
""";
    internal const string lExcl1 = """
-----BEGIN CERTIFICATE-----
MIIBZjCCAQugAwIBAgIBcDAKBggqhkjOPQQDAjAUMRIwEAYDVQQDDAlSb290IEV4
Y2wwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAPMQ0wCwYDVQQDDARs
ZWFmMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEEqtMcBJGPJ8qmUrbg1sHZHDj
jSg9v5PwZoNMCFi3bBoJrfMNntMCtmB4LDbfXoqLEdZGlr4e2ldlMblNRh7I8aNT
MFEwDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYIKwYB
BQUHAwEwHAYDVR0RBBUwE4IReC5iYWQuZXhhbXBsZS5jb20wCgYIKoZIzj0EAwID
SQAwRgIhANIVly6f+Ag2KhF7Am4rVLC2MOxorAv3wkonAigNgfyGAiEAxArgCoVn
Edz8uAh+URwG6Vf+2cjLhmTrpU/uV9tTT9Q=
-----END CERTIFICATE-----
""";
    internal const string lExcl2 = """
-----BEGIN CERTIFICATE-----
MIIBZDCCAQqgAwIBAgIBcTAKBggqhkjOPQQDAjAUMRIwEAYDVQQDDAlSb290IEV4
Y2wwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAPMQ0wCwYDVQQDDARs
ZWFmMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEKuL9/5ZahWBhTxECHe1Wy8UJ
XY8aRuFg1kO4evIcAbY2NyzqtZxHUaRwVIE0379ACUNC3bgF5R8T+ycMeEbNVaNS
MFAwDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYIKwYB
BQUHAwEwGwYDVR0RBBQwEoIQZ29vZC5leGFtcGxlLmNvbTAKBggqhkjOPQQDAgNI
ADBFAiAE3/gTOZWXP6YTYMkfpPaZqKu10CPUbpGDlx+Fh4dJ4wIhAKtIXHOEfhfr
LK9rwb6U7vuLEUfVM+JdQbpon+ZSjPNB
-----END CERTIFICATE-----
""";
    internal const string lExcl3 = """
-----BEGIN CERTIFICATE-----
MIIBZDCCAQmgAwIBAgIBcjAKBggqhkjOPQQDAjAUMRIwEAYDVQQDDAlSb290IEV4
Y2wwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAPMQ0wCwYDVQQDDARs
ZWFmMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEb1AIcC/yz0cGiN5+qHRMdBq0
MP6U5Nd2dCMNBTRDVsKry/OnsKD+SXL0iwkIp5Au/Gy5Zov7gscM7X/d22ukJaNR
ME8wDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYIKwYB
BQUHAwEwGgYDVR0RBBMwEYIPYmFkLmV4YW1wbGUuY29tMAoGCCqGSM49BAMCA0kA
MEYCIQCgGUYxSR3jrFl8W0p3Go022mNcI7U7gy+jd+TQcddFowIhANq+VwEcxFYR
llg75npZ148CdNvNjxB46V9AqH3FTZK6
-----END CERTIFICATE-----
""";
    internal const string rBoth = """
-----BEGIN CERTIFICATE-----
MIIBbjCCARSgAwIBAgIBczAKBggqhkjOPQQDAjAUMRIwEAYDVQQDDAlSb290IEJv
dGgwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAUMRIwEAYDVQQDDAlS
b290IEJvdGgwWTATBgcqhkjOPQIBBggqhkjOPQMBBwNCAATZzxWjepSOs+RZiO4g
9q1CV0H4QjQ7HCDLON6MTTTnPcYIzVWfBpyIlQDv8sZ7BrFtOXxt8bM3n+MwNh4P
OVvvo1cwVTAPBgNVHRMBAf8EBTADAQH/MA4GA1UdDwEB/wQEAwIBBjAyBgNVHR4B
Af8EKDAmoA8wDYILZXhhbXBsZS5jb22hEzARgg9iYWQuZXhhbXBsZS5jb20wCgYI
KoZIzj0EAwIDSAAwRQIgLXmdpR4koXPVXQRuwKYiUY0iqb7r9XurACCuKjnGRLsC
IQCqe3mY/7QhBiNFHLUIM7/MjSGkOgfwgkxGhgjZ1kI20Q==
-----END CERTIFICATE-----
""";
    internal const string lBoth1 = """
-----BEGIN CERTIFICATE-----
MIIBYzCCAQmgAwIBAgIBdDAKBggqhkjOPQQDAjAUMRIwEAYDVQQDDAlSb290IEJv
dGgwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAPMQ0wCwYDVQQDDARs
ZWFmMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEuxOkGyd+hBdU0F2CXQ5ExMHS
UOTC4AA0IvCnQjOGyh+c7ftRkQWgSzrZK1NcET2Yv9ZOFT7JMHkeIh+1+B3ELqNR
ME8wDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYIKwYB
BQUHAwEwGgYDVR0RBBMwEYIPYmFkLmV4YW1wbGUuY29tMAoGCCqGSM49BAMCA0gA
MEUCIA12rERq2f7cPFydcqroAoNVn2kXQ4bYie9UgQmQ1JxhAiEAy8qaLgUBIDwy
uqeusQ4QtKVzWjfrfFvICbp7OVXBUpk=
-----END CERTIFICATE-----
""";
    internal const string lBoth2 = """
-----BEGIN CERTIFICATE-----
MIIBXjCCAQOgAwIBAgIBdTAKBggqhkjOPQQDAjAUMRIwEAYDVQQDDAlSb290IEJv
dGgwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAPMQ0wCwYDVQQDDARs
ZWFmMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEijWJvLD5Eg4PQfvJwDazJcid
+DPwzzR/c1nwkW+u9uqwQZ+KYF96JvLUMB2s/CKsbVTyy3SD4t1oGEeQ7wXrbKNL
MEkwDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYIKwYB
BQUHAwEwFAYDVR0RBA0wC4IJb3RoZXIub3JnMAoGCCqGSM49BAMCA0kAMEYCIQC+
Q+RPrEPPPOAyvm2lKHQkYRQ//UCZEPkn/KIWgOp/mAIhAKXAKjr6PcuNOPAc6xLM
/LZlgBCCjyQX0xxLbZ37mBI/
-----END CERTIFICATE-----
""";
    internal const string rIp = """
-----BEGIN CERTIFICATE-----
MIIBUTCB+KADAgECAgF2MAoGCCqGSM49BAMCMBIxEDAOBgNVBAMMB1Jvb3QgSVAw
HhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjASMRAwDgYDVQQDDAdSb290
IElQMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEcVAtY6BTA2zCariiCCITyWCk
ZRLlS1ZjP+VTXHKaK3D8LIbzWNDhR8H57aEyHTOVzycTprYg+DJeqgllFAgkm6M/
MD0wDwYDVR0TAQH/BAUwAwEB/zAOBgNVHQ8BAf8EBAMCAQYwGgYDVR0eAQH/BBAw
DqAMMAqHCAoAAAD/AAAAMAoGCCqGSM49BAMCA0gAMEUCIHi/SrJjkbeS+suKwVAx
wXVCbltuc9MHwNPl1zR2RlutAiEAniliBdmEN4B4+KP/KQ6JINqzOOgPBvsgJ4dc
+LSIFHk=
-----END CERTIFICATE-----
""";
    internal const string lIp1 = """
-----BEGIN CERTIFICATE-----
MIIBVTCB/KADAgECAgF3MAoGCCqGSM49BAMCMBIxEDAOBgNVBAMMB1Jvb3QgSVAw
HhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAPMQ0wCwYDVQQDDARsZWFm
MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEZLIeOoskWdm1Jl+ANKnJk/ulYxNV
SWnRTOl9hKsH4wEfC8Nb9SXkgEST4T85aVhB1hXnHXeka/75AFzTDe/6IaNGMEQw
DAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYIKwYBBQUH
AwEwDwYDVR0RBAgwBocECgECAzAKBggqhkjOPQQDAgNIADBFAiEA2w7YdCS+u4Wi
s1EiDulo2yqq9y3spO1UT6zv7n4pRAACIC33vNIyUo5cD1rMmP37QAK9NLyUwor3
5ka/5VusHuBw
-----END CERTIFICATE-----
""";
    internal const string lIp2 = """
-----BEGIN CERTIFICATE-----
MIIBVTCB/KADAgECAgF4MAoGCCqGSM49BAMCMBIxEDAOBgNVBAMMB1Jvb3QgSVAw
HhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAPMQ0wCwYDVQQDDARsZWFm
MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEmkkUXoecf0jzlTz86ZWo90KQ8n7z
vFWchzpJqmEsB4XhzOHAfzYMU0W33DjA0+bE8slT7y/fSQ/2VHBWzfnlwqNGMEQw
DAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYIKwYBBQUH
AwEwDwYDVR0RBAgwBocECwAAATAKBggqhkjOPQQDAgNIADBFAiB7te9Qza2Ynz++
3hL0DW1ZKQ3qosNACP5Nj9NFYFH6kgIhAModikzOR3zJZALXTf5iFxcalE0IH1r3
xrBRQ1YETVnR
-----END CERTIFICATE-----
""";
    internal const string lIp3 = """
-----BEGIN CERTIFICATE-----
MIIBYTCCAQigAwIBAgIBeTAKBggqhkjOPQQDAjASMRAwDgYDVQQDDAdSb290IElQ
MB4XDTI2MDEwMTAwMDAwMFoXDTM2MDEwMTAwMDAwMFowDzENMAsGA1UEAwwEbGVh
ZjBZMBMGByqGSM49AgEGCCqGSM49AwEHA0IABAWkTwHs+qVy3U3wyr7aSZo+VXWH
+zbMapUaw7DWSuEjDDNgRkcJh2xyNpXx7eWohsU6feXVf6qY6uQmYPc96nujUjBQ
MAwGA1UdEwEB/wQCMAAwDgYDVR0PAQH/BAQDAgeAMBMGA1UdJQQMMAoGCCsGAQUF
BwMBMBsGA1UdEQQUMBKHEAAAAAAAAAAAAAAAAAAAAAEwCgYIKoZIzj0EAwIDRwAw
RAIgWmjpLL1fHEAFe4UXFjQVqZdVu+t97JGWKTTqmb0iRAkCIATt1JtsNjr0Bko4
n6y1zcNdy7c8K5ZzKQZpmFUrV/qf
-----END CERTIFICATE-----
""";
    internal const string lIp4 = """
-----BEGIN CERTIFICATE-----
MIIBXjCCAQSgAwIBAgIBejAKBggqhkjOPQQDAjASMRAwDgYDVQQDDAdSb290IElQ
MB4XDTI2MDEwMTAwMDAwMFoXDTM2MDEwMTAwMDAwMFowDzENMAsGA1UEAwwEbGVh
ZjBZMBMGByqGSM49AgEGCCqGSM49AwEHA0IABJhLHl5ZJ5Qp8zDCmZ+tPHuUQf3L
ML6r7VrH/nXE9+fltyhhYKW5R2pspAXT2vHzqpzBnktq9GupUZ1AcJ3O7UGjTjBM
MAwGA1UdEwEB/wQCMAAwDgYDVR0PAQH/BAQDAgeAMBMGA1UdJQQMMAoGCCsGAQUF
BwMBMBcGA1UdEQQQMA6CDGFueXRoaW5nLm9yZzAKBggqhkjOPQQDAgNIADBFAiEA
xOj4mr/v/H8V0AaPQIkUr4wJrhAWP/8eRFl3jETRBtsCIFrFoFIZPiwbqzWmpgBj
5AUYtGmp4tSWMaJyeY0NSwef
-----END CERTIFICATE-----
""";
    internal const string rMail = """
-----BEGIN CERTIFICATE-----
MIIBWDCB/6ADAgECAgF7MAoGCCqGSM49BAMCMBQxEjAQBgNVBAMMCVJvb3QgTWFp
bDAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMBQxEjAQBgNVBAMMCVJv
b3QgTWFpbDBZMBMGByqGSM49AgEGCCqGSM49AwEHA0IABBqSkeOS6t5xBZ9YNh1M
nBymE85xV0wTeX532ix2FEEKNAq2vDfhOjocV8KWesi6C9z58H2sGmQkht9Pm9LV
Ke2jQjBAMA8GA1UdEwEB/wQFMAMBAf8wDgYDVR0PAQH/BAQDAgEGMB0GA1UdHgEB
/wQTMBGgDzANgQtleGFtcGxlLmNvbTAKBggqhkjOPQQDAgNIADBFAiEA+ElSoZi9
xpLVcLJibV/PqjpF0SdtGJsy+dADzyo3rmECICr3XSegNl5GmFWF2bD9IYlOqguo
KC6KXR6GsaHaaerR
-----END CERTIFICATE-----
""";
    internal const string lMail1 = """
-----BEGIN CERTIFICATE-----
MIIBYDCCAQegAwIBAgIBfDAKBggqhkjOPQQDAjAUMRIwEAYDVQQDDAlSb290IE1h
aWwwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAPMQ0wCwYDVQQDDARs
ZWFmMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEc5WjJ3pVIhd1ExL630KOHedV
gYLmjS0e01nMdOarjUF+tF2jvc27wVUZf4dX+Hl+eKvLN/h2UosgdXPmGdtEG6NP
ME0wDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYIKwYB
BQUHAwEwGAYDVR0RBBEwD4ENYUBleGFtcGxlLmNvbTAKBggqhkjOPQQDAgNHADBE
AiBAyZmh8+qk5oXJv34kX81Jk1ZABs2cvqkhYAdOFOUq/gIgLrNx94DH2YguVen9
AHn7b+G6CsMpcocaq9JZT8rrNSg=
-----END CERTIFICATE-----
""";
    internal const string lMail2 = """
-----BEGIN CERTIFICATE-----
MIIBZTCCAQugAwIBAgIBfTAKBggqhkjOPQQDAjAUMRIwEAYDVQQDDAlSb290IE1h
aWwwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAPMQ0wCwYDVQQDDARs
ZWFmMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEhp0qHQFs/mzuTHQUGoNFouW4
Gv4DwPPjw//B/TGfUJxFlqaxmFmDZe2xLrrEKe9SIN5ZyL1/3q4WJoAtXAs1baNT
MFEwDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYIKwYB
BQUHAwEwHAYDVR0RBBUwE4ERYUBzdWIuZXhhbXBsZS5jb20wCgYIKoZIzj0EAwID
SAAwRQIhALbbw+9zaeXWz2dtVcRfjejvwOEfq4ZL0MfjVkv49d9oAiAp/nkgFfag
hl7tQAxxkysuG0iSBMhxLMoXpUJ372REdw==
-----END CERTIFICATE-----
""";
    internal const string lMail3 = """
-----BEGIN CERTIFICATE-----
MIIBdTCCARugAwIBAgIBfjAKBggqhkjOPQQDAjAUMRIwEAYDVQQDDAlSb290IE1h
aWwwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjArMQ0wCwYDVQQDDARs
ZWFmMRowGAYJKoZIhvcNAQkBFgt4QG90aGVyLm9yZzBZMBMGByqGSM49AgEGCCqG
SM49AwEHA0IABOoHJu1ABCnvecVOzS5nyygBTOdOVzJIkvJYtg2ic4jKY0UYscuN
eCa4n0hnpHb3kvYfa7hfP1pgYuvdKWbXIkGjRzBFMAwGA1UdEwEB/wQCMAAwDgYD
VR0PAQH/BAQDAgeAMBMGA1UdJQQMMAoGCCsGAQUFBwMBMBAGA1UdEQQJMAeCBXgu
b3JnMAoGCCqGSM49BAMCA0gAMEUCIE1CK3h42MSWqyXnOvNMA4SwPQkSejpIdOG8
nmC0+AgvAiEA/X0Zpu4FjHGk7wukqI/NmLJvPWIC4ai/GdqMOp1zSFU=
-----END CERTIFICATE-----
""";
    internal const string lMail4 = """
-----BEGIN CERTIFICATE-----
MIIBYDCCAQegAwIBAgIBfzAKBggqhkjOPQQDAjAUMRIwEAYDVQQDDAlSb290IE1h
aWwwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAPMQ0wCwYDVQQDDARs
ZWFmMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAESP+5nuOby2EeJL+Q74NQa4BW
dub7uXEu0s9tOIoECT+mHYt+B8gfk5covQAqhX27WutCGvs+1RRXMl4LsS6zO6NP
ME0wDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYIKwYB
BQUHAwEwGAYDVR0RBBEwD4ENQUBFWEFNUExFLkNPTTAKBggqhkjOPQQDAgNHADBE
AiBoIhFFMJErEC9Cvfgsev10i2+Q9gPCzceO5tAqk99TewIgdDbHco5QdcH8FpVS
0T8LsXZq+cgkq+dnvtMv+TXOC94=
-----END CERTIFICATE-----
""";
    internal const string rMailDot = """
-----BEGIN CERTIFICATE-----
MIIBYTCCAQegAwIBAgICAIAwCgYIKoZIzj0EAwIwFzEVMBMGA1UEAwwMUm9vdCBN
YWlsRG90MB4XDTI2MDEwMTAwMDAwMFoXDTM2MDEwMTAwMDAwMFowFzEVMBMGA1UE
AwwMUm9vdCBNYWlsRG90MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE+ZCHapOU
N/Wv/nynm8NUDVYprjaFL+PbffsDU//IrzCq4GyGGi8/DdsdIX708857HPhJPDgX
bZC1vAVpPZ5nb6NDMEEwDwYDVR0TAQH/BAUwAwEB/zAOBgNVHQ8BAf8EBAMCAQYw
HgYDVR0eAQH/BBQwEqAQMA6BDC5leGFtcGxlLmNvbTAKBggqhkjOPQQDAgNIADBF
AiEAju/G0NWqCnKqLtwenLp7m+p5IkckHQ5Tod5gc/aG2p8CIC2JhccdbIbJEwXm
JfG1BUCFQ8aPbCGzyWYeHrkYmulU
-----END CERTIFICATE-----
""";
    internal const string lMailDot1 = """
-----BEGIN CERTIFICATE-----
MIIBaDCCAQ+gAwIBAgICAIEwCgYIKoZIzj0EAwIwFzEVMBMGA1UEAwwMUm9vdCBN
YWlsRG90MB4XDTI2MDEwMTAwMDAwMFoXDTM2MDEwMTAwMDAwMFowDzENMAsGA1UE
AwwEbGVhZjBZMBMGByqGSM49AgEGCCqGSM49AwEHA0IABG3qBf4umb4ybqx8xzMV
EKdOTI4VqpjiA4omANODvacCKX/ujqtVzFNRQVAo/ZSJ8x1yOQzPpjQ7Z9CFFCO+
QMCjUzBRMAwGA1UdEwEB/wQCMAAwDgYDVR0PAQH/BAQDAgeAMBMGA1UdJQQMMAoG
CCsGAQUFBwMBMBwGA1UdEQQVMBOBEWFAc3ViLmV4YW1wbGUuY29tMAoGCCqGSM49
BAMCA0cAMEQCIDnFmPdSXxut7eIxuDgbiq+KL55siV7NrHb3Zznxv/r8AiAH2QyT
uNK5dR/4NPHAPQ+yJcpsN9O7j7QSw2YEVJ7Vyg==
-----END CERTIFICATE-----
""";
    internal const string lMailDot2 = """
-----BEGIN CERTIFICATE-----
MIIBZjCCAQugAwIBAgICAIIwCgYIKoZIzj0EAwIwFzEVMBMGA1UEAwwMUm9vdCBN
YWlsRG90MB4XDTI2MDEwMTAwMDAwMFoXDTM2MDEwMTAwMDAwMFowDzENMAsGA1UE
AwwEbGVhZjBZMBMGByqGSM49AgEGCCqGSM49AwEHA0IABKoab6BP/o6D204EK+k9
bpcwapLlmCxlkMJ/TK3bToWKh2iRTMpEUnvBTp39C2sY/HmPBZGsSkl6xYvVpL3F
O42jTzBNMAwGA1UdEwEB/wQCMAAwDgYDVR0PAQH/BAQDAgeAMBMGA1UdJQQMMAoG
CCsGAQUFBwMBMBgGA1UdEQQRMA+BDWFAZXhhbXBsZS5jb20wCgYIKoZIzj0EAwID
SQAwRgIhAO4Uj9MzwYqeun1IStYFTa5ukxMuhBGh2upmrU9xV3tEAiEA38awdlHR
4CZwvjtqmsQom2cuPjEtXxF0aJ3fEFBa6Nc=
-----END CERTIFICATE-----
""";
    internal const string rMailAt = """
-----BEGIN CERTIFICATE-----
MIIBYzCCAQmgAwIBAgICAIMwCgYIKoZIzj0EAwIwFjEUMBIGA1UEAwwLUm9vdCBN
YWlsQXQwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAWMRQwEgYDVQQD
DAtSb290IE1haWxBdDBZMBMGByqGSM49AgEGCCqGSM49AwEHA0IABJpUokXwoQQU
KaSIAxXtM3rdOmjcEZV83eYI+hMkVGiAJZgWt4jP8pS6zzugJeTYEftZ1vkJ2E1+
bG6ny2Z/cWWjRzBFMA8GA1UdEwEB/wQFMAMBAf8wDgYDVR0PAQH/BAQDAgEGMCIG
A1UdHgEB/wQYMBagFDASgRBib3NzQGV4YW1wbGUuY29tMAoGCCqGSM49BAMCA0gA
MEUCIATzcgLLShAl6mYDBTgcCO4lGVnndm95mTB9fj4tJ7geAiEAyL2Q6zCUGfpg
Hhz6w1qKTN9IexIuG+wbc+rINC7PpYw=
-----END CERTIFICATE-----
""";
    internal const string lMailAt1 = """
-----BEGIN CERTIFICATE-----
MIIBZzCCAQ2gAwIBAgICAIQwCgYIKoZIzj0EAwIwFjEUMBIGA1UEAwwLUm9vdCBN
YWlsQXQwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAPMQ0wCwYDVQQD
DARsZWFmMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEyKiL68MJPLcrs4Q/qDt/
t55CP8r9QINfH1CjeRUep01AUjLeBT53ShTNC99uFwMl/gd4ZiQAwazfR1bBwtvt
GaNSMFAwDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYI
KwYBBQUHAwEwGwYDVR0RBBQwEoEQYm9zc0BFWEFNUExFLmNvbTAKBggqhkjOPQQD
AgNIADBFAiEA2JtaslEatqDYVB8Pzlk5YqGVoUUrK3B3ffYDHOCna9ICIDtwbhJ7
7IEYYi/CTqWPBtm8sCsvs2S4Luut+K9o72X4
-----END CERTIFICATE-----
""";
    internal const string lMailAt2 = """
-----BEGIN CERTIFICATE-----
MIIBaDCCAQ2gAwIBAgICAIUwCgYIKoZIzj0EAwIwFjEUMBIGA1UEAwwLUm9vdCBN
YWlsQXQwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAPMQ0wCwYDVQQD
DARsZWFmMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEutaVwOymkPE8n6WqGwA6
WbnFRsiU96/ntWrDkIee9uQVzcQGsXN5hk6MuynbQYurYs40/wWYwJ1+aFmJ+Jkz
g6NSMFAwDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYI
KwYBBQUHAwEwGwYDVR0RBBQwEoEQQm9zc0BleGFtcGxlLmNvbTAKBggqhkjOPQQD
AgNJADBGAiEAmaOyI0hqInuXR2E2D3okjuGPj8TlKFVQlflRY6bKr4QCIQDKPNzU
yBudKLrnCzVMcdKYfmm1n1+w8uqzIvT6vpApwQ==
-----END CERTIFICATE-----
""";
    internal const string rDir = """
-----BEGIN CERTIFICATE-----
MIIBajCCARGgAwIBAgICAIYwCgYIKoZIzj0EAwIwEzERMA8GA1UEAwwIUm9vdCBE
aXIwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjATMREwDwYDVQQDDAhS
b290IERpcjBZMBMGByqGSM49AgEGCCqGSM49AwEHA0IABDGQ8JDiWI5Ox49Oivql
Y1V4I0uSO9auZTvYs1S4M2Cik2OJ+d1L4httDss9dnJKT/a4nuoL5y7vH0acaZUg
pdSjVTBTMA8GA1UdEwEB/wQFMAMBAf8wDgYDVR0PAQH/BAQDAgEGMDAGA1UdHgEB
/wQmMCSgIjAgpB4wHDELMAkGA1UEBhMCVVMxDTALBgNVBAoMBEFjbWUwCgYIKoZI
zj0EAwIDRwAwRAIgTBowrbsuWfzXSiqUVwlgFsKWMGjTdk3Re2L2lY0rXa4CIBHW
ySdZNTxV9asSh2R7zEUtiSWNPpfwKBRnJnu6gi8e
-----END CERTIFICATE-----
""";
    internal const string lDir1 = """
-----BEGIN CERTIFICATE-----
MIIBYzCCAQmgAwIBAgICAIcwCgYIKoZIzj0EAwIwEzERMA8GA1UEAwwIUm9vdCBE
aXIwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjArMQswCQYDVQQGEwJV
UzENMAsGA1UECgwEQWNtZTENMAsGA1UEAwwEbGVhZjBZMBMGByqGSM49AgEGCCqG
SM49AwEHA0IABH+2/C6CjHF5Qn20BDPlOr1Db7kEdLnrnXUZROVtI7gLZF9V95wg
soTf2Ew3xXaphqiZkpjaRpUrJd0OICteNlyjNTAzMAwGA1UdEwEB/wQCMAAwDgYD
VR0PAQH/BAQDAgeAMBMGA1UdJQQMMAoGCCsGAQUFBwMBMAoGCCqGSM49BAMCA0gA
MEUCIQC6NCDJqZnBIMd9sQCeSpU5NQ5mXmODvwylp7J+rE87uQIgCdPuwRzyPTDr
7m7+XdZxXOiFoOyhLg9pDb+47SLZoE4=
-----END CERTIFICATE-----
""";
    internal const string lDir2 = """
-----BEGIN CERTIFICATE-----
MIIBaDCCAQ2gAwIBAgICAIgwCgYIKoZIzj0EAwIwEzERMA8GA1UEAwwIUm9vdCBE
aXIwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAvMQswCQYDVQQGEwJV
UzERMA8GA1UECgwIICBBQ01FICAxDTALBgNVBAMMBGxlYWYwWTATBgcqhkjOPQIB
BggqhkjOPQMBBwNCAAS7p3Vl6BYsB7OBSXKpMFkLR73mULOEIYkPN3rMoaOvOTxj
Vgxe00V/4dWXyDIR3kxEAR8MWM40feKNXkLii3IoozUwMzAMBgNVHRMBAf8EAjAA
MA4GA1UdDwEB/wQEAwIHgDATBgNVHSUEDDAKBggrBgEFBQcDATAKBggqhkjOPQQD
AgNJADBGAiEAgvIpkL4VVFDYhW6f4kWYe9BiDA93GRphwmtjODwwBooCIQCyXNq7
q3d8+ipCWZWM/AWThK5xjNjBtlVFci/sqvjE0w==
-----END CERTIFICATE-----
""";
    internal const string lDir3 = """
-----BEGIN CERTIFICATE-----
MIIBYzCCAQqgAwIBAgICAIkwCgYIKoZIzj0EAwIwEzERMA8GA1UEAwwIUm9vdCBE
aXIwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAsMQswCQYDVQQGEwJV
UzEOMAwGA1UECgwFT3RoZXIxDTALBgNVBAMMBGxlYWYwWTATBgcqhkjOPQIBBggq
hkjOPQMBBwNCAASCZY3pSRxIVP/+dPskmRy76E5AJaA48mKazUKT9RT8SwgLpr75
ro8RXaerkplwMkNjqQzbhMuKNROEPHBKIG7XozUwMzAMBgNVHRMBAf8EAjAAMA4G
A1UdDwEB/wQEAwIHgDATBgNVHSUEDDAKBggrBgEFBQcDATAKBggqhkjOPQQDAgNH
ADBEAh8RiBLaSqaJs86jya6UJ72KN9bQsWsdC5ocwIcfjU/RAiEAvZ+BOOBHIeKx
9nygJQqs1FmjRK6qccuU0c0RxqXcZPI=
-----END CERTIFICATE-----
""";
    internal const string lDir4 = """
-----BEGIN CERTIFICATE-----
MIIBSDCB8KADAgECAgIAijAKBggqhkjOPQQDAjATMREwDwYDVQQDDAhSb290IERp
cjAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMAAwWTATBgcqhkjOPQIB
BggqhkjOPQMBBwNCAAT1A3bib+jVivoKX/TEF0ixEH7bjVDeeTHTZflhYq6p4zi1
D82mLm1JXdXZLfy8N2QRJMBHiujBZJAhMsmFTTDSo0cwRTAMBgNVHRMBAf8EAjAA
MA4GA1UdDwEB/wQEAwIHgDATBgNVHSUEDDAKBggrBgEFBQcDATAQBgNVHREECTAH
ggV4Lm9yZzAKBggqhkjOPQQDAgNHADBEAiBmOBq551fEcrio/wGJB8Qn5R7s8SqD
YKsI6cuiQJ+rbAIgXSp/Ml8IMbRdAwO2qBExjZgIPHnRRz8LRw+nWs5YIms=
-----END CERTIFICATE-----
""";
    internal const string lDir5 = """
-----BEGIN CERTIFICATE-----
MIIBUzCB+qADAgECAgIAizAKBggqhkjOPQQDAjATMREwDwYDVQQDDAhSb290IERp
cjAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMBwxCzAJBgNVBAYTAlVT
MQ0wCwYDVQQKDARBY21lMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEPflKc0KP
92KEWfl7lsuwYMfStzRaJgwgt/MhI3jDInU+Wz3qC9qJex3j3a3Rb6Vw9plx61R4
XBMDSrl5JF/ZTKM1MDMwDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYD
VR0lBAwwCgYIKwYBBQUHAwEwCgYIKoZIzj0EAwIDSAAwRQIhAPOTD3mcWzHHLDeu
sYMk19xuNfFsgDVz/xVg1tDx/CkJAiBjAA3D7g/MJFS0MeusDa+wbBsrii2PjSsd
mBxnlyC0CQ==
-----END CERTIFICATE-----
""";
    internal const string rDir2 = """
-----BEGIN CERTIFICATE-----
MIIBeTCCAR+gAwIBAgICAIwwCgYIKoZIzj0EAwIwFDESMBAGA1UEAwwJUm9vdCBE
aXIyMB4XDTI2MDEwMTAwMDAwMFoXDTM2MDEwMTAwMDAwMFowFDESMBAGA1UEAwwJ
Um9vdCBEaXIyMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE/zPUbvMeClqUXrCE
MObuh0WXz8wV/nIBOAdIwI2n4NSG2GE1uichHOAvpa7hzh1RPQ0GUMQT1FGyUgUq
EzRic6NhMF8wDwYDVR0TAQH/BAUwAwEB/zAOBgNVHQ8BAf8EBAMCAQYwPAYDVR0e
AQH/BDIwMKAuMCykKjAoMQswCQYDVQQGEwJVUzENMAsGA1UECgwEQWNtZTEKMAgG
A1UEAwwBeDAKBggqhkjOPQQDAgNIADBFAiEA2VPQR/zGyCC9diAdw3oKEj2BfnrH
kH34sfmfzEeLllUCIH+r3PUV6KJELURe5P+Of5TEtoVtoYRfjBeJtGxnEhI6
-----END CERTIFICATE-----
""";
    internal const string lDir6 = """
-----BEGIN CERTIFICATE-----
MIIBVTCB+6ADAgECAgIAjTAKBggqhkjOPQQDAjAUMRIwEAYDVQQDDAlSb290IERp
cjIwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAcMQswCQYDVQQGEwJV
UzENMAsGA1UECgwEQWNtZTBZMBMGByqGSM49AgEGCCqGSM49AwEHA0IABKcsyLAy
HlDbwsNn7B7SoAg88B/Kx4A0UfDAPHspKKJqEejMnE78M5qMxaetihKTuGHV0R8y
RG5Tmw9JUCWrCzWjNTAzMAwGA1UdEwEB/wQCMAAwDgYDVR0PAQH/BAQDAgeAMBMG
A1UdJQQMMAoGCCsGAQUFBwMBMAoGCCqGSM49BAMCA0kAMEYCIQDl/nJIt3k1ROv5
ST5ADjwTVX3S2ZhzpNpAF5fNgOcqNQIhALqV/ay4WUsA7M+mPUNiwmUqJZ1aFcBH
/vDEUb0s+28i
-----END CERTIFICATE-----
""";
    internal const string rUri = """
-----BEGIN CERTIFICATE-----
MIIBWDCB/6ADAgECAgIAjjAKBggqhkjOPQQDAjATMREwDwYDVQQDDAhSb290IFVS
STAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMBMxETAPBgNVBAMMCFJv
b3QgVVJJMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEbsboa91JLJnPld08kKjB
HGiNFSNt5mbsWwZwVUMWOGRhVYmQS4zgu4O989IVj+WLDKHtSwtr3bKhEr0c5SIa
r6NDMEEwDwYDVR0TAQH/BAUwAwEB/zAOBgNVHQ8BAf8EBAMCAQYwHgYDVR0eAQH/
BBQwEqAQMA6GDC5leGFtcGxlLmNvbTAKBggqhkjOPQQDAgNIADBFAiARVD68xvZR
AS5Y/r0JdsxNtijCkWfBbFpGVGQ6rU1qWwIhALybjY+Ed7n5G/qSNLoij+diX6cH
4JKL/ymVL4r0JRZm
-----END CERTIFICATE-----
""";
    internal const string lUri1 = """
-----BEGIN CERTIFICATE-----
MIIBazCCARGgAwIBAgICAI8wCgYIKoZIzj0EAwIwEzERMA8GA1UEAwwIUm9vdCBV
UkkwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAPMQ0wCwYDVQQDDARs
ZWFmMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEycH54xKsKzyA5+7PouQbRrAX
uddrHNokedCTVMOKVQwB3d+qAvbhNBSKvvc1HbfLITaTfBsYlThPmH2/LA0TMaNZ
MFcwDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYIKwYB
BQUHAwEwIgYDVR0RBBswGYYXaHR0cHM6Ly9hLmV4YW1wbGUuY29tL3gwCgYIKoZI
zj0EAwIDSAAwRQIhAP8G9zgxSDFEJduc3x0/rCM6OzAIGxJfow4UIDLVW+PKAiAp
4Uc9RqO3QYQ0whqDTeCtI9j3r8K3obAPLHDGYGdemQ==
-----END CERTIFICATE-----
""";
    internal const string lUri2 = """
-----BEGIN CERTIFICATE-----
MIIBbTCCARKgAwIBAgICAJAwCgYIKoZIzj0EAwIwEzERMA8GA1UEAwwIUm9vdCBV
UkkwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAPMQ0wCwYDVQQDDARs
ZWFmMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE2OULBqMDebwoy3r6/Rp0XE3F
y7ftv4YIvmh3hsFIPl7jOWrKC96VXja2YtQXSLaT6S5n68PE1y/GDWVHBUFmjqNa
MFgwDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYIKwYB
BQUHAwEwIwYDVR0RBBwwGoYYaHR0cHM6Ly9leGFtcGxlLmNvbTo0NDMvMAoGCCqG
SM49BAMCA0kAMEYCIQDZewTIFcTIouQrNvaojF7vCYngPyDK/LcH0CY3Gt3hfQIh
AJLLcakC+Gi85uI3AS7wkTY37bZQtKhGf/WoHqencX9R
-----END CERTIFICATE-----
""";
    internal const string lUri3 = """
-----BEGIN CERTIFICATE-----
MIIBWzCCAQGgAwIBAgICAJEwCgYIKoZIzj0EAwIwEzERMA8GA1UEAwwIUm9vdCBV
UkkwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAPMQ0wCwYDVQQDDARs
ZWFmMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEztLQxu3nqqSLeVaqjDucp658
v3/2hBMvPy6WqUNYaKgm8dFMSVxP+pqzICIA0BSp5/ocN0MI8Hf4lhu/pR49kaNJ
MEcwDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYIKwYB
BQUHAwEwEgYDVR0RBAswCYYHdXJuOmZvbzAKBggqhkjOPQQDAgNIADBFAiEAoyst
JK7jdn0ZCM1RRxBiLFmFjbENyOMKu9gwSGl8WOMCICYCwGibewy7UyMMbxaU4Xwh
mh+N+CP3bafBCdOF6WS9
-----END CERTIFICATE-----
""";
    internal const string rUriHost = """
-----BEGIN CERTIFICATE-----
MIIBYDCCAQagAwIBAgICAJIwCgYIKoZIzj0EAwIwFzEVMBMGA1UEAwwMUm9vdCBV
UklIb3N0MB4XDTI2MDEwMTAwMDAwMFoXDTM2MDEwMTAwMDAwMFowFzEVMBMGA1UE
AwwMUm9vdCBVUklIb3N0MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEK+oOGn45
EtAhMdjzrLgQf5v3Ex3LHl3SusGD2fbXWWAq7X0NyE2WebBqCqBkeBOBTz91GNOe
bAelkCT8CNvlf6NCMEAwDwYDVR0TAQH/BAUwAwEB/zAOBgNVHQ8BAf8EBAMCAQYw
HQYDVR0eAQH/BBMwEaAPMA2GC2V4YW1wbGUuY29tMAoGCCqGSM49BAMCA0gAMEUC
IQDec1jgBBP7mdyh6Qr6fr+aXyUDwRyWHOx+MH2piPBFMQIgEqrAlJPZECejYsCB
jU6JFygtyrG7i+sIjbYGfgrSDwQ=
-----END CERTIFICATE-----
""";
    internal const string lUri4 = """
-----BEGIN CERTIFICATE-----
MIIBbjCCARWgAwIBAgICAJMwCgYIKoZIzj0EAwIwFzEVMBMGA1UEAwwMUm9vdCBV
UklIb3N0MB4XDTI2MDEwMTAwMDAwMFoXDTM2MDEwMTAwMDAwMFowDzENMAsGA1UE
AwwEbGVhZjBZMBMGByqGSM49AgEGCCqGSM49AwEHA0IABAnWKWOgBNCTomyQoeHy
JM1VAk8WS5lNV94Xw5izjCmN95Yx/5j+4KE3W+pvW1cyawU0c7Ca2b9tK6nLEUd5
9bOjWTBXMAwGA1UdEwEB/wQCMAAwDgYDVR0PAQH/BAQDAgeAMBMGA1UdJQQMMAoG
CCsGAQUFBwMBMCIGA1UdEQQbMBmGF2h0dHA6Ly9FWEFNUExFLmNvbTo4MC9hMAoG
CCqGSM49BAMCA0cAMEQCIAKwd+QvQwCbHaJ0Tx0POx+FX+tbrAljT72uUdnRyYVG
AiBgqPc2Cd4M4ZYK83Fm8AwbxyZZ/umB8MwLU2DEJXTAgw==
-----END CERTIFICATE-----
""";
    internal const string lUri5 = """
-----BEGIN CERTIFICATE-----
MIIBbTCCAROgAwIBAgICAJQwCgYIKoZIzj0EAwIwFzEVMBMGA1UEAwwMUm9vdCBV
UklIb3N0MB4XDTI2MDEwMTAwMDAwMFoXDTM2MDEwMTAwMDAwMFowDzENMAsGA1UE
AwwEbGVhZjBZMBMGByqGSM49AgEGCCqGSM49AwEHA0IABHCcxqvomYxewcAzVCjp
ixQTu8WDknxRTFtI6Fe28rpOAB2WactQ1nwXejwOR4PCbNdksK3RlMvg/kJeSCVO
/S+jVzBVMAwGA1UdEwEB/wQCMAAwDgYDVR0PAQH/BAQDAgeAMBMGA1UdJQQMMAoG
CCsGAQUFBwMBMCAGA1UdEQQZMBeGFWh0dHA6Ly9hLmV4YW1wbGUuY29tLzAKBggq
hkjOPQQDAgNIADBFAiEAgcyshS6ZvgXTp2rFQqEH6FB39hCGysPgTDFJ33TakJwC
IH/z2xz+RAYWJt5YIDrBoiI5+BsA+ZHKeJoxk/UxVE2M
-----END CERTIFICATE-----
""";
    internal const string lCn1 = """
-----BEGIN CERTIFICATE-----
MIIBTzCB9qADAgECAgIAlTAKBggqhkjOPQQDAjATMREwDwYDVQQDDAhSb290IERO
UzAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMBgxFjAUBgNVBAMMDXd3
dy5vdGhlci5vcmcwWTATBgcqhkjOPQIBBggqhkjOPQMBBwNCAATPVl+e1+34mNRC
7byH3qqi56Yfa6puR0yuCKRkXrnH+U/ete5iQWXJtXKpPD6qzlb9Elfgi0YQRots
xfTJQYOXozUwMzAMBgNVHRMBAf8EAjAAMA4GA1UdDwEB/wQEAwIHgDATBgNVHSUE
DDAKBggrBgEFBQcDATAKBggqhkjOPQQDAgNIADBFAiEAu5CnGJPE2xCtKSqFQHOQ
ycZBO5+XxZI8webGLJZ5I0sCIHSr7rzYNEHFaDLj/QGyrEfNn5bMGRAlpddGfR8b
yc9K
-----END CERTIFICATE-----
""";
    internal const string lCn2 = """
-----BEGIN CERTIFICATE-----
MIIBSzCB8qADAgECAgIAljAKBggqhkjOPQQDAjATMREwDwYDVQQDDAhSb290IERO
UzAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMBQxEjAQBgNVBAMMCVNv
bWUgTmFtZTBZMBMGByqGSM49AgEGCCqGSM49AwEHA0IABFNIHY82gr3ASIaD8oHQ
EqTVkh95dXFo6LAF9hAjRj9QGrjqPeBKv9Gh6A3V8+21die3cDUYWdK7ZsUtnfeq
vY6jNTAzMAwGA1UdEwEB/wQCMAAwDgYDVR0PAQH/BAQDAgeAMBMGA1UdJQQMMAoG
CCsGAQUFBwMBMAoGCCqGSM49BAMCA0gAMEUCIQCKGWzHsHQ4nFNoSKpI5/FIYyoI
eMjteDet7r2+RUDfowIgL+04xKxR+MLqeSp4PdgwUA+6gcN4fdYK4L6g4XaJUDM=
-----END CERTIFICATE-----
""";
    internal const string lCn3 = """
-----BEGIN CERTIFICATE-----
MIIBZzCCAQ6gAwIBAgICAJcwCgYIKoZIzj0EAwIwEzERMA8GA1UEAwwIUm9vdCBE
TlMwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAUMRIwEAYDVQQDDAlv
dGhlci5vcmcwWTATBgcqhkjOPQIBBggqhkjOPQMBBwNCAATpP9Ml0dYvv2EHGAc2
7lM+q2uUtqkZMLfnLJDp21nlYUaBpWm59S9VNLLXJT2qiRyt2iHCpIVuoBpXVaua
hYQbo1EwTzAMBgNVHRMBAf8EAjAAMA4GA1UdDwEB/wQEAwIHgDATBgNVHSUEDDAK
BggrBgEFBQcDATAaBgNVHREEEzARgg93d3cuZXhhbXBsZS5jb20wCgYIKoZIzj0E
AwIDRwAwRAIgSGM73JN3TlQHn42jWtyZ3Wbai4/Lk/Npug4pd1yPalICIElWx/We
HwhG2idSIr5duKnCVWHBeOrwqEUX3wjflhrQ
-----END CERTIFICATE-----
""";
    internal const string lCn4 = """
-----BEGIN CERTIFICATE-----
MIIBUTCB+KADAgECAgIAmDAKBggqhkjOPQQDAjATMREwDwYDVQQDDAhSb290IERO
UzAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMBoxGDAWBgNVBAMMD3d3
dy5leGFtcGxlLmNvbTBZMBMGByqGSM49AgEGCCqGSM49AwEHA0IABN6RhJ5srN/3
HkMa8FCxO/Po9S5DYyczYv0sd6ul0fyawHMcP/94ZqdrAjG7PYGtqYzqmny5SDjI
Gg2Y94SwshijNTAzMAwGA1UdEwEB/wQCMAAwDgYDVR0PAQH/BAQDAgeAMBMGA1Ud
JQQMMAoGCCsGAQUFBwMBMAoGCCqGSM49BAMCA0gAMEUCIHn1AFRLqoqaaGLLnv+A
JB2BMmiIrBlssTOBUARwKhAaAiEAm1KJam+/jAaN6LLECfAqDsdHDpCzfIK0k6xQ
tokg42w=
-----END CERTIFICATE-----
""";
    internal const string lCn5 = """
-----BEGIN CERTIFICATE-----
MIIBSjCB8qADAgECAgIAmTAKBggqhkjOPQQDAjATMREwDwYDVQQDDAhSb290IERO
UzAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMBQxEjAQBgNVBAMMCWxv
Y2FsaG9zdDBZMBMGByqGSM49AgEGCCqGSM49AwEHA0IABL4Px8LwDWwX2Ueqgn0C
jN7SHnx7P1Ebt0V0IFoPENhAypKzzN3AyOPbh37s4fUThgJ6bngVxBbvha2dr5EK
mJqjNTAzMAwGA1UdEwEB/wQCMAAwDgYDVR0PAQH/BAQDAgeAMBMGA1UdJQQMMAoG
CCsGAQUFBwMBMAoGCCqGSM49BAMCA0cAMEQCIAIyHnS8xsTJ5aEIzjngbBgdIw3k
lL6CSRMrsSW6F0IrAiAw0EeUE4L5U6yvGjcrQL3IfJAaD86l5YRGbmLIv2bkiQ==
-----END CERTIFICATE-----
""";
    internal const string lCn6 = """
-----BEGIN CERTIFICATE-----
MIIBSjCB8aADAgECAgIAmjAKBggqhkjOPQQDAjATMREwDwYDVQQDDAhSb290IERO
UzAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMBMxETAPBgNVBAMMCGEt
LmIub3JnMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEZ+RJy4SFmv6SRRf2ObSi
SiwG7694Nz7w015Mi29MIPQ/uzWZ2ZrsFYecaBXjBkxJzx1391mBz3oSmw9D0wzJ
Y6M1MDMwDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYI
KwYBBQUHAwEwCgYIKoZIzj0EAwIDSAAwRQIhAIfmnFAwNSsniT2pAh4oY1T2zRIO
ADNXtZWCat6szvFrAiA3qpsU0MAKJ1/NtyWs8ecDzBG3H/fnNz+ePr37fqC6GA==
-----END CERTIFICATE-----
""";
    internal const string lCn7 = """
-----BEGIN CERTIFICATE-----
MIIBXTCCAQOgAwIBAgICAJswCgYIKoZIzj0EAwIwEzERMA8GA1UEAwwIUm9vdCBE
TlMwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAUMRIwEAYDVQQDDAlv
dGhlci5vcmcwWTATBgcqhkjOPQIBBggqhkjOPQMBBwNCAARXzI08mD9kcSlgG+yD
c4uZGxpZ0yXC0FGCQklMbybDjAUiSZZbxUJoZImXEeu6qN+rdX2DLOgOD2+i689E
QbWQo0YwRDAMBgNVHRMBAf8EAjAAMA4GA1UdDwEB/wQEAwIHgDATBgNVHSUEDDAK
BggrBgEFBQcDATAPBgNVHREECDAGhwQKAAABMAoGCCqGSM49BAMCA0gAMEUCIQCt
4kUKKzRVCoy61lKBxsPiDM1v+V59u0+1YdvcGc/SNgIgVyLduErc0PH0vzuI+LZw
W4hiHg985OpDsKb1O3CwOi0=
-----END CERTIFICATE-----
""";
    internal const string lCn8 = """
-----BEGIN CERTIFICATE-----
MIIBTzCB9qADAgECAgIAnDAKBggqhkjOPQQDAjATMREwDwYDVQQDDAhSb290IERO
UzAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMBgxFjAUBgNVBAMMDXhf
eS5vdGhlci5vcmcwWTATBgcqhkjOPQIBBggqhkjOPQMBBwNCAAQercWmaLyZ7skC
1XKVb5lx8pNu6hNn6+k6GGH8VIrBjJZRpyORNDQ0DzDryD0aX3iTvnZzuL7pocip
YEHS1XHbozUwMzAMBgNVHRMBAf8EAjAAMA4GA1UdDwEB/wQEAwIHgDATBgNVHSUE
DDAKBggrBgEFBQcDATAKBggqhkjOPQQDAgNIADBFAiEA8IjU/d25Hffen+AmxYgS
bYvrVf7Yi1P4YMb9aZahnv4CIGTbXUZ/S8rpPmrGZcmv11wAkhRlj9smI+9K5hFz
L/+E
-----END CERTIFICATE-----
""";
    internal const string lCn9 = """
-----BEGIN CERTIFICATE-----
MIIBUDCB96ADAgECAgIAnTAKBggqhkjOPQQDAjATMREwDwYDVQQDDAhSb290IERO
UzAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMBkxFzAVBgNVBAMMDnd3
dy5vdGhlci5vcmcuMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEWG824MFQnrTQ
EFlTw6GE14193rAuUmiQpiQYOSQiyoHgV1u4MK1xW1iqNcSb45tIeLgL1WUSNuie
zFYtJQdkYqM1MDMwDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0l
BAwwCgYIKwYBBQUHAwEwCgYIKoZIzj0EAwIDSAAwRQIgTKs6wcCBjQr4/mcdDLfB
AmlXFF/i6mlOl4pV8ywQnTYCIQCQB5jOBiBD1deGrPxqXR2I4q/JrpWNYBbtAWxr
wtzvWg==
-----END CERTIFICATE-----
""";
    internal const string lCn10 = """
-----BEGIN CERTIFICATE-----
MIIBTTCB9KADAgECAgIAnjAKBggqhkjOPQQDAjATMREwDwYDVQQDDAhSb290IERO
UzAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMBYxFDASBgNVBAMMCyou
b3RoZXIub3JnMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE1BlkSPfXLUHbhvpr
+i3/k8RPVU0BDGxPB/1uI/tHl7naxTaJAZKngqyNBb48NUW8zTyGGJfOLYu+iRq7
wJr3eaM1MDMwDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAww
CgYIKwYBBQUHAwEwCgYIKoZIzj0EAwIDSAAwRQIgSe1S5BLwqQLdweQ7tlTZQZ+d
l63eBywhwOjKKyhwlosCIQClpKi7YdxMavnkWpsMtB+UQ3N5lTcLZqp9KXKFPiIH
zA==
-----END CERTIFICATE-----
""";
    internal const string lCnLongS = """
-----BEGIN CERTIFICATE-----
MIIBUDCB96ADAgECAgIAnzAKBggqhkjOPQQDAjATMREwDwYDVQQDDAhSb290IERO
UzAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMBkxFzAVBgNVBAMMDm1p
Y3Jvxb9vZnQuY29tMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE9WN7lCUJOccg
r4FTPnHGkAEGBQBKe28PSMglQdUNB1+gaQ7wLhdZclD/sWDfiW4yxKff5a9CD+Zr
ksXXWFZvUqM1MDMwDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0l
BAwwCgYIKwYBBQUHAwEwCgYIKoZIzj0EAwIDSAAwRQIgfb2xhQ/s555szaF2KuTB
+/4Wuj6OapbJjXrBY1xgZMQCIQDw9GDx1+N7m/ESkCzYU62VWG1gdmckjGVrDG1B
/zHP1w==
-----END CERTIFICATE-----
""";
    internal const string lCnTwo = """
-----BEGIN CERTIFICATE-----
MIIBXzCCAQSgAwIBAgICAKAwCgYIKoZIzj0EAwIwEzERMA8GA1UEAwwIUm9vdCBE
TlMwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAmMQwwCgYDVQQDDANm
b28xFjAUBgNVBAMMDXd3dy5vdGhlci5vcmcwWTATBgcqhkjOPQIBBggqhkjOPQMB
BwNCAAS9UMIFfFzH6MCpQrhScBMIH4HanrjOPrRzWTtqo+fEN3pnDSWPn2lPGqKZ
0Yu07w9LTje+pqybIYaFVYsQCXyPozUwMzAMBgNVHRMBAf8EAjAAMA4GA1UdDwEB
/wQEAwIHgDATBgNVHSUEDDAKBggrBgEFBQcDATAKBggqhkjOPQQDAgNJADBGAiEA
466iY/b97Xhsbc02FoFhZFS9jo+bFfnG4Hs8rtSciPQCIQC3hCB9aPYZquhLTicD
GAstoHPLDQMxzjOstJXoFlBrdw==
-----END CERTIFICATE-----
""";
    internal const string lCnMulti = """
-----BEGIN CERTIFICATE-----
MIIBWTCCAQCgAwIBAgICAKEwCgYIKoZIzj0EAwIwEzERMA8GA1UEAwwIUm9vdCBE
TlMwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAiMSAwCAYDVQQKDAF4
MBQGA1UEAwwNd3d3Lm90aGVyLm9yZzBZMBMGByqGSM49AgEGCCqGSM49AwEHA0IA
BKDbDpfBjrQbGnnEk2iEOfftNSTIxH/ks4L9hqPHkV7/tlAk0xlOPBN3QLS3dNR+
NQruHpqSuFUEppXJJC/6wB2jNTAzMAwGA1UdEwEB/wQCMAAwDgYDVR0PAQH/BAQD
AgeAMBMGA1UdJQQMMAoGCCsGAQUFBwMBMAoGCCqGSM49BAMCA0cAMEQCIDqs5aer
Q3WL4l87THBgPvCSLvfsYLiDR9M6zEv9yGXnAiB+Ynm9iqqSdv8SkIu1yPR6V9Yy
WZxzJxCKhEyW52kuTw==
-----END CERTIFICATE-----
""";
    internal const string lDnsDot = """
-----BEGIN CERTIFICATE-----
MIIBYzCCAQigAwIBAgICAKIwCgYIKoZIzj0EAwIwEzERMA8GA1UEAwwIUm9vdCBE
TlMwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAPMQ0wCwYDVQQDDARs
ZWFmMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEgAF7wDiNjWAmQfvEsMfhKAli
nI4BQ0DH79DuM0Li3UNhATbt0GPeQfQ4b2KDp5IcoA8MUl3DcMjdo4fC1ZOgTqNQ
ME4wDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYIKwYB
BQUHAwEwGQYDVR0RBBIwEIIOd3d3Lm90aGVyLm9yZy4wCgYIKoZIzj0EAwIDSQAw
RgIhAL4lA7nJOPZQoPwGfIaNOf8LDkh/i5o29PWRi1GsgjGuAiEAu6nqGw+Ef881
EzaTXBW/gMcUyOrJ6kcnE/dYvL9ReKM=
-----END CERTIFICATE-----
""";
    internal const string lDnsStar = """
-----BEGIN CERTIFICATE-----
MIIBYDCCAQWgAwIBAgICAKMwCgYIKoZIzj0EAwIwEzERMA8GA1UEAwwIUm9vdCBE
TlMwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAPMQ0wCwYDVQQDDARs
ZWFmMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE+PW6zzTOK8xPwvJTm1zA0yAm
lau15RRi/aaUHvwsRl4L0q+YVcbs+NxW2+HPq7IL89OZFM9GmjRK5oc/rk2I86NN
MEswDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYIKwYB
BQUHAwEwFgYDVR0RBA8wDYILKi5vdGhlci5vcmcwCgYIKoZIzj0EAwIDSQAwRgIh
AJtQqYPUhDIEdHj/kQWRFT+DvnqvtQIKy1ZR5+7fcXKwAiEA4Mls84UV5g2x4gHv
h4J0hL6kv2iZfSaknO2xdPscsMA=
-----END CERTIFICATE-----
""";
    internal const string iNc2 = """
-----BEGIN CERTIFICATE-----
MIIBXjCCAQOgAwIBAgICAKUwCgYIKoZIzj0EAwIwEzERMA8GA1UEAwwIUm9vdCBE
TlMwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAUMRIwEAYDVQQDDAlJ
bnRlciBOQzIwWTATBgcqhkjOPQIBBggqhkjOPQMBBwNCAATJYTXJ1BQmvVbecWgK
gDUI2qkrAGFJWIo2Do9Y+pMqku/aNrzb2zsloaC4xDIcc7pypdhXpHv2LkRAM7b6
np2Ho0YwRDAPBgNVHRMBAf8EBTADAQH/MA4GA1UdDwEB/wQEAwIBBjAhBgNVHR4B
Af8EFzAVoBMwEYIPd3d3LmV4YW1wbGUuY29tMAoGCCqGSM49BAMCA0kAMEYCIQDA
8b/HBBwKzBZUpMTjiN+LraA3+qirVcgkATYm9cvvyAIhAJigkvNk7sl+NrvSlY3f
Vkxqv2PaZ7b8LViogDoJy6Ho
-----END CERTIFICATE-----
""";
    internal const string lI1 = """
-----BEGIN CERTIFICATE-----
MIIBZTCCAQqgAwIBAgICAKYwCgYIKoZIzj0EAwIwFDESMBAGA1UEAwwJSW50ZXIg
TkMyMB4XDTI2MDEwMTAwMDAwMFoXDTM2MDEwMTAwMDAwMFowDzENMAsGA1UEAwwE
bGVhZjBZMBMGByqGSM49AgEGCCqGSM49AwEHA0IABFd4Ao8GziD/y5hAQNpssbY3
KGughVbcmcqrUjaT7QljzFtl2PKaFU9Slb1eh+EsjhVPA6fFA9aItrxiwMVdhp+j
UTBPMAwGA1UdEwEB/wQCMAAwDgYDVR0PAQH/BAQDAgeAMBMGA1UdJQQMMAoGCCsG
AQUFBwMBMBoGA1UdEQQTMBGCD3d3dy5leGFtcGxlLmNvbTAKBggqhkjOPQQDAgNJ
ADBGAiEAp02CcpeQJkfwBA4b3PFxdr7t3Rdo8ZT4sjzZmAxxLlICIQDP7DdGXuy9
ZlbOW6MziWZuPARCneJ870ehW6LbLFVwUw==
-----END CERTIFICATE-----
""";
    internal const string lI2 = """
-----BEGIN CERTIFICATE-----
MIIBXzCCAQagAwIBAgICAKcwCgYIKoZIzj0EAwIwFDESMBAGA1UEAwwJSW50ZXIg
TkMyMB4XDTI2MDEwMTAwMDAwMFoXDTM2MDEwMTAwMDAwMFowDzENMAsGA1UEAwwE
bGVhZjBZMBMGByqGSM49AgEGCCqGSM49AwEHA0IABG2ilWImrF6DncwfuE4+VCoY
JPaWAcojVjJsV4lePaKCwWsx78zuOT5Z31sGsI+mg1dMtxs239EpEO9bvlD202qj
TTBLMAwGA1UdEwEB/wQCMAAwDgYDVR0PAQH/BAQDAgeAMBMGA1UdJQQMMAoGCCsG
AQUFBwMBMBYGA1UdEQQPMA2CC2V4YW1wbGUuY29tMAoGCCqGSM49BAMCA0cAMEQC
IAhUGQMoKNCiM/l3LfFAA+t3INE9n6qiz72W3P6rmdrJAiATC/PpYkeNtfcK9Q2E
w4XlaIMXWduK1TdpYbFA1mQnUw==
-----END CERTIFICATE-----
""";
    internal const string rPlain = """
-----BEGIN CERTIFICATE-----
MIIBOzCB46ADAgECAgIAqDAKBggqhkjOPQQDAjAVMRMwEQYDVQQDDApSb290IFBs
YWluMB4XDTI2MDEwMTAwMDAwMFoXDTM2MDEwMTAwMDAwMFowFTETMBEGA1UEAwwK
Um9vdCBQbGFpbjBZMBMGByqGSM49AgEGCCqGSM49AwEHA0IABMJOul5UC6D997nQ
R8Jwk7PTFLIzlGbJaUmg3W7LpBaFfhitbfsMDk8nYtreXnwpT1H9LhtzgR4UwbOa
sTu3yCyjIzAhMA8GA1UdEwEB/wQFMAMBAf8wDgYDVR0PAQH/BAQDAgEGMAoGCCqG
SM49BAMCA0cAMEQCIBbsz2g/t6LTTAH/6pW6R7fKEKXeT+c+2XP2Lz1uiO34AiAH
hp9bk7zI74xQKzH3xWq/ZnAHUeW741D4siyAEl6m4w==
-----END CERTIFICATE-----
""";
    internal const string iP = """
-----BEGIN CERTIFICATE-----
MIIBVjCB/aADAgECAgIAqTAKBggqhkjOPQQDAjAVMRMwEQYDVQQDDApSb290IFBs
YWluMB4XDTI2MDEwMTAwMDAwMFoXDTM2MDEwMTAwMDAwMFowEjEQMA4GA1UEAwwH
SW50ZXIgUDBZMBMGByqGSM49AgEGCCqGSM49AwEHA0IABHppNxoZ1rzhqsxavjbU
eodFyAi8Nh19CmMnZt80pHmT659InepUmeX4zpCnlvaExcCN4pUTAK9dvOjqTAdw
KtKjQDA+MA8GA1UdEwEB/wQFMAMBAf8wDgYDVR0PAQH/BAQDAgEGMBsGA1UdHgEB
/wQRMA+hDTALgglvdGhlci5vcmcwCgYIKoZIzj0EAwIDSAAwRQIgCxngDGJiJRTB
3d+MOWT8gLYyzcHyYrcBmNxi/JYwKakCIQC/OqUyMlXnR20AXGMt6+zzL4twelXU
TFdu89dpNogJFw==
-----END CERTIFICATE-----
""";
    internal const string lI3 = """
-----BEGIN CERTIFICATE-----
MIIBXjCCAQSgAwIBAgICAKowCgYIKoZIzj0EAwIwEjEQMA4GA1UEAwwHSW50ZXIg
UDAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMA8xDTALBgNVBAMMBGxl
YWYwWTATBgcqhkjOPQIBBggqhkjOPQMBBwNCAAT+MagZTz/D1PIHSvSHnNwSaspl
BHlM2m5f7DG5xcnRIOPm8z6h2A/xhanhWzXzdH05zD+lJFneVmFEJ70DQT++o00w
SzAMBgNVHRMBAf8EAjAAMA4GA1UdDwEB/wQEAwIHgDATBgNVHSUEDDAKBggrBgEF
BQcDATAWBgNVHREEDzANggthLm90aGVyLm9yZzAKBggqhkjOPQQDAgNIADBFAiEA
3jo9ai68b1s0BPwt1soB6rAhacBo4dlyTQNDwMB9dGsCIHALvawgMoELYMM4gLtj
sYbtCCZo8a/Gasqzv8FHW2Zg
-----END CERTIFICATE-----
""";
    internal const string iName = """
-----BEGIN CERTIFICATE-----
MIIBPzCB5qADAgECAgIAqzAKBggqhkjOPQQDAjATMREwDwYDVQQDDAhSb290IERO
UzAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMBoxGDAWBgNVBAMMD2lu
dGVyLm90aGVyLm9yZzBZMBMGByqGSM49AgEGCCqGSM49AwEHA0IABBpTP6Lu4CZj
p7nn243ABdN37tJzL5Ur6VDZsZSxylYVMpBUsqtRzcG8NmWje8kprkcXWOUjUfOQ
ZqlZhAOLN16jIzAhMA8GA1UdEwEB/wQFMAMBAf8wDgYDVR0PAQH/BAQDAgEGMAoG
CCqGSM49BAMCA0gAMEUCIBcbhVjDzDGRxSv8zwYL9hphS+snicd1V4KDnMW+IXi5
AiEAoT5PwhR3qnzb28jxNfVuzO85alBCmits4/HaXcmEgbY=
-----END CERTIFICATE-----
""";
    internal const string lI4 = """
-----BEGIN CERTIFICATE-----
MIIBaTCCARCgAwIBAgICAKwwCgYIKoZIzj0EAwIwGjEYMBYGA1UEAwwPaW50ZXIu
b3RoZXIub3JnMB4XDTI2MDEwMTAwMDAwMFoXDTM2MDEwMTAwMDAwMFowDzENMAsG
A1UEAwwEbGVhZjBZMBMGByqGSM49AgEGCCqGSM49AwEHA0IABFY39mgr0h+oE1Nf
8PVLLEL+5rNgEY9n9WXBB690yo+CS8INgREcae5DeNV0/g7gL0SUw3eI07zzhhxf
+WEE9iKjUTBPMAwGA1UdEwEB/wQCMAAwDgYDVR0PAQH/BAQDAgeAMBMGA1UdJQQM
MAoGCCsGAQUFBwMBMBoGA1UdEQQTMBGCD3d3dy5leGFtcGxlLmNvbTAKBggqhkjO
PQQDAgNHADBEAiA7+qGnLzOWdjdUmCXeGJZcsLCwKqDkxen5/0UN6PX3DwIgIZ3b
8xoJSTgXOWz1e0pY4CgpH7Kd2tP4EbdZZlZ5pVE=
-----END CERTIFICATE-----
""";
    internal const string iDir = """
-----BEGIN CERTIFICATE-----
MIIBUzCB+aADAgECAgIArTAKBggqhkjOPQQDAjATMREwDwYDVQQDDAhSb290IERp
cjAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMC0xCzAJBgNVBAYTAlVT
MQ4wDAYDVQQKDAVPdGhlcjEOMAwGA1UEAwwFSW50ZXIwWTATBgcqhkjOPQIBBggq
hkjOPQMBBwNCAATZZQAgFYOvTuZfcWMQs3f16rcdJp3v494Bbm+dH/MqeXozO80H
IpKidPm0lEZ/GsOwCQZ2HGQz6lWlgVd9NhtWoyMwITAPBgNVHRMBAf8EBTADAQH/
MA4GA1UdDwEB/wQEAwIBBjAKBggqhkjOPQQDAgNJADBGAiEA0dp+8tV8QjAYKWId
Se9BEVBQea4WJg5uiNTPFB0FkQoCIQDKsH3KFme8FJrzp8gTCkcqPkIbBPsNiJbs
Oe+cq/yR2g==
-----END CERTIFICATE-----
""";
    internal const string lI5 = """
-----BEGIN CERTIFICATE-----
MIIBfTCCASOgAwIBAgICAK4wCgYIKoZIzj0EAwIwLTELMAkGA1UEBhMCVVMxDjAM
BgNVBAoMBU90aGVyMQ4wDAYDVQQDDAVJbnRlcjAeFw0yNjAxMDEwMDAwMDBaFw0z
NjAxMDEwMDAwMDBaMCsxCzAJBgNVBAYTAlVTMQ0wCwYDVQQKDARBY21lMQ0wCwYD
VQQDDARsZWFmMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEunJAvBEzULX5gWbz
NvOGQve2x++fpmZv8/gedr5nIoS+eQ9Gn6sWCUWc1A/nThUYdJy8tLpaUFZIRTE8
UTcLzaM1MDMwDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAww
CgYIKwYBBQUHAwEwCgYIKoZIzj0EAwIDSAAwRQIhALnzE7xOWDfnBPkJEgZcakx8
qLTgQjaEPe5fA10t2OZZAiBR6vzyKDXu+ZFkpbER+b+rtqq96+SaWf4dpv3EzeEe
fA==
-----END CERTIFICATE-----
""";
    internal const string lDirSan1 = """
-----BEGIN CERTIFICATE-----
MIIBmjCCAUCgAwIBAgICAK8wCgYIKoZIzj0EAwIwEzERMA8GA1UEAwwIUm9vdCBE
aXIwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjArMQswCQYDVQQGEwJV
UzENMAsGA1UECgwEQWNtZTENMAsGA1UEAwwEbGVhZjBZMBMGByqGSM49AgEGCCqG
SM49AwEHA0IABL0xv1ryuqZdTQAqpYeVrBgvOHg2jWcnhC6uQGsoYS4ZA66tDL92
vcRfRLNyhzswyw6JCyS7y/wKCfkZCtV051WjbDBqMAwGA1UdEwEB/wQCMAAwDgYD
VR0PAQH/BAQDAgeAMBMGA1UdJQQMMAoGCCsGAQUFBwMBMDUGA1UdEQQuMCykKjAo
MQswCQYDVQQGEwJVUzENMAsGA1UECgwEQWNtZTEKMAgGA1UEAwwBeDAKBggqhkjO
PQQDAgNIADBFAiEAzR9jbe6FnD5CNNU1VJVJ8CjBuiNFb1+yEpUtdAbBsQQCIDqo
Rw1sHA9an5l25XM3W3x7Boxu8HNsStOh3Rp4H/oo
-----END CERTIFICATE-----
""";
    internal const string lDirSan2 = """
-----BEGIN CERTIFICATE-----
MIIBjjCCATWgAwIBAgICALAwCgYIKoZIzj0EAwIwEzERMA8GA1UEAwwIUm9vdCBE
aXIwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjArMQswCQYDVQQGEwJV
UzENMAsGA1UECgwEQWNtZTENMAsGA1UEAwwEbGVhZjBZMBMGByqGSM49AgEGCCqG
SM49AwEHA0IABPQhf1m5IL4+ifdJtH0lfL20bbzWsxe1KZgMZD+GttEoqMBSk69W
7Ae0CPDoGy8P1T30EiWRZCvfdk7lJjtrXvajYTBfMAwGA1UdEwEB/wQCMAAwDgYD
VR0PAQH/BAQDAgeAMBMGA1UdJQQMMAoGCCsGAQUFBwMBMCoGA1UdEQQjMCGkHzAd
MQswCQYDVQQGEwJVUzEOMAwGA1UECgwFT3RoZXIwCgYIKoZIzj0EAwIDRwAwRAIg
C3GpDPkVnFyvmXpMzEZYpPsSW3+RvNAykTeKIL1xZA0CIBmOMqnfWE2/uiNamtdd
iIeTIjIP0HDK8JYOXhX5ZZhf
-----END CERTIFICATE-----
""";
    internal const string rDirEx = """
-----BEGIN CERTIFICATE-----
MIIBbzCCARWgAwIBAgICALEwCgYIKoZIzj0EAwIwFTETMBEGA1UEAwwKUm9vdCBE
aXJFeDAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMBUxEzARBgNVBAMM
ClJvb3QgRGlyRXgwWTATBgcqhkjOPQIBBggqhkjOPQMBBwNCAASk1texnCPptEyE
V7/1shalZQT2KmDRUdHVbzug0YG42l2wgj/Aa5kUf3dOSF7sVcc/ii0/WA7WYOfI
X5IlB5PBo1UwUzAPBgNVHRMBAf8EBTADAQH/MA4GA1UdDwEB/wQEAwIBBjAwBgNV
HR4BAf8EJjAkoSIwIKQeMBwxCzAJBgNVBAYTAlVTMQ0wCwYDVQQKDARBY21lMAoG
CCqGSM49BAMCA0gAMEUCIBbnXX5di6OQbaJTzr3mWto+/A2wuIDIXo1Okh01Np3I
AiEArHKIYcS2eUiE/VT3OTvsbjZKtKCStyeUIWvZyaLH+1w=
-----END CERTIFICATE-----
""";
    internal const string lDirEx1 = """
-----BEGIN CERTIFICATE-----
MIIBgTCCASagAwIBAgICALIwCgYIKoZIzj0EAwIwFTETMBEGA1UEAwwKUm9vdCBE
aXJFeDAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMA8xDTALBgNVBAMM
BGxlYWYwWTATBgcqhkjOPQIBBggqhkjOPQMBBwNCAARCNNhSp/uXdYJ7+Vf3y6ik
X8Of/jHqb43qUdFrgZq1bBCnHpuGGONZWm4tBYTD1YOspLfYqS8fyiHi9+Iphl4i
o2wwajAMBgNVHRMBAf8EAjAAMA4GA1UdDwEB/wQEAwIHgDATBgNVHSUEDDAKBggr
BgEFBQcDATA1BgNVHREELjAspCowKDELMAkGA1UEBhMCVVMxDTALBgNVBAoMBEFj
bWUxCjAIBgNVBAMMAXgwCgYIKoZIzj0EAwIDSQAwRgIhAKOo0LGIWUN+S6vk2TEe
rj3T6KKMQkR1UtKVFt6a9cbOAiEA1nZ/jcqjBv8pfqGbj+kLwiybA7xA0FR7gUJ0
Vlh0Dfw=
-----END CERTIFICATE-----
""";
    internal const string lDirEx2 = """
-----BEGIN CERTIFICATE-----
MIIBZTCCAQugAwIBAgICALMwCgYIKoZIzj0EAwIwFTETMBEGA1UEAwwKUm9vdCBE
aXJFeDAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMCsxCzAJBgNVBAYT
AlVTMQ0wCwYDVQQKDARBY21lMQ0wCwYDVQQDDARsZWFmMFkwEwYHKoZIzj0CAQYI
KoZIzj0DAQcDQgAEaRKfM09bOjTEZ/FyYBbcu1sg7p/z+LT/R+UbtSRZMmZwIM7C
OsfH6AsChpufHECDzuUzcvkwJiLUQzNrvIVA26M1MDMwDAYDVR0TAQH/BAIwADAO
BgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYIKwYBBQUHAwEwCgYIKoZIzj0EAwID
SAAwRQIgEP8F/67UN0ATji7X5Pev0PkLY6jqJMJSMb65B9vVEe0CIQCQLuC2zxly
J9jFRnJJ1+bPf1ZzJ2XyI2/UyHK6fvWK+A==
-----END CERTIFICATE-----
""";
    internal const string lDirEx3 = """
-----BEGIN CERTIFICATE-----
MIIBkjCCATigAwIBAgICALQwCgYIKoZIzj0EAwIwFTETMBEGA1UEAwwKUm9vdCBE
aXJFeDAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMCwxCzAJBgNVBAYT
AlVTMQ4wDAYDVQQKDAVPdGhlcjENMAsGA1UEAwwEbGVhZjBZMBMGByqGSM49AgEG
CCqGSM49AwEHA0IABDMoOGwQMQt5Xn/OAXZnHysan8oI0e6EPH4vtmGbxvnOjoxC
rbFjIddxeNYYXSHLqzuzeVyk6ehTO0bPCCiZ2eOjYTBfMAwGA1UdEwEB/wQCMAAw
DgYDVR0PAQH/BAQDAgeAMBMGA1UdJQQMMAoGCCsGAQUFBwMBMCoGA1UdEQQjMCGk
HzAdMQswCQYDVQQGEwJVUzEOMAwGA1UECgwFT3RoZXIwCgYIKoZIzj0EAwIDSAAw
RQIhAMlmbg8ITWYJYyFoDPFXzmBN+sZR/6TjHmFoZG/NEDiCAiAx/GHHDzs9Ry/0
5ZYdj2ZKnfBgCoFjoZdqgnoSQi8HMw==
-----END CERTIFICATE-----
""";
    internal const string rMulti = """
-----BEGIN CERTIFICATE-----
MIIBbTCCAROgAwIBAgICALUwCgYIKoZIzj0EAwIwFTETMBEGA1UEAwwKUm9vdCBN
dWx0aTAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMBUxEzARBgNVBAMM
ClJvb3QgTXVsdGkwWTATBgcqhkjOPQIBBggqhkjOPQMBBwNCAASO6Oer+sGZTuHE
wKs80azTJHnxm5xk3KZTKdDX5aa3UvhnwIiag2IwXmYSCBy8xjciZ5FPcBoPt+mi
5kaDldORo1MwUTAPBgNVHRMBAf8EBTADAQH/MA4GA1UdDwEB/wQEAwIBBjAuBgNV
HR4BAf8EJDAioCAwHqQcMBoxGDALBgNVBAoMBEFjbWUwCQYDVQQGEwJVUzAKBggq
hkjOPQQDAgNIADBFAiEAtyIOtT3EEX9+QVv6cDPi3Th8+FaS0IK1ZkWFEWWgFOsC
IBIejZh8C142jPXsP3UJIanvjOG793emJADKkOmiOICn
-----END CERTIFICATE-----
""";
    internal const string lMulti1 = """
-----BEGIN CERTIFICATE-----
MIIBYzCCAQmgAwIBAgICALYwCgYIKoZIzj0EAwIwFTETMBEGA1UEAwwKUm9vdCBN
dWx0aTAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMCkxGDAJBgNVBAYT
AlVTMAsGA1UECgwEQWNtZTENMAsGA1UEAwwEbGVhZjBZMBMGByqGSM49AgEGCCqG
SM49AwEHA0IABDeR8BLSbXhsLQKEYVHBQ66TyhQ+JEQ96YUXbJ6EOmG8VZfdybPT
UMzseyYWK/yK+rhlt46x+uaWcE9z2jY6vw+jNTAzMAwGA1UdEwEB/wQCMAAwDgYD
VR0PAQH/BAQDAgeAMBMGA1UdJQQMMAoGCCsGAQUFBwMBMAoGCCqGSM49BAMCA0gA
MEUCIQDqkjbic6yF3s+NSW7DZ7hIiGu8hOQNOc+NJSlNVttraAIgb3BnevNveDRT
mMCvycGKmM9ZBkbZI+RkNUVorTX7b2g=
-----END CERTIFICATE-----
""";
    internal const string lMulti2 = """
-----BEGIN CERTIFICATE-----
MIIBZTCCAQqgAwIBAgICALcwCgYIKoZIzj0EAwIwFTETMBEGA1UEAwwKUm9vdCBN
dWx0aTAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMCoxGTAJBgNVBAYT
AlVTMAwGA1UECgwFT3RoZXIxDTALBgNVBAMMBGxlYWYwWTATBgcqhkjOPQIBBggq
hkjOPQMBBwNCAAQQp7kQkSRoWolPWXDJROasB2ihn1BabiVlrX58f+nfyjI6AYOa
U74VqTjUUZ50CI4KZj2mb0J9F8DJn1jOZA+WozUwMzAMBgNVHRMBAf8EAjAAMA4G
A1UdDwEB/wQEAwIHgDATBgNVHSUEDDAKBggrBgEFBQcDATAKBggqhkjOPQQDAgNJ
ADBGAiEAnEPcOpz4+Q7BANkHOb9IfLnz5be1I+v33806w7nGseICIQCIXBOKL+4G
XhrB1VhdjvmvXEpa8Ix1OkqzoNuznj8OfA==
-----END CERTIFICATE-----
""";
    internal const string lUri6 = """
-----BEGIN CERTIFICATE-----
MIIBcDCCARegAwIBAgICALgwCgYIKoZIzj0EAwIwEzERMA8GA1UEAwwIUm9vdCBV
UkkwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAPMQ0wCwYDVQQDDARs
ZWFmMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEIbrI8FRxtRHVKs9iaX2g2uf0
qpDO2bnF8MSpWSc5hoCXVVqlx4wCZ506bvb5jMYn19jYAjxQAtB7vLlUYBQiSKNf
MF0wDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYIKwYB
BQUHAwEwKAYDVR0RBCEwH4YdaHR0cHM6Ly9ldmlsLmNvbT8uZXhhbXBsZS5jb20w
CgYIKoZIzj0EAwIDRwAwRAIgcxwp9j4xRZVAjzcmfJyP8GPjLBV1JuPeDE5g59Jk
eDwCIB+hMvAEc/iS0ovZPt2q14wtkiYBaS6c1IC5w0KFNGwY
-----END CERTIFICATE-----
""";
    internal const string lUri7 = """
-----BEGIN CERTIFICATE-----
MIIBZDCCAQqgAwIBAgICALkwCgYIKoZIzj0EAwIwEzERMA8GA1UEAwwIUm9vdCBV
UkkwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAPMQ0wCwYDVQQDDARs
ZWFmMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEb3AVJJV5vZDkEc2P1a8iVWG7
pI3CDe+j4U4nRI8WJAf6aq8BLfnySZ1tjMbo3jfEpHZFVXKK37PnWfUw3zlc7aNS
MFAwDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYIKwYB
BQUHAwEwGwYDVR0RBBQwEoYQaHR0cHM6Ly9ldmlsLmNvbTAKBggqhkjOPQQDAgNI
ADBFAiEA29lDWD6yWWVE3hOgHw5MSnFKsvvPntEXI16UKv+dEAYCIFbcM8LXfM6N
3ZfpxBR4NLumKa+l+Kb07e1y4sFJb09N
-----END CERTIFICATE-----
""";
    internal const string lUri8 = """
-----BEGIN CERTIFICATE-----
MIIBbDCCARKgAwIBAgICALowCgYIKoZIzj0EAwIwEzERMA8GA1UEAwwIUm9vdCBV
UkkwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAPMQ0wCwYDVQQDDARs
ZWFmMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEgJfU1Ej24jnxlIFUmF2gPG5M
SZolIT/JDvc7mzwvVAKrn7D9c5TKKsFjdWt+cNfVdOn7TNhlxZzqlKHjlSGGRqNa
MFgwDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYIKwYB
BQUHAwEwIwYDVR0RBBwwGoYYaHR0cHM6Ly91QGEuZXhhbXBsZS5jb20vMAoGCCqG
SM49BAMCA0gAMEUCIC1fEc/XckGqjcgbulQGJpIUEeyiZ/HrgDeAgc0I3REYAiEA
03PBaLiR8FAZFCvk0pfu6KpIc4+2buFXQLIAKJAwO48=
-----END CERTIFICATE-----
""";
    internal const string lUri9 = """
-----BEGIN CERTIFICATE-----
MIIBazCCARGgAwIBAgICALswCgYIKoZIzj0EAwIwEzERMA8GA1UEAwwIUm9vdCBV
UkkwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAPMQ0wCwYDVQQDDARs
ZWFmMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEePrsyOV1Wkwsc3kh4f7uVjpo
/lcz4ovItelzIyzz9tWcvC5h0d+Ek4CjY05FY6i2MzKCYfh1QJY+KN4u8YK9UKNZ
MFcwDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYIKwYB
BQUHAwEwIgYDVR0RBBswGYYXaHR0cHM6Ly9hLmV4YW1wbGUuY29tP3gwCgYIKoZI
zj0EAwIDSAAwRQIhANtNBVSjvM/nVY4n13Uy3cSUEQ7g6FiL3a9XznAIBWBkAiAK
mY4W2HOdUQHPktrQ2b9XICOOk6X9O/Yv8+rcIcEG5g==
-----END CERTIFICATE-----
""";
    internal const string lUri12 = """
-----BEGIN CERTIFICATE-----
MIIBbjCCAROgAwIBAgICALwwCgYIKoZIzj0EAwIwEzERMA8GA1UEAwwIUm9vdCBV
UkkwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAPMQ0wCwYDVQQDDARs
ZWFmMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE1Ai3K/O6JQELVieiIIM9V5S6
TftTjgdaZDAZIWzrtk6+J9skUaFdaG1qnE35w8/YzkE6DYfAKyqcinhV0Gw0u6Nb
MFkwDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYIKwYB
BQUHAwEwJAYDVR0RBB0wG4YZaHR0cHM6Ly9hLmV4YW1wbGUuY29tL3g6MTAKBggq
hkjOPQQDAgNJADBGAiEA2J9uSOo0vqGl4BLiqhoyMHSU9OihLzHdgUot85jiKlgC
IQCSN0W+hlBxsUMTpT46Ud4xkDAMtMmnfUNjWXo0Dv364Q==
-----END CERTIFICATE-----
""";
    internal const string lUri13 = """
-----BEGIN CERTIFICATE-----
MIIBdDCCARqgAwIBAgICAL0wCgYIKoZIzj0EAwIwEzERMA8GA1UEAwwIUm9vdCBV
UkkwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAPMQ0wCwYDVQQDDARs
ZWFmMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEgxRH4hWdFED9VyXdWIZ0kDj3
pXzY/O9HQVJez6DQX7pk5vweEtkXNTJJbezxrNsDX1+bXHlV3tsgqrn/3eQnqKNi
MGAwDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYIKwYB
BQUHAwEwKwYDVR0RBCQwIoYgaHR0cHM6Ly9hLmV4YW1wbGUuY29tL3hAZXZpbC5j
b20wCgYIKoZIzj0EAwIDSAAwRQIgbR3htJmHO8iOQV16UPLLaZxsDbuv4c3qO2p+
5MH4EaICIQDf7ZDgl9QkwEG8nI9EsiObZsNX1eLb3tD7GQirpS9mWw==
-----END CERTIFICATE-----
""";
    internal const string lUri10 = """
-----BEGIN CERTIFICATE-----
MIIBYjCCAQigAwIBAgICAL4wCgYIKoZIzj0EAwIwEzERMA8GA1UEAwwIUm9vdCBV
UkkwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAPMQ0wCwYDVQQDDARs
ZWFmMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEZ+98rQNO67lRc9JdeXp45C8z
Zm0WAfrVbYB72DyZB/NesS12puc4pi5fy/A3ISHBYjvI41BLrwZSjJPNFHScfqNQ
ME4wDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYIKwYB
BQUHAwEwGQYDVR0RBBIwEIYOaHR0cHM6Ly9bOjoxXS8wCgYIKoZIzj0EAwIDSAAw
RQIhAKAAqxZdqvSN9oEIhSAFPNu0sOJBegW9Mc0uDyu/8lDOAiBCLBAnWj/nUVHr
45rGXOkuNREJNKOnKwwQOxk1k/VfSA==
-----END CERTIFICATE-----
""";
    internal const string lUri11 = """
-----BEGIN CERTIFICATE-----
MIIBcTCCARigAwIBAgICAL8wCgYIKoZIzj0EAwIwEzERMA8GA1UEAwwIUm9vdCBV
UkkwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAPMQ0wCwYDVQQDDARs
ZWFmMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE9h4LhsNFvpf84Zyj49oUfDc0
92xpUSVu36jU44XDcS9Y/J3fdJtQWbTw7ZbO5v5WqthklYaVEhk5vAZSxrSgmaNg
MF4wDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYIKwYB
BQUHAwEwKQYDVR0RBCIwIIYeaHR0cHM6Ly9hLmV4YW1wbGUuY29tOjg0NDMveD95
MAoGCCqGSM49BAMCA0cAMEQCIAL+b0gK8bE+1DskIIiWvboUz2yXA4Lv73N9drKB
DEtcAiARnNYFn1+Cv1elPhL5a1RnGsolW/0G/GSmkAya2MC4fA==
-----END CERTIFICATE-----
""";
    internal const string rExMail = """
-----BEGIN CERTIFICATE-----
MIIBcjCCARigAwIBAgICAMAwCgYIKoZIzj0EAwIwFjEUMBIGA1UEAwwLUm9vdCBF
eE1haWwwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAWMRQwEgYDVQQD
DAtSb290IEV4TWFpbDBZMBMGByqGSM49AgEGCCqGSM49AwEHA0IABHbCqoIin+c3
e6Jq254BHoR8FZIZw4dRj2rXbTjhyNta8VH4SaTUFeN1QvL+x/NUk9NBoozwiG7p
4j2QUC6BDGijVjBUMA8GA1UdEwEB/wQFMAMBAf8wDgYDVR0PAQH/BAQDAgEGMDEG
A1UdHgEB/wQnMCWhIzAKgQguYmFkLm9yZzAJhgdiYWQub3JnMAqHCMCoAAD//wAA
MAoGCCqGSM49BAMCA0gAMEUCIQDnnTifWkW/NUh7QhTXAAESsDYjhX6NGAeUUvHe
vsLEpwIgUONHM9H1EZy745nsl2EWNAoKSej45LA9d9WMXEERZd0=
-----END CERTIFICATE-----
""";
    internal const string lExM1 = """
-----BEGIN CERTIFICATE-----
MIIBYTCCAQigAwIBAgICAMEwCgYIKoZIzj0EAwIwFjEUMBIGA1UEAwwLUm9vdCBF
eE1haWwwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAPMQ0wCwYDVQQD
DARsZWFmMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAElzc7NcH8uIOx4osXjbL5
RkcWLDCKSZlXl7IZa5mI7ujm5lxugcXMfjQdLlJZWuyq2eNnKA5u3sEBQZOV1DQe
JKNNMEswDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYI
KwYBBQUHAwEwFgYDVR0RBA8wDYELYUB4LmJhZC5vcmcwCgYIKoZIzj0EAwIDRwAw
RAIgaCaXkwb6R+cVDk9ui3pmp3Y6N0lpswlpgqYwE3xA3U0CIEN96TmHvDSbbsw4
TvItZssWo4BNK0NU/6pxq2SZivTo
-----END CERTIFICATE-----
""";
    internal const string lExM2 = """
-----BEGIN CERTIFICATE-----
MIIBaTCCAQ6gAwIBAgICAMIwCgYIKoZIzj0EAwIwFjEUMBIGA1UEAwwLUm9vdCBF
eE1haWwwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAPMQ0wCwYDVQQD
DARsZWFmMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE+oIj5efM1EYVwhzjrmXd
KJVxkSSz22zfriJGdKV9PuuFRnZiZAH2xLxjQg9CfQpTE25aJp50ebm0ovo98VM9
iKNTMFEwDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYI
KwYBBQUHAwEwHAYDVR0RBBUwE4YRaHR0cHM6Ly9iYWQub3JnL3gwCgYIKoZIzj0E
AwIDSQAwRgIhAIrdlt70T428NcG5BbY8RGawBHwUcrN546i0cSy8fUNLAiEAjKT9
xcVZR0wy/1k0eJrP2jIFrjjRuVU01Mv67DnDtys=
-----END CERTIFICATE-----
""";
    internal const string lExM3 = """
-----BEGIN CERTIFICATE-----
MIIBXDCCAQGgAwIBAgICAMMwCgYIKoZIzj0EAwIwFjEUMBIGA1UEAwwLUm9vdCBF
eE1haWwwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAPMQ0wCwYDVQQD
DARsZWFmMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEfWusxYAdscCQ7lTDAx9C
QB+OhFsJlcIXO3JpOjfLWJlf8tyA/dsZe1yFjXABX/LMCDn+N0iQqt91cMzxVjMb
2KNGMEQwDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYI
KwYBBQUHAwEwDwYDVR0RBAgwBocEwKgBATAKBggqhkjOPQQDAgNJADBGAiEAxVfk
RbWpBLpmmZkFGXDIOC4zzhs26eSwlUXsNS/aFOMCIQC2WyxncL8xCgYvLDliaPzU
Y7Dc+Uk8fiVElTA4hlP65Q==
-----END CERTIFICATE-----
""";
    internal const string lExM5 = """
-----BEGIN CERTIFICATE-----
MIIBajCCAQ+gAwIBAgICAMQwCgYIKoZIzj0EAwIwFjEUMBIGA1UEAwwLUm9vdCBF
eE1haWwwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAPMQ0wCwYDVQQD
DARsZWFmMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE9bu9RL5qwEn47BgwnWbG
IsCFYZZDbrynZabgzTAJSTj+6490q+BLgMCTNVtx2cAqMKlqeAZCOFpRAfS6daqh
tqNUMFIwDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYI
KwYBBQUHAwEwHQYDVR0RBBYwFIYSaHR0cHM6Ly94QGJhZC5vcmcvMAoGCCqGSM49
BAMCA0kAMEYCIQD0YhKQjTeI+UkBMASzi4qjJqePcQ5rS8OD/uBWfF5ddwIhAMNh
Y3jO0jU1NyVAHjdUZH51hcXLxcjgBWvsWEnr08IV
-----END CERTIFICATE-----
""";
    internal const string lExM6 = """
-----BEGIN CERTIFICATE-----
MIIBaDCCAQ6gAwIBAgICAMUwCgYIKoZIzj0EAwIwFjEUMBIGA1UEAwwLUm9vdCBF
eE1haWwwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAPMQ0wCwYDVQQD
DARsZWFmMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEnfZrsKMBrNuWtx3U9jen
cJ0Oyh6tLEdXJAXDVsfjnE3+bthx9psQ6JrMZzL6NPb7gDM//sIRMBB3y9BJ/46B
c6NTMFEwDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYI
KwYBBQUHAwEwHAYDVR0RBBUwE4YRaHR0cHM6Ly9iYWQub3JnP3EwCgYIKoZIzj0E
AwIDSAAwRQIhALbveoNIt5S2V9aBA8bg873qJcUIfKcb3aCLHpG8sK5lAiB9fyij
SkqLrNWXvftACoI0p/Ce3iHIYrOu5aDmGcok2w==
-----END CERTIFICATE-----
""";
    internal const string lExM7 = """
-----BEGIN CERTIFICATE-----
MIIBajCCARCgAwIBAgICAMYwCgYIKoZIzj0EAwIwFjEUMBIGA1UEAwwLUm9vdCBF
eE1haWwwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAPMQ0wCwYDVQQD
DARsZWFmMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAExM0iLVlZd49AhB3k5mrS
sUbDVKy08ZpCxlYkXgrhI0r4LsvSqh3dbqwtWcjEDbFLkiREeCCKDKT1M/E4V377
16NVMFMwDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYI
KwYBBQUHAwEwHgYDVR0RBBcwFYYTaHR0cHM6Ly9iYWQub3JnL3g6MTAKBggqhkjO
PQQDAgNIADBFAiBooOQnvC2/ODhetgBGs91YpfmUXsC5ADmHtxtm5l9AEgIhAObJ
EKiI1iZzETL+/qZwFa/Nk+uEdlygs12P1cWx4QCh
-----END CERTIFICATE-----
""";
    internal const string lExM8 = """
-----BEGIN CERTIFICATE-----
MIIBajCCARCgAwIBAgICAMcwCgYIKoZIzj0EAwIwFjEUMBIGA1UEAwwLUm9vdCBF
eE1haWwwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAPMQ0wCwYDVQQD
DARsZWFmMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEgU0lfPpOAJjoSF6/1v5M
ZZgruwSDO7LkRFXC/ZZeTVjK75cyxuZ1S1+GujclEyqkAtVdadDDoO2x21ha7Je3
+qNVMFMwDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYI
KwYBBQUHAwEwHgYDVR0RBBcwFYYTaHR0cHM6Ly9iYWQub3JnP2E6MTAKBggqhkjO
PQQDAgNIADBFAiEAx0lbAsnLo5x2eWNEQex9zNPUGxQ0wqSuCUb3WQqObOQCICYv
mFQ6hhOwJAeQ9a2aXyHF1GntF1DWTNUPCIz0sq1i
-----END CERTIFICATE-----
""";
    internal const string lExM4 = """
-----BEGIN CERTIFICATE-----
MIIBejCCASCgAwIBAgICAMgwCgYIKoZIzj0EAwIwFjEUMBIGA1UEAwwLUm9vdCBF
eE1haWwwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAPMQ0wCwYDVQQD
DARsZWFmMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEV47VRUdLItCwaNmZfIyo
x4ylhH7CU9WSezl4ciN2PHg0BKyuOGk++nleVgeCU/Y4fL2wnhza5lFQKQpgCU1y
PaNlMGMwDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYI
KwYBBQUHAwEwLgYDVR0RBCcwJYEKYUBnb29kLm9yZ4YRaHR0cHM6Ly9nb29kLm9y
Zy+HBAoAAAEwCgYIKoZIzj0EAwIDSAAwRQIgQ2OblCo6gHmtK2IzxFfQHjJNxmoz
A69RXlIMjfpZeGgCIQCr+mYq/S9VaeafkQ+rCBZa5cXk8ZH7atix73pvLlp1DA==
-----END CERTIFICATE-----
""";
    internal const string rMin = """
-----BEGIN CERTIFICATE-----
MIIBWzCCAQGgAwIBAgICAMkwCgYIKoZIzj0EAwIwEzERMA8GA1UEAwwIUm9vdCBN
aW4wHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjATMREwDwYDVQQDDAhS
b290IE1pbjBZMBMGByqGSM49AgEGCCqGSM49AwEHA0IABMocT91ImbsuX7hcTh6w
IsDLafFsAV25H8BJisXhzhD8wM4f/EUILmjp6Or5gqZHkfj4dgrW0njqEcKcL8Gx
41ajRTBDMA8GA1UdEwEB/wQFMAMBAf8wDgYDVR0PAQH/BAQDAgEGMCAGA1UdHgEB
/wQWMBSgEjAQggtleGFtcGxlLmNvbYABATAKBggqhkjOPQQDAgNIADBFAiBYw+66
hIX30g1p3SNtdX5ZzBGYectcIDQ1N+GnmTQ/TQIhAMXhhACPf3vEWfKEgnEel3IQ
/jYA2gioCA8bUK69XIH0
-----END CERTIFICATE-----
""";
    internal const string lM1 = """
-----BEGIN CERTIFICATE-----
MIIBYDCCAQWgAwIBAgICAMswCgYIKoZIzj0EAwIwEzERMA8GA1UEAwwIUm9vdCBN
aW4wHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAPMQ0wCwYDVQQDDARs
ZWFmMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEYMExGPhpoZg9vnn1LG/VZZVH
mJgYwQyak8rdj2MVLZeWHrpz/FS1eJMW6CAS+HQlTaX+dyYxOZKA51yHY9SNvKNN
MEswDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYIKwYB
BQUHAwEwFgYDVR0RBA8wDYILZXhhbXBsZS5jb20wCgYIKoZIzj0EAwIDSQAwRgIh
AKSgsfwzgUNmfEpg53B0pUvmZ90AwJb/FdbzoUAW/vRLAiEA8cJv+yxLW5UyAYu5
xSeHzlNwIs/VQBWbSGXbjfRxvXw=
-----END CERTIFICATE-----
""";
    internal const string rMax = """
-----BEGIN CERTIFICATE-----
MIIBXDCCAQGgAwIBAgICAMowCgYIKoZIzj0EAwIwEzERMA8GA1UEAwwIUm9vdCBN
YXgwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjATMREwDwYDVQQDDAhS
b290IE1heDBZMBMGByqGSM49AgEGCCqGSM49AwEHA0IABNFzwpaSuqauI0yjJnMu
o6dBRd+ExM4nGB+n3TlNKe2mZMT6WfmhLY+dVgy6fSBYRAGePQ6nNsDbs5tdcXFu
jSyjRTBDMA8GA1UdEwEB/wQFMAMBAf8wDgYDVR0PAQH/BAQDAgEGMCAGA1UdHgEB
/wQWMBSgEjAQggtleGFtcGxlLmNvbYEBBTAKBggqhkjOPQQDAgNJADBGAiEAw6vc
9JvI1oa7LsUTvFTmr81WS6Qh/dDX3vgjQs4yY+QCIQDhN9e3uTVMhEJTIyzH15uS
dDm4u1+DT7Jmgz0a08Xopw==
-----END CERTIFICATE-----
""";
    internal const string lM2 = """
-----BEGIN CERTIFICATE-----
MIIBYDCCAQWgAwIBAgICAMwwCgYIKoZIzj0EAwIwEzERMA8GA1UEAwwIUm9vdCBN
YXgwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAPMQ0wCwYDVQQDDARs
ZWFmMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEtSJl38NPfkx0HHxVnOSq7Rmj
Bz49Y9BQ9BgWbHuG//KPIGqKNCW5xjSeqRjxboKArQ3bENQxNLVWoyAKyOVB7qNN
MEswDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYIKwYB
BQUHAwEwFgYDVR0RBA8wDYILZXhhbXBsZS5jb20wCgYIKoZIzj0EAwIDSQAwRgIh
ANKtrqLDTZHxd3Je+E8t5ITnmckfqIDg1H8wL6RBA9wvAiEAnrsLHq92BR4n9VER
ccdfDG2O3a47LRY+YsTQLxMOytg=
-----END CERTIFICATE-----
""";
    internal const string lM3 = """
-----BEGIN CERTIFICATE-----
MIIBVjCB/qADAgECAgIAzTAKBggqhkjOPQQDAjATMREwDwYDVQQDDAhSb290IE1p
bjAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMA8xDTALBgNVBAMMBGxl
YWYwWTATBgcqhkjOPQIBBggqhkjOPQMBBwNCAAR8Rr98u6MiilFK1enTsGqdZXy7
ZwrulaEaevYAXf85+elhSDN34wWRU2rdQlGfngmD32ScZQmFwbKAD05TbwJXo0Yw
RDAMBgNVHRMBAf8EAjAAMA4GA1UdDwEB/wQEAwIHgDATBgNVHSUEDDAKBggrBgEF
BQcDATAPBgNVHREECDAGhwQKAAABMAoGCCqGSM49BAMCA0cAMEQCIEWG6+xEiGbN
rUBaSf/NCG0JX18jLhNWmwsu17pR6JzFAiBSrIndoSeFjTFmEo+LXOalLk+tHTU3
eWJYLFQTq7/a1g==
-----END CERTIFICATE-----
""";
    internal const string lMail5 = """
-----BEGIN CERTIFICATE-----
MIIBWzCCAQGgAwIBAgICAM4wCgYIKoZIzj0EAwIwFDESMBAGA1UEAwwJUm9vdCBN
YWlsMB4XDTI2MDEwMTAwMDAwMFoXDTM2MDEwMTAwMDAwMFowDzENMAsGA1UEAwwE
bGVhZjBZMBMGByqGSM49AgEGCCqGSM49AwEHA0IABJDQO39bY/u0XVMDEDruoQec
CoUkS7sfnR1E8uGcJgJZcFe4zltXPkjpjX1Su57sP65PH6SiJJ8MNXG2OIKx7Eqj
SDBGMAwGA1UdEwEB/wQCMAAwDgYDVR0PAQH/BAQDAgeAMBMGA1UdJQQMMAoGCCsG
AQUFBwMBMBEGA1UdEQQKMAiBBm5vYm9keTAKBggqhkjOPQQDAgNIADBFAiEA3vCJ
vFXLKuevfNhSbDUu4IAClQ86OThg+87i/moqzy8CIGjzV9vmQnA2JQjOoEJbRyMM
tyNDLesgG5jxIRhSTECP
-----END CERTIFICATE-----
""";
    internal const string lMail6 = """
-----BEGIN CERTIFICATE-----
MIIBWzCCAQCgAwIBAgICAM8wCgYIKoZIzj0EAwIwEzERMA8GA1UEAwwIUm9vdCBE
TlMwHhcNMjYwMTAxMDAwMDAwWhcNMzYwMTAxMDAwMDAwWjAPMQ0wCwYDVQQDDARs
ZWFmMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE3bGWDUzCSoCi/Xz5Q0LkpTBW
kPZgE7Lwf0LAjBR8IBu1M9rear6vGz3e4Nqh1Q/O4IDOvT/Yx/YP81tmQgXWwKNI
MEYwDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYDVR0lBAwwCgYIKwYB
BQUHAwEwEQYDVR0RBAowCIEGbm9ib2R5MAoGCCqGSM49BAMCA0kAMEYCIQCUTJU+
iSXaONZUeEDoaSTvXILvNX4tugrGUBVjvbKuwgIhAKl4N547OF5Fux8u7+ocLl74
mQxlUPbGMECdtA+PBsnA
-----END CERTIFICATE-----
""";
    internal const string rOther = """
-----BEGIN CERTIFICATE-----
MIIBXTCCAQOgAwIBAgICANAwCgYIKoZIzj0EAwIwFTETMBEGA1UEAwwKUm9vdCBP
dGhlcjAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMBUxEzARBgNVBAMM
ClJvb3QgT3RoZXIwWTATBgcqhkjOPQIBBggqhkjOPQMBBwNCAARlRz6fd33y1hP7
QWvZzlyRjwv+8raVHRF8LEx+q9IVynC/jdzNnkHhDKZQsxz99AKsqTjaR4kLAUQW
o+0lFzjko0MwQTAPBgNVHRMBAf8EBTADAQH/MA4GA1UdDwEB/wQEAwIBBjAeBgNV
HR4BAf8EFDASoBAwDqAMBgMqAwSgBQwDZm9vMAoGCCqGSM49BAMCA0gAMEUCIEm+
s6kGk9iebIVlEuirfcQbv308XnAxaA9BwBJQzmMmAiEAleh3nhN53iMJTvCffZ2K
+Fufa7YhNh6s8T4+b77SJts=
-----END CERTIFICATE-----
""";
    internal const string lO1 = """
-----BEGIN CERTIFICATE-----
MIIBYjCCAQigAwIBAgICANEwCgYIKoZIzj0EAwIwFTETMBEGA1UEAwwKUm9vdCBP
dGhlcjAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMA8xDTALBgNVBAMM
BGxlYWYwWTATBgcqhkjOPQIBBggqhkjOPQMBBwNCAARnwWIXnyPp2AHXIRFemQKt
HrQNhZfbbJN0nk7vtMmT8qjLxoDJhKfi3NHJdzdk1zYNT9QRu2/7nNjjFrqSdSIM
o04wTDAMBgNVHRMBAf8EAjAAMA4GA1UdDwEB/wQEAwIHgDATBgNVHSUEDDAKBggr
BgEFBQcDATAXBgNVHREEEDAOoAwGAyoDBKAFDANmb28wCgYIKoZIzj0EAwIDSAAw
RQIgJoBWDHfd1pYNV99ppElcx8mDO7VcdPPsmJcCl3Z1flECIQDl1Pxb4SUi38uk
OUq9i3aWBN6I1Y2XIPnnoC3Iy+SYcA==
-----END CERTIFICATE-----
""";
    internal const string lO2 = """
-----BEGIN CERTIFICATE-----
MIIBWzCCAQGgAwIBAgICANIwCgYIKoZIzj0EAwIwFTETMBEGA1UEAwwKUm9vdCBP
dGhlcjAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMA8xDTALBgNVBAMM
BGxlYWYwWTATBgcqhkjOPQIBBggqhkjOPQMBBwNCAARJHlitN1LzJzAdI9p+lic4
j9rcutjQOw2f8Q2rgiZpLn8EJ74PPmD9FB6F3pbPaevA4Ck1RCraJocM5ZMX2cG5
o0cwRTAMBgNVHRMBAf8EAjAAMA4GA1UdDwEB/wQEAwIHgDATBgNVHSUEDDAKBggr
BgEFBQcDATAQBgNVHREECTAHggV4Lm9yZzAKBggqhkjOPQQDAgNIADBFAiEA0/K5
JSbpqhmrSC/psQtcYXE8uH+Wdb3Odcj3s/oD+y0CICAgt3hmEVTXH72+k5IqPMNm
wK2Jwns3Y+UO4u6H3Rlq
-----END CERTIFICATE-----
""";
    internal const string rRid = """
-----BEGIN CERTIFICATE-----
MIIBTjCB9aADAgECAgIA0zAKBggqhkjOPQQDAjATMREwDwYDVQQDDAhSb290IFJJ
RDAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMBMxETAPBgNVBAMMCFJv
b3QgUklEMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEZfSa+S4qHy1TUMJ0ovtN
8q1XHfLYSNvbfv88+eFM+PO/IDivQmfx6emiMLsjZTcmscEhymFPLoXP/DEMEEWA
uKM5MDcwDwYDVR0TAQH/BAUwAwEB/zAOBgNVHQ8BAf8EBAMCAQYwFAYDVR0eAQH/
BAowCKAGMASIAioDMAoGCCqGSM49BAMCA0gAMEUCIHkejTSoeES4qIQD3f6fHYoC
l30ALI7iK8IoJYVrMx4pAiEAv8q69CBHlPqWK6ibnI6vY43fY+erxs9+Y2DJCpbi
/QA=
-----END CERTIFICATE-----
""";
    internal const string lO3 = """
-----BEGIN CERTIFICATE-----
MIIBVjCB/KADAgECAgIA1DAKBggqhkjOPQQDAjATMREwDwYDVQQDDAhSb290IFJJ
RDAeFw0yNjAxMDEwMDAwMDBaFw0zNjAxMDEwMDAwMDBaMA8xDTALBgNVBAMMBGxl
YWYwWTATBgcqhkjOPQIBBggqhkjOPQMBBwNCAATQGvETx6xzBv5p2Ewc7za3DHve
+IPHdqsVAJ9+AMF1u2mNFOLSvGR1wXlcV8euVbWIdJUtjsVikskjdLd7DNNYo0Qw
QjAMBgNVHRMBAf8EAjAAMA4GA1UdDwEB/wQEAwIHgDATBgNVHSUEDDAKBggrBgEF
BQcDATANBgNVHREEBjAEiAIqAzAKBggqhkjOPQQDAgNJADBGAiEAo/mEVZDHLZoL
hk9Z48BW81KsHIEqzDoahpfw9v3FhpYCIQD/AJgWQMV9wlvTqAYKx4Id1qOahnsl
HFnET7+K2zHa0A==
-----END CERTIFICATE-----
""";
}
