// Example: certificates (lib/CryptoRsa.cs, lib/CryptoEcdsa.cs,
// lib/CryptoX509.cs, lib/CryptoX509Chain.cs): RSA and ECDSA signatures,
// reading X.509 certificates, host names, and checking chains up to a
// trusted root, with what each check refuses. The test certificates come
// from scripts/crypto-fuzz/make-certs.sh (OpenSSL); two real chains, from
// letsencrypt.org and github.com, are checked at a fixed time, as they'll
// expire. Nothing here needs the network or the system's roots, so it runs
// on every target that has room for it.
// Exit code = number of failed checks.
// Build: ./build.sh Certificates

using System;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace CertificatesSample;

public static class Program
{
    static int s_failures;
    static int s_sectionChecks;
    static int s_sectionFailures;

    static void Section(string section)
    {
        Out.Line($"{(s_sectionFailures == 0 ? "PASS" : "FAIL")} {section} ({s_sectionChecks} checks)");
        s_sectionChecks = 0;
        s_sectionFailures = 0;
    }

    static void Check(string name, bool ok)
    {
        s_sectionChecks++;
        if (!ok)
        {
            s_failures++;
            s_sectionFailures++;
            Out.Line($"  failed: {name}");
        }
    }

    static void CheckText(string name, string? actual, string expected)
    {
        Check(name, actual == expected);
        if (actual != expected)
            Out.Line($"    got      {actual}\n    expected {expected}");
    }

    static byte[] FromHex(string hex)
    {
        byte[] bytes = new byte[hex.Length / 2];
        for (int i = 0; i < bytes.Length; i++)
            bytes[i] = (byte)(Digit(hex[2 * i]) * 16 + Digit(hex[2 * i + 1]));
        return bytes;
    }

    static int Digit(char c) => c <= '9' ? c - '0' : (c | 0x20) - 'a' + 10;

    static byte[] Flip(byte[] bytes, int at)
    {
        byte[] copy = new ReadOnlySpan<byte>(bytes).ToArray();
        copy[at] ^= 1;
        return copy;
    }

    static DateTime Day(int year, int month, int day) => new DateTime(year, month, day, 12, 0, 0, DateTimeKind.Utc);

    public static int Main()
    {
        Memory(); // first, so lib's caches are first made inside an object scope
        Signatures();
        Reading();
        Names();
        HostNames();
        Chains();
        Refusals();
        RealChains();
        return s_failures;
    }

    // There is no garbage collector: what checking a chain allocates (the
    // certificates, their keys, the chain's arrays and strings) stays unless
    // it is made inside an object scope (lib/Arena.cs), which frees it when the
    // block ends. A program that checks a chain per connection does this.
    static void Memory()
    {
        Arena.DebugChecks = true; // stops the program if a static would point at freed memory
        Arena connections = Arena.Create(16 * 1024, "connections");
        nuint firstPeak = 0;
        bool allTrusted = true, allFreed = true;
        for (int i = 0; i < 20; i++)
        {
            // docs:connection-scope
            Arena.ObjectScope objects;
            unsafe { objects = connections.OpenObjectScope(); } // SAFETY: nothing made inside is kept
            using (objects)
            {
                X509Certificate2Collection sent = new X509Certificate2Collection();
                sent.ImportFromPem(LetsEncryptChainPem);
                using X509Chain chain = NewChain(IsrgRootX1Pem, Day(2026, 11, 28));
                for (int c = 1; c < sent.Count; c++)
                    chain.ChainPolicy.ExtraStore.Add(sent[c]);
                allTrusted &= chain.Build(sent[0]) && sent[0].Subject == "CN=letsencrypt.org";
            }   // everything above is freed here
            // docs:end
            // And a P-256 signature (the chain above has only P-384 and RSA ones).
            unsafe { objects = connections.OpenObjectScope(); } // SAFETY: nothing made inside is kept
            using (objects)
            {
                using X509Chain chain = NewChain(RootEPem, Day(2026, 6, 1));
                allTrusted &= chain.Build(X509Certificate2.CreateFromPem(LeafRsaPem));
                // Names in UTF8String decode with Encoding.UTF8, made on first use.
                allTrusted &= X509Certificate2.CreateFromPem(LeafPem).Subject.Length > 0;
            }
            allFreed &= connections.Used == 0;
            if (i == 0)
                firstPeak = connections.PeakUsed;
        }
        Check("every check trusted", allTrusted);
        Check("everything freed each time", allFreed);
        // Each round needs the same memory again: nothing piles up.
        Check("no growth", connections.PeakUsed == firstPeak && firstPeak > 0 && firstPeak < 256 * 1024);
        if (Environment.GetEnvironmentVariable("CERTIFICATES_MEMORY") != null)
            Out.Line($"  one chain check: {(long)firstPeak} bytes");

        // A root made outside every scope, as the system's roots are, has its
        // key and names made when a chain first uses it, inside a scope: they
        // must last as long as the root, not end with that scope.
        X509Certificate2 root = X509Certificate2.CreateFromPem(IsrgRootX1Pem);
        const string rootName = "CN=ISRG Root X1, O=Internet Security Research Group, C=US";
        bool rootKept = true;
        for (int i = 0; i < 2; i++)
        {
            Arena.ObjectScope objects;
            unsafe { objects = connections.OpenObjectScope(); } // SAFETY: nothing made inside is kept
            using (objects)
            {
                X509Certificate2Collection sent = new X509Certificate2Collection();
                sent.ImportFromPem(LetsEncryptChainPem);
                using X509Chain chain = NewChain(root, Day(2026, 11, 28));
                for (int c = 1; c < sent.Count; c++)
                    chain.ChainPolicy.ExtraStore.Add(sent[c]);
                rootKept &= chain.Build(sent[0]);
                X509ChainElementCollection elements = chain.ChainElements;
                rootKept &= elements[elements.Count - 1].Certificate.Subject == rootName
                            && root.Issuer == rootName;
            }
            rootKept &= connections.Used == 0;
        }
        rootKept &= root.Subject == rootName && root.Issuer == rootName;
        bool nestedKept = true;
        Arena.ObjectScope outer;
        unsafe { outer = connections.OpenObjectScope(); } // SAFETY: nothing made inside is kept
        using (outer)
        {
            X509Certificate2 rsaRoot = X509Certificate2.CreateFromPem(RootPem);
            X509Certificate2 ecRoot = X509Certificate2.CreateFromPem(RootEPem);
            Arena.ObjectScope inner;
            unsafe { inner = connections.OpenObjectScope(); } // SAFETY: no inner objects are kept
            using (inner)
            {
                nestedKept &= rsaRoot.Subject == "CN=Zero Test Root R1, O=Zero Test, C=US";
                nestedKept &= rsaRoot.Issuer == rsaRoot.Subject;
                nestedKept &= rsaRoot.GetRSAPublicKey()!.KeySize == 2048;
                nestedKept &= ecRoot.Subject.Length > 0 && ecRoot.Issuer == ecRoot.Subject;
                nestedKept &= ecRoot.GetECDsaPublicKey()!.KeySize == 256;
            }
            nestedKept &= rsaRoot.Subject == "CN=Zero Test Root R1, O=Zero Test, C=US";
            nestedKept &= rsaRoot.Issuer == rsaRoot.Subject;
            RSAParameters rsa = rsaRoot.GetRSAPublicKey()!.ExportParameters(false);
            nestedKept &= rsa.Modulus?.Length == 256 && rsa.Exponent?.Length == 3;
            nestedKept &= ecRoot.Subject.Length > 0 && ecRoot.Issuer == ecRoot.Subject;
            ECParameters ec = ecRoot.GetECDsaPublicKey()!.ExportParameters(false);
            nestedKept &= ec.Q.X?.Length == 32 && ec.Q.Y?.Length == 32;
        }
        nestedKept &= connections.Used == 0;

        // Certificates kept in an arena of their own (loaded once), checked
        // per connection in scopes on another: what each check makes goes in
        // the connection's scope, and the certificates' arena doesn't grow.
        Arena trust = Arena.Create(16 * 1024, "trust");
        bool trustSame = true;
        Arena.ObjectScope trusted;
        unsafe { trusted = trust.OpenObjectScope(); } // SAFETY: nothing made inside is kept
        using (trusted)
        {
            X509Certificate2 trustRoot = X509Certificate2.CreateFromPem(IsrgRootX1Pem);
            X509Certificate2Collection sent = new X509Certificate2Collection();
            sent.ImportFromPem(LetsEncryptChainPem);
            nuint loaded = trust.Used;
            for (int i = 0; i < 3; i++)
            {
                Arena.ObjectScope objects;
                unsafe { objects = connections.OpenObjectScope(); } // SAFETY: nothing made inside is kept
                using (objects)
                {
                    using X509Chain chain = NewChain(trustRoot, Day(2026, 11, 28));
                    for (int c = 1; c < sent.Count; c++)
                        chain.ChainPolicy.ExtraStore.Add(sent[c]);
                    trustSame &= chain.Build(sent[0]);
                    trustSame &= trustRoot.Subject == rootName && sent[0].Issuer.Length > 0;
                    trustSame &= sent[0].GetECDsaPublicKey() != null || sent[0].GetRSAPublicKey() != null;
                }
                trustSame &= trust.Used == loaded && connections.Used == 0;
            }
        }
        trustSame &= trust.Used == 0;
        unsafe { trust.Destroy(); } // SAFETY: nothing from it is kept

        Arena.DebugChecks = false;
        Check("a lasting root's key and names last", rootKept);
        Check("outer certificate after a nested scope", nestedKept);
        Check("certificates' own arena doesn't grow", trustSame);
        unsafe { connections.Destroy(); } // SAFETY: nothing from it is kept
        Section("Memory");
    }

    static void Signatures()
    {
        // RSA keys whose size isn't a multiple of 8: PSS's encoded message is
        // then a byte shorter than the modulus (1025) or has unused top bits (2047).
        byte[] message = "odd sized key"u8.ToArray();
        foreach (var (bits, spki, pss, pkcs1) in s_oddKeys)
        {
            using RSA rsa = RSA.Create();
            rsa.ImportSubjectPublicKeyInfo(FromHex(spki), out int read);
            Check($"{bits}: key read", read == spki.Length / 2 && rsa.KeySize.ToString() == bits);
            byte[] pssSignature = FromHex(pss), pkcs1Signature = FromHex(pkcs1);
            Check($"{bits}: PSS", rsa.VerifyData(message, pssSignature, HashAlgorithmName.SHA256, RSASignaturePadding.Pss));
            Check($"{bits}: PKCS1", rsa.VerifyData(message, pkcs1Signature, HashAlgorithmName.SHA384, RSASignaturePadding.Pkcs1));
            Check($"{bits}: PSS changed", !rsa.VerifyData(message, Flip(pssSignature, 40), HashAlgorithmName.SHA256, RSASignaturePadding.Pss));
            Check($"{bits}: PKCS1 changed", !rsa.VerifyData(message, Flip(pkcs1Signature, 40), HashAlgorithmName.SHA384, RSASignaturePadding.Pkcs1));
            Check($"{bits}: other message", !rsa.VerifyData("odd sized kez"u8, pssSignature, HashAlgorithmName.SHA256, RSASignaturePadding.Pss));
        }

        // A 4096-bit key with a 72-bit public exponent, and a good signature
        // under it: refused, as OpenSSL (.NET on Linux) refuses exponents over
        // 64 bits above 3072-bit moduli. A key from a peer can't make each
        // check cost a squaring per exponent bit.
        // (.NET on Windows doesn't even read it.)
        RSA? large = null;
        Catch.Run(() => large = RSA.Create(new RSAParameters
        {
            Modulus = FromHex(LargeExponentModulus),
            Exponent = FromHex(LargeExponent),
        }));
        Check("4096-bit key, 72-bit exponent: read", large?.KeySize == 4096);
        Check("4096-bit key, 72-bit exponent: refused", large?.VerifyData("large exponent"u8,
            FromHex(LargeExponentSignature), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1) != true);
        large?.Dispose();

#if !ZERO_DOTNET
        byte[] modulus = FromHex(BoundedExponentModulus);
        using (RSA bounded = RSA.Create(new RSAParameters { Modulus = modulus, Exponent = FromHex(Exponent64) }))
            Check("2048-bit key, 64-bit exponent", bounded.VerifyData("bounded exponent"u8,
                FromHex(Exponent64Signature), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        using (RSA excessive = RSA.Create(new RSAParameters { Modulus = modulus, Exponent = FromHex(Exponent65) }))
            Check("2048-bit key, 65-bit exponent: refused", !excessive.VerifyData("bounded exponent"u8,
                FromHex(Exponent65Signature), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        // With e=1 the encoded message itself would otherwise verify.
        byte[] encoded = new byte[256];
        encoded[1] = 1;
        encoded.AsSpan(2, 202).Fill(0xff);
        FromHex("3031300d060960864801650304020105000420cd831b907937e6f6e616c069a71df3fe868f52651ca8694784dd8d632c8a1e85")
            .AsSpan().CopyTo(encoded.AsSpan(205));
        using (RSA one = RSA.Create(new RSAParameters { Modulus = modulus, Exponent = new byte[] { 1 } }))
            Check("exponent one refused", !one.VerifyData("bounded exponent"u8, encoded,
                HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
#endif

        // A certificate's signature, checked by hand with its issuer's key.
        X509Certificate2 inter = X509Certificate2.CreateFromPem(InterPem);
        X509Certificate2 leaf = X509Certificate2.CreateFromPem(LeafPem);
        using ECDsa issuerKey = inter.GetECDsaPublicKey()!;
        Check("issuer key is P-384", issuerKey.KeySize == 384 && inter.GetRSAPublicKey() == null);
        ECParameters p = issuerKey.ExportParameters(false);
        Check("P-384 point", p.Q.X?.Length == 48 && p.Q.Y?.Length == 48 && p.Curve.Oid.Value == "1.3.132.0.34");
        using ECDsa again = ECDsa.Create(p);
        Check("leaf key is P-256", leaf.GetECDsaPublicKey()!.KeySize == 256);
        X509Certificate2 root = X509Certificate2.CreateFromPem(RootPem);
        using RSA rootKey = root.GetRSAPublicKey()!;
        Check("root key is RSA 2048", rootKey.KeySize == 2048);
        RSAParameters rp = rootKey.ExportParameters(false);
        Check("RSA numbers", rp.Modulus?.Length == 256 && rp.Exponent?.Length == 3);

        Section("RSA and ECDSA");
    }

    static void Reading()
    {
        // docs:read
        X509Certificate2 leaf = X509Certificate2.CreateFromPem(LeafPem);
        string subject = leaf.Subject;   // "CN=www.example.test, O=..."
        string issuer = leaf.Issuer;
        DateTime notAfter = leaf.NotAfter;   // local time; ToUniversalTime() for UTC
        // docs:end
        CheckText("Subject", subject, "CN=www.example.test, O=\"Example, Inc.\", C=US");
        CheckText("Issuer", issuer, "CN=Zero Test CA E1, O=Zero Test, C=US");
        DateTime from = leaf.NotBefore.ToUniversalTime(), until = notAfter.ToUniversalTime();
        Check("NotBefore", from.Year == 2026 && from.Month == 1 && from.Day == 1 && from.Hour == 0);
        Check("NotAfter", until.Year == 2027 && until.Month == 1 && until.Day == 1);
        Check("local times", leaf.NotBefore.Kind == DateTimeKind.Local && notAfter.Kind == DateTimeKind.Local);
        Check("Version", leaf.Version == 3);
        CheckText("SignatureAlgorithm", leaf.SignatureAlgorithm.Value, "1.2.840.10045.4.3.3");
        CheckText("SignatureAlgorithm name", leaf.SignatureAlgorithm.FriendlyName, "sha384ECDSA");
        Check("SerialNumber", leaf.SerialNumber.Length >= 2 && leaf.SerialNumber.Length <= 18);
        CheckText("SimpleName", leaf.GetNameInfo(X509NameType.SimpleName, false), "www.example.test");
        CheckText("issuer SimpleName", leaf.GetNameInfo(X509NameType.SimpleName, true), "Zero Test CA E1");
        CheckText("DnsName", leaf.GetNameInfo(X509NameType.DnsName, false), "www.example.test");
        Check("GetCertHash", leaf.GetCertHash(HashAlgorithmName.SHA256).Length == 32
                             && leaf.GetCertHashString(HashAlgorithmName.SHA256).Length == 64);
        Check("RawData", X509CertificateLoader.LoadCertificate(leaf.RawData).Subject == subject);
        Check("HasPrivateKey", !leaf.HasPrivateKey);
        CheckText("root Subject", X509Certificate2.CreateFromPem(RootPem).Subject, "CN=Zero Test Root R1, O=Zero Test, C=US");

        // Several certificates in one PEM text.
        X509Certificate2Collection all = new X509Certificate2Collection();
        all.ImportFromPem(LetsEncryptChainPem);
        Check("ImportFromPem", all.Count == 4 && all[0].GetNameInfo(X509NameType.SimpleName, false) == "letsencrypt.org");
        int n = 0;
        foreach (X509Certificate2 c in all)
            n += c.Version;
        Check("foreach", n == 12 && all.Contains(all[2]));

        Section("Reading certificates");
    }

    // DER: a tag, its length, its contents.
    static byte[] Der(byte tag, ReadOnlySpan<byte> contents)
    {
        int n = contents.Length;
        int lengthBytes = n < 0x80 ? 0 : n < 0x100 ? 1 : n < 0x10000 ? 2 : 3;
        byte[] der = new byte[2 + lengthBytes + n];
        der[0] = tag;
        der[1] = (byte)(lengthBytes == 0 ? n : 0x80 | lengthBytes);
        for (int i = 0; i < lengthBytes; i++)
            der[2 + i] = (byte)(n >> 8 * (lengthBytes - 1 - i));
        contents.CopyTo(der.AsSpan(2 + lengthBytes));
        return der;
    }

    static byte[] Join(params byte[][] parts)
    {
        int n = 0;
        foreach (byte[] part in parts)
            n += part.Length;
        byte[] joined = new byte[n];
        int at = 0;
        foreach (byte[] part in parts)
        {
            part.AsSpan().CopyTo(joined.AsSpan(at));
            at += part.Length;
        }
        return joined;
    }

    // An attribute of a name: 2.5.4.<type> and its value.
    static byte[] Attribute(byte type, byte[] value) => Der(0x30, Join(new byte[] { 6, 3, 0x55, 4, type }, value));

    // The length of the header of the DER element at `at`, and of its contents.
    static int Header(byte[] der, int at, out int length)
    {
        length = der[at + 1];
        if (length < 0x80)
            return 2;
        int bytes = length & 0x7f;
        length = 0;
        for (int i = 0; i < bytes; i++)
            length = length << 8 | der[at + 2 + i];
        return 2 + bytes;
    }

    // A certificate with another subject (its signature no longer matches,
    // which reading it doesn't check).
    static byte[] WithSubject(byte[] cert, byte[] subject)
    {
        int start = Header(cert, 0, out _);
        start += Header(cert, start, out int tbsLength);
        int tbsEnd = start + tbsLength, at = start;
        // version, serial number, signature algorithm, issuer, validity
        for (int i = 0; i < 5; i++)
        {
            at += Header(cert, at, out int n);
            at += n;
        }
        int subjectEnd = at + Header(cert, at, out int length) + length;
        byte[] tbs = Der(0x30, Join(cert.AsSpan(start, at - start).ToArray(), subject,
            cert.AsSpan(subjectEnd, tbsEnd - subjectEnd).ToArray()));
        return Der(0x30, Join(tbs, cert.AsSpan(tbsEnd).ToArray()));
    }

    static void Names()
    {
        byte[] leaf = X509Certificate2.CreateFromPem(LeafPem).RawData;

        // Several attributes in one RDN, and an empty RDN, as .NET writes them.
        byte[] multi = Der(0x30, Join(
            Der(0x31, Attribute(6, Der(0x13, "US"u8))),
            Der(0x31, Join(Attribute(3, Der(0x0c, "a"u8)), Attribute(10, Der(0x0c, "b, c"u8)))),
            Der(0x31, ReadOnlySpan<byte>.Empty),
            Der(0x31, Attribute(3, Der(0x0c, "x"u8)))));
        CheckText("several attributes in an RDN",
            X509CertificateLoader.LoadCertificate(WithSubject(leaf, multi)).Subject,
            "CN=x, , CN=a + O=\"b, c\", C=US");
        byte[] two = Der(0x30, Join(
            Der(0x31, Attribute(6, Der(0x13, "US"u8))),
            Der(0x31, Join(Attribute(3, Der(0x0c, "a"u8)), Attribute(10, Der(0x0c, "b"u8))))));
        CheckText("CN + O", X509CertificateLoader.LoadCertificate(WithSubject(leaf, two)).Subject,
            "CN=a + O=b, C=US");

        // 2,000 empty RDNs (2 bytes each) make a subject of 3,998 characters.
        // Writing it takes memory in proportion to its length, not to its
        // square (8 MB, past this arena's cap): a peer's certificate can't
        // make Subject take all memory.
        const int rdns = 2000;
        Arena capped = Arena.Create(16 * 1024, "names", maxCapacity: 1024 * 1024);
        Arena.ObjectScope objects;
        unsafe { objects = capped.OpenObjectScope(); } // SAFETY: nothing made inside is kept
        using (objects)
        {
            byte[] empties = new byte[2 * rdns];
            for (int i = 0; i < rdns; i++)
                empties[2 * i] = 0x31;
            X509Certificate2 many = X509CertificateLoader.LoadCertificate(WithSubject(leaf, Der(0x30, empties)));
            nuint before = capped.Used;
            int length = many.Subject.Length;
            nuint used = capped.Used - before;
            Check("2,000 empty RDNs", length == 2 * (rdns - 1));
            Check("2,000 empty RDNs: memory", used < (nuint)(4 * length * sizeof(char)));
            if (used >= (nuint)(4 * length * sizeof(char)))
                Out.Line($"    used {(long)used} bytes");
        }
        unsafe { capped.Destroy(); } // SAFETY: nothing from it is kept
        Section("Names");
    }

    static void HostNames()
    {
        X509Certificate2 leaf = X509Certificate2.CreateFromPem(LeafPem);
        Check("exact", leaf.MatchesHostname("www.example.test"));
        Check("case and final dot", leaf.MatchesHostname("WWW.Example.TEST."));
        Check("wildcard", leaf.MatchesHostname("eu.api.example.test"));
        Check("wildcard needs a label", !leaf.MatchesHostname("api.example.test"));
        Check("wildcard is one label", !leaf.MatchesHostname("a.b.api.example.test"));
        Check("wildcards off", !leaf.MatchesHostname("eu.api.example.test", allowWildcards: false));
        Check("other name", !leaf.MatchesHostname("example.test"));
        Check("IPv4", leaf.MatchesHostname("192.0.2.7"));
        Check("IPv6", leaf.MatchesHostname("2001:db8:0::7"));
        Check("other address", !leaf.MatchesHostname("192.0.2.8"));
        // With alternative names, the common name doesn't count.
        X509Certificate2 rsaLeaf = X509Certificate2.CreateFromPem(LeafRsaPem);
        Check("alternative name", rsaLeaf.MatchesHostname("rsa.example.test"));
        Section("Host names");
    }

    static X509Chain NewChain(string rootPem, DateTime at) => NewChain(X509Certificate2.CreateFromPem(rootPem), at);

    static X509Chain NewChain(X509Certificate2 root, DateTime at)
    {
        X509Chain chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(root);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.VerificationTime = at;
        return chain;
    }

    static X509ChainStatusFlags Flags(X509Chain chain)
    {
        X509ChainStatusFlags flags = X509ChainStatusFlags.NoError;
        foreach (X509ChainStatus s in chain.ChainStatus)
            flags |= s.Status;
        return flags;
    }

    static void Chains()
    {
        DateTime june = Day(2026, 6, 1);
        X509Certificate2 leaf = X509Certificate2.CreateFromPem(LeafPem);
        X509Certificate2 inter = X509Certificate2.CreateFromPem(InterPem);

        // docs:chain
        using X509Chain chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(X509Certificate2.CreateFromPem(RootPem));
        chain.ChainPolicy.ExtraStore.Add(inter);   // what the server sent
        // Only for TLS servers:
        chain.ChainPolicy.ApplicationPolicy.Add(new Oid("1.3.6.1.5.5.7.3.1"));
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        // docs:end
        // The test leaf expires on January 1, 2027.
        chain.ChainPolicy.VerificationTime = june;
        bool trusted = chain.Build(leaf);
        Check("leaf, P-384 CA, RSA root", trusted && chain.ChainElements.Count == 3 && chain.ChainStatus.Length == 0);
        Check("elements in order", chain.ChainElements[0].Certificate == leaf
                                   && chain.ChainElements[1].Certificate == inter
                                   && chain.ChainElements[2].Certificate.Subject == "CN=Zero Test Root R1, O=Zero Test, C=US");

        // An RSA leaf under an ECDSA root, no intermediate.
        using X509Chain rsa = NewChain(RootEPem, june);
        Check("RSA leaf, ECDSA root", rsa.Build(X509Certificate2.CreateFromPem(LeafRsaPem)) && rsa.ChainElements.Count == 2);

        // A trusted root on its own.
        using X509Chain rootOnly = NewChain(RootPem, june);
        Check("the root itself", rootOnly.Build(X509Certificate2.CreateFromPem(RootPem)) && rootOnly.ChainElements.Count == 1);

        // A client certificate is fine when no purpose is asked for.
        using X509Chain anyUse = NewChain(RootPem, june);
        anyUse.ChainPolicy.ExtraStore.Add(inter);
        Check("no purpose asked", anyUse.Build(X509Certificate2.CreateFromPem(ClientPem)));

        using X509Chain atTime = NewChain(RootPem, Day(2025, 12, 31));
        atTime.ChainPolicy.ExtraStore.Add(inter);
        Check("setting verification time enables it", !atTime.ChainPolicy.VerificationTimeIgnored
            && !atTime.Build(leaf) && (Flags(atTime) & X509ChainStatusFlags.NotTimeValid) != 0);
        atTime.ChainPolicy.VerificationTime = june;
        Check("verification time in range", atTime.Build(leaf));
        atTime.ChainPolicy.VerificationTimeIgnored = true;
        Check("verification time can be ignored", atTime.ChainPolicy.VerificationTimeIgnored);
        atTime.ChainPolicy.VerificationTime = june;
        Check("setting time again enables it", !atTime.ChainPolicy.VerificationTimeIgnored);
        X509ChainPolicy copied = atTime.ChainPolicy.Clone();
        Check("clone preserves verification time", !copied.VerificationTimeIgnored && copied.VerificationTime == june);
        copied.Reset();
        Check("reset ignores verification time", copied.VerificationTimeIgnored);

#if !ZERO_DOTNET
        using X509Chain constrained = NewChain(ConstrainedRootPem, june);
        // The root permits only .corp.example; the leaf is www.bank.com.
        Check("root name constraints are checked", !constrained.Build(X509Certificate2.CreateFromPem(ConstrainedLeafPem))
            && (Flags(constrained) & X509ChainStatusFlags.HasNotPermittedNameConstraint) != 0
            && constrained.ChainElements[0].ChainElementStatus[0].Status == X509ChainStatusFlags.HasNotPermittedNameConstraint);
        Check("constrained root alone", constrained.Build(X509Certificate2.CreateFromPem(ConstrainedRootPem)));

        X509Certificate2 decoy = X509Certificate2.CreateFromPem(DecoyIssuerPem);
        using X509Chain budget = NewChain(RootPem, june);
        for (int i = 0; i < 30; i++)
            budget.ChainPolicy.ExtraStore.Add(decoy);
        budget.ChainPolicy.ExtraStore.Add(inter);
        Check("signature budget at boundary", budget.Build(leaf));
        budget.ChainPolicy.ExtraStore.Clear();
        for (int i = 0; i < 31; i++)
            budget.ChainPolicy.ExtraStore.Add(decoy);
        budget.ChainPolicy.ExtraStore.Add(inter);
        budget.ChainPolicy.VerificationFlags = X509VerificationFlags.AllowUnknownCertificateAuthority;
        Check("signature budget fails closed", !budget.Build(leaf)
            && (Flags(budget) & X509ChainStatusFlags.NotSignatureValid) != 0);
        budget.ChainPolicy.ExtraStore.Clear();
        for (int i = 0; i < 33; i++)
            budget.ChainPolicy.ExtraStore.Add(decoy);
        Check("extra store budget fails closed", !budget.Build(leaf)
            && (Flags(budget) & X509ChainStatusFlags.NotSignatureValid) != 0);
#endif

        Section("Chains");
    }

    // Builds leafPem's chain with these intermediates, and checks it fails with exactly these flags.
    static void Refused(string name, string leafPem, string[] extra, X509ChainStatusFlags expected,
        DateTime at, bool serverOnly = false, string? rootPem = null)
    {
        using X509Chain chain = NewChain(rootPem ?? RootPem, at);
        foreach (string pem in extra)
            chain.ChainPolicy.ExtraStore.Add(X509Certificate2.CreateFromPem(pem));
        if (serverOnly)
            chain.ChainPolicy.ApplicationPolicy.Add(new Oid("1.3.6.1.5.5.7.3.1"));
        bool built = chain.Build(X509Certificate2.CreateFromPem(leafPem));
        X509ChainStatusFlags flags = Flags(chain);
        Check(name, !built && flags == expected);
        if (built || flags != expected)
            Out.Line($"    got {(int)flags:X}, expected {(int)expected:X}");
    }

    static void Refusals()
    {
        DateTime june = Day(2026, 6, 1);
        string[] inter = { InterPem };
        Refused("expired", ExpiredPem, inter, X509ChainStatusFlags.NotTimeValid, june);
        Refused("not yet valid", LeafPem, inter, X509ChainStatusFlags.NotTimeValid, Day(2025, 12, 31));
        Refused("signed by another key", ForgedPem, inter, X509ChainStatusFlags.PartialChain, june);
        Refused("issuer isn't a CA", NotCaChildPem, new[] { InterPem, NotCaPem }, X509ChainStatusFlags.InvalidBasicConstraints, june);
        Refused("path too long", DeepChildPem, new[] { InterPem, SubCaPem }, X509ChainStatusFlags.InvalidBasicConstraints, june);
        Refused("not for servers", ClientPem, inter, X509ChainStatusFlags.NotValidForUsage, june, serverOnly: true);
        Refused("unknown critical extension", CriticalPem, inter, X509ChainStatusFlags.HasNotSupportedCriticalExtension, june);
        Refused("SHA-1", Sha1Pem, inter, X509ChainStatusFlags.PartialChain, june);
        Refused("RSA-PSS in a certificate", PssPem, new string[0], X509ChainStatusFlags.PartialChain, june);
        Refused("missing intermediate", LeafPem, new string[0], X509ChainStatusFlags.PartialChain, june);
        Refused("untrusted root", LeafPem, new[] { InterPem, RootPem }, X509ChainStatusFlags.UntrustedRoot, june,
            rootPem: RootEPem);

        // VerificationFlags overlook what they name, and the status still says it.
        using X509Chain overlooked = NewChain(RootEPem, june);
        overlooked.ChainPolicy.ExtraStore.Add(X509Certificate2.CreateFromPem(InterPem));
        overlooked.ChainPolicy.ExtraStore.Add(X509Certificate2.CreateFromPem(RootPem));
        overlooked.ChainPolicy.VerificationFlags = X509VerificationFlags.AllowUnknownCertificateAuthority;
        Check("AllowUnknownCertificateAuthority", overlooked.Build(X509Certificate2.CreateFromPem(LeafPem))
                                                  && Flags(overlooked) == X509ChainStatusFlags.UntrustedRoot
                                                  && overlooked.ChainElements.Count == 3);
        using X509Chain late = NewChain(RootPem, Day(2030, 1, 1));
        late.ChainPolicy.ExtraStore.Add(X509Certificate2.CreateFromPem(InterPem));
        late.ChainPolicy.VerificationFlags = X509VerificationFlags.IgnoreNotTimeValid;
        Check("IgnoreNotTimeValid", late.Build(X509Certificate2.CreateFromPem(LeafPem)) && Flags(late) == X509ChainStatusFlags.NotTimeValid);
        // All three have expired by then, the trusted root too: each element says so.
        Check("element status", late.ChainElements[0].ChainElementStatus.Length == 1
                                && late.ChainElements[1].ChainElementStatus.Length == 1
                                && late.ChainElements[2].ChainElementStatus.Length == 1
                                && late.ChainElements[2].ChainElementStatus[0].Status == X509ChainStatusFlags.NotTimeValid);

        // .NET's default asks for revocation checks, which aren't done here:
        // Build says so and refuses, without throwing.
        using X509Chain revocation = NewChain(RootPem, june);
        revocation.ChainPolicy.RevocationMode = X509RevocationMode.Online;
        revocation.ChainPolicy.ExtraStore.Add(X509Certificate2.CreateFromPem(InterPem));
        X509Certificate2 leaf = X509Certificate2.CreateFromPem(LeafPem);
        Check("revocation unknown", !revocation.Build(leaf)
            && Flags(revocation) == (X509ChainStatusFlags.RevocationStatusUnknown | X509ChainStatusFlags.OfflineRevocation)
            && revocation.ChainElements[2].ChainElementStatus.Length == 0);
        revocation.ChainPolicy.VerificationFlags = X509VerificationFlags.IgnoreEndRevocationUnknown
            | X509VerificationFlags.IgnoreCertificateAuthorityRevocationUnknown;
        Check("revocation overlooked", revocation.Build(leaf));
        revocation.ChainPolicy.VerificationFlags = X509VerificationFlags.IgnoreEndRevocationUnknown;
        Check("only the leaf overlooked", !revocation.Build(leaf));

        Section("Chain refusals");
    }

    static void RealChains()
    {
        DateTime now = Day(2026, 11, 28);

        // letsencrypt.org: ECDSA leaf and CAs, then ISRG Root X2 cross-signed
        // by ISRG Root X1, an RSA 4096 root.
        X509Certificate2Collection sent = new X509Certificate2Collection();
        sent.ImportFromPem(LetsEncryptChainPem);
        using X509Chain le = NewChain(IsrgRootX1Pem, now);
        for (int i = 1; i < sent.Count; i++)
            le.ChainPolicy.ExtraStore.Add(sent[i]);
        le.ChainPolicy.ApplicationPolicy.Add(new Oid("1.3.6.1.5.5.7.3.1"));
        bool ok = le.Build(sent[0]);
        Check("letsencrypt.org", ok && le.ChainElements.Count == 5);
        if (!ok)
            foreach (X509ChainStatus s in le.ChainStatus)
                Out.Line($"    {s.StatusInformation}");
        Check("letsencrypt.org name", sent[0].MatchesHostname("letsencrypt.org") && sent[0].MatchesHostname("www.lencr.org")
                                      && !sent[0].MatchesHostname("example.org"));

        // github.com: Sectigo's ECDSA chain up to USERTrust's ECC root.
        X509Certificate2Collection gh = new X509Certificate2Collection();
        gh.ImportFromPem(GitHubChainPem);
        using X509Chain github = NewChain(UserTrustEccPem, now);
        for (int i = 1; i < gh.Count; i++)
            github.ChainPolicy.ExtraStore.Add(gh[i]);
        ok = github.Build(gh[0]);
        Check("github.com", ok && github.ChainElements.Count == 4);
        if (!ok)
            foreach (X509ChainStatus s in github.ChainStatus)
                Out.Line($"    {s.StatusInformation}");
        Check("github.com name", gh[0].MatchesHostname("github.com") && !gh[0].MatchesHostname("gist.github.com"));

        // The same chains once their certificates have expired.
        using X509Chain later = NewChain(UserTrustEccPem, Day(2027, 6, 1));
        for (int i = 1; i < gh.Count; i++)
            later.ChainPolicy.ExtraStore.Add(gh[i]);
        Check("github.com expired", !later.Build(gh[0]) && Flags(later) == X509ChainStatusFlags.NotTimeValid);

        Section("Real chains");
    }

    // A 4096-bit RSA key with a 72-bit public exponent (made with Python's pow):
    // its modulus, its exponent, and its PKCS #1 SHA-256 signature of
    // "large exponent".
#if !ZERO_DOTNET
    // Generated public test keys and certificates; none contain private keys.
    const string ConstrainedRootPem = """
        -----BEGIN CERTIFICATE-----
        MIIBYzCCAQmgAwIBAgIBATAKBggqhkjOPQQDAjAgMR4wHAYDVQQDDBVDb25zdHJh
        aW5lZCBUZXN0IFJvb3QwHhcNMjYwMTAxMDAwMDAwWhcNMjcwMTAxMDAwMDAwWjAg
        MR4wHAYDVQQDDBVDb25zdHJhaW5lZCBUZXN0IFJvb3QwWTATBgcqhkjOPQIBBggq
        hkjOPQMBBwNCAARFcSfPb2gKesaG6UGJ8AcIoYZggK+bKuddjUBOyaLSVbq6W6Im
        fvZjNRFLrzg2UrB2PWBmtvT+zXNCwVPm0Qi6ozQwMjAPBgNVHRMBAf8EBTADAQH/
        MB8GA1UdHgEB/wQVMBOgETAPgg0uY29ycC5leGFtcGxlMAoGCCqGSM49BAMCA0gA
        MEUCIQCvY1BDX+NuOzrKRuhYrD6ADRgMLHsndiLQoFKpgX7F/wIgHe1GOKxT1DNy
        VZNGmJUPde5tB4jbQP9lfYLZdghiGOQ=
        -----END CERTIFICATE-----
        """;
    const string ConstrainedLeafPem = """
        -----BEGIN CERTIFICATE-----
        MIIBTzCB9aADAgECAgECMAoGCCqGSM49BAMCMCAxHjAcBgNVBAMMFUNvbnN0cmFp
        bmVkIFRlc3QgUm9vdDAeFw0yNjAxMDEwMDAwMDBaFw0yNzAxMDEwMDAwMDBaMBcx
        FTATBgNVBAMMDHd3dy5iYW5rLmNvbTBZMBMGByqGSM49AgEGCCqGSM49AwEHA0IA
        BIXDmOywLCa4sxaRw5XlZTre0il45z2rMe3dx9dQZ0t5cd1nMdBExkD3nWKIFJ0p
        0+///8jGzXvQ7Ev/KMv4qgujKTAnMAwGA1UdEwEB/wQCMAAwFwYDVR0RBBAwDoIM
        d3d3LmJhbmsuY29tMAoGCCqGSM49BAMCA0kAMEYCIQCJKrkW8GU/YZ+iYjfB9jix
        JgpU6IwWMq5yKWDd2n4lXQIhALBWzTlh7XV9XgQFqfYKWPtbsFcE+/4dMCW+4ojF
        KZ/o
        -----END CERTIFICATE-----
        """;
    const string DecoyIssuerPem = """
        -----BEGIN CERTIFICATE-----
        MIIBtjCCATugAwIBAgIBAzAKBggqhkjOPQQDAjA7MQswCQYDVQQGEwJVUzESMBAG
        A1UECgwJWmVybyBUZXN0MRgwFgYDVQQDDA9aZXJvIFRlc3QgQ0EgRTEwHhcNMjYw
        MTAxMDAwMDAwWhcNMjcwMTAxMDAwMDAwWjA7MQswCQYDVQQGEwJVUzESMBAGA1UE
        CgwJWmVybyBUZXN0MRgwFgYDVQQDDA9aZXJvIFRlc3QgQ0EgRTEwdjAQBgcqhkjO
        PQIBBgUrgQQAIgNiAAQL8BtQzLxu0fC03LWFL1NyUX8Zf9oedtBCNMmqaUxHopie
        m+KxK9qdwD7PSDJbmmn+cW3hMJ7+A7oYrMySc9LxCaePq/U5hyDnAgNhIfv1lQ0H
        22LQ/BLqfd/Ri0HVzhejEzARMA8GA1UdEwEB/wQFMAMBAf8wCgYIKoZIzj0EAwID
        aQAwZgIxAPAMa/4yz9sYwhswlypOdDobq5DJGRfIr17uJKtVVjUzOi5SChSKZsuH
        8KajZaN2RAIxAKDHRfGW3OXrlbFGzUh/A9jBDqZtbS3S1jHZXLq25ofZ5g1XbPvT
        ENMKXJTZd+Z7oA==
        -----END CERTIFICATE-----
        """;
    const string BoundedExponentModulus =
        "bbf39ff36f3169648f16ad657741f313917b1d2dffbc28bafe72b36ace712bb5bba34286abe120c5e873e9c40e483ec8a1e36ec71e8649411fd5037dacaa5386c4be9ffed63d5d802acfd06369390a0604c3d81099ad9e58738a37a45fa35381aad6362f1d3bfb21e6892a567f5aa7ba033ad6f91088e8c4bf123d3b619b13b97c053c2021fc9713011a31beb6ac187f845cbe07abbec0025b8bc56c8c5a3a7b8cae38b7ea719a7be79e931a01b519898bc76d957880ee735f222be1a3fcdd006f13698964b1925b53be1a0087eedce4e96b9274f609e3cb6c09df8a80a73337d61c880c6d538ee5d7074c73f4385c3b701ccbf50390ea45cdbd61eef5935939";
    const string Exponent64 = "8000000000000003";
    const string Exponent64Signature =
        "4c2a4256da20ef68626a764a2a29423a796dae92d660f038748fc8ecc79bc1a8649ddd471fad4d61c472d19f3a8f2cd9d6edb49639708e9585f03ba3fd14d515263325891dd1139d09d892019bd2032673af451b25052009c874aa3b7697a4ca3bba76449acb78972cdecf88be72f78271664a0afb968f2e99d5b6d0a14f6268e1e1bf69615ab07d9544fddb7ab1d87ff8aa6e97542b3a23995b0f6d4994426d359154ab5bbe05c7a7e06545e71eeeb554be8a6c4f7075729338255e54c05725c7411f0628d3f0370c02d61d74c2e14008bf58b48bd3bf8689c7a4e80fdcf7bff15a240480b8198fac08e051a2b6717db1bb59baae5e252c997f0a8f934d2fa3";
    const string Exponent65 = "010000000000000001";
    const string Exponent65Signature =
        "4b07615cb12a789463af770734ce2208bd3888898c23b5c4cea72f8df40ade51d5041fff87ae437c25f389955a69bbc2f5693661eb47a85d18d4546d33ba992f67abee707ebeeb15630bc6255b30d0cedf5d04a6b6974528305c118a292d31a2ab4cb527e62df98124173f96c975cf5e27a9646208f2b3026668240e9993aba6ec4b5a7bfd396f6a0ea40c4a2ec03c4ad657e17e1f7d0db6d8225c31927cb65d8de4eb0ff8768697736cea9920f80ab17b2d94c4c79a9e1665fe34728177e4ed237a4cad6d0b5ee827e7f8be0c8edb8a9a7ce0da7f49583b40a19d9202f38f67813f981f3b07116d46fb7e466ddb616a33e5291d5ab6ae27926b11140ec2e429";
#endif

    const string LargeExponentModulus =
        "abff8c7c038244111f3c8fa1047b213fd86885eb6c206642f0ebcfad6a5785bd498fdcf0a5a88b4409d42b097fc89c00" +
        "118ef6d59a1a1604b780daae2eab77f7525ed8fb82ded925fbbaa9f57db63decc4647d171e91b55fd1d39e315ac66fe2" +
        "999c0ea2daa8abdcf64f6655f279f5af48c22880b7981e1f9c375cb3a7dfae15e499d751e5fb6f8e5cb756684b3b6ed0" +
        "1575b14bd19751e51b6112e14db1210a37427777d0a483829d13a6c8636a632dee46994ac12b98f6bea7bb376e4b497c" +
        "ee5cd9c78b72fe8f5b1004c8c43caa86011c7f21d44025417bc17c6c2fa2f93d04e6b4cfbe90fb66b2d10011c4443b19" +
        "27144a6d473718ba7b64952bed048d51b174ba89f403240f75e016ca627ff0c85644e4497fedd4ecbbe264bc91a913c6" +
        "b4febd3af046b6f7ebd47358d6cb1459415b3f035d07d470710fd901826fc99cdce43a2dd19a15c010888fcd8595ceb5" +
        "5453387a062bc12ed32e22583f19073de92d518076f59b647358f308d238cc384a0e1895b101d4b6001c059c81ade68d" +
        "f2f4797a630b087cbac5a9e1fdaf845cafbbd316a4ef3e9f8a560ebde3caa667129aed45468dab759dfe37b70582f49e" +
        "9b4dff99c8bba904ecb21f4a9125e42565218fcfce8e17a07ef6fb9238143727e317e0e0252218fc21210dbaa8d555f0" +
        "94be3ad172a7695d42574bc85c0dfe76a8d85999df21ed964a11c387807aa2e3";
    const string LargeExponent = "e6285fcdc155204461";
    const string LargeExponentSignature =
        "5ac2617fa041fe90ae8a515a65e3258130996a3836a7d572beae0aadfde89d3a36c8241755d4acd4c99acb3f0ce72335" +
        "e92c764fffba0c150def6e4cbd72ca652ee24dfef4147bc52d7f85cd6545781091ebe04d6240100c7cd64669ec93a389" +
        "068815c2074567e3cf1a9992c79c49c5be3156fec31bc3fc15315f8f187918a87c82ece73702904077f40d744d96592a" +
        "0a133e387ffa4b638df2fd03c8aec54298f0a679c35b202b6fdfc28eadc20fb2f138ea37acac425a1b9eb8cf44dac50d" +
        "f0995bba3e124fee3ce9746c18a043caa5cd87d159ae0e9bd0940be366f43abb50d0dc7b00926b1b0ea846666b90eb2b" +
        "6dd886e726bf7be7935dbf8e23657670cb5756ab88c47c2f199ffb95c311e73ea4fbfa4e8fc3a6013f817e5a6730462f" +
        "e465cfa02cbb4060a7c9d2117879858f2333a832ab96926a5e5ffc72aa5071f63649e7220ca48a9eac75f1ad775544b9" +
        "a5f8ece752ef977f4f4ccbeb7047f4fda664bcb52de7ba8a3aded0434dca0d61c0099304ad63f30117ae7d2f3caf15c6" +
        "090488498217a33e75a08975f4f25f1bae0039cbba0021d6b6d9d9cb2819ac612e2900786b702ed647e069afc2b8d91d" +
        "fe0f395914e55211e1e07018e4425d9b18a107d8536826c6e6e0c04e3919754fbb9013e24cad1dc2603414a3729ee29a" +
        "bc940bd769f2a002ce18565f6cc906041b007ffd5a258a4eeca346ce4d612c04";

    static readonly (string Bits, string Spki, string Pss, string Pkcs1)[] s_oddKeys =
    {
        ("1025", "30819f300d06092a864886f70d010101050003818d0030818902818101831b557ca52981c13eae8d2e8fd1033081066dd4099a05f007591fddccb72e28c218bb7e62034bf4a57f3e79ce589da48fc673e11fe320c09e7ce6fd2c79a590473064f96e30b76db8460f523e0152291ef343ebdf5f3174731d2d5c604d59c499119f2872bcadefaf06d87795bfb6f643fff7e1c08799439a1f219be575fa710203010001",
            "008eebc457d88f153208b879d50bd5e22eda76ee754dd41c1af3c4f1cad783419863522569586e8ba628f210d61ad17a113bce1920b4d1c99081b447506c777febfdbbb6fedf405a46cef976a0177918f99674d6a5d9864bc71c65593b20e6d7d793dda2def49a0ba86d42df026678281aeee93656f5381e599a5565ecb57d7f65",
            "00957fc9fcffd7613e9fd3bbe91ff4bdaa7676170ddee875f95792638d90b3c5131411ae0c58e862d8b1960a0f6e1997cf3972edf2fcd271896f15a42068b4f64884f2e7baeaf0ba7b1b21c8e0450f0c516bf6c195641c56b1b342d3c09dddd19f22af0e500469410986c3ba33017f01538a39d61d78592891dbc3726ed39eb310"),
        ("2047", "30820121300d06092a864886f70d01010105000382010e003082010902820100621a30e01bda3815694386945f94a3a8644413cc743b7bc35f2e4f693377fef1e8a3c640f4ee340a0f28583229e86e6514517f82130e024fada54404b04865ca1062b7e5e76352279501e695e6a8e06bbca9d12f9d368e01d3d09137d7db9e6ae03d8bb6e1f8c421ebcc597df6a55cf1abd139cb7a392e7bb37b2cf014130696756f417f39ea62e2b3fcc97299d7610b072ce8de0727980669e8dce4527440795eede1488ea337f57844bba612d0993fe6cd784c8d6a732cc76cb44337d0a68851b4aba5115a9f09924f643d02d4e7956e375c2c4852e8c0864bac6bdaa8ab8ffed36c769c787ea8491443a27b0b041d1a02e9e7f316a4852e4be120b7a9de2f0203010001",
            "1a3b564df7e48a7279c824e469b14755f19e12188a31eed4e90935c181f55f31304893da5b4f5d9b363d38c37e493cd2b207e6a15ab907d7a2df4d9686a53055bfd9eda67c5e078a6ab4b911247b0732e25d38c225f19a2435b464d7eb2d24d674718cfbd6becdc8d53690d04902fe7d1494069a7534fd75ead066b5e5e8a39f6287b770ddef094b79667a499887056bb816e23a233f4ac8a62e074b043f5bbbe887137747f2471fbb4a64616cc11687059ddfd01ec6c363ae809864a8b94ef93e3fcaab9796930eaf3d63549557d6b9a42839126a79d13cc9d68071e88a88fc8f4fd9bf8ec32f56844ede70271013773e40511b6a303b1344da0619bb1490c4",
            "59c88036c94040667678e4d72ef9e80bef3697b602a472c43b5828689139fbc98419243b0064d1f663fed2515d3e74e2ed9f832b0a409116659758cd78a54f62919ca62f82d6adce0fd08badac334fd870c8af8c996429ae5ecac85144d57ac235b99d9a7ef701edc7f9125dc6bedd5660505e063a09b39e3c7585b025790b34963feaf2542fc54e00fa0c8fa2d5ecb13d5ab75949de1fc5014ab5a710c451dbe11417042adb43ac1052e8bde4f8759401dc6b59e6bb7713daf9e7a5cdaa0369e9227a4057ef9a5eab9b438670c95803d9f2965b91b153fab4dfacb234ffebca4378e8aabac3b52ff178919decdae918fd8a4d605200939a03750fdd9f5ba746"),
    };

    const string RootPem = """
        -----BEGIN CERTIFICATE-----
        MIIDPzCCAiegAwIBAgIJALQObwehUbhuMA0GCSqGSIb3DQEBCwUAMD0xCzAJBgNV
        BAYTAlVTMRIwEAYDVQQKDAlaZXJvIFRlc3QxGjAYBgNVBAMMEVplcm8gVGVzdCBS
        b290IFIxMB4XDTI2MDEwMTAwMDAwMFoXDTI3MDEwMTAwMDAwMFowPTELMAkGA1UE
        BhMCVVMxEjAQBgNVBAoMCVplcm8gVGVzdDEaMBgGA1UEAwwRWmVybyBUZXN0IFJv
        b3QgUjEwggEiMA0GCSqGSIb3DQEBAQUAA4IBDwAwggEKAoIBAQCzCbOG7Nba7FE5
        c+gpWrEWU9b326eLhNfBl7DRv1eMr9WIALC1tzfY4rGTaVdsAHlX8aFhm/fbMdci
        68A4F1nepiu18zNbB7KxpJUuC9tay04SkEi3z0zvYDAxruw0xQPJk9/DaKQfi+rw
        CH0WwDNB+GutzP5oDZ4ZbWAHddxFke0wMjlVnS+2RyBDcpwy8DBm6ElrLt/EBXnM
        ZbRBEKz70p+oRvsFieYqAY1pCI6s258Dme0K+Xbyu3PjHjUeWEhCfUAecueeLIuY
        i9PM06AYyAOHjx72cLHOoo5CfvoihyI8UXh6BkTaJECIXA4ye9gJn3pUWtxC2jpA
        LD5qdhSbAgMBAAGjQjBAMA8GA1UdEwEB/wQFMAMBAf8wDgYDVR0PAQH/BAQDAgEG
        MB0GA1UdDgQWBBRIztWg7/HLgOWkUYgKBk6NDUZSsjANBgkqhkiG9w0BAQsFAAOC
        AQEAhTKPT3DzSD2FyQQsIcIUmqx3uf9b0VfhgrMru9nZgbrQ9RnXtH+HHr3afe5N
        5KNw9tUiL+gE+viuOPysZB1B8Omysc8eAHNNj4JeK8dEF/xTdUz/jj+GsYekXmK1
        HBoc50ntBAZbW93jDmXwrq6kbEuGj3zuCSXb3o/Lc3koklHOWuyPwIERfI5+BxHo
        uZWhhQKFbpUzF7L2wAKIE/zlev4jffz4slhBDg5W7+jIShFGVWkdCH7B3MrZYyPp
        O2XP0X1YMNbMRi7pwnO/0PCAe7Yhc14N9sBDFl+Y9KkwGlgSF6or9S1t13JIUmkh
        AnjMlv6ny8ANvwfp1I8zBEsXHw==
        -----END CERTIFICATE-----
        """;

    const string InterPem = """
        -----BEGIN CERTIFICATE-----
        MIIC1DCCAbygAwIBAgIJAIu3AjdhShIvMA0GCSqGSIb3DQEBCwUAMD0xCzAJBgNV
        BAYTAlVTMRIwEAYDVQQKDAlaZXJvIFRlc3QxGjAYBgNVBAMMEVplcm8gVGVzdCBS
        b290IFIxMB4XDTI2MDEwMTAwMDAwMFoXDTI3MDEwMTAwMDAwMFowOzELMAkGA1UE
        BhMCVVMxEjAQBgNVBAoMCVplcm8gVGVzdDEYMBYGA1UEAwwPWmVybyBUZXN0IENB
        IEUxMHYwEAYHKoZIzj0CAQYFK4EEACIDYgAE7gNQCWXt1DAYaTzDrh70mF8gC1l5
        JVd7pzW6loVUsNbjGJuCNB0vdzssHclSRK3eKz1BJqVYWlds1ykmu+oB60fK+wXG
        MBjThiofQRYptMymScTdROnzJaoEL9A8wGHJo4GGMIGDMBIGA1UdEwEB/wQIMAYB
        Af8CAQAwDgYDVR0PAQH/BAQDAgEGMB0GA1UdJQQWMBQGCCsGAQUFBwMBBggrBgEF
        BQcDAjAdBgNVHQ4EFgQUPD57g69/BYm36mf3pKIKK4nj8wYwHwYDVR0jBBgwFoAU
        SM7VoO/xy4DlpFGICgZOjQ1GUrIwDQYJKoZIhvcNAQELBQADggEBAFEWox9n0nR9
        jLJyZr0EWm543AJfXupJSdJPq148e6IcxvuA6DRIThep788+MIwtTJNs4eufUBou
        9ReTaEmDTsS1NUPzAV6RPxtanAMofnO69ar9KDHoq1WBh91esMW2SSuk+9tFAiuY
        do8Dj5G4/rAsNk4fPXjRdZhsB7iMXWELY8ODBAyVCI9kMnZVTExLc6k6xAflbdxi
        vs1ZmAX/+Ky0mriPjpU0D3Syprk40K9Lpx3FZI/SUqAuvZbAK2gQYXYiR4leVz+h
        xcYpw+NBB21zsAE0FbIVnXwCsFPlqUAjSjiI0mEVHjf9NCV5ovSaF5OrSDtwzBmg
        BpfyvSTj5nw=
        -----END CERTIFICATE-----
        """;

    const string LeafPem = """
        -----BEGIN CERTIFICATE-----
        MIICUjCCAdigAwIBAgIJAO0g1kvrt505MAoGCCqGSM49BAMDMDsxCzAJBgNVBAYT
        AlVTMRIwEAYDVQQKDAlaZXJvIFRlc3QxGDAWBgNVBAMMD1plcm8gVGVzdCBDQSBF
        MTAeFw0yNjAxMDEwMDAwMDBaFw0yNzAxMDEwMDAwMDBaMEAxCzAJBgNVBAYTAlVT
        MRYwFAYDVQQKDA1FeGFtcGxlLCBJbmMuMRkwFwYDVQQDDBB3d3cuZXhhbXBsZS50
        ZXN0MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE5R8PLvgQmsZNEbVmO6TmM241
        YqJ+sNvrv8CIsko9/S/TCPE+gVTMb/mydoHn5hCRRQU9JH99Gp3xNk15s7pWW6OB
        vzCBvDAMBgNVHRMBAf8EAjAAMA4GA1UdDwEB/wQEAwIHgDATBgNVHSUEDDAKBggr
        BgEFBQcDATBHBgNVHREEQDA+ghB3d3cuZXhhbXBsZS50ZXN0ghIqLmFwaS5leGFt
        cGxlLnRlc3SHBMAAAgeHECABDbgAAAAAAAAAAAAAAAcwHQYDVR0OBBYEFAVj1vxk
        LJ0fjGQyJuyOuSwrTk2rMB8GA1UdIwQYMBaAFDw+e4OvfwWJt+pn96SiCiuJ4/MG
        MAoGCCqGSM49BAMDA2gAMGUCMHGtq9dkkwuXgnxphLz+Yz/aTAFA1jOX/xKDGHg2
        OcVuEDOY1NCfW1y7TeEkkmetsQIxALccmlVyax17WFZ/TpAdtHqtY8/Hi3aZzZ9w
        RkcLl70q7VLMAcxwUwN1p9dE4/Z9Tw==
        -----END CERTIFICATE-----
        """;

    const string RootEPem = """
        -----BEGIN CERTIFICATE-----
        MIIBmjCCAT+gAwIBAgIJAODJ5Xd7rG+3MAoGCCqGSM49BAMCMDAxEjAQBgNVBAoM
        CVplcm8gVGVzdDEaMBgGA1UEAwwRWmVybyBUZXN0IFJvb3QgRTIwHhcNMjYwMTAx
        MDAwMDAwWhcNMjcwMTAxMDAwMDAwWjAwMRIwEAYDVQQKDAlaZXJvIFRlc3QxGjAY
        BgNVBAMMEVplcm8gVGVzdCBSb290IEUyMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcD
        QgAE7+E4AGGu6XnSn8hELhGrkBxVoQUu3bUG4FQqC68mn2nAiYMO/EN0ykg7LoLb
        zFV1CjpzgEiVXT8YD91H3tGWs6NCMEAwDwYDVR0TAQH/BAUwAwEB/zAOBgNVHQ8B
        Af8EBAMCAQYwHQYDVR0OBBYEFESi50fU4PILXpyl2Rlc6TcMGfWnMAoGCCqGSM49
        BAMCA0kAMEYCIQCMlyzk0nMcoFPqBKgn6yGETGZzzzfWPKhTwh3V4zjedgIhAJGc
        dUDgpKp6J3nxYgUY2mLzhZ/8D1b0ZxB8wO+gH+gs
        -----END CERTIFICATE-----
        """;

    const string LeafRsaPem = """
        -----BEGIN CERTIFICATE-----
        MIIC3jCCAoSgAwIBAgIIBIK1vgGmlsEwCgYIKoZIzj0EAwIwMDESMBAGA1UECgwJ
        WmVybyBUZXN0MRowGAYDVQQDDBFaZXJvIFRlc3QgUm9vdCBFMjAeFw0yNjAxMDEw
        MDAwMDBaFw0yNzAxMDEwMDAwMDBaMBsxGTAXBgNVBAMMEHJzYS5leGFtcGxlLnRl
        c3QwggGiMA0GCSqGSIb3DQEBAQUAA4IBjwAwggGKAoIBgQCsUDLXIuZkDEhPUSzO
        k4g2GJ7Sn/jZsHhyFCjt1HxDt1Pvvco2I7KsUqfGhT4d9XTXFFPSx8aZB8rYxsBp
        4aLVNYXqhhqw9HpsArgIrW30v0qCaipfQ8jdOLiyP+jlV4OqY23Jl3n5ioCB4uGL
        t4qMxSTfEstuvp8p8ny4PV3TV8ELC9Xw8JAn2Kn8f9+oPm2WuwsA1c1tp3hmqzPQ
        v3pK7QrK7cYQMGZzWSbin5uSzUyx5wDd8n4Y6GtknNYkN5kqv8oUcQ3qK2a2jlHA
        jwmp98qeR+5goMA6TJXoMGagdgQLnovwMFMrk9BPAlXxf478mAV2onPSIzQuPbC1
        yCjst4hOdk3ADtbN0cNA8Q7Untnavho27QRJ3LfU51CEffK6z1eAU+X3Ug/nYjcj
        uFAKbB4wJHRbZj9hv/4h/8FpwF5GCggiq/mqm1pfGfLNh6tyxYuGs1GvLG6/xlXM
        0byzPqt0jfGrYq7Zw/kauNVo9nkHBvy7VyJn2KRD4hMhmCkCAwEAAaNSMFAwDAYD
        VR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCBaAwEwYDVR0lBAwwCgYIKwYBBQUHAwEw
        GwYDVR0RBBQwEoIQcnNhLmV4YW1wbGUudGVzdDAKBggqhkjOPQQDAgNIADBFAiA+
        0Sl3Q/no0tAGc1z3gveSGeH1jt0MWSG3F1F9kkYsdgIhAI9PCa05UYMWwOcNJbY5
        3uAFW5cBOWYjVmAYUdnjvi4s
        -----END CERTIFICATE-----
        """;

    const string ExpiredPem = """
        -----BEGIN CERTIFICATE-----
        MIICLTCCAbOgAwIBAgIJAJwBfbJoW2qrMAoGCCqGSM49BAMDMDsxCzAJBgNVBAYT
        AlVTMRIwEAYDVQQKDAlaZXJvIFRlc3QxGDAWBgNVBAMMD1plcm8gVGVzdCBDQSBF
        MTAeFw0yMDAxMDEwMDAwMDBaFw0yMTAxMDEwMDAwMDBaMBsxGTAXBgNVBAMMEHd3
        dy5leGFtcGxlLnRlc3QwWTATBgcqhkjOPQIBBggqhkjOPQMBBwNCAAT9+92Ns9t7
        YEX5mGvW/viiM+6w+zqz9tDjWe323iYoR+6wN4R0UsxzERzJJGIlCcNZ6rRMgJkP
        xyCPPfnsTy1oo4G/MIG8MAwGA1UdEwEB/wQCMAAwDgYDVR0PAQH/BAQDAgeAMBMG
        A1UdJQQMMAoGCCsGAQUFBwMBMEcGA1UdEQRAMD6CEHd3dy5leGFtcGxlLnRlc3SC
        EiouYXBpLmV4YW1wbGUudGVzdIcEwAACB4cQIAENuAAAAAAAAAAAAAAABzAdBgNV
        HQ4EFgQUSZ4qA9UP45Ld3cnFRjdmSot8bgkwHwYDVR0jBBgwFoAUPD57g69/BYm3
        6mf3pKIKK4nj8wYwCgYIKoZIzj0EAwMDaAAwZQIxAPVQSSJDWzuTDU9IpTglHIxc
        4nbtATlJSJIGrRhABuoa4v8Knhbh2Jerc+4jknQFYAIwdJX+YqcfVD0AmaALBDiQ
        7FXI9EYFlvY+VbVrI63SxfdqoN2NoBuDg20Tnwz2gtxw
        -----END CERTIFICATE-----
        """;

    const string ForgedPem = """
        -----BEGIN CERTIFICATE-----
        MIICLDCCAbKgAwIBAgIIf3CiXAAqWjMwCgYIKoZIzj0EAwMwOzELMAkGA1UEBhMC
        VVMxEjAQBgNVBAoMCVplcm8gVGVzdDEYMBYGA1UEAwwPWmVybyBUZXN0IENBIEUx
        MB4XDTI2MDEwMTAwMDAwMFoXDTI3MDEwMTAwMDAwMFowGzEZMBcGA1UEAwwQd3d3
        LmV4YW1wbGUudGVzdDBZMBMGByqGSM49AgEGCCqGSM49AwEHA0IABI28GUmTESrm
        lsYzTu8LZrS5JoVVabpOueNBt0A2z03X17/nYQCRX4b+BAFOWOTBrpSi1se+8SZy
        xxGrWvdnPW+jgb8wgbwwDAYDVR0TAQH/BAIwADAOBgNVHQ8BAf8EBAMCB4AwEwYD
        VR0lBAwwCgYIKwYBBQUHAwEwRwYDVR0RBEAwPoIQd3d3LmV4YW1wbGUudGVzdIIS
        Ki5hcGkuZXhhbXBsZS50ZXN0hwTAAAIHhxAgAQ24AAAAAAAAAAAAAAAHMB0GA1Ud
        DgQWBBR2Xvzbc3U63jGPyBihgIJuSpnckzAfBgNVHSMEGDAWgBSgMeEvBHa6RdTV
        0Z6QzS7THInBoDAKBggqhkjOPQQDAwNoADBlAjEAg7ZEuV7QI+h/SD8ZYCSYCj2J
        WJA3N9PhdJeBkNwAcN60RxXu22jLnjLuXvj2+H1SAjA65Wl0Z+7DBSioUw4rBmtW
        igqEFWK8h8bREIEt2pSbar2Hx75GESNa6I0CxVHTbH4=
        -----END CERTIFICATE-----
        """;

    const string NotCaPem = """
        -----BEGIN CERTIFICATE-----
        MIIBhDCCAQqgAwIBAgIIdkP2aYLfwQQwCgYIKoZIzj0EAwMwOzELMAkGA1UEBhMC
        VVMxEjAQBgNVBAoMCVplcm8gVGVzdDEYMBYGA1UEAwwPWmVybyBUZXN0IENBIEUx
        MB4XDTI2MDEwMTAwMDAwMFoXDTI3MDEwMTAwMDAwMFowEzERMA8GA1UEAwwITm90
        IEEgQ0EwWTATBgcqhkjOPQIBBggqhkjOPQMBBwNCAASe8VH7BSyI901lBvWvPSHr
        iRL5kWY3KYqgJfHAyqIcXn1W+HgTNLJisr5dU/KvKvwvcAOXTlarRkDAqRYmtdu4
        oyAwHjAMBgNVHRMBAf8EAjAAMA4GA1UdDwEB/wQEAwIChDAKBggqhkjOPQQDAwNo
        ADBlAjBaXHcZm9PSapHO39UuxOfp8eRzqcQ6Dw2YE12SAPRGSpRrSGFvX2v9jIqh
        6ad/0PUCMQCl0slwDL9ns6wlh58qns+F7QJj8dJ9BWvffOviQGoel10gdT0UlJaG
        S3GUYJWU8yE=
        -----END CERTIFICATE-----
        """;

    const string NotCaChildPem = """
        -----BEGIN CERTIFICATE-----
        MIIBVDCB/KADAgECAgkA6JNtPcEquC8wCgYIKoZIzj0EAwIwEzERMA8GA1UEAwwI
        Tm90IEEgQ0EwHhcNMjYwMTAxMDAwMDAwWhcNMjcwMTAxMDAwMDAwWjAdMRswGQYD
        VQQDDBJwbGFpbi5leGFtcGxlLnRlc3QwWTATBgcqhkjOPQIBBggqhkjOPQMBBwNC
        AAQlheqnPMk20ia2/cJrFP6n+wqUSUzY0omgGqOHGnjr8h4MJ/BiP777jH8UwQi9
        8skZ5F4T2zFWj6jV1ZgSMGUGoy8wLTAMBgNVHRMBAf8EAjAAMB0GA1UdEQQWMBSC
        EnBsYWluLmV4YW1wbGUudGVzdDAKBggqhkjOPQQDAgNHADBEAiBpRhNnH3PlgzVb
        dEK3MXTSYIGMToqgIAeOf8R16CuHpgIgTpPdPFu/S4mhEds3pM6Gbh/HFFKc2ynO
        eXjkDZMEX8w=
        -----END CERTIFICATE-----
        """;

    const string SubCaPem = """
        -----BEGIN CERTIFICATE-----
        MIIBsDCCATWgAwIBAgIJAIGvbT1rn94YMAoGCCqGSM49BAMDMDsxCzAJBgNVBAYT
        AlVTMRIwEAYDVQQKDAlaZXJvIFRlc3QxGDAWBgNVBAMMD1plcm8gVGVzdCBDQSBF
        MTAeFw0yNjAxMDEwMDAwMDBaFw0yNzAxMDEwMDAwMDBaMBsxGTAXBgNVBAMMEFpl
        cm8gVGVzdCBTdWIgQ0EwWTATBgcqhkjOPQIBBggqhkjOPQMBBwNCAAS6ku+047Xc
        fsrXsvVAUpSJUxVz3jU+EO69qD+vTRxLarD+F3JU6D1wi5kZ4drsMRP2p+kaMhpq
        +YV3KLinsLkOo0IwQDAPBgNVHRMBAf8EBTADAQH/MA4GA1UdDwEB/wQEAwIBBjAd
        BgNVHQ4EFgQU/KBcztbnH+i+y37GJd7R06nzOhowCgYIKoZIzj0EAwMDaQAwZgIx
        AN7Gy+mNTi3ZaWXd/HUkP183taQo0sZuI2+RfGWEJelULFrcXaa02dYVImuyttqI
        JAIxAIshOoYHeKR+wqeqan7EZAV/EUY3E2t7jINllpgnD+T6Wb8iu7Ytz7KAmk7t
        P+rioQ==
        -----END CERTIFICATE-----
        """;

    const string DeepChildPem = """
        -----BEGIN CERTIFICATE-----
        MIIBXzCCAQSgAwIBAgIJAONQsiNKLRT6MAoGCCqGSM49BAMCMBsxGTAXBgNVBAMM
        EFplcm8gVGVzdCBTdWIgQ0EwHhcNMjYwMTAxMDAwMDAwWhcNMjcwMTAxMDAwMDAw
        WjAdMRswGQYDVQQDDBJwbGFpbi5leGFtcGxlLnRlc3QwWTATBgcqhkjOPQIBBggq
        hkjOPQMBBwNCAAQxA9/2ia1/YXKmq0J/QXxc9AdysjvtxbWhkqUVNS11bp5lRoz9
        8ads3fJtJbxQnj1r5y02ZYS7+9PwhmqvI4bboy8wLTAMBgNVHRMBAf8EAjAAMB0G
        A1UdEQQWMBSCEnBsYWluLmV4YW1wbGUudGVzdDAKBggqhkjOPQQDAgNJADBGAiEA
        9u2Kp9hoPIKEHqcFuJDK9uV1owymGgboxIB2vMQiWU4CIQCy1tY4UInx4CYbRNKI
        dcBYv0brw2aFkANGr0iOZMmLtg==
        -----END CERTIFICATE-----
        """;

    const string ClientPem = """
        -----BEGIN CERTIFICATE-----
        MIIBtDCCATugAwIBAgIJALEIG193QR4VMAoGCCqGSM49BAMDMDsxCzAJBgNVBAYT
        AlVTMRIwEAYDVQQKDAlaZXJvIFRlc3QxGDAWBgNVBAMMD1plcm8gVGVzdCBDQSBF
        MTAeFw0yNjAxMDEwMDAwMDBaFw0yNzAxMDEwMDAwMDBaMB4xHDAaBgNVBAMME2Ns
        aWVudC5leGFtcGxlLnRlc3QwWTATBgcqhkjOPQIBBggqhkjOPQMBBwNCAAR9x80U
        GF+ynIqqkpCx8crc/TkpPeUEloB564jy/Vw6tXQ1j33p8P7oGf4rOZN062GYQEMO
        NTETSMsmeUUV6IPOo0UwQzAMBgNVHRMBAf8EAjAAMBMGA1UdJQQMMAoGCCsGAQUF
        BwMCMB4GA1UdEQQXMBWCE2NsaWVudC5leGFtcGxlLnRlc3QwCgYIKoZIzj0EAwMD
        ZwAwZAIwckdOaumZfHUEwmkg2z2tVZOpFupaLEyDrC8tm1+lqcqwuYG2BNKQePn+
        FEPrenjAAjBu4ASdaruLtVbFMF3QJhVyLKi78TrlBM5xb0welhjCFri+xi7D4bDA
        tMiUDMmdVTo=
        -----END CERTIFICATE-----
        """;

    const string CriticalPem = """
        -----BEGIN CERTIFICATE-----
        MIIBuTCCAT6gAwIBAgIJAMH7h/y/sF8gMAoGCCqGSM49BAMDMDsxCzAJBgNVBAYT
        AlVTMRIwEAYDVQQKDAlaZXJvIFRlc3QxGDAWBgNVBAMMD1plcm8gVGVzdCBDQSBF
        MTAeFw0yNjAxMDEwMDAwMDBaFw0yNzAxMDEwMDAwMDBaMCAxHjAcBgNVBAMMFWNy
        aXRpY2FsLmV4YW1wbGUudGVzdDBZMBMGByqGSM49AgEGCCqGSM49AwEHA0IABO3v
        UtMqukDDRlMlxDy14T6R5riiw0qCwPum96zu56lDg9k0scY/VmZHlFIAq2P9jtdw
        Tbfwavh2e5d1VLciUn+jRjBEMAwGA1UdEwEB/wQCMAAwIAYDVR0RBBkwF4IVY3Jp
        dGljYWwuZXhhbXBsZS50ZXN0MBIGCSsGAQQBg7IDAQEB/wQCBQAwCgYIKoZIzj0E
        AwMDaQAwZgIxANm73oiR6lFz3Aqg2yXM446UbwqhNgBbXGgHRyBk3V9yVA76neo8
        inDW1lroNj6CwAIxALEbaROMHgbpo3uEBK4l3DzOkXVCgEpwfxGspctKIQSmnHrz
        skURllBjHWzi/bPQlQ==
        -----END CERTIFICATE-----
        """;

    const string Sha1Pem = """
        -----BEGIN CERTIFICATE-----
        MIIBnDCCASKgAwIBAgIIDfkDGw8UPmAwCQYHKoZIzj0EATA7MQswCQYDVQQGEwJV
        UzESMBAGA1UECgwJWmVybyBUZXN0MRgwFgYDVQQDDA9aZXJvIFRlc3QgQ0EgRTEw
        HhcNMjYwMTAxMDAwMDAwWhcNMjcwMTAxMDAwMDAwWjAdMRswGQYDVQQDDBJwbGFp
        bi5leGFtcGxlLnRlc3QwWTATBgcqhkjOPQIBBggqhkjOPQMBBwNCAAR9AuWakXSD
        d09UZK/ay0ga6Fla/4FolEsn/LtblUvhWLJDxbZkxQMR6QF9ErVP/Az6A892tlE8
        mVCGurgQggb/oy8wLTAMBgNVHRMBAf8EAjAAMB0GA1UdEQQWMBSCEnBsYWluLmV4
        YW1wbGUudGVzdDAJBgcqhkjOPQQBA2kAMGYCMQDVWnV5kSwmhgvQ60IOi/MgWGOp
        7M4viwoFYKJCsvo+1sAXWdpvIiucIj27oeMju9ACMQCU/YlR3LBbvqvJki+qhbig
        6W1NNTK7PrnK0+llp3w2nst8zdB7jV7eNd7tZXrPFzY=
        -----END CERTIFICATE-----
        """;

    const string PssPem = """
        -----BEGIN CERTIFICATE-----
        MIICojCCAVagAwIBAgICAQIwQQYJKoZIhvcNAQEKMDSgDzANBglghkgBZQMEAgEF
        AKEcMBoGCSqGSIb3DQEBCDANBglghkgBZQMEAgEFAKIDAgEgMD0xCzAJBgNVBAYT
        AlVTMRIwEAYDVQQKDAlaZXJvIFRlc3QxGjAYBgNVBAMMEVplcm8gVGVzdCBSb290
        IFIxMB4XDTI2MDEwMTAwMDAwMFoXDTI3MDEwMTAwMDAwMFowHTEbMBkGA1UEAwwS
        cGxhaW4uZXhhbXBsZS50ZXN0MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEOh8Q
        t/YdbqFTMbAuSaZe6Y1wA3XpjcGGb4d7pUBSohyRgI4s5CamQ+vSA+yOoQbn6nvi
        CzbPpijYgKqw2Q5gmKMvMC0wDAYDVR0TAQH/BAIwADAdBgNVHREEFjAUghJwbGFp
        bi5leGFtcGxlLnRlc3QwQQYJKoZIhvcNAQEKMDSgDzANBglghkgBZQMEAgEFAKEc
        MBoGCSqGSIb3DQEBCDANBglghkgBZQMEAgEFAKIDAgEgA4IBAQARfQkHySeFQQzO
        X+W6GFJCHCYP+AxBw+pogotsCrfLFCaQoB7wYVcuxfNt9d52DhQIGrl2ACOBemBY
        FCjHncCPZ4gYn0RiGGkGkwph/0oFEPZMkZ6CKeEbKQeSLqxBoRKzJORt6lQ1PiRM
        Fr2fdrKpSAwmDK+flkb2qNevyuQsGCWIVMSiAMZBFN79QKI3ybLiO9+HSZl3Zquw
        awyI2jYLhapee2OMxDaacyOFaJmy2O/gWYUYlnGhH+Ojg75RPm6DPpUf8QUs9U5a
        zNXIIv637LPMm0X+TRfAf8MHV5xWdC5t8NdGTlPgQAmX2I2NFK3QD+4XhN4qNauU
        YstE1nND
        -----END CERTIFICATE-----
        """;

    const string LetsEncryptChainPem = """
        -----BEGIN CERTIFICATE-----
        MIIEPjCCA8SgAwIBAgISBWiMkq1RKjZ422NVgxoL+70yMAoGCCqGSM49BAMDMDMx
        CzAJBgNVBAYTAlVTMRYwFAYDVQQKEw1MZXQncyBFbmNyeXB0MQwwCgYDVQQDEwNZ
        RTIwHhcNMjYxMTAzMTM0NDM0WhcNMjcwMjAxMTM0NDMzWjAaMRgwFgYDVQQDEw9s
        ZXRzZW5jcnlwdC5vcmcwWTATBgcqhkjOPQIBBggqhkjOPQMBBwNCAATwMStYVLOg
        2Fb8v6HhbJSBjA2F5/t15QCPdaq9NvDNlX5Au/xBrmNdxUd08LQJRIcyhFFeiq9+
        DGCQNOC9IFISo4ICzzCCAsswDgYDVR0PAQH/BAQDAgeAMBMGA1UdJQQMMAoGCCsG
        AQUFBwMBMAwGA1UdEwEB/wQCMAAwHQYDVR0OBBYEFM3hJcx4hrtzy4N4tnj24rli
        SSBFMB8GA1UdIwQYMBaAFLlZ8o7PIvCG0zdI/3YUGLqC2FWHMDMGCCsGAQUFBwEB
        BCcwJTAjBggrBgEFBQcwAoYXaHR0cDovL3llMi5pLmxlbmNyLm9yZy8wgdMGA1Ud
        EQSByzCByIISY3AubGV0c2VuY3J5cHQub3JnghpjcC5yb290LXgxLmxldHNlbmNy
        eXB0Lm9yZ4ITY3BzLmxldHNlbmNyeXB0Lm9yZ4IbY3BzLnJvb3QteDEubGV0c2Vu
        Y3J5cHQub3JngglsZW5jci5vcmeCD2xldHNlbmNyeXB0LmNvbYIPbGV0c2VuY3J5
        cHQub3Jngg13d3cubGVuY3Iub3JnghN3d3cubGV0c2VuY3J5cHQuY29tghN3d3cu
        bGV0c2VuY3J5cHQub3JnMBMGA1UdIAQMMAowCAYGZ4EMAQIBMC4GA1UdHwQnMCUw
        I6AhoB+GHWh0dHA6Ly95ZTIuYy5sZW5jci5vcmcvNTEuY3JsMIIBBAYKKwYBBAHW
        eQIEAgSB9QSB8gDwAHcATGPcmOWcHauI9h6KPd6uj6tEozd7X5uUw/uhnPzBviYA
        AAGhod0ZwAAABAMASDBGAiEAofMALApTmDrNb1+VD6B1VVVNJzgm5FZ0GofExfXd
        vTQCIQCP7p3v3VnJAFwRnksr06jVmLUCaJTGiAf+iZtpAUotegB1AEaiOWfGDbZG
        h8ZvPfmZlHaTpqYRIIRX1VXn49Ch2bZGAAABoaHdIYwAAAQDAEYwRAIgBvADZT8P
        00lzDNwzoJgV61ndN0JL7NMo9MbdoW+3ZoACIDwxLBrSqEC6vZT585he2z2GfIXZ
        +rXfSyJUzRPGNQt8MAoGCCqGSM49BAMDA2gAMGUCMQDjHdwKFqoSgXa+bqAUSDYF
        rS5aeDAZ3yQ1x5PVzDnOx4VqCP8YSef9x0ur6ywRm5oCME4Jc3v7oT46JURlMDmF
        VG3S31kxPRCpAIaY4+Hktd/3+6JBqUEAeeHAy0iUUAjCqA==
        -----END CERTIFICATE-----
        -----BEGIN CERTIFICATE-----
        MIICjDCCAhGgAwIBAgIQTfOxXdbAeExQfNN7WObxFTAKBggqhkjOPQQDAzAuMQsw
        CQYDVQQGEwJVUzENMAsGA1UEChMESVNSRzEQMA4GA1UEAxMHUm9vdCBZRTAeFw0y
        NTA5MDMwMDAwMDBaFw0yODA5MDIyMzU5NTlaMDMxCzAJBgNVBAYTAlVTMRYwFAYD
        VQQKEw1MZXQncyBFbmNyeXB0MQwwCgYDVQQDEwNZRTIwdjAQBgcqhkjOPQIBBgUr
        gQQAIgNiAARxmrQzkdbEEL3MqXt3dJQttYc47axkdDTHud5TPqM2z5uSD5cmk0Wr
        HlWXvnlvqBLqiB34kluxIbmMyAiq3/YD6e80/vV259K8XQIdjFXloYOa0mIU71f7
        HQ09PvYDlw+jge4wgeswDgYDVR0PAQH/BAQDAgGGMBMGA1UdJQQMMAoGCCsGAQUF
        BwMBMBIGA1UdEwEB/wQIMAYBAf8CAQAwHQYDVR0OBBYEFLlZ8o7PIvCG0zdI/3YU
        GLqC2FWHMB8GA1UdIwQYMBaAFKPIJlqOoUzQNWP8myPIOq5W809WMDIGCCsGAQUF
        BwEBBCYwJDAiBggrBgEFBQcwAoYWaHR0cDovL3llLmkubGVuY3Iub3JnLzATBgNV
        HSAEDDAKMAgGBmeBDAECATAnBgNVHR8EIDAeMBygGqAYhhZodHRwOi8veWUuYy5s
        ZW5jci5vcmcvMAoGCCqGSM49BAMDA2kAMGYCMQDIcnw5dcZLN9ffynXnnkLD/itS
        JEycJPb3sRkzeqBowup7vOsAwaqoCnNn/jh9wycCMQCJM6CPlaOC4pQYYbJtVPYb
        DKrIb2EKk5NpOpE6/XttQYZV/3gilB9l+Cc/DOVwmyg=
        -----END CERTIFICATE-----
        -----BEGIN CERTIFICATE-----
        MIICpjCCAiugAwIBAgIRAIchZfw0tuX7qK3Vs3BftTowCgYIKoZIzj0EAwMwTzEL
        MAkGA1UEBhMCVVMxKTAnBgNVBAoTIEludGVybmV0IFNlY3VyaXR5IFJlc2VhcmNo
        IEdyb3VwMRUwEwYDVQQDEwxJU1JHIFJvb3QgWDIwHhcNMjYwNTEzMDAwMDAwWhcN
        MzIwOTAyMjM1OTU5WjAuMQswCQYDVQQGEwJVUzENMAsGA1UEChMESVNSRzEQMA4G
        A1UEAxMHUm9vdCBZRTB2MBAGByqGSM49AgEGBSuBBAAiA2IABDwS/6vhrcVqcbBo
        +wgdI3fwn9x7DNJJOY/lTOti0vkwuRN87RhEhTH17E7XyFjWsPYhIPt/wzOqxTd2
        b+4ZJNy9ID04YywF9U5zasDVyGSNErVNtz8uSGh5izW87j77GaOB6zCB6DAOBgNV
        HQ8BAf8EBAMCAQYwEwYDVR0lBAwwCgYIKwYBBQUHAwEwDwYDVR0TAQH/BAUwAwEB
        /zAdBgNVHQ4EFgQUo8gmWo6hTNA1Y/ybI8g6rlbzT1YwHwYDVR0jBBgwFoAUfEKW
        rt5LSDv6kviejM9ti6lyN5UwMgYIKwYBBQUHAQEEJjAkMCIGCCsGAQUFBzAChhZo
        dHRwOi8veDIuaS5sZW5jci5vcmcvMBMGA1UdIAQMMAowCAYGZ4EMAQIBMCcGA1Ud
        HwQgMB4wHKAaoBiGFmh0dHA6Ly94Mi5jLmxlbmNyLm9yZy8wCgYIKoZIzj0EAwMD
        aQAwZgIxAMU19WCtmxVND8UHBZRoma49Z7jPs64Dma0eTu1OChVbB/2J7GV3nvYK
        Ax54uk1G9QIxAO0miLVJu8PLNiXXXkiE/gsK3CTRTF/aeo4bMX42Zw40csRU6AC2
        6hSW1/IWaas6dg==
        -----END CERTIFICATE-----
        -----BEGIN CERTIFICATE-----
        MIIEcDCCAligAwIBAgIQbI8dxyfHEX97r4U6yYD5zTANBgkqhkiG9w0BAQsFADBP
        MQswCQYDVQQGEwJVUzEpMCcGA1UEChMgSW50ZXJuZXQgU2VjdXJpdHkgUmVzZWFy
        Y2ggR3JvdXAxFTATBgNVBAMTDElTUkcgUm9vdCBYMTAeFw0yNjA1MTMwMDAwMDBa
        Fw0zMjA5MDIyMzU5NTlaME8xCzAJBgNVBAYTAlVTMSkwJwYDVQQKEyBJbnRlcm5l
        dCBTZWN1cml0eSBSZXNlYXJjaCBHcm91cDEVMBMGA1UEAxMMSVNSRyBSb290IFgy
        MHYwEAYHKoZIzj0CAQYFK4EEACIDYgAEzZvVn4CDCuwJSvMWSj5cz3es3mcFDR0H
        ttwW+1qLFNvicWDEukWVEYmO6gbf9yoWHKS5xcUy4APgHoIYOIvXRdgKam7mAHf7
        AlF9ItgKbppbd9/w+kHsOdx1ymgHDB/qo4H1MIHyMA4GA1UdDwEB/wQEAwIBBjAd
        BgNVHSUEFjAUBggrBgEFBQcDAQYIKwYBBQUHAwIwDwYDVR0TAQH/BAUwAwEB/zAd
        BgNVHQ4EFgQUfEKWrt5LSDv6kviejM9ti6lyN5UwHwYDVR0jBBgwFoAUebRZ5nu2
        5eQBc4AIiMgaWPbpm24wMgYIKwYBBQUHAQEEJjAkMCIGCCsGAQUFBzAChhZodHRw
        Oi8veDEuaS5sZW5jci5vcmcvMBMGA1UdIAQMMAowCAYGZ4EMAQIBMCcGA1UdHwQg
        MB4wHKAaoBiGFmh0dHA6Ly94MS5jLmxlbmNyLm9yZy8wDQYJKoZIhvcNAQELBQAD
        ggIBAD2/e9frmMxNpCV03qUHegg+MV2wz9644YoXdqtH8RyWYcBO7xfjjGEXdU1e
        /o0OkEFiynUCOSIk/vLLo7ttz6CPAeNlWfC0XNkoGeWgK6jjXvozBaGuGH5n0Ufo
        shMeWTuURqNN5G00sSXDTBrpp2+mgvdZQjb8K11TYMA25QA+YHNfbIEL0BniAhKS
        2gsnJjSzrdZLI+EZ7SEyqdR2rkjd1KutLDU+n3TFyxjniZVGur4YlhMP3mY/dV95
        IruAkkjOZier6hGBdEgZXXvaCz9u9iVEadsIE75pAGL8oHV5vxdARDiotRpul1IN
        /UZwzAbrfUFcw1HkAcYD/mlZfnQ2ieCF2MS7j3Vhv7JPDKp45fmykmzYNSrumRW0
        upFFKDBOoF7hsOb7oLyHS+Uft6jOUfOrogj8YUx38hKb2K20r42OgsSdDdxdeYWc
        MS3Sb6mwJeSZEYxJ2gaXnDSPaKhhrNkYwljyVQyr4Nq+MEJytXNTnHqaAcrNwZlV
        pcJL1KBnMrMjP7eanvUwL3FYj3cF17jtboLt7gLoi4+2rWZFvn+w54jmd/FIuhhZ
        cEaU/wvU6BUNMtcVquVGHp7itQeDth5j+XL3j4WJ2SABwzUl6OeYdgpIt/ITZa+p
        TT0mQ/r5XyA4MEAiabn7XJjvCERlF2dcn2wqJw+CreTkkQ2R
        -----END CERTIFICATE-----
        """;

    const string IsrgRootX1Pem = """
        -----BEGIN CERTIFICATE-----
        MIIFazCCA1OgAwIBAgIRAIIQz7DSQONZRGPgu2OCiwAwDQYJKoZIhvcNAQELBQAw
        TzELMAkGA1UEBhMCVVMxKTAnBgNVBAoTIEludGVybmV0IFNlY3VyaXR5IFJlc2Vh
        cmNoIEdyb3VwMRUwEwYDVQQDEwxJU1JHIFJvb3QgWDEwHhcNMTUwNjA0MTEwNDM4
        WhcNMzUwNjA0MTEwNDM4WjBPMQswCQYDVQQGEwJVUzEpMCcGA1UEChMgSW50ZXJu
        ZXQgU2VjdXJpdHkgUmVzZWFyY2ggR3JvdXAxFTATBgNVBAMTDElTUkcgUm9vdCBY
        MTCCAiIwDQYJKoZIhvcNAQEBBQADggIPADCCAgoCggIBAK3oJHP0FDfzm54rVygc
        h77ct984kIxuPOZXoHj3dcKi/vVqbvYATyjb3miGbESTtrFj/RQSa78f0uoxmyF+
        0TM8ukj13Xnfs7j/EvEhmkvBioZxaUpmZmyPfjxwv60pIgbz5MDmgK7iS4+3mX6U
        A5/TR5d8mUgjU+g4rk8Kb4Mu0UlXjIB0ttov0DiNewNwIRt18jA8+o+u3dpjq+sW
        T8KOEUt+zwvo/7V3LvSye0rgTBIlDHCNAymg4VMk7BPZ7hm/ELNKjD+Jo2FR3qyH
        B5T0Y3HsLuJvW5iB4YlcNHlsdu87kGJ55tukmi8mxdAQ4Q7e2RCOFvu396j3x+UC
        B5iPNgiV5+I3lg02dZ77DnKxHZu8A/lJBdiB3QW0KtZB6awBdpUKD9jf1b0SHzUv
        KBds0pjBqAlkd25HN7rOrFleaJ1/ctaJxQZBKT5ZPt0m9STJEadao0xAH0ahmbWn
        OlFuhjuefXKnEgV4We0+UXgVCwOPjdAvBbI+e0ocS3MFEvzG6uBQE3xDk3SzynTn
        jh8BCNAw1FtxNrQHusEwMFxIt4I7mKZ9YIqioymCzLq9gwQbooMDQaHWBfEbwrbw
        qHyGO0aoSCqI3Haadr8faqU9GY/rOPNk3sgrDQoo//fb4hVC1CLQJ13hef4Y53CI
        rU7m2Ys6xt0nUW7/vGT1M0NPAgMBAAGjQjBAMA4GA1UdDwEB/wQEAwIBBjAPBgNV
        HRMBAf8EBTADAQH/MB0GA1UdDgQWBBR5tFnme7bl5AFzgAiIyBpY9umbbjANBgkq
        hkiG9w0BAQsFAAOCAgEAVR9YqbyyqFDQDLHYGmkgJykIrGF1XIpu+ILlaS/V9lZL
        ubhzEFnTIZd+50xx+7LSYK05qAvqFyFWhfFQDlnrzuBZ6brJFe+GnY+EgPbk6ZGQ
        3BebYhtF8GaV0nxvwuo77x/Py9auJ/GpsMiu/X1+mvoiBOv/2X/qkSsisRcOj/KK
        NFtY2PwByVS5uCbMiogziUwthDyC3+6WVwW6LLv3xLfHTjuCvjHIInNzktHCgKQ5
        ORAzI4JMPJ+GslWYHb4phowim57iaztXOoJwTdwJx4nLCgdNbOhdjsnvzqvHu7Ur
        TkXWStAmzOVyyghqpZXjFaH3pO3JLF+l+/+sKAIuvtd7u+Nxe5AW0wdeRlN8NwdC
        jNPElpzVmbUq4JUagEiuTDkHzsxHpFKVK7q4+63SM1N95R1NbdWhscdCb+ZAJzVc
        oyi3B43njTOQ5yOf+1CceWxG1bQVs5ZufpsMljq4Ui0/1lvh+wjChP4kqKOJ2qxq
        4RgqsahDYVvTH9w7jXbyLeiNdd8XM2w9U/t7y0Ff/9yi0GE44Za4rF2LN9d11TPA
        mRGunUHBcnWEvgJBQl9nJEiU0Zsnvgc/ubhPgXRR4Xq37Z0j4r7g1SgEEzwxA57d
        emyPxgcYxn/eR44/KJ4EBs+lVDR3veyJm+kXQ99b21/+jh5Xos1AnX5iItreGCc=
        -----END CERTIFICATE-----
        """;

    const string GitHubChainPem = """
        -----BEGIN CERTIFICATE-----
        MIID9DCCA5ugAwIBAgIQPh1gJrSwrqJ53KLvu87YKzAKBggqhkjOPQQDAjBgMQsw
        CQYDVQQGEwJHQjEYMBYGA1UEChMPU2VjdGlnbyBMaW1pdGVkMTcwNQYDVQQDEy5T
        ZWN0aWdvIFB1YmxpYyBTZXJ2ZXIgQXV0aGVudGljYXRpb24gQ0EgRFYgRTM2MB4X
        DTI2MTAzMDAwMDAwMFoXDTI3MDEyNzIzNTk1OVowFTETMBEGA1UEAxMKZ2l0aHVi
        LmNvbTBZMBMGByqGSM49AgEGCCqGSM49AwEHA0IABDfKd4nH+v687AH/LbUBuI5o
        XVsDbbLwRkLBCDbDmYWcrpxd8+9O0uPHpIgjAQ0gBToGy66v4d70x/jgDoosK3ej
        ggKAMIICfDAfBgNVHSMEGDAWgBQXmagEwW/kLXCoChA9A9PpGrgmYzAdBgNVHQ4E
        FgQUjLAqHq7uhl0AATWx5YtpI6U+PHEwDgYDVR0PAQH/BAQDAgeAMAwGA1UdEwEB
        /wQCMAAwEwYDVR0lBAwwCgYIKwYBBQUHAwEwSQYDVR0gBEIwQDA0BgsrBgEEAbIx
        AQICBzAlMCMGCCsGAQUFBwIBFhdodHRwczovL3NlY3RpZ28uY29tL0NQUzAIBgZn
        gQwBAgEwgYQGCCsGAQUFBwEBBHgwdjBPBggrBgEFBQcwAoZDaHR0cDovL2NydC5z
        ZWN0aWdvLmNvbS9TZWN0aWdvUHVibGljU2VydmVyQXV0aGVudGljYXRpb25DQURW
        RTM2LmNydDAjBggrBgEFBQcwAYYXaHR0cDovL29jc3Auc2VjdGlnby5jb20wJQYD
        VR0RBB4wHIIKZ2l0aHViLmNvbYIOd3d3LmdpdGh1Yi5jb20wggEMBgorBgEEAdZ5
        AgQCBIH9BIH6APgAdQBGojlnxg22RofGbz35mZR2k6amESCEV9VV5+PQodm2RgAA
        AaGKLocgAAAEAwBGMEQCICIQbbpOkqdkpMHlEO4IaqjUE51GdnAX8lTdfJqayeUy
        AiBW+rfEnQghzD2sljP8DmiE364OeNXjRLnoS4/+EDmBMQB/AKKBABhzThduHUfg
        lUDzgbpUZpfNY6hDUHFuuAlO2vENAAABoYouiCYACAAABQAyHujyBAMASDBGAiEA
        qR77xK7WOstHFrsyltQlPHqO5UAlaD5EUGgfV+SyHngCIQCTdXIrVaNFlwq2jVoU
        6eq3LTDtgBbBB8AS6pKHuIF94DAKBggqhkjOPQQDAgNHADBEAiAiIVULRbVeXo16
        6wK3Vp15eud/nlbNTa+j4FUnKD6GYAIgBcK3WmeV05N87KRIoaIV/h97FykBOCul
        KBsCT9qemhg=
        -----END CERTIFICATE-----
        -----BEGIN CERTIFICATE-----
        MIIDXzCCAuagAwIBAgIQNuBZ7YiN1Xrt1XC2cn+b2jAKBggqhkjOPQQDAzBfMQsw
        CQYDVQQGEwJHQjEYMBYGA1UEChMPU2VjdGlnbyBMaW1pdGVkMTYwNAYDVQQDEy1T
        ZWN0aWdvIFB1YmxpYyBTZXJ2ZXIgQXV0aGVudGljYXRpb24gUm9vdCBFNDYwHhcN
        MjEwMzIyMDAwMDAwWhcNMzYwMzIxMjM1OTU5WjBgMQswCQYDVQQGEwJHQjEYMBYG
        A1UEChMPU2VjdGlnbyBMaW1pdGVkMTcwNQYDVQQDEy5TZWN0aWdvIFB1YmxpYyBT
        ZXJ2ZXIgQXV0aGVudGljYXRpb24gQ0EgRFYgRTM2MFkwEwYHKoZIzj0CAQYIKoZI
        zj0DAQcDQgAEaKGnbAUnBYljHDmn/yUhxe3TLxKYuyzc9VXoSaCEV5F73Fhfa/Si
        /RMsmwTFW3R9s7J6JpYZFmu4do3vk/Vgl6OCAYEwggF9MB8GA1UdIwQYMBaAFNEi
        2kxZ8UtfJjiqndbu6w3D+6lhMB0GA1UdDgQWBBQXmagEwW/kLXCoChA9A9PpGrgm
        YzAOBgNVHQ8BAf8EBAMCAYYwEgYDVR0TAQH/BAgwBgEB/wIBADAdBgNVHSUEFjAU
        BggrBgEFBQcDAQYIKwYBBQUHAwIwGwYDVR0gBBQwEjAGBgRVHSAAMAgGBmeBDAEC
        ATBUBgNVHR8ETTBLMEmgR6BFhkNodHRwOi8vY3JsLnNlY3RpZ28uY29tL1NlY3Rp
        Z29QdWJsaWNTZXJ2ZXJBdXRoZW50aWNhdGlvblJvb3RFNDYuY3JsMIGEBggrBgEF
        BQcBAQR4MHYwTwYIKwYBBQUHMAKGQ2h0dHA6Ly9jcnQuc2VjdGlnby5jb20vU2Vj
        dGlnb1B1YmxpY1NlcnZlckF1dGhlbnRpY2F0aW9uUm9vdEU0Ni5wN2MwIwYIKwYB
        BQUHMAGGF2h0dHA6Ly9vY3NwLnNlY3RpZ28uY29tMAoGCCqGSM49BAMDA2cAMGQC
        MFsKnBQDh64l+v+aUYWjDCJKQMxHUUGmcwAYDIjJ9pbRYItMCIx5xu0oUb6sIfTX
        qQIwPddcsDE4KdeLu1hJdpHgdLvsHAK3vygyLGujMU9xBJCDackRT93VHEE0gppg
        NqdV
        -----END CERTIFICATE-----
        -----BEGIN CERTIFICATE-----
        MIIDRjCCAsugAwIBAgIQGp6v7G3o4ZtcGTFBto2Q3TAKBggqhkjOPQQDAzCBiDEL
        MAkGA1UEBhMCVVMxEzARBgNVBAgTCk5ldyBKZXJzZXkxFDASBgNVBAcTC0plcnNl
        eSBDaXR5MR4wHAYDVQQKExVUaGUgVVNFUlRSVVNUIE5ldHdvcmsxLjAsBgNVBAMT
        JVVTRVJUcnVzdCBFQ0MgQ2VydGlmaWNhdGlvbiBBdXRob3JpdHkwHhcNMjEwMzIy
        MDAwMDAwWhcNMzgwMTE4MjM1OTU5WjBfMQswCQYDVQQGEwJHQjEYMBYGA1UEChMP
        U2VjdGlnbyBMaW1pdGVkMTYwNAYDVQQDEy1TZWN0aWdvIFB1YmxpYyBTZXJ2ZXIg
        QXV0aGVudGljYXRpb24gUm9vdCBFNDYwdjAQBgcqhkjOPQIBBgUrgQQAIgNiAAR2
        +pmpbiDt+dd34wc7qNs9Xzjoq1WmVk/WSOrsfy2qw7LFeeyZYX8QeccCWvkEN/U0
        NSt3zn8gj1KjAIns1aeibVvjS5KToID1AZTc8GgHHs3u/iVStSBDHBv+6xnOQ6Oj
        ggEgMIIBHDAfBgNVHSMEGDAWgBQ64QmG1M8ZwpZ2dEl23OA1xmNjmjAdBgNVHQ4E
        FgQU0SLaTFnxS18mOKqd1u7rDcP7qWEwDgYDVR0PAQH/BAQDAgGGMA8GA1UdEwEB
        /wQFMAMBAf8wHQYDVR0lBBYwFAYIKwYBBQUHAwEGCCsGAQUFBwMCMBEGA1UdIAQK
        MAgwBgYEVR0gADBQBgNVHR8ESTBHMEWgQ6BBhj9odHRwOi8vY3JsLnVzZXJ0cnVz
        dC5jb20vVVNFUlRydXN0RUNDQ2VydGlmaWNhdGlvbkF1dGhvcml0eS5jcmwwNQYI
        KwYBBQUHAQEEKTAnMCUGCCsGAQUFBzABhhlodHRwOi8vb2NzcC51c2VydHJ1c3Qu
        Y29tMAoGCCqGSM49BAMDA2kAMGYCMQCMCyBit99vX2ba6xEkDe+YO7vC0twjbkv9
        PKpqGGuZ61JZryjFsp+DFpEclCVy4noCMQCwvZDXD/m2Ko1HA5Bkmz7YQOFAiNDD
        49IWa2wdT7R3DtODaSXH/BiXv8fwB9su4tU=
        -----END CERTIFICATE-----
        """;

    const string UserTrustEccPem = """
        -----BEGIN CERTIFICATE-----
        MIICjzCCAhWgAwIBAgIQXIuZxVqUxdJxVt7NiYDMJjAKBggqhkjOPQQDAzCBiDEL
        MAkGA1UEBhMCVVMxEzARBgNVBAgTCk5ldyBKZXJzZXkxFDASBgNVBAcTC0plcnNl
        eSBDaXR5MR4wHAYDVQQKExVUaGUgVVNFUlRSVVNUIE5ldHdvcmsxLjAsBgNVBAMT
        JVVTRVJUcnVzdCBFQ0MgQ2VydGlmaWNhdGlvbiBBdXRob3JpdHkwHhcNMTAwMjAx
        MDAwMDAwWhcNMzgwMTE4MjM1OTU5WjCBiDELMAkGA1UEBhMCVVMxEzARBgNVBAgT
        Ck5ldyBKZXJzZXkxFDASBgNVBAcTC0plcnNleSBDaXR5MR4wHAYDVQQKExVUaGUg
        VVNFUlRSVVNUIE5ldHdvcmsxLjAsBgNVBAMTJVVTRVJUcnVzdCBFQ0MgQ2VydGlm
        aWNhdGlvbiBBdXRob3JpdHkwdjAQBgcqhkjOPQIBBgUrgQQAIgNiAAQarFRaqflo
        I+d61SRvU8Za2EurxtW20eZzca7dnNYMYf3boIkDuAUU7FfO7l0/4iGzzvfUinng
        o4N+LZfQYcTxmdwlkWOrfzCjtHDix6EznPO/LlxTsV+zfTJ/ijTjeXmjQjBAMB0G
        A1UdDgQWBBQ64QmG1M8ZwpZ2dEl23OA1xmNjmjAOBgNVHQ8BAf8EBAMCAQYwDwYD
        VR0TAQH/BAUwAwEB/zAKBggqhkjOPQQDAwNoADBlAjA2Z6EWCNzklwBBHU6+4WMB
        zzuqQhFkoJ2UOQIReVx7Hfpkue4WQrO/isIJxOzksU0CMQDpKmFHjFJKS04YcPbW
        RNZu9YO6bVi9JNlWSOrvxKJGgYhqOkbRqZtNyWHa0V1Xahg=
        -----END CERTIFICATE-----
        """;

}
