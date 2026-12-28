using System.Security.Cryptography;
using System.Text;

namespace ProntuarioChatBot.Application.Security;

/// <summary>Tokens de uso único enviados em links: o valor vai só no link; no banco fica apenas o hash.</summary>
public static class SecretToken
{
    /// <summary>256 bits aleatórios em base64url (43 caracteres).</summary>
    public static string New() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
        .Replace('+', '-').Replace('/', '_').TrimEnd('=');

    public static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
}
