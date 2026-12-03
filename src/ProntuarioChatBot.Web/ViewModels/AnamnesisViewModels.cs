using ProntuarioChatBot.Application.Common;
using ProntuarioChatBot.Domain;
using ProntuarioChatBot.Application.Dtos;

namespace ProntuarioChatBot.Web.ViewModels;

public sealed record FillingListViewModel(
    FillingQuery Query, PagedResult<FillingListItem> Page, IReadOnlyList<FormListItem> Forms, string? PatientName);

public sealed record StartAnamnesisViewModel(
    Guid? PatientId, Guid? FormId, IReadOnlyList<(Guid Id, string Name)> Patients, IReadOnlyList<AnamnesisForm> Forms);

public sealed record CategoryFormViewModel(Guid FormId, string FormName, Guid? CategoryId, CategoryInput Input);

public sealed record QuestionFormViewModel(
    Guid FormId, string FormName, Guid CategoryId, string CategoryName, Guid? QuestionId, QuestionInput Input);
