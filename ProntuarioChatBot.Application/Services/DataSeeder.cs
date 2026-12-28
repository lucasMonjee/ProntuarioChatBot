using Microsoft.Extensions.Options;
using ProntuarioChatBot.Application.Configuration;

namespace ProntuarioChatBot.Application.Services;

/// <summary>
/// Configuração inicial (14.5): cria a profissional responsável como Administradora e autoriza somente o
/// número pessoal dela. Idempotente e não-destrutivo: nada existente é sobrescrito.
/// </summary>
public sealed class DataSeeder(
    IUserRepository users, IAuthorizedPhoneRepository phones, IAnamnesisRepository forms, IUnitOfWork uow,
    IOptions<SeedOptions> options, IPasswordHasher hasher, TimeProvider time, AnamnesisService anamnesis, ILogger<DataSeeder> log)
{
    public async Task SeedAsync(CancellationToken ct)
    {
        // Formulário de anamnese de exemplo na primeira subida (nunca recria se o admin já tem formulários).
        if (!await forms.AnyFormAsync(ct)) await anamnesis.CreateStandardAsync(null, ct);

        var o = options.Value;
        var now = time.GetUtcNow().UtcDateTime;
        var email = EmailAddress.Normalize(o.ProfessionalEmail);
        var phone = string.IsNullOrWhiteSpace(o.ProfessionalPhone) ? null
            : PhoneNumberNormalizer.Normalize(o.ProfessionalPhone)
              ?? throw new InvalidOperationException("Seed:ProfessionalPhone inválido; use o formato E.164.");

        if (email is null && phone is null) return;

        AppUser? user = email is null ? null : await users.FindByEmailAsync(email, ct);
        if (user is null)
        {
            user = new AppUser
            {
                Name = string.IsNullOrWhiteSpace(o.ProfessionalName) ? "Profissional responsável" : o.ProfessionalName.Trim(),
                Email = email,
                Role = UserRole.Administrator,
                Permissions = RolePermissions.All,
                CanUseAgent = true,
                IsActive = true,
                CreatedAt = now,
                UpdatedAt = now,
            };
            users.Add(user);
        }

        if (user.PasswordHash is null && !string.IsNullOrEmpty(o.ProfessionalPassword))
        {
            var policy = PasswordCheck.Run(o.ProfessionalPassword, "Seed:ProfessionalPassword");
            if (!policy.Succeeded) throw new InvalidOperationException(policy.FirstError);
            user.PasswordHash = hasher.Hash(user, o.ProfessionalPassword);
        }
        else if (user.PasswordHash is null && email is not null)
        {
            log.LogWarning("Administradora criada sem senha. Defina Seed:ProfessionalPassword ou use 'Esqueci minha senha' (requer SMTP).");
        }

        if (phone is not null)
        {
            var variants = PhoneNumberNormalizer.LookupVariants(phone);
            if (!await phones.VariantInUseAsync(variants, null, ct))
            {
                phones.Add(new AuthorizedPhoneNumber
                {
                    PhoneNumber = phone, User = user, IsActive = true, CreatedAt = now, UpdatedAt = now,
                });
                log.LogInformation("Número da profissional autorizado ({Phone}).", PhoneNumberNormalizer.Mask(phone));
            }
        }
        await uow.SaveChangesAsync(ct);
    }
}
