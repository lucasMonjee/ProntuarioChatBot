using System.Security.Cryptography;
using System.Text;

namespace ProntuarioChatBot.Application.Services;

public enum LoginStatus { Success, InvalidCredentials, LockedOut, Inactive }

public sealed record LoginResult(LoginStatus Status, AppUser? User = null);

public sealed class AuthService(
    IUserRepository users,
    IPasswordResetTokenRepository tokens,
    IPasswordHasher hasher,
    IUnitOfWork uow,
    TimeProvider time,
    IEmailSender email,
    IRuntimeSettings settings,
    IActivityLogger activity)
{
    private static readonly TimeSpan ResetLifetime = TimeSpan.FromHours(1);
    private static readonly AppUser DummyUser = new();
    private static string? _dummyHash;

    public async Task<LoginResult> LoginAsync(string? emailInput, string? password, CancellationToken ct = default)
    {
        var normalized = EmailAddress.Normalize(emailInput);
        var user = normalized is null ? null : await users.FindByEmailAsync(normalized, ct);

        if (user?.PasswordHash is null)
        {
            // Gasta o mesmo tempo de uma verificação real (evita enumerar e-mails pelo tempo de resposta).
            _dummyHash ??= hasher.Hash(DummyUser, Guid.NewGuid().ToString("N"));
            hasher.Verify(DummyUser, _dummyHash, password ?? "");
            return new LoginResult(LoginStatus.InvalidCredentials);
        }

        var now = time.GetUtcNow().UtcDateTime;
        if (user.IsLockedOut(now)) return new LoginResult(LoginStatus.LockedOut);

        var verification = hasher.Verify(user, user.PasswordHash, password ?? "");
        if (verification == PasswordVerification.Failed)
        {
            var locked = user.RegisterFailedLogin(now);
            await uow.SaveChangesAsync(ct);
            return new LoginResult(locked ? LoginStatus.LockedOut : LoginStatus.InvalidCredentials);
        }

        if (!user.IsActive) return new LoginResult(LoginStatus.Inactive);

        if (verification == PasswordVerification.SuccessRehashNeeded)
            user.PasswordHash = hasher.Hash(user, password!);
        user.RegisterSuccessfulLogin(now);
        await uow.SaveChangesAsync(ct);
        await activity.LogAsync(user.Id, "login", "User", user.Id, "Entrou no sistema", ct);
        return new LoginResult(LoginStatus.Success, user);
    }

    /// <summary>Gera o token e envia o e-mail. Nunca revela se o e-mail existe.</summary>
    public async Task RequestPasswordResetAsync(string? emailInput, Func<string, string> linkFactory, CancellationToken ct = default)
    {
        var normalized = EmailAddress.Normalize(emailInput);
        if (normalized is null) return;
        var user = await users.FindActiveByEmailAsync(normalized, ct);
        if (user is null) return;

        var now = time.GetUtcNow().UtcDateTime;
        await tokens.InvalidateOpenAsync(user.Id, now, ct);

        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .Replace('+', '-').Replace('/', '_').TrimEnd('=');
        tokens.Add(new PasswordResetToken
        {
            UserId = user.Id, TokenHash = Hash(token), CreatedAt = now, ExpiresAt = now + ResetLifetime,
        });
        await uow.SaveChangesAsync(ct);

        var clinic = (await settings.GetPlatformAsync(ct)).ClinicName;
        var link = linkFactory(token);
        var body = $"<p>Olá, {System.Net.WebUtility.HtmlEncode(user.Name)}.</p>" +
                   $"<p>Recebemos um pedido para redefinir a senha de acesso ao sistema de {System.Net.WebUtility.HtmlEncode(clinic)}. " +
                   $"O link vale por 1 hora:</p><p><a href=\"{link}\">{link}</a></p>" +
                   "<p>Se você não fez esse pedido, ignore este e-mail.</p>";
        await email.SendAsync(user.Email!, "Redefinição de senha", body, ct);
        await activity.LogAsync(user.Id, "password-reset-requested", "User", user.Id, "Pediu redefinição de senha", ct);
    }

    public async Task<bool> IsResetTokenValidAsync(string? token, CancellationToken ct = default) =>
        await FindValidTokenAsync(token, ct) is not null;

    public async Task<OpResult> ResetPasswordAsync(string? token, string? newPassword, CancellationToken ct = default)
    {
        var policy = PasswordCheck.Run(newPassword);
        if (!policy.Succeeded) return policy;

        var record = await FindValidTokenAsync(token, ct);
        if (record is null) return OpResult.Fail("Link inválido ou expirado. Solicite uma nova redefinição.");

        var user = await users.FindForUpdateAsync(record.UserId, ct);
        if (user is null) return OpResult.Fail("Link inválido ou expirado. Solicite uma nova redefinição.");

        var now = time.GetUtcNow().UtcDateTime;
        user.ChangePasswordHash(hasher.Hash(user, newPassword!), now); // também derruba as sessões abertas
        record.MarkUsed(now);
        await uow.SaveChangesAsync(ct);
        await activity.LogAsync(user.Id, "password-reset", "User", user.Id, "Redefiniu a senha", ct);
        return OpResult.Ok();
    }

    private async Task<PasswordResetToken?> FindValidTokenAsync(string? token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        return await tokens.FindUsableAsync(Hash(token), time.GetUtcNow().UtcDateTime, ct);
    }

    private static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
}
