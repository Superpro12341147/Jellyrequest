using System.Security.Cryptography;

namespace Jellyfin.Plugin.AccountRequests.Storage;

/// <summary>Generates readable temporary passwords for administrator-initiated resets.</summary>
internal static class TemporaryPassword
{
    // No 0/O, 1/l/I so the password can be read out over the phone.
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789";

    public static string Create(int length = 14)
    {
        var chars = new char[length];
        for (var i = 0; i < length; i++)
        {
            chars[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        }

        return new string(chars);
    }
}
