using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

static class Program
{
    // docs:check
    static bool CheckMessage(byte[] key, byte[] message, byte[] sent)
    {
        using var scope = Temporary.Open();
        byte[] expected = HMACSHA256.HashData(key, message);
        return CryptographicOperations.FixedTimeEquals(sent, expected);
    }
    // docs:end

    // docs:id
    static void PrintRequestId()
    {
        using var scope = Temporary.Open();
        byte[] id = RandomNumberGenerator.GetBytes(16);
        Console.WriteLine(Convert.ToHexString(id));
    }
    // docs:end

    // docs:message
    static void ShowMessage(byte[] key, byte[] plaintext)
    {
        using var scope = Temporary.Open();
        byte[] nonce = RandomNumberGenerator.GetBytes(12);
        byte[] ciphertext = new byte[plaintext.Length];
        byte[] tag = new byte[16];
        using var cipher = new ChaCha20Poly1305(key);
        cipher.Encrypt(nonce, plaintext, ciphertext, tag);

        byte[] back = new byte[ciphertext.Length];
        cipher.Decrypt(nonce, ciphertext, tag, back);
        Console.WriteLine(Encoding.UTF8.GetString(back));
    }
    // docs:end

    // docs:verify
    static bool VerifyFile(string path, string signaturePath, string keyPath)
    {
        using var scope = Temporary.Open();
        byte[] data = File.ReadAllBytes(path);
        byte[] signature = File.ReadAllBytes(signaturePath);
        byte[] publicKey = File.ReadAllBytes(keyPath);
        using RSA rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(publicKey, out _);
        return rsa.VerifyData(data, signature,
            HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    }
    // docs:end

#if REJECT
    static byte[] BadMac(byte[] key, byte[] data)
    {
        using var scope = Temporary.Open();
        return HMACSHA256.HashData(key, data);
    }

    static byte[] BadRandom()
    {
        using var scope = Temporary.Open();
        return RandomNumberGenerator.GetBytes(16);
    }

    static string BadHex(byte[] data)
    {
        using var scope = Temporary.Open();
        return Convert.ToHexString(data);
    }

    static byte[] BadFile(string path)
    {
        using var scope = Temporary.Open();
        return File.ReadAllBytes(path);
    }

    static RSA BadRsa()
    {
        using var scope = Temporary.Open();
        return RSA.Create();
    }

    static ChaCha20Poly1305 BadCipher(byte[] key)
    {
        using var scope = Temporary.Open();
        return new ChaCha20Poly1305(key);
    }

    static void BadImport(RSA rsa, byte[] publicKey)
    {
        using var scope = Temporary.Open();
        rsa.ImportSubjectPublicKeyInfo(publicKey, out _);
    }

    static void BadOuter(ChaCha20Poly1305 cipher, byte[] nonce, byte[] data)
    {
        using var scope = Temporary.Open();
        cipher.Encrypt(nonce, data, new byte[data.Length], new byte[16]);
    }
#endif

    static void Main()
    {
        byte[] key = RandomNumberGenerator.GetBytes(32);
        byte[] message = "pay 10 to Ada"u8.ToArray();
        byte[] changed = "pay 90 to Ada"u8.ToArray();
        byte[] sent = HMACSHA256.HashData(key, message);
        byte[] text = "meet at noon"u8.ToArray();
        long before = 0;
        for (int i = 0; i <= 16; i++)
        {
            if (!CheckMessage(key, message, sent) || CheckMessage(key, changed, sent))
                throw new Exception("unexpected HMAC result");
            PrintRequestId();
            ShowMessage(key, text);
            if (!VerifyFile("data.txt", "data.sig", "public.der") ||
                VerifyFile("changed.txt", "data.sig", "public.der"))
                throw new Exception("unexpected signature result");
            if (i == 0) before = GC.GetTotalAllocatedBytes();
        }
        if (GC.GetTotalAllocatedBytes() != before) throw new Exception("heap grew");
    }
}
