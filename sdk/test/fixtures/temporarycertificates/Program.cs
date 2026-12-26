#nullable enable
using System;
using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

static class Program
{
    // docs:read
    static bool CanRead(byte[] data)
    {
        using var scope = Temporary.Open();
        return TryRead(data) == null;
    }

    static Exception? TryRead(byte[] data) => Catch.Run(() =>
    {
        using var certificate = new X509Certificate2(data);
    });
    // docs:end

    // docs:check
    static bool IsTrusted(string pem, string issuerPem, string host)
    {
        using var scope = Temporary.Open();
        return Check(pem, issuerPem, host);
    }

    static bool Check(string pem, string issuerPem, string host)
    {
        bool trusted = false;
        Exception? error = Catch.Run(() =>
        {
            using var leaf = X509Certificate2.CreateFromPem(pem);
            using var issuer = X509Certificate2.CreateFromPem(issuerPem);
            using var chain = new X509Chain();
            chain.ChainPolicy.ExtraStore.Add(issuer);
            // Check the server authentication purpose.
            chain.ChainPolicy.ApplicationPolicy.Add(
                new Oid("1.3.6.1.5.5.7.3.1"));
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            trusted = chain.Build(leaf) && leaf.MatchesHostname(host);
        });
        return error == null && trusted;
    }
    // docs:end

#if REJECT
    static X509Certificate2 BadCertificate(string pem)
    {
        using var scope = Temporary.Open();
        return X509Certificate2.CreateFromPem(pem);
    }

    static X509Certificate2Collection BadStore()
    {
        using var scope = Temporary.Open();
        using var chain = new X509Chain();
        return chain.ChainPolicy.ExtraStore;
    }

    static void BadIssuer(X509Certificate2Collection store, string pem)
    {
        using var scope = Temporary.Open();
        store.Add(X509Certificate2.CreateFromPem(pem));
    }

    static void BadPurpose(OidCollection purposes)
    {
        using var scope = Temporary.Open();
        purposes.Add(new Oid("1.3.6.1.5.5.7.3.1"));
    }

    static void BadPolicy(X509ChainPolicy policy)
    {
        using var scope = Temporary.Open();
        using var chain = new X509Chain();
        chain.ChainPolicy = policy;
    }

    static Exception? BadError(byte[] data)
    {
        using var scope = Temporary.Open();
        return TryRead(data);
    }
#endif

    static void Main()
    {
        var leaf = File.ReadAllText("server.pem");
        var issuer = File.ReadAllText("root.pem");
        var der = File.ReadAllBytes("server.der");
        byte[] garbage = { 0x30, 0x82, 0x01, 0x00, 0x02, 0x01 };
        long before = 0;
        for (int i = 0; i <= 16; i++)
        {
            if (!CanRead(der) || CanRead(garbage) ||
                !IsTrusted(leaf, issuer, "127.0.0.1") ||
                IsTrusted(leaf, issuer, "wrong.invalid") ||
                IsTrusted("bad", issuer, "127.0.0.1") ||
                IsTrusted(leaf, "bad", "127.0.0.1"))
                throw new Exception("unexpected certificate result");
            if (i == 0) before = GC.GetTotalAllocatedBytes();
        }
        if (GC.GetTotalAllocatedBytes() != before) throw new Exception("heap grew");
    }
}
