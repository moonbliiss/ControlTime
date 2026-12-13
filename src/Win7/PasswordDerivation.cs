using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace ControlTime;

// The Windows 7 CNG provider can perform all PBKDF2 rounds in native code.
internal static class PasswordDerivation
{
    public static byte[] Derive(string value, byte[] salt, int iterations, int length)
    {
        const int hmac = 8;
        int result = BCryptOpenAlgorithmProvider(out var provider, "SHA256", null, hmac);
        if (result != 0)
            throw new CryptographicException(result);
        var password = Encoding.UTF8.GetBytes(value);
        try
        {
            var hash = new byte[length];
            result = BCryptDeriveKeyPBKDF2(provider, password, password.Length, salt, salt.Length,
                iterations, hash, hash.Length, 0);
            if (result != 0)
                throw new CryptographicException(result);
            return hash;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(password);
            BCryptCloseAlgorithmProvider(provider, 0);
        }
    }

    [DllImport("bcrypt.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int BCryptOpenAlgorithmProvider(out IntPtr handle, string algorithm,
        string? implementation, int flags);

    [DllImport("bcrypt.dll", ExactSpelling = true)]
    private static extern int BCryptDeriveKeyPBKDF2(IntPtr handle, byte[] password, int passwordSize,
        byte[] salt, int saltSize, long iterations, [Out] byte[] key, int keySize, int flags);

    [DllImport("bcrypt.dll", ExactSpelling = true)]
    private static extern int BCryptCloseAlgorithmProvider(IntPtr handle, int flags);
}
