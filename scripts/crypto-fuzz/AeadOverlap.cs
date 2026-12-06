using System;
using S = System.Security.Cryptography;
using Z = ZeroTest;

static partial class Program
{
    static void AeadOverlapAndDisposal()
    {
        int checks = 0, failures = 0;
        string first = "";
        foreach (bool aes in new[] { true, false })
        {
            byte[] key = Bytes(32), nonce = Bytes(12);
            foreach (int length in new[] { 0, 1, 15, 16, 63, 64, 65, 129 })
            foreach (int shift in new[] { -65, -1, 0, 1, 65 })
            foreach (bool aadOverlaps in new[] { false, true })
            {
                byte[] buffer = Bytes(400);
                int inputAt = 130, outputAt = inputAt + shift;
                var input = buffer.AsSpan(inputAt, length);
                var output = buffer.AsSpan(outputAt, length);
                ReadOnlySpan<byte> aad = aadOverlaps
                    ? buffer.AsSpan(outputAt, Math.Min(length, 37))
                    : buffer.AsSpan(300, 37);
                byte[] plaintext = input.ToArray(), aadCopy = aad.ToArray();
                byte[] expected = new byte[length], tag = new byte[16], expectedTag = new byte[16];
                if (aes)
                {
                    using var reference = new S.AesGcm(key, 16);
                    reference.Encrypt(nonce, plaintext, expected, expectedTag, aadCopy);
                    using var actual = new Z.AesGcm(key, 16);
                    actual.Encrypt(nonce, input, output, tag, aad);
                }
                else
                {
                    using var reference = new S.ChaCha20Poly1305(key);
                    reference.Encrypt(nonce, plaintext, expected, expectedTag, aadCopy);
                    using var actual = new Z.ChaCha20Poly1305(key);
                    actual.Encrypt(nonce, input, output, tag, aad);
                }
                CheckAead(output.SequenceEqual(expected) && tag.AsSpan().SequenceEqual(expectedTag),
                    $"{aes} encrypt length {length}, shift {shift}, aad overlap {aadOverlaps}",
                    ref checks, ref failures, ref first);

                expected.CopyTo(input);
                aadCopy = aad.ToArray();
                // Ciphertext does not depend on AAD; recompute the tag for the
                // AAD as it stands before decrypting into the overlapping buffer.
                if (aes)
                {
                    using var reference = new S.AesGcm(key, 16);
                    reference.Encrypt(nonce, plaintext, expected, expectedTag, aadCopy);
                    using var actual = new Z.AesGcm(key, 16);
                    actual.Decrypt(nonce, input, expectedTag, output, aad);
                }
                else
                {
                    using var reference = new S.ChaCha20Poly1305(key);
                    reference.Encrypt(nonce, plaintext, expected, expectedTag, aadCopy);
                    using var actual = new Z.ChaCha20Poly1305(key);
                    actual.Decrypt(nonce, input, expectedTag, output, aad);
                }
                CheckAead(output.SequenceEqual(plaintext),
                    $"{aes} decrypt length {length}, shift {shift}, aad overlap {aadOverlaps}",
                    ref checks, ref failures, ref first);

                expected.CopyTo(input);
                expectedTag[0] ^= 1;
                bool opened;
                if (aes)
                {
                    using var actual = new Z.AesGcm(key, 16);
                    opened = actual.TryDecrypt(nonce, input, expectedTag, output, aad);
                }
                else
                {
                    using var actual = new Z.ChaCha20Poly1305(key);
                    opened = actual.TryDecrypt(nonce, input, expectedTag, output, aad);
                }
                bool zero = true;
                foreach (byte value in output)
                    zero &= value == 0;
                CheckAead(!opened && zero,
                    $"{aes} bad tag length {length}, shift {shift}, aad overlap {aadOverlaps}",
                    ref checks, ref failures, ref first);
            }

            // A nonce inside the destination must survive all counter blocks.
            byte[] nonceBuffer = Bytes(150), plain = Bytes(129), cipher = new byte[129], tag2 = new byte[16];
            byte[] nonceCopy = nonceBuffer.AsSpan(30, 12).ToArray();
            if (aes)
            {
                using var reference = new S.AesGcm(key, 16);
                reference.Encrypt(nonceCopy, plain, cipher, tag2);
                using var actual = new Z.AesGcm(key, 16);
                byte[] actualTag = new byte[16];
                actual.Encrypt(nonceBuffer.AsSpan(30, 12), plain, nonceBuffer.AsSpan(0, 129), actualTag);
                CheckAead(nonceBuffer.AsSpan(0, 129).SequenceEqual(cipher) && actualTag.AsSpan().SequenceEqual(tag2),
                    "AES nonce overlap", ref checks, ref failures, ref first);
            }
            else
            {
                using var reference = new S.ChaCha20Poly1305(key);
                reference.Encrypt(nonceCopy, plain, cipher, tag2);
                using var actual = new Z.ChaCha20Poly1305(key);
                byte[] actualTag = new byte[16];
                actual.Encrypt(nonceBuffer.AsSpan(30, 12), plain, nonceBuffer.AsSpan(0, 129), actualTag);
                CheckAead(nonceBuffer.AsSpan(0, 129).SequenceEqual(cipher) && actualTag.AsSpan().SequenceEqual(tag2),
                    "ChaCha nonce overlap", ref checks, ref failures, ref first);
            }

            CheckDisposed(aes, key, nonce, ref checks, ref failures, ref first);
            CheckRekey(aes, key, nonce, ref checks, ref failures, ref first);
        }
        Report("AEAD overlap/disposal", checks, failures, first);
    }

    static void CheckRekey(bool aes, byte[] key, byte[] nonce,
                           ref int checks, ref int failures, ref string first)
    {
        byte[] plain = Bytes(100), aad = Bytes(21), cipher = new byte[100], tag = new byte[16];
        byte[] expected = new byte[100], expectedTag = new byte[16];
        if (aes)
        {
            var actual = new Z.AesGcm(key, 16);
            foreach (int size in new[] { 16, 24, 32, 16 })
            {
                byte[] next = Bytes(size);
                actual.Rekey(next);
                using var reference = new S.AesGcm(next, 16);
                reference.Encrypt(nonce, plain, expected, expectedTag, aad);
                actual.Encrypt(nonce, plain, cipher, tag, aad);
                CheckAead(cipher.AsSpan().SequenceEqual(expected) && tag.AsSpan().SequenceEqual(expectedTag),
                    $"AES rekey {size}", ref checks, ref failures, ref first);
            }
            CheckAead(ThrowsCrypto(() => actual.Rekey(new byte[15])),
                "AES invalid rekey", ref checks, ref failures, ref first);
            actual.Encrypt(nonce, plain, cipher, tag, aad);
            CheckAead(cipher.AsSpan().SequenceEqual(expected) && tag.AsSpan().SequenceEqual(expectedTag),
                "AES key preserved after invalid rekey", ref checks, ref failures, ref first);
            actual.Dispose();
            CheckAead(ThrowsDisposed(() => actual.Rekey(key)),
                "AES disposed rekey", ref checks, ref failures, ref first);
        }
        else
        {
            var actual = new Z.ChaCha20Poly1305(key);
            for (int i = 0; i < 4; i++)
            {
                byte[] next = Bytes(32);
                actual.Rekey(next);
                using var reference = new S.ChaCha20Poly1305(next);
                reference.Encrypt(nonce, plain, expected, expectedTag, aad);
                actual.Encrypt(nonce, plain, cipher, tag, aad);
                CheckAead(cipher.AsSpan().SequenceEqual(expected) && tag.AsSpan().SequenceEqual(expectedTag),
                    "ChaCha rekey", ref checks, ref failures, ref first);
            }
            CheckAead(ThrowsCrypto(() => actual.Rekey(new byte[31])),
                "ChaCha invalid rekey", ref checks, ref failures, ref first);
            actual.Encrypt(nonce, plain, cipher, tag, aad);
            CheckAead(cipher.AsSpan().SequenceEqual(expected) && tag.AsSpan().SequenceEqual(expectedTag),
                "ChaCha key preserved after invalid rekey", ref checks, ref failures, ref first);
            actual.Dispose();
            CheckAead(ThrowsDisposed(() => actual.Rekey(key)),
                "ChaCha disposed rekey", ref checks, ref failures, ref first);
        }
    }

    static void CheckAead(bool ok, string description, ref int checks, ref int failures, ref string first)
    {
        checks++;
        if (!ok && failures++ == 0)
            first = description;
    }

    static void CheckDisposed(bool aes, byte[] key, byte[] nonce,
                              ref int checks, ref int failures, ref string first)
    {
        byte[] data = Bytes(64), output = Bytes(64), before = output.AsSpan().ToArray(), tag = Bytes(16);
        if (aes)
        {
            var cipher = new Z.AesGcm(key, 16);
            cipher.Dispose();
            cipher.Dispose();
            CheckAead(ThrowsDisposed(() => cipher.Encrypt(nonce, data, output, tag))
                      && output.AsSpan().SequenceEqual(before), "AES disposed encrypt", ref checks, ref failures, ref first);
            CheckAead(ThrowsDisposed(() => cipher.Decrypt(nonce, data, tag, output))
                      && output.AsSpan().SequenceEqual(before), "AES disposed decrypt", ref checks, ref failures, ref first);
            CheckAead(ThrowsDisposed(() => cipher.TryDecrypt(nonce, data, tag, output, default)),
                      "AES disposed TryDecrypt", ref checks, ref failures, ref first);
            CheckAead(ThrowsArgument(() => cipher.Encrypt(new byte[1], data, output, tag)),
                      "AES argument before disposal", ref checks, ref failures, ref first);
        }
        else
        {
            var cipher = new Z.ChaCha20Poly1305(key);
            cipher.Dispose();
            cipher.Dispose();
            CheckAead(ThrowsDisposed(() => cipher.Encrypt(nonce, data, output, tag))
                      && output.AsSpan().SequenceEqual(before), "ChaCha disposed encrypt", ref checks, ref failures, ref first);
            CheckAead(ThrowsDisposed(() => cipher.Decrypt(nonce, data, tag, output))
                      && output.AsSpan().SequenceEqual(before), "ChaCha disposed decrypt", ref checks, ref failures, ref first);
            CheckAead(ThrowsDisposed(() => cipher.TryDecrypt(nonce, data, tag, output, default)),
                      "ChaCha disposed TryDecrypt", ref checks, ref failures, ref first);
            CheckAead(ThrowsArgument(() => cipher.Encrypt(new byte[1], data, output, tag)),
                      "ChaCha argument before disposal", ref checks, ref failures, ref first);
        }
    }

    static bool ThrowsDisposed(Action action)
    {
        try { action(); return false; }
        catch (ObjectDisposedException) { return true; }
    }

    static bool ThrowsArgument(Action action)
    {
        try { action(); return false; }
        catch (ArgumentException) { return true; }
    }

    static bool ThrowsCrypto(Action action)
    {
        try { action(); return false; }
        catch (S.CryptographicException) { return true; }
    }
}
