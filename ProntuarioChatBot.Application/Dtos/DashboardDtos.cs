namespace ProntuarioChatBot.Application.Dtos;

public sealed record RecentAppointmentItem(
    Guid Id, Guid PatientId, string PatientName, string Professional, DateTime ScheduledAt, AppointmentStatus Status, string Description);

public sealed record RecentActivityItem(string UserName, string Action, string Description, DateTime CreatedAt);

public sealed record DashboardData(
    int TotalPatients, int NewPatients, int TotalAppointments, int AppointmentsThisMonth,
    int PendingAnamneses, int CompletedAnamneses,
    IReadOnlyList<RecentAppointmentItem> RecentAppointments, IReadOnlyList<RecentActivityItem> RecentActivities);

/// <summary>Contagens exibidas na visão geral das configurações.</summary>
public sealed record SystemCounts(int Users, int ActivePhones, int KnowledgeDocuments, int Forms);
