using System.Net;

namespace ProntuarioChatBot.Tests;

public class AppointmentsMvcTests : IClassFixture<MvcFactory>
{
    private readonly MvcFactory _f;
    public AppointmentsMvcTests(MvcFactory f) => _f = f;

    private Patient NewPatient(string name = "Paciente Agenda", PatientStatus status = PatientStatus.Active) => _f.Run((db, _) =>
    {
        var p = new Patient { FullName = name, Status = status, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
        db.Patients.Add(p);
        db.SaveChanges();
        return p;
    });

    [Fact]
    public async Task Assistant_without_permission_is_denied()
    {
        var (client, _) = await _f.LoginAsync(UserRole.Assistant, Permission.ViewPatients);
        var response = await client.GetAsync("/Appointments");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/AccessDenied", response.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Professional_registers_lists_edits_and_cancels_an_appointment()
    {
        var (client, user) = await _f.LoginAsync(UserRole.Professional);
        var patient = NewPatient("Paciente Atendimento");

        await client.GetHtmlAsync($"/Appointments/Create?patientId={patient.Id}");
        var create = await client.PostFormAsync("/Appointments/Create", new Dictionary<string, string>
        {
            ["PatientId"] = patient.Id.ToString(), ["ScheduledAt"] = "2026-03-10T14:30", ["Status"] = "Completed",
            ["Description"] = "Sessão de acompanhamento", ["ProfessionalNotes"] = "Paciente relatou melhora.",
            ["Evolution"] = "Evolução positiva.",
        }.Select(kv => kv), "/Appointments/Create");
        Assert.Equal(HttpStatusCode.Redirect, create.StatusCode);

        var saved = _f.Run((db, _) => db.Appointments.Single(a => a.PatientId == patient.Id));
        Assert.Equal(user.Id, saved.ProfessionalUserId);
        Assert.Equal(new DateTime(2026, 3, 10, 14, 30, 0), saved.ScheduledAt);

        var list = await client.GetHtmlAsync($"/Appointments?patientId={patient.Id}");
        Assert.Contains("Sessão de acompanhamento", list);
        var details = await client.GetHtmlAsync($"/Appointments/Details/{saved.Id}");
        Assert.Contains("Evolução positiva.", details);

        var edit = await client.PostFormAsync($"/Appointments/Edit/{saved.Id}", new Dictionary<string, string>
        {
            ["PatientId"] = patient.Id.ToString(), ["ScheduledAt"] = "2026-03-10T15:00", ["Status"] = "Completed",
            ["Description"] = "Sessão revisada",
        }.Select(kv => kv), $"/Appointments/Edit/{saved.Id}");
        Assert.Equal(HttpStatusCode.Redirect, edit.StatusCode);
        Assert.Equal("Sessão revisada", _f.Run((db, _) => db.Appointments.Single(a => a.Id == saved.Id).Description));

        var cancel = await client.PostFormAsync($"/Appointments/SetStatus/{saved.Id}",
            new { status = "Cancelled" }, $"/Appointments/Details/{saved.Id}");
        Assert.Equal(HttpStatusCode.Redirect, cancel.StatusCode);
        Assert.Equal(AppointmentStatus.Cancelled, _f.Run((db, _) => db.Appointments.Single(a => a.Id == saved.Id).Status));
    }

    [Fact]
    public async Task Missing_fields_and_inactive_patient_are_rejected()
    {
        var (client, _) = await _f.LoginAsync(UserRole.Professional);
        var inactive = NewPatient("Paciente Inativo", PatientStatus.Inactive);

        var empty = await client.PostFormAsync("/Appointments/Create", new { Status = "Completed" }, "/Appointments/Create");
        Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
        Assert.Contains("Selecione o paciente.", await empty.Content.ReadAsStringAsync());

        var response = await client.PostFormAsync("/Appointments/Create", new Dictionary<string, string>
        {
            ["PatientId"] = inactive.Id.ToString(), ["ScheduledAt"] = "2026-03-10T10:00", ["Status"] = "Completed",
            ["Description"] = "Teste",
        }.Select(kv => kv), "/Appointments/Create");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("inativo", await response.Content.ReadAsStringAsync());
        Assert.Empty(_f.Run((db, _) => db.Appointments.Where(a => a.PatientId == inactive.Id).ToList()));
    }

    [Fact]
    public async Task Unknown_appointment_is_404_and_history_page_shows_the_appointment()
    {
        var (client, user) = await _f.LoginAsync(UserRole.Professional);
        await client.GetHtmlAsync($"/Appointments/Details/{Guid.NewGuid()}", HttpStatusCode.NotFound);

        var patient = NewPatient("Paciente Histórico");
        _f.Run((db, _) =>
        {
            db.Appointments.Add(new Appointment
            {
                PatientId = patient.Id, ProfessionalUserId = user.Id, ScheduledAt = new DateTime(2026, 1, 5, 9, 0, 0),
                Description = "Primeira consulta", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
            });
            db.SaveChanges();
            return 0;
        });
        Assert.Contains("Primeira consulta", await client.GetHtmlAsync($"/Patients/History/{patient.Id}"));
    }
}
