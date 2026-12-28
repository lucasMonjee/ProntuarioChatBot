using ProntuarioChatBot.Application.Common;
using ProntuarioChatBot.Application.Dtos;

namespace ProntuarioChatBot.Web.ViewModels;

public sealed record AppointmentListViewModel(
    AppointmentQuery Query, PagedResult<AppointmentListItem> Page, string? PatientName);

public sealed record AppointmentFormViewModel(
    AppointmentInput Input, Guid? Id, IReadOnlyList<(Guid Id, string Name)> Patients);
