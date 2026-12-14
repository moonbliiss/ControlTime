using System.Security.Cryptography;

namespace ControlTime;

public sealed record ParentPassword(byte[] Salt, byte[] Hash)
{
    private const int Iterations = 600_000;
    private const int HashLength = 32;

    public const int MinimumLength = 4;
    public const int MaximumLength = 128;
    public static bool ValidLength(string? value) => value is { Length: >= MinimumLength and <= MaximumLength };

    public static ParentPassword Create(string value)
    {
        if (!ValidLength(value))
            throw new ArgumentException($"Пароль должен содержать от {MinimumLength} до {MaximumLength} символов.");

#if NETFRAMEWORK
        byte[] salt = new byte[16];
        using (var random = RandomNumberGenerator.Create())
            random.GetBytes(salt);
#else
        byte[] salt = RandomNumberGenerator.GetBytes(16);
#endif
        return new ParentPassword(salt, Derive(value, salt));
    }

    public bool Matches(string? value)
    {
        if (value is null || !ValidLength(value))
            return false;

        byte[] candidate = Derive(value, Salt);
        try
        {
            return CryptographicOperations.FixedTimeEquals(Hash, candidate);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(candidate);
        }
    }

    private static byte[] Derive(string value, byte[] salt) =>
#if NETFRAMEWORK
        PasswordDerivation.Derive(value, salt, Iterations, HashLength);
#else
        Rfc2898DeriveBytes.Pbkdf2(value, salt, Iterations, HashAlgorithmName.SHA256, HashLength);
#endif
}

public sealed record Attempts(int Count, DateTimeOffset RetryAt)
{
    public static Attempts Empty { get; } = new(0, DateTimeOffset.MinValue);

    public Attempts Failed(DateTimeOffset now)
    {
        int failures = Math.Min(Count + 1, 5);
        return new Attempts(failures, now.AddSeconds(1 << failures));
    }
}
