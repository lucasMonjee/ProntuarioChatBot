using Microsoft.AspNetCore.Identity;
using ProntuarioChatBot.Application.Abstractions;

namespace ProntuarioChatBot.Infrastructure.Services;

/// <summary>Adaptador da porta <see cref="Application.Abstractions.IPasswordHasher"/> sobre o PasswordHasher do ASP.NET Identity (PBKDF2).</summary>
public sealed class IdentityPasswordHasher : Application.Abstractions.IPasswordHasher
{
    private readonly PasswordHasher<AppUser> _inner = new();

    public string Hash(AppUser user, string password) => _inner.HashPassword(user, password);

    public PasswordVerification Verify(AppUser user, string hash, string password) =>
        _inner.VerifyHashedPassword(user, hash, password) switch
        {
            PasswordVerificationResult.Success => PasswordVerification.Success,
            PasswordVerificationResult.SuccessRehashNeeded => PasswordVerification.SuccessRehashNeeded,
            _ => PasswordVerification.Failed,
        };
}
