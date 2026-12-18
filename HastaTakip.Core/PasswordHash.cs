using System.Globalization;
using System.Security.Cryptography;

namespace HastaTakip.Core;

/// <summary>Şifrenin kendisi saklanmaz; tuzlanmış PBKDF2 özeti saklanır. Biçim: tur.tuz.özet</summary>
public static class PasswordHash
{
    private const int Iterations = 210_000;
    public const int MinLength = 8;

    public static string Create(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        return string.Join('.', Iterations.ToString(CultureInfo.InvariantCulture), Convert.ToBase64String(salt),
            Convert.ToBase64String(Derive(password, salt, Iterations)));
    }

    public static bool Verify(string password, string stored)
    {
        var parts = stored.Split('.');
        if (parts.Length != 3 || !int.TryParse(parts[0], CultureInfo.InvariantCulture, out var iterations)) return false;
        return CryptographicOperations.FixedTimeEquals(
            Derive(password, Convert.FromBase64String(parts[1]), iterations), Convert.FromBase64String(parts[2]));
    }

    private static byte[] Derive(string password, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA512, 32);
}
