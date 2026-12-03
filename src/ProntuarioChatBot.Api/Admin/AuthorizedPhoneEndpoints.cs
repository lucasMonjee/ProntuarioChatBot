using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using ProntuarioChatBot.Application.Configuration;
using ProntuarioChatBot.Application.Sessions;

namespace ProntuarioChatBot.Api.Admin;

public sealed record UserDto(Guid Id, string Name, string? Email, bool IsActive, bool CanUseAgent);
public sealed record CreateAuthorizedPhoneRequest(string? PhoneNumber, Guid UserId, bool IsActive = true);
public sealed record UpdateAuthorizedPhoneRequest(string? PhoneNumber, Guid UserId);
public sealed record SetActiveRequest(bool IsActive);

/// <summary>
/// Protege o módulo administrativo por chave (X-Admin-Key), para automações. As telas e a API /api/v1 usam login e permissões.
/// </summary>
public sealed class AdminKeyFilter(IOptions<AdminOptions> options) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext ctx, EndpointFilterDelegate next)
    {
        var expected = options.Value.ApiKey;
        if (string.IsNullOrEmpty(expected)) return Results.Unauthorized(); // falha fechada

        if (!ctx.HttpContext.Request.Headers.TryGetValue("X-Admin-Key", out var provided) || provided.Count != 1)
            return Results.Unauthorized();

        var a = SHA256.HashData(Encoding.UTF8.GetBytes(provided.ToString()));
        var b = SHA256.HashData(Encoding.UTF8.GetBytes(expected));
        return CryptographicOperations.FixedTimeEquals(a, b) ? await next(ctx) : Results.Unauthorized();
    }
}

/// <summary>Endpoints finos: toda a regra está nos repositórios e nos serviços da Application.</summary>
public static class AuthorizedPhoneEndpoints
{
    public static void MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/admin").AllowAnonymous().AddEndpointFilter<AdminKeyFilter>(); // chave X-Admin-Key

        // Usuários disponíveis para associação.
        g.MapGet("/users", async (IUserRepository users, CancellationToken ct) =>
            (await users.ListAllAsync(ct)).Select(u => new UserDto(u.Id, u.Name, u.Email, u.IsActive, u.CanUseAgent)));

        g.MapGet("/authorized-phones", async (IAuthorizedPhoneRepository phones, CancellationToken ct) =>
            await phones.ListAllAsync(ct));

        g.MapGet("/authorized-phones/{id:guid}", async (Guid id, IAuthorizedPhoneRepository phones, CancellationToken ct) =>
            await phones.GetListItemAsync(id, ct) is { } dto ? Results.Ok(dto) : Results.NotFound());

        g.MapPost("/authorized-phones", async (
            CreateAuthorizedPhoneRequest req, IAuthorizedPhoneRepository phones, IUserRepository users, IUnitOfWork uow,
            TimeProvider time, CancellationToken ct) =>
        {
            var phone = PhoneNumberNormalizer.Normalize(req.PhoneNumber);
            if (phone is null) return InvalidPhone();
            if (!await users.ExistsAsync(req.UserId, ct)) return UnknownUser();

            if (await phones.VariantInUseAsync(PhoneNumberNormalizer.LookupVariants(phone), null, ct))
                return Results.Conflict(new { error = "Número já cadastrado." });

            var now = time.GetUtcNow().UtcDateTime;
            var entity = new AuthorizedPhoneNumber { CreatedAt = now };
            entity.Update(phone, req.UserId, req.IsActive, now);
            phones.Add(entity);
            try { await uow.SaveChangesAsync(ct); }
            catch (DataConflictException) { return Results.Conflict(new { error = "Número já cadastrado." }); }

            return Results.Created($"/api/admin/authorized-phones/{entity.Id}", await phones.GetListItemAsync(entity.Id, ct));
        });

        g.MapPut("/authorized-phones/{id:guid}", async (
            Guid id, UpdateAuthorizedPhoneRequest req, IAuthorizedPhoneRepository phones, IUserRepository users,
            IUnitOfWork uow, ConversationSessionService sessions, TimeProvider time, CancellationToken ct) =>
        {
            var entity = await phones.FindForUpdateAsync(id, ct);
            if (entity is null) return Results.NotFound();

            var phone = PhoneNumberNormalizer.Normalize(req.PhoneNumber);
            if (phone is null) return InvalidPhone();
            if (!await users.ExistsAsync(req.UserId, ct)) return UnknownUser();

            if (await phones.VariantInUseAsync(PhoneNumberNormalizer.LookupVariants(phone), id, ct))
                return Results.Conflict(new { error = "Número já cadastrado." });

            var changed = entity.PhoneNumber != phone || entity.UserId != req.UserId;
            entity.Update(phone, req.UserId, entity.IsActive, time.GetUtcNow().UtcDateTime);
            try { await uow.SaveChangesAsync(ct); }
            catch (DataConflictException) { return Results.Conflict(new { error = "Número já cadastrado." }); }

            if (changed) await sessions.EndActiveSessionsAsync(id, "reauthorized", ct);
            return Results.Ok(await phones.GetListItemAsync(id, ct));
        });

        g.MapPatch("/authorized-phones/{id:guid}/active", async (
            Guid id, SetActiveRequest req, IAuthorizedPhoneRepository phones, IUnitOfWork uow,
            ConversationSessionService sessions, TimeProvider time, CancellationToken ct) =>
        {
            var entity = await phones.FindForUpdateAsync(id, ct);
            if (entity is null) return Results.NotFound();

            entity.SetActive(req.IsActive, time.GetUtcNow().UtcDateTime);
            await uow.SaveChangesAsync(ct);

            // Revogação imediata: desativar encerra a sessão em andamento.
            if (!req.IsActive) await sessions.EndActiveSessionsAsync(id, "deactivated", ct);
            return Results.Ok(await phones.GetListItemAsync(id, ct));
        });

        // Sessões, mensagens e confirmações do número são removidas em cascata pelo banco.
        g.MapDelete("/authorized-phones/{id:guid}", async (Guid id, IAuthorizedPhoneRepository phones, CancellationToken ct) =>
            await phones.DeleteAsync(id, ct) ? Results.NoContent() : Results.NotFound());
    }

    private static IResult InvalidPhone() => Results.ValidationProblem(new Dictionary<string, string[]>
    {
        ["phoneNumber"] = ["Número inválido. Use o formato internacional E.164, ex.: +5511999998888."],
    });

    private static IResult UnknownUser() => Results.ValidationProblem(new Dictionary<string, string[]>
    {
        ["userId"] = ["Usuário não encontrado."],
    });
}
