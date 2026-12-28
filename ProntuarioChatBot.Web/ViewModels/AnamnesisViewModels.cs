using ProntuarioChatBot.Application.Common;
using ProntuarioChatBot.Domain;
using ProntuarioChatBot.Application.Dtos;

namespace ProntuarioChatBot.Web.ViewModels;

public sealed record FillingListViewModel(
    FillingQuery Query, PagedResult<FillingListItem> Page, IReadOnlyList<FormListItem> Forms, string? PatientName);

public sealed record StartAnamnesisViewModel(
    Guid? PatientId, Guid? FormId, IReadOnlyList<(Guid Id, string Name)> Patients, IReadOnlyList<AnamnesisForm> Forms);

/// <param name="Link">Link recém-gerado (mostrado uma única vez).</param>
public sealed record InviteAnamnesisViewModel(
    Guid? PatientId, Guid? FormId, IReadOnlyList<(Guid Id, string Name)> Patients, IReadOnlyList<AnamnesisForm> Forms,
    IReadOnlyList<InviteListItem> Invites, string? Link);

/// <summary>Ficha pública: <c>Accepted</c> guarda a marcação do termo ao reexibir com erros.</summary>
public sealed record PatientFormViewModel(PublicFormView Form, bool Accepted);

public sealed record CategoryFormViewModel(Guid FormId, string FormName, Guid? CategoryId, CategoryInput Input);

public sealed record QuestionFormViewModel(
    Guid FormId, string FormName, Guid CategoryId, string CategoryName, Guid? QuestionId, QuestionInput Input);
