namespace ProntuarioChatBot.Application.Services;

public sealed class AppointmentService(
    IAppointmentRepository appointments, IPatientRepository patients, IUnitOfWork uow, TimeProvider time, IActivityLogger activity)
{
    private sealed record Normalized(Guid PatientId, DateTime ScheduledAt, string Description, string? Notes, string? Evolution, SessionRecord Session);

    public Task<PagedResult<AppointmentListItem>> SearchAsync(AppointmentQuery q, CancellationToken ct = default) =>
        appointments.SearchAsync(q, ct);

    public Task<AppointmentDetails?> GetAsync(Guid id, CancellationToken ct = default) => appointments.GetDetailsAsync(id, ct);

    /// <summary>Pacientes ativos para o seletor do formulário (mais o paciente atual, mesmo se inativo).</summary>
    public Task<List<(Guid Id, string Name)>> PatientOptionsAsync(Guid? includePatientId, CancellationToken ct = default) =>
        patients.ListOptionsAsync(includePatientId, ct);

    public async Task<OpResult<Appointment>> CreateAsync(AppointmentInput input, Guid professionalId, CancellationToken ct = default)
    {
        var (check, data) = await NormalizeAsync(input, currentPatientId: null, ct);
        if (!check.Succeeded) return OpResult<Appointment>.From(check);

        var now = time.GetUtcNow().UtcDateTime;
        var appointment = new Appointment { ProfessionalUserId = professionalId, CreatedAt = now };
        appointment.Update(data!.PatientId, data.ScheduledAt, input.Status, data.Description, data.Notes, data.Evolution, data.Session, now);
        appointments.Add(appointment);
        await uow.SaveChangesAsync(ct);
        await activity.LogAsync(professionalId, "appointment-created", "Appointment", appointment.Id, "Registrou um atendimento", ct);
        return OpResult<Appointment>.Ok(appointment);
    }

    public async Task<OpResult<Appointment>> UpdateAsync(Guid id, AppointmentInput input, Guid userId, CancellationToken ct = default)
    {
        var appointment = await appointments.FindForUpdateAsync(id, ct);
        if (appointment is null) return OpResult<Appointment>.Fail("Atendimento não encontrado.");

        var (check, data) = await NormalizeAsync(input, appointment.PatientId, ct);
        if (!check.Succeeded) return OpResult<Appointment>.From(check);

        appointment.Update(data!.PatientId, data.ScheduledAt, input.Status, data.Description, data.Notes, data.Evolution, data.Session,
            time.GetUtcNow().UtcDateTime);
        await uow.SaveChangesAsync(ct);
        await activity.LogAsync(userId, "appointment-updated", "Appointment", id, "Atualizou um atendimento", ct);
        return OpResult<Appointment>.Ok(appointment);
    }

    public async Task<OpResult> SetStatusAsync(Guid id, AppointmentStatus status, Guid userId, CancellationToken ct = default)
    {
        var appointment = await appointments.FindForUpdateAsync(id, ct);
        if (appointment is null) return OpResult.Fail("Atendimento não encontrado.");
        if (!Enum.IsDefined(status)) return OpResult.Fail("Situação inválida.");
        appointment.SetStatus(status, time.GetUtcNow().UtcDateTime);
        await uow.SaveChangesAsync(ct);
        await activity.LogAsync(userId, "appointment-status", "Appointment", id,
            $"Marcou um atendimento como {PatientService.StatusLabel(status).ToLowerInvariant()}", ct);
        return OpResult.Ok();
    }

    /// <param name="currentPatientId">Paciente já gravado (edição); null ao criar. Só um paciente ativo pode receber novos atendimentos.</param>
    private async Task<(OpResult Result, Normalized? Data)> NormalizeAsync(AppointmentInput input, Guid? currentPatientId, CancellationToken ct)
    {
        var result = new OpResult();
        if (input.PatientId is not { } patientId) result.Add(nameof(AppointmentInput.PatientId), "Selecione o paciente.");
        else
        {
            var status = await patients.GetStatusAsync(patientId, ct);
            if (status is null) result.Add(nameof(AppointmentInput.PatientId), "Paciente não encontrado.");
            else if (status != PatientStatus.Active && currentPatientId != patientId)
                result.Add(nameof(AppointmentInput.PatientId), "Este paciente está inativo. Reative o cadastro antes de registrar um atendimento.");
        }

        if (input.ScheduledAt is not { } when) result.Add(nameof(AppointmentInput.ScheduledAt), "Informe a data e a hora do atendimento.");
        else if (when.Year < 2000 || when > DateTime.UtcNow.AddYears(5))
            result.Add(nameof(AppointmentInput.ScheduledAt), "Data inválida.");

        var description = input.Description?.Trim();
        if (string.IsNullOrWhiteSpace(description)) result.Add(nameof(AppointmentInput.Description), "Descreva o atendimento.");
        if (input.DiscomfortBefore is < 0 or > 10) result.Add(nameof(AppointmentInput.DiscomfortBefore), "Use de 0 a 10.");
        if (input.DiscomfortAfter is < 0 or > 10) result.Add(nameof(AppointmentInput.DiscomfortAfter), "Use de 0 a 10.");
        if (!Enum.IsDefined(input.Status)) result.Add(nameof(AppointmentInput.Status), "Situação inválida.");
        if (!result.Succeeded) return (result, null);

        return (result, new Normalized(input.PatientId!.Value, input.ScheduledAt!.Value, description!,
            Clean(input.ProfessionalNotes), Clean(input.Evolution),
            new SessionRecord(Clean(input.Therapy), input.DiscomfortBefore, input.DiscomfortAfter, Clean(input.Complaints), Clean(input.Technique))));
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
