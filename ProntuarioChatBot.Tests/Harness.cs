using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace ProntuarioChatBot.Tests;

public sealed class TestTime : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => Now;
    public void Advance(TimeSpan by) => Now += by;
}

public sealed class RecordingAgent : IAgentProcessor
{
    public List<AgentRequest> Requests { get; } = new();
    public Task ProcessAsync(AgentRequest request, CancellationToken ct)
    {
        Requests.Add(request);
        return Task.CompletedTask;
    }
}

/// <summary>Banco SQLite em memória + serviços reais, com agente gravador para provar quando a IA é (não) acionada.</summary>
public sealed class Harness : IDisposable
{
    public const string ProfessionalPhone = "+5511999998888";

    private readonly SqliteConnection _conn = new("DataSource=:memory:");

    public TestTime Time { get; } = new();
    public WebhookOptions Webhook { get; } = new() { Secret = "s3cret", MaxMessagesPerMinute = 100 };
    public ConversationSessionOptions SessionOpts { get; } = new();
    public RecordingAgent Agent { get; } = new();

    /// <summary>Contexto de setup/asserções; o handler usa outro contexto sobre a mesma conexão.</summary>
    public AppDbContext Db { get; }
    public AppDbContext AppDb { get; }
    public EfUnitOfWork Uow { get; }
    public PatientRepository Patients { get; }
    public RecordEntryRepository Records { get; }
    public ConversationRepository Conversations { get; }
    public IncomingMessageGate Gate { get; }
    public IncomingMessageHandler Handler { get; }
    public ConversationSessionService Sessions { get; }
    public SensitiveOperationConfirmationService Confirmations { get; }

    public Harness()
    {
        _conn.Open();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_conn).Options;
        Db = new AppDbContext(options);
        Db.Database.EnsureCreated();
        AppDb = new AppDbContext(options);

        var webhook = Options.Create(Webhook);
        var session = Options.Create(SessionOpts);
        Uow = new EfUnitOfWork(AppDb);
        Patients = new PatientRepository(AppDb);
        Records = new RecordEntryRepository(AppDb);
        Conversations = new ConversationRepository(AppDb);
        Gate = new IncomingMessageGate(new AuthorizedPhoneRepository(AppDb), Conversations,
            new SlidingWindowRateLimiter(webhook, Time), webhook, Time, NullLogger<IncomingMessageGate>.Instance);
        Sessions = new ConversationSessionService(Conversations, Uow, session, Time);
        Handler = new IncomingMessageHandler(Gate, Sessions, Agent);
        Confirmations = new SensitiveOperationConfirmationService(
            new ConfirmationRepository(AppDb), Conversations, new ChatRepository(AppDb), Uow, session, Time);
    }

    public PatientAccessGuard Guard => new(new UserRepository(AppDb), new PatientAccessRepository(AppDb));

    public AppUser AddUser(string name = "Dra. Profissional", bool active = true, bool canUseAgent = true)
    {
        var user = new AppUser
        {
            Name = name, Email = $"{Guid.NewGuid():N}@example.test", IsActive = active, CanUseAgent = canUseAgent,
            CreatedAt = Time.GetUtcNow().UtcDateTime,
        };
        Db.Users.Add(user);
        Db.SaveChanges();
        return user;
    }

    public AuthorizedPhoneNumber Authorize(string phone = ProfessionalPhone, AppUser? user = null, bool active = true)
    {
        user ??= AddUser();
        var now = Time.GetUtcNow().UtcDateTime;
        var entity = new AuthorizedPhoneNumber
        {
            PhoneNumber = phone, UserId = user.Id, IsActive = active, CreatedAt = now, UpdatedAt = now,
        };
        Db.AuthorizedPhoneNumbers.Add(entity);
        Db.SaveChanges();
        return entity;
    }

    /// <summary>Monta um evento messages.upsert no formato da Evolution API.</summary>
    public static EvolutionWebhookPayload Msg(
        string jid, string id = "MSG1", string text = "Olá", bool fromMe = false,
        string? evt = "messages.upsert", string? participant = null, string? sender = null,
        string? remoteJidAlt = null, string? instance = "clinica") => new()
    {
        Event = evt,
        Instance = instance,
        Sender = sender,
        Data = new EvolutionMessageData
        {
            PushName = "Teste",
            Key = new EvolutionMessageKey
            {
                RemoteJid = jid, FromMe = fromMe, Id = id, Participant = participant, RemoteJidAlt = remoteJidAlt,
            },
            Message = new EvolutionMessageContent { Conversation = text },
        },
    };

    public static string Jid(string e164) => e164.TrimStart('+') + "@s.whatsapp.net";

    public void Dispose()
    {
        AppDb.Dispose();
        Db.Dispose();
        _conn.Dispose();
    }
}
