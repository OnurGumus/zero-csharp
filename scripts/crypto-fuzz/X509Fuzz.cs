// lib/CryptoX509.cs and CryptoX509Chain.cs: damaged certificates must be
// refused or read without an exception (what a server sends mustn't end the
// program), and chains must be accepted or refused as .NET's X509Chain does.
// The certificates are the ones in samples/Certificates.cs.

using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using S = System.Security.Cryptography;
using SX = System.Security.Cryptography.X509Certificates;
using Z = ZeroTest;
using ZX = ZeroTest.X509Certificates;

static partial class Program
{
    static Dictionary<string, string> s_pems;

    static Dictionary<string, string> Pems()
    {
        if (s_pems != null)
            return s_pems;
        s_pems = new Dictionary<string, string>();
        string path = Environment.GetEnvironmentVariable("CERTIFICATES_SAMPLE");
        string text = System.IO.File.ReadAllText(path);
        foreach (Match m in Regex.Matches(text, "const string (\\w+) = \"\"\"\\n(.*?)\\n\\s*\"\"\";", RegexOptions.Singleline))
        {
            var lines = new List<string>();
            foreach (string line in m.Groups[2].Value.Split('\n'))
                lines.Add(line.Trim());
            s_pems[m.Groups[1].Value] = string.Join("\n", lines);
        }
        return s_pems;
    }

    static List<byte[]> AllDer()
    {
        var all = new List<byte[]>();
        foreach (string pem in Pems().Values)
            foreach (Match m in Regex.Matches(pem, "-----BEGIN CERTIFICATE-----(.*?)-----END CERTIFICATE-----", RegexOptions.Singleline))
                all.Add(Convert.FromBase64String(m.Groups[1].Value.Replace("\n", "")));
        return all;
    }

    static byte[] Damage(byte[] der)
    {
        var bytes = new List<byte>(der);
        int changes = 1 + s_random.Next(4);
        for (int c = 0; c < changes && bytes.Count > 0; c++)
        {
            int at = s_random.Next(bytes.Count);
            switch (s_random.Next(6))
            {
                case 0: bytes[at] ^= (byte)(1 << s_random.Next(8)); break;
                case 1: bytes[at] = (byte)s_random.Next(256); break;
                case 2: bytes.RemoveRange(at, Math.Min(bytes.Count - at, 1 + s_random.Next(8))); break;
                case 3: bytes.Insert(at, (byte)s_random.Next(256)); break;
                case 4: bytes.RemoveRange(at, bytes.Count - at); break; // truncate
                // Lengths and tags matter most: hit the bytes after a 0x30 or 0x82.
                default:
                    int i = bytes.FindIndex(at, b => b == 0x30 || b == 0x82 || b == 0x81);
                    if (i >= 0 && i + 1 < bytes.Count)
                        bytes[i + 1] = (byte)s_random.Next(256);
                    break;
            }
        }
        return bytes.ToArray();
    }

    static void X509Damaged(int iterations)
    {
        List<byte[]> all = AllDer();
        ZX.X509Certificate2 anchor = ZX.X509Certificate2.CreateFromPem(Pems()["RootPem"]);
        ZX.X509Certificate2 inter = ZX.X509Certificate2.CreateFromPem(Pems()["InterPem"]);
        int failures = 0, loaded = 0;
        string first = "";
        for (int i = 0; i < iterations; i++)
        {
            byte[] damaged = Damage(all[s_random.Next(all.Count)]);
            try
            {
                if (!ZX.X509Certificate2.TryLoad(damaged, out ZX.X509Certificate2 c))
                    continue;
                loaded++;
                // Everything a program might read, and a chain build.
                _ = c.Subject + c.Issuer + c.SerialNumber + c.SignatureAlgorithm.Value + c.NotBefore.Year + c.NotAfter.Year;
                _ = c.GetNameInfo(ZX.X509NameType.DnsName, false) + c.GetNameInfo(ZX.X509NameType.SimpleName, true)
                    + c.GetNameInfo(ZX.X509NameType.EmailName, false) + c.GetNameInfo(ZX.X509NameType.UrlName, false);
                c.MatchesHostname("www.example.test");
                c.MatchesHostname("192.0.2.7");
                c.GetRSAPublicKey();
                c.GetECDsaPublicKey();
                var chain = new ZX.X509Chain();
                chain.ChainPolicy.TrustMode = ZX.X509ChainTrustMode.CustomRootTrust;
                chain.ChainPolicy.CustomTrustStore.Add(anchor);
                chain.ChainPolicy.ExtraStore.Add(inter);
                chain.ChainPolicy.ExtraStore.Add(c);
                chain.ChainPolicy.RevocationMode = ZX.X509RevocationMode.NoCheck;
                chain.Build(c);
                // A damaged certificate can still be good only if the damage was
                // outside what is signed (the outer lengths can't change, so that
                // leaves nothing but bytes DER doesn't check).
            }
            catch (Exception e)
            {
                if (failures++ == 0)
                    first = $"{e.GetType().Name}: {e.Message} on {Convert.ToHexString(damaged)}";
            }
        }
        Report($"X.509 damaged ({loaded} read)", iterations, failures, first);
    }

    // The same chains through .NET's X509Chain and ours: both accept, or both refuse.
    static void X509Chains()
    {
        var pems = Pems();
        var scenarios = new (string Leaf, string[] Extra, string Root, DateTime At, bool Server)[]
        {
            ("LeafPem", new[] { "InterPem" }, "RootPem", new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc), true),
            ("LeafRsaPem", new string[0], "RootEPem", new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc), true),
            ("ClientPem", new[] { "InterPem" }, "RootPem", new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc), false),
            ("ExpiredPem", new[] { "InterPem" }, "RootPem", new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc), false),
            ("LeafPem", new[] { "InterPem" }, "RootPem", new DateTime(2025, 12, 31, 12, 0, 0, DateTimeKind.Utc), false),
            ("ForgedPem", new[] { "InterPem" }, "RootPem", new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc), false),
            ("NotCaChildPem", new[] { "InterPem", "NotCaPem" }, "RootPem", new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc), false),
            ("DeepChildPem", new[] { "InterPem", "SubCaPem" }, "RootPem", new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc), false),
            ("ClientPem", new[] { "InterPem" }, "RootPem", new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc), true),
            ("CriticalPem", new[] { "InterPem" }, "RootPem", new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc), false),
            ("Sha1Pem", new[] { "InterPem" }, "RootPem", new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc), false),
            ("LeafPem", new string[0], "RootPem", new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc), false),
            ("LeafPem", new[] { "InterPem", "RootPem" }, "RootEPem", new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc), false),
            ("LetsEncryptChainPem", null, "IsrgRootX1Pem", new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc), true),
            ("GitHubChainPem", null, "UserTrustEccPem", new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc), true),
            ("GitHubChainPem", null, "UserTrustEccPem", new DateTime(2027, 6, 1, 12, 0, 0, DateTimeKind.Utc), true),
        };
        int failures = 0;
        string first = "";
        foreach (var (leafName, extra, rootName, at, server) in scenarios)
        {
            // .NET's
            var leafs = new SX.X509Certificate2Collection();
            leafs.ImportFromPem(pems[leafName]);
            using var dotnet = new SX.X509Chain();
            dotnet.ChainPolicy.TrustMode = SX.X509ChainTrustMode.CustomRootTrust;
            dotnet.ChainPolicy.CustomTrustStore.Add(SX.X509Certificate2.CreateFromPem(pems[rootName]));
            dotnet.ChainPolicy.RevocationMode = SX.X509RevocationMode.NoCheck;
            dotnet.ChainPolicy.VerificationTime = at.ToLocalTime();
            dotnet.ChainPolicy.VerificationTimeIgnored = false;
            dotnet.ChainPolicy.DisableCertificateDownloads = true;
            if (server)
                dotnet.ChainPolicy.ApplicationPolicy.Add(new S.Oid("1.3.6.1.5.5.7.3.1"));
            for (int i = 1; i < leafs.Count; i++)
                dotnet.ChainPolicy.ExtraStore.Add(leafs[i]);
            foreach (string e in extra ?? new string[0])
                dotnet.ChainPolicy.ExtraStore.Add(SX.X509Certificate2.CreateFromPem(pems[e]));
            bool theirs = dotnet.Build(leafs[0]);

            // ours
            var zleafs = new ZX.X509Certificate2Collection();
            zleafs.ImportFromPem(pems[leafName]);
            var chain = new ZX.X509Chain();
            chain.ChainPolicy.TrustMode = ZX.X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.CustomTrustStore.Add(ZX.X509Certificate2.CreateFromPem(pems[rootName]));
            chain.ChainPolicy.RevocationMode = ZX.X509RevocationMode.NoCheck;
            chain.ChainPolicy.VerificationTime = at;
            chain.ChainPolicy.VerificationTimeIgnored = false;
            if (server)
                chain.ChainPolicy.ApplicationPolicy.Add(new Z.Oid("1.3.6.1.5.5.7.3.1"));
            for (int i = 1; i < zleafs.Count; i++)
                chain.ChainPolicy.ExtraStore.Add(zleafs[i]);
            foreach (string e in extra ?? new string[0])
                chain.ChainPolicy.ExtraStore.Add(ZX.X509Certificate2.CreateFromPem(pems[e]));
            bool ours = chain.Build(zleafs[0]);

            // SHA-1 signatures are refused here, as browsers do; .NET still takes them.
            if (leafName == "Sha1Pem")
                theirs = false;
            if (ours != theirs && failures++ == 0)
            {
                string why = "";
                foreach (var s in dotnet.ChainStatus)
                    why += s.Status + " ";
                first = $"{leafName} under {rootName} at {at:yyyy-MM-dd}: ours {ours}, .NET {theirs} ({why.Trim()})";
            }
        }
        Report("X.509 chains vs .NET", scenarios.Length, failures, first);
    }

    // A trusted root's own dates: a leaf that is still good under a root that
    // has expired (or isn't valid yet) is refused by .NET, with NotTimeValid
    // on the root's element, and must be by ours. No certificate of the
    // sample is like that, so these are made here.
    static void X509RootDates()
    {
        int failures = 0;
        string first = "";
        var cases = new (string Name, DateTime RootFrom, DateTime RootTo, DateTime At, bool Good)[]
        {
            ("root expired", Utc(2020, 1, 1), Utc(2022, 1, 1), Utc(2025, 6, 1), false),
            ("root not yet valid", Utc(2026, 1, 1), Utc(2032, 1, 1), Utc(2025, 6, 1), false),
            ("root in its dates", Utc(2020, 1, 1), Utc(2032, 1, 1), Utc(2025, 6, 1), true),
        };
        foreach (var (name, rootFrom, rootTo, at, good) in cases)
        {
            using var rootKey = S.ECDsa.Create(S.ECCurve.NamedCurves.nistP256);
            var rootRequest = new SX.CertificateRequest("CN=Dates Root", rootKey, S.HashAlgorithmName.SHA256);
            rootRequest.CertificateExtensions.Add(new SX.X509BasicConstraintsExtension(true, false, 0, true));
            rootRequest.CertificateExtensions.Add(new SX.X509KeyUsageExtension(SX.X509KeyUsageFlags.KeyCertSign, true));
            using SX.X509Certificate2 root = rootRequest.CreateSelfSigned(rootFrom, rootTo);
            using var leafKey = S.ECDsa.Create(S.ECCurve.NamedCurves.nistP256);
            var leafRequest = new SX.CertificateRequest("CN=dates.example.test", leafKey, S.HashAlgorithmName.SHA256);
            leafRequest.CertificateExtensions.Add(new SX.X509BasicConstraintsExtension(false, false, 0, true));
            // Signed with the root's key by name: .NET's Create(issuerCertificate, ...) won't
            // make a leaf that outlives its issuer.
            using SX.X509Certificate2 leaf = leafRequest.Create(root.SubjectName, SX.X509SignatureGenerator.CreateForECDsa(rootKey),
                Utc(2024, 1, 1), Utc(2030, 1, 1), new byte[] { 1, 2, 3, 4 });

            using var dotnet = new SX.X509Chain();
            dotnet.ChainPolicy.TrustMode = SX.X509ChainTrustMode.CustomRootTrust;
            dotnet.ChainPolicy.CustomTrustStore.Add(root);
            dotnet.ChainPolicy.RevocationMode = SX.X509RevocationMode.NoCheck;
            dotnet.ChainPolicy.VerificationTime = at.ToLocalTime();
            dotnet.ChainPolicy.VerificationTimeIgnored = false;
            dotnet.ChainPolicy.DisableCertificateDownloads = true;
            bool theirs = dotnet.Build(leaf);
            SX.X509ChainStatusFlags theirRoot = SX.X509ChainStatusFlags.NoError;
            if (dotnet.ChainElements.Count == 2)
                foreach (var s in dotnet.ChainElements[1].ChainElementStatus)
                    theirRoot |= s.Status;

            var chain = new ZX.X509Chain();
            chain.ChainPolicy.TrustMode = ZX.X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.CustomTrustStore.Add(new ZX.X509Certificate2(root.RawData));
            chain.ChainPolicy.RevocationMode = ZX.X509RevocationMode.NoCheck;
            chain.ChainPolicy.VerificationTime = at;
            chain.ChainPolicy.VerificationTimeIgnored = false;
            bool ours = chain.Build(new ZX.X509Certificate2(leaf.RawData));
            ZX.X509ChainStatusFlags ourRoot = ZX.X509ChainStatusFlags.NoError;
            if (chain.ChainElements.Count == 2)
                foreach (var s in chain.ChainElements[1].ChainElementStatus)
                    ourRoot |= s.Status;

            bool same = ours == theirs && theirs == good && (int)ourRoot == (int)theirRoot
                && chain.ChainElements.Count == dotnet.ChainElements.Count;
            if (!same && failures++ == 0)
                first = $"{name}: ours {ours} (root element {ourRoot}), .NET {theirs} (root element {theirRoot})";
        }
        Report("X.509 root dates vs .NET", cases.Length, failures, first);
    }

    static DateTime Utc(int year, int month, int day) => new DateTime(year, month, day, 12, 0, 0, DateTimeKind.Utc);

    // The system's roots (SSL_CERT_FILE, or the bundle's usual places): the real chains
    // must reach one. Skipped where there is no bundle.
    static void X509SystemRoots()
    {
        if (ZX.SystemRoots.Get().Count == 0)
        {
            Console.WriteLine("skip X.509 system roots      (no PEM bundle here)");
            return;
        }
        int failures = 0;
        string first = "";
        foreach (string name in new[] { "LetsEncryptChainPem", "GitHubChainPem" })
        {
            var sent = new ZX.X509Certificate2Collection();
            sent.ImportFromPem(Pems()[name]);
            var chain = new ZX.X509Chain();
            chain.ChainPolicy.RevocationMode = ZX.X509RevocationMode.NoCheck;
            chain.ChainPolicy.VerificationTime = new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc);
            chain.ChainPolicy.VerificationTimeIgnored = false;
            for (int i = 1; i < sent.Count; i++)
                chain.ChainPolicy.ExtraStore.Add(sent[i]);
            if (!chain.Build(sent[0]) && failures++ == 0)
                first = $"{name}: {chain.ChainStatus[0].StatusInformation}";
        }
        Report($"X.509 system roots ({ZX.SystemRoots.Get().Count})", 2, failures, first);
    }

    // Damaged public keys: refused or read, never an exception.
    static void KeysDamaged(int iterations)
    {
        using var rsa = S.RSA.Create(2048);
        using var ec = S.ECDsa.Create(S.ECCurve.NamedCurves.nistP256);
        byte[][] keys = { rsa.ExportSubjectPublicKeyInfo(), ec.ExportSubjectPublicKeyInfo(), rsa.ExportRSAPublicKey() };
        int failures = 0;
        string first = "";
        for (int i = 0; i < iterations; i++)
        {
            byte[] damaged = Damage(keys[i % 3]);
            try
            {
                Z.RSA.Create().TryImportSubjectPublicKeyInfo(damaged, out _);
                Z.RSA.Create().TryImportRsaPublicKey(damaged, out _);
                Z.ECDsa.Create().TryImportSubjectPublicKeyInfo(damaged, out _);
            }
            catch (Exception e)
            {
                if (failures++ == 0)
                    first = $"{e.GetType().Name}: {e.Message}";
            }
        }
        Report("keys damaged", iterations, failures, first);
    }

    // DER: a tag and its contents, with the length in short or long form.
    static byte[] Der(byte tag, params byte[][] parts)
    {
        var body = new List<byte>();
        foreach (byte[] part in parts)
            body.AddRange(part);
        var der = new List<byte> { tag };
        if (body.Count < 0x80)
            der.Add((byte)body.Count);
        else
        {
            var length = new List<byte>();
            for (int n = body.Count; n > 0; n >>= 8)
                length.Insert(0, (byte)n);
            der.Add((byte)(0x80 | length.Count));
            der.AddRange(length);
        }
        der.AddRange(body);
        return der.ToArray();
    }

    // A certificate whose subject attribute type, or signature algorithm, is a
    // long OID ("0.1.1.1..."): reading Subject or SignatureAlgorithm must not
    // size a stack buffer by it. A server can send 32 KB of OID, past a fiber's
    // 256 KB stack; .NET's threads here take more than they're asked for, so
    // this OID is 1 MB, 8 MB of characters, past any thread's stack.
    static void X509LongOids()
    {
        int failures = 0;
        string first = "";
        void Fail(string what) { if (failures++ == 0) first = what; }

        byte[] longOid = new byte[1024 * 1024];
        Array.Fill(longOid, (byte)1);
        byte[] oid = Der(0x06, longOid);
        byte[] rsaSha256 = Der(0x30, Der(0x06, Convert.FromHexString("2a864886f70d01010b")), new byte[] { 5, 0 });
        byte[] longAlgorithm = Der(0x30, oid, new byte[] { 5, 0 });
        byte[] issuer = Der(0x30, Der(0x31, Der(0x30, Der(0x06, new byte[] { 0x55, 4, 3 }), Der(0x0C, new byte[] { (byte)'a' }))));
        byte[] longSubject = Der(0x30, Der(0x31, Der(0x30, oid, Der(0x0C, new byte[] { (byte)'x' }))));
        byte[] validity = Der(0x30, Der(0x17, System.Text.Encoding.ASCII.GetBytes("200101000000Z")),
            Der(0x17, System.Text.Encoding.ASCII.GetBytes("300101000000Z")));
        byte[] key = new SX.X509Certificate2(AllDer()[0]).PublicKey.ExportSubjectPublicKeyInfo();
        byte[] Certificate(byte[] algorithm, byte[] subject) => Der(0x30,
            Der(0x30, new byte[] { 0xA0, 3, 2, 1, 2 }, new byte[] { 2, 1, 1 }, algorithm, issuer, validity, subject, key),
            algorithm, new byte[] { 3, 2, 0, 0 });

        // .NET on macOS reads these through Apple's code, which gives an empty
        // Subject and refuses the algorithm, so the expected text is worked out
        // here: the OID's dotted form, 0.1 then .1 for each further byte.
        string dotted = "0.1" + new System.Text.StringBuilder().Insert(0, ".1", longOid.Length - 1).ToString();
        var cases = new (string Name, byte[] Der, string Expected, Func<ZX.X509Certificate2, string> Zero)[]
        {
            ("Subject", Certificate(rsaSha256, longSubject), "OID." + dotted + "=x", c => c.Subject),
            ("SignatureAlgorithm", Certificate(longAlgorithm, issuer), dotted, c => c.SignatureAlgorithm.Value),
        };
        foreach (var c in cases)
        {
            string expected = c.Expected;
            string actual = null;
            Exception error = null;
            var thread = new System.Threading.Thread(() =>
            {
                try { actual = c.Zero(new ZX.X509Certificate2(c.Der)); }
                catch (Exception e) { error = e; }
            }, 256 * 1024);
            thread.Start();
            thread.Join();
            if (error != null)
                Fail($"{c.Name}: {error.GetType().Name}: {error.Message}");
            else if (actual != expected)
                Fail($"{c.Name}: {actual?.Substring(0, Math.Min(40, actual.Length))}... ({actual?.Length} chars) where {expected.Length} were expected");
        }
        Report("X.509 1 MB OIDs", cases.Length, failures, first);
    }
}
