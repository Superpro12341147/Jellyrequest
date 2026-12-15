using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Jellyfin.Plugin.AccountRequests.Storage;

/// <summary>
/// Small AES-GCM helper so pending passwords are not stored as readable JSON.
/// The key lives next to the data file with 0600 permissions.
/// </summary>
public static class SecretBox
{
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private static readonly object Sync = new();
    private static byte[]? _key;

    /// <summary>Loads or creates the encryption key inside the plugin data folder.</summary>
    public static void Initialize(string dataFolder)
    {
        lock (Sync)
        {
            if (_key is not null)
            {
                return;
            }

            Directory.CreateDirectory(dataFolder);
            var keyPath = Path.Combine(dataFolder, "secret.key");
            if (File.Exists(keyPath))
            {
                var existing = File.ReadAllBytes(keyPath);
                if (existing.Length == 32)
                {
                    _key = existing;
                    return;
                }
            }

            _key = RandomNumberGenerator.GetBytes(32);
            File.WriteAllBytes(keyPath, _key);
            RestrictPermissions(keyPath);
        }
    }

    /// <summary>Encrypts a string to a base64 nonce|tag|ciphertext blob.</summary>
    public static string Protect(string plaintext)
    {
        var key = _key ?? throw new InvalidOperationException("SecretBox is not initialized.");
        var plain = Encoding.UTF8.GetBytes(plaintext);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var cipher = new byte[plain.Length];
        var tag = new byte[TagSize];

        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, plain, cipher, tag);

        var blob = new byte[NonceSize + TagSize + cipher.Length];
        Buffer.BlockCopy(nonce, 0, blob, 0, NonceSize);
        Buffer.BlockCopy(tag, 0, blob, NonceSize, TagSize);
        Buffer.BlockCopy(cipher, 0, blob, NonceSize + TagSize, cipher.Length);
        return Convert.ToBase64String(blob);
    }

    /// <summary>Decrypts a blob produced by <see cref="Protect"/>. Returns null on failure.</summary>
    public static string? TryUnprotect(string? blob)
    {
        if (string.IsNullOrWhiteSpace(blob))
        {
            return null;
        }

        try
        {
            var key = _key ?? throw new InvalidOperationException("SecretBox is not initialized.");
            var bytes = Convert.FromBase64String(blob);
            if (bytes.Length < NonceSize + TagSize)
            {
                return null;
            }

            var nonce = new ReadOnlySpan<byte>(bytes, 0, NonceSize);
            var tag = new ReadOnlySpan<byte>(bytes, NonceSize, TagSize);
            var cipher = new ReadOnlySpan<byte>(bytes, NonceSize + TagSize, bytes.Length - NonceSize - TagSize);
            var plain = new byte[cipher.Length];

            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(nonce, cipher, tag, plain);
            return Encoding.UTF8.GetString(plain);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Makes a file owner-read/write only where the platform supports it.</summary>
    public static void RestrictPermissions(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch
        {
            // Best effort only.
        }
    }
}
