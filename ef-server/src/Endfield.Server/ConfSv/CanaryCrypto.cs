using System.Security.Cryptography;
using System.Text;

namespace Endfield.Server.ConfSv;

/// <summary>
/// AES-128-CBC (PKCS7) with 16-byte random IV prepended and Base64 encoded,
/// matching the /api/remote_config/v2/canary wire contract for CN (appId=3) and Global (appId=1003).
/// </summary>
public static class CanaryCrypto
{
    public static readonly byte[] GlobalConfigKey =
    [
        0x71, 0x99, 0xBC, 0xE9, 0x47, 0xC3, 0xA7, 0xF9,
        0x20, 0x27, 0x76, 0xA0, 0x2B, 0x1F, 0x87, 0x64
    ];

    public static readonly byte[] CnConfigKey =
    [
        0x5A, 0x0C, 0x6E, 0x82, 0x5E, 0x6A, 0x56, 0x2A,
        0xF1, 0xEE, 0xBD, 0xE4, 0x9B, 0xA9, 0xD7, 0xB4
    ];

    public static bool TryGetKeyForAppId(string? appId, out byte[] key) =>
        TryGetKeyForAppId(appId, null, out key);

    public static bool TryGetKeyForAppId(
        string? appId,
        IReadOnlyDictionary<string, string>? keyOverrides,
        out byte[] key)
    {
        if (!string.IsNullOrEmpty(appId) &&
            keyOverrides is not null &&
            keyOverrides.TryGetValue(appId, out var hexOverride))
        {
            var trimmed = hexOverride?.Trim();
            if (!string.IsNullOrEmpty(trimmed) && trimmed.Length == 32)
            {
                try
                {
                    var parsed = Convert.FromHexString(trimmed);
                    if (parsed.Length == 16)
                    {
                        key = parsed;
                        return true;
                    }
                }
                catch (FormatException)
                {
                    // Fall back to built-in key if override hex is malformed.
                }
            }
        }

        switch (appId)
        {
            case "3":
                key = CnConfigKey;
                return true;
            case "1003":
                key = GlobalConfigKey;
                return true;
            default:
                key = Array.Empty<byte>();
                return false;
        }
    }

    public static byte[]? GetKeyForAppId(
        string? appId,
        IReadOnlyDictionary<string, string>? keyOverrides = null) =>
        TryGetKeyForAppId(appId, keyOverrides, out var key) ? key : null;

    public static string EncryptToBase64(
        string plaintextUtf8,
        string? appId,
        IReadOnlyDictionary<string, string>? keyOverrides = null)
    {
        if (!TryGetKeyForAppId(appId, keyOverrides, out var key))
            throw new ArgumentException($"Unsupported canary appId '{appId}'.", nameof(appId));

        return EncryptToBase64(plaintextUtf8, key);
    }

    public static string Encrypt(
        string plaintext,
        string? appId,
        IReadOnlyDictionary<string, string>? keyOverrides = null) =>
        EncryptToBase64(plaintext, appId, keyOverrides);

    public static string EncryptToBase64(string plaintextUtf8, ReadOnlySpan<byte> key)
    {
        var plaintext = Encoding.UTF8.GetBytes(plaintextUtf8);
        Span<byte> iv = stackalloc byte[16];
        RandomNumberGenerator.Fill(iv);

        using var aes = Aes.Create();
        aes.Key = key.ToArray();
        aes.IV = iv.ToArray();
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;

        var ciphertext = aes.EncryptCbc(plaintext, iv, PaddingMode.PKCS7);
        var combined = new byte[16 + ciphertext.Length];
        iv.CopyTo(combined);
        ciphertext.CopyTo(combined.AsSpan(16));
        return Convert.ToBase64String(combined);
    }

    public static string DecryptFromBase64(string base64Payload, ReadOnlySpan<byte> key)
    {
        var raw = Convert.FromBase64String(base64Payload.Trim());
        if (raw.Length < 32)
            throw new CryptographicException("Canary payload too short.");

        var iv = raw.AsSpan(0, 16);
        var ciphertext = raw.AsSpan(16);

        using var aes = Aes.Create();
        aes.Key = key.ToArray();
        var plaintext = aes.DecryptCbc(ciphertext, iv, PaddingMode.PKCS7);
        return Encoding.UTF8.GetString(plaintext);
    }
}
