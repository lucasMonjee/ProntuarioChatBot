namespace ProntuarioChatBot.Application.Services;

public sealed class UserService(
    IUserRepository users, IPasswordHasher hasher, IUnitOfWork uow, TimeProvider time, IActivityLogger activity, AuthService auth)
{
    private sealed record Normalized(string Name, string Email, string? Phone);

    public Task<PagedResult<UserListItem>> SearchAsync(UserQuery q, CancellationToken ct = default) => users.SearchAsync(q, ct);

    public Task<AppUser?> GetAsync(Guid id, CancellationToken ct = default) => users.GetAsync(id, ct);

    public async Task<OpResult<AppUser>> CreateAsync(UserInput input, Guid actorId, CancellationToken ct = default)
    {
        var (check, data) = await NormalizeAsync(input, null, ct);
        if (string.IsNullOrEmpty(input.Password)) check.Add(nameof(UserInput.Password), "Informe a senha inicial.");
        else foreach (var e in PasswordPolicy.Validate(input.Password)) check.Add(nameof(UserInput.Password), e);
        if (!check.Succeeded) return OpResult<AppUser>.From(check);

        var now = time.GetUtcNow().UtcDateTime;
        var user = new AppUser { CreatedAt = now, UpdatedAt = now };
        user.UpdateProfile(data!.Name, data.Email, data.Phone, input.JobTitle, input.Role, input.IsActive,
            ParsePermissions(input.PermissionNames, input.Role));
        user.PasswordHash = hasher.Hash(user, input.Password!);
        users.Add(user);
        try { await uow.SaveChangesAsync(ct); }
        catch (DataConflictException) { return OpResult<AppUser>.Fail("Já existe um usuário com este e-mail.", nameof(UserInput.Email)); }

        await activity.LogAsync(actorId, "user-created", "User", user.Id, "Cadastrou um usuário", ct);
        return OpResult<AppUser>.Ok(user);
    }

    public async Task<OpResult<AppUser>> UpdateAsync(Guid id, UserInput input, Guid actorId, CancellationToken ct = default)
    {
        var user = await users.FindForUpdateAsync(id, ct);
        if (user is null) return OpResult<AppUser>.Fail("Usuário não encontrado.");

        var wasAdmin = user.Role == UserRole.Administrator;
        var (check, data) = await NormalizeAsync(input, id, ct);

        if (id == actorId && wasAdmin && input.Role != UserRole.Administrator)
            check.Add(nameof(UserInput.Role), "Você não pode remover o seu próprio perfil de administrador.");
        if (id == actorId && !input.IsActive)
            check.Add(nameof(UserInput.IsActive), "Você não pode desativar a própria conta.");
        if (check.Succeeded && wasAdmin && (input.Role != UserRole.Administrator || !input.IsActive) &&
            !await users.HasAnotherActiveAdminAsync(id, ct))
            check.Add("", "É necessário manter ao menos um administrador ativo.");

        if (!string.IsNullOrEmpty(input.Password))
            foreach (var e in PasswordPolicy.Validate(input.Password)) check.Add(nameof(UserInput.Password), e);
        if (!check.Succeeded) return OpResult<AppUser>.From(check);

        var now = time.GetUtcNow().UtcDateTime;
        user.UpdateProfile(data!.Name, data.Email, data.Phone, input.JobTitle, input.Role, input.IsActive,
            ParsePermissions(input.PermissionNames, input.Role));
        if (!string.IsNullOrEmpty(input.Password)) user.PasswordHash = hasher.Hash(user, input.Password);
        user.RotateSecurityStamp(); // perfil/senha mudaram: força novo login
        user.UpdatedAt = now;
        try { await uow.SaveChangesAsync(ct); }
        catch (DataConflictException) { return OpResult<AppUser>.Fail("Já existe um usuário com este e-mail.", nameof(UserInput.Email)); }

        await activity.LogAsync(actorId, "user-updated", "User", id, "Atualizou um usuário", ct);
        return OpResult<AppUser>.Ok(user);
    }

    public async Task MarkTourSeenAsync(Guid id, CancellationToken ct = default)
    {
        var user = await users.FindForUpdateAsync(id, ct);
        if (user is null || user.TourSeenAt is not null) return;
        user.TourSeenAt = time.GetUtcNow().UtcDateTime;
        await uow.SaveChangesAsync(ct);
    }

    public async Task<OpResult> SetActiveAsync(Guid id, bool active, Guid actorId, CancellationToken ct = default)
    {
        var user = await users.FindForUpdateAsync(id, ct);
        if (user is null) return OpResult.Fail("Usuário não encontrado.");
        if (!active)
        {
            if (id == actorId) return OpResult.Fail("Você não pode desativar a própria conta.");
            if (user.Role == UserRole.Administrator && !await users.HasAnotherActiveAdminAsync(id, ct))
                return OpResult.Fail("É necessário manter ao menos um administrador ativo.");
        }
        user.SetActive(active, time.GetUtcNow().UtcDateTime);
        await uow.SaveChangesAsync(ct);
        await activity.LogAsync(actorId, active ? "user-activated" : "user-deactivated", "User", id,
            active ? "Ativou um usuário" : "Desativou um usuário", ct);
        return OpResult.Ok();
    }

    public async Task<OpResult> SendResetLinkAsync(Guid id, Func<string, string> linkFactory, Guid actorId, CancellationToken ct = default)
    {
        var user = await users.GetAsync(id, ct);
        if (user?.Email is null) return OpResult.Fail("Usuário não encontrado.");
        if (!user.IsActive) return OpResult.Fail("Ative o usuário antes de enviar o link.");
        await auth.RequestPasswordResetAsync(user.Email, linkFactory, ct);
        await activity.LogAsync(actorId, "reset-link-sent", "User", id, "Enviou link de redefinição de senha", ct);
        return OpResult.Ok();
    }

    /// <summary>Converte os nomes marcados em flags; vazio = padrão do perfil. Administrativas só valem para Administrador.</summary>
    public static Permission ParsePermissions(IEnumerable<string>? names, UserRole role) => RolePermissions.Parse(names, role);

    private async Task<(OpResult Result, Normalized? Data)> NormalizeAsync(UserInput input, Guid? existingId, CancellationToken ct)
    {
        var result = new OpResult();
        var name = input.Name?.Trim();
        if (string.IsNullOrWhiteSpace(name)) result.Add(nameof(UserInput.Name), "Informe o nome completo.");

        var email = EmailAddress.Normalize(input.Email);
        if (email is null) result.Add(nameof(UserInput.Email), "E-mail inválido.");
        else if (await users.EmailInUseAsync(email, existingId, ct))
            result.Add(nameof(UserInput.Email), "Já existe um usuário com este e-mail.");

        string? phone = null;
        if (!string.IsNullOrWhiteSpace(input.Phone))
        {
            phone = PhoneNumberNormalizer.Normalize(input.Phone);
            if (phone is null) result.Add(nameof(UserInput.Phone), "Telefone inválido. Informe DDD e número.");
        }
        if (!Enum.IsDefined(input.Role)) result.Add(nameof(UserInput.Role), "Perfil inválido.");

        return result.Succeeded ? (result, new Normalized(name!, email!, phone)) : (result, null);
    }
}
