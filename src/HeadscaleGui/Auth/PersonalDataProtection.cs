using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;

namespace HeadscaleGui.Auth;

/// <summary>
/// Encrypts what Identity keeps in <c>AspNetUserTokens</c> (the TOTP secret and the recovery codes) with AES-256-GCM.
/// The key lives in a root-only file outside the database, so a stolen database dump does not reveal the second factor.
/// </summary>
public sealed class AesGcmLookupProtector(ILookupProtectorKeyRing keyRing) : ILookupProtector
{
    private const int NonceSize = 12;
    private const int TagSize = 16;

    public string Protect(string keyId, string? data)
    {
        if (data is null)
        {
            return "";
        }
        var plain = System.Text.Encoding.UTF8.GetBytes(data);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var cipher = new byte[plain.Length];
        var tag = new byte[TagSize];
        using var aes = new AesGcm(Key(keyId), TagSize);
        aes.Encrypt(nonce, plain, cipher, tag, System.Text.Encoding.UTF8.GetBytes(keyId));
        return Convert.ToBase64String([.. nonce, .. cipher, .. tag]);
    }

    public string? Unprotect(string keyId, string? data)
    {
        if (string.IsNullOrEmpty(data))
        {
            return data;
        }
        var all = Convert.FromBase64String(data);
        var nonce = all[..NonceSize];
        var cipher = all[NonceSize..^TagSize];
        var tag = all[^TagSize..];
        var plain = new byte[cipher.Length];
        using var aes = new AesGcm(Key(keyId), TagSize);
        aes.Decrypt(nonce, cipher, tag, plain, System.Text.Encoding.UTF8.GetBytes(keyId));
        return System.Text.Encoding.UTF8.GetString(plain);
    }

    private byte[] Key(string keyId) => Convert.FromBase64String(keyRing[keyId]);
}

public sealed class ProtectionKeyRing(IConfiguration settings) : ILookupProtectorKeyRing
{
    private const string Id = "k1";
    private readonly Lazy<string> key = new(() => Load(settings));

    public string this[string keyId] => keyId == Id ? key.Value : throw new CryptographicException("Chave de proteção desconhecida.");

    public string CurrentKeyId => Id;

    public IEnumerable<string> GetAllKeyIds() => [Id];

    /// <summary>Panel:ProtectionKeyFile holds 32 random bytes in base64. Without it the panel refuses to store second factors in clear text.</summary>
    private static string Load(IConfiguration settings)
    {
        var path = settings["Panel:ProtectionKeyFile"];
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            throw new InvalidOperationException("Arquivo da chave de proteção ausente (Panel:ProtectionKeyFile).");
        }
        var value = File.ReadAllText(path).Trim();
        if (Convert.FromBase64String(value).Length != 32)
        {
            throw new InvalidOperationException("A chave de proteção deve ter 32 bytes em base64.");
        }
        return value;
    }
}
