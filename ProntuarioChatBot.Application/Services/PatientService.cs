namespace ProntuarioChatBot.Application.Services;

public sealed class PatientService(
    IPatientRepository patients, IPatientAccessRepository access, IUserRepository users, IUnitOfWork uow,
    TimeProvider time, IActivityLogger activity)
{
    private sealed record Normalized(string Name, string? Cpf, string? Phone, string? Email);

    public Task<PagedResult<PatientListItem>> SearchAsync(PatientQuery q, CancellationToken ct = default) =>
        patients.SearchAsync(q, ct);

    public Task<Patient?> GetAsync(Guid id, CancellationToken ct = default) => patients.GetAsync(id, ct);

    public Task<PatientOverview?> GetOverviewAsync(Guid id, CancellationToken ct = default) => patients.GetOverviewAsync(id, ct);

    public async Task<OpResult<Patient>> CreateAsync(PatientInput input, Guid userId, CancellationToken ct = default)
    {
        var (check, data) = await NormalizeAsync(input, null, ct);
        if (!check.Succeeded) return OpResult<Patient>.From(check);

        var now = time.GetUtcNow().UtcDateTime;
        var patient = new Patient { CreatedByUserId = userId, CreatedAt = now };
        patient.UpdateProfile(data!.Name, data.Cpf, data.Phone, data.Email, input.BirthDate, input.Status, now);
        patients.Add(patient);

        // Quem cadastra o paciente passa a poder consultá-lo/editá-lo pelo agente de IA (14.4: negado por padrão).
        access.Add(new UserPatientAccess { UserId = userId, PatientId = patient.Id, CanRead = true, CanWrite = true, CreatedAt = now });
        try { await uow.SaveChangesAsync(ct); }
        catch (DataConflictException) { return OpResult<Patient>.Fail("Já existe um paciente com este CPF.", nameof(PatientInput.Cpf)); }

        await activity.LogAsync(userId, "patient-created", "Patient", patient.Id, "Cadastrou um paciente", ct);
        return OpResult<Patient>.Ok(patient);
    }

    public async Task<OpResult<Patient>> UpdateAsync(Guid id, PatientInput input, Guid userId, CancellationToken ct = default)
    {
        var patient = await patients.FindForUpdateAsync(id, ct);
        if (patient is null) return OpResult<Patient>.Fail("Paciente não encontrado.");

        var (check, data) = await NormalizeAsync(input, id, ct);
        if (!check.Succeeded) return OpResult<Patient>.From(check);

        patient.UpdateProfile(data!.Name, data.Cpf, data.Phone, data.Email, input.BirthDate, input.Status, time.GetUtcNow().UtcDateTime);
        try { await uow.SaveChangesAsync(ct); }
        catch (DataConflictException) { return OpResult<Patient>.Fail("Já existe um paciente com este CPF.", nameof(PatientInput.Cpf)); }

        await activity.LogAsync(userId, "patient-updated", "Patient", id, "Atualizou o cadastro de um paciente", ct);
        return OpResult<Patient>.Ok(patient);
    }

    public async Task<OpResult> SetStatusAsync(Guid id, PatientStatus status, Guid userId, CancellationToken ct = default)
    {
        var patient = await patients.FindForUpdateAsync(id, ct);
        if (patient is null) return OpResult.Fail("Paciente não encontrado.");
        patient.SetStatus(status, time.GetUtcNow().UtcDateTime);
        await uow.SaveChangesAsync(ct);
        await activity.LogAsync(userId, status == PatientStatus.Active ? "patient-activated" : "patient-deactivated",
            "Patient", id, status == PatientStatus.Active ? "Reativou um paciente" : "Inativou um paciente", ct);
        return OpResult.Ok();
    }

    /// <summary>Linha do tempo do paciente, da mais recente para a mais antiga (horário da clínica).</summary>
    public async Task<IReadOnlyList<HistoryItem>> HistoryAsync(Guid patientId, CancellationToken ct = default)
    {
        var data = await patients.GetTimelineDataAsync(patientId, ct);
        var items = new List<HistoryItem>();

        if (data.Patient is { } patient)
            items.Add(new HistoryItem("registration", AppTime.ToLocal(patient.CreatedAt), "Cadastro do paciente", null, patient.Id));

        items.AddRange(data.Appointments.Select(a => new HistoryItem("appointment", a.ScheduledAt,
            $"Atendimento — {a.Professional}", Join(a.Description, a.Evolution), a.Id, StatusLabel(a.Status))));
        items.AddRange(data.Fillings.Select(f => new HistoryItem("anamnesis", AppTime.ToLocal(f.CreatedAt),
            $"Anamnese — {f.FormName}", null, f.Id, AnamnesisRules.StatusLabel(f.Status))));
        items.AddRange(data.Notes.Select(n => new HistoryItem("note", AppTime.ToLocal(n.CreatedAt),
            $"Observação — {n.Author}", n.Content, n.Id)));

        return items.OrderByDescending(i => i.When).ToList();
    }

    // ---- Acesso do agente de IA (14.4) ----
    public async Task<IReadOnlyList<AgentAccessRow>> GetAgentAccessAsync(Guid patientId, CancellationToken ct = default)
    {
        var agentUsers = await users.ListAgentUsersAsync(ct);
        var grants = await access.ListForPatientAsync(patientId, ct);
        return agentUsers.Select(u =>
        {
            var g = grants.FirstOrDefault(x => x.UserId == u.Id);
            return new AgentAccessRow(u.Id, u.Name, u.Role, g?.CanRead ?? false, g?.CanWrite ?? false);
        }).ToList();
    }

    public async Task<OpResult> SetAgentAccessAsync(
        Guid patientId, Guid targetUserId, bool canRead, bool canWrite, Guid actorId, CancellationToken ct = default)
    {
        if (!await patients.ExistsAsync(patientId, ct)) return OpResult.Fail("Paciente não encontrado.");
        if (!await users.ExistsAsync(targetUserId, ct)) return OpResult.Fail("Usuário não encontrado.");

        canRead |= canWrite; // escrever implica poder ler
        var grant = await access.FindAsync(patientId, targetUserId, ct);
        if (!canRead)
        {
            if (grant is not null) access.Remove(grant);
        }
        else if (grant is null)
        {
            access.Add(new UserPatientAccess
            {
                UserId = targetUserId, PatientId = patientId, CanRead = true, CanWrite = canWrite,
                CreatedAt = time.GetUtcNow().UtcDateTime,
            });
        }
        else { grant.CanRead = true; grant.CanWrite = canWrite; }

        await uow.SaveChangesAsync(ct);
        await activity.LogAsync(actorId, "agent-access-changed", "Patient", patientId, "Alterou o acesso do agente de IA a um paciente", ct);
        return OpResult.Ok();
    }

    // ---- validação ----
    private async Task<(OpResult Result, Normalized? Data)> NormalizeAsync(PatientInput input, Guid? existingId, CancellationToken ct)
    {
        var result = new OpResult();
        var name = input.FullName?.Trim();
        if (string.IsNullOrWhiteSpace(name)) result.Add(nameof(PatientInput.FullName), "Informe o nome completo.");

        string? cpf = null;
        if (!string.IsNullOrWhiteSpace(input.Cpf))
        {
            var digits = CpfValidator.Digits(input.Cpf);
            if (!CpfValidator.IsValid(digits)) result.Add(nameof(PatientInput.Cpf), "CPF inválido.");
            else if (await patients.CpfInUseAsync(digits, existingId, ct))
                result.Add(nameof(PatientInput.Cpf), "Já existe um paciente com este CPF.");
            else cpf = digits;
        }

        string? phone = null;
        if (!string.IsNullOrWhiteSpace(input.Phone))
        {
            phone = PhoneNumberNormalizer.Normalize(input.Phone);
            if (phone is null) result.Add(nameof(PatientInput.Phone), "Telefone inválido. Informe DDD e número.");
        }

        var email = string.IsNullOrWhiteSpace(input.Email) ? null : EmailAddress.Normalize(input.Email);
        if (!string.IsNullOrWhiteSpace(input.Email) && email is null)
            result.Add(nameof(PatientInput.Email), "E-mail inválido.");

        if (input.BirthDate is { } birth && (birth > DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime) || birth.Year < 1900))
            result.Add(nameof(PatientInput.BirthDate), "Data de nascimento inválida.");

        return result.Succeeded ? (result, new Normalized(name!, cpf, phone, email)) : (result, null);
    }

    private static string? Join(string a, string? b) => string.IsNullOrWhiteSpace(b) ? a : $"{a}\n{b}";

    public static string StatusLabel(AppointmentStatus s) => s switch
    {
        AppointmentStatus.Scheduled => "Agendado", AppointmentStatus.Cancelled => "Cancelado", _ => "Realizado",
    };
}
