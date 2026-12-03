using ProntuarioChatBot.Application.Common;
using ProntuarioChatBot.Domain;
using ProntuarioChatBot.Application.Dtos;
using ProntuarioChatBot.Application.Services;

namespace ProntuarioChatBot.Web.ViewModels;

public sealed record PatientListViewModel(PatientQuery Query, PagedResult<PatientListItem> Page);

public sealed record PatientDetailsViewModel(
    Patient Patient, int AppointmentCount, int AnamnesisCount,
    IReadOnlyList<AppointmentSummary> RecentAppointments, AnamnesisSummary? LatestAnamnesis);

public sealed record PatientHistoryViewModel(Patient Patient, IReadOnlyList<HistoryItem> Items);

public sealed record PatientAccessViewModel(Patient Patient, IReadOnlyList<AgentAccessRow> Rows);

public sealed class DashboardViewModel
{
    public required DashboardData Data { get; init; }
    public bool ShowPatients { get; init; }
    public bool ShowAppointments { get; init; }
    public bool ShowAnamnesis { get; init; }
}
