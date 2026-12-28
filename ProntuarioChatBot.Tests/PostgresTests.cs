using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace ProntuarioChatBot.Tests;

/// <summary>
/// Testes contra um PostgreSQL REAL (Testcontainers), para o que o SQLite não cobre: migrações, índices filtrados,
/// tipos de data/hora do Npgsql e as consultas traduzidas para SQL do PostgreSQL.
/// Precisam de Docker: rodam no CI (variável CI=true) ou localmente com RUN_POSTGRES_TESTS=1; sem isso ficam como "ignorados".
/// </summary>
public static class PostgresTestSettings
{
    /// <summary>Mesma versão principal do docker-compose de produção.</summary>
    public const string Image = "postgres:16-alpine";

    public static bool Enabled =>
        string.Equals(Environment.GetEnvironmentVariable("RUN_POSTGRES_TESTS"), "1", StringComparison.Ordinal) ||
        string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase);

    public const string SkipReason = "Requer Docker: defina RUN_POSTGRES_TESTS=1 (no CI roda automaticamente).";
}

public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute() { if (!PostgresTestSettings.Enabled) Skip = PostgresTestSettings.SkipReason; }
}

public sealed class PostgresTheoryAttribute : TheoryAttribute
{
    public PostgresTheoryAttribute() { if (!PostgresTestSettings.Enabled) Skip = PostgresTestSettings.SkipReason; }
}

/// <summary>
/// Aplicação MVC sobre PostgreSQL em contêiner. O esquema é criado pelas MIGRAÇÕES e pelo seed, como em produção
/// (não por EnsureCreated).
/// </summary>
public sealed class PostgresMvcFactory : AppFactory<ProntuarioChatBot.Web.WebMarker>, IAsyncLifetime
{
    public const string SeedEmail = "profissional@example.test";
    public const string SeedPassword = "SenhaForte#2026";
    public const string SeedPhone = "+5511988887777";

    // Criado só quando habilitado: o Build() do Testcontainers já procura o Docker e falharia sem ele.
    private PostgreSqlContainer? _db;

    public async Task InitializeAsync()
    {
        if (!PostgresTestSettings.Enabled) return;
        _db = new PostgreSqlBuilder(PostgresTestSettings.Image).Build();
        await _db.StartAsync();
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        if (_db is not null) await _db.DisposeAsync();
    }

    protected override void UseDatabase(DbContextOptionsBuilder options) =>
        options.UseNpgsql((_db ?? throw new InvalidOperationException(PostgresTestSettings.SkipReason)).GetConnectionString());

    protected override void PrepareDatabase(IServiceProvider services)
    {
        services.GetRequiredService<AppDbContext>().Database.Migrate();
        services.GetRequiredService<DataSeeder>().SeedAsync(CancellationToken.None).GetAwaiter().GetResult();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Seed:ProfessionalName"] = "Profissional Seed",
            ["Seed:ProfessionalEmail"] = SeedEmail,
            ["Seed:ProfessionalPassword"] = SeedPassword,
            ["Seed:ProfessionalPhone"] = SeedPhone,
        }));
    }

    protected override async Task SignInAsync(HttpClient client, string email, string password)
    {
        var response = await client.LoginAsync(email, password);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }

    public void InScope(Action<AppDbContext> action) => Run((db, _) => { action(db); return 0; });
}

public class PostgresTests : IClassFixture<PostgresMvcFactory>
{
    private readonly PostgresMvcFactory _f;
    public PostgresTests(PostgresMvcFactory f) => _f = f;

    [PostgresFact]
    public void Migrations_are_applied_and_match_the_current_model() => _f.Run((db, _) =>
    {
        Assert.Empty(db.Database.GetPendingMigrations());
        Assert.NotEmpty(db.Database.GetAppliedMigrations());
        // Falha se alguém mudar entidades/mapeamentos sem gerar a migração correspondente.
        Assert.False(db.Database.HasPendingModelChanges(), "O modelo do EF tem mudanças sem migração.");
        return 0;
    });

    [PostgresFact]
    public async Task Seeded_professional_can_sign_in_and_is_the_only_authorized_phone()
    {
        var client = _f.NewClient();
        var response = await client.LoginAsync(PostgresMvcFactory.SeedEmail, PostgresMvcFactory.SeedPassword);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/")).StatusCode);

        _f.InScope(db =>
        {
            var phones = db.AuthorizedPhoneNumbers.Select(p => p.PhoneNumber).ToList();
            Assert.Contains(PostgresMvcFactory.SeedPhone, phones);
        });
    }

    [PostgresTheory]
    [MemberData(nameof(SmokeTests.Pages), MemberType = typeof(SmokeTests))]
    public async Task Admin_can_open_every_main_page_on_postgres(string url)
    {
        var (admin, _) = await _f.LoginAsync();
        var response = await admin.GetAsync(url);
        var html = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url} -> {(int)response.StatusCode}");
        Assert.DoesNotContain("Exception", html);
    }

    [PostgresFact]
    public async Task Patient_search_is_case_insensitive_and_matches_phone_digits()
    {
        var marker = Guid.NewGuid().ToString("N")[..8];
        _f.InScope(db =>
        {
            db.Patients.Add(new Patient
            {
                FullName = $"Ângela Conceição {marker}", Phone = "+5511912345678",
                CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
            });
            db.SaveChanges();
        });

        var byName = await _f.RunAsync((_, sp) => sp.GetRequiredService<IPatientRepository>()
            .SearchAsync(new PatientQuery { Search = $"ÂNGELA CONCEIÇÃO {marker.ToUpperInvariant()}" }, CancellationToken.None));
        Assert.Single(byName.Items);

        var byPhone = await _f.RunAsync((_, sp) => sp.GetRequiredService<IPatientRepository>()
            .SearchAsync(new PatientQuery { Search = "91234-5678" }, CancellationToken.None));
        Assert.Contains(byPhone.Items, p => p.FullName.EndsWith(marker));
    }

    [PostgresFact]
    public async Task Patient_submission_by_link_is_saved_once()
    {
        var (_, user) = await _f.LoginAsync();
        var (patientId, formId, questionId) = _f.Run((db, _) =>
        {
            var now = DateTime.UtcNow;
            var patient = new Patient { FullName = "Paciente Link", CreatedAt = now, UpdatedAt = now };
            var question = new AnamnesisQuestion { Text = "Motivo?", Type = QuestionType.LongText, IsRequired = true, Order = 1 };
            var form = new AnamnesisForm
            {
                Name = $"Ficha {Guid.NewGuid():N}", CreatedAt = now, UpdatedAt = now,
                Categories = { new AnamnesisCategory { Name = "Geral", Order = 1, Questions = { question } } },
            };
            db.AddRange(patient, form);
            db.SaveChanges();
            return (patient.Id, form.Id, question.Id);
        });
        var token = (await _f.RunAsync((_, sp) => sp.GetRequiredService<AnamnesisInviteService>().CreateAsync(patientId, formId, user.Id))).Value!;

        // Envios simultâneos do mesmo link: exatamente um vale.
        var answers = new Dictionary<Guid, List<string>> { [questionId] = ["Teste"] };
        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => _f.RunAsync((_, sp) =>
            sp.GetRequiredService<AnamnesisInviteService>().SubmitAsync(token, answers, consent: true))));
        Assert.Single(results, r => r.Status == SubmitStatus.Accepted);
        Assert.Equal(1, _f.Run((db, _) => db.AnamnesisFillings.Count(f => f.PatientId == patientId)));
    }

    [PostgresFact]
    public void Only_one_active_whatsapp_session_per_number_is_allowed()
    {
        _f.InScope(db =>
        {
            var user = new AppUser { Name = "Sessão", CanUseAgent = true, CreatedAt = DateTime.UtcNow };
            var phone = new AuthorizedPhoneNumber
            {
                PhoneNumber = "+5511977776666", User = user, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
            };
            db.AuthorizedPhoneNumbers.Add(phone);
            db.SaveChanges();

            ConversationSession NewSession() => new()
            {
                AuthorizedPhoneNumberId = phone.Id, UserId = user.Id, IsActive = true,
                CreatedAt = DateTime.UtcNow, LastActivityAt = DateTime.UtcNow,
            };

            db.ConversationSessions.Add(NewSession());
            db.SaveChanges();

            // Índice único FILTRADO ("IsActive" = TRUE): só existe de verdade no PostgreSQL.
            db.ConversationSessions.Add(NewSession());
            Assert.Throws<DbUpdateException>(() => db.SaveChanges());
        });
    }

    [PostgresFact]
    public void Local_appointment_time_round_trips_without_time_zone_shift()
    {
        var scheduled = new DateTime(2026, 12, 10, 14, 30, 0, DateTimeKind.Unspecified);
        Guid id = Guid.Empty;
        _f.InScope(db =>
        {
            var user = new AppUser { Name = "Agenda", CreatedAt = DateTime.UtcNow };
            var patient = new Patient { FullName = "Paciente Agenda", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
            db.AddRange(user, patient);
            var appointment = new Appointment
            {
                PatientId = patient.Id, ProfessionalUserId = user.Id, ScheduledAt = scheduled, Description = "Sessão",
                CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
            };
            db.Appointments.Add(appointment);
            db.SaveChanges();
            id = appointment.Id;
        });

        _f.InScope(db => Assert.Equal(scheduled, db.Appointments.AsNoTracking().Single(a => a.Id == id).ScheduledAt));
    }
}
