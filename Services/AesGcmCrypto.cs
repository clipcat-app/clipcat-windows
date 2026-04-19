using System.Security.Cryptography;

namespace Clipcat.Services;

public static class AesGcmCrypto
{
    public const int KeySizeBytes = 32;
    public const int NonceSizeBytes = 12;
    private const int TagSizeBytes = 16;

    public static byte[] GenerateKey()
    {
        var key = new byte[KeySizeBytes];
        RandomNumberGenerator.Fill(key);
        return key;
    }

    public static byte[] Encrypt(byte[] plainBytes, byte[] key, out byte[] nonce)
    {
        nonce = new byte[NonceSizeBytes];
        RandomNumberGenerator.Fill(nonce);

        var cipher = new byte[plainBytes.Length];
        var tag = new byte[TagSizeBytes];

        using var aes = new AesGcm(key, TagSizeBytes);
        aes.Encrypt(nonce, plainBytes, cipher, tag);

        var output = new byte[cipher.Length + tag.Length];
        Buffer.BlockCopy(cipher, 0, output, 0, cipher.Length);
        Buffer.BlockCopy(tag, 0, output, cipher.Length, tag.Length);
        return output;
    }

    public static byte[] Decrypt(byte[] encryptedWithTag, byte[] nonce, byte[] key)
    {
        if (encryptedWithTag.Length < TagSizeBytes)
        {
            throw new CryptographicException("Encrypted payload is too short.");
        }

        var cipherLength = encryptedWithTag.Length - TagSizeBytes;
        var cipher = new byte[cipherLength];
        var tag = new byte[TagSizeBytes];
        var plain = new byte[cipherLength];

        Buffer.BlockCopy(encryptedWithTag, 0, cipher, 0, cipher.Length);
        Buffer.BlockCopy(encryptedWithTag, cipher.Length, tag, 0, tag.Length);

        using var aes = new AesGcm(key, TagSizeBytes);
        aes.Decrypt(nonce, cipher, tag, plain);
        return plain;
    }
}
