using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
namespace ProntuarioChatBot.Infrastructure.Persistence;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options), IDataProtectionKeyContext
{
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();
    public DbSet<AuthorizedPhoneNumber> AuthorizedPhoneNumbers => Set<AuthorizedPhoneNumber>();
    public DbSet<ConversationSession> ConversationSessions => Set<ConversationSession>();
    public DbSet<ConversationMessage> ConversationMessages => Set<ConversationMessage>();
    public DbSet<ProcessedWebhookMessage> ProcessedWebhookMessages => Set<ProcessedWebhookMessage>();
    public DbSet<UserPatientAccess> UserPatientAccesses => Set<UserPatientAccess>();
    public DbSet<PendingConfirmation> PendingConfirmations => Set<PendingConfirmation>();
    public DbSet<Patient> Patients => Set<Patient>();
    public DbSet<RecordEntry> RecordEntries => Set<RecordEntry>();
    public DbSet<Appointment> Appointments => Set<Appointment>();
    public DbSet<ActivityLog> ActivityLogs => Set<ActivityLog>();
    public DbSet<AnamnesisForm> AnamnesisForms => Set<AnamnesisForm>();
    public DbSet<AnamnesisCategory> AnamnesisCategories => Set<AnamnesisCategory>();
    public DbSet<AnamnesisQuestion> AnamnesisQuestions => Set<AnamnesisQuestion>();
    public DbSet<AnamnesisFilling> AnamnesisFillings => Set<AnamnesisFilling>();
    public DbSet<AnamnesisAnswer> AnamnesisAnswers => Set<AnamnesisAnswer>();
    public DbSet<AnamnesisInvite> AnamnesisInvites => Set<AnamnesisInvite>();
    public DbSet<AiChat> AiChats => Set<AiChat>();
    public DbSet<AiChatMessage> AiChatMessages => Set<AiChatMessage>();
    public DbSet<KnowledgeDocument> KnowledgeDocuments => Set<KnowledgeDocument>();
    public DbSet<AppSetting> AppSettings => Set<AppSetting>();
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<AppUser>(e =>
        {
            e.ToTable("Users");
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.Property(x => x.Email).HasMaxLength(320);
            e.Property(x => x.Phone).HasMaxLength(32);
            e.Property(x => x.JobTitle).HasMaxLength(120);
            e.Property(x => x.Role).HasConversion<string>().HasMaxLength(32);
            e.Property(x => x.PasswordHash).HasMaxLength(512);
            e.Property(x => x.SecurityStamp).HasMaxLength(64).IsRequired();
            e.HasIndex(x => x.Email).IsUnique();
        });

        b.Entity<PasswordResetToken>(e =>
        {
            e.ToTable("PasswordResetTokens");
            e.Property(x => x.TokenHash).HasMaxLength(64).IsRequired();
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<AuthorizedPhoneNumber>(e =>
        {
            e.ToTable("AuthorizedPhoneNumbers");
            e.Property(x => x.PhoneNumber).HasMaxLength(16).IsRequired();
            e.HasIndex(x => x.PhoneNumber).IsUnique();
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<ConversationSession>(e =>
        {
            e.ToTable("ConversationSessions");
            e.Property(x => x.EndReason).HasMaxLength(64);
            // No máximo uma sessão ativa por número autorizado.
            e.HasIndex(x => x.AuthorizedPhoneNumberId).IsUnique().HasFilter("\"IsActive\" = TRUE");
            e.HasIndex(x => new { x.IsActive, x.LastActivityAt });
            e.HasOne<AuthorizedPhoneNumber>().WithMany().HasForeignKey(x => x.AuthorizedPhoneNumberId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<ConversationMessage>(e =>
        {
            e.ToTable("ConversationMessages");
            e.Property(x => x.Role).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Content).IsRequired();
            e.HasIndex(x => new { x.SessionId, x.CreatedAt });
            e.HasOne(x => x.Session).WithMany(s => s.Messages).HasForeignKey(x => x.SessionId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ProcessedWebhookMessage>(e =>
        {
            e.ToTable("ProcessedWebhookMessages");
            e.HasKey(x => x.MessageId);
            e.Property(x => x.MessageId).HasMaxLength(128);
            e.HasIndex(x => x.ProcessedAt);
        });

        b.Entity<UserPatientAccess>(e =>
        {
            e.ToTable("UserPatientAccesses");
            e.HasIndex(x => new { x.UserId, x.PatientId }).IsUnique();
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<PendingConfirmation>(e =>
        {
            e.ToTable("PendingConfirmations");
            e.Property(x => x.Operation).HasMaxLength(128).IsRequired();
            e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.Code).HasMaxLength(16).IsRequired();
            e.HasIndex(x => x.SessionId);
        });

        b.Entity<Patient>(e =>
        {
            e.ToTable("Patients");
            e.Property(x => x.FullName).HasMaxLength(200).IsRequired();
            e.Property(x => x.Cpf).HasMaxLength(11);
            e.Property(x => x.Phone).HasMaxLength(32);
            e.Property(x => x.Email).HasMaxLength(320);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.HasIndex(x => x.FullName);
            e.HasIndex(x => x.Cpf).IsUnique().HasFilter("\"Cpf\" IS NOT NULL");
        });

        b.Entity<RecordEntry>(e =>
        {
            e.ToTable("RecordEntries");
            e.Property(x => x.Content).IsRequired();
            e.HasIndex(x => new { x.PatientId, x.CreatedAt });
            e.HasOne<Patient>().WithMany().HasForeignKey(x => x.PatientId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.AuthorUserId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Appointment>(e =>
        {
            e.ToTable("Appointments");
            e.Property(x => x.ScheduledAt).HasColumnType("timestamp without time zone");
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Description).HasMaxLength(2000).IsRequired();
            e.Property(x => x.Therapy).HasMaxLength(200);
            e.Property(x => x.Complaints).HasMaxLength(4000);
            e.Property(x => x.Technique).HasMaxLength(4000);
            e.HasIndex(x => x.ScheduledAt);
            e.HasIndex(x => new { x.PatientId, x.ScheduledAt });
            e.HasOne<Patient>().WithMany().HasForeignKey(x => x.PatientId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.ProfessionalUserId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<ActivityLog>(e =>
        {
            e.ToTable("ActivityLogs");
            e.Property(x => x.Action).HasMaxLength(64).IsRequired();
            e.Property(x => x.EntityType).HasMaxLength(64).IsRequired();
            e.Property(x => x.Description).HasMaxLength(500).IsRequired();
            e.HasIndex(x => x.CreatedAt);
        });

        b.Entity<AnamnesisForm>(e =>
        {
            e.ToTable("AnamnesisForms");
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.Property(x => x.Description).HasMaxLength(1000);
        });

        b.Entity<AnamnesisCategory>(e =>
        {
            e.ToTable("AnamnesisCategories");
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.Property(x => x.Description).HasMaxLength(500);
            e.HasOne<AnamnesisForm>().WithMany(f => f.Categories).HasForeignKey(x => x.FormId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<AnamnesisQuestion>(e =>
        {
            e.ToTable("AnamnesisQuestions");
            e.Property(x => x.Text).HasMaxLength(500).IsRequired();
            e.Property(x => x.HelpText).HasMaxLength(500);
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(24);
            e.Property(x => x.Options).HasMaxLength(2000);
            e.HasOne<AnamnesisCategory>().WithMany(c => c.Questions).HasForeignKey(x => x.CategoryId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<AnamnesisFilling>(e =>
        {
            e.ToTable("AnamnesisFillings");
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.HasIndex(x => new { x.PatientId, x.CreatedAt });
            e.HasOne<Patient>().WithMany().HasForeignKey(x => x.PatientId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AnamnesisForm>().WithMany().HasForeignKey(x => x.FormId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.AuthorUserId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<AnamnesisAnswer>(e =>
        {
            e.ToTable("AnamnesisAnswers");
            e.Property(x => x.Value).HasMaxLength(4000).IsRequired();
            e.HasIndex(x => new { x.FillingId, x.QuestionId }).IsUnique();
            e.HasOne<AnamnesisFilling>().WithMany(f => f.Answers).HasForeignKey(x => x.FillingId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne<AnamnesisQuestion>().WithMany().HasForeignKey(x => x.QuestionId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<AnamnesisInvite>(e =>
        {
            e.ToTable("AnamnesisInvites");
            e.Property(x => x.TokenHash).HasMaxLength(64).IsRequired();
            e.Property(x => x.ConsentVersion).HasMaxLength(32);
            // Dois envios (ou envio x cancelamento) ao mesmo tempo: só o primeiro a gravar vale.
            e.Property(x => x.UsedAt).IsConcurrencyToken();
            e.Property(x => x.RevokedAt).IsConcurrencyToken();
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => new { x.PatientId, x.CreatedAt });
            e.HasOne<Patient>().WithMany().HasForeignKey(x => x.PatientId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AnamnesisForm>().WithMany().HasForeignKey(x => x.FormId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AnamnesisFilling>().WithOne().HasForeignKey<AnamnesisInvite>(x => x.FillingId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<AiChat>(e =>
        {
            e.ToTable("AiChats");
            e.Property(x => x.Title).HasMaxLength(200).IsRequired();
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            e.HasIndex(x => new { x.UserId, x.UpdatedAt });
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Patient>().WithMany().HasForeignKey(x => x.PatientId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<AiChatMessage>(e =>
        {
            e.ToTable("AiChatMessages");
            e.Property(x => x.Role).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Content).IsRequired();
            e.HasIndex(x => new { x.ChatId, x.CreatedAt });
            e.HasOne<AiChat>().WithMany(c => c.Messages).HasForeignKey(x => x.ChatId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<KnowledgeDocument>(e =>
        {
            e.ToTable("KnowledgeDocuments");
            e.Property(x => x.Title).HasMaxLength(200).IsRequired();
            e.Property(x => x.Category).HasMaxLength(100);
            e.Property(x => x.Content).IsRequired();
        });

        b.Entity<AppSetting>(e =>
        {
            e.ToTable("AppSettings");
            e.HasKey(x => x.Key);
            e.Property(x => x.Key).HasMaxLength(100);
        });
    }
}

/// <summary>Usado apenas pelo `dotnet ef` para gerar migrações (não conecta ao banco).</summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=localhost;Database=design_time_only").Options);
}
