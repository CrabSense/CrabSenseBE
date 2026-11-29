using System.Security.Cryptography;

namespace CrabSenseBE.Infrastructure.Services;

// Versioned authenticated envelope. Limit memory use; larger archives require a streaming format.
internal static class BackupOffsiteEncryption
{
    internal const int MaxBytes = 32 * 1024 * 1024;
    private static ReadOnlySpan<byte> Magic => "CSBACK01"u8;
    internal static byte[] Encrypt(byte[] plaintext, byte[] key)
    {
        if (key.Length != 32 || plaintext.Length is 0 or > MaxBytes)
            throw new CryptographicException("Invalid backup encryption input.");
        var output = new byte[36 + plaintext.Length];
        Magic.CopyTo(output);
        RandomNumberGenerator.Fill(output.AsSpan(8, 12));
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(output.AsSpan(8, 12), plaintext, output.AsSpan(36), output.AsSpan(20, 16), Magic);
        return output;
    }

    internal static byte[] Decrypt(byte[] envelope, byte[] key)
    {
        if (key.Length != 32 || envelope.Length <= 36 || envelope.Length > MaxBytes + 36 ||
            !envelope.AsSpan(0, 8).SequenceEqual(Magic))
            throw new CryptographicException("Invalid backup envelope.");
        var plaintext = new byte[envelope.Length - 36];
        try
        {
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(envelope.AsSpan(8, 12), envelope.AsSpan(36), envelope.AsSpan(20, 16), plaintext, Magic);
            return plaintext;
        }
        catch
        {
            CryptographicOperations.ZeroMemory(plaintext);
            throw;
        }
    }
}
