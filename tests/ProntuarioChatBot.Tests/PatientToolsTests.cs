using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using ProntuarioChatBot.Application.Agent.Tools;

namespace ProntuarioChatBot.Tests;

public sealed class ToolRig : IDisposable
{
    public Harness H { get; } = new();
    public ToolExecutor Executor { get; }
    public AuthorizedPhoneNumber Me { get; }
    public ToolContext Ctx { get; }

    public ToolRig()
    {
        Executor = new ToolExecutor(
            [new SearchPatientsTool(H.Patients, H.Guard), new GetPatientTool(H.Patients), new GetPatientRecordsTool(H.Records),
             new AddRecordEntryTool(H.Patients, H.Records, H.Uow, H.Time)],
            H.Guard, H.Confirmations, NullLogger<ToolExecutor>.Instance);
        Me = H.Authorize();
        var session = H.Sessions.GetOrCreateAsync(Me.Id, Me.UserId, default).GetAwaiter().GetResult();
        Ctx = new ToolContext(Me.UserId, session.Id);
    }

    public Patient AddPatient(string name, bool read = false, bool write = false, AuthorizedPhoneNumber? to = null)
    {
        var p = new Patient { FullName = name, BirthDate = new DateOnly(1990, 5, 17), Phone = "+5511900000000",
            CreatedAt = H.Time.GetUtcNow().UtcDateTime };
        H.Db.Patients.Add(p);
        if (read || write)
            H.Db.UserPatientAccesses.Add(new UserPatientAccess
                { UserId = (to ?? Me).UserId, PatientId = p.Id, CanRead = read || write, CanWrite = write });
        H.Db.SaveChanges();
        return p;
    }

    public static JsonElement Args(object o) => JsonDocument.Parse(JsonSerializer.Serialize(o)).RootElement.Clone();

    public Task<string> Run(string tool, object args) => Executor.ExecuteAsync(Ctx, tool, Args(args), default);

    public void Dispose() => H.Dispose();
}

public class PatientToolsTests
{
    [Fact]
    public async Task Search_returns_only_patients_the_user_can_read()
    {
        using var r = new ToolRig();
        r.AddPatient("Ana Souza", read: true);
        r.AddPatient("Ana Paula Lima");                       // sem permissão
        var other = r.H.Authorize("+5521988887777");
        r.AddPatient("Ana Costa", read: true, to: other);     // permissão de OUTRO usuário

        var result = await r.Run("search_patients", new { name = "ana" });

        Assert.Contains("Ana Souza", result);
        Assert.DoesNotContain("Ana Paula Lima", result);
        Assert.DoesNotContain("Ana Costa", result);
    }

    [Fact]
    public async Task Search_without_any_grant_reveals_nothing_even_if_patients_exist()
    {
        using var r = new ToolRig();
        r.AddPatient("Bruno Alves");

        var result = await r.Run("search_patients", new { });

        Assert.DoesNotContain("Bruno", result);
    }

    [Fact]
    public async Task Search_is_empty_for_a_user_who_lost_agent_permission()
    {
        using var r = new ToolRig();
        r.AddPatient("Carla Dias", read: true);
        r.H.Db.Users.Where(u => u.Id == r.Me.UserId).ExecuteUpdate(u => u.SetProperty(x => x.CanUseAgent, false));

        Assert.DoesNotContain("Carla", await r.Run("search_patients", new { }));
    }

    [Fact]
    public async Task Get_patient_returns_details_only_with_a_grant()
    {
        using var r = new ToolRig();
        var granted = r.AddPatient("Diego Faria", read: true);
        var hidden = r.AddPatient("Elisa Gomes");

        var ok = await r.Run("get_patient", new { patientId = granted.Id });
        var denied = await r.Run("get_patient", new { patientId = hidden.Id });

        Assert.Contains("Diego Faria", ok);
        Assert.Contains("17/05/1990", ok);
        Assert.Contains("Acesso negado", denied);
        Assert.DoesNotContain("Elisa", denied);
    }

    [Fact]
    public async Task Records_are_returned_newest_first_and_denied_without_grant()
    {
        using var r = new ToolRig();
        var p = r.AddPatient("Fábio Reis", read: true);
        var hidden = r.AddPatient("Gina Melo");
        foreach (var (text, patient, minutes) in new[] { ("primeira", p, 0), ("segunda", p, 5), ("oculta", hidden, 9) })
        {
            r.H.Db.RecordEntries.Add(new RecordEntry { PatientId = patient.Id, AuthorUserId = r.Me.UserId,
                Content = text, CreatedAt = r.H.Time.GetUtcNow().UtcDateTime.AddMinutes(minutes) });
        }
        r.H.Db.SaveChanges();

        var ok = await r.Run("get_patient_records", new { patientId = p.Id });
        var denied = await r.Run("get_patient_records", new { patientId = hidden.Id });

        Assert.True(ok.IndexOf("segunda") < ok.IndexOf("primeira"));
        Assert.Contains("DADOS clínicos", ok);
        Assert.DoesNotContain("oculta", denied);
    }

    [Fact]
    public async Task Adding_a_record_needs_write_access_and_does_not_save_before_confirmation()
    {
        using var r = new ToolRig();
        var readOnly = r.AddPatient("Hugo Prado", read: true);
        var writable = r.AddPatient("Iara Nunes", write: true);

        var denied = await r.Run("add_record_entry", new { patientId = readOnly.Id, content = "x" });
        var pending = await r.Run("add_record_entry", new { patientId = writable.Id, content = "Paciente relata melhora." });

        Assert.Contains("Acesso negado", denied);
        Assert.Contains("aguarda confirmação", pending);
        Assert.Equal(0, await r.H.Db.RecordEntries.CountAsync());
        var (description, code) = Assert.Single(r.Ctx.PendingConfirmations);
        Assert.Contains("Paciente relata melhora", description);

        var confirmed = await r.H.Confirmations.TryConfirmAsync(r.Ctx.SessionId, r.Ctx.UserId, code, default);
        var result = await r.Executor.ExecuteConfirmedAsync(r.Ctx, confirmed!, default);

        Assert.Contains("registrada", result);
        var entry = await r.H.Db.RecordEntries.SingleAsync();
        Assert.Equal(writable.Id, entry.PatientId);
        Assert.Equal(r.Me.UserId, entry.AuthorUserId); // autor = usuário autenticado
    }

    [Fact]
    public async Task Empty_record_content_is_not_saved_even_after_confirmation()
    {
        using var r = new ToolRig();
        var p = r.AddPatient("João Vaz", write: true);
        await r.Run("add_record_entry", new { patientId = p.Id, content = "   " });
        var (_, code) = Assert.Single(r.Ctx.PendingConfirmations);

        var confirmed = await r.H.Confirmations.TryConfirmAsync(r.Ctx.SessionId, r.Ctx.UserId, code, default);
        var result = await r.Executor.ExecuteConfirmedAsync(r.Ctx, confirmed!, default);

        Assert.Contains("vazia", result);
        Assert.Equal(0, await r.H.Db.RecordEntries.CountAsync());
    }

    [Fact]
    public void Tool_definitions_are_valid_function_specs_for_ollama()
    {
        using var r = new ToolRig();

        var defs = r.Executor.Definitions();

        Assert.Equal(4, defs.Count);
        Assert.All(defs, d =>
        {
            Assert.Equal("function", d["type"]!.GetValue<string>());
            Assert.False(string.IsNullOrWhiteSpace(d["function"]!["name"]!.GetValue<string>()));
            Assert.Equal("object", d["function"]!["parameters"]!["type"]!.GetValue<string>());
        });
    }
}
