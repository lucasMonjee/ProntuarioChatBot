using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using ProntuarioChatBot.Application.Common;
using ProntuarioChatBot.Application.Configuration;
using ProntuarioChatBot.Domain;
using ProntuarioChatBot.Application.Dtos;
using ProntuarioChatBot.Application.Security;
using ProntuarioChatBot.Infrastructure.Security;
using ProntuarioChatBot.Application.Services;

namespace ProntuarioChatBot.Api.Rest;

public sealed record UserApiDto(
    Guid Id, string Name, string? Email, string? Phone, string? JobTitle, UserRole Role, IReadOnlyList<string> Permissions,
    bool IsActive, DateTime CreatedAt, DateTime? LastLoginAt)
{
    public static UserApiDto From(AppUser u) => new(u.Id, u.Name, u.Email, u.Phone, u.JobTitle, u.Role,
        Enum.GetValues<Permission>().Where(p => p != Permission.None && RolePermissions.Effective(u.Role, u.Permissions).HasFlag(p))
            .Select(p => p.ToString()).ToList(), u.IsActive, u.CreatedAt, u.LastLoginAt);
}

public sealed record ActiveRequest(bool Active);

[Route("api/v1/users")]
[RequirePermission(Permission.ManageUsers)]
public sealed class UsersApiController(UserService users) : ApiBase
{
    [HttpGet]
    public async Task<PagedResult<UserListItem>> List([FromQuery] UserQuery query, CancellationToken ct) =>
        await users.SearchAsync(query, ct);

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) =>
        await users.GetAsync(id, ct) is { } u ? Ok(UserApiDto.From(u)) : NotFound();

    [HttpPost]
    public async Task<IActionResult> Create(UserInput input, CancellationToken ct)
    {
        var result = await users.CreateAsync(input, User.GetUserId(), ct);
        return result.Succeeded ? CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, UserApiDto.From(result.Value)) : Problem(result);
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, UserInput input, CancellationToken ct)
    {
        var result = await users.UpdateAsync(id, input, User.GetUserId(), ct);
        return result.Succeeded ? Ok(UserApiDto.From(result.Value!)) : Problem(result);
    }

    [HttpPost("{id:guid}/active")]
    public async Task<IActionResult> SetActive(Guid id, ActiveRequest request, CancellationToken ct)
    {
        var result = await users.SetActiveAsync(id, request.Active, User.GetUserId(), ct);
        return result.Succeeded ? NoContent() : Problem(result);
    }
}

[Route("api/v1/whatsapp-numbers")]
[RequirePermission(Permission.ManageWhatsApp)]
public sealed class WhatsAppApiController(WhatsAppService whatsapp) : ApiBase
{
    [HttpGet]
    public async Task<PagedResult<PhoneListItem>> List([FromQuery] PhoneQuery query, CancellationToken ct) =>
        await whatsapp.SearchAsync(query, ct);

    [HttpPost]
    public async Task<IActionResult> Create(PhoneInput input, CancellationToken ct)
    {
        var result = await whatsapp.SaveAsync(null, input, User.GetUserId(), ct);
        return result.Succeeded ? Created($"/api/v1/whatsapp-numbers/{result.Value!.Id}", new { result.Value.Id, result.Value.PhoneNumber }) : Problem(result);
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, PhoneInput input, CancellationToken ct)
    {
        var result = await whatsapp.SaveAsync(id, input, User.GetUserId(), ct);
        return result.Succeeded ? NoContent() : Problem(result);
    }

    [HttpPost("{id:guid}/active")]
    public async Task<IActionResult> SetActive(Guid id, ActiveRequest request, CancellationToken ct)
    {
        var result = await whatsapp.SetActiveAsync(id, request.Active, User.GetUserId(), ct);
        return result.Succeeded ? NoContent() : Problem(result);
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await whatsapp.DeleteAsync(id, User.GetUserId(), ct);
        return result.Succeeded ? NoContent() : Problem(result);
    }
}

[Route("api/v1/knowledge")]
[RequirePermission(Permission.ManageKnowledgeBase)]
public sealed class KnowledgeApiController(KnowledgeService knowledge) : ApiBase
{
    [HttpGet]
    public async Task<PagedResult<KnowledgeListItem>> List([FromQuery] KnowledgeQuery query, CancellationToken ct) =>
        await knowledge.SearchAsync(query, ct);

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) =>
        await knowledge.GetInputAsync(id, ct) is { } doc ? Ok(doc) : NotFound();

    [HttpPost]
    public async Task<IActionResult> Create(KnowledgeInput input, CancellationToken ct)
    {
        var result = await knowledge.SaveAsync(null, input, User.GetUserId(), ct);
        return result.Succeeded ? CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, new { result.Value.Id }) : Problem(result);
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, KnowledgeInput input, CancellationToken ct)
    {
        var result = await knowledge.SaveAsync(id, input, User.GetUserId(), ct);
        return result.Succeeded ? NoContent() : Problem(result);
    }

    [HttpPost("{id:guid}/active")]
    public async Task<IActionResult> SetActive(Guid id, ActiveRequest request, CancellationToken ct)
    {
        var result = await knowledge.SetActiveAsync(id, request.Active, User.GetUserId(), ct);
        return result.Succeeded ? NoContent() : Problem(result);
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await knowledge.DeleteAsync(id, User.GetUserId(), ct);
        return result.Succeeded ? NoContent() : Problem(result);
    }
}

/// <summary>Configurações por seção: ollama, evolution, smtp, professional, platform. Segredos nunca saem daqui.</summary>
[Route("api/v1/settings")]
[RequirePermission(Permission.ManageSettings)]
public sealed class SettingsApiController(ISettingsAdmin admin, IActivityLogger activity) : ApiBase
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [HttpGet("{section}")]
    public async Task<IActionResult> Get(string section, CancellationToken ct) => section.ToLowerInvariant() switch
    {
        "ollama" => await Load<OllamaOptions>("Ollama", ct),
        "evolution" => await Load<EvolutionOptions>("Evolution", ct),
        "smtp" => await Load<SmtpOptions>("Smtp", ct),
        "professional" => await Load<ProfessionalInfo>("Professional", ct),
        "platform" => await Load<PlatformInfo>("Platform", ct),
        _ => NotFound(new { error = "Seção não encontrada." }),
    };

    [HttpPut("{section}")]
    public async Task<IActionResult> Put(string section, [FromBody] JsonElement body, CancellationToken ct)
    {
        try
        {
            return section.ToLowerInvariant() switch
            {
                "ollama" => await Save("Ollama", Read<OllamaOptions>(body), SettingsValidation.Ollama, ct),
                "evolution" => await Save("Evolution", Read<EvolutionOptions>(body), SettingsValidation.Evolution, ct),
                "smtp" => await Save("Smtp", Read<SmtpOptions>(body), SettingsValidation.Smtp, ct),
                "professional" => await Save("Professional", Read<ProfessionalInfo>(body), SettingsValidation.Professional, ct),
                "platform" => await Save("Platform", Read<PlatformInfo>(body), SettingsValidation.Platform, ct),
                _ => NotFound(new { error = "Seção não encontrada." }),
            };
        }
        catch (JsonException)
        {
            return BadRequest(new { error = "Corpo inválido." });
        }
    }

    private static T Read<T>(JsonElement body) => body.Deserialize<T>(Json) ?? throw new JsonException();

    private async Task<IActionResult> Load<T>(string section, CancellationToken ct) where T : class, new()
    {
        var (value, secrets) = await admin.LoadMaskedAsync<T>(section, ct);
        return Ok(new { values = value, secretsSet = secrets.OrderBy(s => s) });
    }

    private async Task<IActionResult> Save<T>(string section, T value, Func<T, OpResult> validate, CancellationToken ct) where T : class
    {
        var check = validate(value);
        if (!check.Succeeded) return Problem(check);
        await admin.SaveAsync(section, value, ct); // segredo em branco = manter
        if (value is PlatformInfo p) AppTime.Configure(p.TimeZone);
        await activity.LogAsync(User.GetUserId(), "settings-updated", "Settings", null, $"Atualizou as configurações ({section})", ct);
        return NoContent();
    }
}

public sealed record AiNewChatRequest(Guid? PatientId, bool Analysis);
public sealed record AiMessageRequest(string? Text);
public sealed record AiDecisionRequest(bool Approve);

[Route("api/v1/ai/chats")]
[RequirePermission(Permission.UseAI)]
public sealed class AiApiController(AiChatService chats) : ApiBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] Guid? patientId, [FromQuery] ChatKind? kind, CancellationToken ct) =>
        Ok(await chats.ListAsync(User.GetUserId(), patientId, kind, 100, ct));

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        var view = await chats.GetAsync(id, User.GetUserId(), ct);
        return view is null ? NotFound() : Ok(new
        {
            view.Chat.Id, view.Chat.Title, kind = view.Chat.Kind, view.Chat.PatientId, view.Chat.CreatedAt, view.Chat.UpdatedAt,
            messages = view.Messages,
        });
    }

    [HttpPost]
    public async Task<IActionResult> Create(AiNewChatRequest request, CancellationToken ct)
    {
        var result = request.Analysis && request.PatientId is { } pid
            ? await chats.StartAnalysisAsync(User.GetUserId(), pid, ct)
            : await chats.CreateAsync(User.GetUserId(), request.PatientId, ChatKind.Chat, ct);
        return result.Succeeded ? CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, new { result.Value.Id }) : Problem(result);
    }

    [HttpPost("{id:guid}/messages")]
    public async Task<IActionResult> Send(Guid id, AiMessageRequest request, CancellationToken ct)
    {
        var r = await chats.SendAsync(id, User.GetUserId(), request.Text, ct);
        return r.Ok ? Ok(new { messages = r.Messages }) : BadRequest(new { error = r.Error });
    }

    [HttpPost("{id:guid}/confirmations/{confirmationId:guid}")]
    public async Task<IActionResult> Decide(Guid id, Guid confirmationId, AiDecisionRequest request, CancellationToken ct)
    {
        var r = await chats.DecideAsync(id, User.GetUserId(), confirmationId, request.Approve, ct);
        return r.Ok ? Ok(new { messages = r.Messages }) : BadRequest(new { error = r.Error });
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await chats.DeleteAsync(id, User.GetUserId(), ct);
        return result.Succeeded ? NoContent() : Problem(result);
    }
}
